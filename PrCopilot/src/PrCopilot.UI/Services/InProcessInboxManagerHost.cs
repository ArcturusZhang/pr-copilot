// Licensed under the MIT License.

using System.Text.Json;
using PrCopilot.Inbox;

namespace PrCopilot.UI.Services;

internal sealed class InProcessInboxManagerHost : IAsyncDisposable
{
    private readonly string _profileDirectory;
    private readonly ICopilotSdkService _sdkService;
    private readonly Func<string?> _getSelectedModel;
    private readonly Action<string> _log;
    private readonly Action<InboxEngagement> _onOpenEngagement;
    private readonly Func<InboxClarificationPrompt, Task<InboxClarificationResolution?>>? _onClarificationNeeded;
    private readonly Func<IInboxGitHubClient> _createGitHubClient;

    private readonly SemaphoreSlim _lifecycleGate = new(1, 1);
    private CancellationTokenSource? _loopCts;
    private Task? _loopTask;
    private InboxHost? _host;
    private bool _disposed;

    public InProcessInboxManagerHost(
        string profileDirectory,
        ICopilotSdkService sdkService,
        Func<string?> getSelectedModel,
        Action<string> log,
        Action<InboxEngagement> onOpenEngagement,
        Func<InboxClarificationPrompt, Task<InboxClarificationResolution?>>? onClarificationNeeded = null,
        Func<IInboxGitHubClient>? createGitHubClient = null)
    {
        _profileDirectory = profileDirectory;
        _sdkService = sdkService;
        _getSelectedModel = getSelectedModel;
        _log = log;
        _onOpenEngagement = onOpenEngagement;
        _onClarificationNeeded = onClarificationNeeded;
        _createGitHubClient = createGitHubClient ?? (() => new InboxGitHubClient());
    }

    public bool IsOwningManager => _host is { IsClosed: false };

    public InboxCoordinator? OwnedCoordinator => _host is { IsClosed: false } ? _host.Coordinator : null;

    public async Task<bool> StartAsync(CancellationToken cancellationToken = default)
    {
        await _lifecycleGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_host is { IsClosed: false })
                return true;

            if (_host != null)
            {
                await StopCoreAsync().ConfigureAwait(false);
            }

            if (InboxManagerLauncher.IsManagerRunning(_profileDirectory))
            {
                _log("An external inbox manager already owns this profile; connected over RPC without duplicating it.");
                return false;
            }

            var github = _createGitHubClient();
            InboxAccount account;
            try
            {
                account = InboxStore.ReadStoredAccount(_profileDirectory);
            }
            catch (FileNotFoundException)
            {
                var hostName = InboxManagerLauncher.ResolveHost(_profileDirectory);
                account = await github.GetAccountAsync(hostName, cancellationToken).ConfigureAwait(false);
            }

            var optionsPath = Path.Combine(_profileDirectory, "options.json");
            var options = File.Exists(optionsPath)
                ? InboxJson.Deserialize<InboxOptions>(await File.ReadAllTextAsync(optionsPath, cancellationToken).ConfigureAwait(false))
                : new InboxOptions();
            options.Validate();

            var sessionFolder = CreateManagerSessionFolder();
            var store = new InboxStore(_profileDirectory, account);
            var coordinator = new InboxCoordinator(
                store,
                github,
                new InAppInboxWorkerLauncher(_onOpenEngagement),
                sessionFolder,
                options,
                autoGitHub: new InboxAutoReviewGitHub(),
                autoLauncher: new HeadlessInboxWorkerLauncher(
                    options.WorkerCommand,
                    InboxAutoGuardPlugin.Ensure(_profileDirectory),
                    options.EffectiveReviewSkill,
                    options.EffectiveRepoSkill),
                autoSettings: new InboxAutoReviewSettings(options, optionsPath));

            InboxHost host;
            try
            {
                host = new InboxHost(coordinator);
            }
            catch (IOException ex) when ((ex.HResult & 0xffff) is 32 or 33)
            {
                await coordinator.DisposeAsync().ConfigureAwait(false);
                _log("Another manager acquired the profile lock; connected over RPC.");
                return false;
            }

