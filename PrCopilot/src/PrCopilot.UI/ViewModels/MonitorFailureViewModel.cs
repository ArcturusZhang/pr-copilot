// Licensed under the MIT License.

using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class MonitorFailureViewModel
{
    public MonitorFailureViewModel(MonitorCheckFailure failure)
    {
        var name = failure.Name.Length > 60 ? failure.Name[..57] + "..." : failure.Name;
        var reason = failure.Reason.Length > 60 ? failure.Reason[..57] + "..." : failure.Reason;
        DisplayText = $"❌ {name}: {reason}";
        Url = failure.Url;
    }

    public string DisplayText { get; }
    public string? Url { get; }
    public bool HasUrl => !string.IsNullOrWhiteSpace(Url);
}
