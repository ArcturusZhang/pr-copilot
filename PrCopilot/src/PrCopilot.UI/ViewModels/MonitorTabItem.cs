// Licensed under the MIT License.

namespace PrCopilot.UI.ViewModels;

internal sealed class MonitorTabItem : ViewModelBase
{
    private string _tabTitle;

    public MonitorTabItem(string key, int prNumber, string logFile, int serverPid, string tabTitle, MonitorViewModel viewModel)
    {
        Key = key;
        PrNumber = prNumber;
        LogFile = logFile;
        ServerPid = serverPid;
        _tabTitle = tabTitle;
        ViewModel = viewModel;
    }

    public string Key { get; }
    public int PrNumber { get; }
    public string LogFile { get; }
    public int ServerPid { get; }
    public MonitorViewModel ViewModel { get; }

    public string TabTitle
    {
        get => _tabTitle;
        set => SetProperty(ref _tabTitle, value);
    }
}
