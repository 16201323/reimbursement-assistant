using System.IO;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Views;

// 只读 PDF 预览控件：给定 PdfPath（+可选 PageCount），通过 Worker 的 preview 模式渲染页面为图片。
// 复用 PreviewImageCache 避免同一页重复渲染；不包含主窗口 InvoicePreview 的「手动纠正」编辑区，
// 专供财务明细弹窗查看原件使用。
public partial class PdfPreviewControl : UserControl
{
    private readonly WorkerClient _worker = new();
    private readonly string _taskDir = LocalFiles.NewTaskDirectory();
    private readonly PreviewImageCache _cache = new();
    private CancellationTokenSource? _renderCts;
    private int _page = 1;
    private double _zoom = 1.0;
    private Point? _dragPoint;
    private double _horizontal, _vertical;
    private bool _fitMode = true, _fitPending;

    public static readonly DependencyProperty PdfPathProperty =
        DependencyProperty.Register(nameof(PdfPath), typeof(string), typeof(PdfPreviewControl),
            new PropertyMetadata(null, static (d, _) => ((PdfPreviewControl)d).OnPdfChanged()));
    public string? PdfPath { get => (string?)GetValue(PdfPathProperty); set => SetValue(PdfPathProperty, value); }

    public static readonly DependencyProperty PageCountProperty =
        DependencyProperty.Register(nameof(PageCount), typeof(int), typeof(PdfPreviewControl), new PropertyMetadata(1));
    public int PageCount { get => (int)GetValue(PageCountProperty); set => SetValue(PageCountProperty, value); }

    public PdfPreviewControl()
    {
        InitializeComponent();
        Unloaded += (_, _) => EndPan();
        UpdatePageText(); UpdateZoomText();
    }

    private void OnPdfChanged() { EndPan(); _page = 1; PageImage.Source = null; _fitMode = true; UpdatePageText(); _ = RenderAsync(); }

