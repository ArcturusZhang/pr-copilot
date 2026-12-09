// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Interactivity;
using Avalonia.Threading;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class MonitorWindow : Window
{
    private readonly MonitorViewModel _viewModel;
    private readonly bool _startPolling;
    private DispatcherTimer? _timer;

    public MonitorWindow() : this(new MonitorViewModel(1, "", "", null), startPolling: false)
    {
    }

    public MonitorWindow(MonitorViewModel viewModel, bool startPolling = true)
    {
        _viewModel = viewModel;
        _startPolling = startPolling;
        DataContext = viewModel;
        InitializeComponent();

        _viewModel.CloseRequested += OnCloseRequested;
        Opened += OnWindowOpened;
        Closed += OnWindowClosed;
    }

    private void OnWindowOpened(object? sender, EventArgs e)
    {
        if (!_startPolling || _timer != null)
            return;

        _timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(500) };
        _timer.Tick += (_, _) => _viewModel.PollOnce();
        _timer.Start();
    }

    private void OnWindowClosed(object? sender, EventArgs e)
    {
        _timer?.Stop();
        _timer = null;
        _viewModel.CloseRequested -= OnCloseRequested;
        _viewModel.Dispose();
    }

    private void OnCloseRequested() => Close();

    private void OnHeaderClick(object? sender, RoutedEventArgs e) => MonitorViewModel.OpenUrl(_viewModel.PrUrl);

    private void OnUrlButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url })
            MonitorViewModel.OpenUrl(url);
    }

    private void OnWaitingActionClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: MonitorCommentViewModel comment })
            _viewModel.TriggerWaitingAction(comment);
    }

    private void OnCheckNowClick(object? sender, RoutedEventArgs e) => _viewModel.CheckNow();

    private void OnExtendClick(object? sender, RoutedEventArgs e) => _viewModel.ExtendAfterHours();

    private void OnToggleDebugClick(object? sender, RoutedEventArgs e) => _viewModel.ToggleDebugPanel();
}
