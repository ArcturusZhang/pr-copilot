// Licensed under the MIT License.

namespace PrCopilot.UI.Tests;

public class UiLaunchOptionsTests
{
    [Fact]
    public void ParseProfileFlagOpensInboxMode()
    {
        var parsed = UiLaunchOptions.Parse(
            ["--profile", @"C:\profiles\github.com\42"],
            validateProfile: p => p);

        Assert.Equal(UiLaunchMode.Inbox, parsed.Mode);
        Assert.Equal(@"C:\profiles\github.com\42", parsed.ProfileDirectory);
        Assert.Null(parsed.ErrorMessage);
    }

    [Fact]
    public void ParseInvalidProfileFallsBackToProfilePickerWithError()
    {
        var parsed = UiLaunchOptions.Parse(
            ["--profile", "relative"],
            validateProfile: _ => throw new ArgumentException("Invalid profile path."));

        Assert.Equal(UiLaunchMode.ProfilePicker, parsed.Mode);
        Assert.Equal("Invalid profile path.", parsed.ErrorMessage);
    }

    [Fact]
    public void ParseNoArgsAutoSelectsSingleDiscoveredProfile()
    {
        var only = new DiscoveredProfile("github.com", "42", @"C:\profiles\github.com\42", HasDatabase: true, HasManagerLock: false);
        var parsed = UiLaunchOptions.Parse([], discoverProfiles: () => [only]);

        Assert.Equal(UiLaunchMode.Inbox, parsed.Mode);
        Assert.Equal(only.ProfileDirectory, parsed.ProfileDirectory);
    }

    [Fact]
    public void ParseNoArgsWithMultipleProfilesOpensProfilePicker()
    {
        var profiles = new[]
        {
            new DiscoveredProfile("github.com", "42", @"C:\profiles\github.com\42", true, false),
            new DiscoveredProfile("github.com", "99", @"C:\profiles\github.com\99", true, true)
        };
        var parsed = UiLaunchOptions.Parse([], discoverProfiles: () => profiles);

        Assert.Equal(UiLaunchMode.ProfilePicker, parsed.Mode);
        Assert.Null(parsed.ErrorMessage);
    }

    [Theory]
    [InlineData("--monitor")]
    [InlineData("--viewer")]
    public void ParseMonitorFlagsPopulateMonitorOptions(string modeFlag)
    {
        var parsed = UiLaunchOptions.Parse([modeFlag, "--pr", "123", "--log", "pr.log", "--trigger", "pr.trig", "--debug", "pr.dbg"]);

        Assert.Equal(UiLaunchMode.Monitor, parsed.Mode);
        Assert.Equal(123, parsed.PrNumber);
        Assert.Equal("pr.log", parsed.LogFile);
        Assert.Equal("pr.trig", parsed.TriggerFile);
        Assert.Equal("pr.dbg", parsed.DebugFile);
        Assert.Null(parsed.ErrorMessage);
    }

    [Fact]
    public void ParseMonitorWithMissingArgsReturnsError()
    {
        var parsed = UiLaunchOptions.Parse(["--monitor", "--pr", "0"]);

        Assert.Equal(UiLaunchMode.Monitor, parsed.Mode);
        Assert.NotNull(parsed.ErrorMessage);
    }
}
