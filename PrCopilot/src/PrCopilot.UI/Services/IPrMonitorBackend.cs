// Licensed under the MIT License.

using PrCopilot.StateMachine;

namespace PrCopilot.UI.Services;

internal interface IPrMonitorBackend
{
    Task<string> FetchCurrentUserAsync(CancellationToken cancellationToken = default);
    Task<List<UserPrInfo>> FetchUserPrsAsync(string user, CancellationToken cancellationToken = default);
    Task<PrTargetReference> ResolveBarePrNumberAsync(int prNumber, CancellationToken cancellationToken = default);
    Task<PrStatus> FetchStatusAsync(string owner, string repo, int prNumber, string prAuthor, string currentUser, bool cleanUpThreads = true, CancellationToken cancellationToken = default);
    Task<string> MergePrSquashAsync(string owner, string repo, int prNumber, CancellationToken cancellationToken = default);
    Task<string> RerunFailedWorkflowsAsync(string owner, string repo, string headSha, CancellationToken cancellationToken = default);
    Task<DateTimeOffset?> QueryRateLimitResetAsync(CancellationToken cancellationToken = default);
}
