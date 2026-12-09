// Licensed under the MIT License.

using System.Collections.ObjectModel;
using System.ComponentModel;
using System.Diagnostics;
using Avalonia.Media;
using Avalonia.Threading;
using Microsoft.Extensions.AI;
using PrCopilot.Inbox;
using PrCopilot.UI.Services;
using PrCopilot.Viewer;

namespace PrCopilot.UI.ViewModels;

internal sealed class EngageChatViewModel : ViewModelBase, IAsyncDisposable
{
    private static readonly IBrush ActiveBrush = new SolidColorBrush(Color.Parse("#0D9488"));
    private static readonly IBrush AwaitingBrush = new SolidColorBrush(Color.Parse("#D97706"));
    private static readonly IBrush DoneBrush = new SolidColorBrush(Color.Parse("#16A34A"));
    private static readonly IBrush FailedBrush = new SolidColorBrush(Color.Parse("#DC2626"));

    private readonly ICopilotSdkService _sdkService;
    private readonly Func<InboxRpcRequest, CancellationToken, Task<InboxRpcResponse>> _sendRpc;
    private readonly Func<string?> _getSelectedModel;
    private readonly Func<string, Task<bool>>? _confirmAction;
    private readonly Action<Action> _dispatch;
    private readonly CancellationTokenSource _lifetime = new();

    private ICopilotChatSession? _session;
    private ChatMessageViewModel? _streamingAssistant;
    private long _lastSequence;
    private bool _isBusy;
    private string _inputText = "";
    private string _statusText = "Initializing engagement...";
    private InboxWorkerStatus _workerStatus;
    private InboxWorkerStatus _reportedStatus;
    private string _sourceUrl = "";
    private string _titleSummary;
    private bool _started;
    private bool _disposed;

    public EngageChatViewModel(
        InboxEngagement engagement,
        ICopilotSdkService sdkService,
        Func<InboxRpcRequest, CancellationToken, Task<InboxRpcResponse>> sendRpc,
        Func<string?> getSelectedModel,
        Func<string, Task<bool>>? confirmAction = null,
        Action<Action>? dispatch = null)
    {
        Engagement = engagement;
        _sdkService = sdkService;
        _sendRpc = sendRpc;
        _getSelectedModel = getSelectedModel;
        _confirmAction = confirmAction;
        _dispatch = dispatch ?? (action => Dispatcher.UIThread.Post(action));
        _workerStatus = engagement.Status;
        _reportedStatus = engagement.Status;
        _lastSequence = engagement.LastSequence;
        _titleSummary = engagement.ItemId;
        TabTitle = engagement.ItemId;
    }

    public InboxEngagement Engagement { get; }
    public string EngagementId => Engagement.Id;
    public ObservableCollection<ChatMessageViewModel> Messages { get; } = [];

    public string TabTitle { get; private set; }

    public string TitleSummary
    {
        get => _titleSummary;
        private set => SetProperty(ref _titleSummary, value);
    }

    public string SourceUrl
    {
        get => _sourceUrl;
        private set
        {
            if (SetProperty(ref _sourceUrl, value))
                OnPropertyChanged(nameof(HasSourceUrl));
        }
    }

    public bool HasSourceUrl => !string.IsNullOrWhiteSpace(_sourceUrl);

    public InboxWorkerStatus WorkerStatus
    {
        get => _workerStatus;
        private set
        {
            if (SetProperty(ref _workerStatus, value))
            {
                OnPropertyChanged(nameof(WorkerStatusText));
                OnPropertyChanged(nameof(WorkerStatusBrush));
            }
        }
    }

    public string WorkerStatusText => _workerStatus.ToString();

    public IBrush WorkerStatusBrush => _workerStatus switch
    {
        InboxWorkerStatus.Active or InboxWorkerStatus.Launching => ActiveBrush,
        InboxWorkerStatus.AwaitingUser or InboxWorkerStatus.WaitingExternal => AwaitingBrush,
        InboxWorkerStatus.Completed or InboxWorkerStatus.NoActionNeeded => DoneBrush,
        _ => FailedBrush
    };

    public bool IsBusy
    {
        get => _isBusy;
        private set
        {
            if (SetProperty(ref _isBusy, value))
                OnPropertyChanged(nameof(CanSend));
        }
    }

    public bool CanSend => !_isBusy && !_disposed;

    public string InputText
    {
        get => _inputText;
        set => SetProperty(ref _inputText, value);
    }

    public string StatusText
    {
        get => _statusText;
        private set => SetProperty(ref _statusText, value);
    }

