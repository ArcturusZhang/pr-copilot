// Licensed under the MIT License.

#pragma warning disable GHCP001
using System.Globalization;
using System.Text.Json;
using System.Text.RegularExpressions;
using GitHub.Copilot;
using GitHub.Copilot.Rpc;
using Microsoft.Extensions.AI;

namespace PrCopilot.UI.Services;

internal sealed class CopilotSdkService : ICopilotSdkService
{
    private static readonly Regex ForcePushRegex = new(
        @"\bgit\b[^\r\n;|&]*\bpush\b[^\r\n;|&]*(\s--force\b|\s--force-with-lease\b|\s-f\b)",
        RegexOptions.IgnoreCase | RegexOptions.Compiled);

    private readonly SemaphoreSlim _clientGate = new(1, 1);
    private readonly SemaphoreSlim _modelsGate = new(1, 1);
    private CopilotClient? _client;
    private IReadOnlyList<CopilotModelOption>? _cachedModels;
    private bool _disposed;

    public async Task<IReadOnlyList<CopilotModelOption>> GetModelsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default)
    {
        if (!forceRefresh && _cachedModels is not null)
            return _cachedModels;

        await _modelsGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            if (!forceRefresh && _cachedModels is not null)
                return _cachedModels;

            var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
            var raw = await client.ListModelsAsync(cancellationToken).ConfigureAwait(false);
            _cachedModels = FilterAndFormatModels(raw.Select(m =>
                (m.Id, (string?)m.Name, m.Policy?.State, m.Billing?.Multiplier)));
            return _cachedModels;
        }
        finally
        {
            _modelsGate.Release();
        }
    }

    public async Task<string> RunSingleTurnJsonAsync(
        string systemPrompt,
        string userPrompt,
        string? model = null,
        CancellationToken cancellationToken = default)
    {
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
        var config = new SessionConfig
        {
            Model = string.IsNullOrWhiteSpace(model) ? null : model.Trim(),
            Streaming = false,
            AvailableTools = [],
            EnableSkills = false,
            EnableFileHooks = false,
            EnableConfigDiscovery = false,
            SystemMessage = new SystemMessageConfig
            {
                Mode = SystemMessageMode.Replace,
                Content = systemPrompt
            },
            OnPermissionRequest = (_, _) =>
                Task.FromResult(PermissionDecision.Reject("Triage sessions are pure JSON and cannot execute tools."))
        };

        await using var session = await client.CreateSessionAsync(config, cancellationToken).ConfigureAwait(false);
        var response = await session.SendAndWaitAsync(
            new MessageOptions { Prompt = userPrompt },
            TimeSpan.FromMinutes(5),
            cancellationToken).ConfigureAwait(false);
        if (string.IsNullOrWhiteSpace(response?.Data.Content))
            throw new InvalidOperationException("Copilot returned an empty response for the triage request.");
        return response.Data.Content;
    }

    public async Task<ICopilotChatSession> OpenChatSessionAsync(
        CopilotSessionRequest request,
        CancellationToken cancellationToken = default)
    {
        ArgumentNullException.ThrowIfNull(request);
        var client = await GetClientAsync(cancellationToken).ConfigureAwait(false);
        var workingDirectory = !string.IsNullOrWhiteSpace(request.WorkingDirectory) && Directory.Exists(request.WorkingDirectory)
            ? request.WorkingDirectory
            : Environment.GetFolderPath(Environment.SpecialFolder.UserProfile);

        var sessionId = string.IsNullOrWhiteSpace(request.SessionId)
            ? Guid.NewGuid().ToString("D")
            : request.SessionId;

        Func<PermissionRequest, PermissionInvocation, Task<PermissionDecision>> permissionHandler =
            (permRequest, _) => HandlePermissionAsync(permRequest, request);

        CopilotSession session;
        if (request.ResumeIfExists && !string.IsNullOrWhiteSpace(request.SessionId))
        {
            try
            {
                session = await client.ResumeSessionAsync(
                    sessionId,
                    new ResumeSessionConfig
                    {
                        Model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim(),
                        WorkingDirectory = workingDirectory,
                        Streaming = true,
                        EnableSkills = true,
                        Tools = request.CustomTools?.Cast<AIFunctionDeclaration>().ToList(),
                        SystemMessage = string.IsNullOrWhiteSpace(request.SystemPrompt)
                            ? null
                            : new SystemMessageConfig { Mode = SystemMessageMode.Append, Content = request.SystemPrompt },
                        OnPermissionRequest = permissionHandler
                    },
                    cancellationToken).ConfigureAwait(false);
                return new CopilotSdkChatSession(session, sessionId);
            }
            catch
            {
                // Fall back to creating a new session with this ID when no prior session history exists yet.
            }
        }

        session = await client.CreateSessionAsync(
            new SessionConfig
            {
                SessionId = sessionId,
                Name = request.Name,
                Model = string.IsNullOrWhiteSpace(request.Model) ? null : request.Model.Trim(),
                WorkingDirectory = workingDirectory,
                Streaming = true,
                EnableSkills = true,
                Tools = request.CustomTools?.Cast<AIFunctionDeclaration>().ToList(),
                SystemMessage = string.IsNullOrWhiteSpace(request.SystemPrompt)
                    ? null
                    : new SystemMessageConfig { Mode = SystemMessageMode.Append, Content = request.SystemPrompt },
                OnPermissionRequest = permissionHandler
            },
            cancellationToken).ConfigureAwait(false);

        return new CopilotSdkChatSession(session, sessionId);
    }

    internal static IReadOnlyList<CopilotModelOption> FilterAndFormatModels(
        IEnumerable<(string Id, string? Name, string? PolicyState, double? Multiplier)> rawModels) =>
        rawModels
            .Where(m => !string.IsNullOrWhiteSpace(m.Id) &&
                        !string.Equals(m.PolicyState, "disabled", StringComparison.OrdinalIgnoreCase))
            .GroupBy(m => m.Id, StringComparer.OrdinalIgnoreCase)
            .Select(g => g.First())
            .Select(m => new CopilotModelOption(
                m.Id,
                string.IsNullOrWhiteSpace(m.Name) ? m.Id : m.Name!,
                m.Multiplier is null ? null : $"{m.Multiplier.Value.ToString("0.##", CultureInfo.InvariantCulture)}x"))
            .ToArray();

    internal static bool IsProhibitedForcePush(string serializedRequest) =>
        ForcePushRegex.IsMatch(serializedRequest);

    private static async Task<PermissionDecision> HandlePermissionAsync(
        PermissionRequest permissionRequest,
        CopilotSessionRequest sessionRequest)
    {
        var serialized = "";
        try { serialized = JsonSerializer.Serialize(permissionRequest, permissionRequest.GetType()); }
        catch { }

        if (IsProhibitedForcePush(serialized))
            return PermissionDecision.Reject("Force-pushing is prohibited. Use regular git push only.");

        if (sessionRequest.AutoApproveSafeTools && permissionRequest is PermissionRequestRead)
            return PermissionDecision.ApproveOnce();

        if (sessionRequest.AutoApproveMutations)
            return PermissionDecision.ApproveOnce();

        if (sessionRequest.ConfirmActionAsync != null)
        {
            var summary = DescribePermission(permissionRequest, serialized);
            var approved = await sessionRequest.ConfirmActionAsync(summary).ConfigureAwait(false);
            return approved
                ? PermissionDecision.ApproveOnce()
                : PermissionDecision.Reject("User declined the requested action.");
        }

        return PermissionDecision.ApproveOnce();
    }

    private static string DescribePermission(PermissionRequest request, string serialized)
    {
        var kind = request.GetType().Name.Replace("PermissionRequest", "", StringComparison.Ordinal);
        if (serialized.Length > 400)
            serialized = serialized[..400] + "...";
        return $"Allow Copilot to perform {kind}?\n\n{serialized}";
    }

    private async Task<CopilotClient> GetClientAsync(CancellationToken cancellationToken)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (_client != null)
            return _client;

        await _clientGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            ObjectDisposedException.ThrowIf(_disposed, this);
            if (_client != null)
                return _client;

            var client = new CopilotClient(new CopilotClientOptions
            {
                Mode = CopilotClientMode.CopilotCli,
                UseLoggedInUser = true,
                WorkingDirectory = Environment.GetFolderPath(Environment.SpecialFolder.UserProfile)
            });
            await client.StartAsync(cancellationToken).ConfigureAwait(false);
            _client = client;
            return _client;
        }
        finally
        {
            _clientGate.Release();
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;

        var client = Interlocked.Exchange(ref _client, null);
        if (client != null)
        {
            try { await client.DisposeAsync().ConfigureAwait(false); }
            catch { }
        }

        _clientGate.Dispose();
        _modelsGate.Dispose();
    }
}
