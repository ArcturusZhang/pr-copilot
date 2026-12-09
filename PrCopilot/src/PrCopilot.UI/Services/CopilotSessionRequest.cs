// Licensed under the MIT License.

using Microsoft.Extensions.AI;

namespace PrCopilot.UI.Services;

internal sealed record CopilotSessionRequest
{
    public string? SessionId { get; init; }
    public string? Name { get; init; }
    public string? Model { get; init; }
    public string? WorkingDirectory { get; init; }
    public string? SystemPrompt { get; init; }
    public bool ResumeIfExists { get; init; }
    public bool AutoApproveSafeTools { get; init; } = true;
    public bool AutoApproveMutations { get; init; }
    public IReadOnlyList<AIFunction>? CustomTools { get; init; }
    public Func<string, Task<bool>>? ConfirmActionAsync { get; init; }
}
