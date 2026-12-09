// Licensed under the MIT License.

using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class MonitorCommentViewModel
{
    public MonitorCommentViewModel(MonitorCommentEntry entry, int maxSummaryLength = 90)
    {
        Author = entry.Author;
        var summary = entry.Summary.Length > maxSummaryLength
            ? entry.Summary[..(maxSummaryLength - 3)] + "..."
            : entry.Summary;
        DisplayText = $"{entry.Emoji} {entry.Author}: {summary}";
        Url = entry.Url;
        ThreadId = entry.ThreadId;
    }

    public string Author { get; }
    public string DisplayText { get; }
    public string? Url { get; }
    public string? ThreadId { get; }
    public bool HasUrl => !string.IsNullOrWhiteSpace(Url);
    public bool HasThreadId => !string.IsNullOrWhiteSpace(ThreadId);
}
