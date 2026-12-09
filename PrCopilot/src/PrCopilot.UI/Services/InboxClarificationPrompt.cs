// Licensed under the MIT License.

namespace PrCopilot.UI.Services;

internal sealed record InboxClarificationPrompt(
    string ItemId,
    long ExpectedVersion,
    string Repository,
    int Number,
    string Title,
    string Url,
    string AutoReviewContext);
