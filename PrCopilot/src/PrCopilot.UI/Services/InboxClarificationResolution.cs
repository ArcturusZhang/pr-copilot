// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal sealed record InboxClarificationResolution(
    bool ReleaseForAutoReview,
    string? Instructions,
    bool HandToReadyQueue);
