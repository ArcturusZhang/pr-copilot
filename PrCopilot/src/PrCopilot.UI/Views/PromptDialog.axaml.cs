// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PrCopilot.UI.Views;

internal sealed partial class PromptDialog : Window
{
    private readonly Func<string, string?> _validate;

    public PromptDialog() : this("", "", "", _ => null)
    {
    }

    public PromptDialog(string title, string message, string initial, Func<string, string?> validate)
    {
        _validate = validate;
        InitializeComponent();
        Title = title;
        MessageBox.Text = message;
        InputBox.Text = initial;
        Opened += (_, _) =>
        {
            InputBox.Focus();
            InputBox.SelectAll();
        };
    }

    private void OnCancelClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnContinueClick(object? sender, RoutedEventArgs e)
    {
        var text = InputBox.Text ?? "";
        var error = _validate(text);
        if (error != null)
        {
            ErrorText.Text = error;
            ErrorText.IsVisible = true;
            return;
        }
        Close(text);
    }
}
