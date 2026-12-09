// Licensed under the MIT License.

using System.ComponentModel;
using Avalonia.Media;

namespace PrCopilot.UI.ViewModels;

internal sealed class MonitorTabItem : ViewModelBase, IDisposable
{
    private static readonly IBrush DefaultBadgeBrush = new SolidColorBrush(Color.Parse("#0284C7"));

    private string _prTitle;
    private string _repoAndNumber;
    private string _statusBadgeText = "Active";
    private IBrush _statusBadgeBrush = DefaultBadgeBrush;
    private string _statusSummaryText = "Monitoring...";
    private bool _disposed;

    public MonitorTabItem(
        string key,
        int prNumber,
        string logFile,
        int serverPid,
        string repoAndNumber,
        string prTitle,
        MonitorViewModel externalMonitor)
    {
        Key = key;
        PrNumber = prNumber;
        LogFile = logFile;
        ServerPid = serverPid;
        _repoAndNumber = repoAndNumber;
        _prTitle = prTitle;
        ExternalMonitor = externalMonitor;

        SyncFromExternal();
        externalMonitor.PropertyChanged += OnExternalPropertyChanged;
    }

    public MonitorTabItem(string key, InProcessPrMonitorViewModel inProcessMonitor)
    {
        Key = key;
        PrNumber = inProcessMonitor.PrNumber;
        LogFile = "";
        ServerPid = 0;
        _repoAndNumber = inProcessMonitor.RepoAndNumber;
        _prTitle = inProcessMonitor.Title;
        InProcessMonitor = inProcessMonitor;

        SyncFromInProcess();
        inProcessMonitor.SummaryChanged += SyncFromInProcess;
    }

    public string Key { get; }
    public int PrNumber { get; }
    public string LogFile { get; }
    public int ServerPid { get; }
    public MonitorViewModel? ExternalMonitor { get; }
    public InProcessPrMonitorViewModel? InProcessMonitor { get; }
    public MonitorViewModel? ViewModel => ExternalMonitor;

    public string RepositoryFullName
    {
        get
        {
            if (InProcessMonitor != null)
                return $"{InProcessMonitor.Owner}/{InProcessMonitor.Repo}";
            var hashIdx = _repoAndNumber.IndexOf('#');
            if (hashIdx > 0)
            {
                var candidate = _repoAndNumber[..hashIdx].Trim();
                if (candidate.Contains('/', StringComparison.Ordinal))
                    return candidate;
            }
            return "";
        }
    }

    public bool IsInProcess => InProcessMonitor != null;
    public bool IsExternal => ExternalMonitor != null;
    public bool IsActivelyMonitored => IsExternal || InProcessMonitor?.IsMonitoringEnabled == true;
    public bool CanToggleMonitoring => IsInProcess && InProcessMonitor?.CanToggleMonitoring == true;
    public string MonitorToggleLabel => InProcessMonitor?.IsMonitoringEnabled == true ? "Pause" : "Monitor";

    public string TabTitle => $"{RepoAndNumber} — {PrTitle}";

    public string PrTitle
    {
        get => _prTitle;
        set
        {
            if (SetProperty(ref _prTitle, value))
                OnPropertyChanged(nameof(TabTitle));
        }
    }

    public string RepoAndNumber
    {
        get => _repoAndNumber;
        set
        {
            if (SetProperty(ref _repoAndNumber, value))
                OnPropertyChanged(nameof(TabTitle));
        }
    }

    public string StatusBadgeText
    {
        get => _statusBadgeText;
        private set => SetProperty(ref _statusBadgeText, value);
    }

    public IBrush StatusBadgeBrush
    {
        get => _statusBadgeBrush;
        private set => SetProperty(ref _statusBadgeBrush, value);
    }

    public string StatusSummaryText
    {
        get => _statusSummaryText;
        private set => SetProperty(ref _statusSummaryText, value);
    }

    private void OnExternalPropertyChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName is nameof(MonitorViewModel.HeaderText)
            or nameof(MonitorViewModel.CiTitle)
            or nameof(MonitorViewModel.CiBrush)
            or nameof(MonitorViewModel.StatusText)
            or nameof(MonitorViewModel.StatusBrush)
            or nameof(MonitorViewModel.UnresolvedTitle))
        {
            SyncFromExternal();
        }
    }

    private void SyncFromExternal()
    {
        if (ExternalMonitor == null)
            return;

        var rawHeader = ExternalMonitor.HeaderText.Replace("🔗 ", "", StringComparison.Ordinal).Trim();
        if (!string.IsNullOrWhiteSpace(rawHeader))
            PrTitle = rawHeader;

        StatusBadgeText = ExternalMonitor.CiTitle;
        StatusBadgeBrush = ExternalMonitor.CiBrush;
        StatusSummaryText = ExternalMonitor.StatusText;
    }

    private void SyncFromInProcess()
    {
        if (InProcessMonitor == null)
            return;

        PrTitle = InProcessMonitor.Title;
        RepoAndNumber = InProcessMonitor.RepoAndNumber;
        StatusBadgeText = InProcessMonitor.SidebarBadgeText;
        StatusBadgeBrush = InProcessMonitor.SidebarBadgeBrush;
        StatusSummaryText = InProcessMonitor.SidebarSummaryText;
        OnPropertyChanged(nameof(IsActivelyMonitored));
        OnPropertyChanged(nameof(CanToggleMonitoring));
        OnPropertyChanged(nameof(MonitorToggleLabel));
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        if (ExternalMonitor != null)
        {
            ExternalMonitor.PropertyChanged -= OnExternalPropertyChanged;
            ExternalMonitor.Dispose();
        }

        if (InProcessMonitor != null)
        {
            InProcessMonitor.SummaryChanged -= SyncFromInProcess;
            _ = InProcessMonitor.DisposeAsync();
        }
    }
}