    public async Task StartAsync()
    {
        if (_started || _disposed)
            return;
        _started = true;
        IsBusy = true;

        try
        {
            StatusText = "Loading handoff & envelope...";
            var envelope = InboxHandoffFiles.ReadEnvelope(Engagement.EnvelopePath);
            var handoffMarkdown = await File.ReadAllTextAsync(Engagement.HandoffPath, _lifetime.Token);
            var existingReports = InboxHandoffFiles.ReadReports(Engagement, 0);
            if (existingReports.Count > 0)
                _lastSequence = Math.Max(_lastSequence, existingReports.Max(r => r.Sequence));

            var ev = envelope.Item.Evidence;
            TabTitle = $"{ev.Repository}#{ev.Number}";
            OnPropertyChanged(nameof(TabTitle));
            TitleSummary = $"{ev.Repository}#{ev.Number} — {InboxViewerDisplay.Sanitize(ev.Title)}";
            SourceUrl = ev.Url;

            AddMessage("System",
                $"Loaded engagement {Engagement.Id} for {ev.Repository}#{ev.Number} (v{Engagement.EvidenceVersion}, gen {Engagement.SignalGeneration}).");

            await ReportStatusAsync(
                InboxWorkerStatus.Active,
                "Loaded the assigned handoff inside PrCopilot.UI in-app chat.",
                _lifetime.Token);

            StatusText = "Starting Copilot SDK session...";
            var resume = File.Exists(Path.Combine(Engagement.WorkerSessionFolder, "events.jsonl"));
            var reportTool = AIFunctionFactory.Create(
                (string status, string summary) => ReportFromToolAsync(status, summary),
                name: "gh_inbox_report",
                description: "Report durable engagement progress/outcome back to the GitHub Inbox manager. " +
                             "Valid status values: active, awaiting_user, waiting_external, completed, no_action_needed, cancelled, failed.");

            _session = await _sdkService.OpenChatSessionAsync(
                new CopilotSessionRequest
                {
                    SessionId = Engagement.WorkerSessionId,
                    Name = $"inbox-{Engagement.Id}",
                    Model = _getSelectedModel(),
                    WorkingDirectory = Path.GetDirectoryName(Engagement.HandoffPath),
                    SystemPrompt = handoffMarkdown,
                    ResumeIfExists = resume,
                    AutoApproveSafeTools = true,
                    AutoApproveMutations = false,
                    CustomTools = [reportTool],
                    ConfirmActionAsync = _confirmAction
                },
                _lifetime.Token);
            _session.StreamUpdated += OnStreamUpdated;

            var initialPrompt = resume
                ? "Continue this GitHub inbox engagement from where we left off. Summarize current status and any pending drafts for user approval."
                : "Read the handoff context in your system prompt and begin this GitHub inbox engagement. " +
                  "Gather any needed context, prepare exact proposed drafts or recommendations, and present them clearly for my approval before posting anything to GitHub.";

            StatusText = "Copilot is working...";
            var reply = await _session.SendAsync(initialPrompt, _lifetime.Token);
            EnsureFinalAssistantMessage(reply);

            if (_reportedStatus == InboxWorkerStatus.Active)
                await ReportStatusAsync(InboxWorkerStatus.AwaitingUser, "Prepared initial analysis and awaiting user input.", _lifetime.Token);

            StatusText = "Ready — type a message to continue or approve drafts.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled.";
        }
        catch (Exception ex)
        {
            AddMessage("Error", ex.Message);
            StatusText = $"Error: {ex.Message}";
            try
            {
                await ReportStatusAsync(InboxWorkerStatus.Failed, $"In-app engage session failed: {ex.Message}", CancellationToken.None);
            }
            catch
            {
            }
        }
        finally
        {
            _streamingAssistant = null;
            IsBusy = false;
        }
    }

    public async Task SendUserMessageAsync()
    {
        if (_disposed || _isBusy || _session == null)
            return;

        var prompt = (InputText ?? "").Trim();
        if (string.IsNullOrWhiteSpace(prompt))
            return;

        InputText = "";
        AddMessage("User", prompt);
        IsBusy = true;
        StatusText = "Copilot is responding...";
        _streamingAssistant = null;

        try
        {
            var reply = await _session.SendAsync(prompt, _lifetime.Token);
            EnsureFinalAssistantMessage(reply);
            StatusText = "Ready.";
        }
        catch (OperationCanceledException)
        {
            StatusText = "Cancelled.";
        }
        catch (Exception ex)
        {
            AddMessage("Error", ex.Message);
            StatusText = $"Error: {ex.Message}";
        }
        finally
        {
            _streamingAssistant = null;
            IsBusy = false;
        }
    }

    public async Task AbortAsync()
    {
        if (_session != null)
            await _session.AbortAsync(CancellationToken.None);
        StatusText = "Aborted current turn.";
    }

    public async Task MarkOutcomeAsync(InboxWorkerStatus status, string summary)
    {
        try
        {
            await ReportStatusAsync(status, summary, _lifetime.Token);
            AddMessage("System", $"Reported status '{status}': {summary}");
            StatusText = $"Reported {status}.";
        }
        catch (Exception ex)
        {
            AddMessage("Error", $"Failed to report {status}: {ex.Message}");
            StatusText = $"Report error: {ex.Message}";
        }
    }

