// Licensed under the MIT License.

using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace PrCopilot.Viewer;

internal static class MonitorLogParser
{
    private static readonly string[] UserEmojis =
    [
        "🦊", "🐙", "🦉", "🐬", "🦁", "🐝", "🦋", "🐢", "🐳", "🦅",
        "🐺", "🦈", "🐘", "🦜", "🐧", "🦎", "🐌", "🦩", "🐸", "🦇"
    ];

    private static readonly ConcurrentDictionary<string, string> UserEmojiCache = new(StringComparer.Ordinal);

    public static string GetUserEmoji(string username) =>
        UserEmojiCache.GetOrAdd(username, static name =>
        {
            var hash = name.Aggregate(0, (acc, c) => acc + c);
            return UserEmojis[Math.Abs(hash) % UserEmojis.Length];
        });

    public static (string HeaderText, string? PrUrl, bool Loaded) TryReadHeader(string logFile, int prNumber)
    {
        var headerText = $"PR #{prNumber}";
        string? prUrl = null;
        if (!File.Exists(logFile))
            return (headerText, null, false);

        try
        {
            using var fs = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var sr = new StreamReader(fs, Encoding.UTF8);
            var firstLine = sr.ReadLine() ?? "";
            if (firstLine.Contains("http", StringComparison.Ordinal))
            {
                var urlMatch = Regex.Match(firstLine, @"(https?://\S+)");
                if (urlMatch.Success)
                    prUrl = urlMatch.Groups[1].Value;
                var pipeIdx = firstLine.IndexOf('|');
                headerText = pipeIdx > 0
                    ? firstLine[..pipeIdx].TrimStart('\uFEFF').Trim()
                    : firstLine.TrimStart('\uFEFF');
                return (headerText, prUrl, prUrl != null);
            }
        }
        catch
        {
        }

        return (headerText, prUrl, false);
    }

