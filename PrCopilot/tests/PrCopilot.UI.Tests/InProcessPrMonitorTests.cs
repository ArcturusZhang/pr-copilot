// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PrCopilot.StateMachine;
using PrCopilot.UI.Services;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI.Tests;

public class InProcessPrMonitorTests
{
    [Fact]
    public void PrTargetParserHandlesUrlsSlugsAndBareNumbers()
    {
        Assert.True(PrTargetParser.TryParseExplicit("https://github.com/ArcturusZhang/pr-copilot/pull/42", out var urlTarget));
        Assert.Equal("ArcturusZhang/pr-copilot#42", urlTarget!.DisplayKey);

        Assert.True(PrTargetParser.TryParseExplicit("Azure/azure-sdk-for-net#12345", out var slugTarget));
        Assert.Equal("Azure/azure-sdk-for-net#12345", slugTarget!.DisplayKey);

        Assert.True(PrTargetParser.TryParseBareNumber("#99", out var num1));
        Assert.Equal(99, num1);
        Assert.True(PrTargetParser.TryParseBareNumber("99", out var num2));
        Assert.Equal(99, num2);

        Assert.False(PrTargetParser.TryParseExplicit("not-a-pr", out _));
        Assert.False(PrTargetParser.TryParseBareNumber("not-a-pr", out _));
    }

