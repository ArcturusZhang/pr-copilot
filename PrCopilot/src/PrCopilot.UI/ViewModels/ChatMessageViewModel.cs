// Licensed under the MIT License.

using Avalonia.Media;

namespace PrCopilot.UI.ViewModels;

internal sealed class ChatMessageViewModel : ViewModelBase
{
    private static readonly IBrush UserBrush = new SolidColorBrush(Color.Parse("#2563EB"));
    private static readonly IBrush AssistantBrush = new SolidColorBrush(Color.Parse("#0D9488"));
    private static readonly IBrush ToolBrush = new SolidColorBrush(Color.Parse("#6B7280"));
    private static readonly IBrush SystemBrush = new SolidColorBrush(Color.Parse("#7C3AED"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#DC2626"));

    private string _content;

    public ChatMessageViewModel(string role, string content, DateTimeOffset? timestamp = null)
    {
        Role = role;
        _content = content;
        TimestampText = (timestamp ?? DateTimeOffset.Now).LocalDateTime.ToString("HH:mm:ss");
        RoleBrush = role switch
        {
            "User" => UserBrush,
            "Assistant" => AssistantBrush,
            "Tool" => ToolBrush,
            "Error" => ErrorBrush,
            _ => SystemBrush
        };
    }

    public string Role { get; }
    public string TimestampText { get; }
    public IBrush RoleBrush { get; }

    public string Content
    {
        get => _content;
        set => SetProperty(ref _content, value);
    }

    public void Append(string delta) => Content += delta;
}
