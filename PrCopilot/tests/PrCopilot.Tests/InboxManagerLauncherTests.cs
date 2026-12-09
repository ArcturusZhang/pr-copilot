// Licensed under the MIT License.

using PrCopilot.Inbox;

namespace PrCopilot.Tests;

public class InboxManagerLauncherTests
{
    [Fact]
    public void BuildPromptIncludesNonDefaultHostAndShowViewerFlag()
    {
        Assert.Equal(
            "start monitoring my GitHub inbox (dashboard is already open, pass showViewer=false)",
            InboxManagerLauncher.BuildPrompt("github.com", showViewer: false));
        Assert.Equal(
            "start monitoring my GitHub inbox on ghe.example.com (dashboard is already open, pass showViewer=false)",
            InboxManagerLauncher.BuildPrompt("ghe.example.com", showViewer: false));
        Assert.Equal(
            "start monitoring my GitHub inbox",
            InboxManagerLauncher.BuildPrompt("github.com", showViewer: true));
    }

    [Fact]
    public void CreateStartInfoBuildsWindowsAndMacCommandsSafely()
    {
        using var workspace = new InboxTestWorkspace();
        var winNative = InboxManagerLauncher.CreateStartInfo(
            workspace.DirectoryPath, "github.com", ["copilot"], showViewer: false,
            usesCommandShell: _ => false, isWindowsOverride: true, isMacOsOverride: false);
        Assert.Equal("wt.exe", winNative.FileName);
        Assert.Equal(["-w", "0", "new-tab", "--title", "GitHub Inbox Manager", "--", "copilot", "-i",
            "start monitoring my GitHub inbox (dashboard is already open, pass showViewer=false)"], winNative.ArgumentList);

        var winBatch = InboxManagerLauncher.CreateStartInfo(
            workspace.DirectoryPath, "ghe.example.com", ["cop"], showViewer: false,
            usesCommandShell: _ => true, isWindowsOverride: true, isMacOsOverride: false);
        Assert.Equal(["cmd.exe", "/d", "/c", "cop", "-i"],
            winBatch.ArgumentList.Skip(winBatch.ArgumentList.IndexOf("--") + 1).Take(5));

        var macITerm = InboxManagerLauncher.CreateStartInfo(
            workspace.DirectoryPath, "github.com", ["copilot"], showViewer: false,
            isWindowsOverride: false, isMacOsOverride: true, directoryExists: p => p == "/Applications/iTerm.app");
        Assert.Equal("osascript", macITerm.FileName);
        Assert.Contains("iTerm", macITerm.ArgumentList[1]);

        var macTerminal = InboxManagerLauncher.CreateStartInfo(
            workspace.DirectoryPath, "github.com", ["copilot"], showViewer: false,
            isWindowsOverride: false, isMacOsOverride: true, directoryExists: _ => false);
        Assert.Contains("Terminal", macTerminal.ArgumentList[1]);
    }

    [Fact]
    public void LoadWorkerCommandReadsOptionsAndDetectsRunningManagerLock()
    {
        using var workspace = new InboxTestWorkspace();
        Assert.Equal(["copilot"], InboxManagerLauncher.LoadWorkerCommand(workspace.DirectoryPath));

        File.WriteAllText(Path.Combine(workspace.DirectoryPath, "options.json"), """{"workerCommand":["cop","--model","gpt-5"]}""");
        Assert.Equal(["cop", "--model", "gpt-5"], InboxManagerLauncher.LoadWorkerCommand(workspace.DirectoryPath));

        Assert.False(InboxManagerLauncher.IsManagerRunning(workspace.DirectoryPath));
        var lockPath = Path.Combine(workspace.DirectoryPath, "manager.lock");
        File.WriteAllText(lockPath, "{}");
        Assert.False(InboxManagerLauncher.IsManagerRunning(workspace.DirectoryPath));

        using var activeLease = new FileStream(lockPath, FileMode.Open, FileAccess.ReadWrite, FileShare.Read);
        Assert.True(InboxManagerLauncher.IsManagerRunning(workspace.DirectoryPath));
    }

    [Fact]
    public async Task LaunchRefusesDuplicateWhenManagerLeaseIsHeld()
    {
        using var workspace = new InboxTestWorkspace();
        var lockPath = Path.Combine(workspace.DirectoryPath, "manager.lock");
        using var activeLease = new FileStream(lockPath, FileMode.OpenOrCreate, FileAccess.ReadWrite, FileShare.Read);

        var started = false;
        var error = await Assert.ThrowsAsync<InvalidOperationException>(() =>
            InboxManagerLauncher.LaunchAsync(workspace.DirectoryPath, startProcess: _ => { started = true; return null; }));

        Assert.Contains("already running", error.Message);
        Assert.False(started);
    }
}
