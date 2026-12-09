// Licensed under the MIT License.

using System.Collections.ObjectModel;
using PrCopilot.Inbox;
using PrCopilot.Services;
using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class MainWindowViewModel : ViewModelBase, IDisposable
{
    public const int InboxTabIndex = 0;
    public const int MyPrsTabIndex = 1;

    private readonly Func<string, InboxViewModel> _createInboxViewModel;
    private readonly Func<int, string, string, string?, bool, MonitorViewModel> _createMonitorViewModel;
    private readonly Func<IReadOnlyList<MonitorRegistryEntry>> _discoverMonitors;
    private readonly Func<string?, IReadOnlyList<string>?, CancellationToken, Task> _launchPrMonitor;
    private readonly bool _manageMonitorPidFiles;
    private readonly Dictionary<string, int> _dismissedMonitorPids = new(StringComparer.OrdinalIgnoreCase);

    private int _selectedTopTabIndex;
    private InboxViewModel? _activeInbox;
    private MonitorTabItem? _selectedMonitorTab;
    private string _prTargetInput = "";
    private string _monitorLaunchStatus = "";
    private bool _isLaunchingMonitor;
    private string _inboxError = "";
    private bool _disposed;

    public MainWindowViewModel(
        UiLaunchOptions initialOptions,
        Func<IReadOnlyList<DiscoveredProfile>>? discoverProfiles = null,
        Func<string, CancellationToken, Task<InboxProfileInitResult>>? initializeProfile = null,
        Func<string, string>? validateProfile = null,
        Func<string, InboxViewModel>? createInboxViewModel = null,
        Func<int, string, string, string?, bool, MonitorViewModel>? createMonitorViewModel = null,
        Func<IReadOnlyList<MonitorRegistryEntry>>? discoverMonitors = null,
        Func<string?, IReadOnlyList<string>?, CancellationToken, Task>? launchPrMonitor = null,
        bool manageMonitorPidFiles = true)
    {
        var profileDiscoverer = discoverProfiles ?? (() => ProfileDiscovery.Discover());
        _createInboxViewModel = createInboxViewModel ?? CreateDefaultInboxViewModel;
        _createMonitorViewModel = createMonitorViewModel ?? ((pr, log, trig, dbg, managePid) =>
            new MonitorViewModel(pr, log, trig, dbg, managePidFile: managePid));
        _discoverMonitors = discoverMonitors ?? (() => MonitorRegistry.DiscoverActive());
        _launchPrMonitor = launchPrMonitor ?? ((target, cmd, ct) => PrMonitorCliLauncher.LaunchAsync(target, cmd, ct));
        _manageMonitorPidFiles = manageMonitorPidFiles;

        var discoveredProfiles = profileDiscoverer();
        ProfilePicker = new ProfilePickerViewModel(
            discoveredProfiles,
            initialOptions.Mode == UiLaunchMode.ProfilePicker ? initialOptions.ErrorMessage : null,
            (profileDir, startManager) => OpenInboxProfile(profileDir, startManager),
            initializeProfile,
            profileDiscoverer,
            validateProfile);

        // Always discover already-running PR monitors on startup.
        DiscoverActiveMonitors();

        if (initialOptions.Mode == UiLaunchMode.Monitor)
        {
            if (initialOptions.ErrorMessage != null)
            {
                MonitorLaunchStatus = initialOptions.ErrorMessage;
            }
            else if (initialOptions.PrNumber is { } prNumber &&
                     !string.IsNullOrWhiteSpace(initialOptions.LogFile) &&
                     !string.IsNullOrWhiteSpace(initialOptions.TriggerFile))
            {
                AttachMonitor(prNumber, initialOptions.LogFile, initialOptions.TriggerFile, initialOptions.DebugFile, selectTab: true);
            }

            // Also auto-load the single local inbox profile in the background if one exists.
            if (discoveredProfiles.Count == 1)
                OpenInboxProfile(discoveredProfiles[0].ProfileDirectory, startManager: false, selectTab: false);

            SelectedTopTabIndex = MyPrsTabIndex;
        }
        else if (initialOptions.Mode == UiLaunchMode.Inbox && !string.IsNullOrWhiteSpace(initialOptions.ProfileDirectory))
        {
            OpenInboxProfile(initialOptions.ProfileDirectory, startManager: false, selectTab: true);
        }
        else
        {
            SelectedTopTabIndex = InboxTabIndex;
        }
    }

    public ProfilePickerViewModel ProfilePicker { get; }
    public ObservableCollection<MonitorTabItem> MonitoredPrs { get; } = [];

    public int SelectedTopTabIndex
    {
        get => _selectedTopTabIndex;
        set => SetProperty(ref _selectedTopTabIndex, value);
    }

    public InboxViewModel? ActiveInbox
    {
        get => _activeInbox;
        private set
        {
            if (SetProperty(ref _activeInbox, value))
            {
                OnPropertyChanged(nameof(HasActiveInbox));
                OnPropertyChanged(nameof(ShowProfilePicker));
                OnPropertyChanged(nameof(WindowTitle));
            }
        }
    }

    public bool HasActiveInbox => _activeInbox != null;
    public bool ShowProfilePicker => _activeInbox == null;

    public string InboxError
    {
        get => _inboxError;
        private set
        {
            if (SetProperty(ref _inboxError, value))
                OnPropertyChanged(nameof(HasInboxError));
        }
    }

    public bool HasInboxError => !string.IsNullOrWhiteSpace(_inboxError);

    public MonitorTabItem? SelectedMonitorTab
    {
        get => _selectedMonitorTab;
        set
        {
            if (SetProperty(ref _selectedMonitorTab, value))
                OnPropertyChanged(nameof(HasSelectedMonitor));
        }
    }

    public bool HasSelectedMonitor => _selectedMonitorTab != null;
    public bool HasMonitoredPrs => MonitoredPrs.Count > 0;
    public bool HasNoMonitoredPrs => MonitoredPrs.Count == 0;
    public string MyPrsTabHeader => MonitoredPrs.Count > 0 ? $"My PRs ({MonitoredPrs.Count})" : "My PRs";

    public string WindowTitle =>
        _activeInbox != null
            ? $"PrCopilot — GitHub Inbox ({Path.GetFileName(_activeInbox.ProfileDirectory)})"
            : "PrCopilot";

    public string PrTargetInput
    {
        get => _prTargetInput;
        set => SetProperty(ref _prTargetInput, value);
    }

    public string MonitorLaunchStatus
    {
        get => _monitorLaunchStatus;
        private set
        {
            if (SetProperty(ref _monitorLaunchStatus, value))
                OnPropertyChanged(nameof(HasMonitorLaunchStatus));
        }
    }

    public bool HasMonitorLaunchStatus => !string.IsNullOrWhiteSpace(_monitorLaunchStatus);

    public bool IsLaunchingMonitor
    {
        get => _isLaunchingMonitor;
        private set
        {
            if (SetProperty(ref _isLaunchingMonitor, value))
                OnPropertyChanged(nameof(CanLaunchMonitor));
        }
    }

    public bool CanLaunchMonitor => !_isLaunchingMonitor;

    public bool OpenInboxProfile(string profileDirectory, bool startManager = false, bool selectTab = true)
    {
        if (_disposed)
            return false;

        InboxError = "";
        if (_activeInbox != null &&
            string.Equals(_activeInbox.ProfileDirectory, profileDirectory, StringComparison.OrdinalIgnoreCase))
        {
            if (selectTab)
                SelectedTopTabIndex = InboxTabIndex;
            if (startManager)
                _ = _activeInbox.StartManagerAsync();
            return true;
        }

        var previous = _activeInbox;
        ActiveInbox = null;
        previous?.Dispose();

        try
        {
            var next = _createInboxViewModel(profileDirectory);
            ActiveInbox = next;
            if (selectTab)
                SelectedTopTabIndex = InboxTabIndex;
            next.RequestSnapshot();
            if (startManager)
                _ = next.StartManagerAsync();
            return true;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException)
        {
            InboxError = InboxViewerDisplay.Sanitize(ex.Message);
            ProfilePicker.RefreshDiscoveredProfiles(profileDirectory);
            if (selectTab)
                SelectedTopTabIndex = InboxTabIndex;
            return false;
        }
    }

    public void SwitchInboxProfile()
    {
        if (_disposed)
            return;

        InboxError = "";
        var previous = _activeInbox;
        var previousDir = previous?.ProfileDirectory;
        ActiveInbox = null;
        previous?.Dispose();
        ProfilePicker.RefreshDiscoveredProfiles(previousDir);
        SelectedTopTabIndex = InboxTabIndex;
    }

    public MonitorTabItem AttachMonitor(
        int prNumber,
        string logFile,
        string triggerFile,
        string? debugFile,
        bool selectTab = true,
        int serverPid = 0,
        string? repoLabel = null)
    {
        var key = MonitorRegistry.KeyForLogFile(logFile);
        _dismissedMonitorPids.Remove(key);

        var existing = MonitoredPrs.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (selectTab)
            {
                SelectedMonitorTab = existing;
                SelectedTopTabIndex = MyPrsTabIndex;
            }
            return existing;
        }

        var vm = _createMonitorViewModel(prNumber, logFile, triggerFile, debugFile, _manageMonitorPidFiles);
        var tabTitle = string.IsNullOrWhiteSpace(repoLabel) ? $"PR #{prNumber}" : $"#{prNumber} · {repoLabel}";
        var tab = new MonitorTabItem(key, prNumber, logFile, serverPid, tabTitle, vm);
        vm.CloseRequested += () => CloseMonitorTab(tab, markDismissed: false);

        MonitoredPrs.Add(tab);
        NotifyMonitorCollectionChanged();

        if (selectTab || SelectedMonitorTab == null)
            SelectedMonitorTab = tab;
        if (selectTab)
            SelectedTopTabIndex = MyPrsTabIndex;
        return tab;
    }

    public void CloseMonitorTab(MonitorTabItem tab, bool markDismissed = true)
    {
        if (!MonitoredPrs.Contains(tab))
            return;

        if (markDismissed)
            _dismissedMonitorPids[tab.Key] = tab.ServerPid;

        var index = MonitoredPrs.IndexOf(tab);
        MonitoredPrs.Remove(tab);
        tab.ViewModel.Dispose();

        if (SelectedMonitorTab == tab)
        {
            SelectedMonitorTab = MonitoredPrs.Count == 0
                ? null
                : MonitoredPrs[Math.Clamp(index, 0, MonitoredPrs.Count - 1)];
        }

        NotifyMonitorCollectionChanged();
    }

    public void DiscoverActiveMonitors(bool includeDismissed = false)
    {
        if (_disposed)
            return;

        if (includeDismissed)
            _dismissedMonitorPids.Clear();

        IReadOnlyList<MonitorRegistryEntry> entries;
        try
        {
            entries = _discoverMonitors();
        }
        catch
        {
            return;
        }

        foreach (var entry in entries)
        {
            if (_dismissedMonitorPids.TryGetValue(entry.Key, out var dismissedPid) && dismissedPid == entry.ServerPid)
                continue;
            if (MonitoredPrs.Any(t => string.Equals(t.Key, entry.Key, StringComparison.OrdinalIgnoreCase)))
                continue;

            var repoLabel = !string.IsNullOrWhiteSpace(entry.Repo) ? entry.Repo : null;
            AttachMonitor(entry.PrNumber, entry.LogFile, entry.TriggerFile, entry.DebugFile,
                selectTab: false, serverPid: entry.ServerPid, repoLabel: repoLabel);
        }
    }

    public async Task StartMonitoringAsync(string? prTarget, CancellationToken cancellationToken = default)
    {
        if (_disposed || _isLaunchingMonitor)
            return;

        IsLaunchingMonitor = true;
        var label = string.IsNullOrWhiteSpace(prTarget) ? "all your open PRs" : prTarget.Trim();
        MonitorLaunchStatus = $"Launching Copilot CLI to monitor {label}...";
        try
        {
            IReadOnlyList<string>? workerCommand = null;
            if (_activeInbox != null)
            {
                try { workerCommand = InboxManagerLauncher.LoadWorkerCommand(_activeInbox.ProfileDirectory); }
                catch { }
            }

            await Task.Run(() => _launchPrMonitor(prTarget, workerCommand, cancellationToken), cancellationToken);
            if (_disposed)
                return;
            MonitorLaunchStatus = $"Started PR monitor session for {label}. Active PRs will appear here automatically.";
            if (!string.IsNullOrWhiteSpace(prTarget))
                PrTargetInput = "";
        }
        catch (OperationCanceledException)
        {
            MonitorLaunchStatus = "";
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or IOException or PlatformNotSupportedException)
        {
            if (!_disposed)
                MonitorLaunchStatus = $"Could not start PR monitor: {ex.Message}";
        }
        finally
        {
            IsLaunchingMonitor = false;
        }
    }

    public void HandleActivation(UiActivationRequest request)
    {
        if (_disposed)
            return;

        if (string.Equals(request.Kind, "monitor", StringComparison.OrdinalIgnoreCase) &&
            request.PrNumber is { } prNumber &&
            !string.IsNullOrWhiteSpace(request.LogFile) &&
            !string.IsNullOrWhiteSpace(request.TriggerFile))
        {
            AttachMonitor(prNumber, request.LogFile, request.TriggerFile, request.DebugFile, selectTab: true);
            return;
        }

        if (string.Equals(request.Kind, "inbox", StringComparison.OrdinalIgnoreCase) &&
            !string.IsNullOrWhiteSpace(request.ProfileDirectory))
        {
            OpenInboxProfile(request.ProfileDirectory, startManager: false, selectTab: true);
        }
    }

    public void PollMonitors()
    {
        if (_disposed || MonitoredPrs.Count == 0)
            return;

        foreach (var tab in MonitoredPrs.ToList())
            tab.ViewModel.PollOnce();
    }

    public void PollInbox()
    {
        if (_disposed)
            return;
        _activeInbox?.RequestSnapshot();
    }

    public void Dispose()
    {
        if (_disposed)
            return;
        _disposed = true;

        _activeInbox?.Dispose();
        _activeInbox = null;

        foreach (var tab in MonitoredPrs.ToList())
            tab.ViewModel.Dispose();
        MonitoredPrs.Clear();
    }

    private void NotifyMonitorCollectionChanged()
    {
        OnPropertyChanged(nameof(HasMonitoredPrs));
        OnPropertyChanged(nameof(HasNoMonitoredPrs));
        OnPropertyChanged(nameof(MyPrsTabHeader));
    }

    private static InboxViewModel CreateDefaultInboxViewModel(string profileDirectory)
    {
        var viewerLock = new InboxViewerLock(profileDirectory);
        var client = new InboxRpcClient(profileDirectory);
        return new InboxViewModel(profileDirectory, client.SendAsync, viewerLock);
    }
}