            try
            {
                host.Start();
            }
            catch
            {
                await host.DisposeAsync().ConfigureAwait(false);
                throw;
            }

            _host = host;
            _loopCts = new CancellationTokenSource();
            _loopTask = Task.Run(() => RunTriageLoopAsync(host, _loopCts.Token));
            _log($"Started in-process inbox manager for {account.Login}@{account.Host} (in-app Copilot SDK triage).");
            return true;
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    public async Task StopAsync()
    {
        await _lifecycleGate.WaitAsync().ConfigureAwait(false);
        try
        {
            await StopCoreAsync().ConfigureAwait(false);
        }
        finally
        {
            _lifecycleGate.Release();
        }
    }

    private async Task StopCoreAsync()
    {
        var cts = _loopCts;
        _loopCts = null;
        if (cts != null)
        {
            await cts.CancelAsync().ConfigureAwait(false);
            cts.Dispose();
        }

        var loop = _loopTask;
        _loopTask = null;
        if (loop != null)
        {
            try { await loop.ConfigureAwait(false); }
            catch (OperationCanceledException) { }
            catch { }
        }

        var host = _host;
        _host = null;
        if (host != null)
        {
            try { await host.DisposeAsync().ConfigureAwait(false); }
            catch { }
            _log("Stopped in-process inbox manager (queue preserved).");
        }
    }

    private async Task RunTriageLoopAsync(InboxHost host, CancellationToken cancellationToken)
    {
        string? lastRevision = null;
        var consecutiveErrors = 0;

        while (!cancellationToken.IsCancellationRequested && !host.IsClosed && host.Coordinator.IsRunning)
        {
            try
            {
                var work = await host.Coordinator.WaitForWorkAsync(
                    lastRevision,
                    cancellationToken,
                    waitForChange: lastRevision != null,
                    idleAfter: TimeSpan.FromMinutes(10)).ConfigureAwait(false);
                lastRevision = work.Revision;
                consecutiveErrors = 0;

                if (!work.IsRunning)
                    break;

                LogWorkUpdates(work);

                if (work.Triage.Count == 0)
                    continue;

                var autoClarifications = work.Triage.Where(p => !string.IsNullOrWhiteSpace(p.AutoReview)).ToList();
                var regularPackets = work.Triage.Where(p => string.IsNullOrWhiteSpace(p.AutoReview)).ToList();

                foreach (var packet in autoClarifications)
                    await HandleAutoClarificationAsync(host.Coordinator, packet, cancellationToken).ConfigureAwait(false);

                if (regularPackets.Count > 0)
                    await TriageBatchWithSdkAsync(host.Coordinator, regularPackets, cancellationToken).ConfigureAwait(false);
            }
            catch (OperationCanceledException) when (cancellationToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                consecutiveErrors++;
                _log($"Manager triage error: {ex.Message}");
                var delay = TimeSpan.FromSeconds(Math.Min(30, 5 * consecutiveErrors));
                try { await Task.Delay(delay, cancellationToken).ConfigureAwait(false); }
                catch (OperationCanceledException) { break; }
            }
        }
    }

    private void LogWorkUpdates(InboxWork work)
    {
        if (work.NewPollFailure)
            _log($"Sync warning: {work.PollError ?? "GitHub polling encountered an error."}");

        foreach (var item in work.NewAttention)
            _log($"Ready: {item.Repository}#{item.Number} — {item.Title}");

        foreach (var engagement in work.Engagements)
        {
            if (engagement.Auto)
            {
                var statusText = engagement.Status is InboxWorkerStatus.Launching or InboxWorkerStatus.Active
                    ? $"🤖 Auto review started: {engagement.Pull} {engagement.Url}"
                    : $"🤖 Auto review finished: {engagement.Pull} {engagement.Url}: {engagement.Summary}";
                _log(statusText);
            }
            else
            {
                _log($"Worker {engagement.Pull}: {engagement.Status} — {engagement.Summary}");
            }
        }
    }