    public async Task OpenInTerminalFallbackAsync()
    {
        try
        {
            var optionsPath = Path.Combine(Engagement.ProfileDirectory, "options.json");
            var options = File.Exists(optionsPath)
                ? InboxJson.Deserialize<InboxOptions>(await File.ReadAllTextAsync(optionsPath))
                : new InboxOptions();
            var launcher = new CopilotInboxWorkerLauncher(options.WorkerCommand, options.EffectiveReviewSkill, options.EffectiveRepoSkill);
            await launcher.LaunchAsync(Engagement, _lifetime.Token);
            AddMessage("System", "Opened this engagement in an external Windows Terminal Copilot tab.");
        }
        catch (Exception ex)
        {
            AddMessage("Error", $"Could not open terminal fallback: {ex.Message}");
        }
    }

    public void OpenSourceInBrowser()
    {
        if (string.IsNullOrWhiteSpace(SourceUrl))
            return;
        try
        {
            using var process = Process.Start(InboxViewerDisplay.BrowserStartInfo(SourceUrl));
        }
        catch (Exception ex) when (ex is ArgumentException or Win32Exception or InvalidOperationException or NotSupportedException)
        {
            AddMessage("Error", $"Could not open source URL: {ex.Message}");
        }
    }

    private async Task<string> ReportFromToolAsync(string status, string summary)
    {
        if (!TryParseWorkerStatus(status, out var parsed) || parsed == InboxWorkerStatus.Launching)
            return $"Invalid status '{status}'. Use active, awaiting_user, waiting_external, completed, no_action_needed, cancelled, or failed.";

        var text = string.IsNullOrWhiteSpace(summary) ? $"Worker reported {parsed}." : summary.Trim();
        await ReportStatusAsync(parsed, text, _lifetime.Token);
        _dispatch(() => AddMessage("System", $"Agent reported '{parsed}': {text}"));
        return $"Recorded {parsed} (sequence {_lastSequence}).";
    }

    private async Task ReportStatusAsync(InboxWorkerStatus status, string summary, CancellationToken cancellationToken)
    {
        var nextSequence = Interlocked.Increment(ref _lastSequence);
        var report = new InboxWorkerReport
        {
            EngagementId = Engagement.Id,
            WorkerSessionId = Engagement.WorkerSessionId,
            SignalGeneration = Engagement.SignalGeneration,
            Sequence = nextSequence,
            Status = status,
            Summary = summary
        };

        await InboxHandoffFiles.PersistReportAsync(Engagement, report, cancellationToken);
        var response = await _sendRpc(
            new InboxRpcRequest { Operation = InboxRpcOperation.Report, Report = report },
            cancellationToken);
        if (!response.Success)
            throw new InvalidOperationException(response.Error ?? "Manager rejected worker report.");

        _reportedStatus = status;
        _dispatch(() => WorkerStatus = status);
    }

    private void OnStreamUpdated(CopilotStreamUpdate update)
    {
        _dispatch(() =>
        {
            if (_disposed)
                return;

            switch (update.Kind)
            {
                case "delta":
                    if (_streamingAssistant == null)
                    {
                        _streamingAssistant = new ChatMessageViewModel("Assistant", update.Text);
                        Messages.Add(_streamingAssistant);
                    }
                    else
                    {
                        _streamingAssistant.Append(update.Text);
                    }
                    break;
                case "tool_start":
                    _streamingAssistant = null;
                    Messages.Add(new ChatMessageViewModel("Tool", $"Running: {update.Text}"));
                    StatusText = $"Running tool: {update.Text}...";
                    break;
                case "tool_complete":
                    StatusText = $"Tool {update.Text}";
                    break;
                case "error":
                    _streamingAssistant = null;
                    Messages.Add(new ChatMessageViewModel("Error", update.Text));
                    break;
            }
        });
    }

    private void EnsureFinalAssistantMessage(string reply)
    {
        if (string.IsNullOrWhiteSpace(reply))
            return;
        _dispatch(() =>
        {
            if (_streamingAssistant == null)
                Messages.Add(new ChatMessageViewModel("Assistant", reply));
        });
    }

    private void AddMessage(string role, string content) =>
        _dispatch(() => Messages.Add(new ChatMessageViewModel(role, content)));

    private static bool TryParseWorkerStatus(string raw, out InboxWorkerStatus status)
    {
        var normalized = (raw ?? "").Trim().Replace("_", "", StringComparison.Ordinal).Replace("-", "", StringComparison.Ordinal);
        return Enum.TryParse(normalized, ignoreCase: true, out status);
    }

    public async ValueTask DisposeAsync()
    {
        if (_disposed)
            return;
        _disposed = true;
        await _lifetime.CancelAsync().ConfigureAwait(false);
        if (_session != null)
        {
            _session.StreamUpdated -= OnStreamUpdated;
            await _session.DisposeAsync().ConfigureAwait(false);
            _session = null;
        }
        _lifetime.Dispose();
    }
}
