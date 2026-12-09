// Licensed under the MIT License.

using System.Globalization;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;
using PrCopilot.Viewer;

namespace PrCopilot.UI.Views;

internal sealed partial class InboxView : UserControl
{
    private InboxViewModel? _boundViewModel;
    private CancellationTokenSource _lifetime = new();

    public InboxView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
        DetachedFromVisualTree += (_, _) =>
        {
            if (_boundViewModel != null)
            {
                _boundViewModel.AlertRequested -= OnAlertRequested;
                _boundViewModel = null;
            }
            _lifetime.Cancel();
            _lifetime.Dispose();
            _lifetime = new CancellationTokenSource();
        };
    }

    public event Action? SwitchProfileRequested;
    public event Action? QuitRequested;

    public bool HandleKeyDown(KeyEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return false;

        switch (e.Key)
        {
            case Key.F1:
                _ = ShowTextAsync("Inbox dashboard help", InboxViewModel.HelpText);
                return true;
            case Key.F2:
                SearchBox.Focus();
                SearchBox.SelectAll();
                return true;
            case Key.F3:
                WithSelection(vm.InspectItem);
                return true;
            case Key.F5:
                vm.RefreshManager();
                return true;
            case Key.F6:
                WithSelection(vm.InspectWorker);
                return true;
            case Key.F7:
                vm.InspectHistory(vm.CaptureSelection());
                return true;
            case Key.F8:
                WithSelection(target => vm.OpenSource(target));
                return true;
            case Key.F9:
                vm.InspectHistory(null);
                return true;
            case Key.F10:
                QuitRequested?.Invoke();
                return true;
            default:
                return false;
        }
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundViewModel != null)
            _boundViewModel.AlertRequested -= OnAlertRequested;
        _boundViewModel = DataContext as InboxViewModel;
        if (_boundViewModel != null)
            _boundViewModel.AlertRequested += OnAlertRequested;
    }

    private async void OnAlertRequested(string title, string text) => await ShowTextAsync(title, text);

    private void OnSearchKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InboxViewModel vm)
        {
            vm.ApplyCurrentFilter();
            e.Handled = true;
        }
    }

    private void OnQueueKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InboxViewModel vm)
        {
            WithSelection(vm.InspectItem);
            e.Handled = true;
        }
    }

    private void OnQueueDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(vm.InspectItem);
    }

    private void OnApplyFilterClick(object? sender, RoutedEventArgs e) => (DataContext as InboxViewModel)?.ApplyCurrentFilter();

    private void OnClearSearchClick(object? sender, RoutedEventArgs e) => (DataContext as InboxViewModel)?.ClearSearch();

    private void OnPreviousPageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            vm.ChangePage(vm.Model.PageNumber - 1);
    }

    private void OnNextPageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            vm.ChangePage(vm.Model.PageNumber + 1);
    }

    private async void OnGoToPageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var page = vm.Model.PageNumber;
        var input = await PromptAsync(
            "Go to page",
            $"Current page: {vm.Model.PageNumber}. Last displayed total: {vm.Model.Snapshot?.TotalCount ?? 0} items. " +
            "Use page 1 to return to the beginning; pages can become empty while the live queue changes.",
            page.ToString(CultureInfo.InvariantCulture),
            text => int.TryParse(text.Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out page) && page >= 1 &&
                (long)(page - 1) * vm.Model.Query.Limit <= int.MaxValue
                ? null
                : "Enter a positive page number within the supported offset range.");
        if (input != null)
            vm.ChangePage(page);
    }

    private void OnRefreshClick(object? sender, RoutedEventArgs e) => (DataContext as InboxViewModel)?.RefreshManager();

    private async void OnStartManagerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            await vm.StartManagerAsync(_lifetime.Token);
    }

    private void OnSwitchProfileClick(object? sender, RoutedEventArgs e) => SwitchProfileRequested?.Invoke();

    private void OnToggleManagerLogClick(object? sender, RoutedEventArgs e) =>
        (DataContext as InboxViewModel)?.ToggleManagerLog();

    private void OnOpenWorkerTerminalClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(vm.OpenSelectedWorkerInTerminal);
    }

    private async void OnSyncHealthClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            await ShowTextAsync("Sync health / coverage", vm.GetSyncDetail());
    }

    private void OnAllHistoryClick(object? sender, RoutedEventArgs e) => (DataContext as InboxViewModel)?.InspectHistory(null);

    private async void OnInspectEngagementIdClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var id = await PromptAsync(
            "Inspect engagement by ID",
            "Enter an exact engagement ID from local action history. Inspection cannot launch or resume it.",
            "",
            text => string.IsNullOrWhiteSpace(text) ? "An engagement ID is required." : null);
        if (id != null)
            vm.InspectEngagementById(id);
    }

    private async void OnStopMonitorClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        if (await ConfirmAsync(
            "Stop the inbox monitor?",
            "Stop this profile's background ingestion/triage monitor? The durable queue is retained. " +
            "This does not kill worker processes. To leave the monitor running, Cancel and use Quit viewer instead.",
            "Stop monitor"))
        {
            vm.StopMonitorConfirmed();
        }
    }

    private async void OnHelpClick(object? sender, RoutedEventArgs e) =>
        await ShowTextAsync("Inbox dashboard help", InboxViewModel.HelpText);

    private void OnQuitClick(object? sender, RoutedEventArgs e) => QuitRequested?.Invoke();

    private async void OnEngageClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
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
            vm.SendAction(InboxViewerModel.EngageRequest(target, userApproved: true, instructions));
        }
    }

    private void OnEvidenceClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(vm.InspectItem);
    }

    private void OnOpenSourceClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(target => vm.OpenSource(target));
    }

    private void OnItemHistoryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            vm.InspectHistory(vm.CaptureSelection());
    }

    private async void OnPinClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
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
            vm.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Pin, pinOrder: rank));
    }

    private void OnUnpinClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(target => vm.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Unpin)));
    }

    private async void OnSnoozeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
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
            vm.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Snooze, snoozedUntil: until));
    }

    private void OnUnsnoozeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(target => vm.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Unsnooze)));
    }

    private async void OnMarkDoneClick(object? sender, RoutedEventArgs e) =>
        await CompleteSelectedAsync(InboxQueueOperation.MarkDone);

    private async void OnDismissClick(object? sender, RoutedEventArgs e) =>
        await CompleteSelectedAsync(InboxQueueOperation.Dismiss);

    private void OnReopenClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(target => vm.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Reopen)));
    }

    private void OnRetryClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(target => vm.SendAction(InboxViewerModel.QueueRequest(target, InboxQueueOperation.Retry)));
    }

    private void OnInspectWorkerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InboxViewModel vm)
            WithSelection(vm.InspectWorker);
    }

    private async void OnResumeWorkerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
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
            vm.SendAction(InboxViewerModel.WorkerRequest(target, InboxRpcOperation.ResumeWorker, userApproved: true));
        }
    }

    private async void OnCancelWorkerClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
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
            vm.SendAction(InboxViewerModel.WorkerRequest(target, InboxRpcOperation.CancelEngagement,
                userApproved: true, reason: reason.Trim()));
        }
    }

    private async Task CompleteSelectedAsync(InboxQueueOperation operation)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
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
            vm.SendAction(InboxViewerModel.QueueRequest(target, operation, note: reason.Trim()));
    }

    private void WithSelection(Action<InboxQueueRow> action)
    {
        if (DataContext is not InboxViewModel vm)
            return;
        var target = vm.CaptureSelection();
        if (target == null)
        {
            _ = ShowNoSelectionAsync();
            return;
        }
        action(target);
    }

    private Window? OwnerWindow => TopLevel.GetTopLevel(this) as Window;

    private Task ShowNoSelectionAsync() =>
        ShowTextAsync("Select an item", "No current item is selected. Choose a row explicitly; no action was sent.");

    private Task ShowNoWorkerAsync(InboxQueueRow target) =>
        ShowTextAsync("No current worker", InboxViewerDisplay.Identity(target) +
            "\n\nNo current engagement ID was returned. Inspect action history or use Inspect engagement by ID.");

    private async Task ShowTextAsync(string title, string text)
    {
        var owner = OwnerWindow;
        if (owner == null)
            return;
        var dialog = new TextViewerDialog(title, text);
        await dialog.ShowDialog(owner);
    }

    private async Task<bool> ConfirmAsync(string title, string message, string approveText)
    {
        var owner = OwnerWindow;
        if (owner == null)
            return false;
        var dialog = new ConfirmDialog(title, message, approveText);
        return await dialog.ShowDialog<bool>(owner);
    }

    private async Task<string?> PromptAsync(string title, string message, string initial, Func<string, string?> validate)
    {
        var owner = OwnerWindow;
        if (owner == null)
            return null;
        var dialog = new PromptDialog(title, message, initial, validate);
        return await dialog.ShowDialog<string?>(owner);
    }

    private static string? RequiredReason(string text) =>
        string.IsNullOrWhiteSpace(text) ? "A reason is required." : null;
}
