// Licensed under the MIT License.

namespace PrCopilot.UI.Tests;

public class ProfileDiscoveryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pr-copilot-ui-profiles-" + Guid.NewGuid().ToString("N"));

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void DiscoversOnlyValidNumericAccountProfilesWithQueueOrLock()
    {
        var validDb = Path.Combine(_root, "github.com", "42");
        var validLock = Path.Combine(_root, "ghe.example.com", "1001");
        var emptyNumeric = Path.Combine(_root, "github.com", "99");
        var nonNumeric = Path.Combine(_root, "github.com", "not-an-id");

        Directory.CreateDirectory(validDb);
        Directory.CreateDirectory(validLock);
        Directory.CreateDirectory(emptyNumeric);
        Directory.CreateDirectory(nonNumeric);

        File.WriteAllText(Path.Combine(validDb, "queue.db"), "");
        File.WriteAllText(Path.Combine(validLock, "manager.lock"), "{}");
        File.WriteAllText(Path.Combine(nonNumeric, "queue.db"), "");

        var discovered = ProfileDiscovery.Discover(_root);

        Assert.Equal(2, discovered.Count);
        Assert.Contains(discovered, p => p.Host == "github.com" && p.AccountId == "42" && p.HasDatabase && !p.HasManagerLock);
        Assert.Contains(discovered, p => p.Host == "ghe.example.com" && p.AccountId == "1001" && !p.HasDatabase && p.HasManagerLock);
    }

    [Fact]
    public void ReturnsEmptyWhenRootDoesNotExist()
    {
        Assert.Empty(ProfileDiscovery.Discover(Path.Combine(_root, "missing")));
    }
}
