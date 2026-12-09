// Licensed under the MIT License.

using Avalonia.Media;
using PrCopilot.Inbox;
using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class InboxRowViewModel
{
    private static readonly IBrush PriorityP0Brush = new SolidColorBrush(Color.Parse("#C93C37"));
    private static readonly IBrush PriorityP1Brush = new SolidColorBrush(Color.Parse("#D97706"));
    private static readonly IBrush PriorityP2Brush = new SolidColorBrush(Color.Parse("#2563EB"));
    private static readonly IBrush PriorityDefaultBrush = new SolidColorBrush(Color.Parse("#4B5563"));

    private static readonly IBrush StateActiveBrush = new SolidColorBrush(Color.Parse("#0D9488"));
    private static readonly IBrush StateReadyBrush = new SolidColorBrush(Color.Parse("#2563EB"));
    private static readonly IBrush StateFailedBrush = new SolidColorBrush(Color.Parse("#DC2626"));
    private static readonly IBrush StateMutedBrush = new SolidColorBrush(Color.Parse("#6B7280"));

    public InboxRowViewModel(InboxQueueRow row, DateTimeOffset now)
    {
        Row = row;
        Id = row.Id;
        RepoAndNumber = $"{InboxViewerDisplay.Sanitize(row.Repository)}#{row.Number}";
        Title = InboxViewerDisplay.Sanitize(row.Title);
        PriorityText = row.PinOrder.HasValue ? $"P{row.PriorityTier} · pin={row.PinOrder}" : $"P{row.PriorityTier}";
        PriorityBrush = row.PinOrder.HasValue || row.PriorityTier == 0
            ? PriorityP0Brush
            : row.PriorityTier == 1
                ? PriorityP1Brush
                : row.PriorityTier == 2
                    ? PriorityP2Brush
                    : PriorityDefaultBrush;

        var overlays = new List<string> { row.State.ToString() };
        if (row.SnoozedUntil > now)
            overlays.Add("snoozed");
        if (row.Recommendation == InboxRecommendation.Uncertain)
            overlays.Add("uncertain");
        if (row.State == InboxItemState.Watching)
            overlays.Add("parked");
        StateText = string.Join(" · ", overlays);
        StateBrush = row.State switch
        {
            InboxItemState.Active or InboxItemState.Launching => StateActiveBrush,
            InboxItemState.ShouldAddress or InboxItemState.AwaitingUser or InboxItemState.AutoClarify => StateReadyBrush,
            _ when !string.IsNullOrWhiteSpace(row.LastError) => StateFailedBrush,
            _ => StateMutedBrush
        };

        var kind = row.IsPullRequest ? "PR" : "Issue";
        var workerTag = row.ActiveEngagementId != null ? " · worker" : "";
        MetaText = $"{kind} · age {InboxViewerDisplay.Age(row.WaitingSince, now)} · pending={row.PendingSignalCount}{workerTag}";
        PlainRowText = InboxViewerDisplay.Row(row, now);
    }

    public InboxQueueRow Row { get; }
    public string Id { get; }
    public string RepoAndNumber { get; }
    public string Title { get; }
    public string PriorityText { get; }
    public IBrush PriorityBrush { get; }
    public string StateText { get; }
    public IBrush StateBrush { get; }
    public string MetaText { get; }
    public string PlainRowText { get; }
}
