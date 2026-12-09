// Licensed under the MIT License.

using System.Text.Json;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI.Tests;

public class MonitorWindowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pr-copilot-ui-monitor-" + Guid.NewGuid().ToString("N"));
    private readonly string _logFile;
    private readonly string _triggerFile;
    private readonly string _debugFile;

    public MonitorWindowTests()
    {
        Directory.CreateDirectory(_dir);
        _logFile = Path.Combine(_dir, "pr.log");
        _triggerFile = Path.Combine(_dir, "pr.trigger");
        _debugFile = Path.Combine(_dir, "pr.debug.log");
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [AvaloniaFact]
    public void RendersStatusSectionsAndWritesTriggersForActions()
    {
        var status = new
        {
            checks = new
            {
                passed = 2,
                failed = 1,
                inProgress = 0,
                pending = 0,
                total = 3,
                failures = new[] { new { name = "build", reason = "test failed", url = "https://github.com/o/r/runs/1" } }
            },
            approvals = new[] { new { name = "alice" } },
            stale_approvals = new[] { new { name = "bob" } },
            unresolved = new[] { new { author = "carol", summary = "Please rename", url = "https://github.com/o/r/pull/7#discussion_r1" } },
            waiting_for_reply = new[] { new { author = "dave", summary = "Replied", url = "https://github.com/o/r/pull/7#discussion_r2", id = "PRRT_42" } },
            next_check_seconds = 60,
            after_hours = false,
            timestamp = "12:00 PM"
        };
        File.WriteAllLines(_logFile,
        [
            "#7 - Fix widget | https://github.com/o/r/pull/7",
            "STATUS|" + JsonSerializer.Serialize(status)
        ]);

        var now = new DateTime(2026, 4, 15, 12, 0, 0);
        using var vm = new MonitorViewModel(7, _logFile, _triggerFile, _debugFile, managePidFile: true,
            dispatch: action => Dispatcher.UIThread.Post(action), now: () => now);
        var window = new MonitorWindow(vm, startPolling: false);
        window.Show();
        try
        {
            Assert.True(File.Exists(_logFile + ".viewer.pid"));
            Assert.Equal("🔗 #7 - Fix widget", vm.HeaderText);
            Assert.Equal("https://github.com/o/r/pull/7", vm.PrUrl);
            Assert.Equal("CI (2/3)", vm.CiTitle);
            Assert.Single(vm.Failures);
            Assert.Equal("Approvals (1)", vm.ApprovalsTitle);
            Assert.True(vm.HasStaleApprovals);
            Assert.Single(vm.UnresolvedComments);
            Assert.Single(vm.WaitingForReply);
            Assert.True(vm.CanCheckNow);

            vm.TriggerWaitingAction(vm.WaitingForReply[0]);
            Assert.Equal("ACTION|PRRT_42", File.ReadAllText(_triggerFile));

            vm.CheckNow();
            Assert.False(vm.CanCheckNow);
            Assert.Contains("Check requested", vm.StatusText);
        }
        finally
        {
            window.Close();
        }

        Assert.False(File.Exists(_logFile + ".viewer.pid"));
    }

    [AvaloniaFact]
    public void StoppedLineTriggersCloseAfterFiveSecondsAndResumingClearsTerminal()
    {
        var now = new DateTime(2026, 4, 15, 12, 0, 0);
        File.WriteAllLines(_logFile, ["TERMINAL|{\"state\":\"ci_failure\",\"description\":\"CI failed\"}"]);

        using var vm = new MonitorViewModel(7, _logFile, _triggerFile, now: () => now);
        var closed = false;
        vm.CloseRequested += () => closed = true;

        Assert.Contains("CI failed", vm.StatusText);
        Assert.False(vm.IsCheckNowVisible);

        File.AppendAllLines(_logFile, ["RESUMING|12:01 PM|Back to polling"]);
        vm.PollOnce();
        Assert.True(vm.IsCheckNowVisible);

        File.AppendAllLines(_logFile, ["STOPPED|12:02 PM|PR merged"]);
        vm.PollOnce();
        Assert.Contains("PR merged", vm.StatusText);
        Assert.False(closed);

        now = now.AddSeconds(6);
        vm.PollOnce();
        Assert.True(closed);
    }

    [AvaloniaFact]
    public void AfterHoursShowsExtendButtonAndWritesExtendTrigger()
    {
        var status = new
        {
            checks = new { passed = 1, failed = 0, total = 1 },
            next_check_seconds = 3600,
            after_hours = true,
            timestamp = "11:00 PM"
        };
        File.WriteAllLines(_logFile, ["STATUS|" + JsonSerializer.Serialize(status)]);

        using var vm = new MonitorViewModel(7, _logFile, _triggerFile);
        Assert.True(vm.IsExtendVisible);

        vm.ExtendAfterHours();
        Assert.False(vm.IsExtendVisible);
        Assert.StartsWith("EXTEND|", File.ReadAllText(_triggerFile));
    }
}
