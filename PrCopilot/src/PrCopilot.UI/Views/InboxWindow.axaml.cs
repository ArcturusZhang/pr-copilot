// Licensed under the MIT License.

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;
using PrCopilot.Viewer;

namespace PrCopilot.UI.Views;

internal sealed partial class InboxWindow : Window
{
    private readonly InboxViewModel _viewModel;
    private readonly bool _startPolling;
    private readonly bool _autoStartManager;
    private readonly CancellationTokenSource _closing = new();
    private DispatcherTimer? _timer;

    public InboxWindow() : this(new InboxViewModel(
        InboxPaths.Root,
        (_, _) => Task.FromResult(new InboxRpcResponse { Error = "Design-time placeholder." })), startPolling: false)
    {
    }

    public InboxWindow(InboxViewModel viewModel, bool startPolling = true, bool autoStartManager = false)
    {
        _viewModel = viewModel;
        _startPolling = startPolling;
        _autoStartManager = autoStartManager;
        DataContext = viewModel;
        InitializeComponent();

        _viewModel.AlertRequested += OnAlertRequested;
        KeyDown += OnWindowKeyDown;
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (_startPolling && _timer == null)
        {
            _timer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
            _timer.Tick += (_, _) => _viewModel.RequestSnapshot();
            _timer.Start();
            _viewModel.RequestSnapshot();
        }

        if (_autoStartManager)
            _ = _viewModel.StartManagerAsync(_closing.Token);
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        _closing.Cancel();
        _closing.Dispose();
        _viewModel.AlertRequested -= OnAlertRequested;
        _viewModel.Dispose();
    }

