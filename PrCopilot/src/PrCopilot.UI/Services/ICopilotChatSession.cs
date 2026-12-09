// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal interface ICopilotChatSession : IAsyncDisposable
{
    string SessionId { get; }
    event Action<CopilotStreamUpdate>? StreamUpdated;
    Task<string> SendAsync(string prompt, CancellationToken cancellationToken = default);
    Task AbortAsync(CancellationToken cancellationToken = default);
}
