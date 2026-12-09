// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PrCopilot.UI.Views;

internal sealed partial class ConfirmDialog : Window
{
    public ConfirmDialog()
    {
        InitializeComponent();
    }

    public ConfirmDialog(string title, string message, string approveText) : this()
    {
        Title = title;
        MessageBox.Text = message;
        ApproveButton.Content = approveText;
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(false);

    private void OnApproveClick(object? sender, RoutedEventArgs e) => Close(true);
}
