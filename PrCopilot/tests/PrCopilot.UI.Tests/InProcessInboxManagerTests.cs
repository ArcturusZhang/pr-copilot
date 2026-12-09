// Licensed under the MIT License.

using System.Text.Json;
using PrCopilot.Inbox;
using PrCopilot.UI.Services;

namespace PrCopilot.UI.Tests;

public class InProcessInboxManagerTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pr-copilot-inproc-mgr-" + Guid.NewGuid().ToString("N"));

    public InProcessInboxManagerTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void TriageResponseParserExtractsPlainAndFencedJsonArrays()
    {
        var plain = InboxTriageResponseParser.ExtractJsonArray("""[{"itemId":"a","expectedVersion":1}]""");
        Assert.StartsWith("[", plain);

        var fenced = InboxTriageResponseParser.ExtractJsonArray("Here are the decisions:\n```json\n[{\"itemId\":\"a\"}]\n```");
        Assert.Equal("[{\"itemId\":\"a\"}]", fenced);

        Assert.Throws<JsonException>(() => InboxTriageResponseParser.ExtractJsonArray("no json here"));
    }

    [Fact]
    public void SdkServiceFiltersModelsAndBlocksForcePush()
    {
        var filtered = CopilotSdkService.FilterAndFormatModels(
        [
            ("gpt-5", "GPT-5", "enabled", 1.0),
            ("gpt-5", "GPT-5 duplicate", "enabled", 1.0),
            ("disabled-model", "Disabled", "disabled", 2.0),
            ("claude-opus", "Claude Opus", null, 3.5)
        ]);

        Assert.Equal(2, filtered.Count);
        Assert.Equal("GPT-5 (1x)", filtered[0].DisplayLabel);
        Assert.Equal("Claude Opus (3.5x)", filtered[1].DisplayLabel);

        Assert.True(CopilotSdkService.IsProhibitedForcePush("{\"command\":\"git push --force origin main\"}"));
        Assert.True(CopilotSdkService.IsProhibitedForcePush("{\"command\":\"git push -f origin feat\"}"));
        Assert.True(CopilotSdkService.IsProhibitedForcePush("{\"command\":\"git push --force-with-lease\"}"));
        Assert.False(CopilotSdkService.IsProhibitedForcePush("{\"command\":\"git push origin feat\"}"));
    }

    [Fact]
    public async Task InProcessManagerRespectsExistingManagerLockWithoutDuplicating()
    {
        var lockPath = Path.Combine(_root, "manager.lock");
        using var externalLock = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

        var logs = new List<string>();
        await using var host = new InProcessInboxManagerHost(
            _root,
            new FakeCopilotSdkService(),
            () => null,
            logs.Add,
            _ => { });

        var owned = await host.StartAsync();

        Assert.False(owned);
        Assert.False(host.IsOwningManager);
        Assert.Contains(logs, l => l.Contains("external inbox manager", StringComparison.OrdinalIgnoreCase));
    }

    [Fact]
    public async Task InProcessManagerHostsCoordinatorAndTriagesItemsViaSdk()
    {
        var account = new InboxAccount("github.com", "42", "octocat");
        var now = DateTimeOffset.UtcNow;
        var evidence = new InboxEvidence
        {
            Id = "github.com:owner/repo#12",
            Repository = "owner/repo",
            Number = 12,
            IsPullRequest = true,
            Title = "Fix memory leak",
            Url = "https://github.com/owner/repo/pull/12",
            Author = "alice",
            State = "open",
            Body = "Please review.",
            UpdatedAt = now,
            IsComplete = true,
            Signals =
            [
                new InboxSignal
                {
                    Id = "sig-1",
                    Revision = "rev-1",
                    Kind = InboxSignalKind.PersonalMention,
                    Actor = "alice",
                    Target = "octocat",
                    CreatedAt = now,
                    Url = "https://github.com/owner/repo/pull/12#issuecomment-1",
                    Body = "@octocat please take a look"
                }
            ]
        };

        using (var seedStore = new InboxStore(_root, account))
            seedStore.UpsertEvidence(evidence, now);

        var triaged = new TaskCompletionSource<bool>(TaskCreationOptions.RunContinuationsAsynchronously);
        var sdk = new FakeCopilotSdkService
        {
            JsonHandler = (_, _, _) =>
            {
                triaged.TrySetResult(true);
                return Task.FromResult(InboxJson.Serialize(new[]
                {
                    new
                    {
                        itemId = evidence.Id,
                        expectedVersion = 1L,
                        decision = new InboxTriageDecision
                        {
                            Recommendation = InboxRecommendation.ShouldAddress,
                            Summary = "Direct mention from alice requesting review.",
                            Reasons = ["Direct mention by alice."],
                            EvidenceUrls = [evidence.Url],
                            Confidence = 0.95
                        }
                    }
                }));
            }
        };

        var logs = new List<string>();
        await using var host = new InProcessInboxManagerHost(
            _root,
            sdk,
            () => "gpt-5",
            logs.Add,
            _ => { },
            createGitHubClient: () => new IdleGitHubClient(account));

        var owned = await host.StartAsync();
        Assert.True(owned);
        Assert.True(host.IsOwningManager);

        await triaged.Task.WaitAsync(TimeSpan.FromSeconds(10));

        // Wait briefly for TriageBatch to record into the store.
        var deadline = DateTimeOffset.UtcNow.AddSeconds(5);
        InboxItem? updated = null;
        while (DateTimeOffset.UtcNow < deadline)
        {
            updated = host.OwnedCoordinator!.GetItem(evidence.Id);
            if (updated.State == InboxItemState.ShouldAddress)
                break;
            await Task.Delay(50);
        }

        Assert.NotNull(updated);
        Assert.Equal(InboxItemState.ShouldAddress, updated!.State);
        Assert.Contains(logs, l => l.Contains("Triaged 1 item(s) successfully.", StringComparison.Ordinal));

        await host.StopAsync();
        Assert.False(host.IsOwningManager);
    }

    private sealed class IdleGitHubClient(InboxAccount account) : IInboxGitHubClient
    {
        public Task<InboxAccount> GetAccountAsync(string host, CancellationToken cancellationToken) => Task.FromResult(account);

        public Task<InboxNotificationPage> GetNotificationsAsync(InboxAccount acc, DateTimeOffset? since,
            string? pageUrl, string? lastModified, CancellationToken cancellationToken) =>
            Task.FromResult(new InboxNotificationPage { NotModified = true, PollIntervalSeconds = 300 });

        public Task<InboxEvidence> GetEvidenceAsync(InboxAccount acc, InboxNotification notification, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<InboxEvidence> RefreshEvidenceAsync(InboxAccount acc, InboxEvidence existing, CancellationToken cancellationToken) =>
            Task.FromResult(existing);

        public Task<InboxEvidence> GetPullRequestEvidenceAsync(InboxAccount acc, string repository, int number, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
