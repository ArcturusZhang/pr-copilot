// Licensed under the MIT License.

using Avalonia;

namespace PrCopilot.UI;

internal static class Program
{
    [STAThread]
    public static int Main(string[] args)
    {
        CleanupOldBinaries();

        var options = UiLaunchOptions.Parse(args);
        var instanceLock = UiSingleInstanceIpc.TryAcquireInstanceLock();
        if (instanceLock == null)
        {
            var forwarded = UiSingleInstanceIpc.TryForward(UiActivationRequest.FromLaunchOptions(options));
            if (forwarded)
                return 0;

            instanceLock = UiSingleInstanceIpc.TryAcquireInstanceLock();
            if (instanceLock == null)
                return 0;
        }

        App.SetSingleInstanceLock(instanceLock);
        return BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();

    private static void CleanupOldBinaries()
    {
        var pattern = OperatingSystem.IsWindows() ? "PrCopilot.UI.old*.exe" : "PrCopilot.UI.old*";
        try
        {
            foreach (var old in Directory.GetFiles(AppContext.BaseDirectory, pattern)
                .Where(f => !f.EndsWith(".pdb", StringComparison.OrdinalIgnoreCase)))
            {
                try { File.Delete(old); } catch { }
            }
        }
        catch
        {
        }
    }
}