    [AvaloniaFact]
    public async Task MasterDetailMyPrsMonitorsOpenPrsInProcessWithNativeActionsAndSdkOutput()
    {
        var merged = false;
        var backend = new FakePrMonitorBackend
        {
            CurrentUser = "octocat",
            UserPrs =
            [
                new UserPrInfo
                {
                    Owner = "ArcturusZhang",
                    Repo = "pr-copilot",
                    Number = 101,
                    Title = "Replace Terminal.Gui with Avalonia",
                    Url = "https://github.com/ArcturusZhang/pr-copilot/pull/101"
                },
                new UserPrInfo
                {
                    Owner = "Azure",
                    Repo = "azure-sdk-for-net",
                    Number = 202,
                    Title = "Fix provisioning retry policy",
                    Url = "https://github.com/Azure/azure-sdk-for-net/pull/202"
                }
            ],
            StatusFactory = (owner, repo, number) =>
            {
                if (number == 101)
                {
                    return new PrStatus
                    {
                        Info = new PrInfo
                        {
                            Title = "Replace Terminal.Gui with Avalonia",
                            Url = "https://github.com/ArcturusZhang/pr-copilot/pull/101",
                            HeadBranch = "avalonia-ui",
                            BaseBranch = "main",
                            HeadSha = "sha101",
                            Author = "octocat",
                            State = merged ? "closed" : "open",
                            IsMerged = merged
                        },
                        Checks = new CheckRunResult
                        {
                            Counts = new CheckRunCounts { Passed = 5, Total = 5 }
                        },
                        Reviews = new ReviewResult
                        {
                            Approvals = [new ReviewInfo { Author = "alice", State = "APPROVED" }]
                        }
                    };
                }

                return new PrStatus
                {
                    Info = new PrInfo
                    {
                        Title = "Fix provisioning retry policy",
                        Url = "https://github.com/Azure/azure-sdk-for-net/pull/202",
                        HeadBranch = "fix-retry",
                        BaseBranch = "main",
                        HeadSha = "sha202",
                        Author = "octocat",
                        State = "open"
                    },
                    Checks = new CheckRunResult
                    {
                        Counts = new CheckRunCounts { Passed = 3, Failed = 1, Total = 4 },
                        Failures = [new FailedCheckInfo { Name = "UnitTests", Conclusion = "failure", Url = "https://github.com/Azure/azure-sdk-for-net/runs/1" }]
                    }
                };
            }
        };

        var storePath = Path.Combine(Path.GetTempPath(), "pr-copilot-monitored-" + Guid.NewGuid().ToString("N") + ".json");
        var sdk = new FakeCopilotSdkService();
        using var vm = new MainWindowViewModel(
            new UiLaunchOptions { Mode = UiLaunchMode.ProfilePicker },
            discoverProfiles: () => [],
            discoverMonitors: () => [],
            sdkService: sdk,
            prBackend: backend,
            monitoredPrStore: new MonitoredPrStore(storePath),
            manageMonitorPidFiles: false);

        var confirmPrompts = new List<string>();
        vm.SetDialogHandlers(
            _ => Task.FromResult<InboxClarificationResolution?>(null),
            prompt =>
            {
                confirmPrompts.Add(prompt);
                return Task.FromResult(true);
            });

        var window = new MainWindow(vm, startTimers: false);
        window.Show();
        try
        {
            // Load My PRs populates both PRs as "Not monitored" with ZERO FetchStatusAsync calls!
            await vm.StartMonitoringAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, vm.MonitoredPrs.Count);
            Assert.Equal(0, backend.FetchStatusCalls);
            Assert.Equal(1, backend.FetchUserCalls);
            Assert.Equal("My PRs (0/2)", vm.MyPrsTabHeader);
            Assert.All(vm.MonitoredPrs, item =>
            {
                Assert.False(item.IsActivelyMonitored);
                Assert.Equal("Not monitored", item.StatusBadgeText);
            });

            // Left column search and Monitoring-only filters work cleanly.
            vm.PrFilterText = "provisioning";
            Assert.Single(vm.FilteredMonitoredPrs);
            Assert.Equal(202, vm.FilteredMonitoredPrs[0].PrNumber);
            vm.PrFilterText = "";
            Assert.Equal(2, vm.FilteredMonitoredPrs.Count);

            var list = window.FindControl<ListBox>("MonitorTabsList")!;
            Assert.Equal(2, list.ItemCount);

            // Selectively enable monitoring on PR #101 only; PR #202 stays unmonitored.
            var firstItem = vm.MonitoredPrs[0];
            var secondItem = vm.MonitoredPrs[1];
            firstItem.InProcessMonitor!.SetMonitoringEnabled(true, triggerImmediatePoll: false);
            await firstItem.InProcessMonitor.PollNowAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(1, backend.FetchStatusCalls);
            Assert.True(firstItem.IsActivelyMonitored);
            Assert.False(secondItem.IsActivelyMonitored);

            vm.ShowMonitoringOnly = true;
            Assert.Single(vm.FilteredMonitoredPrs);
            Assert.Equal(101, vm.FilteredMonitoredPrs[0].PrNumber);
            vm.ShowMonitoringOnly = false;

            // On-demand Check Once inspects PR #202 without enabling continuous monitoring.
            await secondItem.InProcessMonitor!.PollNowAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.False(secondItem.IsActivelyMonitored);

            // Left column shows meaningful PR titles, repo#number, and status badges.
            Assert.Equal("Replace Terminal.Gui with Avalonia", firstItem.PrTitle);
            Assert.Equal("ArcturusZhang/pr-copilot#101", firstItem.RepoAndNumber);
            Assert.Equal("Ready to merge", firstItem.StatusBadgeText);
            Assert.Equal(TerminalStateType.ApprovedCiGreen, firstItem.InProcessMonitor!.ActiveTerminal);
            Assert.Contains(firstItem.InProcessMonitor.ActionChoices, c => c.ActionKey == "merge_squash");

            Assert.Equal("Fix provisioning retry policy", secondItem.PrTitle);
            Assert.Equal("Azure/azure-sdk-for-net#202", secondItem.RepoAndNumber);
            Assert.Equal("1 CI failed", secondItem.StatusBadgeText);
            Assert.Equal(TerminalStateType.CiFailure, secondItem.InProcessMonitor!.ActiveTerminal);

            // Selecting PR #202 and running "Investigate CI failure" streams Copilot SDK output in-app.
            vm.SelectedMonitorTab = secondItem;
            Assert.True(vm.IsSelectedMonitorInProcess);
            var investigate = secondItem.InProcessMonitor.ActionChoices.First(c => c.ActionKey == "investigate_ci");
            await secondItem.InProcessMonitor.ExecuteActionChoiceAsync(investigate);
            Dispatcher.UIThread.RunJobs();

            Assert.Contains(secondItem.InProcessMonitor.AgentMessages, m => m.Role == "Assistant" && m.Content.Contains("Draft reply"));

            // Explicit single-PR add starts monitoring immediately and reuses cached username.
            await vm.StartMonitoringAsync("Azure/azure-sdk-for-net#202");
            Dispatcher.UIThread.RunJobs();
            Assert.True(secondItem.IsActivelyMonitored);
            Assert.Equal(1, backend.FetchUserCalls);

            // Executing "Squash Merge PR" on PR #101 confirms with user, merges via backend, and updates badge to Merged.
            merged = true;
            var mergeChoice = firstItem.InProcessMonitor.ActionChoices.First(c => c.ActionKey == "merge_squash");
            await firstItem.InProcessMonitor.ExecuteActionChoiceAsync(mergeChoice);
            Dispatcher.UIThread.RunJobs();

            Assert.Single(confirmPrompts);
            Assert.Equal(["ArcturusZhang/pr-copilot#101"], backend.MergedPrs);
            Assert.Equal("Merged", firstItem.StatusBadgeText);
        }
        finally
        {
            window.Close();
            try { File.Delete(storePath); } catch { }
        }
    }

    [AvaloniaFact]
    public async Task RateLimitPausesPollingUntilResetAndConcurrencyGateBoundsParallelFetches()
    {
        var now = new DateTimeOffset(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);
        var resetAt = now.AddMinutes(12);
        var activeFetches = 0;
        var maxObservedConcurrency = 0;
        var gate = new TaskCompletionSource(TaskCreationOptions.RunContinuationsAsynchronously);

        var backend = new FakePrMonitorBackend
        {
            RateLimitResetAt = resetAt,
            AsyncStatusFactory = async (owner, repo, number, ct) =>
            {
                var current = Interlocked.Increment(ref activeFetches);
                int prev;
                do { prev = maxObservedConcurrency; }
                while (current > prev && Interlocked.CompareExchange(ref maxObservedConcurrency, current, prev) != prev);
                try
                {
                    await gate.Task.WaitAsync(ct);
                    if (number == 1)
                        throw new InvalidOperationException("gh: HTTP 403 API rate limit exceeded for user ID 42");
                    return new PrStatus
                    {
                        Info = new PrInfo { Title = $"PR #{number}", Url = $"https://github.com/{owner}/{repo}/pull/{number}", State = "open" }
                    };
                }
                finally
                {
                    Interlocked.Decrement(ref activeFetches);
                }
            }
        };

        using var coordinator = new PrRateLimitCoordinator(maxConcurrentFetches: 2);
        var sdk = new FakeCopilotSdkService();
        await using var m1 = new InProcessPrMonitorViewModel("o", "r", 1, "octocat", backend, sdk, () => null,
            initialMonitoringEnabled: true, rateLimitCoordinator: coordinator, utcNow: () => now,
            dispatch: action => Dispatcher.UIThread.Post(action));
        await using var m2 = new InProcessPrMonitorViewModel("o", "r", 2, "octocat", backend, sdk, () => null,
            initialMonitoringEnabled: true, rateLimitCoordinator: coordinator, utcNow: () => now,
            dispatch: action => Dispatcher.UIThread.Post(action));
        await using var m3 = new InProcessPrMonitorViewModel("o", "r", 3, "octocat", backend, sdk, () => null,
            initialMonitoringEnabled: true, rateLimitCoordinator: coordinator, utcNow: () => now,
            dispatch: action => Dispatcher.UIThread.Post(action));

        var p1 = m1.PollNowAsync();
        var p2 = m2.PollNowAsync();
        var p3 = m3.PollNowAsync();
        await Task.Delay(50);
        Assert.True(maxObservedConcurrency <= 2, $"Expected max 2 concurrent fetches, observed {maxObservedConcurrency}.");

        gate.SetResult();
        await Task.WhenAll(p1, p2, p3);
        Dispatcher.UIThread.RunJobs();

        Assert.True(coordinator.IsRateLimited(now));
        Assert.Equal("Rate limited", m1.SidebarBadgeText);

        var callsBeforeTick = backend.FetchStatusCalls;
        m2.TickSchedule(now.AddMinutes(5));
        m3.TickSchedule(now.AddMinutes(5));
        Assert.Equal(callsBeforeTick, backend.FetchStatusCalls);

        Assert.False(coordinator.IsRateLimited(resetAt.AddSeconds(10)));
    }

    [AvaloniaFact]
    public void HeaderActionWrapPanelsAreNotConstrainedByAutoGridColumns()
    {
        var inboxView = new InboxView();
        var inboxWrap = inboxView.FindControl<WrapPanel>("HeaderActionsPanel")!;
        var inboxParentGrid = Assert.IsType<Grid>(inboxWrap.Parent);
        Assert.Empty(inboxParentGrid.ColumnDefinitions);

        var engageView = new EngageChatView();
        var engageWrap = engageView.FindControl<WrapPanel>("EngageActionsPanel")!;
        var engageParentGrid = Assert.IsType<Grid>(engageWrap.Parent);
        Assert.Empty(engageParentGrid.ColumnDefinitions);

        var prView = new InProcessPrMonitorView();
        var prWrap = prView.FindControl<WrapPanel>("PrHeaderActionsPanel")!;
        var prParentGrid = Assert.IsType<Grid>(prWrap.Parent);
        Assert.Empty(prParentGrid.ColumnDefinitions);
    }

    [AvaloniaFact]
    public async Task RepositoryFilterSortsByCountCombinesWithSearchAndSupportsBulkMonitorAndPause()
    {
        var storePath = Path.Combine(Path.GetTempPath(), "pr-copilot-repo-filter-" + Guid.NewGuid().ToString("N") + ".json");
        var prs = new List<UserPrInfo>
        {
            new() { Owner = "Beta", Repo = "tools", Number = 1, Title = "Beta fix", Url = "https://github.com/Beta/tools/pull/1" },
            new() { Owner = "Alpha", Repo = "sdk", Number = 2, Title = "Alpha feature", Url = "https://github.com/Alpha/sdk/pull/2" }
        };
        for (var i = 10; i < 22; i++)
        {
            prs.Add(new UserPrInfo
            {
                Owner = "Azure",
                Repo = "azure-sdk-for-net",
                Number = i,
                Title = $"SDK change {i}",
                Url = $"https://github.com/Azure/azure-sdk-for-net/pull/{i}"
            });
        }

        var backend = new FakePrMonitorBackend { CurrentUser = "octocat", UserPrs = prs };
        var sdk = new FakeCopilotSdkService();
        var store = new MonitoredPrStore(storePath);
        using var vm = new MainWindowViewModel(
            new UiLaunchOptions { Mode = UiLaunchMode.ProfilePicker },
            discoverProfiles: () => [],
            discoverMonitors: () => [],
            sdkService: sdk,
            prBackend: backend,
            monitoredPrStore: store,
            manageMonitorPidFiles: false);

        var confirmCalls = new List<string>();
        var approveConfirm = false;
        vm.SetDialogHandlers(
            _ => Task.FromResult<InboxClarificationResolution?>(null),
            prompt =>
            {
                confirmCalls.Add(prompt);
                return Task.FromResult(approveConfirm);
            });

        var window = new MainWindow(vm, startTimers: false);
        window.Show();
        try
        {
            await vm.StartMonitoringAsync(null);
            Dispatcher.UIThread.RunJobs();

            // Sorted: All (14), Azure/azure-sdk-for-net (12), Alpha/sdk (1), Beta/tools (1).
            Assert.Equal(4, vm.AvailableRepositories.Count);
            Assert.Equal("All repositories (14)", vm.AvailableRepositories[0].DisplayLabel);
            Assert.Equal("Azure/azure-sdk-for-net (12)", vm.AvailableRepositories[1].DisplayLabel);
            Assert.Equal("Alpha/sdk (1)", vm.AvailableRepositories[2].DisplayLabel);
            Assert.Equal("Beta/tools (1)", vm.AvailableRepositories[3].DisplayLabel);

            // Select Azure/azure-sdk-for-net (12 PRs > 10 threshold).
            vm.SelectedRepository = vm.AvailableRepositories[1];
            Assert.Equal(12, vm.FilteredMonitoredPrs.Count);
            Assert.True(vm.CanMonitorShown);
            Assert.False(vm.CanPauseShown);
            Assert.Equal("Monitor Shown (12)", vm.MonitorShownLabel);

            // Declining >10 confirmation starts 0 PRs.
            approveConfirm = false;
            Assert.Equal(0, await vm.MonitorShownAsync());
            Assert.Single(confirmCalls);
            Assert.Equal(0, vm.ActiveMonitorCount);

            // Narrow with search to 2 PRs (<=10) -> starts immediately with NO confirmation prompt!
            vm.PrFilterText = "change 1";
            Assert.Equal(10, vm.FilteredMonitoredPrs.Count);
            vm.PrFilterText = "change 2";
            Assert.Equal(2, vm.FilteredMonitoredPrs.Count);

            var started = await vm.MonitorShownAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, started);
            Assert.Single(confirmCalls); // still only 1 confirm from earlier >10 check
            Assert.Equal(2, vm.ActiveMonitorCount);
            Assert.False(vm.CanMonitorShown);
            Assert.True(vm.CanPauseShown);
            Assert.True(store.Contains("Azure/azure-sdk-for-net#20"));
            Assert.True(store.Contains("Azure/azure-sdk-for-net#21"));

            // Combine repo + Monitoring only.
            vm.PrFilterText = "";
            vm.ShowMonitoringOnly = true;
            Assert.Equal(2, vm.FilteredMonitoredPrs.Count);
            Assert.Equal("Azure/azure-sdk-for-net", vm.SelectedRepository?.Repository);

            // Pause Shown pauses the 2 monitored PRs and updates persistence.
            var paused = vm.PauseShown();
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(2, paused);
            Assert.Equal(0, vm.ActiveMonitorCount);
            Assert.Empty(vm.FilteredMonitoredPrs);
            Assert.False(store.Contains("Azure/azure-sdk-for-net#20"));

            // Selecting a repo and closing its only PR falls back to All repositories cleanly.
            vm.ShowMonitoringOnly = false;
            vm.SelectedRepository = vm.AvailableRepositories.First(r => r.Repository == "Beta/tools");
            Assert.Single(vm.FilteredMonitoredPrs);
            vm.CloseMonitorTab(vm.FilteredMonitoredPrs[0]);
            Assert.Null(vm.SelectedRepository?.Repository);
            Assert.Equal(13, vm.FilteredMonitoredPrs.Count);
        }
        finally
        {
            window.Close();
            try { File.Delete(storePath); } catch { }
        }
    }
}
