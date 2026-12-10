using System.Windows;
using Reimbursement.Desktop.ViewModels;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Views;

public partial class FinanceAccessWindow : Wpf.Ui.Controls.FluentWindow
{
    private static FinanceAccessWindow? _access;
    private static FinanceWindow? _finance;
    private static BonusCalculatorWindow? _bonus;
    private static LaborTaxWindow? _labor;
    private static WaterFundWindow? _water;
    private static TaxCodeWindow? _taxCode;

    public FinanceAccessWindow()
    {
        Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.None, false);
        InitializeComponent();
        Loaded += (_, _) => RestoreTheme();
        Activated += (_, _) => RestoreTheme();
        ApplySession();
        Loaded += (_, _) => FinanceSession.RegisterOpen(this);
        Closed += (_, _) => FinanceSession.UnregisterOpen(this);
        FinPassword.KeyDown += (_, e) => { if (e.Key == System.Windows.Input.Key.Enter) Login_Click(this, new()); };
        Loaded += (_, _) => { if (!FinanceSession.IsLoggedIn) FinPassword.Focus(); };
    }

    private void RestoreTheme()
    {
        if (Wpf.Ui.Appearance.ApplicationThemeManager.GetAppTheme() != Wpf.Ui.Appearance.ApplicationTheme.Dark)
            Wpf.Ui.Appearance.ApplicationThemeManager.Apply(Wpf.Ui.Appearance.ApplicationTheme.Dark, Wpf.Ui.Controls.WindowBackdropType.None, false);
        Background = (System.Windows.Media.Brush)FindResource("CanvasBrush");
        Foreground = (System.Windows.Media.Brush)FindResource("InkBrush");
    }

    public static void Open(Window? owner = null)
    {
        if (_access is { IsVisible: true })
        {
            // 财务面板已打开：无论是否登录，都关闭作为所有者的启动页（打开账号密码输入框时启动页即应关闭）
            if (owner is StartupWindow startup) startup.Close();
            if (_access.WindowState == WindowState.Minimized) _access.WindowState = WindowState.Normal;
            _access.RestoreTheme(); _access.Activate(); return;
        }
        var access = new FinanceAccessWindow { Owner = owner };
        _access = access;
        access.Closed += (_, _) => { if (ReferenceEquals(_access, access)) _access = null; };
        access.Show();
        // 打开财务登录面板即关闭启动页：先同步登记保活，否则关启动页时会被 ApplicationNavigation 判定为“放弃”而退出进程
        // （RegisterOpen 与 Loaded 中的登记会重复添加弱引用，关闭时 UnregisterOpen 会全部移除，无副作用）
        FinanceSession.RegisterOpen(access);
        if (owner is StartupWindow startupOwner) { access.Owner = null; startupOwner.Close(); }
        if (FinanceSession.IsLoggedIn) access.EnterPlatform();
    }

    private void ApplySession()
    {
        Width = FinanceSession.IsLoggedIn ? 900 : 760;
        Height = FinanceSession.IsLoggedIn ? 800 : 490;
        if (IsVisible)
        {
            Top = Math.Clamp(Top, SystemParameters.WorkArea.Top, Math.Max(SystemParameters.WorkArea.Top, SystemParameters.WorkArea.Bottom - Height));
            Left = Math.Clamp(Left, SystemParameters.WorkArea.Left, Math.Max(SystemParameters.WorkArea.Left, SystemParameters.WorkArea.Right - Width));
        }
        LoginPanel.Visibility = FinanceSession.IsLoggedIn ? Visibility.Collapsed : Visibility.Visible;
        FinanceEntries.Visibility = FinanceSession.IsLoggedIn ? Visibility.Visible : Visibility.Collapsed;
        FinanceEntries.IsEnabled = FinanceSession.IsLoggedIn;
        LoginState.Text = FinanceSession.IsLoggedIn ? "已登录：" + FinanceSession.Account : "登录仅在本次运行期间有效";
    }

    private void Login_Click(object sender, RoutedEventArgs e)
    {
        if (FinanceSession.Login(FinAccount.Text, FinPassword.Password))
        {
            FinPassword.Clear(); LoginState.Foreground = (System.Windows.Media.Brush)FindResource("SecondaryBrush"); ApplySession(); EnterPlatform();
        }
        else { LoginState.Text = "账号或密码错误，请重新输入"; LoginState.Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush"); }
    }

    private void EnterPlatform()
    {
        var startup = Owner as StartupWindow;
        Owner = null;
        Title = "财务平台";
        if (startup != null) startup.Close();
        Activate();
    }

    private void ReturnStartup_Click(object sender, RoutedEventArgs e)
    {
        Close();
        ApplicationNavigation.ShowStartup();
    }

    private void Process_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_finance == null) { _finance = new(); _finance.Closed += (_, _) => _finance = null; }
        if (_finance.WindowState == WindowState.Minimized) _finance.WindowState = WindowState.Normal;
        _finance.Show(); _finance.Activate();
    }

    private void Bonus_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_bonus == null) { _bonus = new(); _bonus.Closed += (_, _) => _bonus = null; }
        if (_bonus.WindowState == WindowState.Minimized) _bonus.WindowState = WindowState.Normal;
        _bonus.Show(); _bonus.Activate();
    }

    private void Labor_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_labor == null) { _labor = new(); _labor.Closed += (_, _) => _labor = null; }
        if (_labor.WindowState == WindowState.Minimized) _labor.WindowState = WindowState.Normal;
        _labor.Show(); _labor.Activate();
    }
    private void Water_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_water == null) { _water = new(); _water.Closed += (_, _) => _water = null; }
        if (_water.WindowState == WindowState.Minimized) _water.WindowState = WindowState.Normal;
        _water.Show(); _water.Activate();
    }

    // 商品税收分类编码查询：单例子窗口，复用现有打开/激活模式
    private void TaxCode_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_taxCode == null) { _taxCode = new(); _taxCode.Closed += (_, _) => _taxCode = null; }
        if (_taxCode.WindowState == WindowState.Minimized) _taxCode.WindowState = WindowState.Normal;
        _taxCode.Show(); _taxCode.Activate();
    }
}
