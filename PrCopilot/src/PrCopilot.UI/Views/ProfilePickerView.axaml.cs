// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class ProfilePickerView : UserControl
{
    private CancellationTokenSource _lifetime = new();

    public ProfilePickerView()
    {
        InitializeComponent();
        DetachedFromVisualTree += (_, _) =>
        {
            _lifetime.Cancel();
            _lifetime.Dispose();
            _lifetime = new CancellationTokenSource();
        };
    }

    private void OnProfileDoubleTapped(object? sender, TappedEventArgs e) =>
        (DataContext as ProfilePickerViewModel)?.TryOpenExisting(startManager: false);

    private void OnOpenClick(object? sender, RoutedEventArgs e) =>
        (DataContext as ProfilePickerViewModel)?.TryOpenExisting(startManager: false);

    private void OnOpenAndStartClick(object? sender, RoutedEventArgs e) =>
        (DataContext as ProfilePickerViewModel)?.TryOpenExisting(startManager: true);

    private async void OnInitializeClick(object? sender, RoutedEventArgs e)
    {
        if (DataContext is ProfilePickerViewModel vm)
            await vm.InitializeProfileAsync(_lifetime.Token);
    }

    private async void OnHostKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter && DataContext is ProfilePickerViewModel vm)
        {
            e.Handled = true;
            await vm.InitializeProfileAsync(_lifetime.Token);
        }
    }
}
