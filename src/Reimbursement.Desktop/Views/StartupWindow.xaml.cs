using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 启动页与主界面保持同一深色主题，基类与主窗口一致使用 FluentWindow，标题栏显示程序统一名称
public partial class StartupWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly MainViewModel _model;
    // 启动页独占的更新状态驱动计时器：仅在启动页可见期间推进 Model.Tick（演示模式下驱动更新状态机），
    // 关闭启动页即停止；真实模式下 CheckRealAsync 自完成，不依赖 Tick。与主窗口计时器互斥（两窗口不同时可见）。
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    public StartupWindow(MainViewModel model)
    {
        InitializeComponent(); _model=model; DataContext=model;
        CompanyChoice.SelectedItem=model.Company; YearChoice.SelectedItem=model.Year; MonthChoice.SelectedItem=model.Month;
        Closing+=(_,e)=> { if(model.IsBusy) { e.Cancel=true; ValidationLabel.Text="正在校验报销单，请等待结束后再关闭。"; } };
        // 启动页加载时后台检查更新：发现新版由横幅提示（Update.ShowBanner），不阻塞用户选择报销单；
        // 同时启动计时器推进状态（主窗口尚未加载、其计时器未运行）。
        Loaded += (_, _) => { _model.Update.Check("发现新版", false); _timer.Start(); };
        Closed += (_, _) => { _timer.Stop(); _updateWindow?.Close(); };
        _timer.Tick += (_, _) => _model.Tick();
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
    // 横幅「立即更新」：先启动下载，再打开更新窗口展示进度（与原主窗口行为一致）
    private void BeginUpdate_Click(object sender,RoutedEventArgs e) { _model.Update.BeginDownload(); Update_Click(sender,e); }

    private void FinanceAccess_Click(object sender, RoutedEventArgs e) { if (!_model.IsBusy) FinanceAccessWindow.Open(this); }
}
