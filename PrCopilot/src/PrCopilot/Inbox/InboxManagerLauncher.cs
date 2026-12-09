// Licensed under the MIT License.

using System.ComponentModel;
using System.Diagnostics;

namespace PrCopilot.Inbox;

internal static class InboxManagerLauncher
{
    private static readonly char[] CommandShellMetacharacters = ['&', '|', '<', '>', '^', '%'];

    public static bool IsManagerRunning(string profileDirectory)
    {
        if (string.IsNullOrWhiteSpace(profileDirectory))
            return false;
        var lockPath = Path.Combine(profileDirectory, "manager.lock");
        if (!File.Exists(lockPath))
            return false;
        try
        {
            using var probe = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
            return false;
        }
        catch (IOException)
        {
            return true;
        }
        catch (UnauthorizedAccessException)
        {
            return true;
        }
    }

    public static string ResolveHost(string profileDirectory)
    {
        try
        {
            return InboxStore.ReadStoredAccount(profileDirectory).Host;
        }
        catch
        {
            var parent = Path.GetDirectoryName(Path.TrimEndingDirectorySeparator(profileDirectory));
            var hostName = Path.GetFileName(parent);
            if (!string.IsNullOrWhiteSpace(hostName))
            {
                try { return InboxGitHubEndpoint.ValidateHost(hostName); }
                catch (ArgumentException) { }
            }
            return "github.com";
        }
    }

    public static IReadOnlyList<string> LoadWorkerCommand(string profileDirectory)
    {
        var optionsPath = Path.Combine(profileDirectory, "options.json");
        if (!File.Exists(optionsPath))
            return CopilotInboxWorkerLauncher.DefaultCommand;
        var options = InboxJson.Deserialize<InboxOptions>(File.ReadAllText(optionsPath));
        options.Validate();
        return options.WorkerCommand;
    }

    public static string BuildPrompt(string host, bool showViewer = false)
    {
        var validated = InboxGitHubEndpoint.ValidateHost(string.IsNullOrWhiteSpace(host) ? "github.com" : host.Trim());
        var basePrompt = string.Equals(validated, "github.com", StringComparison.OrdinalIgnoreCase)
            ? "start monitoring my GitHub inbox"
            : $"start monitoring my GitHub inbox on {validated}";
        return showViewer
            ? basePrompt
            : $"{basePrompt} (dashboard is already open, pass showViewer=false)";
    }

    public static async Task LaunchAsync(
        string profileDirectory,
        string? host = null,
        bool showViewer = false,
        CancellationToken cancellationToken = default,
        Func<ProcessStartInfo, Process?>? startProcess = null)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(profileDirectory);
        cancellationToken.ThrowIfCancellationRequested();
        if (IsManagerRunning(profileDirectory))
            throw new InvalidOperationException("An inbox manager is already running for this profile.");

        var resolvedHost = string.IsNullOrWhiteSpace(host) ? ResolveHost(profileDirectory) : InboxGitHubEndpoint.ValidateHost(host.Trim());
        var command = LoadWorkerCommand(profileDirectory);
        var starter = startProcess ?? Process.Start;
        var startInfo = CreateStartInfo(profileDirectory, resolvedHost, command, showViewer);

        Process? started;
        try
        {
            started = starter(startInfo);
        }
        catch (Win32Exception) when (OperatingSystem.IsWindows() &&
            string.Equals(startInfo.FileName, "wt.exe", StringComparison.OrdinalIgnoreCase))
        {
            var fallback = CreateWindowsFallbackStartInfo(profileDirectory, resolvedHost, command, showViewer);
            started = starter(fallback);
            if (started == null)
                throw new InvalidOperationException("Could not start the inbox manager CLI window.");
            started.Dispose();
            return;
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not start '{startInfo.FileName}' for the inbox manager session: {ex.Message}", ex);
        }

