// Licensed under the MIT License.

namespace PrCopilot.UI.Tests;

public class UiSingleInstanceIpcTests
{
    [Fact]
    public async Task SingleInstancePipeForwardsActivationRequestsToPrimary()
    {
        var pipeName = "pr-copilot-ui-test-" + Guid.NewGuid().ToString("N")[..16];
        var received = new TaskCompletionSource<UiActivationRequest>(TaskCreationOptions.RunContinuationsAsynchronously);

        using var server = UiSingleInstanceIpc.StartServer(req => received.TrySetResult(req), pipeName: pipeName);

        var request = new UiActivationRequest
        {
            Kind = "monitor",
            PrNumber = 77,
            LogFile = @"C:\logs\pr77.log",
            TriggerFile = @"C:\logs\pr77.trigger",
            DebugFile = @"C:\logs\pr77.debug.log"
        };

        var forwarded = UiSingleInstanceIpc.TryForward(request, pipeName: pipeName, attempts: 10, connectTimeoutMs: 500);
        Assert.True(forwarded);

        var arrived = await received.Task.WaitAsync(TimeSpan.FromSeconds(5));
        Assert.Equal(request, arrived);
    }

    [Fact]
    public void InstanceLockBlocksSecondAcquisitionUntilDisposed()
    {
        var lockPath = Path.Combine(Path.GetTempPath(), "pr-copilot-ui-lock-" + Guid.NewGuid().ToString("N") + ".lock");
        try
        {
            using (var first = UiSingleInstanceIpc.TryAcquireInstanceLock(lockPath))
            {
                Assert.NotNull(first);
                Assert.Null(UiSingleInstanceIpc.TryAcquireInstanceLock(lockPath));
            }

            using var second = UiSingleInstanceIpc.TryAcquireInstanceLock(lockPath);
            Assert.NotNull(second);
        }
        finally
        {
            try { File.Delete(lockPath); } catch { }
        }
    }

    [Fact]
    public void FromLaunchOptionsMapsMonitorInboxAndFocus()
    {
        var monitor = UiActivationRequest.FromLaunchOptions(new UiLaunchOptions
        {
            Mode = UiLaunchMode.Monitor,
            PrNumber = 5,
            LogFile = "a.log",
            TriggerFile = "a.trig",
            DebugFile = "a.dbg"
        });
        Assert.Equal("monitor", monitor.Kind);
        Assert.Equal(5, monitor.PrNumber);

        var inbox = UiActivationRequest.FromLaunchOptions(new UiLaunchOptions
        {
            Mode = UiLaunchMode.Inbox,
            ProfileDirectory = @"C:\profiles\github.com\42"
        });
        Assert.Equal("inbox", inbox.Kind);
        Assert.Equal(@"C:\profiles\github.com\42", inbox.ProfileDirectory);

        var focus = UiActivationRequest.FromLaunchOptions(new UiLaunchOptions
        {
            Mode = UiLaunchMode.ProfilePicker
        });
        Assert.Equal("focus", focus.Kind);
    }
}
