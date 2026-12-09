// Licensed under the MIT License.

using System.Diagnostics;
using PrCopilot.Services;

namespace PrCopilot.Inbox;

internal static class InboxDashboardLauncher
{
    public static Task LaunchAsync(string profileDirectory, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        UiProcessLauncher.Launch(["--profile", profileDirectory]);
        return Task.CompletedTask;
    }

    internal static ProcessStartInfo CreateStartInfo(string profileDirectory, string? baseDirectory = null) =>
        UiProcessLauncher.CreateStartInfo(["--profile", profileDirectory], baseDirectory);
}
