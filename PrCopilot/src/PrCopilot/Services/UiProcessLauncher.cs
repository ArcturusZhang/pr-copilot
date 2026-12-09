// Licensed under the MIT License.

using System.Diagnostics;

namespace PrCopilot.Services;

internal static class UiProcessLauncher
{
    public static string ExecutableName => OperatingSystem.IsWindows() ? "PrCopilot.UI.exe" : "PrCopilot.UI";

    public static ProcessStartInfo CreateStartInfo(IEnumerable<string> arguments, string? baseDirectory = null)
    {
        var directory = baseDirectory ?? AppContext.BaseDirectory;
        var executableCandidates = new[]
        {
            Path.Combine(directory, ExecutableName),
            Path.Combine(directory, "ui", ExecutableName)
        };
        foreach (var executable in executableCandidates)
        {
            if (File.Exists(executable))
            {
                var start = new ProcessStartInfo
                {
                    FileName = executable,
                    UseShellExecute = false
                };
                foreach (var argument in arguments)
                    start.ArgumentList.Add(argument);
                return start;
            }
        }

        var dllCandidates = new[]
        {
            Path.Combine(directory, "PrCopilot.UI.dll"),
            Path.Combine(directory, "ui", "PrCopilot.UI.dll")
        };
        foreach (var dllPath in dllCandidates)
        {
            if (File.Exists(dllPath))
            {
                var start = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    UseShellExecute = false
                };
                start.ArgumentList.Add(dllPath);
                foreach (var argument in arguments)
                    start.ArgumentList.Add(argument);
                return start;
            }
        }

        throw new FileNotFoundException(
            $"Build or install {ExecutableName} alongside PrCopilot before launching the desktop dashboard.",
            executableCandidates[0]);
    }

    public static void Launch(IEnumerable<string> arguments, Func<ProcessStartInfo, Process?>? startProcess = null,
        string? baseDirectory = null)
    {
        var startInfo = CreateStartInfo(arguments, baseDirectory);
        var process = (startProcess ?? Process.Start)(startInfo)
            ?? throw new InvalidOperationException($"Failed to start {Path.GetFileName(startInfo.FileName)}.");
        process.Dispose();
    }
}
