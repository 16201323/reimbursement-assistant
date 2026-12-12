using System.Runtime.InteropServices;
using System.Windows;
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
        MaxHeight = Math.Max(MinHeight, SystemParameters.WorkArea.Height);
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
        if(CompanyChoice.SelectedItem is not string company || YearChoice.SelectedItem is not int year || MonthChoice.SelectedItem is not int month) { NewTaskHint.Text="请选择公司、年份和月份。";return; }
        _model.NewTask();_model.Company=company;_model.Year=year;_model.Month=month;_model.LockTask();DialogResult=true;
    }
    private async void Choose_Click(object sender,RoutedEventArgs e)
    {
        if(_model.IsBusy)return;
        var picker=new Microsoft.Win32.OpenFileDialog {Title="选择已有报销单",Filter="Excel 报销单|*.xlsx",CheckFileExists=true};
        if(picker.ShowDialog(this)==true) await ValidateHistoryAsync(picker.FileName);
    }

    internal async Task ValidateHistoryAsync(string path)
    {
        if (_model.IsBusy) return;
        ContinueAction.IsEnabled = false;
        FileLabel.Text = System.IO.Path.GetFileName(path);
        FileLabel.ToolTip = path;
        EmptyFilePicker.Visibility = Visibility.Collapsed;
        SelectedFilePicker.Visibility = Visibility.Visible;
        HistoryError.Visibility = Visibility.Collapsed;
        FailureDetails.Clear();
        CopyFailureAction.Content = "复制错误信息";
        ValidationStatus.Visibility = Visibility.Visible;
        ValidationLabel.Text = "正在校验报销单结构、公司、年月、附件及金额…";

        _model.NewTask();
        await _model.ReadHistoryAsync(path);
        if (_model.HistoryValidated)
        {
            var summary = _model.HistorySummary;
            var hasBilled = summary?.Partial != true || _model.HistoryCount > 0;
            var hasUnbilled = summary?.Partial != true || _model.NoInvoicePayments.Count > 0 ||
                summary.Context?.Mode == "uninvoiced";
            var billed = hasBilled ? $"PDF {_model.HistoryCount} 张 · ¥{_model.HistoryAmount:N2}" : "—";
            var unbilled = hasUnbilled ? $"截图 {_model.NoInvoicePayments.Count} 张 · ¥{_model.IncludedNoInvoiceAmount:N2}" : "—";
            var total = summary is { Partial: false, TotalPayable: decimal amount } ? $"¥{amount:N2}" : "—";
            ValidationLabel.Text = $"校验通过\n{_model.Company} · {_model.TaskMonthText}\n已开票    {billed}\n未开票    {unbilled}\n总应付    {total}";
            ContinueAction.IsEnabled = true;
            return;
        }

        var reason = _model.Notice;
        _model.NewTask();
        ValidationStatus.Visibility = Visibility.Collapsed;
        FailureDetails.Text = string.IsNullOrWhiteSpace(reason) ? "未能读取报销单，请重新选择文件。" : reason;
        FailureDetails.ScrollToHome();
        HistoryError.Visibility = Visibility.Visible;
        await Dispatcher.InvokeAsync(() => HistoryError.BringIntoView(), DispatcherPriority.Loaded);
    }

    private void CopyFailure_Click(object sender, RoutedEventArgs e)
    {
        try
        {
            Clipboard.SetText(FailureDetails.Text);
            CopyFailureAction.Content = "已复制";
        }
        catch (ExternalException)
        {
            AppDialog.Show(this, "请选中详情中的文字，按 Ctrl+C 复制。", "暂时无法复制");
        }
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