        using var process = started ?? throw new InvalidOperationException("The inbox manager terminal did not start.");
        if (startInfo.RedirectStandardOutput && startInfo.RedirectStandardError)
        {
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var detail = $"{(await stderr).Trim()} {(await stdout).Trim()}".Trim();
                throw new InvalidOperationException(
                    $"Failed to launch inbox manager terminal (exit code {process.ExitCode}): {detail}".TrimEnd());
            }
        }
    }

    internal static ProcessStartInfo CreateStartInfo(
        string profileDirectory,
        string host,
        IReadOnlyList<string>? workerCommand = null,
        bool showViewer = false,
        Func<string, bool>? usesCommandShell = null,
        bool? isWindowsOverride = null,
        bool? isMacOsOverride = null,
        Func<string, bool>? directoryExists = null)
    {
        var command = workerCommand ?? CopilotInboxWorkerLauncher.DefaultCommand;
        if (command.Count == 0 || string.IsNullOrWhiteSpace(command[0]))
            throw new ArgumentException("The worker command must name an executable or script.", nameof(workerCommand));

        var prompt = BuildPrompt(host, showViewer);
        var workingDirectory = Directory.Exists(profileDirectory)
            ? profileDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var isWindows = isWindowsOverride ?? OperatingSystem.IsWindows();
        var isMacOs = isMacOsOverride ?? OperatingSystem.IsMacOS();

        if (isWindows)
        {
            var shell = (usesCommandShell ?? CopilotInboxWorkerLauncher.UsesCommandShell)(command[0]);
            IEnumerable<string> launch = shell ? ["cmd.exe", "/d", "/c", .. command] : command;
            var start = new ProcessStartInfo
            {
                FileName = "wt.exe",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true,
                WorkingDirectory = workingDirectory
            };
            foreach (var argument in new[] { "-w", "0", "new-tab", "--title", "GitHub Inbox Manager", "--" }
                .Concat(launch)
                .Concat(["-i", prompt]))
            {
                if (argument.Contains(';') || argument.Any(char.IsControl))
                    throw new ArgumentException("Windows Terminal arguments cannot contain semicolons or control characters.");
                if (shell && argument.IndexOfAny(CommandShellMetacharacters) >= 0)
                    throw new ArgumentException("A batch-file worker command cannot receive arguments containing & | < > ^ or %.");
                start.ArgumentList.Add(argument);
            }
            return start;
        }

        if (isMacOs)
        {
            var shellCommand = string.Join(" ", command.Concat(["-i", prompt]).Select(QuotePosix));
            var escaped = shellCommand.Replace("\\", "\\\\").Replace("\"", "\\\"");
            var hasITerm = (directoryExists ?? Directory.Exists)("/Applications/iTerm.app");
            var script = hasITerm
                ? $"tell application \"iTerm\" to create window with default profile command \"{escaped}\""
                : $"tell application \"Terminal\" to do script \"{escaped}\"";
            var start = new ProcessStartInfo
            {
                FileName = "osascript",
                UseShellExecute = false,
                CreateNoWindow = true,
                RedirectStandardOutput = true,
                RedirectStandardError = true
            };
            start.ArgumentList.Add("-e");
            start.ArgumentList.Add(script);
            return start;
        }

        throw new PlatformNotSupportedException(
            $"Automatic manager launch is supported on Windows and macOS. Start it manually with: {string.Join(' ', command)} -i \"{prompt}\"");
    }

    internal static ProcessStartInfo CreateWindowsFallbackStartInfo(
        string profileDirectory,
        string host,
        IReadOnlyList<string>? workerCommand = null,
        bool showViewer = false,
        Func<string, bool>? usesCommandShell = null)
    {
        var command = workerCommand ?? CopilotInboxWorkerLauncher.DefaultCommand;
        var prompt = BuildPrompt(host, showViewer);
        var shell = (usesCommandShell ?? CopilotInboxWorkerLauncher.UsesCommandShell)(command[0]);
        var workingDirectory = Directory.Exists(profileDirectory)
            ? profileDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);
        var start = new ProcessStartInfo
        {
            FileName = shell ? "cmd.exe" : command[0],
            UseShellExecute = false,
            CreateNoWindow = false,
            WorkingDirectory = workingDirectory
        };
        IEnumerable<string> args = shell ? ["/d", "/c", .. command, "-i", prompt] : [.. command.Skip(1), "-i", prompt];
        foreach (var argument in args)
        {
            if (argument.Any(char.IsControl))
                throw new ArgumentException("Manager command arguments cannot contain control characters.");
            if (shell && argument.IndexOfAny(CommandShellMetacharacters) >= 0)
                throw new ArgumentException("A batch-file worker command cannot receive arguments containing & | < > ^ or %.");
            start.ArgumentList.Add(argument);
        }
        return start;
    }

    private static string QuotePosix(string value) => $"'{value.Replace("'", "'\\''")}'";
}
