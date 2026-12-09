using System.Reflection;
using System.IO;
using System.Runtime.InteropServices;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Input;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;

namespace Reimbursement.Desktop.Checks;

internal static class PdfPreviewChecks
{
    public static async Task<string> RunAsync()
    {
        var preview = new Views.PdfPreviewControl();
        var window = new Window { Content = preview, Width = 700, Height = 540, WindowStartupLocation = WindowStartupLocation.CenterScreen };
        var pdf = Path.Combine(Path.GetTempPath(), $"chengwei-preview-{Guid.NewGuid():N}.pdf");
        GetCursorPos(out var original);
        try
        {
            window.Show(); window.Activate();
            // 用大尺寸合成页隔离 Worker，验证真实 WPF 视口/事件/滚动行为。
            var bitmap = BitmapSource.Create(1600, 1200, 96, 96, PixelFormats.Gray8, null, new byte[1600 * 1200], 1600);
            typeof(Views.PdfPreviewControl).GetMethod("ApplyImage", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(preview, [bitmap]);
            await Settle();
            var image = (Image)preview.FindName("PageImage");
            var scroll = FindScroll(preview);
            double Zoom() => ((ScaleTransform)image.LayoutTransform).ScaleX;
            var before = Zoom();
            var wheel = new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent };
            scroll.RaiseEvent(wheel);
            await Settle();
            if (!wheel.Handled || Zoom() <= before) throw new InvalidOperationException("财务预览滚轮向上应放大，不能仅滚动页面");
            scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            await Settle();
            if (Math.Abs(Zoom() - before) > .001) throw new InvalidOperationException("滚轮向下应缩小");
            Click("Fit_Click"); await Settle();
            if (scroll.ScrollableWidth > 1 || scroll.ScrollableHeight > 1 || Zoom() >= 1)
                throw new InvalidOperationException("适应窗口应按实际视口缩放整张页面");
            for (var i = 0; i < 8; i++) Click("ZoomIn_Click");
            await Settle();
            scroll.ScrollToHorizontalOffset(250); scroll.ScrollToVerticalOffset(250); await Settle();
            var h = scroll.HorizontalOffset; var v = scroll.VerticalOffset;
            var point = scroll.PointToScreen(new Point(scroll.ActualWidth / 2, scroll.ActualHeight / 2));
            SetCursorPos((int)point.X, (int)point.Y); await Settle();
            mouse_event(0x0002, 0, 0, 0, UIntPtr.Zero); await Settle();
            if (!scroll.IsMouseCaptured) throw new InvalidOperationException("左键拖动应捕获鼠标");
            SetCursorPos((int)point.X - 60, (int)point.Y - 45); await Settle();
            if (scroll.HorizontalOffset <= h + 20 || scroll.VerticalOffset <= v + 15)
                throw new InvalidOperationException("左键拖动应同时平移横纵视口");
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero); await Settle();
            if (scroll.IsMouseCaptured || scroll.Cursor == Cursors.Hand) throw new InvalidOperationException("松开后应释放拖动和手形光标");
            Click("Fit_Click"); await Settle();
            window.Width = 620; await Settle();
            if (scroll.ScrollableWidth > 1 || scroll.ScrollableHeight > 1) throw new InvalidOperationException("适应模式下窗口变小应重新适配");
            for (var i = 0; i < 100; i++) scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, 120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            if (Zoom() > 4) throw new InvalidOperationException("滚轮放大超过上限");
            for (var i = 0; i < 100; i++) scroll.RaiseEvent(new MouseWheelEventArgs(Mouse.PrimaryDevice, Environment.TickCount, -120) { RoutedEvent = UIElement.PreviewMouseWheelEvent });
            if (Zoom() < .02) throw new InvalidOperationException("滚轮缩小低于下限");

            var builder = new UglyToad.PdfPig.Writer.PdfDocumentBuilder();
            builder.AddPage(UglyToad.PdfPig.Content.PageSize.A4);
            builder.AddPage(UglyToad.PdfPig.Content.PageSize.A5);
            File.WriteAllBytes(pdf, builder.Build());
            preview.PageCount = 2; preview.PdfPath = pdf;
            await WaitPage("1 / 2");
            var first = image.Source;
            Click("NextPage_Click"); await WaitPage("2 / 2");
            if (ReferenceEquals(first, image.Source)) throw new InvalidOperationException("下一页必须显示新的页面");
            Click("PrevPage_Click"); await WaitPage("1 / 2");
            if (!ReferenceEquals(first, image.Source)) throw new InvalidOperationException("上一页应复用第一页缓存");
            Click("ZoomIn_Click"); await Settle();
            if (Zoom() <= 0 || scroll.ScrollableHeight <= 0) throw new InvalidOperationException("切页后按钮缩放应继续有效");
            return "PASS 财务预览真实WPF滚轮缩放及上下限、实际适应窗口、左键捕获拖动平移和松开释放、窗口重新适配、双页PDF实际渲染切换及缓存返回、切页后按钮缩放\n";

            void Click(string name) => typeof(Views.PdfPreviewControl).GetMethod(name, BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(preview, [preview, new RoutedEventArgs()]);
            async Task Settle() { await Task.Delay(60); await window.Dispatcher.InvokeAsync(() => window.UpdateLayout(), DispatcherPriority.ContextIdle); }
            async Task WaitPage(string expected)
            {
                var deadline = DateTime.UtcNow.AddSeconds(20);
                while (DateTime.UtcNow < deadline)
                {
                    await Settle();
                    if (((TextBlock)preview.FindName("PageText")).Text == expected && ((TextBlock)preview.FindName("HintText")).Visibility == Visibility.Collapsed) return;
                }
                throw new InvalidOperationException($"PDF 页面未完成渲染：{expected}，{((TextBlock)preview.FindName("HintText")).Text}");
            }
        }
        finally
        {
            mouse_event(0x0004, 0, 0, 0, UIntPtr.Zero);
            Mouse.Capture(null); SetCursorPos(original.X, original.Y);
            window.Close(); preview.Cleanup();
            if (File.Exists(pdf)) File.Delete(pdf);
        }
    }

    private static ScrollViewer FindScroll(DependencyObject root)
    {
        if (root is ScrollViewer scroll) return scroll;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
        {
            var found = FindScrollOrNull(VisualTreeHelper.GetChild(root, i));
            if (found != null) return found;
        }
        throw new InvalidOperationException("缺少预览视口");
    }
    private static ScrollViewer? FindScrollOrNull(DependencyObject root)
    {
        if (root is ScrollViewer scroll) return scroll;
        for (var i = 0; i < VisualTreeHelper.GetChildrenCount(root); i++)
            if (FindScrollOrNull(VisualTreeHelper.GetChild(root, i)) is { } found) return found;
        return null;
    }
    [StructLayout(LayoutKind.Sequential)] private struct CursorPoint { public int X, Y; }
    [DllImport("user32.dll")] private static extern bool GetCursorPos(out CursorPoint point);
    [DllImport("user32.dll")] private static extern bool SetCursorPos(int x, int y);
    [DllImport("user32.dll")] private static extern void mouse_event(uint flags, uint dx, uint dy, uint data, UIntPtr extra);
}