    private async Task RenderAsync()
    {
        _renderCts?.Cancel(); _renderCts = new(); var token = _renderCts.Token;
        var path = PdfPath;
        if (string.IsNullOrEmpty(path)) { ShowHint("无可预览的 PDF"); PageImage.Source = null; return; }
        if (!File.Exists(path)) { ShowHint("PDF 文件不存在"); PageImage.Source = null; return; }
        ShowHint("正在渲染…");
        try
        {
            var key = PreviewImageCache.Key(path, _page);
            if (_cache.TryGet(key, out var cached) && cached != null) { ApplyImage(cached); return; }
            var result = await _worker.RunAsync(new WorkerRequest("preview", _taskDir) { File = path, Page = _page }, token, null);
            token.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(result.PreviewPath) || !File.Exists(result.PreviewPath)) { ShowHint("渲染失败"); return; }
            var bmp = LoadFrozen(result.PreviewPath);
            _cache.Put(key, bmp);
            ApplyImage(bmp);
        }
        catch (OperationCanceledException) { }
        catch (Exception ex) { ShowHint("渲染失败：" + ex.Message); }
    }

    private static BitmapImage LoadFrozen(string path)
    {
        var bmp = new BitmapImage();
        bmp.BeginInit();
        bmp.CacheOption = BitmapCacheOption.OnLoad;
        bmp.UriSource = new Uri(path);
        bmp.EndInit();
        bmp.Freeze();
        return bmp;
    }

    private void ApplyImage(BitmapSource bmp)
    {
        EndPan();
        PageImage.Source = bmp;
        HintText.Visibility = Visibility.Collapsed;
        UpdatePageText();
        _fitMode = true;
        ScheduleFit();
    }
    private void ShowHint(string text) { HintText.Text = text; HintText.Visibility = Visibility.Visible; }
    private void UpdatePageText() => PageText.Text = $"{_page} / {Math.Max(1, PageCount)}";
    private void UpdateZoomText() => ZoomText.Text = $"{(int)(_zoom * 100)}%";

    private void PrevPage_Click(object sender, RoutedEventArgs e) { if (_page > 1) { _page--; _ = RenderAsync(); } }
    private void NextPage_Click(object sender, RoutedEventArgs e) { if (_page < Math.Max(1, PageCount)) { _page++; _ = RenderAsync(); } }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) { SetZoom(Math.Min(4.0, _zoom + 0.25)); }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) { SetZoom(_zoom - 0.25); }
    private void Fit_Click(object sender, RoutedEventArgs e) { EndPan(); _fitMode = true; Fit(); PreviewScroll.ScrollToHome(); }
    private void SetZoom(double z, bool fit = false)
    {
        _fitMode = fit;
        _zoom = Math.Clamp(z, .02, 4.0);
        ZoomScale.ScaleX = _zoom; ZoomScale.ScaleY = _zoom; UpdateZoomText();
    }

    // 与整理报销单一致：滚轮每格调整8%，左键捕获鼠标后通过滚动偏移平移。
    private void Preview_MouseWheel(object sender, MouseWheelEventArgs e)
    {
        if (PageImage.Source == null || e.Delta == 0) return;
        SetZoom(_zoom + (e.Delta > 0 ? .08 : -.08));
        e.Handled = true;
    }
    private void Pan_Start(object sender, MouseButtonEventArgs e)
    {
        if (PageImage.Source == null) return;
        // 滚动条仍保留自身的拖动操作，不被票面平移截获。
        for (var target = e.OriginalSource as Visual; target != null && target != PreviewScroll; target = VisualTreeHelper.GetParent(target) as Visual)
            if (target is ScrollBar) return;
        _dragPoint = e.GetPosition(PreviewScroll);
        _horizontal = PreviewScroll.HorizontalOffset; _vertical = PreviewScroll.VerticalOffset;
        PreviewScroll.Focus();
        if (!PreviewScroll.CaptureMouse()) { _dragPoint = null; return; }
        PreviewScroll.Cursor = Cursors.Hand;
        e.Handled = true;
    }
    private void Pan_Move(object sender, MouseEventArgs e)
    {
        if (_dragPoint is not { } start) return;
        if (e.LeftButton != MouseButtonState.Pressed) { EndPan(); return; }
        var point = e.GetPosition(PreviewScroll);
        PreviewScroll.ScrollToHorizontalOffset(_horizontal - (point.X - start.X));
        PreviewScroll.ScrollToVerticalOffset(_vertical - (point.Y - start.Y));
        e.Handled = true;
    }
    private void Pan_End(object sender, MouseButtonEventArgs e) { if (_dragPoint != null) { EndPan(); e.Handled = true; } }
    private void Pan_LostCapture(object sender, MouseEventArgs e) { _dragPoint = null; PreviewScroll.Cursor = Cursors.Arrow; }
    private void EndPan()
    {
        _dragPoint = null;
        if (PreviewScroll.IsMouseCaptured) PreviewScroll.ReleaseMouseCapture();
        PreviewScroll.Cursor = Cursors.Arrow;
    }
    private void Viewport_SizeChanged(object sender, SizeChangedEventArgs e) => ScheduleFit();
    private void Viewport_ScrollChanged(object sender, ScrollChangedEventArgs e)
    {
        if (e.ViewportWidthChange != 0 || e.ViewportHeightChange != 0) ScheduleFit();
    }
    private void ScheduleFit()
    {
        if (!_fitMode || _fitPending) return;
        _fitPending = true;
        Dispatcher.BeginInvoke(System.Windows.Threading.DispatcherPriority.Loaded, new Action(() =>
        {
            _fitPending = false;
            if (_fitMode && IsLoaded) Fit();
        }));
    }
    private void Fit()
    {
        if (PageImage.Source is not BitmapSource bmp || PreviewScroll.ViewportWidth <= 48 || PreviewScroll.ViewportHeight <= 48) return;
        SetZoom(Math.Min((PreviewScroll.ViewportWidth - 48) / bmp.Width, (PreviewScroll.ViewportHeight - 48) / bmp.Height), fit: true);
    }

    // 宿主窗口关闭时调用：取消渲染并删除本控件的临时任务目录。
    public void Cleanup()
    {
        EndPan();
        _renderCts?.Cancel();
        try { Directory.Delete(_taskDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
