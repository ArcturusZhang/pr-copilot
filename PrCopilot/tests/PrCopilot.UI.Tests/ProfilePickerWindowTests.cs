// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI.Tests;

public class ProfilePickerWindowTests
{
    [AvaloniaFact]
    public async Task InitializeProfileCreatesAndOpensNewProfileWithStartManagerOption()
    {
        string? openedProfile = null;
        bool? openedStartManager = null;
        var createdDir = @"C:\profiles\github.com\42";
        var discovered = new List<DiscoveredProfile>();

        var vm = new ProfilePickerViewModel(
            initialProfiles: [],
            initialError: null,
            onOpen: (path, startManager) =>
            {
                openedProfile = path;
                openedStartManager = startManager;
            },
            initializeProfile: (host, _) =>
            {
                var profile = new DiscoveredProfile(host, "42", createdDir, HasDatabase: true, HasManagerLock: false);
                discovered.Add(profile);
                return Task.FromResult(new InboxProfileInitResult(new InboxAccount(host, "42", "octocat"), createdDir, CreatedOptionsFile: true));
            },
            discoverProfiles: () => discovered,
            validateProfile: p => p);

        var window = new ProfilePickerWindow(vm);
        window.Show();
        try
        {
            Assert.True(vm.HasNoProfiles);
            Assert.Equal("github.com", vm.GitHubHost);
            Assert.True(vm.StartManagerAfterInit);
            Assert.NotNull(window.FindControl<Button>("InitializeButton"));

            vm.GitHubHost = "ghe.example.com";
            var ok = await vm.InitializeProfileAsync();

            Assert.True(ok);
            Assert.False(vm.IsInitializing);
            Assert.False(vm.HasError);
            Assert.Single(vm.Profiles);
            Assert.Equal(createdDir, openedProfile);
            Assert.True(openedStartManager);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task InitializeProfileFailureShowsActionableErrorAndLeavesControlsEnabled()
    {
        var opened = false;
        var vm = new ProfilePickerViewModel(
            initialProfiles: [],
            initialError: null,
            onOpen: (_, _) => opened = true,
            initializeProfile: (_, _) => Task.FromException<InboxProfileInitResult>(
                new InboxGitHubException("Run 'gh auth login --hostname github.com' and try again.")),
            discoverProfiles: () => [],
            validateProfile: p => p);

        var window = new ProfilePickerWindow(vm);
        window.Show();
        try
        {
            var ok = await vm.InitializeProfileAsync();

            Assert.False(ok);
            Assert.False(opened);
            Assert.False(vm.IsInitializing);
            Assert.True(vm.CanInteract);
            Assert.True(vm.HasError);
            Assert.Contains("gh auth login", vm.ErrorMessage);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public void TryOpenExistingForwardsStartManagerChoice()
    {
        var existing = new DiscoveredProfile("github.com", "99", @"C:\profiles\github.com\99", HasDatabase: true, HasManagerLock: false);
        var calls = new List<(string Path, bool StartManager)>();
        var vm = new ProfilePickerViewModel(
            initialProfiles: [existing],
            initialError: null,
            onOpen: (path, startManager) => calls.Add((path, startManager)),
            validateProfile: p => p);

        Assert.True(vm.TryOpenExisting(startManager: false));
        Assert.True(vm.TryOpenExisting(startManager: true));
        Assert.Equal([(existing.ProfileDirectory, false), (existing.ProfileDirectory, true)], calls);
    }
}
