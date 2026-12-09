// Licensed under the MIT License.

using PrCopilot.UI.Services;

namespace PrCopilot.UI.Tests;

internal sealed class FakeCopilotChatSession : ICopilotChatSession
{
    private readonly Func<string, Action<CopilotStreamUpdate>, Task<string>> _handler;

    public FakeCopilotChatSession(
        string sessionId,
        Func<string, Action<CopilotStreamUpdate>, Task<string>> handler)
    {
        SessionId = sessionId;
        _handler = handler;
    }

    public string SessionId { get; }
    public List<string> SentPrompts { get; } = [];
    public event Action<CopilotStreamUpdate>? StreamUpdated;

    public async Task<string> SendAsync(string prompt, CancellationToken cancellationToken = default)
    {
        SentPrompts.Add(prompt);
        var reply = await _handler(prompt, update => StreamUpdated?.Invoke(update));
        StreamUpdated?.Invoke(new CopilotStreamUpdate("idle", ""));
        return reply;
    }

    public Task AbortAsync(CancellationToken cancellationToken = default) => Task.CompletedTask;

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
