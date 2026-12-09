// Licensed under the MIT License.

using System.Globalization;
using PrCopilot.Inbox;

namespace PrCopilot.UI;

internal sealed record UiLaunchOptions
{
    public UiLaunchMode Mode { get; init; }
    public string? ProfileDirectory { get; init; }
    public int? PrNumber { get; init; }
    public string? LogFile { get; init; }
    public string? TriggerFile { get; init; }
    public string? DebugFile { get; init; }
    public string? ErrorMessage { get; init; }

    public static UiLaunchOptions Parse(string[] args, Func<string, string>? validateProfile = null,
        Func<IReadOnlyList<DiscoveredProfile>>? discoverProfiles = null)
    {
        ArgumentNullException.ThrowIfNull(args);

        if (args.Contains("--monitor") || args.Contains("--viewer"))
        {
            var prValue = ReadOption(args, "--pr");
            var logFile = ReadOption(args, "--log");
            var triggerFile = ReadOption(args, "--trigger");
            var debugFile = ReadOption(args, "--debug");

            if (string.IsNullOrWhiteSpace(prValue) ||
                !int.TryParse(prValue, NumberStyles.Integer, CultureInfo.InvariantCulture, out var prNumber) ||
                prNumber < 1 ||
                string.IsNullOrWhiteSpace(logFile) ||
                string.IsNullOrWhiteSpace(triggerFile))
            {
                return new UiLaunchOptions
                {
                    Mode = UiLaunchMode.Monitor,
                    ErrorMessage = "Usage: PrCopilot.UI --monitor --pr <number> --log <path> --trigger <path> [--debug <path>]"
                };
            }

            return new UiLaunchOptions
            {
                Mode = UiLaunchMode.Monitor,
                PrNumber = prNumber,
                LogFile = logFile,
                TriggerFile = triggerFile,
                DebugFile = string.IsNullOrWhiteSpace(debugFile) ? null : debugFile
            };
        }

        var profileArg = ReadOption(args, "--profile");
        if (profileArg != null)
        {
            try
            {
                var validated = (validateProfile ?? InboxPaths.ValidateProfile)(profileArg);
                return new UiLaunchOptions
                {
                    Mode = UiLaunchMode.Inbox,
                    ProfileDirectory = validated
                };
            }
            catch (ArgumentException ex)
            {
                return new UiLaunchOptions
                {
                    Mode = UiLaunchMode.ProfilePicker,
                    ErrorMessage = ex.Message
                };
            }
        }

        if (args.Contains("--profile"))
        {
            return new UiLaunchOptions
            {
                Mode = UiLaunchMode.ProfilePicker,
                ErrorMessage = "Usage: PrCopilot.UI --profile <profile-directory>"
            };
        }

        var discovered = (discoverProfiles ?? (() => ProfileDiscovery.Discover()))();
        if (discovered.Count == 1)
        {
            return new UiLaunchOptions
            {
                Mode = UiLaunchMode.Inbox,
                ProfileDirectory = discovered[0].ProfileDirectory
            };
        }

        return new UiLaunchOptions
        {
            Mode = UiLaunchMode.ProfilePicker
        };
    }

    private static string? ReadOption(string[] args, string flag)
    {
        var index = Array.IndexOf(args, flag);
        return index >= 0 && index + 1 < args.Length ? args[index + 1] : null;
    }
}
