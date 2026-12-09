// Licensed under the MIT License.

using System.Collections.ObjectModel;
using PrCopilot.Inbox;

namespace PrCopilot.UI.ViewModels;

internal sealed class ProfilePickerViewModel : ViewModelBase
{
    private readonly Func<string, CancellationToken, Task<InboxProfileInitResult>> _initializeProfile;
    private readonly Func<IReadOnlyList<DiscoveredProfile>> _discoverProfiles;
    private readonly Func<string, string> _validateProfile;
    private readonly Action<string, bool> _onOpen;

    private DiscoveredProfile? _selectedProfile;
    private string _profilePath = "";
    private string _gitHubHost = "github.com";
    private bool _startManagerAfterInit = true;
    private bool _isInitializing;
    private string _statusMessage = "";
    private string _errorMessage = "";

    public ProfilePickerViewModel(
        IReadOnlyList<DiscoveredProfile> initialProfiles,
        string? initialError,
        Action<string, bool> onOpen,
        Func<string, CancellationToken, Task<InboxProfileInitResult>>? initializeProfile = null,
        Func<IReadOnlyList<DiscoveredProfile>>? discoverProfiles = null,
        Func<string, string>? validateProfile = null)
    {
        _onOpen = onOpen;
        _initializeProfile = initializeProfile ?? ((host, ct) => InboxProfileInitializer.InitializeAsync(host, cancellationToken: ct));
        _discoverProfiles = discoverProfiles ?? (() => ProfileDiscovery.Discover());
        _validateProfile = validateProfile ?? InboxPaths.ValidateProfile;

        foreach (var profile in initialProfiles)
            Profiles.Add(profile);

        if (Profiles.Count > 0)
            SelectedProfile = Profiles[0];

        if (!string.IsNullOrWhiteSpace(initialError))
            ErrorMessage = initialError;
    }

    public ObservableCollection<DiscoveredProfile> Profiles { get; } = [];

    public bool HasProfiles => Profiles.Count > 0;
    public bool HasNoProfiles => Profiles.Count == 0;
    public bool HasError => !string.IsNullOrWhiteSpace(_errorMessage);
    public bool HasStatus => !string.IsNullOrWhiteSpace(_statusMessage);
    public bool CanInteract => !_isInitializing;
    public string InitializeButtonText => _isInitializing ? "Initializing..." : "Initialize & Open";

    public DiscoveredProfile? SelectedProfile
    {
        get => _selectedProfile;
        set
        {
            if (SetProperty(ref _selectedProfile, value) && value != null)
                ProfilePath = value.ProfileDirectory;
        }
    }

    public string ProfilePath
    {
        get => _profilePath;
        set => SetProperty(ref _profilePath, value);
    }

    public string GitHubHost
    {
        get => _gitHubHost;
        set => SetProperty(ref _gitHubHost, value);
    }

    public bool StartManagerAfterInit
    {
        get => _startManagerAfterInit;
        set => SetProperty(ref _startManagerAfterInit, value);
    }

    public bool IsInitializing
    {
        get => _isInitializing;
        private set
        {
            if (SetProperty(ref _isInitializing, value))
            {
                OnPropertyChanged(nameof(CanInteract));
                OnPropertyChanged(nameof(InitializeButtonText));
            }
        }
    }

    public string StatusMessage
    {
        get => _statusMessage;
        private set
        {
            if (SetProperty(ref _statusMessage, value))
                OnPropertyChanged(nameof(HasStatus));
        }
    }

    public string ErrorMessage
    {
        get => _errorMessage;
        private set
        {
            if (SetProperty(ref _errorMessage, value))
                OnPropertyChanged(nameof(HasError));
        }
    }

    public bool TryOpenExisting(bool startManager)
    {
        if (IsInitializing)
            return false;

        ErrorMessage = "";
        var candidate = (ProfilePath ?? "").Trim();
        if (string.IsNullOrWhiteSpace(candidate))
        {
            ErrorMessage = "Select a discovered profile, initialize one above, or enter a valid gh-inbox profile path.";
            return false;
        }

        try
        {
            var validated = _validateProfile(candidate);
            _onOpen(validated, startManager);
            return true;
        }
        catch (ArgumentException ex)
        {
            ErrorMessage = ex.Message;
            return false;
        }
    }

    public async Task<bool> InitializeProfileAsync(CancellationToken cancellationToken = default)
    {
        if (IsInitializing)
            return false;

        var host = string.IsNullOrWhiteSpace(GitHubHost) ? "github.com" : GitHubHost.Trim();
        ErrorMessage = "";
        StatusMessage = $"Verifying GitHub CLI authentication for {host} and initializing profile...";
        IsInitializing = true;

        try
        {
            var result = await Task.Run(() => _initializeProfile(host, cancellationToken), cancellationToken);
            RefreshProfiles(result.ProfileDirectory);
            ProfilePath = result.ProfileDirectory;
            StatusMessage = $"Initialized profile for {result.Account.Login}@{result.Account.Host}.";
            _onOpen(result.ProfileDirectory, StartManagerAfterInit);
            return true;
        }
        catch (OperationCanceledException)
        {
            StatusMessage = "";
            return false;
        }
        catch (Exception ex) when (ex is ArgumentException or InboxGitHubException or IOException or InvalidOperationException or UnauthorizedAccessException)
        {
            StatusMessage = "";
            ErrorMessage = ex.Message;
            return false;
        }
        finally
        {
            IsInitializing = false;
        }
    }

    public void RefreshDiscoveredProfiles(string? selectDirectory = null)
    {
        var discovered = _discoverProfiles();
        Profiles.Clear();
        foreach (var profile in discovered)
            Profiles.Add(profile);
        OnPropertyChanged(nameof(HasProfiles));
        OnPropertyChanged(nameof(HasNoProfiles));

        if (!string.IsNullOrWhiteSpace(selectDirectory))
        {
            var match = Profiles.FirstOrDefault(p =>
                string.Equals(p.ProfileDirectory, selectDirectory, StringComparison.OrdinalIgnoreCase));
            if (match != null)
            {
                SelectedProfile = match;
                return;
            }
        }

        if (SelectedProfile == null && Profiles.Count > 0)
            SelectedProfile = Profiles[0];
    }

    private void RefreshProfiles(string selectDirectory) => RefreshDiscoveredProfiles(selectDirectory);
}
