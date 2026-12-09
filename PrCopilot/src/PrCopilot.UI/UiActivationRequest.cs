// Licensed under the MIT License.

namespace PrCopilot.UI;

internal sealed record UiActivationRequest
{
    public int SchemaVersion { get; init; } = 1;
    public string Kind { get; init; } = "focus";
    public string? ProfileDirectory { get; init; }
    public int? PrNumber { get; init; }
    public string? LogFile { get; init; }
    public string? TriggerFile { get; init; }
    public string? DebugFile { get; init; }

    public static UiActivationRequest FromLaunchOptions(UiLaunchOptions options)
    {
        if (options.Mode == UiLaunchMode.Monitor &&
            options.ErrorMessage == null &&
            options.PrNumber is { } prNumber &&
            !string.IsNullOrWhiteSpace(options.LogFile) &&
            !string.IsNullOrWhiteSpace(options.TriggerFile))
        {
            return new UiActivationRequest
            {
                Kind = "monitor",
                PrNumber = prNumber,
                LogFile = options.LogFile,
                TriggerFile = options.TriggerFile,
                DebugFile = options.DebugFile
            };
        }

        if (options.Mode == UiLaunchMode.Inbox && !string.IsNullOrWhiteSpace(options.ProfileDirectory))
        {
            return new UiActivationRequest
            {
                Kind = "inbox",
                ProfileDirectory = options.ProfileDirectory
            };
        }

        return new UiActivationRequest { Kind = "focus" };
    }
}
