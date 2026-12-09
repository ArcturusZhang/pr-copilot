// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal interface ICopilotSdkService : IAsyncDisposable
{
    Task<IReadOnlyList<CopilotModelOption>> GetModelsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default);

    Task<string> RunSingleTurnJsonAsync(
        string systemPrompt,
        string userPrompt,
        string? model = null,
        CancellationToken cancellationToken = default);

    Task<ICopilotChatSession> OpenChatSessionAsync(
        CopilotSessionRequest request,
        CancellationToken cancellationToken = default);
}
