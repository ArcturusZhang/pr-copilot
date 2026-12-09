// Licensed under the MIT License.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using System.Globalization;
using Avalonia.Media;
using Avalonia.Threading;
using PrCopilot.Inbox;
using PrCopilot.UI.Services;
using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class InboxViewModel : ViewModelBase, IDisposable
{
    private static readonly IBrush ConnectedBrush = new SolidColorBrush(Color.Parse("#16A34A"));
    private static readonly IBrush StaleBrush = new SolidColorBrush(Color.Parse("#D97706"));
    private static readonly IBrush DisconnectedBrush = new SolidColorBrush(Color.Parse("#DC2626"));

    private readonly InboxViewerModel _model = new();
    private readonly InboxViewerRpc _rpc;
    private readonly IDisposable? _viewerLock;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<string, string?, CancellationToken, Task>? _customStartManager;
    private readonly Func<string, bool> _isManagerRunning;
    private readonly ICopilotSdkService? _sdkService;
    private readonly Action<InboxEngagement>? _onOpenEngagementChat;
    private readonly Func<InboxClarificationPrompt, Task<InboxClarificationResolution?>>? _onClarificationNeeded;
    private readonly Action<Action> _dispatch;
    private InProcessInboxManagerHost? _inProcessManager;
    private bool _replacingRows;
    private bool _refreshRequested;
    private bool _startingManager;
    private bool _isManagerLogExpanded;
    private CopilotModelOption? _selectedModel;
    private string _activity = "";
    private InboxRowViewModel? _selectedRow;
    private int _selectedViewIndex;
    private string _searchText = "";
    private string _pageSizeText = "100";
    private string _healthText = "";
    private string _pageSummaryText = "";
    private string _noticeText = "";
    private string _detailText = "";
    private string _connectionStatusText = "CONNECTING";
    private IBrush _connectionStatusBrush = StaleBrush;
    private bool _disposed;

    public InboxViewModel(
        string profileDirectory,
        Func<InboxRpcRequest, CancellationToken, Task<InboxRpcResponse>> send,
        IDisposable? viewerLock = null,
        Action<Action>? dispatch = null,
        Func<DateTimeOffset>? utcNow = null,
        Func<string, string?, CancellationToken, Task>? startManager = null,
        Func<string, bool>? isManagerRunning = null,
        ICopilotSdkService? sdkService = null,
        Action<InboxEngagement>? onOpenEngagementChat = null,
        Func<InboxClarificationPrompt, Task<InboxClarificationResolution?>>? onClarificationNeeded = null)
    {
        ProfileDirectory = profileDirectory;
        _viewerLock = viewerLock;
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _customStartManager = startManager;
        _isManagerRunning = isManagerRunning ?? InboxManagerLauncher.IsManagerRunning;
        _sdkService = sdkService;
        _onOpenEngagementChat = onOpenEngagementChat;
        _onClarificationNeeded = onClarificationNeeded;
        _dispatch = dispatch ?? (action => Dispatcher.UIThread.Post(action));
        _rpc = new InboxViewerRpc(send, _dispatch);
        _selectedViewIndex = IndexOfView(_model.Query.View);
        _pageSizeText = _model.Query.Limit.ToString(CultureInfo.InvariantCulture);

        AvailableModels.Add(new CopilotModelOption("", "Default model"));
        _selectedModel = AvailableModels[0];
        Render();
    }

    public event Action<string, string>? AlertRequested;

    public string ProfileDirectory { get; }
    public InboxViewerModel Model => _model;
    public IReadOnlyList<InboxViewOption> Views => InboxViewOption.All;
    public ObservableCollection<InboxRowViewModel> Rows { get; } = [];
    public ObservableCollection<CopilotModelOption> AvailableModels { get; } = [];
    public ObservableCollection<string> ManagerLogLines { get; } = [];
    public Task PendingRpc => _rpc.Pending;
    public bool IsOwningInProcessManager => _inProcessManager?.IsOwningManager == true;

    public CopilotModelOption? SelectedModel
    {
        get => _selectedModel;
        set => SetProperty(ref _selectedModel, value);
    }

    public string? SelectedModelId =>
        string.IsNullOrWhiteSpace(_selectedModel?.Id) ? null : _selectedModel.Id;

    public bool IsManagerLogExpanded
    {
        get => _isManagerLogExpanded;
        set
        {
            if (SetProperty(ref _isManagerLogExpanded, value))
                OnPropertyChanged(nameof(ManagerLogToggleText));
        }
    }

    public string ManagerLogToggleText => _isManagerLogExpanded ? "Hide Manager Log" : "Manager Log";

    public string WindowTitle => $"GitHub Inbox — {Path.GetFileName(ProfileDirectory)}";

    public string ConnectionStatusText
    {
        get => _connectionStatusText;
        private set => SetProperty(ref _connectionStatusText, value);
    }

    public IBrush ConnectionStatusBrush
    {
        get => _connectionStatusBrush;
        private set => SetProperty(ref _connectionStatusBrush, value);
    }

    public string HealthText
    {
        get => _healthText;
        private set => SetProperty(ref _healthText, value);
    }

    public string PageSummaryText
    {
        get => _pageSummaryText;
        private set => SetProperty(ref _pageSummaryText, value);
    }

    public string NoticeText
    {
        get => _noticeText;
        private set => SetProperty(ref _noticeText, value);
    }

    public string DetailText
    {
        get => _detailText;
        private set => SetProperty(ref _detailText, value);
    }

    public int SelectedViewIndex
    {
        get => _selectedViewIndex;
        set
        {
            if (value < 0 || value >= Views.Count)
                return;
            if (SetProperty(ref _selectedViewIndex, value))
                ApplyCurrentFilter();
        }
    }

    public string SearchText
    {
        get => _searchText;
        set => SetProperty(ref _searchText, value);
    }

    public string PageSizeText
    {
        get => _pageSizeText;
        set => SetProperty(ref _pageSizeText, value);
    }

    public InboxRowViewModel? SelectedRow
    {
        get => _selectedRow;
        set
        {
            if (SetProperty(ref _selectedRow, value) && !_replacingRows)
            {
                var index = value == null ? -1 : Rows.IndexOf(value);
                _model.SelectIndex(index);
                RenderDetail();
                NotifyCommandStates();
            }
        }
    }

    public bool IsCurrentPage => _model.IsCurrentPage;
    public bool CanPreviousPage => _model.CanPreviousPage;
    public bool CanNextPage => _model.CanNextPage;
    public bool HasSelection => _model.CaptureSelection() != null;
    public bool HasSelectedWorker => _model.CaptureSelection()?.ActiveEngagementId != null;
    public bool CanEngageSelected => _model.CaptureSelection() is { ActiveEngagementId: null };
    public bool IsStartManagerVisible => !_model.IsConnected || _model.Snapshot is { IsRunning: false };
    public bool CanStartManager => !_startingManager && IsStartManagerVisible;
    public string StartManagerButtonText => _startingManager ? "Starting Manager..." : "Start Manager";
    public string PageButtonText => $"Page {_model.PageNumber} / {_model.PageCount}";

    public InboxQueueRow? CaptureSelection() => _model.CaptureSelection();

    public void RequestSnapshot()
    {
        if (_disposed)
            return;
        _refreshRequested = true;
        if (_rpc.IsBusy)
            return;
        var revision = _model.QueryRevision;
        _refreshRequested = false;
        _activity = "Loading the current page from the manager...";
        _rpc.TrySend(_model.SnapshotRequest(), response =>
        {
            var changed = _model.ApplySnapshot(response, revision);
            Render(changed);
            if (_refreshRequested || revision != _model.QueryRevision)
                RequestSnapshot();
        }, error =>
        {
            _model.MarkDisconnected(error);
            Render();
            if (_refreshRequested || revision != _model.QueryRevision)
                RequestSnapshot();
        });
        Render();
    }

    public string? ApplyCurrentFilter()
    {
        var viewKey = Views[Math.Clamp(_selectedViewIndex, 0, Views.Count - 1)].Key;
        if (!int.TryParse((_pageSizeText ?? "").Trim(), NumberStyles.None, CultureInfo.InvariantCulture, out var limit) ||
            limit is < 1 or > 500)
        {
            _model.Notice = "Page size must be a whole number from 1 through 500.";
            Render();
            return _model.Notice;
        }

        if (_model.SetFilter(viewKey, _searchText, limit))
        {
            Render();
            RequestSnapshot();
        }
        return null;
    }

    public void ClearSearch()
    {
        SearchText = "";
        ApplyCurrentFilter();
    }

    public void ChangePage(int page)
    {
        if (page < 1)
            return;
        if (_model.GoToPage(page))
        {
            Render();
            RequestSnapshot();
        }
    }

    public void RefreshManager() => SendAction(new InboxRpcRequest { Operation = InboxRpcOperation.Refresh });

    public async Task LoadModelsAsync(CancellationToken cancellationToken = default)
    {
        if (_sdkService == null || _disposed)
            return;
        try
        {
            var models = await _sdkService.GetModelsAsync(forceRefresh: false, cancellationToken).ConfigureAwait(false);
            _dispatch(() =>
            {
                if (_disposed)
                    return;
                var currentId = SelectedModelId;
                AvailableModels.Clear();
                AvailableModels.Add(new CopilotModelOption("", "Default model"));
                foreach (var model in models)
                    AvailableModels.Add(model);
                SelectedModel = AvailableModels.FirstOrDefault(m =>
                    string.Equals(m.Id, currentId ?? "", StringComparison.OrdinalIgnoreCase)) ?? AvailableModels[0];
            });
        }
        catch (Exception ex)
        {
            AppendManagerLog($"Could not load Copilot models (using default): {ex.Message}");
        }
    }

    public void ToggleManagerLog() => IsManagerLogExpanded = !IsManagerLogExpanded;

    public void AppendManagerLog(string message)
    {
        var line = $"[{DateTime.Now:HH:mm:ss}] {InboxViewerDisplay.Sanitize(message)}";
        _dispatch(() =>
        {
            if (_disposed)
                return;
            ManagerLogLines.Add(line);
            while (ManagerLogLines.Count > 500)
                ManagerLogLines.RemoveAt(0);
        });
    }

    public async Task StartManagerAsync(CancellationToken cancellationToken = default)
    {
        if (_disposed || _startingManager)
            return;

        if ((_model.IsConnected && _model.Snapshot is { IsRunning: true }) ||
            IsOwningInProcessManager ||
            _isManagerRunning(ProfileDirectory))
        {
            _model.Notice = "An inbox manager is already running for this profile. Refreshing snapshot...";
            Render();
            RequestSnapshot();
            return;
        }

        _startingManager = true;
        _model.Notice = _customStartManager == null && _sdkService != null
            ? "Starting in-process inbox manager..."
            : "Launching interactive Copilot CLI inbox manager...";
        Render();

        try
        {
            if (_customStartManager != null)
            {
                var host = _model.Snapshot?.Account.Host;
                await Task.Run(() => _customStartManager(ProfileDirectory, host, cancellationToken), cancellationToken);
                if (_disposed)
                    return;
                _model.Notice = "Inbox manager session launched. Waiting for it to connect...";
            }
            else if (_sdkService != null)
            {
                _inProcessManager ??= new InProcessInboxManagerHost(
                    ProfileDirectory,
                    _sdkService,
                    () => SelectedModelId,
                    AppendManagerLog,
                    engagement => _dispatch(() => _onOpenEngagementChat?.Invoke(engagement)),
                    _onClarificationNeeded);

                var owned = await _inProcessManager.StartAsync(cancellationToken);
                if (_disposed)
                    return;
                _model.Notice = owned
                    ? "In-process inbox manager running (Copilot SDK triage active)."
                    : "Connected to existing inbox manager.";
            }
            else
            {
                var host = _model.Snapshot?.Account.Host;
                await Task.Run(() => InboxManagerLauncher.LaunchAsync(ProfileDirectory, host, showViewer: false, cancellationToken), cancellationToken);
                if (_disposed)
                    return;
                _model.Notice = "Inbox manager session launched. Waiting for it to connect...";
            }

            Render();
            RequestSnapshot();
        }
        catch (OperationCanceledException)
        {
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or PlatformNotSupportedException or InboxGitHubException)
        {
            if (_disposed)
                return;
            AppendManagerLog($"Start manager failed: {ex.Message}");
            _model.Notice = $"Could not start inbox manager: {ex.Message}";
            Render();
            RaiseAlert("Could not start inbox manager", InboxViewerDisplay.Sanitize(_model.Notice, multiline: true));
        }
        finally
        {
            _startingManager = false;
            if (!_disposed)
                NotifyCommandStates();
        }
    }

    public async void StopMonitorConfirmed()
    {
        if (_inProcessManager is { IsOwningManager: true })
        {
            try
            {
                await _inProcessManager.StopAsync();
                if (_disposed)
                    return;
                _model.Notice = "Stopped in-process inbox manager; queue preserved.";
                Render();
                RequestSnapshot();
            }
            catch (Exception ex)
            {
                if (!_disposed)
                    RaiseAlert("Stop failed", InboxViewerDisplay.Sanitize(ex.Message));
            }
            return;
        }

        SendAction(new InboxRpcRequest { Operation = InboxRpcOperation.Stop });
    }

    public void OpenSelectedWorkerInTerminal(InboxQueueRow target)
    {
        if (target.ActiveEngagementId == null)
        {
            RaiseAlert("No current worker", InboxViewerDisplay.Identity(target) +
                "\n\nNo active worker exists yet. Engage the item first.");
            return;
        }

        SendOperation(InboxViewerModel.WorkerRequest(target, InboxRpcOperation.GetEngagement), response =>
        {
            if (response.Engagement is not { } engagement)
            {
                RaiseAlert("Invalid worker response", "The manager returned no engagement details.");
                return;
            }
            _ = Task.Run(async () =>
            {
                try
                {
                    var optionsPath = Path.Combine(ProfileDirectory, "options.json");
                    var options = File.Exists(optionsPath)
                        ? InboxJson.Deserialize<InboxOptions>(await File.ReadAllTextAsync(optionsPath))
                        : new InboxOptions();
                    var launcher = new CopilotInboxWorkerLauncher(options.WorkerCommand, options.EffectiveReviewSkill, options.EffectiveRepoSkill);
                    await launcher.LaunchAsync(engagement, CancellationToken.None);
                    AppendManagerLog($"Opened engagement {engagement.Id} in external terminal.");
                }
                catch (Exception ex)
                {
                    _dispatch(() => RaiseAlert("Terminal fallback failed", InboxViewerDisplay.Sanitize(ex.Message)));
                }
            });
        });
    }

    public void SendAction(InboxRpcRequest request) => SendOperation(request, response =>
    {
        var expectedItem = request.Command?.ItemId ?? request.ItemId;
        var invalidItem = request.Operation == InboxRpcOperation.Command && response.Item?.Id != expectedItem;
        var invalidEngagement = request.Operation is InboxRpcOperation.Engage or InboxRpcOperation.ResumeWorker or InboxRpcOperation.CancelEngagement &&
            (response.Engagement == null || response.Engagement.ItemId != expectedItem ||
                (request.EngagementId != null && response.Engagement.Id != request.EngagementId));
        if (invalidItem || invalidEngagement)
        {
            response = new InboxRpcResponse
            {
                Error = "The manager returned a missing or mismatched action result. The outcome is unconfirmed; inspect the refreshed item before retrying."
            };
        }
        _model.RecordActionResponse(request, response);
        if (response.Engagement is { } engagement)
        {
            _model.Notice += $" Worker session: {engagement.WorkerSessionId}; status: {engagement.Status}.";
            if (engagement.LaunchError != null || engagement.Status == InboxWorkerStatus.Failed)
                _model.Notice += $" Worker needs attention: {engagement.LaunchError ?? engagement.Summary ?? "launch failed"}";
        }
        Render();
        if (!response.Success || response.Engagement is { Status: InboxWorkerStatus.Failed })
            RaiseAlert("Action needs attention", InboxViewerDisplay.Sanitize(_model.Notice, multiline: true));
    });

    public void InspectItem(InboxQueueRow target)
    {
        var revision = _model.QueryRevision;
        SendOperation(new InboxRpcRequest { Operation = InboxRpcOperation.GetItem, ItemId = target.Id }, response =>
        {
            if (response.Item == null || response.Item.Id != target.Id)
            {
                RaiseAlert("Invalid item response", "The manager returned a missing or mismatched item. No details were applied.");
                return;
            }
            if (_model.SelectedId != target.Id || _model.QueryRevision != revision)
            {
                _model.Notice = $"Details arrived for {target.Id} after selection changed; select it again to inspect.";
                Render();
                return;
            }
            RaiseAlert("Full item evidence", InboxViewerDisplay.Evidence(target, response.Item,
                Engagement(response.Item.ActiveEngagementId), _utcNow()));
        });
    }

    public void InspectWorker(InboxQueueRow target)
    {
        if (target.ActiveEngagementId == null)
        {
            RaiseAlert("No current worker", InboxViewerDisplay.Identity(target) +
                "\n\nNo current engagement ID was returned. Inspect action history or use Inspect engagement by ID.");
            return;
        }
        SendOperation(InboxViewerModel.WorkerRequest(target, InboxRpcOperation.GetEngagement), response =>
        {
            if (response.Engagement is not { } engagement || engagement.Id != target.ActiveEngagementId || engagement.ItemId != target.Id)
                RaiseAlert("Invalid worker response", "The manager returned a missing or mismatched engagement.");
            else
                RaiseAlert("Worker inspection", InboxViewerDisplay.Identity(target) + "\n\n" + InboxViewerDisplay.Worker(engagement));
        });
    }

    public void InspectEngagementById(string engagementId)
    {
        var id = engagementId.Trim();
        SendOperation(new InboxRpcRequest { Operation = InboxRpcOperation.GetEngagement, EngagementId = id }, response =>
        {
            if (response.Engagement is not { } engagement || engagement.Id != id)
                RaiseAlert("Invalid worker response", "The manager returned a missing or mismatched engagement.");
            else
                RaiseAlert("Worker inspection", InboxViewerDisplay.Worker(engagement));
        });
    }

    public void InspectHistory(InboxQueueRow? target) => SendOperation(
        new InboxRpcRequest { Operation = InboxRpcOperation.History, ItemId = target?.Id }, response =>
        {
            if (response.History == null)
                RaiseAlert("Invalid history response", "The manager returned no history payload.");
            else
                RaiseAlert(target == null ? "All local action history" : "Selected item action history",
                    (target == null ? "" : InboxViewerDisplay.Identity(target) + "\n\n") + InboxViewerDisplay.History(response.History));
        });

    public void OpenSource(InboxQueueRow target, Func<ProcessStartInfo, Process?>? startProcess = null)
    {
        try
        {
            using var process = (startProcess ?? Process.Start)(InboxViewerDisplay.BrowserStartInfo(target.Url));
            _model.Notice = $"Sent the validated source URL for {target.Id} to the default browser.";
            Render();
        }
        catch (Exception error) when (error is ArgumentException or Win32Exception or InvalidOperationException or NotSupportedException)
        {
            _model.Notice = $"Could not open the source: {error.Message}";
            Render();
            RaiseAlert("Browser launch failed", InboxViewerDisplay.Sanitize(_model.Notice));
        }
    }

    public string GetSyncDetail() => InboxViewerDisplay.SyncDetail(_model);

    public static string HelpText =>
        "Click a row or use arrow keys to select an item. Double-click, Enter, or F3 inspects full evidence and never launches a worker.\n" +
        "F2 focuses search. Use the view dropdown, search box, page size, and Previous/Next/Page controls to inspect any page.\n" +
        "F5 asks the existing manager to refresh. The dashboard also reloads snapshots every two seconds and never polls GitHub itself.\n" +
        "F6 inspects the selected worker. F7 opens selected item history (all history if none selected). F9 opens all local action history.\n" +
        "F8 opens a validated HTTP(S) source URL. F10 closes only this dashboard window without stopping the manager.\n\n" +
        "Engage and Resume require explicit confirmation. Use an existing worker tab instead of Resume if it is still open. " +
        "Cancel records cancellation only and cannot kill the worker. Queue actions do not authorize GitHub writes.\n\n" +
        "Actions use the ID and version captured when their dialog opened, even if rows reorder while you decide. " +
        "A stale-version error reloads the snapshot without repeating the action. If the item leaves the page, selection clears rather than moving to a different item.\n\n" +
        "Disconnected or rejected snapshots retain the last display, visibly marked stale. Missing data is never an empty-success queue.";

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;
        if (_inProcessManager != null)
        {
            try { _inProcessManager.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); }
            catch { }
            _inProcessManager = null;
        }
        _rpc.Dispose();
        _viewerLock?.Dispose();
    }

    private void SendOperation(InboxRpcRequest request, Action<InboxRpcResponse> accepted)
    {
        if (_disposed)
            return;
        _activity = $"Waiting for {request.Command?.Operation.ToString() ?? request.Operation.ToString()}...";
        if (!_rpc.TrySend(request, response =>
        {
            if (!response.Success)
            {
                _model.RecordActionResponse(request, response);
                Render();
                RaiseAlert("Manager rejected request", InboxViewerDisplay.Sanitize(_model.Notice, multiline: true));
            }
            else
            {
                accepted(response);
            }
            RequestSnapshot();
        }, error =>
        {
            _model.MarkDisconnected(error);
            _model.Notice = $"{request.Operation} could not be confirmed: {error} " +
                "The outcome may be unknown. Reloading the snapshot, not retrying the action.";
            Render();
            RaiseAlert("Disconnected / outcome unconfirmed", InboxViewerDisplay.Sanitize(_model.Notice, multiline: true));
            RequestSnapshot();
        }))
        {
            _model.Notice = "Another manager request is still in flight. This action was NOT sent; try again after it completes.";
        }
        Render();
    }

    private void Render(bool replaceRows = false)
    {
        var now = _utcNow();
        ConnectionStatusText = !_model.IsConnected ? "DISCONNECTED" : _model.IsStale ? "STALE" : "CONNECTED";
        ConnectionStatusBrush = !_model.IsConnected ? DisconnectedBrush : _model.IsStale ? StaleBrush : ConnectedBrush;
        HealthText = InboxViewerDisplay.Health(_model);

        var query = _model.Query;
        var range = _model.IsCurrentPage && _model.Snapshot != null
            ? $"page {_model.PageNumber}/{_model.PageCount}, {_model.Rows.Count} rows / {_model.Snapshot.TotalCount} total, offset {query.Offset}"
            : $"page {_model.PageNumber} loading; previous page is not actionable";
        PageSummaryText = $"View: {query.View} | Search: {InboxViewerDisplay.Sanitize(query.Search ?? "(none)")} | {range}";
        NoticeText = InboxViewerDisplay.Sanitize(_rpc.IsBusy ? _activity : _model.Notice);

        _replacingRows = true;
        try
        {
            if (replaceRows)
            {
                Rows.Clear();
                foreach (var row in _model.Rows)
                    Rows.Add(new InboxRowViewModel(row, now));
            }

            var selectedIndex = _model.SelectedIndex;
            SelectedRow = selectedIndex >= 0 && selectedIndex < Rows.Count ? Rows[selectedIndex] : null;
        }
        finally
        {
            _replacingRows = false;
        }

        RenderDetail();
        NotifyCommandStates();
    }

    private void RenderDetail()
    {
        var row = _model.CaptureSelection();
        var text = row == null
            ? "No item selected. Click a row or use the arrow keys.\n" +
              "Selection is cleared when an item leaves this page or the filter/page changes.\n" +
              "Use the filter bar above for all views, search, and page size, or click F1 Help for keyboard shortcuts."
            : InboxViewerDisplay.Detail(row, Engagement(row.ActiveEngagementId), _utcNow());
        text += $"\nLast operation: {InboxViewerDisplay.Sanitize(_model.Notice, multiline: true)}";
        if (_model.IsStale)
            text += $"\n\n{InboxViewerDisplay.Health(_model)}";
        DetailText = text;
    }

    private void NotifyCommandStates()
    {
        OnPropertyChanged(nameof(IsCurrentPage));
        OnPropertyChanged(nameof(CanPreviousPage));
        OnPropertyChanged(nameof(CanNextPage));
        OnPropertyChanged(nameof(HasSelection));
        OnPropertyChanged(nameof(HasSelectedWorker));
        OnPropertyChanged(nameof(CanEngageSelected));
        OnPropertyChanged(nameof(IsOwningInProcessManager));
        OnPropertyChanged(nameof(IsStartManagerVisible));
        OnPropertyChanged(nameof(CanStartManager));
        OnPropertyChanged(nameof(StartManagerButtonText));
        OnPropertyChanged(nameof(PageButtonText));
    }

    private InboxEngagement? Engagement(string? id) =>
        id == null ? null : _model.Snapshot?.Engagements.FirstOrDefault(engagement => engagement.Id == id);

    private void RaiseAlert(string title, string message) => AlertRequested?.Invoke(title, message);

    private static int IndexOfView(string view)
    {
        for (var i = 0; i < InboxViewOption.All.Count; i++)
            if (string.Equals(InboxViewOption.All[i].Key, view, StringComparison.OrdinalIgnoreCase))
                return i;
        return 0;
    }
}
