// Licensed under the MIT License.

using System.ComponentModel;
using System.Diagnostics;
using PrCopilot.Inbox;

namespace PrCopilot.Services;

internal static class PrMonitorCliLauncher
{
    private static readonly char[] CommandShellMetacharacters = ['&', '|', '<', '>', '^', '%'];

    public static string BuildPrompt(string? prTarget)
    {
        var trimmed = (prTarget ?? "").Trim();
        if (string.IsNullOrEmpty(trimmed))
            return "monitor all my prs";
        if (trimmed.Contains(';') || trimmed.Any(char.IsControl))
            throw new ArgumentException("PR reference cannot contain semicolons or control characters.", nameof(prTarget));
        return $"monitor the pr {trimmed}";
    }

    public static async Task LaunchAsync(
        string? prTarget = null,
        IReadOnlyList<string>? workerCommand = null,
        CancellationToken cancellationToken = default,
        Func<ProcessStartInfo, Process?>? startProcess = null)
    {
        cancellationToken.ThrowIfCancellationRequested();
        var command = workerCommand ?? CopilotInboxWorkerLauncher.DefaultCommand;
        var starter = startProcess ?? Process.Start;
        var startInfo = CreateStartInfo(prTarget, command);

        Process? started;
        try
        {
            started = starter(startInfo);
        }
        catch (Win32Exception) when (OperatingSystem.IsWindows() &&
            string.Equals(startInfo.FileName, "wt.exe", StringComparison.OrdinalIgnoreCase))
        {
            var fallback = CreateWindowsFallbackStartInfo(prTarget, command);
            started = starter(fallback);
            if (started == null)
                throw new InvalidOperationException("Could not start the PR monitor CLI window.");
            started.Dispose();
            return;
        }
        catch (Win32Exception ex)
        {
            throw new InvalidOperationException(
                $"Could not start '{startInfo.FileName}' for PR monitoring: {ex.Message}", ex);
        }

        using var process = started ?? throw new InvalidOperationException("The PR monitor terminal did not start.");
        if (startInfo.RedirectStandardOutput && startInfo.RedirectStandardError)
        {
            var stdout = process.StandardOutput.ReadToEndAsync(cancellationToken);
            var stderr = process.StandardError.ReadToEndAsync(cancellationToken);
            await Task.WhenAll(stdout, stderr, process.WaitForExitAsync(cancellationToken)).ConfigureAwait(false);
            if (process.ExitCode != 0)
            {
                var detail = $"{(await stderr).Trim()} {(await stdout).Trim()}".Trim();
                throw new InvalidOperationException(
                    $"Failed to launch PR monitor terminal (exit code {process.ExitCode}): {detail}".TrimEnd());
            }
        }
    }

    internal static ProcessStartInfo CreateStartInfo(
        string? prTarget,
        IReadOnlyList<string>? workerCommand = null,
        Func<string, bool>? usesCommandShell = null,
        bool? isWindowsOverride = null,
        bool? isMacOsOverride = null,
        Func<string, bool>? directoryExists = null)
    {
        var command = workerCommand ?? CopilotInboxWorkerLauncher.DefaultCommand;
        if (command.Count == 0 || string.IsNullOrWhiteSpace(command[0]))
            throw new ArgumentException("The worker command must name an executable or script.", nameof(workerCommand));

        var prompt = BuildPrompt(prTarget);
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
                RedirectStandardError = true
            };
            foreach (var argument in new[] { "-w", "0", "new-tab", "--title", "PR Monitor", "--" }
                .Concat(launch)
                .Concat(["-i", prompt]))
            {
                if (argument.Contains(';') || argument.Any(char.IsControl))
                    throw new ArgumentException("Windows Terminal arguments cannot contain semicolons or control characters.");
                if (shell && argument.IndexOfAny(CommandShellMetacharacters) >= 0)
                    throw new ArgumentException("A batch-file command cannot receive arguments containing & | < > ^ or %.");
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
            $"Automatic PR monitor launch is supported on Windows and macOS. Start it manually with: {string.Join(' ', command)} -i \"{prompt}\"");
    }

    private static ProcessStartInfo CreateWindowsFallbackStartInfo(
        string? prTarget,
        IReadOnlyList<string> command,
        Func<string, bool>? usesCommandShell = null)
    {
        var prompt = BuildPrompt(prTarget);
        var shell = (usesCommandShell ?? CopilotInboxWorkerLauncher.UsesCommandShell)(command[0]);
        var start = new ProcessStartInfo
        {
            FileName = shell ? "cmd.exe" : command[0],
            UseShellExecute = false,
            CreateNoWindow = false
        };
        IEnumerable<string> args = shell ? ["/d", "/c", .. command, "-i", prompt] : [.. command.Skip(1), "-i", prompt];
        foreach (var argument in args)
        {
            if (argument.Any(char.IsControl))
                throw new ArgumentException("Monitor command arguments cannot contain control characters.");
            if (shell && argument.IndexOfAny(CommandShellMetacharacters) >= 0)
                throw new ArgumentException("A batch-file command cannot receive arguments containing & | < > ^ or %.");
            start.ArgumentList.Add(argument);
        }
        return start;
    }

    private static string QuotePosix(string value) => $"'{value.Replace("'", "'\\''")}'";
}
