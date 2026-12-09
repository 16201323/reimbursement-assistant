using System.Windows;

namespace Reimbursement.Desktop.ViewModels;

// 财务专用：本次运行的登录状态与已开财务窗口追踪。
// 登录不持久化（关闭程序即失效）；凭据始终取自默认配置 settings.default.json，不允许被本地 settings.json 覆盖。
// 不依赖具体窗口类型，只用弱引用计数，供 App 判断关闭启动页后是否仍有财务窗口需要保活。
public static class FinanceSession
{
    public static bool IsLoggedIn { get; private set; }
    public static string Account { get; private set; } = "";
    public static event Action? StateChanged;

    private static readonly List<WeakReference<Window>> _openWindows = [];

    // 校验账号密码：与默认配置 Finance 节比对；成功后置位本次运行登录状态并广播。
    public static bool Login(string? account, string? password)
    {
        var fin = SettingsStore.Load().Finance;
        if (!string.Equals(account?.Trim(), fin.Account, StringComparison.Ordinal) || password != fin.Password)
            return false;
        IsLoggedIn = true;
        Account = fin.Account;
        StateChanged?.Invoke();
        return true;
    }

    public static void Logout()
    {
        IsLoggedIn = false;
        Account = "";
        StateChanged?.Invoke();
    }

    // 财务窗口打开时登记，关闭时注销；用弱引用避免阻碍窗口回收。
    public static void RegisterOpen(Window window)
    {
        lock (_openWindows)
        {
            _openWindows.RemoveAll(r => !r.TryGetTarget(out _));
            _openWindows.Add(new WeakReference<Window>(window));
        }
    }

    public static void UnregisterOpen(Window window)
    {
        lock (_openWindows)
        {
            _openWindows.RemoveAll(r => !r.TryGetTarget(out var target) || target == window);
        }
        // 员工主窗可能从未显示：最后一个财务窗关闭后，不让隐藏主窗使进程滞留。
        Application.Current.Dispatcher.BeginInvoke(new Action(() =>
        {
            if (Application.Current.ShutdownMode != ShutdownMode.OnExplicitShutdown &&
                !HasOpenWindows && !Application.Current.Windows.OfType<Window>().Any(w => w.IsVisible))
                Application.Current.Shutdown();
        }));
    }

    public static bool HasOpenWindows
    {
        get
        {
            lock (_openWindows)
            {
                _openWindows.RemoveAll(r => !r.TryGetTarget(out _));
                return _openWindows.Count > 0;
            }
        }
    }
}
