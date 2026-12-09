// Licensed under the MIT License.

using System.Collections.Specialized;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class EngageChatView : UserControl
{
    private EngageChatViewModel? _boundVm;

    public EngageChatView()
    {
        InitializeComponent();
        DataContextChanged += OnDataContextChanged;
    }

    private void OnDataContextChanged(object? sender, EventArgs e)
    {
        if (_boundVm != null)
            _boundVm.Messages.CollectionChanged -= OnMessagesChanged;
        _boundVm = DataContext as EngageChatViewModel;
        if (_boundVm != null)
            _boundVm.Messages.CollectionChanged += OnMessagesChanged;
    }

    private void OnMessagesChanged(object? sender, NotifyCollectionChangedEventArgs e) =>
        ChatScroller.ScrollToEnd();

    private async void OnSendClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EngageChatViewModel vm)
            await vm.SendUserMessageAsync();
    }

    private async void OnInputKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && !e.KeyModifiers.HasFlag(KeyModifiers.Shift) && DataContext is EngageChatViewModel vm)
        {
            e.Handled = true;
            await vm.SendUserMessageAsync();
        }
    }

    private async void OnAbortClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EngageChatViewModel vm)
            await vm.AbortAsync();
    }

    private void OnOpenSourceClick(object? sender, RoutedEventArgs e) =>
        (DataContext as EngageChatViewModel)?.OpenSourceInBrowser();

    private async void OnMarkCompletedClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EngageChatViewModel vm)
            await vm.MarkOutcomeAsync(InboxWorkerStatus.Completed, "User marked engagement completed from PrCopilot.UI.");
    }

    private async void OnMarkWaitingClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EngageChatViewModel vm)
            await vm.MarkOutcomeAsync(InboxWorkerStatus.WaitingExternal, "User marked engagement waiting on external reply.");
    }

    private async void OnMarkNoActionClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EngageChatViewModel vm)
            await vm.MarkOutcomeAsync(InboxWorkerStatus.NoActionNeeded, "User marked engagement no action needed.");
    }

    private async void OnOpenTerminalClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is EngageChatViewModel vm)
            await vm.OpenInTerminalFallbackAsync();
    }
}
