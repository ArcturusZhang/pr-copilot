// Licensed under the MIT License.

namespace PrCopilot.UI;

internal sealed record DiscoveredProfile(
    string Host,
    string AccountId,
    string ProfileDirectory,
    bool HasDatabase,
    bool HasManagerLock)
{
    public string DisplayName => $"{Host} / {AccountId}";
    public string StatusSummary =>
        HasManagerLock ? "Manager lock present" : HasDatabase ? "Local queue database" : "Profile folder";
}
