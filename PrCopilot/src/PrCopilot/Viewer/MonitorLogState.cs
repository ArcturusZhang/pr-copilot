// Licensed under the MIT License.

namespace PrCopilot.Viewer;

internal sealed class MonitorLogState
{
    public string HeaderText { get; set; } = "";
    public string? PrUrl { get; set; }
    public bool HeaderLoaded { get; set; }

    public bool HasChecks { get; set; }
    public int ChecksPassed { get; set; }
    public int ChecksFailed { get; set; }
    public int ChecksInProgress { get; set; }
    public int ChecksPending { get; set; }
    public int ChecksTotal { get; set; }
    public IReadOnlyList<MonitorCheckFailure> Failures { get; set; } = [];

    public bool HasApprovals { get; set; }
    public IReadOnlyList<string> Approvals { get; set; } = [];
    public IReadOnlyList<string> StaleApprovals { get; set; } = [];

    public bool HasUnresolved { get; set; }
    public IReadOnlyList<MonitorCommentEntry> UnresolvedComments { get; set; } = [];

    public bool HasWaitingForReply { get; set; }
    public IReadOnlyList<MonitorCommentEntry> WaitingForReply { get; set; } = [];

    public string? LastUpdated { get; set; }
    public int? NextCheckSeconds { get; set; }
    public bool AfterHours { get; set; }

    public bool IsTerminal { get; set; }
    public string TerminalState { get; set; } = "";
    public string TerminalDescription { get; set; } = "";

    public int LastLineCount { get; set; }
    public bool WasTruncated { get; set; }
    public bool HadStatusUpdate { get; set; }
}
