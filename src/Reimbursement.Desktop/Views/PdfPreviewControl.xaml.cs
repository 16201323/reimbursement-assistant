using System.IO;
using System.Windows;
using System.Windows.Controls;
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
        UpdatePageText(); UpdateZoomText();
    }

    private void OnPdfChanged() { _page = 1; _ = RenderAsync(); }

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
        PageImage.Source = bmp;
        HintText.Visibility = Visibility.Collapsed;
        UpdatePageText();
    }
    private void ShowHint(string text) { HintText.Text = text; HintText.Visibility = Visibility.Visible; }
    private void UpdatePageText() => PageText.Text = $"{_page} / {Math.Max(1, PageCount)}";
    private void UpdateZoomText() => ZoomText.Text = $"{(int)(_zoom * 100)}%";

    private void PrevPage_Click(object sender, RoutedEventArgs e) { if (_page > 1) { _page--; _ = RenderAsync(); } }
    private void NextPage_Click(object sender, RoutedEventArgs e) { if (_page < Math.Max(1, PageCount)) { _page++; _ = RenderAsync(); } }
    private void ZoomIn_Click(object sender, RoutedEventArgs e) { SetZoom(Math.Min(4.0, _zoom + 0.25)); }
    private void ZoomOut_Click(object sender, RoutedEventArgs e) { SetZoom(Math.Max(0.25, _zoom - 0.25)); }
    private void Fit_Click(object sender, RoutedEventArgs e) { SetZoom(1.0); }
    private void SetZoom(double z) { _zoom = z; ZoomScale.ScaleX = z; ZoomScale.ScaleY = z; UpdateZoomText(); }

    // 宿主窗口关闭时调用：取消渲染并删除本控件的临时任务目录。
    public void Cleanup()
    {
        _renderCts?.Cancel();
        try { Directory.Delete(_taskDir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
    }
}
