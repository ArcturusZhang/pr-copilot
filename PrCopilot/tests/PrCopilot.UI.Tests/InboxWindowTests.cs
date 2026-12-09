// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Headless.XUnit;
using Avalonia.Threading;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI.Tests;

public class InboxWindowTests
{
    private static readonly DateTimeOffset Now = new(2026, 4, 15, 12, 0, 0, TimeSpan.Zero);

    [AvaloniaFact]
    public async Task QueueListClearsSelectionWhenSelectedRowLeavesPage()
    {
        var call = 0;
        using var vm = new InboxViewModel(
            @"C:\profiles\github.com\42",
            (_, _) =>
            {
                call++;
                var rows = call == 1
                    ? new[] { Row("first"), Row("selected") }
                    : new[] { Row("first"), Row("replacement") };
                return Task.FromResult(SnapshotResponse(rows));
            },
            dispatch: action => Dispatcher.UIThread.Post(action),
            utcNow: () => Now);

        var window = new InboxWindow(vm, startPolling: false);
        window.Show();
        try
        {
            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();

            var list = window.FindControl<ListBox>("QueueList")!;
            Assert.Equal(2, list.ItemCount);

            vm.SelectedRow = vm.Rows[1];
            Assert.Equal("selected", vm.CaptureSelection()?.Id);
            Assert.Equal(1, list.SelectedIndex);

            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();

            Assert.Null(vm.SelectedRow);
            Assert.Null(vm.CaptureSelection());
            Assert.Equal(-1, list.SelectedIndex);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task QueueListPreservesSelectionIdentityAfterReorder()
    {
        var call = 0;
        using var vm = new InboxViewModel(
            @"C:\profiles\github.com\42",
            (_, _) =>
            {
                call++;
                var rows = call == 1
                    ? new[] { Row("first"), Row("selected"), Row("third") }
                    : new[] { Row("third"), Row("first"), Row("selected") };
                return Task.FromResult(SnapshotResponse(rows));
            },
            dispatch: action => Dispatcher.UIThread.Post(action),
            utcNow: () => Now);

        var window = new InboxWindow(vm, startPolling: false);
        window.Show();
        try
        {
            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();

            vm.SelectedRow = vm.Rows[1];
            Assert.Equal("selected", vm.CaptureSelection()?.Id);

            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();

            var list = window.FindControl<ListBox>("QueueList")!;
            Assert.Equal("selected", vm.CaptureSelection()?.Id);
            Assert.Equal(2, list.SelectedIndex);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task EmptyPageAndDisconnectedStateMarkDashboardStale()
    {
        var call = 0;
        using var vm = new InboxViewModel(
            @"C:\profiles\github.com\42",
            (_, _) =>
            {
                call++;
                if (call == 1)
                    return Task.FromResult(SnapshotResponse([Row("only")]));
                if (call == 2)
                    return Task.FromResult(SnapshotResponse([]));
                throw new IOException("Manager pipe offline");
            },
            dispatch: action => Dispatcher.UIThread.Post(action),
            utcNow: () => Now);

        var window = new InboxWindow(vm, startPolling: false);
        window.Show();
        try
        {
            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            vm.SelectedRow = vm.Rows[0];
            Assert.Equal("CONNECTED", vm.ConnectionStatusText);

            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            Assert.Empty(vm.Rows);
            Assert.Null(vm.SelectedRow);

            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal("DISCONNECTED", vm.ConnectionStatusText);
            Assert.Contains("Manager pipe offline", vm.HealthText);
        }
        finally
        {
            window.Close();
        }
    }

    [AvaloniaFact]
    public async Task FilterChangeClearsSelectionAndSendsNewQuery()
    {
        InboxQuery? lastQuery = null;
        using var vm = new InboxViewModel(
            @"C:\profiles\github.com\42",
            (request, _) =>
            {
                lastQuery = request.Query;
                return Task.FromResult(SnapshotResponse([Row("item-1")], request.Query?.Offset ?? 0));
            },
            dispatch: action => Dispatcher.UIThread.Post(action),
            utcNow: () => Now);

        vm.RequestSnapshot();
        await vm.PendingRpc;
        Dispatcher.UIThread.RunJobs();

        vm.SelectedRow = vm.Rows[0];
        vm.SearchText = "sdk";
        vm.SelectedViewIndex = 1; // ready
        await vm.PendingRpc;
        Dispatcher.UIThread.RunJobs();

        Assert.NotNull(lastQuery);
        Assert.Equal("ready", lastQuery!.View);
        Assert.Equal("sdk", lastQuery.Search);
        Assert.Null(vm.SelectedRow);
    }

    [AvaloniaFact]
    public async Task StartManagerButtonShowsOnlyWhenDisconnectedOrStoppedAndAvoidsDuplicates()
    {
        var connected = false;
        var running = true;
        var startCalls = 0;
        var lockHeld = false;

        using var vm = new InboxViewModel(
            @"C:\profiles\github.com\42",
            (_, _) =>
            {
                if (!connected)
                    throw new IOException("No manager running");
                var response = SnapshotResponse([Row("item-1")]);
                return Task.FromResult(response with { Snapshot = response.Snapshot! with { IsRunning = running } });
            },
            dispatch: action => Dispatcher.UIThread.Post(action),
            utcNow: () => Now,
            startManager: (_, _, _) =>
            {
                startCalls++;
                return Task.CompletedTask;
            },
            isManagerRunning: _ => lockHeld);

        var window = new InboxWindow(vm, startPolling: false);
        window.Show();
        try
        {
            var startButton = window.FindControl<Button>("StartManagerButton")!;
            Assert.True(vm.IsStartManagerVisible);
            Assert.True(vm.CanStartManager);
            Assert.True(startButton.IsVisible);

            await vm.StartManagerAsync();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, startCalls);

            // When manager lock is already held, do not launch a duplicate.
            lockHeld = true;
            await vm.StartManagerAsync();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            Assert.Equal(1, startCalls);
            Assert.Contains("already running", vm.NoticeText);

            // Once connected and running, Start Manager hides.
            connected = true;
            running = true;
            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            Assert.False(vm.IsStartManagerVisible);
            Assert.False(vm.CanStartManager);
            Assert.False(startButton.IsVisible);

            // If monitor stops while still connected, Start Manager becomes visible again.
            running = false;
            lockHeld = false;
            vm.RequestSnapshot();
            await vm.PendingRpc;
            Dispatcher.UIThread.RunJobs();
            Assert.True(vm.IsStartManagerVisible);
            Assert.True(vm.CanStartManager);
        }
        finally
        {
            window.Close();
        }
    }

    private static InboxQueueRow Row(string id, long version = 1) => new()
    {
        Id = id,
        Version = version,
        Repository = "owner/repo",
        Number = 42,
        IsPullRequest = true,
        Title = $"Title for {id}",
        Url = "https://github.com/owner/repo/pull/42",
        State = InboxItemState.ShouldAddress,
        PriorityTier = 1,
        WaitingSince = Now.AddMinutes(-30),
        PendingSignalCount = 1,
        Summary = "Needs review"
    };

    private static InboxRpcResponse SnapshotResponse(InboxQueueRow[] rows, int offset = 0) => new()
    {
        Success = true,
        Snapshot = new InboxSnapshot
        {
            Account = new InboxAccount("github.com", "42", "reviewer"),
            ProfileDirectory = @"C:\profiles\github.com\42",
            ManagerSessionFolder = @"C:\sessions\manager",
            IsRunning = true,
            GeneratedAt = Now,
            Offset = offset,
            TotalCount = rows.Length,
            Items = rows.ToList(),
            Engagements = [],
            Poll = new InboxPollState { ImportedCount = rows.Length, LastSuccessAt = Now, Coverage = "Synced" }
        }
    };
}
