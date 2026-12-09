// Licensed under the MIT License.

using Avalonia.Controls;
using Avalonia.Interactivity;
using PrCopilot.UI.Services;

namespace PrCopilot.UI.Views;

internal sealed partial class ClarificationDialog : Window
{
    public ClarificationDialog() : this(new InboxClarificationPrompt("", 1, "owner/repo", 1, "PR", "", ""))
    {
    }

    public ClarificationDialog(InboxClarificationPrompt prompt)
    {
        InitializeComponent();
        HeaderText.Text = $"{prompt.Repository}#{prompt.Number} — {prompt.Title}";
        ContextBox.Text = prompt.AutoReviewContext;
    }

    private void OnDeferClick(object? sender, RoutedEventArgs e) => Close(null);

    private void OnHandToUserClick(object? sender, RoutedEventArgs e) =>
        Close(new InboxClarificationResolution(
            ReleaseForAutoReview: false,
            Instructions: string.IsNullOrWhiteSpace(AnswerBox.Text) ? null : AnswerBox.Text.Trim(),
            HandToReadyQueue: true));

    private void OnReleaseClick(object? sender, RoutedEventArgs e) =>
        Close(new InboxClarificationResolution(
            ReleaseForAutoReview: true,
            Instructions: string.IsNullOrWhiteSpace(AnswerBox.Text) ? null : AnswerBox.Text.Trim(),
            HandToReadyQueue: false));
}
