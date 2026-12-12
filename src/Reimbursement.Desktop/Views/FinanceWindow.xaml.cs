using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using Reimbursement.Desktop.Services;
using Reimbursement.Desktop.ViewModels;

namespace Reimbursement.Desktop.Views;

// 财务专用主窗口：左报销单列表 / 右发票明细；挂接 VM 的预览与打印事件到对应弹窗。
public partial class FinanceWindow : Wpf.Ui.Controls.FluentWindow
{
    private readonly FinanceViewModel _vm;
    private bool _closeWhenIdle;
    private bool _returnToPlatform;

    public FinanceWindow()
    {
        InitializeComponent();
        _vm = new FinanceViewModel(this);
        DataContext = _vm;
        _vm.ShotPreviewRequested += PreviewShot;
        _vm.PreviewRequested += OnPreviewRequested;
        _vm.PrintDialogRequested += OnPrintDialogRequested;
        _vm.InvoicePrintRequested += OnInvoicePrintRequested;
        _vm.WarningRequested += message => AppDialog.Show(this, message, "报销单文件被占用");
        Loaded += (_, _) => FinanceSession.RegisterOpen(this);
        Closing += RequestClose;
        _vm.PropertyChanged += CompletePendingClose;
        Closed += async (_, _) =>
        {
            _vm.PropertyChanged -= CompletePendingClose;
            FinanceSession.UnregisterOpen(this);
            await _vm.ShutdownAsync();
        };
    }

    private void RequestClose(object? sender, System.ComponentModel.CancelEventArgs e)
    {
        if (_vm.IsBusy)
        {
            _closeWhenIdle = true;
            e.Cancel = true;
            _vm.CancelCommand.Execute(null);
            return;
        }
        _closeWhenIdle = false;
        if (_returnToPlatform) FinanceAccessWindow.Open();
    }

    private void CompletePendingClose(object? sender, System.ComponentModel.PropertyChangedEventArgs e)
    {
        if (e.PropertyName != nameof(FinanceViewModel.IsBusy) || !_closeWhenIdle || _vm.IsBusy) return;
        Dispatcher.BeginInvoke(new Action(() =>
        {
            if (_closeWhenIdle && !_vm.IsBusy) Close();
        }));
    }

    private void PreviewShot(FinanceShotRow row)
    {
        if(!row.CanPreview)return;
        try
        {
            var data=System.IO.File.ReadAllBytes(row.ImagePath!);
            if(Invoices.Hash(data)!=row.Sha256.ToUpperInvariant())throw new System.IO.InvalidDataException("截图缓存已变化，请重新导入");
            using var stream=new System.IO.MemoryStream(data);
            var bitmap=System.Windows.Media.Imaging.BitmapFrame.Create(stream,System.Windows.Media.Imaging.BitmapCreateOptions.None,System.Windows.Media.Imaging.BitmapCacheOption.OnLoad);
            var zoom=new ScaleTransform(1,1);
            var image=new Image{Source=bitmap,Stretch=Stretch.Uniform,Width=640,LayoutTransform=zoom};
            var scroll=new ScrollViewer{Content=image,HorizontalScrollBarVisibility=ScrollBarVisibility.Auto,VerticalScrollBarVisibility=ScrollBarVisibility.Auto};
            scroll.PreviewMouseWheel+=(_,e)=>{zoom.ScaleX=zoom.ScaleY=Math.Clamp(zoom.ScaleX*(e.Delta>0?1.2:1/1.2),.25,8);e.Handled=true;};
            Point start=default;double left=0,top=0;
            image.MouseLeftButtonDown+=(_,e)=>{start=e.GetPosition(scroll);left=scroll.HorizontalOffset;top=scroll.VerticalOffset;image.CaptureMouse();};
            image.MouseMove+=(_,e)=>{if(image.IsMouseCaptured){var delta=start-e.GetPosition(scroll);scroll.ScrollToHorizontalOffset(left+delta.X);scroll.ScrollToVerticalOffset(top+delta.Y);}};
            image.MouseLeftButtonUp+=(_,_)=>image.ReleaseMouseCapture();
            var open=new Button{Content="打开原图",Margin=new(6)};
            open.Click+=(_,_)=>{try{LocalFiles.Open(row.ImagePath,false);}catch(Exception ex){AppDialog.Show(this,UserMessage.From(ex));}};
            var body=new DockPanel();DockPanel.SetDock(open,Dock.Top);body.Children.Add(open);body.Children.Add(scroll);
            new Window{Owner=this,Title=$"付款截图 · {row.Date} · {row.AmountText} 元 · 滚轮缩放，按住拖动",Width=720,Height=760,
                WindowStartupLocation=WindowStartupLocation.CenterOwner,Content=body}.Show();
        }
        catch(Exception ex){AppDialog.Show(this,UserMessage.From(ex));}
    }

