// Licensed under the MIT License.

using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class InProcessPrMonitorView : UserControl
{
    private InProcessPrMonitorViewModel? _boundVm;

    public InProcessPrMonitorView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundVm != null)
            _boundVm.AgentMessages.CollectionChanged -= OnMessagesChanged;
        _boundVm = DataContext as InProcessPrMonitorViewModel;
        if (_boundVm != null)
            _boundVm.AgentMessages.CollectionChanged += OnMessagesChanged;
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        AgentScroller.ScrollToEnd();

    private void OnHeaderClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm)
            vm.OpenUrl(vm.PrUrl);
    }

    private void OnUrlClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm && sender is Button { Tag: string url })
            vm.OpenUrl(url);
    }

    private void OnToggleMonitoringClick(object? sender, RoutedEventArgs e) =>
        (DataContext as InProcessPrMonitorViewModel)?.ToggleMonitoring();

    private async void OnCheckNowClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm)
            await vm.PollNowAsync();
    }

    private async void OnActionChoiceClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm && sender is Button { Tag: MonitorActionChoiceViewModel choice })
            await vm.ExecuteActionChoiceAsync(choice);
    }

    private void OnWaitingActionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm && sender is Button { Tag: MonitorCommentViewModel comment })
            vm.TriggerWaitingCommentAction(comment);
    }

    private async void OnSendClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm)
            await vm.SendChatMessageAsync();
    }

    private async void OnChatKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is InProcessPrMonitorViewModel vm)
        {
            e.Handled = true;
            await vm.SendChatMessageAsync();
        }
    }

    private async void OnAbortClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is InProcessPrMonitorViewModel vm)
            await vm.AbortAgentAsync();
    }
}