    public static bool ReadAndApply(string logFile, MonitorLogState state)
    {
        try
        {
            if (!File.Exists(logFile))
                return false;

            using var stream = new FileStream(logFile, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
            using var reader = new StreamReader(stream, Encoding.UTF8);
            var allLines = new List<string>();
            while (reader.ReadLine() is { } line)
                allLines.Add(line);
            return ApplyLines(state, allLines);
        }
        catch
        {
            return false;
        }
    }

    public static bool ApplyLines(MonitorLogState state, IReadOnlyList<string> allLines)
    {
        state.HadStatusUpdate = false;
        state.WasTruncated = false;

        if (allLines.Count < state.LastLineCount)
        {
            state.LastLineCount = 0;
            state.IsTerminal = false;
            state.TerminalState = "";
            state.TerminalDescription = "";
            state.NextCheckSeconds = null;
            state.WasTruncated = true;
        }

        if (allLines.Count <= state.LastLineCount)
            return false;

        var hadUpdate = false;
        for (var i = state.LastLineCount; i < allLines.Count; i++)
        {
            var line = allLines[i];
            if (string.IsNullOrWhiteSpace(line))
                continue;
            if (line.StartsWith("🔗", StringComparison.Ordinal) ||
                line.StartsWith("PR #", StringComparison.Ordinal) ||
                line.StartsWith('#') ||
                line[0] == '\uFEFF')
                continue;

            if (line.StartsWith("STATUS|", StringComparison.Ordinal))
            {
                if (TryParseStatus(line[7..], state))
                    hadUpdate = true;
                continue;
            }

            if (line.StartsWith("TERMINAL|", StringComparison.Ordinal))
            {
                try
                {
                    using var doc = JsonDocument.Parse(line[9..]);
                    var root = doc.RootElement;
                    state.TerminalState = root.TryGetProperty("state", out var st) ? st.GetString() ?? "" : "";
                    state.TerminalDescription = root.TryGetProperty("description", out var desc) ? desc.GetString() ?? "" : "";
                    state.IsTerminal = true;
                    state.NextCheckSeconds = null;
                }
                catch
                {
                }
                continue;
            }

            if (line.StartsWith("RESUMING|", StringComparison.Ordinal) ||
                line.StartsWith("ELICITED|", StringComparison.Ordinal))
            {
                state.IsTerminal = false;
                state.TerminalState = "";
                state.TerminalDescription = "";
                state.NextCheckSeconds = null;
                hadUpdate = true;
                continue;
            }

            if (line.StartsWith("STOPPED|", StringComparison.Ordinal))
            {
                state.IsTerminal = true;
                state.TerminalState = "stopped";
                state.TerminalDescription = line.Contains('|')
                    ? line[(line.LastIndexOf('|') + 1)..].Trim()
                    : "Monitoring stopped.";
                state.NextCheckSeconds = null;
                hadUpdate = true;
            }
        }

        state.LastLineCount = allLines.Count;
        state.HadStatusUpdate = hadUpdate;
        return hadUpdate;
    }

    private static bool TryParseStatus(string json, MonitorLogState state)
    {
        try
        {
            using var doc = JsonDocument.Parse(json);
            var root = doc.RootElement;

            try
            {
                if (root.TryGetProperty("checks", out var checks))
                {
                    state.HasChecks = true;
                    state.ChecksPassed = checks.GetProperty("passed").GetInt32();
                    state.ChecksFailed = checks.GetProperty("failed").GetInt32();
                    state.ChecksInProgress = checks.TryGetProperty("inProgress", out var ip) ? ip.GetInt32() : 0;
                    state.ChecksPending = checks.TryGetProperty("pending", out var pnd) ? pnd.GetInt32() : 0;
                    state.ChecksTotal = checks.GetProperty("total").GetInt32();

                    var failures = new List<MonitorCheckFailure>();
                    if (state.ChecksFailed > 0 && checks.TryGetProperty("failures", out var failuresArray))
                    {
                        foreach (var f in failuresArray.EnumerateArray())
                        {
                            var name = f.TryGetProperty("name", out var n) ? n.GetString() ?? "" : "";
                            var reason = f.TryGetProperty("reason", out var r) ? r.GetString() ?? "" : "";
                            var failUrl = f.TryGetProperty("url", out var u) ? u.GetString() : null;
                            failures.Add(new MonitorCheckFailure(name, reason, failUrl));
                        }
                    }
                    state.Failures = failures;
                }
            }
            catch
            {
            }

            try
            {
                if (root.TryGetProperty("approvals", out var approvals))
                {
                    state.HasApprovals = true;
                    var names = new List<string>();
                    foreach (var a in approvals.EnumerateArray())
                    {
                        var name = (a.TryGetProperty("name", out var n) ? n.GetString() : null) ?? "unknown";
                        names.Add($"{GetUserEmoji(name)} {name}");
                    }
                    state.Approvals = names;

                    var staleNames = new List<string>();
                    if (root.TryGetProperty("stale_approvals", out var staleApprovals))
                    {
                        foreach (var a in staleApprovals.EnumerateArray())
                        {
                            var name = (a.TryGetProperty("name", out var n) ? n.GetString() : null) ?? "unknown";
                            staleNames.Add(name);
                        }
                    }
                    state.StaleApprovals = staleNames;
                }
            }
            catch
            {
            }

            try
            {
                if (root.TryGetProperty("unresolved", out var unresolved))
                {
                    state.HasUnresolved = true;
                    var entries = new List<MonitorCommentEntry>();
                    foreach (var c in unresolved.EnumerateArray())
                    {
                        var author = c.GetProperty("author").GetString() ?? "unknown";
                        var summary = (c.TryGetProperty("summary", out var s) ? s.GetString() : null) ?? "";
                        var url = c.TryGetProperty("url", out var u) ? u.GetString() : null;
                        var id = c.TryGetProperty("id", out var tid) ? tid.GetString() : null;
                        entries.Add(new MonitorCommentEntry(author, GetUserEmoji(author), summary, url, id));
                    }
                    state.UnresolvedComments = entries;
                }
            }
            catch
            {
            }

            try
            {
                if (root.TryGetProperty("waiting_for_reply", out var waiting))
                {
                    state.HasWaitingForReply = true;
                    var entries = new List<MonitorCommentEntry>();
                    foreach (var c in waiting.EnumerateArray())
                    {
                        var author = c.GetProperty("author").GetString() ?? "unknown";
                        var summary = (c.TryGetProperty("summary", out var ws) ? ws.GetString() : null) ?? "";
                        var url = c.TryGetProperty("url", out var wu) ? wu.GetString() : null;
                        var id = c.TryGetProperty("id", out var tid) ? tid.GetString() : null;
                        entries.Add(new MonitorCommentEntry(author, GetUserEmoji(author), summary, url, id));
                    }
                    state.WaitingForReply = entries;
                }
            }
            catch
            {
            }

            if (root.TryGetProperty("timestamp", out var ts))
                state.LastUpdated = ts.GetString();

            state.NextCheckSeconds = root.TryGetProperty("next_check_seconds", out var ncs) ? ncs.GetInt32() : null;
            state.AfterHours = root.TryGetProperty("after_hours", out var ah) && ah.GetBoolean();
            return true;
        }
        catch
        {
            return false;
        }
    }
}
