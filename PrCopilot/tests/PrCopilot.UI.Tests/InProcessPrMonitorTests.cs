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

        var sdk = new FakeCopilotSdkService();
        using var vm = new MainWindowViewModel(
            new UiLaunchOptions { Mode = UiLaunchMode.ProfilePicker },
            discoverProfiles: () => [],
            discoverMonitors: () => [],
            sdkService: sdk,
            prBackend: backend,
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
            await vm.StartMonitoringAsync(null);
            Dispatcher.UIThread.RunJobs();

            Assert.Equal(2, vm.MonitoredPrs.Count);
            Assert.Equal("My PRs (2)", vm.MyPrsTabHeader);

            var list = window.FindControl<ListBox>("MonitorTabsList")!;
            Assert.Equal(2, list.ItemCount);

            // Wait briefly for initial polls to complete.
            await vm.MonitoredPrs[0].InProcessMonitor!.PollNowAsync();
            await vm.MonitoredPrs[1].InProcessMonitor!.PollNowAsync();
            Dispatcher.UIThread.RunJobs();

            // Left column shows meaningful PR titles, repo#number, and status badges.
            var firstItem = vm.MonitoredPrs[0];
            Assert.Equal("Replace Terminal.Gui with Avalonia", firstItem.PrTitle);
            Assert.Equal("ArcturusZhang/pr-copilot#101", firstItem.RepoAndNumber);
            Assert.Equal("Ready to merge", firstItem.StatusBadgeText);
            Assert.Equal(TerminalStateType.ApprovedCiGreen, firstItem.InProcessMonitor!.ActiveTerminal);
            Assert.Contains(firstItem.InProcessMonitor.ActionChoices, c => c.ActionKey == "merge_squash");

            var secondItem = vm.MonitoredPrs[1];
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
        }
    }
}
