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
        Model.CorrectionSwitchBlocked += () =>
        {
            if (_correctionSwitchDialogOpen) return;
            _correctionSwitchDialogOpen = true;
            try { Views.AppDialog.Show(this, "请先保存当前纠正，或点击“取消纠正”，再切换发票预览。", "请先完成纠正", MessageBoxButton.OK, MessageBoxImage.Information); }
            finally { _correctionSwitchDialogOpen = false; Dispatcher.BeginInvoke(new Action(() => InvoiceGrid.SelectedItem = Model.SelectedInvoice)); }
        };
        Model.ImportRequested += ImportRequested;
        Model.AppendRequested += AppendRequested;
        Model.ExportRequested += ExportRequested;
        Model.ExportStarted += () => { _pendingIssuesDialog?.Abort();_pendingIssuesDialog=null;_errorsWindow?.Close(); };
        Model.ExportCompleted += (path,elapsed)=>{ new Views.ExportCompletedWindow(path,elapsed){Owner=this}.ShowDialog(); ReactivateOwner(); };
        Model.ExportFailed += message => Views.AppDialog.Show(this,message,"报销单导出失败",MessageBoxButton.OK,MessageBoxImage.Error);
        Model.IssuesChanged += () => { if(!IsVisible)return;_pendingIssuesDialog?.Abort();_pendingIssuesDialog=Dispatcher.BeginInvoke(new Action(()=>{_pendingIssuesDialog=null;Errors_Click(this,new RoutedEventArgs());})); };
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
    private async void ExportRequested(string mode)
    {
        if(!Model.CanExport)return;
        if(Model.EmptySideWarning.Length>0 && Views.AppDialog.Show(this,Model.EmptySideWarning+"\n是否确认无须填写并继续导出？","请检查报销内容",MessageBoxButton.OKCancel,MessageBoxImage.Question,MessageBoxResult.Cancel)!=MessageBoxResult.OK)return;
        // 按导出模式加后缀区分文件名；新建导出不加时间戳（与现有规则一致），追加模式仍加时间戳避免覆盖。
        var suffix=mode switch{"invoiced"=>"-已开票报销单","uninvoiced"=>"-未开票报销单",_=>"-报销单"};
        var baseName=$"报销单_{Model.Year:D4}{Model.Month:D2}{suffix}";
        var fileName=Model.IsAppend?$"{baseName}_{DateTime.Now:yyyyMMddHHmm}.xlsx":$"{baseName}.xlsx";
        var dialog=new Microsoft.Win32.SaveFileDialog{Filter="Excel 报销单|*.xlsx",FileName=fileName,OverwritePrompt=true};
        var ok=dialog.ShowDialog(this)==true;ReactivateOwner();
        if(ok)await Model.ExportAsync(dialog.FileName,mode);
    }
    private Window? _errorsWindow;
    private void Errors_Click(object sender, RoutedEventArgs e)
    {
        if(!Model.IsDemo)
        {
            if(_errorsWindow is {IsVisible:true}){_errorsWindow.Activate();return;}
            _errorsWindow=new Window{Title="读取与识别异常",Width=720,Height=440,WindowStartupLocation=WindowStartupLocation.CenterOwner}; Views.AppDialog.Own(this,_errorsWindow);
            Views.DialogTheme.Apply(_errorsWindow);
            var root=new DockPanel{Margin=new Thickness(20)};var list=new ListBox{ItemsSource=Model.Issues,Background=(System.Windows.Media.Brush)FindResource("SurfaceBrush"),Foreground=(System.Windows.Media.Brush)FindResource("InkBrush")};
            if(Model.Issues.Count==0)list.ItemsSource=new[]{new ImportProblem("暂无读取与识别错误","重复或非本月发票可在列表中点击查看原因。",null)};
            // 按 Severity 着色：Warning（被拦截图等）=黄色系，Error（识别失败/文件异常）=红色系
            var itemStyle=new Style(typeof(TextBlock));
            var warnTrigger=new System.Windows.DataTrigger{Binding=new System.Windows.Data.Binding(nameof(ImportProblem.Severity)),Value=ProblemSeverity.Warning};
            warnTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty,new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xED,0xC3,0x89))));
            var errTrigger=new System.Windows.DataTrigger{Binding=new System.Windows.Data.Binding(nameof(ImportProblem.Severity)),Value=ProblemSeverity.Error};
            errTrigger.Setters.Add(new Setter(TextBlock.ForegroundProperty,new System.Windows.Media.SolidColorBrush(System.Windows.Media.Color.FromRgb(0xFF,0x7A,0x7A))));
            itemStyle.Triggers.Add(warnTrigger);itemStyle.Triggers.Add(errTrigger);
            var template=new DataTemplate(typeof(ImportProblem));var panel=new FrameworkElementFactory(typeof(StackPanel));
            foreach(var property in new[]{nameof(ImportProblem.Origin),nameof(ImportProblem.Message),nameof(ImportProblem.Path)})
            {
                var text=new FrameworkElementFactory(typeof(TextBlock));text.SetBinding(TextBlock.TextProperty,new System.Windows.Data.Binding(property));text.SetValue(TextBlock.TextWrappingProperty,TextWrapping.Wrap);text.SetValue(TextBlock.MarginProperty,new Thickness(0,3,0,3));text.SetValue(FrameworkElement.StyleProperty,itemStyle);panel.AppendChild(text);
            }
            template.VisualTree=panel;list.ItemTemplate=template;
            var actions=new WrapPanel();DockPanel.SetDock(actions,Dock.Bottom);
            foreach(var folder in new[]{false,true}){var button=new Wpf.Ui.Controls.Button{Content=folder?"打开所在文件夹":"打开文件",Margin=new Thickness(0,12,10,0)};button.Click+=(_,_)=>{try{Services.LocalFiles.Open((list.SelectedItem as ImportProblem)?.Path,folder);}catch(Exception ex){Views.AppDialog.Show(_errorsWindow,Services.UserMessage.From(ex));}};actions.Children.Add(button);}
            root.Children.Add(actions);root.Children.Add(list);_errorsWindow.Content=root;_errorsWindow.Show();return;
        }
        var rows = Model.Invoices.Where(i => !i.IsEligible && !i.IsHistorical).ToList();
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
