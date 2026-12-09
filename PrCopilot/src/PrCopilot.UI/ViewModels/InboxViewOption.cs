// Licensed under the MIT License.

namespace PrCopilot.UI.ViewModels;

internal sealed record InboxViewOption(string Key, string Label)
{
    public static IReadOnlyList<InboxViewOption> All { get; } =
    [
        new("all", "All — parked, uncertain, history, snoozed"),
        new("ready", "Ready — should address, not snoozed"),
        new("triage", "Triage — needs triage"),
        new("active", "Active — current engagement"),
        new("watch", "Watch — parked / watching / waiting"),
        new("history", "History — done / dismissed"),
        new("snoozed", "Snoozed — deferred until deadline"),
        new("auto", "Auto — automatic reviews")
    ];

    public override string ToString() => Label;
}
