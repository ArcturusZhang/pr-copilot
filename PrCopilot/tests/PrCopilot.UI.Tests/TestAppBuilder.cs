// Licensed under the MIT License.

using Avalonia;
using Avalonia.Headless;
using PrCopilot.UI;

[assembly: AvaloniaTestApplication(typeof(PrCopilot.UI.Tests.TestAppBuilder))]

namespace PrCopilot.UI.Tests;

public static class TestAppBuilder
{
    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UseHeadless(new AvaloniaHeadlessPlatformOptions());
}
