// Licensed under the MIT License.

namespace PrCopilot.Inbox;

internal sealed record InboxProfileInitResult(
    InboxAccount Account,
    string ProfileDirectory,
    bool CreatedOptionsFile);