    private async Task HandleAutoClarificationAsync(
        InboxCoordinator coordinator,
        InboxTriagePacket packet,
        CancellationToken cancellationToken)
    {
        if (_onClarificationNeeded == null)
        {
            _log($"Auto-review clarification needed for {packet.Repository}#{packet.Number}; releasing to Ready queue.");
            RecordHandToUserDecision(coordinator, packet, "Clarification needed from a human reviewer.");
            return;
        }

        _log($"Auto-review needs user input for {packet.Repository}#{packet.Number}...");
        var prompt = new InboxClarificationPrompt(
            packet.Id,
            packet.Version,
            packet.Repository,
            packet.Number,
            packet.Title,
            packet.Url,
            packet.AutoReview ?? "");

        var resolution = await _onClarificationNeeded(prompt).ConfigureAwait(false);
        cancellationToken.ThrowIfCancellationRequested();
        if (resolution == null)
        {
            _log($"Deferred auto-review clarification for {packet.Repository}#{packet.Number}.");
            return;
        }

        if (resolution.ReleaseForAutoReview)
        {
            coordinator.ReleaseAutoClarify(packet.Id, packet.Version, resolution.Instructions);
            _log($"Released {packet.Repository}#{packet.Number} for automatic re-review.");
        }
        else if (resolution.HandToReadyQueue)
        {
            RecordHandToUserDecision(coordinator, packet,
                string.IsNullOrWhiteSpace(resolution.Instructions)
                    ? "User chose to handle this auto-review clarification directly."
                    : resolution.Instructions!);
            _log($"Moved {packet.Repository}#{packet.Number} to your Ready queue.");
        }
    }

    private async Task TriageBatchWithSdkAsync(
        InboxCoordinator coordinator,
        IReadOnlyList<InboxTriagePacket> packets,
        CancellationToken cancellationToken)
    {
        var model = _getSelectedModel();
        var modelLabel = string.IsNullOrWhiteSpace(model) ? "default model" : model;
        _log($"Triaging {packets.Count} item(s) via Copilot SDK ({modelLabel})...");

        var userPrompt = InboxTriageResponseParser.BuildUserPrompt(packets);
        var rawReply = await _sdkService.RunSingleTurnJsonAsync(
            InboxTriageResponseParser.SystemPrompt,
            userPrompt,
            model,
            cancellationToken).ConfigureAwait(false);

        var decisionsJson = InboxTriageResponseParser.ExtractJsonArray(rawReply);
        var results = coordinator.TriageBatch(decisionsJson);
        var okCount = results.Count(r => r.Success);
        var failCount = results.Count - okCount;
        _log(failCount == 0
            ? $"Triaged {okCount} item(s) successfully."
            : $"Triaged {okCount} item(s); {failCount} failed ({string.Join("; ", results.Where(r => !r.Success).Select(r => r.Error).Take(3))}).");
    }

    private static void RecordHandToUserDecision(InboxCoordinator coordinator, InboxTriagePacket packet, string reason)
    {
        var decisionJson = InboxJson.Serialize(new[]
        {
            new
            {
                itemId = packet.Id,
                expectedVersion = packet.Version,
                decision = new InboxTriageDecision
                {
                    Recommendation = InboxRecommendation.ShouldAddress,
                    Summary = reason,
                    Reasons = [reason],
                    EvidenceUrls = [packet.Url],
                    Confidence = 1.0
                }
            }
        });
        coordinator.TriageBatch(decisionJson);
    }

    private static string CreateManagerSessionFolder()
    {
        var sessionsRoot = Path.Combine(
            Environment.GetFolderPath(Environment.SpecialFolder.UserProfile), ".copilot", "session-state");
        var folder = Path.Combine(sessionsRoot, Guid.NewGuid().ToString("D"));
        Directory.CreateDirectory(folder);
        return folder;
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        await StopAsync().ConfigureAwait(false);
        _lifecycleGate.Dispose();
    }
}
