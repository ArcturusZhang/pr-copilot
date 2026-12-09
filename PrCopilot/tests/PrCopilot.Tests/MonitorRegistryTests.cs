// Licensed under the MIT License.

using PrCopilot.Services;

namespace PrCopilot.Tests;

public class MonitorRegistryTests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "pr-copilot-reg-" + Guid.NewGuid().ToString("N"));

    public MonitorRegistryTests()
    {
        Directory.CreateDirectory(_root);
    }

    public void Dispose()
    {
        try { Directory.Delete(_root, recursive: true); } catch { }
    }

    [Fact]
    public void RegisterDiscoverUnregisterAndPruneStaleEntries()
    {
        var log1 = Path.Combine(_root, "pr-1.log");
        var log2 = Path.Combine(_root, "pr-2.log");
        var logDead = Path.Combine(_root, "pr-dead.log");
        File.WriteAllText(log1, "#1 | https://github.com/o/r/pull/1\n");
        File.WriteAllText(log2, "#2 | https://github.com/o/r/pull/2\n");
        File.WriteAllText(logDead, "#3 | https://github.com/o/r/pull/3\n");

        var now = DateTimeOffset.UtcNow;
        MonitorRegistry.Register(new MonitorRegistryEntry
        {
            Key = MonitorRegistry.KeyForLogFile(log2),
            PrNumber = 2,
            Owner = "o",
            Repo = "r",
            LogFile = log2,
            TriggerFile = log2 + ".trigger",
            ServerPid = 1002,
            StartedAt = now.AddSeconds(10)
        }, _root);
        MonitorRegistry.Register(new MonitorRegistryEntry
        {
            Key = MonitorRegistry.KeyForLogFile(log1),
            PrNumber = 1,
            Owner = "o",
            Repo = "r",
            LogFile = log1,
            TriggerFile = log1 + ".trigger",
            ServerPid = 1001,
            StartedAt = now
        }, _root);
        MonitorRegistry.Register(new MonitorRegistryEntry
        {
            Key = MonitorRegistry.KeyForLogFile(logDead),
            PrNumber = 3,
            Owner = "o",
            Repo = "r",
            LogFile = logDead,
            TriggerFile = logDead + ".trigger",
            ServerPid = 9999,
            StartedAt = now.AddSeconds(5)
        }, _root);
        File.WriteAllText(Path.Combine(_root, "corrupt.json"), "{bad json");

        var active = MonitorRegistry.DiscoverActive(_root, pid => pid is 1001 or 1002);

        Assert.Equal([1, 2], active.Select(e => e.PrNumber));
        Assert.False(File.Exists(Path.Combine(_root, "corrupt.json")));
        Assert.False(File.Exists(Path.Combine(_root, MonitorRegistry.KeyForLogFile(logDead) + ".json")));

        MonitorRegistry.Unregister(log1, _root);
        var remaining = MonitorRegistry.DiscoverActive(_root, pid => pid is 1001 or 1002);
        Assert.Equal([2], remaining.Select(e => e.PrNumber));
    }

    [Fact]
    public void PrMonitorCliLauncherBuildsSafeWindowsAndMacCommands()
    {
        Assert.Equal("monitor all my prs", PrMonitorCliLauncher.BuildPrompt(null));
        Assert.Equal("monitor the pr https://github.com/o/r/pull/42", PrMonitorCliLauncher.BuildPrompt(" https://github.com/o/r/pull/42 "));
        Assert.Throws<ArgumentException>(() => PrMonitorCliLauncher.BuildPrompt("42; evil"));

        var winStart = PrMonitorCliLauncher.CreateStartInfo(null, ["copilot"],
            usesCommandShell: _ => false, isWindowsOverride: true, isMacOsOverride: false);
        Assert.Equal("wt.exe", winStart.FileName);
        Assert.Equal(["-w", "0", "new-tab", "--title", "PR Monitor", "--", "copilot", "-i", "monitor all my prs"],
            winStart.ArgumentList);

        var winBatch = PrMonitorCliLauncher.CreateStartInfo("42", ["cop"],
            usesCommandShell: _ => true, isWindowsOverride: true, isMacOsOverride: false);
        Assert.Equal(["cmd.exe", "/d", "/c", "cop", "-i", "monitor the pr 42"],
            winBatch.ArgumentList.Skip(winBatch.ArgumentList.IndexOf("--") + 1));

        var macStart = PrMonitorCliLauncher.CreateStartInfo("42", ["copilot"],
            isWindowsOverride: false, isMacOsOverride: true, directoryExists: _ => false);
        Assert.Equal("osascript", macStart.FileName);
        Assert.Contains("monitor the pr 42", macStart.ArgumentList[1]);
    }
}
