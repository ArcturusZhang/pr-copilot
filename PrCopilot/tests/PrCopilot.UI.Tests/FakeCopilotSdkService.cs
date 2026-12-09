// Licensed under the MIT License.

using PrCopilot.UI.Services;

namespace PrCopilot.UI.Tests;

internal sealed class FakeCopilotSdkService : ICopilotSdkService
{
    public IReadOnlyList<CopilotModelOption> Models { get; set; } =
    [
        new("gpt-5", "GPT-5", "1x"),
        new("claude-sonnet-4.5", "Claude Sonnet 4.5", "1x")
    ];

    public Func<string, string, string?, Task<string>> JsonHandler { get; set; } =
        (_, _, _) => Task.FromResult("[]");

    public Func<CopilotSessionRequest, ICopilotChatSession> SessionFactory { get; set; } =
        request => new FakeCopilotChatSession(
            request.SessionId ?? Guid.NewGuid().ToString("D"),
            (prompt, emit) =>
            {
                emit(new CopilotStreamUpdate("tool_start", "view"));
                emit(new CopilotStreamUpdate("tool_complete", "completed"));
                emit(new CopilotStreamUpdate("delta", "Draft reply for: "));
                emit(new CopilotStreamUpdate("delta", prompt[..Math.Min(30, prompt.Length)]));
                return Task.FromResult("Draft reply for: " + prompt[..Math.Min(30, prompt.Length)]);
            });

    public List<CopilotSessionRequest> OpenedRequests { get; } = [];

    public Task<IReadOnlyList<CopilotModelOption>> GetModelsAsync(bool forceRefresh = false, CancellationToken cancellationToken = default) =>
        Task.FromResult(Models);

    public Task<string> RunSingleTurnJsonAsync(string systemPrompt, string userPrompt, string? model = null, CancellationToken cancellationToken = default) =>
        JsonHandler(systemPrompt, userPrompt, model);

    public Task<ICopilotChatSession> OpenChatSessionAsync(CopilotSessionRequest request, CancellationToken cancellationToken = default)
    {
        OpenedRequests.Add(request);
        return Task.FromResult(SessionFactory(request));
    }

    public ValueTask DisposeAsync() => ValueTask.CompletedTask;
}