    private async void OnInvoicePrintRequested(FinanceInvoiceRow row)
    {
        if (row.PdfPath == null) return;
        try
        {
            var hash = Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.IO.File.ReadAllBytes(row.PdfPath)));
            if (string.IsNullOrEmpty(row.PdfSha256) || hash != row.PdfSha256) throw new System.IO.InvalidDataException("PDF 缓存校验失败，请重新导入报销单。");
            var dialog = new PrintDialogWindow($"打印单张发票 PDF\n发票：{row.Number}\n仅提交此张发票的全部页面。", presetRange: PrintRange.All) { Owner = this };
            if (dialog.ShowDialog() == true) await _vm.RunPrintAsync([row.PdfPath], [],dialog.SelectedPrinter, dialog.Options);
        }
        catch (Exception ex) { AppDialog.Show(this, Services.UserMessage.From(ex)); }
    }

    private void OnPreviewRequested(FinanceInvoiceRow? row)
    {
        if (row is not { CanPreview: true }) return;
        var preview = new PdfPreviewWindow(row) { Owner = this };
        preview.Show();
    }

    private async void OnPrintDialogRequested(List<FinanceReimbursementRow> rows, PrintRange range)
    {
        var groups = rows.Select(r => (r.ExtractedPdfs ?? []).Where(f => PrintService.Includes(range, f)).ToList())
            .Where(g => g.Count > 0).ToList();
        var all = groups.SelectMany(g => g).ToList();
        if (all.Count == 0) return;
        var pdfs = all.Where(f => f.Kind != FinanceFileKinds.Shot).Select(f => f.Path).ToList();
        var shots = all.Where(f => f.Kind == FinanceFileKinds.Shot).Select(f => f.Path).ToList();
        var invoiceCount = all.Count(f => f.Kind == FinanceFileKinds.Invoice);
        var substituteCount = all.Count(f => f.Kind == FinanceFileKinds.Substitute);
        var summary = $"共 {groups.Count} 份报销单，待打印发票 {invoiceCount} 张、替票 {substituteCount} 张、截图 {shots.Count} 张。";
        try
        {
            var dialog = new PrintDialogWindow(summary, hasShots: shots.Count > 0, presetRange: range) { Owner = this };
            if (dialog.ShowDialog() == true)
                await _vm.RunPrintAsync(pdfs, shots, dialog.SelectedPrinter, dialog.Options, groups);
        }
        catch (Exception ex) { AppDialog.Show(this, Services.UserMessage.From(ex)); }
    }

    // UI 优化：行展开可切换——点击行展开，再点同一行收起；点新行展开它并收起其他
    private FinanceReimbursementRow? _selectedBeforeClick;

    private void ReimbursementGrid_PreviewMouseLeftButtonDown(object sender, MouseButtonEventArgs e)
    {
        // 记录按下前的选中行，Up 时对比以判断本次点击是否改变了选中
        _selectedBeforeClick = ReimbursementGrid.SelectedItem as FinanceReimbursementRow;
    }

    private void ReimbursementGrid_PreviewMouseLeftButtonUp(object sender, MouseButtonEventArgs e)
    {
        var row = FindVisualParent<DataGridRow>(e.OriginalSource as DependencyObject);
        if (row?.Item is not FinanceReimbursementRow data) return;
        if (IsInInteractiveControl(e.OriginalSource as DependencyObject)) return;   // 点复选框/按钮不触发展开切换
        if (data == _selectedBeforeClick)
            data.IsDetailsExpanded = !data.IsDetailsExpanded;   // 再次点击已选中行 → 切换展开/收起
        else
            _vm.SelectedReimbursement = data;
    }

    private void ReimbursementGrid_PreviewKeyDown(object sender, KeyEventArgs e)
    {
        if (e.Key != Key.Enter || IsInInteractiveControl(e.OriginalSource as DependencyObject) ||
            ReimbursementGrid.SelectedItem is not FinanceReimbursementRow row) return;
        row.IsDetailsExpanded = !row.IsDetailsExpanded;
        e.Handled = true;
    }

    private void DetailGrid_SizeChanged(object sender, SizeChangedEventArgs e)
    {
        if (!e.WidthChanged || sender is not DataGrid grid) return;
        var actions = grid.Columns.LastOrDefault(c => Equals(c.Header, "操作"));
        if (actions == null) return;
        var minimum = grid.Columns.Sum(c => c.Width.IsAbsolute ? c.Width.Value : c.MinWidth);
        bool compact = e.NewSize.Width < minimum + SystemParameters.VerticalScrollBarWidth;
        int displayIndex = compact ? 0 : grid.Columns.Count - 1;
        if (actions.DisplayIndex != displayIndex)
        {
            grid.FrozenColumnCount = 0;
            actions.DisplayIndex = displayIndex;
        }
        grid.FrozenColumnCount = compact ? 1 : 0;
    }

    // 判断点击源是否位于交互控件内（复选框/按钮/下拉/文本框），避免误触发行展开切换
    private static bool IsInInteractiveControl(DependencyObject? d)
    {
        while (d != null)
        {
            if (d is CheckBox || d is ButtonBase || d is ComboBox || d is TextBox) return true;
            d = VisualTreeHelper.GetParent(d);
        }
        return false;
    }

    // 沿可视树向上查找指定类型的祖先
    private static T? FindVisualParent<T>(DependencyObject? d) where T : DependencyObject
    {
        while (d != null)
        {
            if (d is T t) return t;
            d = VisualTreeHelper.GetParent(d);
        }
        return null;
    }

    private void Back_Click(object sender, RoutedEventArgs e)
    {
        _returnToPlatform = true;
        Close();
    }
}
