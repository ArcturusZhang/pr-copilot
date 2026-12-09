// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Interactivity;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class MonitorView : UserControl
{
    public MonitorView()
    {
        InitializeComponent();
    }

    private void OnHeaderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MonitorViewModel vm)
            MonitorViewModel.OpenUrl(vm.PrUrl);
    }

    private void OnUrlButtonClick(object? sender, RoutedEventArgs e)
    {
        if (sender is Button { Tag: string url })
            MonitorViewModel.OpenUrl(url);
    }

    private void OnWaitingActionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is MonitorViewModel vm && sender is Button { Tag: MonitorCommentViewModel comment })
            vm.TriggerWaitingAction(comment);
    }

    private void OnCheckNowClick(object? sender, RoutedEventArgs e) => (DataContext as MonitorViewModel)?.CheckNow();

    private void OnExtendClick(object? sender, RoutedEventArgs e) => (DataContext as MonitorViewModel)?.ExtendAfterHours();

    private void OnToggleDebugClick(object? sender, RoutedEventArgs e) => (DataContext as MonitorViewModel)?.ToggleDebugPanel();
}