    private async void OnAlertRequested(string title, string text) => await ShowTextAsync(title, text);

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        switch (e.Key)
        {
            case Key.F1:
                _ = ShowTextAsync("Inbox dashboard help", InboxViewModel.HelpText);
                e.Handled = true;
                break;
            case Key.F2:
                SearchBox.Focus();
                SearchBox.SelectAll();
                e.Handled = true;
                break;
            case Key.F3:
                WithSelection(_viewModel.InspectItem);
                e.Handled = true;
                break;
            case Key.F5:
                _viewModel.RefreshManager();
                e.Handled = true;
                break;
            case Key.F6:
                WithSelection(_viewModel.InspectWorker);
                e.Handled = true;
                break;
            case Key.F7:
                _viewModel.InspectHistory(_viewModel.CaptureSelection());
                e.Handled = true;
                break;
            case Key.F8:
                WithSelection(target => _viewModel.OpenSource(target));
                e.Handled = true;
                break;
            case Key.F9:
                _viewModel.InspectHistory(null);
                e.Handled = true;
                break;
            case Key.F10:
                Close();
                e.Handled = true;
                break;
        }
    }

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            _viewModel.ApplyCurrentFilter();
            e.Handled = true;
        }
    }

    private void OnQueueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            WithSelection(_viewModel.InspectItem);
            e.Handled = true;
        }
    }

    private void OnQueueDoubleTapped(object? sender, TappedEventArgs e) =>
        WithSelection(_viewModel.InspectItem);

    private void OnApplyFilterClick(object? sender, RoutedEventArgs e) => _viewModel.ApplyCurrentFilter();

    private void OnClearSearchClick(object? sender, RoutedEventArgs e) => _viewModel.ClearSearch();

    private void OnPreviousPageClick(object? sender, RoutedEventArgs e) =>
        _viewModel.ChangePage(_viewModel.Model.PageNumber - 1);

    private void OnNextPageClick(object? sender, RoutedEventArgs e) =>
        _viewModel.ChangePage(_viewModel.Model.PageNumber + 1);

    private async void OnGoToPageClick(object? sender, RoutedEventArgs e)
    {
        var page = _viewModel.Model.PageNumber;
        var input = await PromptAsync(
            "Go to page",
            $"Current page: {_viewModel.Model.PageNumber}. Last displayed total: {_viewModel.Model.Snapshot?.TotalCount ?? 0} items. " +
            "Use page 1 to return to the beginning; pages can become empty while the live queue changes.",
            page.ToString(CultureInfo.InvariantCulture),
            text => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1 &&
                (long)(page - 1) * _viewModel.Model.Query.Limit <= int.MaxValue
                ? null
                : "Enter a positive page number within the supported offset range.");
        if (input != null)
            _viewModel.ChangePage(page);
    }

    private void OnRefreshClick(object? sender, RoutedEventArgs e) => _viewModel.RefreshManager();

    private async void OnStartManagerClick(object? sender, RoutedEventArgs e) =>
        await _viewModel.StartManagerAsync(_closing.Token);

    private async void OnSyncHealthClick(object? sender, RoutedEventArgs e) =>
        await ShowTextAsync("Sync health / coverage", _viewModel.GetSyncDetail());

    private void OnAllHistoryClick(object? sender, RoutedEventArgs e) => _viewModel.InspectHistory(null);

    private async void OnInspectEngagementIdClick(object? sender, RoutedEventArgs e)
    {
        var id = await PromptAsync(
            "Inspect engagement by ID",
            "Enter an exact engagement ID from local action history. Inspection cannot launch or resume it.",
            "",
            text => string.IsNullOrWhiteSpace(text) ? "An engagement ID is required." : null);
        if (id != null)
            _viewModel.InspectEngagementById(id);
    }

    private async void OnStopMonitorClick(object? sender, RoutedEventArgs e)
    {
        if (await ConfirmAsync(
            "Stop the inbox monitor?",
            "Stop this profile's background ingestion/triage monitor? The durable queue is retained. " +
            "This does not kill worker processes. To leave the monitor running, Cancel and use Quit viewer instead.",
            "Stop monitor"))
        {
            _viewModel.StopMonitorConfirmed();
        }
    }

    private async void OnHelpClick(object? sender, RoutedEventArgs e) =>
        await ShowTextAsync("Inbox dashboard help", InboxViewModel.HelpText);

    private void OnQuitClick(object? sender, RoutedEventArgs e) => Close();

    private async void OnEngageClick(object? sender, RoutedEventArgs e)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            await ShowNoSelectionAsync();
            return;
        }
        if (target.ActiveEngagementId != null)
        {
            await ShowTextAsync("Existing engagement", InboxViewerDisplay.Identity(target) +
                "\n\nThis item already has an engagement. Inspect it or explicitly Resume worker; viewing never opens another tab.");
            return;
        }

        var instructions = await PromptAsync(
            "Engagement instructions",
            InboxViewerDisplay.Identity(target) +
            "\n\nOptional instructions. Continuing does not launch anything; confirmation follows.",
            "",
            _ => null);
        if (instructions != null && await ConfirmAsync(
            "Open a Copilot engagement tab?",
            InboxViewerDisplay.Identity(target) + "\n\nOpen a new interactive Copilot tab for exactly this item/version?\n" +
            "This approves the launch only, not any GitHub write.\nInstructions: " + InboxViewerDisplay.Sanitize(instructions),
            "Open tab"))
        {
            _viewModel.SendAction(InboxViewerModel.EngageRequest(target, userApproved: true, instructions));
        }
    }

    private void OnEvidenceClick(object? sender, RoutedEventArgs e) => WithSelection(_viewModel.InspectItem);

    private void OnOpenSourceClick(object? sender, RoutedEventArgs e) =>
        WithSelection(target => _viewModel.OpenSource(target));

    private void OnItemHistoryClick(object? sender, RoutedEventArgs e) =>
        _viewModel.InspectHistory(_viewModel.CaptureSelection());

    private async void OnPinClick(object? sender, RoutedEventArgs e)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            await ShowNoSelectionAsync();
            return;
        }

        var rank = 0;
        var input = await PromptAsync(
            "Pin / set rank",
            InboxViewerDisplay.Identity(target) +
            "\n\nChoose a nonnegative rank (0 first). The manager supplies the final order. Pinning does not launch or unsnooze anything.",
            target.PinOrder?.ToString(CultureInfo.InvariantCulture) ?? "0",
            text => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out rank)
                ? null
                : "Rank must be a nonnegative whole number no larger than 2147483647.");
        if (input != null)
            _viewModel.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Pin, pinOrder: rank));
    }

    private void OnUnpinClick(object? sender, RoutedEventArgs e) =>
        WithSelection(target => _viewModel.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Unpin)));

    private async void OnSnoozeClick(object? sender, RoutedEventArgs e)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            await ShowNoSelectionAsync();
            return;
        }

        var until = default(DateTimeOffset);
        var input = await PromptAsync(
            "Snooze selected item",
            InboxViewerDisplay.Identity(target) +
            "\n\nChoose a duration: 30m, 2h, 1d or 1w; up to 365 days. New signals remain pending.",
            "1d",
            text => InboxViewerModel.TrySnoozeDuration(text, DateTimeOffset.UtcNow, out until, out var error) ? null : error);
        if (input != null)
            _viewModel.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Snooze, snoozedUntil: until));
    }

    private void OnUnsnoozeClick(object? sender, RoutedEventArgs e) =>
        WithSelection(target => _viewModel.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Unsnooze)));

    private async void OnMarkDoneClick(object? sender, RoutedEventArgs e) =>
        await CompleteSelectedAsync(InboxQueueOperation.MarkDone);

    private async void OnDismissClick(object? sender, RoutedEventArgs e) =>
        await CompleteSelectedAsync(InboxQueueOperation.Dismiss);

    private void OnReopenClick(object? sender, RoutedEventArgs e) =>
        WithSelection(target => _viewModel.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Reopen)));

    private void OnRetryClick(object? sender, RoutedEventArgs e) =>
        WithSelection(target => _viewModel.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Retry)));

    private void OnInspectWorkerClick(object? sender, RoutedEventArgs e) =>
        WithSelection(_viewModel.InspectWorker);

    private async void OnResumeWorkerClick(object? sender, RoutedEventArgs e)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            await ShowNoSelectionAsync();
            return;
        }
        if (target.ActiveEngagementId == null)
        {
            await ShowNoWorkerAsync(target);
            return;
        }
        if (await ConfirmAsync(
            "Resume this worker?",
            InboxViewerDisplay.Identity(target) + $"\nEngagement: {InboxViewerDisplay.Sanitize(target.ActiveEngagementId)}\n\n" +
            "Use the existing worker tab if it is still open. Resume asks the manager to open a tab for the same worker session; " +
            "it must not be used to create a duplicate interactive session. This does not approve GitHub writes.",
            "Resume tab"))
        {
            _viewModel.SendAction(InboxViewerModel.WorkerRequest(target, InboxRpcOperation.ResumeWorker, userApproved: true));
        }
    }

    private async void OnCancelWorkerClick(object? sender, RoutedEventArgs e)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            await ShowNoSelectionAsync();
            return;
        }
        if (target.ActiveEngagementId == null)
        {
            await ShowNoWorkerAsync(target);
            return;
        }

        var reason = await PromptAsync(
            "Cancel engagement",
            InboxViewerDisplay.Identity(target) +
            "\n\nRequired reason. This records cancellation only; it does NOT kill the process or close the worker tab.",
            "",
            RequiredReason);
        if (reason != null && await ConfirmAsync(
            "Record engagement cancellation?",
            InboxViewerDisplay.Identity(target) +
            $"\nEngagement: {InboxViewerDisplay.Sanitize(target.ActiveEngagementId)}\n\nReason: {InboxViewerDisplay.Sanitize(reason)}\n" +
            "The worker process will NOT be killed. Stop or close its tab separately if necessary.",
            "Record cancellation"))
        {
            _viewModel.SendAction(InboxViewerModel.WorkerRequest(target, InboxRpcOperation.CancelEngagement,
                userApproved: true, reason: reason.Trim()));
        }
    }

    private async Task CompleteSelectedAsync(InboxQueueOperation operation)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            await ShowNoSelectionAsync();
            return;
        }

        var reason = await PromptAsync(
            operation == InboxQueueOperation.MarkDone ? "Mark handled" : "Dismiss",
            InboxViewerDisplay.Identity(target) +
            "\n\nRequired reason for this local queue change. This does not mark a GitHub notification read.",
            "",
            RequiredReason);
        if (reason != null)
            _viewModel.SendAction(InboxViewerModel.QueueRequest(target, operation, note: reason.Trim()));
    }

    private void WithSelection(Action<InboxQueueRow> action)
    {
        var target = _viewModel.CaptureSelection();
        if (target == null)
        {
            _ = ShowNoSelectionAsync();
            return;
        }
        action(target);
    }

    private Task ShowNoSelectionAsync() =>
        ShowTextAsync("Select an item", "No current item is selected. Choose a row explicitly; no action was sent.");

    private Task ShowNoWorkerAsync(InboxQueueRow target) =>
        ShowTextAsync("No current worker", InboxViewerDisplay.Identity(target) +
            "\n\nNo current engagement ID was returned. Inspect action history or use Inspect engagement by ID.");

    private async Task ShowTextAsync(string title, string text)
    {
        var dialog = new TextViewerDialog(title, text);
        await dialog.ShowDialog(this);
    }

    private async Task<bool> ConfirmAsync(string title, string message, string approveText)
    {
        var dialog = new ConfirmDialog(title, message, approveText);
        return await dialog.ShowDialog<bool>(this);
    }

    private async Task<string?> PromptAsync(string title, string message, string initial, Func<string, string?> validate)
    {
        var dialog = new PromptDialog(title, message, initial, validate);
        return await dialog.ShowDialog<string?>(this);
    }

    private static string? RequiredReason(string text) =>
        string.IsNullOrWhiteSpace(text) ? "A reason is required." : null;
}
