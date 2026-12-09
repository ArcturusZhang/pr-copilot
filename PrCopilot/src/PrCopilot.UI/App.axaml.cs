// Licensed under the MIT License.

using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using PrCopilot.Inbox;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;
using PrCopilot.Viewer;

namespace PrCopilot.UI;

internal sealed class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var options = UiLaunchOptions.Parse(desktop.Args ?? []);
            desktop.MainWindow = CreateStartupWindow(desktop, options);
        }

        base.OnFrameworkInitializationCompleted();
    }

    private static Window CreateStartupWindow(IClassicDesktopStyleApplicationLifetime desktop, UiLaunchOptions options)
    {
        if (options.Mode == UiLaunchMode.Monitor)
        {
            if (options.ErrorMessage != null || options.PrNumber == null || options.LogFile == null || options.TriggerFile == null)
            {
                Environment.ExitCode = 1;
                return new TextViewerDialog("Invalid PR Monitor Arguments", options.ErrorMessage ?? "Missing required monitor arguments.");
            }

            var vm = new MonitorViewModel(options.PrNumber.Value, options.LogFile, options.TriggerFile, options.DebugFile, managePidFile: true);
            return new MonitorWindow(vm);
        }

        if (options.Mode == UiLaunchMode.Inbox && options.ProfileDirectory != null)
            return CreateInboxOrLockErrorWindow(options.ProfileDirectory);

        return CreateProfilePickerWindow(desktop, options.ErrorMessage);
    }

    private static Window CreateProfilePickerWindow(IClassicDesktopStyleApplicationLifetime desktop, string? initialError)
    {
        var profiles = ProfileDiscovery.Discover();
        var picker = new ProfilePickerWindow(profiles, initialError, (selectedProfile, startManager) =>
        {
            var next = CreateInboxOrLockErrorWindow(selectedProfile, autoStartManager: startManager);
            desktop.MainWindow = next;
            next.Show();
        });
        return picker;
    }

    private static Window CreateInboxOrLockErrorWindow(string profileDirectory, bool autoStartManager = false)
    {
        InboxViewerLock viewerLock;
        try
        {
            viewerLock = new InboxViewerLock(profileDirectory);
        }
        catch (Exception error) when (error is IOException or UnauthorizedAccessException)
        {
            Environment.ExitCode = 1;
            return new TextViewerDialog("Inbox Dashboard Already Open", InboxViewerDisplay.Sanitize(error.Message));
        }

        var client = new InboxRpcClient(profileDirectory);
        var vm = new InboxViewModel(profileDirectory, client.SendAsync, viewerLock);
        return new InboxWindow(vm, startPolling: true, autoStartManager: autoStartManager);
    }
}
