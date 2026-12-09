// Licensed under the MIT License.

using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI.Tests;

public class EngageChatViewModelTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pr-copilot-engage-chat-" + Guid.NewGuid().ToString("N"));

    public EngageChatViewModelTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [AvaloniaFact]
    public async Task EngageChatLoadsHandoffReportsLifecycleAndStreamsConversation()
    {
        var now = new DateTimeOffset(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);
        var profile = Path.Combine(_root, "profile");
        var sessionsRoot = Path.Combine(_root, "sessions");
        var managerSession = Path.Combine(sessionsRoot, Guid.NewGuid().ToString("D"));
        Directory.CreateDirectory(profile);
        Directory.CreateDirectory(managerSession);

        var account = new InboxAccount("github.com", "42", "octocat");
        var evidence = new InboxEvidence
        {
            Id = "github.com:owner/repo#55",
            Repository = "owner/repo",
            Number = 55,
            IsPullRequest = true,
            Title = "Add retry jitter",
            Url = "https://github.com/owner/repo/pull/55",
            Author = "alice",
            State = "open",
            Body = "Adds jitter to retries.",
            UpdatedAt = now,
            IsComplete = true
        };
        var item = new InboxItem
        {
            Id = evidence.Id,
            Version = 1,
            Generation = 1,
            Evidence = evidence,
            FirstSeenAt = now,
            LastSeenAt = now,
            State = InboxItemState.ShouldAddress
        };

        var reservation = InboxHandoffFiles.CreateReservation(profile, managerSession, item, now, "Focus on cancellation.");
        var engagement = await InboxHandoffFiles.WriteAsync(reservation, item, account, [], CancellationToken.None);

        var reportedStatuses = new List<InboxWorkerStatus>();
        var sdk = new FakeCopilotSdkService();

        await using var chat = new EngageChatViewModel(
            engagement,
            sdk,
            (request, _) =>
            {
                if (request.Operation == InboxRpcOperation.Report && request.Report != null)
                    reportedStatuses.Add(request.Report.Status);
                return Task.FromResult(new InboxRpcResponse { Success = true, Engagement = engagement });
            },
            () => "gpt-5",
            dispatch: action => Dispatcher.UIThread.Post(action));

        var hostWindow = new Avalonia.Controls.Window { Content = new EngageChatView { DataContext = chat } };
        hostWindow.Show();
        try
        {
            await chat.StartAsync();
            Dispatcher.UIThread.RunJobs();

            Assert.Equal("owner/repo#55", chat.TabTitle);
            Assert.Equal([InboxWorkerStatus.Active, InboxWorkerStatus.AwaitingUser], reportedStatuses);
            Assert.Equal(InboxWorkerStatus.AwaitingUser, chat.WorkerStatus);
            Assert.Contains(chat.Messages, m => m.Role == "Assistant" && m.Content.Contains("Draft reply"));
            Assert.Contains(chat.Messages, m => m.Role == "Tool" && m.Content.Contains("view"));

            chat.InputText = "Looks good, please refine comment 1.";
            await chat.SendUserMessageAsync();
            Dispatcher.UIThread.RunJobs();
            Assert.Contains(chat.Messages, m => m.Role == "User" && m.Content.Contains("refine comment 1"));

            await chat.MarkOutcomeAsync(InboxWorkerStatus.Completed, "Posted approved review.");
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(InboxWorkerStatus.Completed, chat.WorkerStatus);
            Assert.Equal(InboxWorkerStatus.Completed, reportedStatuses[^1]);
        }
        finally
        {
            hostWindow.Close();
        }
    }
}
