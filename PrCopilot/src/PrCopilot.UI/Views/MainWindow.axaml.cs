// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PrCopilot.UI.Services;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class MainWindow : Window
{
    private readonly MainWindowViewModel _viewModel;
    private readonly IDisposable? _ipcServer;
    private readonly bool _startTimers;
    private readonly CancellationTokenSource _closing = new();
    private DispatcherTimer? _inboxTimer;
    private DispatcherTimer? _monitorTimer;
    private DispatcherTimer? _discoveryTimer;

    public MainWindow() : this(new MainWindowViewModel(new UiLaunchOptions { Mode = UiLaunchMode.ProfilePicker }), startTimers: false)
    {
    }

    public MainWindow(MainWindowViewModel viewModel, IDisposable? ipcServer = null, bool startTimers = true)
    {
        _viewModel = viewModel;
        _ipcServer = ipcServer;
        _startTimers = startTimers;
        DataContext = viewModel;
        InitializeComponent();

        _viewModel.SetDialogHandlers(ShowClarificationDialogAsync, ShowConfirmDialogAsync, overwrite: false);

        InboxDashboardView.SwitchProfileRequested += _viewModel.SwitchInboxProfile;
        InboxDashboardView.QuitRequested += Close;

        KeyDown += OnWindowKeyDown;
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    private Task<InboxClarificationResolution?> ShowClarificationDialogAsync(InboxClarificationPrompt prompt) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var dialog = new ClarificationDialog(prompt);
            return await dialog.ShowDialog<InboxClarificationResolution?>(this);
        });

    private Task<bool> ShowConfirmDialogAsync(string message) =>
        Dispatcher.UIThread.InvokeAsync(async () =>
        {
            var dialog = new ConfirmDialog("Confirm Copilot Action", message, "Approve");
            return await dialog.ShowDialog<bool>(this);
        });

    public void HandleExternalActivation(UiActivationRequest request)
    {
        _viewModel.HandleActivation(request);
        BringToFront();
    }

    private void BringToFront()
    {
        if (WindowState == WindowState.Minimized)
            WindowState = WindowState.Normal;
        Activate();
        Topmost = true;
        Topmost = false;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (!_startTimers || _inboxTimer != null)
            return;

        _inboxTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(2) };
        _inboxTimer.Tick += (_, _) => _viewModel.PollInbox();
        _inboxTimer.Start();

        _monitorTimer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _monitorTimer.Tick += (_, _) => _viewModel.PollMonitors();
        _monitorTimer.Start();

        _discoveryTimer = new DispatcherTimer { Interval = TimeSpan.FromSeconds(3) };
        _discoveryTimer.Tick += (_, _) => _viewModel.DiscoverActiveMonitors();
        _discoveryTimer.Start();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _inboxTimer?.Stop();
        _inboxTimer = null;
        _monitorTimer?.Stop();
        _monitorTimer = null;
        _discoveryTimer?.Stop();
        _discoveryTimer = null;

        _closing.Cancel();
        _closing.Dispose();

        InboxDashboardView.SwitchProfileRequested -= _viewModel.SwitchInboxProfile;
        InboxDashboardView.QuitRequested -= Close;

        _viewModel.Dispose();
        _ipcServer?.Dispose();
    }

    private void OnWindowKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.KeyModifiers.HasFlag(KeyModifiers.Control))
        {
            if (e.Key == Key.D1)
            {
                _viewModel.SelectedTopTabIndex = MainWindowViewModel.InboxTabIndex;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.D2)
            {
                _viewModel.SelectedTopTabIndex = MainWindowViewModel.EngageTabIndex;
                e.Handled = true;
                return;
            }
            if (e.Key == Key.D3)
            {
                _viewModel.SelectedTopTabIndex = MainWindowViewModel.MyPrsTabIndex;
                e.Handled = true;
                return;
            }
        }

        if (_viewModel.SelectedTopTabIndex == MainWindowViewModel.InboxTabIndex &&
            _viewModel.HasActiveInbox &&
            InboxDashboardView.HandleKeyDown(e))
        {
            e.Handled = true;
            return;
        }

        if (e.Key == Key.F10)
        {
            Close();
            e.Handled = true;
        }
    }

    private async void OnMonitorAllPrsClick(object? sender, RoutedEventArgs e) =>
        await _viewModel.StartMonitoringAsync(null, _closing.Token);

    private async void OnMonitorSinglePrClick(object? sender, RoutedEventArgs e) =>
        await _viewModel.StartMonitoringAsync(_viewModel.PrTargetInput, _closing.Token);

    private async void OnPrTargetKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            await _viewModel.StartMonitoringAsync(_viewModel.PrTargetInput, _closing.Token);
        }
    }

    private void OnRefreshMonitorsClick(object? sender, RoutedEventArgs e) =>
        _viewModel.DiscoverActiveMonitors(includeDismissed: true);

    private void OnToggleMonitorTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MonitorTabItem tab })
            _viewModel.ToggleMonitorTab(tab);
    }

    private async void OnMonitorShownClick(object? sender, RoutedEventArgs e) =>
        await _viewModel.MonitorShownAsync();

    private void OnPauseShownClick(object? sender, RoutedEventArgs e) =>
        _viewModel.PauseShown();

    private void OnCloseMonitorTabClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MonitorTabItem tab })
            _viewModel.CloseMonitorTab(tab);
    }

    private void OnCloseEngageChatClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: EngageChatViewModel chat })
            _viewModel.CloseEngageChat(chat);
    }
}
