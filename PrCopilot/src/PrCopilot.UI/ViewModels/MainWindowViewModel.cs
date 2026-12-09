// Licensed under the MIT License.

using System.Collections.ObjectModel;
using Avalonia.Threading;
using PrCopilot.Inbox;
using PrCopilot.Services;
using PrCopilot.UI.Services;
using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class MainWindowViewModel : ViewModelBase, IDisposable
{
    public const int InboxTabIndex = 0;
    public const int EngageTabIndex = 1;
    public const int MyPrsTabIndex = 2;

    private readonly ICopilotSdkService _sdkService;
    private readonly IPrMonitorBackend _prBackend;
    private readonly PrRateLimitCoordinator _rateLimitCoordinator;
    private readonly MonitoredPrStore _monitoredPrStore;
    private readonly Func<DateTimeOffset> _utcNow;
    private readonly Func<string, InboxViewModel> _createInboxViewModel;
    private readonly Func<int, string, string, string?, bool, MonitorViewModel> _createMonitorViewModel;
    private readonly Func<IReadOnlyList<MonitorRegistryEntry>> _discoverMonitors;
    private readonly Func<string?, IReadOnlyList<string>?, CancellationToken, Task>? _customLaunchPrMonitor;
    private readonly bool _manageMonitorPidFiles;
    private readonly bool _ownsSdkService;
    private readonly bool _ownsRateLimitCoordinator;
    private readonly Dictionary<string, int> _dismissedMonitorPids = new(StringComparer.OrdinalIgnoreCase);

    private Func<InboxClarificationPrompt, Task<InboxClarificationResolution?>>? _clarificationHandler;
    private Func<string, Task<bool>>? _confirmHandler;
    private string? _cachedCurrentUser;
    private int _selectedTopTabIndex;
    private InboxViewModel? _activeInbox;
    private MonitorTabItem? _selectedMonitorTab;
    private EngageChatViewModel? _selectedEngageChat;
    private string _prTargetInput = "";
    private string _prFilterText = "";
    private bool _showMonitoringOnly;
    private RepoFilterOption? _selectedRepository;
    private bool _updatingRepositories;
    private string _monitorLaunchStatus = "";
    private string _rateLimitBanner = "";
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
        bool manageMonitorPidFiles = true,
        ICopilotSdkService? sdkService = null,
        IPrMonitorBackend? prBackend = null,
        PrRateLimitCoordinator? rateLimitCoordinator = null,
        MonitoredPrStore? monitoredPrStore = null,
        Func<DateTimeOffset>? utcNow = null)
    {
        var profileDiscoverer = discoverProfiles ?? (() => ProfileDiscovery.Discover());
        _ownsSdkService = sdkService == null;
        _sdkService = sdkService ?? new CopilotSdkService();
        _prBackend = prBackend ?? new GitHubPrMonitorBackend();
        _ownsRateLimitCoordinator = rateLimitCoordinator == null;
        _rateLimitCoordinator = rateLimitCoordinator ?? new PrRateLimitCoordinator(maxConcurrentFetches: 2);
        _monitoredPrStore = monitoredPrStore ?? new MonitoredPrStore();
        _utcNow = utcNow ?? (() => DateTimeOffset.UtcNow);
        _createInboxViewModel = createInboxViewModel ?? CreateDefaultInboxViewModel;
        _createMonitorViewModel = createMonitorViewModel ?? ((pr, log, trig, dbg, managePid) =>
            new MonitorViewModel(pr, log, trig, dbg, managePidFile: managePid));
        _discoverMonitors = discoverMonitors ?? (() => MonitorRegistry.DiscoverActive());
        _customLaunchPrMonitor = launchPrMonitor;
        _manageMonitorPidFiles = manageMonitorPidFiles;

        _rateLimitCoordinator.StateChanged += OnRateLimitStateChanged;

        var discoveredProfiles = profileDiscoverer();
        ProfilePicker = new ProfilePickerViewModel(
            discoveredProfiles,
            initialOptions.Mode == UiLaunchMode.ProfilePicker ? initialOptions.ErrorMessage : null,
            (profileDir, startManager) => OpenInboxProfile(profileDir, startManager),
            initializeProfile,
            profileDiscoverer,
            validateProfile);

        // Always discover already-running external PR monitors on startup.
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
    public ObservableCollection<MonitorTabItem> FilteredMonitoredPrs { get; } = [];
    public ObservableCollection<RepoFilterOption> AvailableRepositories { get; } = [];
    public ObservableCollection<EngageChatViewModel> EngageChats { get; } = [];

    public void SetDialogHandlers(
        Func<InboxClarificationPrompt, Task<InboxClarificationResolution?>> clarificationHandler,
        Func<string, Task<bool>> confirmHandler,
        bool overwrite = true)
    {
        if (overwrite || _clarificationHandler == null)
            _clarificationHandler = clarificationHandler;
        if (overwrite || _confirmHandler == null)
            _confirmHandler = confirmHandler;
    }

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

    public EngageChatViewModel? SelectedEngageChat
    {
        get => _selectedEngageChat;
        set
        {
            if (SetProperty(ref _selectedEngageChat, value))
                OnPropertyChanged(nameof(HasSelectedEngageChat));
        }
    }

    public bool HasSelectedEngageChat => _selectedEngageChat != null;
    public bool HasEngageChats => EngageChats.Count > 0;
    public bool HasNoEngageChats => EngageChats.Count == 0;
    public string EngageTabHeader => EngageChats.Count > 0 ? $"Engage ({EngageChats.Count})" : "Engage";

    public MonitorTabItem? SelectedMonitorTab
    {
        get => _selectedMonitorTab;
        set
        {
            if (SetProperty(ref _selectedMonitorTab, value))
            {
                OnPropertyChanged(nameof(HasSelectedMonitor));
                OnPropertyChanged(nameof(IsSelectedMonitorInProcess));
                OnPropertyChanged(nameof(IsSelectedMonitorExternal));
                OnPropertyChanged(nameof(SelectedInProcessMonitor));
                OnPropertyChanged(nameof(SelectedExternalMonitor));
            }
        }
    }

    public bool HasSelectedMonitor => _selectedMonitorTab != null;
    public bool IsSelectedMonitorInProcess => _selectedMonitorTab?.IsInProcess == true;
    public bool IsSelectedMonitorExternal => _selectedMonitorTab?.IsExternal == true;
    public InProcessPrMonitorViewModel? SelectedInProcessMonitor => _selectedMonitorTab?.InProcessMonitor;
    public MonitorViewModel? SelectedExternalMonitor => _selectedMonitorTab?.ExternalMonitor;
    public bool HasMonitoredPrs => MonitoredPrs.Count > 0;
    public bool HasNoMonitoredPrs => MonitoredPrs.Count == 0;
    public int ActiveMonitorCount => MonitoredPrs.Count(t => t.IsActivelyMonitored);
    public string MyPrsTabHeader =>
        MonitoredPrs.Count == 0
            ? "My PRs"
            : ActiveMonitorCount == MonitoredPrs.Count
                ? $"My PRs ({MonitoredPrs.Count})"
                : $"My PRs ({ActiveMonitorCount}/{MonitoredPrs.Count})";

    public string PrFilterSummary =>
        $"Showing {FilteredMonitoredPrs.Count} of {MonitoredPrs.Count} ({ActiveMonitorCount} monitoring)";

    public string PrFilterText
    {
        get => _prFilterText;
        set
        {
            if (SetProperty(ref _prFilterText, value))
                RefreshFilteredMonitors();
        }
    }

    public bool ShowMonitoringOnly
    {
        get => _showMonitoringOnly;
        set
        {
            if (SetProperty(ref _showMonitoringOnly, value))
                RefreshFilteredMonitors();
        }
    }

    public RepoFilterOption? SelectedRepository
    {
        get => _selectedRepository;
        set
        {
            if (SetProperty(ref _selectedRepository, value) && !_updatingRepositories)
                RefreshFilteredMonitors();
        }
    }

    public int MonitorShownCount => FilteredMonitoredPrs.Count(t =>
        t.IsInProcess && t.InProcessMonitor is { IsMonitoringEnabled: false, CanToggleMonitoring: true });

    public int PauseShownCount => FilteredMonitoredPrs.Count(t =>
        t.IsInProcess && t.InProcessMonitor is { IsMonitoringEnabled: true, CanToggleMonitoring: true });

    public bool CanMonitorShown => MonitorShownCount > 0;
    public bool CanPauseShown => PauseShownCount > 0;
    public string MonitorShownLabel => MonitorShownCount > 0 ? $"Monitor Shown ({MonitorShownCount})" : "Monitor Shown";
    public string PauseShownLabel => PauseShownCount > 0 ? $"Pause Shown ({PauseShownCount})" : "Pause Shown";

    public string RateLimitBanner
    {
        get => _rateLimitBanner;
        private set
        {
            if (SetProperty(ref _rateLimitBanner, value))
                OnPropertyChanged(nameof(HasRateLimitBanner));
        }
    }

    public bool HasRateLimitBanner => !string.IsNullOrWhiteSpace(_rateLimitBanner);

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
            _ = next.LoadModelsAsync();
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

    public EngageChatViewModel OpenEngageChat(InboxEngagement engagement, bool selectTab = true)
    {
        var existing = EngageChats.FirstOrDefault(c =>
            string.Equals(c.EngagementId, engagement.Id, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (selectTab)
            {
                SelectedEngageChat = existing;
                SelectedTopTabIndex = EngageTabIndex;
            }
            return existing;
        }

        var rpcClient = new InboxRpcClient(engagement.ProfileDirectory);
        var chat = new EngageChatViewModel(
            engagement,
            _sdkService,
            rpcClient.SendAsync,
            () => _activeInbox?.SelectedModelId,
            confirmAction: prompt => _confirmHandler != null ? _confirmHandler(prompt) : Task.FromResult(true));

        EngageChats.Add(chat);
        NotifyEngageCollectionChanged();
        SelectedEngageChat = chat;
        if (selectTab)
            SelectedTopTabIndex = EngageTabIndex;
        _ = chat.StartAsync();
        return chat;
    }

    public void CloseEngageChat(EngageChatViewModel chat)
    {
        if (!EngageChats.Contains(chat))
            return;

        var index = EngageChats.IndexOf(chat);
        EngageChats.Remove(chat);
        _ = chat.DisposeAsync();

        if (SelectedEngageChat == chat)
        {
            SelectedEngageChat = EngageChats.Count == 0
                ? null
                : EngageChats[Math.Clamp(index, 0, EngageChats.Count - 1)];
        }

        NotifyEngageCollectionChanged();
    }

    public MonitorTabItem AttachMonitor(
        int prNumber,
        string logFile,
        string triggerFile,
        string? debugFile,
        bool selectTab = true,
        int serverPid = 0,
        string? repoLabel = null,
        string? initialTitle = null)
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
        var repoAndNum = string.IsNullOrWhiteSpace(repoLabel) ? $"PR #{prNumber}" : $"{repoLabel}#{prNumber}";
        var prTitle = string.IsNullOrWhiteSpace(initialTitle) ? $"PR #{prNumber}" : initialTitle;
        var tab = new MonitorTabItem(key, prNumber, logFile, serverPid, repoAndNum, prTitle, vm);
        vm.CloseRequested += () => CloseMonitorTab(tab, markDismissed: false);

        MonitoredPrs.Add(tab);
        NotifyMonitorCollectionChanged();

        if (selectTab || SelectedMonitorTab == null)
            SelectedMonitorTab = tab;
        if (selectTab)
            SelectedTopTabIndex = MyPrsTabIndex;
        return tab;
    }

    public MonitorTabItem AttachInProcessMonitor(
        string owner,
        string repo,
        int prNumber,
        string currentUser,
        string? initialTitle = null,
        string? initialUrl = null,
        bool selectTab = true,
        bool startMonitoring = true)
    {
        var persistKey = $"{owner}/{repo}#{prNumber}";
        var key = $"inproc:{persistKey.ToLowerInvariant()}";
        var existing = MonitoredPrs.FirstOrDefault(t => string.Equals(t.Key, key, StringComparison.OrdinalIgnoreCase));
        if (existing != null)
        {
            if (startMonitoring && existing.InProcessMonitor is { IsMonitoringEnabled: false } existingVm)
                existingVm.SetMonitoringEnabled(true, triggerImmediatePoll: true);
            if (selectTab)
            {
                SelectedMonitorTab = existing;
                SelectedTopTabIndex = MyPrsTabIndex;
            }
            return existing;
        }

        if (startMonitoring)
            _monitoredPrStore.Add(persistKey);

        var vm = new InProcessPrMonitorViewModel(
            owner,
            repo,
            prNumber,
            currentUser,
            _prBackend,
            _sdkService,
            () => _activeInbox?.SelectedModelId,
            initialTitle,
            initialUrl,
            confirmAction: prompt => _confirmHandler != null ? _confirmHandler(prompt) : Task.FromResult(true),
            initialMonitoringEnabled: startMonitoring,
            rateLimitCoordinator: _rateLimitCoordinator,
            onMonitoringChanged: enabled =>
            {
                if (enabled)
                    _monitoredPrStore.Add(persistKey);
                else
                    _monitoredPrStore.Remove(persistKey);
                Dispatcher.UIThread.Post(NotifyMonitorCollectionChanged);
            },
            utcNow: _utcNow);

        var tab = new MonitorTabItem(key, vm);
        MonitoredPrs.Add(tab);
        NotifyMonitorCollectionChanged();

        if (selectTab || SelectedMonitorTab == null)
            SelectedMonitorTab = tab;
        if (selectTab)
            SelectedTopTabIndex = MyPrsTabIndex;

        if (startMonitoring)
            _ = vm.PollNowAsync();
        return tab;
    }

    public void ToggleMonitorTab(MonitorTabItem tab)
    {
        if (tab.InProcessMonitor == null)
            return;
        tab.InProcessMonitor.ToggleMonitoring();
        NotifyMonitorCollectionChanged();
    }

    public async Task<int> MonitorShownAsync()
    {
        if (_disposed)
            return 0;

        var targets = FilteredMonitoredPrs
            .Where(t => t.IsInProcess && t.InProcessMonitor is { IsMonitoringEnabled: false, CanToggleMonitoring: true })
            .ToList();
        if (targets.Count == 0)
            return 0;

        if (targets.Count > 10 && _confirmHandler != null)
        {
            var repoScope = _selectedRepository?.Repository ?? "all matching repositories";
            var approved = await _confirmHandler(
                $"Start active monitoring for {targets.Count} pull requests in {repoScope}?\n\n" +
                "Status checks are throttled (max 2 concurrent) and automatically pause if GitHub rate limits are reached.");
            if (!approved)
                return 0;
        }

        foreach (var tab in targets)
            tab.InProcessMonitor!.SetMonitoringEnabled(true, triggerImmediatePoll: true);

        NotifyMonitorCollectionChanged();
        MonitorLaunchStatus = $"Started monitoring {targets.Count} PR(s).";
        return targets.Count;
    }

    public int PauseShown()
    {
        if (_disposed)
            return 0;

        var targets = FilteredMonitoredPrs
            .Where(t => t.IsInProcess && t.InProcessMonitor is { IsMonitoringEnabled: true, CanToggleMonitoring: true })
            .ToList();
        if (targets.Count == 0)
            return 0;

        foreach (var tab in targets)
            tab.InProcessMonitor!.SetMonitoringEnabled(false, triggerImmediatePoll: false);

        NotifyMonitorCollectionChanged();
        MonitorLaunchStatus = $"Paused monitoring for {targets.Count} PR(s).";
        return targets.Count;
    }

    public void CloseMonitorTab(MonitorTabItem tab, bool markDismissed = true)
    {
        if (!MonitoredPrs.Contains(tab))
            return;

        if (markDismissed && tab.IsExternal)
            _dismissedMonitorPids[tab.Key] = tab.ServerPid;

        if (tab.IsInProcess)
            _monitoredPrStore.Remove(tab.RepoAndNumber);

        var index = MonitoredPrs.IndexOf(tab);
        MonitoredPrs.Remove(tab);
        tab.Dispose();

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

            var repoLabel = !string.IsNullOrWhiteSpace(entry.Owner) && !string.IsNullOrWhiteSpace(entry.Repo)
                ? $"{entry.Owner}/{entry.Repo}"
                : entry.Repo;
            AttachMonitor(entry.PrNumber, entry.LogFile, entry.TriggerFile, entry.DebugFile,
                selectTab: false, serverPid: entry.ServerPid, repoLabel: repoLabel, initialTitle: entry.PrTitle);
        }
    }

    public async Task StartMonitoringAsync(string? prTarget, CancellationToken cancellationToken = default)
    {
        if (_disposed || _isLaunchingMonitor)
            return;

        IsLaunchingMonitor = true;
        try
        {
            if (_customLaunchPrMonitor != null)
            {
                await _customLaunchPrMonitor(prTarget, null, cancellationToken);
                MonitorLaunchStatus = string.IsNullOrWhiteSpace(prTarget)
                    ? "Started PR monitor for all open PRs."
                    : $"Started PR monitor for {prTarget.Trim()}.";
                return;
            }

            if (string.IsNullOrWhiteSpace(prTarget))
            {
                MonitorLaunchStatus = "Loading your open pull requests...";
                var user = await GetCachedUserAsync(cancellationToken);
                var prs = await Task.Run(() => _prBackend.FetchUserPrsAsync(user, cancellationToken), cancellationToken);
                if (_disposed)
                    return;

                if (prs.Count == 0)
                {
                    MonitorLaunchStatus = $"No open pull requests found for @{user}.";
                    return;
                }

                var autoResumed = 0;
                for (var i = 0; i < prs.Count; i++)
                {
                    var pr = prs[i];
                    var persistKey = $"{pr.Owner}/{pr.Repo}#{pr.Number}";
                    var shouldMonitor = _monitoredPrStore.Contains(persistKey);
                    if (shouldMonitor)
                        autoResumed++;
                    AttachInProcessMonitor(pr.Owner, pr.Repo, pr.Number, user, pr.Title, pr.Url,
                        selectTab: i == 0 && SelectedMonitorTab == null,
                        startMonitoring: shouldMonitor);
                }

                SelectedTopTabIndex = MyPrsTabIndex;
                MonitorLaunchStatus = autoResumed > 0
                    ? $"Loaded {prs.Count} open PR(s) for @{user} ({autoResumed} actively monitoring). Click Monitor on any PR to track it."
                    : $"Loaded {prs.Count} open PR(s) for @{user} (none actively monitoring). Select any PR and click Monitor or Check Once.";
                return;
            }

            var rawTarget = prTarget.Trim();
            MonitorLaunchStatus = $"Resolving {rawTarget}...";
            PrTargetReference resolved;
            if (PrTargetParser.TryParseExplicit(rawTarget, out var parsed) && parsed != null)
            {
                resolved = parsed;
            }
            else if (PrTargetParser.TryParseBareNumber(rawTarget, out var bareNumber))
            {
                resolved = await Task.Run(() => _prBackend.ResolveBarePrNumberAsync(bareNumber, cancellationToken), cancellationToken);
            }
            else
            {
                MonitorLaunchStatus = "Enter a GitHub PR URL (https://github.com/owner/repo/pull/123), owner/repo#123, or #123.";
                return;
            }

            var currentUser = await GetCachedUserAsync(cancellationToken);
            if (_disposed)
                return;

            AttachInProcessMonitor(resolved.Owner, resolved.Repo, resolved.PrNumber, currentUser, selectTab: true, startMonitoring: true);
            MonitorLaunchStatus = $"Monitoring {resolved.DisplayKey} in-app.";
            PrTargetInput = "";
        }
        catch (OperationCanceledException)
        {
            MonitorLaunchStatus = "";
        }
        catch (Exception ex)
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
        if (_disposed)
            return;

        var now = _utcNow();
        UpdateRateLimitBanner(now);

        if (MonitoredPrs.Count == 0)
            return;

        foreach (var tab in MonitoredPrs.ToList())
        {
            tab.ExternalMonitor?.PollOnce();
            tab.InProcessMonitor?.TickSchedule(now);
        }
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

        _rateLimitCoordinator.StateChanged -= OnRateLimitStateChanged;

        _activeInbox?.Dispose();
        _activeInbox = null;

        foreach (var chat in EngageChats.ToList())
        {
            try { chat.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(3)); }
            catch { }
        }
        EngageChats.Clear();

        foreach (var tab in MonitoredPrs.ToList())
            tab.Dispose();
        MonitoredPrs.Clear();
        FilteredMonitoredPrs.Clear();

        if (_ownsRateLimitCoordinator)
            _rateLimitCoordinator.Dispose();

        if (_ownsSdkService)
        {
            try { _sdkService.DisposeAsync().AsTask().Wait(TimeSpan.FromSeconds(5)); }
            catch { }
        }
    }

    private async Task<string> GetCachedUserAsync(CancellationToken cancellationToken)
    {
        if (!string.IsNullOrWhiteSpace(_cachedCurrentUser))
            return _cachedCurrentUser;

        var user = await Task.Run(() => _prBackend.FetchCurrentUserAsync(cancellationToken), cancellationToken);
        if (!string.IsNullOrWhiteSpace(user))
            _cachedCurrentUser = user;
        return user;
    }

    private void OnRateLimitStateChanged() =>
        Dispatcher.UIThread.Post(() =>
        {
            if (!_disposed)
                UpdateRateLimitBanner(_utcNow());
        });

    private void UpdateRateLimitBanner(DateTimeOffset now) =>
        RateLimitBanner = _rateLimitCoordinator.FormatBanner(now) ?? "";

    private void RefreshAvailableRepositories()
    {
        var previousRepo = _selectedRepository?.Repository;
        var repoGroups = MonitoredPrs
            .Where(t => !string.IsNullOrWhiteSpace(t.RepositoryFullName))
            .GroupBy(t => t.RepositoryFullName, StringComparer.OrdinalIgnoreCase)
            .Select(g => new RepoFilterOption(g.First().RepositoryFullName, g.Count()))
            .OrderByDescending(r => r.Count)
            .ThenBy(r => r.Repository, StringComparer.OrdinalIgnoreCase)
            .ToList();

        _updatingRepositories = true;
        try
        {
            AvailableRepositories.Clear();
            var allOption = new RepoFilterOption(null, MonitoredPrs.Count);
            AvailableRepositories.Add(allOption);
            foreach (var option in repoGroups)
                AvailableRepositories.Add(option);

            var preserved = previousRepo != null
                ? AvailableRepositories.FirstOrDefault(r => string.Equals(r.Repository, previousRepo, StringComparison.OrdinalIgnoreCase))
                : null;
            SelectedRepository = preserved ?? allOption;
        }
        finally
        {
            _updatingRepositories = false;
        }
    }

    private void RefreshFilteredMonitors()
    {
        var selectedRepo = _selectedRepository?.Repository;
        var query = (_prFilterText ?? "").Trim();
        var matching = MonitoredPrs.Where(tab =>
        {
            if (selectedRepo != null &&
                !string.Equals(tab.RepositoryFullName, selectedRepo, StringComparison.OrdinalIgnoreCase))
                return false;
            if (_showMonitoringOnly && !tab.IsActivelyMonitored)
                return false;
            if (string.IsNullOrEmpty(query))
                return true;
            return tab.PrTitle.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   tab.RepoAndNumber.Contains(query, StringComparison.OrdinalIgnoreCase) ||
                   ($"#{tab.PrNumber}").Contains(query, StringComparison.OrdinalIgnoreCase);
        }).ToList();

        FilteredMonitoredPrs.Clear();
        foreach (var item in matching)
            FilteredMonitoredPrs.Add(item);

        OnPropertyChanged(nameof(PrFilterSummary));
        OnPropertyChanged(nameof(MonitorShownCount));
        OnPropertyChanged(nameof(PauseShownCount));
        OnPropertyChanged(nameof(CanMonitorShown));
        OnPropertyChanged(nameof(CanPauseShown));
        OnPropertyChanged(nameof(MonitorShownLabel));
        OnPropertyChanged(nameof(PauseShownLabel));
    }

    private void NotifyMonitorCollectionChanged()
    {
        RefreshAvailableRepositories();
        RefreshFilteredMonitors();
        OnPropertyChanged(nameof(HasMonitoredPrs));
        OnPropertyChanged(nameof(HasNoMonitoredPrs));
        OnPropertyChanged(nameof(ActiveMonitorCount));
        OnPropertyChanged(nameof(MyPrsTabHeader));
        OnPropertyChanged(nameof(PrFilterSummary));
    }

    private void NotifyEngageCollectionChanged()
    {
        OnPropertyChanged(nameof(HasEngageChats));
        OnPropertyChanged(nameof(HasNoEngageChats));
        OnPropertyChanged(nameof(EngageTabHeader));
    }

    private InboxViewModel CreateDefaultInboxViewModel(string profileDirectory)
    {
        var viewerLock = new InboxViewerLock(profileDirectory);
        var client = new InboxRpcClient(profileDirectory);
        return new InboxViewModel(
            profileDirectory,
            client.SendAsync,
            viewerLock,
            sdkService: _sdkService,
            onOpenEngagementChat: engagement => Dispatcher.UIThread.Post(() => OpenEngageChat(engagement, selectTab: true)),
            onClarificationNeeded: prompt => _clarificationHandler != null
                ? _clarificationHandler(prompt)
                : Task.FromResult<InboxClarificationResolution?>(null));
    }
}
