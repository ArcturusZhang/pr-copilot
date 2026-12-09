// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using PrCopilot.Inbox;

namespace PrCopilot.UI.Views;

internal sealed partial class ProfilePickerWindow : Window
{
    private readonly Action<string> _onOpen;

    public ProfilePickerWindow() : this([], null, _ => { })
    {
    }

    public ProfilePickerWindow(IReadOnlyList<DiscoveredProfile> profiles, string? initialError, Action<string> onOpen)
    {
        _onOpen = onOpen;
        InitializeComponent();
        ProfileList.ItemsSource = profiles;
        if (profiles.Count > 0)
            ProfileList.SelectedIndex = 0;
        if (!string.IsNullOrWhiteSpace(initialError))
            ShowError(initialError);
    }

    private void OnProfileSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (ProfileList.SelectedItem is DiscoveredProfile profile)
            ProfilePathBox.Text = profile.ProfileDirectory;
    }

    private void OnProfileDoubleTapped(object? sender, TappedEventArgs e) => TryOpen();

    private void OnOpenClick(object? sender, RoutedEventArgs e) => TryOpen();

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();

    private void TryOpen()
    {
        var candidate = (ProfilePathBox.Text ?? "").Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            ShowError("Select a discovered profile or enter a valid gh-inbox profile path.");
            return;
        }
        try
        {
            var validated = InboxPaths.ValidateProfile(candidate);
            _onOpen(validated);
            Close();
        }
        catch (ArgumentException ex)
        {
            ShowError(ex.Message);
        }
    }

    private void ShowError(string message)
    {
        ErrorLabel.Text = message;
        ErrorBanner.IsVisible = true;
    }
}
