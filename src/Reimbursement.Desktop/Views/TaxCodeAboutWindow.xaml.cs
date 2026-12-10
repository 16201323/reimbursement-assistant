using System.Diagnostics;
using System.Windows;
using System.Windows.Navigation;

namespace Reimbursement.Desktop.Views;

// “关于”弹窗：展示数据来源、当前版本、资源链接与免责声明。点击链接用默认浏览器打开。
public partial class TaxCodeAboutWindow : Wpf.Ui.Controls.FluentWindow
{
    public TaxCodeAboutWindow(string? version)
    {
        InitializeComponent();
        VersionLabel.Text = string.IsNullOrEmpty(version) ? "数据版本：加载中…" : $"数据版本：{version}";
    }

    // 超链接：用系统默认浏览器打开
    private void Link_Navigate(object sender, RequestNavigateEventArgs e)
    {
        try { Process.Start(new ProcessStartInfo(e.Uri.AbsoluteUri) { UseShellExecute = true }); }
        catch { /* 浏览器打开失败时静默忽略，用户可手动复制地址 */ }
        e.Handled = true;
    }

    private void Close_Click(object sender, RoutedEventArgs e) => Close();
}
