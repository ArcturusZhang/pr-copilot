// Licensed under the MIT License.

using PrCopilot.Inbox;

namespace PrCopilot.UI;

internal static class ProfileDiscovery
{
    public static IReadOnlyList<DiscoveredProfile> Discover(string? rootDirectory = null)
    {
        var root = rootDirectory ?? InboxPaths.Root;
        if (!Directory.Exists(root))
            return [];

        var profiles = new List<DiscoveredProfile>();
        foreach (var hostDir in Directory.EnumerateDirectories(root).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
        {
            var host = Path.GetFileName(hostDir);
            if (string.IsNullOrWhiteSpace(host))
                continue;
            foreach (var accountDir in Directory.EnumerateDirectories(hostDir).OrderBy(Path.GetFileName, StringComparer.OrdinalIgnoreCase))
            {
                var accountId = Path.GetFileName(accountDir);
                if (string.IsNullOrWhiteSpace(accountId) || !accountId.All(char.IsAsciiDigit))
                    continue;
                var fullPath = Path.GetFullPath(accountDir);
                var hasDb = File.Exists(Path.Combine(fullPath, "queue.db"));
                var hasLock = File.Exists(Path.Combine(fullPath, "manager.lock"));
                if (hasDb || hasLock)
                    profiles.Add(new DiscoveredProfile(host, accountId, fullPath, hasDb, hasLock));
            }
        }
        return profiles;
    }
}
