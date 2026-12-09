// Licensed under the MIT License.

using System.Collections.ObjectModel;
using System.Diagnostics;
using System.Reflection;
using Avalonia.Media;
using Avalonia.Threading;
using PrCopilot.Services;
using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class MonitorViewModel : ViewModelBase, IDisposable
{
    private static readonly string[] SpinnerFrames = ["⠋", "⠙", "⠹", "⠸", "⠼", "⠴", "⠦", "⠧", "⠇", "⠏"];
    private static readonly IBrush SuccessBrush = new SolidColorBrush(Color.Parse("#16A34A"));
    private static readonly IBrush ErrorBrush = new SolidColorBrush(Color.Parse("#DC2626"));
    private static readonly IBrush WarningBrush = new SolidColorBrush(Color.Parse("#D97706"));
    private static readonly IBrush InfoBrush = new SolidColorBrush(Color.Parse("#0284C7"));
    private static readonly IBrush MutedBrush = new SolidColorBrush(Color.Parse("#6B7280"));

    private readonly int _prNumber;
    private readonly string _logFile;
    private readonly string _triggerFile;
    private readonly string? _debugFile;
    private readonly string? _pidFile;
    private readonly string _serverPidFile;
    private readonly string _versionFilePath;
    private readonly string _currentVersion;
    private readonly Action<Action> _dispatch;
    private readonly Func<DateTime> _now;
    private readonly MonitorLogState _logState = new();

    private string _headerText;
    private string? _prUrl;
    private bool _headerLoaded;
    private string _ciTitle = "CI: waiting for data...";
    private string _ciSummary = "";
    private IBrush _ciBrush = MutedBrush;
    private string _approvalsTitle = "Approvals: waiting for data...";
    private string _approvalsSummary = "";
    private string _staleApprovalsText = "";
    private bool _hasStaleApprovals;
    private IBrush _approvalsBrush = MutedBrush;
    private string _unresolvedTitle = "Comments: waiting for data...";
    private IBrush _unresolvedBrush = MutedBrush;
    private string _waitingTitle = "Waiting for reply: waiting for data...";
    private IBrush _waitingBrush = MutedBrush;
    private string _updatedText = "";
    private double _progressFraction;
    private string _statusText = "Waiting...";
    private IBrush _statusBrush = InfoBrush;
    private bool _canCheckNow;
    private bool _isCheckNowVisible = true;
    private bool _isExtendVisible;
    private string _versionText;
    private IBrush _versionBrush = MutedBrush;
    private bool _isDebugExpanded;

    private bool _checkRequested;
    private int _countdownTotal;
    private DateTime _countdownStart;
    private bool _isCountingDown;
    private bool _isChecking;
    private bool _isAfterHoursPaused;
    private bool _waitingOnAction;
    private int _spinnerIndex;
    private DateTime _lastVersionCheck = DateTime.MinValue;
    private DateTime _lastServerPidCheck = DateTime.MinValue;
    private int? _serverPid;
    private DateTime? _stopCloseAt;
    private bool _closeRequested;
    private long _debugByteOffset;
    private volatile bool _debugLoading;
    private bool _disposed;

    public MonitorViewModel(
        int prNumber,
        string logFile,
        string triggerFile,
        string? debugFile = null,
        bool managePidFile = false,
        Action<Action>? dispatch = null,
        Func<DateTime>? now = null)
    {
        _prNumber = prNumber;
        _logFile = logFile;
        _triggerFile = triggerFile;
        _debugFile = string.IsNullOrWhiteSpace(debugFile) ? null : debugFile;
        _dispatch = dispatch ?? (action => Dispatcher.UIThread.Post(action));
        _now = now ?? (() => DateTime.Now);
        _serverPidFile = logFile + ".server.pid";
        _versionFilePath = Path.Combine(AppContext.BaseDirectory, "version.txt");

        var rawVersion = Assembly.GetExecutingAssembly()
            .GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion
            ?? Assembly.GetExecutingAssembly().GetName().Version?.ToString() ?? "?";
        var plusIdx = rawVersion.IndexOf('+');
        _currentVersion = plusIdx >= 0 ? rawVersion[..plusIdx] : rawVersion;
        _versionText = $"pr-copilot {_currentVersion}";

        var (header, url, loaded) = MonitorLogParser.TryReadHeader(logFile, prNumber);
        _headerText = $"🔗 {header}";
        _prUrl = url;
        _headerLoaded = loaded;

        if (managePidFile)
        {
            _pidFile = logFile + ".viewer.pid";
            try { File.WriteAllText(_pidFile, Environment.ProcessId.ToString()); } catch { }
        }

        TryReadServerPid();
        WriteViewerDebugLog($"Viewer started: version={_currentVersion} versionFile={_versionFilePath}");
        PollOnce();
    }

    public event Action? CloseRequested;

    public string WindowTitle => $"PR Monitor #{_prNumber}";
    public bool HasDebugFile => _debugFile != null;
    public ObservableCollection<MonitorFailureViewModel> Failures { get; } = [];
    public ObservableCollection<MonitorCommentViewModel> UnresolvedComments { get; } = [];
    public ObservableCollection<MonitorCommentViewModel> WaitingForReply { get; } = [];
    public ObservableCollection<string> DebugLines { get; } = [];

    public string HeaderText
    {
        get => _headerText;
        private set => SetProperty(ref _headerText, value);
    }

    public string? PrUrl
    {
        get => _prUrl;
        private set
        {
            if (SetProperty(ref _prUrl, value))
                OnPropertyChanged(nameof(HasPrUrl));
        }
    }

    public bool HasPrUrl => !string.IsNullOrWhiteSpace(_prUrl);

    public string CiTitle
    {
        get => _ciTitle;
        private set => SetProperty(ref _ciTitle, value);
    }

    public string CiSummary
    {
        get => _ciSummary;
        private set => SetProperty(ref _ciSummary, value);
    }

    public IBrush CiBrush
    {
        get => _ciBrush;
        private set => SetProperty(ref _ciBrush, value);
    }

    public string ApprovalsTitle
    {
        get => _approvalsTitle;
        private set => SetProperty(ref _approvalsTitle, value);
    }

    public string ApprovalsSummary
    {
        get => _approvalsSummary;
        private set => SetProperty(ref _approvalsSummary, value);
    }

    public string StaleApprovalsText
    {
        get => _staleApprovalsText;
        private set => SetProperty(ref _staleApprovalsText, value);
    }

    public bool HasStaleApprovals
    {
        get => _hasStaleApprovals;
        private set => SetProperty(ref _hasStaleApprovals, value);
    }

    public IBrush ApprovalsBrush
    {
        get => _approvalsBrush;
        private set => SetProperty(ref _approvalsBrush, value);
    }

    public string UnresolvedTitle
    {
        get => _unresolvedTitle;
        private set => SetProperty(ref _unresolvedTitle, value);
    }

    public IBrush UnresolvedBrush
    {
        get => _unresolvedBrush;
        private set => SetProperty(ref _unresolvedBrush, value);
    }

    public string WaitingTitle
    {
        get => _waitingTitle;
        private set => SetProperty(ref _waitingTitle, value);
    }

    public IBrush WaitingBrush
    {
        get => _waitingBrush;
        private set => SetProperty(ref _waitingBrush, value);
    }

    public string UpdatedText
    {
        get => _updatedText;
        private set => SetProperty(ref _updatedText, value);
    }

    public double ProgressFraction
    {
        get => _progressFraction;
        private set => SetProperty(ref _progressFraction, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public IBrush StatusBrush
    {
        get => _statusBrush;
        private set => SetProperty(ref _statusBrush, value);
    }

    public bool CanCheckNow
    {
        get => _canCheckNow;
        private set => SetProperty(ref _canCheckNow, value);
    }

    public bool IsCheckNowVisible
    {
        get => _isCheckNowVisible;
        private set => SetProperty(ref _isCheckNowVisible, value);
    }

    public bool IsExtendVisible
    {
        get => _isExtendVisible;
        private set => SetProperty(ref _isExtendVisible, value);
    }

    public string VersionText
    {
        get => _versionText;
        private set => SetProperty(ref _versionText, value);
    }

    public IBrush VersionBrush
    {
        get => _versionBrush;
        private set => SetProperty(ref _versionBrush, value);
    }

    public bool IsDebugExpanded
    {
        get => _isDebugExpanded;
        private set
        {
            if (SetProperty(ref _isDebugExpanded, value))
                OnPropertyChanged(nameof(DebugToggleText));
        }
    }

    public string DebugToggleText => _isDebugExpanded ? "Hide Debug Output" : "See Debug Output";

    public void PollOnce()
    {
        if (_disposed)
            return;

        var now = _now();
        if (!_headerLoaded && File.Exists(_logFile))
        {
            var (header, url, loaded) = MonitorLogParser.TryReadHeader(_logFile, _prNumber);
            if (loaded)
            {
                HeaderText = $"🔗 {header}";
                PrUrl = url;
                _headerLoaded = true;
            }
        }

        var hadUpdate = MonitorLogParser.ReadAndApply(_logFile, _logState);
        if (hadUpdate)
            ApplyParsedSections(now);

        if (hadUpdate && !_logState.IsTerminal)
        {
            _isChecking = false;
            _checkRequested = false;
            _waitingOnAction = false;
            IsCheckNowVisible = true;
            CanCheckNow = _isCountingDown;
        }

        CheckForInstalledUpgrade(now);
        CheckServerLiveness(now);

        if (_logState.IsTerminal)
        {
            RenderTerminalState(now);
            return;
        }

        if (_waitingOnAction)
            return;

        if (_checkRequested && !hadUpdate)
        {
            StatusText = $"{NextSpinner()} Check requested — waiting for worker...";
            StatusBrush = InfoBrush;
            return;
        }

        if (_isChecking)
        {
            StatusText = $"{NextSpinner()} Checking status now...";
            StatusBrush = InfoBrush;
            ProgressFraction = 100;
            CanCheckNow = false;
            return;
        }

        if (_isCountingDown)
        {
            var elapsed = (now - _countdownStart).TotalSeconds;
            var remaining = Math.Max(0, _countdownTotal - elapsed);
            if (remaining <= 0)
            {
                _isChecking = true;
                _isCountingDown = false;
                CanCheckNow = false;
                WriteTriggerFile(now.ToString("o"));
                StatusText = $"{NextSpinner()} Checking status now...";
                StatusBrush = InfoBrush;
                ProgressFraction = 100;
            }
            else
            {
                ProgressFraction = Math.Min(100, elapsed / Math.Max(1, _countdownTotal) * 100);
                StatusText = $"💤 Next check in {(int)remaining}s";
                StatusBrush = InfoBrush;
            }
        }
        else if (!_isAfterHoursPaused)
        {
            StatusText = $"{NextSpinner()} Waiting for status...";
            StatusBrush = InfoBrush;
            ProgressFraction = 0;
            CanCheckNow = false;
        }

        if (HasDebugFile && _isDebugExpanded)
            LoadDebugLinesAsync();
    }

    public void CheckNow()
    {
        try
        {
            WriteTriggerFile(_now().ToString("o"));
            _checkRequested = true;
            _isCountingDown = false;
            StatusText = "⚡ Check requested — waiting for worker...";
            StatusBrush = InfoBrush;
            CanCheckNow = false;
            ProgressFraction = 100;
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
            StatusBrush = ErrorBrush;
        }
    }

    public void ExtendAfterHours()
    {
        try
        {
            WriteTriggerFile($"EXTEND|{_now():o}");
            _isAfterHoursPaused = false;
            IsExtendVisible = false;
            StatusText = "⚡ Resuming monitoring for 2 hours...";
            StatusBrush = InfoBrush;
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
            StatusBrush = ErrorBrush;
        }
    }

    public void TriggerWaitingAction(MonitorCommentViewModel comment)
    {
        if (string.IsNullOrWhiteSpace(comment.ThreadId))
            return;

        try
        {
            WriteTriggerFile($"ACTION|{comment.ThreadId}");
            _waitingOnAction = true;
            StatusText = $"⏳ Waiting on user action for {comment.Author}'s comment...";
            StatusBrush = WarningBrush;
            ProgressFraction = 100;
            CanCheckNow = false;
        }
        catch (Exception ex)
        {
            StatusText = $"Error: {ex.Message}";
            StatusBrush = ErrorBrush;
        }
    }

    public void ToggleDebugPanel()
    {
        IsDebugExpanded = !IsDebugExpanded;
        if (IsDebugExpanded && HasDebugFile)
            LoadDebugLinesAsync();
    }

    public static void OpenUrl(string? url, Func<ProcessStartInfo, Process?>? startProcess = null)
    {
        if (string.IsNullOrWhiteSpace(url))
            return;
        try
        {
            using var process = (startProcess ?? Process.Start)(InboxViewerDisplay.BrowserStartInfo(url));
        }
        catch
        {
        }
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_pidFile != null)
        {
            try { File.Delete(_pidFile); } catch { }
        }
    }

    private void ApplyParsedSections(DateTime now)
    {
        if (_logState.HasChecks)
        {
            var parts = new List<string>();
            if (_logState.ChecksPassed > 0) parts.Add($"✅ {_logState.ChecksPassed} passed");
            if (_logState.ChecksInProgress > 0) parts.Add($"⏳ {_logState.ChecksInProgress} in progress");
            if (_logState.ChecksPending > 0) parts.Add($"⏸️ {_logState.ChecksPending} pending");
            if (_logState.ChecksFailed > 0) parts.Add($"❌ {_logState.ChecksFailed} failed");
            var queued = _logState.ChecksTotal - _logState.ChecksPassed - _logState.ChecksFailed - _logState.ChecksInProgress - _logState.ChecksPending;
            if (queued > 0) parts.Add($"⏸️ {queued} queued");

            CiTitle = $"CI ({_logState.ChecksPassed}/{_logState.ChecksTotal})";
            CiSummary = parts.Count > 0 ? string.Join("  ", parts) : "No checks reported";
            CiBrush = _logState.ChecksFailed > 0 ? ErrorBrush : _logState.ChecksInProgress > 0 ? InfoBrush : SuccessBrush;

            Failures.Clear();
            foreach (var failure in _logState.Failures)
                Failures.Add(new MonitorFailureViewModel(failure));
        }

        if (_logState.HasApprovals)
        {
            ApprovalsTitle = _logState.Approvals.Count > 0
                ? $"Approvals ({_logState.Approvals.Count})"
                : "Approvals";
            ApprovalsSummary = _logState.Approvals.Count > 0
                ? string.Join("  ", _logState.Approvals)
                : "none";
            if (_logState.StaleApprovals.Count > 0)
            {
                StaleApprovalsText = $"Stale ({_logState.StaleApprovals.Count}): {string.Join(", ", _logState.StaleApprovals)}";
                HasStaleApprovals = true;
            }
            else
            {
                StaleApprovalsText = "";
                HasStaleApprovals = false;
            }
            ApprovalsBrush = _logState.Approvals.Count > 0 ? SuccessBrush : MutedBrush;
        }

        if (_logState.HasUnresolved)
        {
            UnresolvedComments.Clear();
            foreach (var entry in _logState.UnresolvedComments)
                UnresolvedComments.Add(new MonitorCommentViewModel(entry));
            UnresolvedTitle = UnresolvedComments.Count > 0
                ? $"⚠️ {UnresolvedComments.Count} need action"
                : "✅ no comments need action";
            UnresolvedBrush = UnresolvedComments.Count > 0 ? WarningBrush : SuccessBrush;
        }

        if (_logState.HasWaitingForReply)
        {
            WaitingForReply.Clear();
            foreach (var entry in _logState.WaitingForReply)
                WaitingForReply.Add(new MonitorCommentViewModel(entry, maxSummaryLength: 75));
            WaitingTitle = WaitingForReply.Count > 0
                ? $"⏳ {WaitingForReply.Count} waiting for reply"
                : "⏳ no threads awaiting reply";
            WaitingBrush = WaitingForReply.Count > 0 ? MutedBrush : SuccessBrush;
        }

        if (_logState.LastUpdated != null)
            UpdatedText = $"Last updated: {_logState.LastUpdated}";

        if (_logState.NextCheckSeconds is { } ncs)
        {
            _countdownTotal = ncs;
            _countdownStart = now;
            _isCountingDown = true;
        }

        if (_logState.AfterHours && !_waitingOnAction)
        {
            var wakeTime = now.AddSeconds(_countdownTotal);
            StatusText = $"🌙 Paused until {wakeTime:ddd h:mm tt}";
            StatusBrush = MutedBrush;
            _isCountingDown = false;
            _isAfterHoursPaused = true;
            IsExtendVisible = true;
        }
        else
        {
            _isAfterHoursPaused = false;
            IsExtendVisible = false;
        }
    }

    private void RenderTerminalState(DateTime now)
    {
        var emoji = TerminalStatePresentation.GetEmoji(_logState.TerminalState);
        var color = TerminalStatePresentation.GetColor(_logState.TerminalState) switch
        {
            TerminalStateColor.Success => SuccessBrush,
            TerminalStateColor.Error => ErrorBrush,
            TerminalStateColor.Stopped => MutedBrush,
            _ => WarningBrush
        };

        StatusText = _logState.TerminalState == "stopped"
            ? $"{emoji} {_logState.TerminalDescription} — closing in 5 seconds..."
            : _logState.TerminalState == TerminalStatePresentation.AutoWorkingState
                ? $"{emoji} {_logState.TerminalDescription} — no action needed"
                : $"{emoji} {_logState.TerminalDescription} — check your Copilot CLI window";
        StatusBrush = color;
        ProgressFraction = 0;
        IsCheckNowVisible = false;
        CanCheckNow = false;

        if (_logState.TerminalState == "stopped")
        {
            _stopCloseAt ??= now.AddSeconds(5);
            if (!_closeRequested && now >= _stopCloseAt.Value)
            {
                _closeRequested = true;
                CloseRequested?.Invoke();
            }
        }
    }

    private void CheckForInstalledUpgrade(DateTime now)
    {
        if ((now - _lastVersionCheck).TotalSeconds < 30)
            return;
        _lastVersionCheck = now;
        try
        {
            if (File.Exists(_versionFilePath))
            {
                var diskVersion = File.ReadAllText(_versionFilePath).Trim();
                WriteViewerDebugLog($"Version check: running={_currentVersion} disk={diskVersion}");
                if (VersionComparer.IsNewer(_currentVersion, diskVersion))
                {
                    VersionText = $"pr-copilot {_currentVersion}  ·  ⬆ {diskVersion} available — restart to update";
                    VersionBrush = WarningBrush;
                    WriteViewerDebugLog($"Version upgrade available: {_currentVersion} → {diskVersion}");
                }
            }
        }
        catch (Exception ex)
        {
            WriteViewerDebugLog($"Version check error: {ex.Message}");
        }
    }

    private void CheckServerLiveness(DateTime now)
    {
        if (_logState.IsTerminal || (now - _lastServerPidCheck).TotalSeconds < 10)
            return;
        _lastServerPidCheck = now;
        if (!TryReadServerPid() || !_serverPid.HasValue)
            return;

        try
        {
            Process.GetProcessById(_serverPid.Value);
        }
        catch (ArgumentException)
        {
            WriteViewerDebugLog($"Server process {_serverPid.Value} no longer running — treating as shutdown");
            _logState.IsTerminal = true;
            _logState.TerminalState = "stopped";
            _logState.TerminalDescription = "Server process exited";
            _isCountingDown = false;
        }
        catch (Exception ex)
        {
            WriteViewerDebugLog($"PID liveness check error: {ex.Message}");
        }
    }

    private bool TryReadServerPid()
    {
        try
        {
            if (!File.Exists(_serverPidFile))
                return true;
            var pidText = File.ReadAllText(_serverPidFile).Trim();
            if (int.TryParse(pidText, out var pid))
            {
                _serverPid = pid;
                return true;
            }
            return false;
        }
        catch
        {
            return false;
        }
    }

    private void LoadDebugLinesAsync()
    {
        if (_debugFile == null || _debugLoading)
            return;
        _debugLoading = true;
        var offset = _debugByteOffset;
        _ = Task.Run(() => MonitorDebugLogReader.ReadIncremental(_debugFile, offset))
            .ContinueWith(task =>
            {
                _dispatch(() =>
                {
                    try
                    {
                        if (_disposed || !task.IsCompletedSuccessfully)
                            return;
                        var (newLines, newOffset, truncated) = task.Result;
                        _debugByteOffset = newOffset;
                        if (truncated)
                            DebugLines.Clear();
                        foreach (var line in newLines)
                            DebugLines.Add(line);
                    }
                    finally
                    {
                        _debugLoading = false;
                    }
                });
            }, TaskScheduler.Default);
    }

    private void WriteTriggerFile(string content)
    {
        var dir = Path.GetDirectoryName(_triggerFile);
        if (dir != null && !Directory.Exists(dir))
            Directory.CreateDirectory(dir);
        File.WriteAllText(_triggerFile, content);
    }

    private void WriteViewerDebugLog(string message)
    {
        if (_debugFile == null)
            return;
        try { File.AppendAllText(_debugFile, $"[VIEWER {_now():HH:mm:ss}] {message}{Environment.NewLine}"); } catch { }
    }

    private string NextSpinner() => SpinnerFrames[_spinnerIndex++ % SpinnerFrames.Length];
}
