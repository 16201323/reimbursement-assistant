using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Printing;

namespace Reimbursement.Desktop.Services;

// 财务专用批量打印：用 PDFium 把每张发票 PDF 逐页渲染为高分辨率位图，
// 再通过 System.Drawing.Printing.PrintDocument 合并为单次打印作业提交。
// 单次作业提交可避免逐张拉起外部进程导致的打印机通道反复初始化（回弹 / 停顿）。
// 不依赖外部 exe：pdfium.dll 已随包复制到输出目录（见 csproj）。
public static class PrintService
{
    // 渲染长边像素上限，约 A4 300DPI，兼顾清晰度与内存占用。
    private const int RenderMaxEdge = 2480;

    // 枚举本机可用打印机（含连接的网络打印机），供打印对话框选择。
    public static List<string> GetPrinters()
    {
        var result = new List<string>();
        try
        {
            using var server = new LocalPrintServer();
            var queues = server.GetPrintQueues(new[] { EnumeratedPrintQueueTypes.Local, EnumeratedPrintQueueTypes.Connections });
            foreach (var q in queues) result.Add(q.FullName);
        }
        catch (Exception) { /* 枚举失败时返回空列表，调用方回退到默认打印机 */ }
        return result.Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(n => n).ToList();
    }

    public static string? DefaultPrinter()
    {
        try { return new LocalPrintServer().DefaultPrintQueue?.FullName; } catch { return null; }
    }

    // 批量打印：把所有 PDF 的所有页按份数 collated 展开，合并为一个打印作业。
    // 逐页渲染并报告进度；token 取消时提前结束作业（已送出的页不撤回）。
    public static async Task<int> PrintAsync(List<string> pdfPaths, string? printerName, int copies,
        IProgress<(int done, int total)>? progress, CancellationToken token)
    {
        copies = Math.Clamp(copies, 1, 99);

        // 1) 展开页面清单：按套重复（collated），保证任何打印机驱动都能正确出份。
        var pages = new List<(string pdf, int page)>();
        foreach (var _ in Enumerable.Range(0, copies))
        {
            foreach (var pdf in pdfPaths)
            {
                token.ThrowIfCancellationRequested();
                if (!File.Exists(pdf)) throw new FileNotFoundException("待打印 PDF 不存在", pdf);
                int n;
                n = Preview.GetPageCount(pdf);
                if (n < 1) throw new InvalidDataException("待打印 PDF 无有效页面：" + Path.GetFileName(pdf));
                for (int i = 0; i < n; i++) pages.Add((pdf, i));
            }
        }
        var total = pages.Count;
        if (total == 0) return 0;

        // 2) 打印机校验：指定打印机不存在则回退默认打印机。
        var printers = GetPrinters();
        var target = printerName;
        if (!string.IsNullOrEmpty(target) && !printers.Contains(target, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("所选打印机不可用，请重新选择。");

        // 3) 单次 PrintDocument 作业：所有页在一个作业里提交，避免打印机反复初始化。
        int idx = 0, done = 0;
        Exception? error = null;
        using var doc = new PrintDocument { PrintController = new StandardPrintController() }; // 静默，不弹系统打印对话框
        if (!string.IsNullOrEmpty(target)) doc.PrinterSettings.PrinterName = target;

        doc.QueryPageSettings += (_, e) =>
        {
            if (idx >= pages.Count || token.IsCancellationRequested) { e.Cancel = true; return; }
            using var page = Preview.RenderToBitmap(pages[idx].pdf, pages[idx].page, 200);
            e.PageSettings.Landscape = page.Width > page.Height;
        };
        doc.PrintPage += (_, e) =>
        {
            if (token.IsCancellationRequested || e.Graphics is null) { e.HasMorePages = false; return; }
            var (pdf, page) = pages[idx];
            Bitmap? bmp = null;
            try
            {
                bmp = Preview.RenderToBitmap(pdf, page, RenderMaxEdge);


                // 可打印区域：优先用驱动报告的 PrintableArea，无效时回退 MarginBounds（单位 1/100 英寸）。
                var printable = e.PageSettings.PrintableArea;
                RectangleF area = (printable.Width > 0 && printable.Height > 0) ? printable : e.MarginBounds;

                var scale = Math.Min(area.Width / bmp.Width, area.Height / bmp.Height);
                int w = Math.Max(1, (int)(bmp.Width * scale));
                int h = Math.Max(1, (int)(bmp.Height * scale));
                int x = (int)area.X + ((int)area.Width - w) / 2;
                int y = (int)area.Y + ((int)area.Height - h) / 2;

                e.Graphics.InterpolationMode = InterpolationMode.HighQualityBicubic;
                e.Graphics.SmoothingMode = SmoothingMode.HighQuality;
                e.Graphics.PixelOffsetMode = PixelOffsetMode.HighQuality;
                e.Graphics.DrawImage(bmp, x, y, w, h);
            }
            catch (Exception ex) { error = ex; e.HasMorePages = false; return; }
            finally { bmp?.Dispose(); }

            idx++; done = idx;
            progress?.Report((done, total));
            e.HasMorePages = idx < total && !token.IsCancellationRequested;
        };

        // 后台线程提交：Print() 同步阻塞，放后台避免卡死 UI；回调内报进度 / 判取消。
        await Task.Run(() =>
        {
            try { doc.Print(); }
            catch (Exception ex) { error ??= ex; }
        }, token);

        token.ThrowIfCancellationRequested();
        if (error != null) throw error;
        return done;
    }
}
