// Licensed under the MIT License.

using System.Text;
using GitHub.Copilot;

namespace PrCopilot.UI.Services;

internal sealed class CopilotSdkChatSession : ICopilotChatSession
{
    private readonly CopilotSession _session;
    private readonly IDisposable _deltaSub;
    private readonly IDisposable _assistantSub;
    private readonly IDisposable _toolStartSub;
    private readonly IDisposable _toolCompleteSub;
    private readonly IDisposable _errorSub;
    private readonly SemaphoreSlim _sendGate = new(1, 1);
    private bool _disposed;

    public CopilotSdkChatSession(CopilotSession session, string sessionId)
    {
        _session = session;
        SessionId = sessionId;

        _deltaSub = _session.On<AssistantMessageDeltaEvent>(evt =>
        {
            if (!string.IsNullOrEmpty(evt.Data.DeltaContent))
                StreamUpdated?.Invoke(new CopilotStreamUpdate("delta", evt.Data.DeltaContent));
        });
        _assistantSub = _session.On<AssistantMessageEvent>(evt =>
        {
            if (!string.IsNullOrWhiteSpace(evt.Data.Content))
                StreamUpdated?.Invoke(new CopilotStreamUpdate("assistant", evt.Data.Content));
        });
        _toolStartSub = _session.On<ToolExecutionStartEvent>(evt =>
        {
            var title = !string.IsNullOrWhiteSpace(evt.Data.ToolTitle)
                ? evt.Data.ToolTitle
                : evt.Data.ToolName;
            if (!string.IsNullOrWhiteSpace(title))
                StreamUpdated?.Invoke(new CopilotStreamUpdate("tool_start", title));
        });
        _toolCompleteSub = _session.On<ToolExecutionCompleteEvent>(evt =>
        {
            var status = evt.Data.Success ? "completed" : $"failed: {evt.Data.Error?.Message ?? "error"}";
            StreamUpdated?.Invoke(new CopilotStreamUpdate("tool_complete", status));
        });
        _errorSub = _session.On<SessionErrorEvent>(evt =>
        {
            if (!string.IsNullOrWhiteSpace(evt.Data.Message))
                StreamUpdated?.Invoke(new CopilotStreamUpdate("error", evt.Data.Message));
        });
    }

    public string SessionId { get; }
    public event Action<CopilotStreamUpdate>? StreamUpdated;

    public async Task<string> SendAsync(string prompt, CancellationToken cancellationToken = default)
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        await _sendGate.WaitAsync(cancellationToken).ConfigureAwait(false);
        try
        {
            var streamed = new StringBuilder();
            void CaptureDelta(CopilotStreamUpdate update)
            {
                if (update.Kind == "delta")
                    streamed.Append(update.Text);
            }

            StreamUpdated += CaptureDelta;
            try
            {
                var reply = await _session.SendAndWaitAsync(
                    new MessageOptions { Prompt = prompt },
                    TimeSpan.FromMinutes(20),
                    cancellationToken).ConfigureAwait(false);
                var content = reply?.Data.Content;
                return !string.IsNullOrWhiteSpace(content) ? content : streamed.ToString();
            }
            finally
            {
                StreamUpdated -= CaptureDelta;
                StreamUpdated?.Invoke(new CopilotStreamUpdate("idle", ""));
            }
        }
        finally
        {
            _sendGate.Release();
        }
    }

    public async Task AbortAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed)
            return;
        try
        {
            await _session.AbortAsync(cancellationToken).ConfigureAwait(false);
        }
        catch
        {
        }
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        _deltaSub.Dispose();
        _assistantSub.Dispose();
        _toolStartSub.Dispose();
        _toolCompleteSub.Dispose();
        _errorSub.Dispose();
        try
        {
            await _session.DisposeAsync().ConfigureAwait(false);
        }
        catch
        {
        }
        _sendGate.Dispose();
    }
}
