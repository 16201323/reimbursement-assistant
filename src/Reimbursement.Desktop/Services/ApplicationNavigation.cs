using System.Windows;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Services;

internal static class ApplicationNavigation
{
    private static StartupWindow? _startup;

    internal static void ShowStartup()
    {
        if (_startup is { IsVisible: true }) { _startup.Activate(); return; }
        if (Application.Current.MainWindow is not MainWindow main) throw new InvalidOperationException("启动窗口尚未就绪");
        var startup = new StartupWindow(main.Model);
        _startup = startup;
        try
        {
            if (startup.ShowDialog() == true) { main.Show(); main.Activate(); }
            else if (!FinanceSession.HasOpenWindows && Application.Current.ShutdownMode != ShutdownMode.OnExplicitShutdown) Application.Current.Shutdown();
        }
        finally { if (_startup == startup) _startup = null; }
    }
}
