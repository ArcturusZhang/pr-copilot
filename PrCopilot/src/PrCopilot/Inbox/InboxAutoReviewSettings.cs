// Licensed under the MIT License.

using System.Text.Json;

namespace PrCopilot.Inbox;

/// <summary>Re-reads options.json when it changes, so editing it pauses or reshapes auto review without a restart.</summary>
internal sealed class InboxAutoReviewSettings(InboxOptions initial, string? path = null)
{
    private readonly InboxOptions _initial = initial;
    private readonly object _gate = new();
    private InboxOptions _currentOptions = initial;
    private InboxAutoReviewOptions _current = initial.AutoReview;
    private (DateTime WrittenAt, long Length)? _stamp;

    public InboxAutoReviewSettings(InboxAutoReviewOptions initial, string? path = null)
        : this(new InboxOptions { AutoReview = initial }, path)
    {
    }

    public string? Error { get; private set; }

    public InboxAutoReviewOptions Current
    {
        get
        {
            Refresh();
            return _current;
        }
    }

    public InboxOptions CurrentOptions
    {
        get
        {
            Refresh();
            return _currentOptions;
        }
    }

    private void Refresh()
    {
        if (path == null)
            return;
        lock (_gate)
        {
            var file = new FileInfo(path);
            if (!file.Exists)
            {
                _currentOptions = _initial;
                _current = _initial.AutoReview;
                return;
            }
            var stamp = (file.LastWriteTimeUtc, file.Length);
            if (_stamp == stamp)
                return;
            try
            {
                var options = InboxJson.Deserialize<InboxOptions>(File.ReadAllText(path));
                options.Validate();
                _currentOptions = options;
                _current = options.AutoReview;
                Error = null;
            }
            catch (IOException)
            {
                // Likely mid-save; keep the last good options and read again next time.
                return;
            }
            catch (Exception ex) when (ex is JsonException or ArgumentException or InvalidOperationException or UnauthorizedAccessException)
            {
                _current = _current with { Enabled = false };
                Error = $"options.json is invalid, so auto review is paused: {ex.Message}";
            }
            _stamp = stamp;
        }
    }
}
