// Licensed under the MIT License.

using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PrCopilot.Inbox;
using PrCopilot.Services;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI.Tests;

public class MainWindowTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "pr-copilot-ui-main-" + Guid.NewGuid().ToString("N"));
    private readonly DateTimeOffset _now = new(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);

    public MainWindowTests()
    {
        Directory.CreateDirectory(_dir);
    }

    public void Dispose()
    {
        try { Directory.Delete(_dir, recursive: true); } catch { }
    }

    [AvaloniaFact]
    public void UnifiedShellDiscoversActiveMonitorsAndRoutesExternalActivations()
    {
        var log1 = Path.Combine(_dir, "pr1.log");
        var trig1 = Path.Combine(_dir, "pr1.trigger");
        var log2 = Path.Combine(_dir, "pr2.log");
        var trig2 = Path.Combine(_dir, "pr2.trigger");
        File.WriteAllText(log1, "#1 - First PR | https://github.com/o/r/pull/1\n");
        File.WriteAllText(log2, "#2 - Second PR | https://github.com/o/r/pull/2\n");

        var profileA = @"C:\profiles\github.com\42";
        var profileB = @"C:\profiles\ghe.example.com\99";
        var discoveredEntries = new List<MonitorRegistryEntry>
        {
            new()
            {
                Key = MonitorRegistry.KeyForLogFile(log1),
                PrNumber = 1,
                Repo = "r",
                LogFile = log1,
                TriggerFile = trig1,
                ServerPid = 5001,
                StartedAt = _now
            }
        };

        using var vm = new MainWindowViewModel(
            new UiLaunchOptions { Mode = UiLaunchMode.Inbox, ProfileDirectory = profileA },
            discoverProfiles: () =>
            [
                new DiscoveredProfile("github.com", "42", profileA, true, false),
                new DiscoveredProfile("ghe.example.com", "99", profileB, true, false)
            ],
            validateProfile: p => p,
            createInboxViewModel: p => CreateStubInboxVm(p),
            createMonitorViewModel: (pr, log, trig, dbg, managePid) =>
                new MonitorViewModel(pr, log, trig, dbg, managePidFile: managePid,
                    dispatch: action => Dispatcher.UIThread.Post(action)),
            discoverMonitors: () => discoveredEntries,
            manageMonitorPidFiles: true);

        var window = new MainWindow(vm, startTimers: false);
        window.Show();
        try
        {
            // Starts on GitHub Inbox with profileA loaded, while PR #1 was discovered in My PRs.
            Assert.Equal(MainWindowViewModel.InboxTabIndex, vm.SelectedTopTabIndex);
            Assert.True(vm.HasActiveInbox);
            Assert.Equal(profileA, vm.ActiveInbox!.ProfileDirectory);
            Assert.Single(vm.MonitoredPrs);
            Assert.Equal("My PRs (1)", vm.MyPrsTabHeader);
            Assert.True(File.Exists(log1 + ".viewer.pid"));

            // External activation for PR #2 switches to My PRs and attaches PR #2 without duplicating PR #1.
            window.HandleExternalActivation(new UiActivationRequest
            {
                Kind = "monitor",
                PrNumber = 2,
                LogFile = log2,
                TriggerFile = trig2
            });
            Assert.Equal(MainWindowViewModel.MyPrsTabIndex, vm.SelectedTopTabIndex);
            Assert.Equal(2, vm.MonitoredPrs.Count);
            Assert.Equal(2, vm.SelectedMonitorTab!.PrNumber);
            Assert.True(File.Exists(log2 + ".viewer.pid"));

            // Duplicate activation for PR #1 focuses existing tab instead of adding a third.
            window.HandleExternalActivation(new UiActivationRequest
            {
                Kind = "monitor",
                PrNumber = 1,
                LogFile = log1,
                TriggerFile = trig1
            });
            Assert.Equal(2, vm.MonitoredPrs.Count);
            Assert.Equal(1, vm.SelectedMonitorTab!.PrNumber);

            // Closing PR #1 cleans up its PID file and suppresses auto-resurrection on background discovery.
            var tab1 = vm.SelectedMonitorTab!;
            vm.CloseMonitorTab(tab1);
            Assert.False(File.Exists(log1 + ".viewer.pid"));
            Assert.Single(vm.MonitoredPrs);
            vm.DiscoverActiveMonitors();
            Assert.Single(vm.MonitoredPrs);

            // Explicit refresh re-attaches active dismissed monitor.
            vm.DiscoverActiveMonitors(includeDismissed: true);
            Assert.Equal(2, vm.MonitoredPrs.Count);

            // External activation for another Inbox profile switches back to GitHub Inbox tab.
            window.HandleExternalActivation(new UiActivationRequest
            {
                Kind = "inbox",
                ProfileDirectory = profileB
            });
            Assert.Equal(MainWindowViewModel.InboxTabIndex, vm.SelectedTopTabIndex);
            Assert.Equal(profileB, vm.ActiveInbox!.ProfileDirectory);

            // Switching profile inline shows the ProfilePickerView without closing the window.
            vm.SwitchInboxProfile();
            Assert.Null(vm.ActiveInbox);
            Assert.True(vm.ShowProfilePicker);
        }
        finally
        {
            window.Close();
        }

        // Closing MainWindow cleans up remaining monitor PID files.
        Assert.False(File.Exists(log1 + ".viewer.pid"));
        Assert.False(File.Exists(log2 + ".viewer.pid"));
    }

    [AvaloniaFact]
    public async Task MonitorLaunchModeAutoLoadsSingleInboxProfileAndSupportsCliStart()
    {
        var log = Path.Combine(_dir, "pr10.log");
        var trig = Path.Combine(_dir, "pr10.trigger");
        var now = new DateTime(2026, 4, 15, 12, 0, 0);
        File.WriteAllLines(log, ["#10 - Ship it | https://github.com/o/r/pull/10"]);

        var launchedTargets = new List<string?>();
        var onlyProfile = @"C:\profiles\github.com\42";

        using var vm = new MainWindowViewModel(
            new UiLaunchOptions { Mode = UiLaunchMode.Monitor, PrNumber = 10, LogFile = log, TriggerFile = trig },
            discoverProfiles: () => [new DiscoveredProfile("github.com", "42", onlyProfile, true, false)],
            createInboxViewModel: p => CreateStubInboxVm(p),
            createMonitorViewModel: (pr, l, t, d, managePid) =>
                new MonitorViewModel(pr, l, t, d, managePidFile: managePid, now: () => now),
            discoverMonitors: () => [],
            launchPrMonitor: (target, _, _) =>
            {
                launchedTargets.Add(target);
                return Task.CompletedTask;
            },
            manageMonitorPidFiles: false);

        Assert.Equal(MainWindowViewModel.MyPrsTabIndex, vm.SelectedTopTabIndex);
        Assert.Single(vm.MonitoredPrs);
        Assert.True(vm.HasActiveInbox);
        Assert.Equal(onlyProfile, vm.ActiveInbox!.ProfileDirectory);

        await vm.StartMonitoringAsync(null);
        await vm.StartMonitoringAsync("https://github.com/o/r/pull/99");
        Assert.Equal([null, "https://github.com/o/r/pull/99"], launchedTargets);

        // When PR #10 stops and 5 seconds pass, only its sub-tab closes.
        File.AppendAllLines(log, ["STOPPED|12:00 PM|PR merged"]);
        vm.PollMonitors();
        Assert.Single(vm.MonitoredPrs);

        now = now.AddSeconds(6);
        vm.PollMonitors();
        Assert.Empty(vm.MonitoredPrs);
        Assert.True(vm.HasNoMonitoredPrs);
    }

    private InboxViewModel CreateStubInboxVm(string profileDirectory) => new(
        profileDirectory,
        (_, _) => Task.FromResult(new InboxRpcResponse
        {
            Success = true,
            Snapshot = new InboxSnapshot
            {
                Account = new InboxAccount("github.com", "42", "reviewer"),
                ProfileDirectory = profileDirectory,
                ManagerSessionFolder = @"C:\sessions\manager",
                IsRunning = true,
                GeneratedAt = _now,
                Offset = 0,
                TotalCount = 0,
                Items = [],
                Engagements = [],
                Poll = new InboxPollState { ImportedCount = 0, LastSuccessAt = _now, Coverage = "Synced" }
            }
        }),
        dispatch: action => Dispatcher.UIThread.Post(action),
        utcNow: () => _now);
}
