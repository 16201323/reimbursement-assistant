using System.Windows;
using System.Windows.Input;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 启动页与主界面保持同一深色主题，基类与主窗口一致使用 FluentWindow，标题栏显示程序统一名称
public partial class StartupWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly MainViewModel _model;
    public StartupWindow(MainViewModel model)
    {
        InitializeComponent(); _model=model; DataContext=model;
        CompanyChoice.SelectedItem=model.Company; YearChoice.SelectedItem=model.Year; MonthChoice.SelectedItem=model.Month;
        Closing+=(_,e)=> { if(model.IsBusy) { e.Cancel=true; ValidationLabel.Text="正在校验报销单，请等待结束后再关闭。"; } };
        // 密码框回车即登录；从主界面返回启动页时，若本次运行已登录财务则直接恢复入口可用状态
        FinPassword.KeyDown += (_, e) => { if (e.Key == Key.Enter) FinanceLogin_Click(this, new RoutedEventArgs()); };
        if (FinanceSession.IsLoggedIn) ApplyLoggedInState();
    }
    private void New_Click(object sender,RoutedEventArgs e)
    {
        if(_model.IsBusy)return;
        if(CompanyChoice.SelectedItem is not string company || YearChoice.SelectedItem is not int year || MonthChoice.SelectedItem is not int month) { ValidationLabel.Text="请选择公司、年份和月份。";return; }
        _model.NewTask();_model.Company=company;_model.Year=year;_model.Month=month;_model.LockTask();DialogResult=true;
    }
    private async void Choose_Click(object sender,RoutedEventArgs e)
    {
        if(_model.IsBusy)return;
        var picker=new Microsoft.Win32.OpenFileDialog {Title="选择已有报销单",Filter="Excel 报销单|*.xlsx",CheckFileExists=true};
        if(picker.ShowDialog(this)!=true)return;
        ContinueAction.IsEnabled=false;ContinueAction.Foreground=System.Windows.Media.Brushes.DimGray;FileLabel.Text=picker.FileName;ValidationLabel.Text="正在校验报销单结构、公司、年月、PDF附件及金额…";
        _model.NewTask();await _model.ReadHistoryAsync(picker.FileName);
        if(_model.HistoryValidated)
        {
            ValidationLabel.Text=$"校验通过\n{_model.Company}\n{_model.TaskMonthText} · 历史 {_model.HistoryCount} 张 · ¥{_model.HistoryAmount:N2}";
            ContinueAction.IsEnabled=true;ContinueAction.Foreground=System.Windows.Media.Brushes.White;
        }
        else { var reason=_model.Notice;_model.NewTask();ValidationLabel.Text="校验未通过："+reason; }
    }
    private void Continue_Click(object sender,RoutedEventArgs e)
    {if(!_model.IsBusy&&_model.HistoryValidated){_model.LockTask();DialogResult=true;}}

    // 启动页「关于与更新」按钮：与主窗口共用 UpdateWindow，已打开则激活，避免重复弹窗
    private UpdateWindow? _updateWindow;
    private void Update_Click(object sender,RoutedEventArgs e)
    {
        if(_updateWindow is { IsVisible:true }){_updateWindow.Activate();return;}
        _updateWindow=new(_model);AppDialog.Own(this,_updateWindow);_updateWindow.Show();
    }

    // ===== 财务专用 =====
    // 财务窗口单例：已打开则激活，避免重复弹窗；不设 Owner，使其可独立于启动页存活（关启动页不被连带关闭）。
    private Views.FinanceWindow? _financeWindow;
    private Views.BonusCalculatorWindow? _bonusWindow;
    private void ApplyLoggedInState()
    {
        FinLoginState.Text = "已登录：" + FinanceSession.Account;
        FinLoginState.Foreground = (System.Windows.Media.Brush)FindResource("TealBrush");
        FinanceEntries.IsEnabled = true; FinanceEntries.Opacity = 1.0;
    }
    private void FinanceLogin_Click(object sender, RoutedEventArgs e)
    {
        if (FinanceSession.Login(FinAccount.Text, FinPassword.Password)) ApplyLoggedInState();
        else
        {
            FinLoginState.Text = "账号或密码错误";
            FinLoginState.Foreground = (System.Windows.Media.Brush)FindResource("ErrorBrush");
        }
    }
    private void FinanceProcess_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_financeWindow is { IsVisible: true }) { _financeWindow.Activate(); return; }
        _financeWindow = new Views.FinanceWindow();
        FinanceSession.RegisterOpen(_financeWindow);
        _financeWindow.Closed += (_, _) => FinanceSession.UnregisterOpen(_financeWindow!);
        _financeWindow.Show();
    }
    private void BonusCalc_Click(object sender, RoutedEventArgs e)
    {
        if (!FinanceSession.IsLoggedIn) return;
        if (_bonusWindow is { IsVisible: true }) { _bonusWindow.Activate(); return; }
        _bonusWindow = new Views.BonusCalculatorWindow();
        FinanceSession.RegisterOpen(_bonusWindow);
        _bonusWindow.Closed += (_, _) => FinanceSession.UnregisterOpen(_bonusWindow!);
        _bonusWindow.Show();
    }
}
