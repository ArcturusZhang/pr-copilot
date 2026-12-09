// Licensed under the MIT License.

using PrCopilot.Inbox;

namespace PrCopilot.UI.Services;

internal sealed class InAppInboxWorkerLauncher(Action<InboxEngagement> onOpenEngagement) : IInboxWorkerLauncher
{
    public Task LaunchAsync(InboxEngagement engagement, CancellationToken cancellationToken)
    {
        cancellationToken.ThrowIfCancellationRequested();
        InboxHandoffFiles.ValidateEngagement(engagement);
        onOpenEngagement(engagement);
        return Task.CompletedTask;
    }
}
