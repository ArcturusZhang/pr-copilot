// Licensed under the MIT License.

using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Avalonia.Threading;
using PrCopilot.UI.ViewModels;
using PrCopilot.UI.Views;

namespace PrCopilot.UI;

internal sealed class App : Application
{
    private static FileStream? _singleInstanceLock;

    public static void SetSingleInstanceLock(FileStream instanceLock) => _singleInstanceLock = instanceLock;

    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var options = UiLaunchOptions.Parse(desktop.Args ?? []);
            var viewModel = new MainWindowViewModel(options);
            MainWindow? mainWindow = null;

            var instanceLock = Interlocked.Exchange(ref _singleInstanceLock, null);
            var ipcServer = UiSingleInstanceIpc.StartServer(
                request => Dispatcher.UIThread.Post(() => mainWindow?.HandleExternalActivation(request)),
                instanceLock);

            mainWindow = new MainWindow(viewModel, ipcServer, startTimers: true);
            desktop.MainWindow = mainWindow;
        }

        base.OnFrameworkInitializationCompleted();
    }
}
