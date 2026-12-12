using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Threading;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop;

public partial class MainWindow : Wpf.Ui.Controls.FluentWindow
{
    public MainViewModel Model { get; } = new(Environment.GetCommandLineArgs().Contains("--demo"));
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(1) };
    private bool? _compact;
    private GridLength _lastListWidth = new(1.8, GridUnitType.Star), _lastPreviewWidth = new(1, GridUnitType.Star);
    private bool _allowClose;
    private bool _correctionSwitchDialogOpen;
    private bool _exportDialogOpen;
    private Action? _afterExport;
    private DispatcherOperation? _pendingIssuesDialog;
    // 无票预览交互（滚轮缩放/左键拖动平移/适合窗口）状态字段，逻辑与有票预览 InvoicePreview 对齐
    private Point? _noInvPanStart;
    private double _noInvPanH, _noInvPanV;
    private bool _noInvFitMode = true, _noInvFitPending, _noInvApplyingFit;
    public MainWindow()
    {
        InitializeComponent(); DataContext = Model;
        ExportButton.IsEnabledChanged+=(_,_)=>ExportButton.Foreground=ExportButton.IsEnabled?System.Windows.Media.Brushes.White:System.Windows.Media.Brushes.DimGray;
        ExportButton.Foreground=ExportButton.IsEnabled?System.Windows.Media.Brushes.White:System.Windows.Media.Brushes.DimGray;
        Model.NewTaskConfirmationRequested += () =>
        {
            if (Views.AppDialog.Show(this, "新建任务将放弃当前未导出的任务。是否继续？\n原文件不会被删除。", "新建任务", MessageBoxButton.OKCancel, MessageBoxImage.Question) == MessageBoxResult.OK)
                Model.NewTask();
        };
        Model.RemoveConfirmationRequested += row =>
        {
            if(Views.AppDialog.Show(this,$"确定从本任务移除“{row.FileName}”？\n原始文件不会删除。","移除发票",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK)Model.RemoveInvoice(row);
        };
        Model.CorrectionSwitchBlocked += ShowCorrectionBlocked;
        Model.ImportRequested += ImportRequested;
        Model.AppendRequested += AppendRequested;
        Model.ExportRequested += ExportRequested;
        Model.ExportStarted += () => { _pendingIssuesDialog?.Abort();_pendingIssuesDialog=null;_errorsWindow?.Close(); };
        Model.ExportCompleted += (path, elapsed) => ShowExportResult(() =>
        { new Views.ExportCompletedWindow(path, elapsed, Model.LastExportSummary) { Owner = this }.ShowDialog(); ReactivateOwner(); });
        Model.ExportFailed += message => ShowExportResult(() => Views.AppDialog.Show(this, message, "报销单导出失败", MessageBoxButton.OK, MessageBoxImage.Error));
        // 降低打扰：异常窗口已打开时由其自身订阅集合变化静默刷新，不再重开/抢焦点；仅未打开时才弹出
        Model.IssuesChanged += () => { if(!IsVisible)return; if(_errorsWindow is {IsVisible:true})return; _pendingIssuesDialog?.Abort();_pendingIssuesDialog=Dispatcher.BeginInvoke(new Action(()=>{_pendingIssuesDialog=null;Errors_Click(this,new RoutedEventArgs());})); };
        // 无票预览：换图时自动适合窗口；用户手动缩放后退出适合模式
        Model.PropertyChanged += MainModel_PropertyChanged;

        _timer.Tick += (_, _) => Model.Tick();
        Closed += (_, _) => { _timer.Stop(); Model.Stop(); Model.PropertyChanged -= MainModel_PropertyChanged; };
        Closing += async (_,e) =>
        {
            if(_allowClose||Model.IsDemo)return;
            e.Cancel=true;
            if((Model.HasUnexportedContent||Model.IsBusy)&&Views.AppDialog.Show(this,"关闭将丢失进度，结束当前任务，是否继续？","关闭报销单批量代填助手",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
            await Model.ShutdownAsync();_allowClose=true;_=Dispatcher.BeginInvoke(new Action(Close));
        };
    }
    private void Window_Loaded(object sender, RoutedEventArgs e)
    {
        Width = Math.Min(1440, SystemParameters.WorkArea.Width - 40);
        Height = Math.Min(900, SystemParameters.WorkArea.Height - 40);
        _timer.Start(); Adapt();
        Dispatcher.BeginInvoke(new Action(FitNoInvoicePreview));   // 首次布局完成后尝试适合窗口（无票空态会被内部守卫跳过）
    }
    // 关闭子弹窗或通用对话框后，把主窗口从最小化恢复并置前激活，修复“关弹窗主窗口最小化”。
    private void ReactivateOwner(){ if(WindowState==WindowState.Minimized)WindowState=WindowState.Normal; Activate(); }
    private bool ConfirmLeave(string action)
    {
        if(!Model.CanNavigateAway){Views.AppDialog.Show(this,Model.NavigationHint,action);return false;}
        return !Model.HasUnexportedContent||Views.AppDialog.Show(this,$"{action}将放弃本次进度，是否继续？",action,MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)==MessageBoxResult.OK;
    }
    // 返回启动页：先隐藏主界面再显示启动页，两窗口互斥不同时出现；在启动页直接关闭则结束程序
    private async void Home_Click(object sender,RoutedEventArgs e)
    {
        if(!ConfirmLeave("返回启动页"))return;
        _errorsWindow?.Close();Model.NewTask();
        Hide();
        Services.ApplicationNavigation.ShowStartup();
    }
    private async void Restart_Click(object sender,RoutedEventArgs e)
    {
        if(!ConfirmLeave("重启"))return;
        try
        {
            var exe=Environment.ProcessPath??throw new InvalidOperationException("无法定位程序路径");
            var start=new System.Diagnostics.ProcessStartInfo(exe){UseShellExecute=false,WorkingDirectory=AppContext.BaseDirectory};
            start.ArgumentList.Add("--wait-for-process");start.ArgumentList.Add(Environment.ProcessId.ToString());
            if(Model.IsDemo)start.ArgumentList.Add("--demo");
            _=System.Diagnostics.Process.Start(start)??throw new InvalidOperationException("重启进程未能启动");
            IsEnabled=false;await Model.ShutdownAsync();_allowClose=true;Close();
        }
        catch(Exception ex){IsEnabled=true;Views.AppDialog.Show(this,"未能重启："+Services.UserMessage.From(ex),"重启失败");}
    }
    private void Window_SizeChanged(object sender, SizeChangedEventArgs e) => Adapt();
    private void Pane_Checked(object sender, RoutedEventArgs e) { if (IsLoaded) Adapt(true); }
    private void Adapt(bool force = false)
    {
        if (Workspace is null) return;
        var compact = ActualWidth < 1200;
        if (!force && _compact == compact) return;
        if (compact && _compact == false) { _lastListWidth = ListColumn.Width; _lastPreviewWidth = PreviewColumn.Width; }
        _compact = compact;
        PaneButtons.Visibility = compact ? Visibility.Visible : Visibility.Collapsed;
        PaneSplitter.Visibility = compact ? Visibility.Collapsed : Visibility.Visible;
        DividerColumn.Width = new(compact ? 0 : 16);
        if (compact)
        {
            var preview = PreviewTab.IsChecked == true;
            ListPanel.Visibility = preview ? Visibility.Collapsed : Visibility.Visible;
            PreviewPanel.Visibility = preview ? Visibility.Visible : Visibility.Collapsed;
            ListColumn.Width = new(1, GridUnitType.Star); PreviewColumn.Width = new(0);
            Grid.SetColumn(PreviewPanel, 0);
        }
        else
        {
            ListPanel.Visibility = PreviewPanel.Visibility = Visibility.Visible;
            Grid.SetColumn(PreviewPanel, 2); ListColumn.Width = _lastListWidth; PreviewColumn.Width = _lastPreviewWidth;
        }
    }
    private void Wide_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Normal; Width = Math.Min(1440, SystemParameters.WorkArea.Width - 40); Height = Math.Min(900, SystemParameters.WorkArea.Height - 40); }
    private void Narrow_Click(object sender, RoutedEventArgs e) { WindowState = WindowState.Normal; Width = 1000; Height = Math.Min(820, SystemParameters.WorkArea.Height - 40); }
    private async void ImportRequested(string? kind)
    {
        if(Model.IsBusy)return;
        var paths=Services.NativeImportDialog.Select(this,kind=="folder",images:Model.IsNoInvoice);
        if(paths.Length>0)await Model.ImportAsync(paths);
    }
    private void Files_DragOver(object sender,DragEventArgs e){e.Effects=!Model.IsBusy&&e.Data.GetDataPresent(DataFormats.FileDrop)?DragDropEffects.Copy:DragDropEffects.None;e.Handled=true;}
    private async void Files_Drop(object sender,DragEventArgs e){e.Handled=true;if(!Model.IsBusy&&e.Data.GetData(DataFormats.FileDrop) is string[] paths)await Model.ImportAsync(paths);}
    private async void AppendRequested()
    {
        if(Model.HasUnexportedContent&&Views.AppDialog.Show(this,"载入历史报销单将替换当前未导出任务。是否继续？","继续已有报销单",MessageBoxButton.OKCancel)!=MessageBoxResult.OK)return;
        var dialog=new Microsoft.Win32.OpenFileDialog{Filter="Excel 报销单|*.xlsx"};var ok=dialog.ShowDialog(this)==true;ReactivateOwner();if(ok)await Model.ReadHistoryAsync(dialog.FileName);
    }
    private void ConfirmNext(object sender,KeyEventArgs e)
    {
        if(e.Key!=Key.Enter || e.IsRepeat)return;
        e.Handled=true;
        Model.ConfirmAndAdvance();
        if(Model.SelectedNoInvoice!=null)NoInvoiceGrid.ScrollIntoView(Model.SelectedNoInvoice);
        AmountEditor.Focus();AmountEditor.SelectAll();
    }
    private void ShowCorrectionBlocked()
    {
        if (_correctionSwitchDialogOpen) return;
        _correctionSwitchDialogOpen = true;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            try
            {
                InvoiceGrid.SetCurrentValue(DataGrid.SelectedItemProperty, Model.SelectedInvoice);
                PurposeTabs.SetCurrentValue(TabControl.SelectedIndexProperty, Model.PurposeIndex);
                if (Model.IsCorrecting)
                    Views.AppDialog.Show(this, MainViewModel.CorrectionBlockedMessage, "请先完成纠正", MessageBoxButton.OK, MessageBoxImage.Information);
            }
            finally { _correctionSwitchDialogOpen = false; }
        }));
    }
    private void ShowExportResult(Action show)
    {
        if (_exportDialogOpen) _afterExport = show;
        else show();
    }
    internal void ExportWithProgress(string target, string mode)
    {
        if (!Model.CanExport || _exportDialogOpen) return;
        var dialog = new Views.ExportProgressWindow(Model, () => Model.ExportAsync(target, mode)) { Owner = this };
        _exportDialogOpen = true;
        try { dialog.ShowDialog(); }
        finally { _exportDialogOpen = false; }
        var result = _afterExport;
        _afterExport = null;
        result?.Invoke();
    }
    private void ExportRequested(string mode)
    {
        if(!Model.CanExport)return;
        if(Model.PartialHistoryWarning is string warning && Views.AppDialog.Show(this,warning+"\n仍按本次凭证导出吗？","单页追加",MessageBoxButton.OKCancel,MessageBoxImage.Warning,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        if(mode!="uninvoiced" && Model.EmptySideWarning.Length>0 && Views.AppDialog.Show(this,Model.EmptySideWarning+"\n是否确认无须填写并继续导出？","请检查报销内容",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        // 文件名样式：报销单_(已开票/未开票/全部)_年月；新建导出不加时间戳，追加模式仍加时间戳避免覆盖。
        var suffix=mode switch{"invoiced"=>"已开票","uninvoiced"=>"未开票",_=>"全部"};
        var baseName=$"报销单_{suffix}_{Model.Year:D4}{Model.Month:D2}";
        var fileName=Model.IsAppend?$"{baseName}_{DateTime.Now:yyyyMMddHHmm}.xlsx":$"{baseName}.xlsx";
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Excel 报销单|*.xlsx",FileName=fileName,OverwritePrompt=true};
        var ok=dialog.ShowDialog(this)==true;ReactivateOwner();
        if(ok)ExportWithProgress(dialog.FileName, mode);
    }
    private Window? _errorsWindow;
    private void Errors_Click(object sender, RoutedEventArgs e)
    {
        if(!Model.IsDemo)
        {
            // 已打开则仅激活（不重建）；否则创建新的异常详情窗口（带页签/等级筛选、搜索、分组、定位等）
            if(_errorsWindow is {IsVisible:true}){_errorsWindow.Activate();return;}
            _errorsWindow=new Views.IssuesWindow(Model,this){Owner=this};
            _errorsWindow.Show();return;
        }
        var rows = Model.Invoices.Where(i => !i.IsEligible).ToList();
        var window = new Window { Title = "异常详情 · 模拟数据", Width = 660, Height = 460, WindowStartupLocation = WindowStartupLocation.CenterOwner, FontFamily = FontFamily, FontSize = 14 };
        var stack = new StackPanel { Margin = new(24) };
        stack.Children.Add(new TextBlock { Text = $"{rows.Count} 张演示异常票，不阻塞其他正常票", FontSize = 20, Margin = new(0, 0, 0, 16) });
        foreach (var row in rows)
        {
            stack.Children.Add(new TextBlock { Text = $"{row.FileName} · {row.Status}", FontWeight = FontWeights.SemiBold, Margin = new(0, 14, 0, 6) });
            stack.Children.Add(new TextBlock { Text = row.Explanation, TextWrapping = TextWrapping.Wrap });
            var actions = new WrapPanel();
            foreach (var label in new[] { "打开文件", "打开所在文件夹", "来源压缩包" })
                actions.Children.Add(new Wpf.Ui.Controls.Button { Content = label, Margin = new(0, 8, 8, 0), Command = Model.ExplainCommand, CommandParameter = label });
            stack.Children.Add(actions);
        }
        window.Content = new ScrollViewer { Content = stack, VerticalScrollBarVisibility = ScrollBarVisibility.Auto }; Views.AppDialog.Own(this, window); window.Show();
    }
    private void InvoiceGrid_KeyDown(object sender, KeyEventArgs e)
    {
        // 不覆盖有焦点的复选框：由其默认 Space 行为切换，避免翻转两次。
        if (e.Key == Key.Space && e.OriginalSource is not CheckBox && Keyboard.FocusedElement is not CheckBox && Model.SelectedInvoice is { } row)
        { row.IsIncluded = !row.IsIncluded; e.Handled = true; }
    }
    private void Window_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.F6)
        {
            if (_compact == true) { PreviewTab.IsChecked = !PreviewTab.IsChecked; ListTab.IsChecked = !PreviewTab.IsChecked; Adapt(true); }
            if (InvoiceGrid.IsKeyboardFocusWithin) PreviewPanel.MoveFocus(new TraversalRequest(FocusNavigationDirection.First)); else InvoiceGrid.Focus();
            e.Handled = true;
        }
        else if (Keyboard.Modifiers == ModifierKeys.Control && PreviewPanel.IsKeyboardFocusWithin)
        {
            if (e.Key is Key.Add or Key.OemPlus) { Model.Zoom += .1; e.Handled = true; }
            if (e.Key is Key.Subtract or Key.OemMinus) { Model.Zoom -= .1; e.Handled = true; }
        }
    }

    // —— 无票截图预览交互：与有票预览 InvoicePreview 一致（滚轮缩放、左键拖动平移、适合窗口）——
    private void MainModel_PropertyChanged(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        // 用户手动改 Zoom（滚轮/＋－按钮）→ 退出适合模式；PreviewImage 变化（换图）→ 重新适合
        if (e.PropertyName == nameof(MainViewModel.Zoom) && !_noInvApplyingFit) _noInvFitMode = false;
        if (e.PropertyName == nameof(MainViewModel.PreviewImage))
        { _noInvFitMode = true; Dispatcher.BeginInvoke(new Action(FitNoInvoicePreview)); }
    }
    private void NoInvoicePreview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (Model.HasNoInvoiceSelected) { _noInvFitMode = false; Model.Zoom += e.Delta > 0 ? .08 : -.08; e.Handled = true; }
    }
    private void NoInvoicePreview_PanStart(object sender, MouseButtonEventArgs e)
    {
        if (Model.HasNoInvoiceSelected != true) return;
        _noInvPanStart = e.GetPosition(NoInvoicePreviewScroll);
        _noInvPanH = NoInvoicePreviewScroll.HorizontalOffset; _noInvPanV = NoInvoicePreviewScroll.VerticalOffset;
        NoInvoicePreviewScroll.CaptureMouse(); NoInvoicePreviewScroll.Cursor = Cursors.Hand;
    }
    private void NoInvoicePreview_PanMove(object sender, MouseEventArgs e)
    {
        if (_noInvPanStart is not { } start || e.LeftButton != MouseButtonState.Pressed) return;
        var p = e.GetPosition(NoInvoicePreviewScroll);
        NoInvoicePreviewScroll.ScrollToHorizontalOffset(_noInvPanH - (p.X - start.X));
        NoInvoicePreviewScroll.ScrollToVerticalOffset(_noInvPanV - (p.Y - start.Y));
    }
    private void NoInvoicePreview_PanEnd(object sender, MouseButtonEventArgs e)
    { _noInvPanStart = null; NoInvoicePreviewScroll.ReleaseMouseCapture(); NoInvoicePreviewScroll.Cursor = Cursors.Arrow; }
    private void NoInvoicePreview_ViewportSizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!_noInvFitMode || _noInvFitPending) return;
        _noInvFitPending = true;
        Dispatcher.BeginInvoke(new Action(() => { _noInvFitPending = false; FitNoInvoicePreview(); }));
    }
    private void NoInvoicePreview_FitClick(object sender, RoutedEventArgs e)
    { _noInvFitMode = true; FitNoInvoicePreview(); NoInvoicePreviewScroll.ScrollToHome(); }
    private void FitNoInvoicePreview()
    {
        // 守卫：仅无票页签有选中行时操作；视口过小（未布局/折叠态）跳过，避免负缩放或除零
        if (!Model.HasNoInvoiceSelected || NoInvoicePreviewScroll.ViewportWidth <= 50 || NoInvoicePreviewScroll.ViewportHeight <= 50) return;
        var bitmap = Model.PreviewImage as System.Windows.Media.Imaging.BitmapSource;
        _noInvApplyingFit = true;
        Model.Zoom = Math.Min(
            (NoInvoicePreviewScroll.ViewportWidth - 34) / (bitmap?.Width ?? 640),
            (NoInvoicePreviewScroll.ViewportHeight - 34) / (bitmap?.Height ?? 400));
        _noInvApplyingFit = false;
    }
}
