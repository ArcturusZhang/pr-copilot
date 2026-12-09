// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PrCopilot.UI.ViewModels;

namespace PrCopilot.UI.Views;

internal sealed partial class ProfilePickerWindow : Window
{
    private readonly ProfilePickerViewModel _viewModel;
    private readonly CancellationTokenSource _closing = new();

    public ProfilePickerWindow() : this([], null, (_, _) => { })
    {
    }

    public ProfilePickerWindow(IReadOnlyList<DiscoveredProfile> profiles, string? initialError, Action<string, bool> onOpen)
        : this(new ProfilePickerViewModel(profiles, initialError, onOpen))
    {
    }

    internal ProfilePickerWindow(ProfilePickerViewModel viewModel)
    {
        _viewModel = viewModel;
        DataContext = viewModel;
        InitializeComponent();
        Closed += (_, _) =>
        {
            _closing.Cancel();
            _closing.Dispose();
        };
    }

    private void OnProfileDoubleTapped(object? sender, TappedEventArgs e)
    {
        if (_viewModel.TryOpenExisting(startManager: false))
            Close();
    }

    private void OnOpenClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.TryOpenExisting(startManager: false))
            Close();
    }

    private void OnOpenAndStartClick(object? sender, RoutedEventArgs e)
    {
        if (_viewModel.TryOpenExisting(startManager: true))
            Close();
    }

    private async void OnInitializeClick(object? sender, RoutedEventArgs e)
    {
        if (await _viewModel.InitializeProfileAsync(_closing.Token))
            Close();
    }

    private async void OnHostKeyDown(object? sender, KeyEventArgs e)
    {
        if (e.Key == Key.Enter)
        {
            e.Handled = true;
            if (await _viewModel.InitializeProfileAsync(_closing.Token))
                Close();
        }
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
