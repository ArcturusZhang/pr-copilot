// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Interactivity;

namespace PrCopilot.UI.Views;

internal sealed partial class TextViewerDialog : Window
{
    public TextViewerDialog()
    {
        InitializeComponent();
    }

    public TextViewerDialog(string title, string text) : this()
    {
        Title = title;
        ContentBox.Text = text;
    }

    private void OnCloseClick(object? sender, RoutedEventArgs e) => Close();
}
