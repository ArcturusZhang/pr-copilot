// Licensed under the MIT License.

using PrCopilot.Inbox;

namespace PrCopilot.Tests;

public class InboxProfileInitializerTests
{
    [Fact]
    public async Task InitializeCreatesDatabaseAndDefaultOptionsWithoutOverwritingExisting()
    {
        using var workspace = new InboxTestWorkspace();
        var account = new InboxAccount("github.com", "4242", "octocat");
        var fake = new StubGitHubClient(_ => Task.FromResult(account));
        var expectedDir = Path.Combine(workspace.DirectoryPath, "github.com", "4242");

        var first = await InboxProfileInitializer.InitializeAsync(
            "github.com",
            fake,
            _ => expectedDir,
            CancellationToken.None);

        Assert.Equal("octocat", first.Account.Login);
        Assert.Equal(expectedDir, first.ProfileDirectory);
        Assert.True(first.CreatedOptionsFile);
        Assert.True(File.Exists(Path.Combine(expectedDir, "queue.db")));
        Assert.True(File.Exists(Path.Combine(expectedDir, "options.json")));
        Assert.Equal(account, InboxStore.ReadStoredAccount(expectedDir));

        var parsedOptions = InboxJson.Deserialize<InboxOptions>(File.ReadAllText(Path.Combine(expectedDir, "options.json")));
        parsedOptions.Validate();
        Assert.Equal(InboxOptions.DefaultReviewFooter, parsedOptions.EffectiveReviewFooter);

        var customJson = """{"reviewFooter":"custom-bot"}""";
        File.WriteAllText(Path.Combine(expectedDir, "options.json"), customJson);

        var second = await InboxProfileInitializer.InitializeAsync(
            "  github.com  ",
            fake,
            _ => expectedDir,
            CancellationToken.None);

        Assert.False(second.CreatedOptionsFile);
        Assert.Equal(customJson, File.ReadAllText(Path.Combine(expectedDir, "options.json")));
    }

    [Fact]
    public async Task InitializeRejectsInvalidHostAndSurfacesActionableAuthError()
    {
        using var workspace = new InboxTestWorkspace();
        var fake = new StubGitHubClient(_ => Task.FromException<InboxAccount>(
            new InboxGitHubException("not logged into any GitHub hosts")));

        await Assert.ThrowsAsync<ArgumentException>(() =>
            InboxProfileInitializer.InitializeAsync("https://github.com", fake, _ => workspace.DirectoryPath));

        var error = await Assert.ThrowsAsync<InboxGitHubException>(() =>
            InboxProfileInitializer.InitializeAsync("ghe.example.com", fake, _ => workspace.DirectoryPath));

        Assert.Contains("ghe.example.com", error.Message);
        Assert.Contains("gh auth login --hostname ghe.example.com", error.Message);
    }

    private sealed class StubGitHubClient(Func<string, Task<InboxAccount>> getAccount) : IInboxGitHubClient
    {
        public Task<InboxAccount> GetAccountAsync(string host, CancellationToken cancellationToken) => getAccount(host);

        public Task<InboxNotificationPage> GetNotificationsAsync(InboxAccount account, DateTimeOffset? since,
            string? pageUrl, string? lastModified, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<InboxEvidence> GetEvidenceAsync(InboxAccount account, InboxNotification notification, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<InboxEvidence> RefreshEvidenceAsync(InboxAccount account, InboxEvidence existing, CancellationToken cancellationToken) =>
            throw new NotSupportedException();

        public Task<InboxEvidence> GetPullRequestEvidenceAsync(InboxAccount account, string repository, int number, CancellationToken cancellationToken) =>
            throw new NotSupportedException();
    }
}
