using System.Windows;
using System.Windows.Controls;
using System.Windows.Media;
using System.Windows.Threading;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Views;

namespace Reimbursement.Desktop.Checks;

internal static class FinanceNavigationChecks
{
    internal static string Run()
    {
        var log = new System.Text.StringBuilder();
        void Check(bool condition, string text)
        {
            if (!condition) throw new InvalidOperationException(text);
            log.AppendLine("PASS " + text);
        }
        var previousMain = Application.Current.MainWindow;
        var main = new MainWindow();
        Application.Current.MainWindow = main;
        FinanceSession.Logout();
        var startup = new StartupWindow(main.Model); startup.Show();
        FinanceAccessWindow.Open(startup);
        var access = Application.Current.Windows.OfType<FinanceAccessWindow>().Single(w => w.IsVisible);
        try
        {
            ((PasswordBox)access.FindName("FinPassword")).Password = "16204";
            Click(access, "登录");
            Check(!startup.IsVisible && access.IsVisible && access.Owner == null, "登录成功关闭启动窗，财务平台独立保留");
            Check(FinanceSession.HasOpenWindows, "仅财务平台也保持程序运行");
            Click(access, "报销单处理"); Click(access, "报销单处理");
            var financial = Application.Current.Windows.OfType<FinanceWindow>().Where(w => w.IsVisible).ToList();
            Check(financial.Count == 1, "财务业务窗口重复点击仍为单例");
            access.Close();
            Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Light, Wpf.Ui.Controls.WindowBackdropType.None, false);
            Click(financial[0], "财务平台");
            access = Application.Current.Windows.OfType<FinanceAccessWindow>().Single(w => w.IsVisible);
            Check(!financial[0].IsVisible, "返回财务平台后关闭报销单处理页");
            access.UpdateLayout();
            var canvas = (SolidColorBrush)Application.Current.FindResource("CanvasBrush");
            var background = (access.Content as Panel)?.Background as SolidColorBrush;
            Check(background?.Color == canvas.Color && Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() == Wpf.Ui.Appearance.ApplicationTheme.Dark,
                "关闭平台后从业务页重开，主题变化后仍有深色内容背景");
            for (var attempt = 0; attempt < 3; attempt++)
            {
                Click(access, "报销单处理");
                var activeFinance = Application.Current.Windows.OfType<FinanceWindow>().Single(w => w.IsVisible);
                access.Close();
                Click(activeFinance, "财务平台");
                access = Application.Current.Windows.OfType<FinanceAccessWindow>().Single(w => w.IsVisible);
                access.UpdateLayout();
                if ((access.Content as Panel)?.Background is not SolidColorBrush brush || brush.Color != canvas.Color ||
                    !((FrameworkElement)access.FindName("FinanceEntries")).IsVisible)
                    throw new InvalidOperationException("财务平台连续重开失去背景或功能入口");
            }
            Check(true, "连续三次往返业务页和财务平台，背景与入口均正常");
            var returned = false;
            var timer = new DispatcherTimer { Interval = TimeSpan.FromMilliseconds(200) };
            timer.Tick += (_, _) =>
            {
                var next = Application.Current.Windows.OfType<StartupWindow>().FirstOrDefault(w => w.IsVisible);
                if (next == null) return;
                returned = true; next.Close(); timer.Stop();
            };
            timer.Start();
            try { Click(access, "返回启动页"); } finally { timer.Stop(); }
            Check(returned && !access.IsVisible, "财务平台返回按钮实际打开新的启动窗口");
            var second = new StartupWindow(main.Model); second.Show();
            FinanceAccessWindow.Open(second);
            var reopened = Application.Current.Windows.OfType<FinanceAccessWindow>().Single(w => w.IsVisible);
            Check(!second.IsVisible && ((FrameworkElement)reopened.FindName("FinanceEntries")).IsVisible, "本次已登录再次进入平台直接展示功能并关闭启动窗");
            reopened.Close();
        }
        finally
        {
            if (access.IsVisible) access.Close();
            if (startup.IsVisible) startup.Close();
            FinanceSession.Logout();
            main.Close(); Application.Current.MainWindow = previousMain;
        }
        return log.ToString();
    }

    private static void Click(DependencyObject root, string text)
    {
        var button = Descendants(root).OfType<Button>().Single(b => Equals(b.Content, text) || System.Windows.Automation.AutomationProperties.GetName(b) == text);
        button.RaiseEvent(new RoutedEventArgs(Button.ClickEvent));
    }
    private static IEnumerable<DependencyObject> Descendants(DependencyObject root)
    {
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var child = VisualTreeHelper.GetChild(root, i);
            yield return child;
            foreach (var descendant in Descendants(child)) yield return descendant;
        }
    }
}
