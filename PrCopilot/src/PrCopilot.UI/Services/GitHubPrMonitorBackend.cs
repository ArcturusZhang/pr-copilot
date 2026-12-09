// Licensed under the MIT License.

using System.Globalization;
using System.Text.Json;
using PrCopilot.StateMachine;

namespace PrCopilot.UI.Services;

internal sealed class GitHubPrMonitorBackend : IPrMonitorBackend
{
    private readonly SemaphoreSlim _userGate = new(1, 1);
    private string? _cachedUser;

    public async Task<string> FetchCurrentUserAsync(CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_cachedUser))
            return _cachedUser;

        await _userGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!string.IsNullOrWhiteSpace(_cachedUser))
                return _cachedUser;

            var user = await PrStatusFetcher.FetchCurrentUserAsync().ConfigureAwait(false);
            if (!string.IsNullOrWhiteSpace(user))
                _cachedUser = user;
            return user;
        }
        finally
        {
            _userGate.Release();
        }
    }

    public Task<List<UserPrInfo>> FetchUserPrsAsync(string user, CancellationToken cancellationToken = default) =>
        PrStatusFetcher.FetchUserPrsAsync(user);

    public async Task<PrTargetReference> ResolveBarePrNumberAsync(int prNumber, CancellationToken cancellationToken = default)
    {
        var (success, output) = await GitHubCliExecutor.RunGhAsync($"pr view {prNumber} --json url --jq .url")
            .ConfigureAwait(false);
        if (success && PrTargetParser.TryParseExplicit(output, out var parsed) && parsed != null)
            return parsed;
        throw new InvalidOperationException(
            $"Could not resolve PR #{prNumber} from the current directory. Enter a full PR URL or owner/repo#{prNumber}.");
    }

    public Task<PrStatus> FetchStatusAsync(
        string owner,
        string repo,
        int prNumber,
        string prAuthor,
        string currentUser,
        bool cleanUpThreads = true,
        CancellationToken cancellationToken = default) =>
        PrStatusFetcher.FetchStatusAsync(owner, repo, prNumber, prAuthor, currentUser, cleanUpThreads);

    public async Task<string> MergePrSquashAsync(string owner, string repo, int prNumber, CancellationToken cancellationToken = default)
    {
        var (success, output) = await GitHubCliExecutor.MergePrAsync(owner, repo, prNumber, "")
            .ConfigureAwait(false);
        if (!success)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(output) ? "gh pr merge failed." : output.Trim());
        return string.IsNullOrWhiteSpace(output) ? $"Squash-merged {owner}/{repo}#{prNumber}." : output.Trim();
    }

    public async Task<string> RerunFailedWorkflowsAsync(string owner, string repo, string headSha, CancellationToken cancellationToken = default)
    {
        var (ok, runsJson) = await GitHubCliExecutor.RunGhAsync(
            $"api \"repos/{owner}/{repo}/actions/runs?head_sha={headSha}&per_page=50\" --jq \"[.workflow_runs[] | select(.conclusion == \\\"failure\\\" or .conclusion == \\\"cancelled\\\") | .id]\"")
            .ConfigureAwait(false);
        if (!ok)
            throw new InvalidOperationException(string.IsNullOrWhiteSpace(runsJson) ? "Could not query GitHub Actions runs." : runsJson.Trim());

        using var doc = JsonDocument.Parse(string.IsNullOrWhiteSpace(runsJson) ? "[]" : runsJson);
        var ids = doc.RootElement.EnumerateArray().Select(e => e.GetInt64()).Distinct().ToList();
        if (ids.Count == 0)
            return "No failed GitHub Actions workflow runs found for this commit (check if failures are on an external CI provider like Azure DevOps).";

        var rerunCount = 0;
        var errors = new List<string>();
        foreach (var runId in ids)
        {
            var (rerunOk, rerunOutput) = await GitHubCliExecutor.RunGhAsync(
                $"run rerun {runId} --repo {owner}/{repo} --failed").ConfigureAwait(false);
            if (rerunOk)
                rerunCount++;
            else
                errors.Add($"run {runId}: {rerunOutput.Trim()}");
        }

        return errors.Count == 0
            ? $"Triggered rerun for {rerunCount} failed GitHub Actions workflow run(s)."
            : $"Triggered rerun for {rerunCount} run(s); errors: {string.Join("; ", errors)}";
    }

    public async Task<DateTimeOffset?> QueryRateLimitResetAsync(CancellationToken cancellationToken = default)
    {
        try
        {
            var (ok, output) = await GitHubCliExecutor.RunGhAsync("api rate_limit --jq .resources.core.reset")
                .ConfigureAwait(false);
            if (ok && long.TryParse(output.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var epoch) && epoch > 0)
                return DateTimeOffset.FromUnixTimeSeconds(epoch);
        }
        catch
        {
        }
        return null;
    }
}
