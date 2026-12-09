// Licensed under the MIT License.

using PrCopilot.StateMachine;
using PrCopilot.UI.Services;

namespace PrCopilot.UI.Tests;

internal sealed class FakePrMonitorBackend : IPrMonitorBackend
{
    public string CurrentUser { get; set; } = "octocat";
    public List<UserPrInfo> UserPrs { get; set; } = [];
    public DateTimeOffset? RateLimitResetAt { get; set; }
    public int FetchUserCalls { get; private set; }
    public int FetchStatusCalls { get; private set; }
    public Func<string, string, int, CancellationToken, Task<PrStatus>>? AsyncStatusFactory { get; set; }
    public Func<string, string, int, PrStatus> StatusFactory { get; set; } =
        (owner, repo, number) => new PrStatus
        {
            Info = new PrInfo
            {
                Title = $"PR #{number}",
                Url = $"https://github.com/{owner}/{repo}/pull/{number}",
                HeadBranch = "feature",
                BaseBranch = "main",
                HeadSha = "abc123",
                Author = "octocat",
                State = "open"
            }
        };

    public List<string> MergedPrs { get; } = [];
    public List<string> RerunCalls { get; } = [];

    public Task<string> FetchCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        FetchUserCalls++;
        return Task.FromResult(CurrentUser);
    }

    public Task<List<UserPrInfo>> FetchUserPrsAsync(string user, CancellationToken cancellationToken = default) =>
        Task.FromResult(UserPrs);

    public Task<PrTargetReference> ResolveBarePrNumberAsync(int prNumber, CancellationToken cancellationToken = default) =>
        Task.FromResult(new PrTargetReference("owner", "repo", prNumber));

    public Task<PrStatus> FetchStatusAsync(string owner, string repo, int prNumber, string prAuthor, string currentUser,
        bool cleanUpThreads = true, CancellationToken cancellationToken = default)
    {
        FetchStatusCalls++;
        return AsyncStatusFactory != null
            ? AsyncStatusFactory(owner, repo, prNumber, cancellationToken)
            : Task.FromResult(StatusFactory(owner, repo, prNumber));
    }

    public Task<string> MergePrSquashAsync(string owner, string repo, int prNumber, CancellationToken cancellationToken = default)
    {
        MergedPrs.Add($"{owner}/{repo}#{prNumber}");
        return Task.FromResult($"Squash-merged {owner}/{repo}#{prNumber}.");
    }

    public Task<string> RerunFailedWorkflowsAsync(string owner, string repo, string headSha, CancellationToken cancellationToken = default)
    {
        RerunCalls.Add($"{owner}/{repo}@{headSha}");
        return Task.FromResult("Triggered rerun for 1 failed workflow.");
    }

    public Task<DateTimeOffset?> QueryRateLimitResetAsync(CancellationToken cancellationToken = default) =>
        Task.FromResult(RateLimitResetAt);
}
