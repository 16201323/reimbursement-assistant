using System.Drawing;
using System.Drawing.Drawing2D;
using System.Drawing.Printing;
using System.IO;
using System.Printing;

namespace Reimbursement.Desktop.Services;

// 财务专用批量打印：用 PDFium 把每张发票 PDF 逐页渲染为高分辨率位图，
// 再通过 System.Drawing.Printing.PrintDocument 合并为单次打印作业提交。
// Task 6 起统一管线：同时支持发票 PDF 与无票截图（图片），由 PrintOptions 控制范围/排版/方向/单双面/纸张。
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

    // 兼容旧调用（仅发票 PDF 打印）：内部转新重载，截图列表为空、范围默认全部。
    public static Task<int> PrintAsync(List<string> pdfPaths, string? printerName, int copies,
        IProgress<(int done, int total)>? progress, CancellationToken token)
        => PrintAsync(pdfPaths, [], printerName, new PrintOptions(Copies: copies), progress, token);

    // Task 6：统一打印管线——发票 PDF + 无票截图混合打印。
    // 逐页渲染并报告进度；token 取消时提前结束作业（已送出的页不撤回）；返回实际送出页数。
    public static async Task<int> PrintAsync(List<string> pdfPaths, List<string> shotPaths, string? printerName, PrintOptions options,
        IProgress<(int done, int total)>? progress, CancellationToken token)
    {
        pdfPaths ??= []; shotPaths ??= [];
        var copies = Math.Clamp(options.Copies, 1, 99);

        // 0) 文件存在性校验（CollectPrintPages 是纯函数不碰文件系统，故在此校验）
        if (options.Range != PrintRange.ShotsOnly)
            foreach (var pdf in pdfPaths)
                if (!File.Exists(pdf)) throw new FileNotFoundException("待打印 PDF 不存在", pdf);
        if (options.Range != PrintRange.InvoicesOnly)
            foreach (var s in shotPaths)
                if (!File.Exists(s)) throw new FileNotFoundException("待打印截图不存在", s);

        // 1) 编排单份页面序列，再按套 collated 展开（保证任何驱动都能正确出份）
        var oneCopy = CollectPrintPages(pdfPaths, shotPaths, options);
        var all = new List<PrintPageItem>(oneCopy.Count * copies);
        foreach (var _ in Enumerable.Range(0, copies)) all.AddRange(oneCopy);
        var total = all.Count;
        if (total == 0) return 0;

        // 2) 打印机校验：指定打印机不存在则报错，由调用方重新选择。
        var printers = GetPrinters();
        var target = printerName;
        if (!string.IsNullOrEmpty(target) && !printers.Contains(target, StringComparer.OrdinalIgnoreCase))
            throw new InvalidOperationException("所选打印机不可用，请重新选择。");

        // 3) 单次 PrintDocument 作业：所有页在一个作业里提交，避免打印机反复初始化。
        int idx = 0, done = 0;
        Exception? error = null;
        using var doc = new PrintDocument { PrintController = new StandardPrintController() }; // 静默，不弹系统打印对话框
        if (!string.IsNullOrEmpty(target)) doc.PrinterSettings.PrinterName = target;
        // 单双面：仅当打印机支持时启用双面，不支持则静默回退单面
        if (options.Duplex && doc.PrinterSettings.CanDuplex) doc.PrinterSettings.Duplex = Duplex.Vertical;
        // 纸张：按名称匹配打印机支持的纸张，找不到用默认
        if (!string.IsNullOrEmpty(options.PaperName))
            foreach (PaperSize ps in doc.PrinterSettings.PaperSizes)
                if (string.Equals(ps.PaperName, options.PaperName, StringComparison.OrdinalIgnoreCase))
                { doc.DefaultPageSettings.PaperSize = ps; break; }

        doc.QueryPageSettings += (_, e) =>
        {
            if (idx >= all.Count || token.IsCancellationRequested) { e.Cancel = true; return; }
            // 方向：强制模式直接指定；自动模式按渲染位图宽高判定
            if (options.Orientation == PrintOrientation.Portrait) e.PageSettings.Landscape = false;
            else if (options.Orientation == PrintOrientation.Landscape) e.PageSettings.Landscape = true;
            else { using var page = RenderPage(all[idx], 200); e.PageSettings.Landscape = page.Width > page.Height; }
        };
        doc.PrintPage += (_, e) =>
        {
            if (token.IsCancellationRequested || e.Graphics is null) { e.HasMorePages = false; return; }
            Bitmap? bmp = null;
            try
            {
                // 统一渲染入口：PDF 页走 PDFium，截图页走图片加载/拼图
                bmp = RenderPage(all[idx], RenderMaxEdge);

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

    // Task 6：纯函数——把发票 PDF 与无票截图按 options 编排成打印页面序列。
    // pageCount 用于解析 PDF 页数（默认 Preview.GetPageCount；测试可注入 fake 避免碰真实文件）。
    // 不渲染、不打印，仅返回页面描述，便于单元测试验证数量与排序。
    public static List<PrintPageItem> CollectPrintPages(List<string> pdfPaths, List<string> shotPaths, PrintOptions options, Func<string, int>? pageCount = null)
    {
        pageCount ??= Preview.GetPageCount;
        var result = new List<PrintPageItem>();

        // 发票页（范围 All / InvoicesOnly 时输出）：按 pdfPaths 顺序，逐 PDF 逐页
        if (options.Range != PrintRange.ShotsOnly)
        {
            foreach (var pdf in pdfPaths)
            {
                int n = pageCount(pdf);
                for (int p = 0; p < n; p++)
                    result.Add(new PrintPageItem(false, pdf, p, null));
            }
        }

        // 截图页（范围 All / ShotsOnly 时输出）：按 ShotLayout 分组，每组一页
        if (options.Range != PrintRange.InvoicesOnly && shotPaths.Count > 0)
        {
            int perPage = options.ShotLayout switch
            {
                ShotLayout.TwoPerPage => 2,
                ShotLayout.FourPerPage => 4,
                _ => 1,
            };
            for (int i = 0; i < shotPaths.Count; i += perPage)
                result.Add(new PrintPageItem(true, null, 0, shotPaths.Skip(i).Take(perPage).ToList()));
        }

        return result;
    }

    // 统一渲染入口：PDF 页 → PDFium 渲染位图；截图页 → 图片加载或多张网格拼图。
    private static Bitmap RenderPage(PrintPageItem item, int maxEdge)
        => item.IsImage ? RenderImagePage(item.ImagePaths!) : Preview.RenderToBitmap(item.PdfPath!, item.PdfPage, maxEdge);

    // 截图页渲染：单张返回原图克隆（保留原始比例，打印时缩放到页面）；
    // 多张时按 2 列网格拼到白色画布，等比缩放居中，避免拉伸变形。
    private static Bitmap RenderImagePage(List<string> imagePaths)
    {
        if (imagePaths.Count == 1)
        {
            using var src = Image.FromFile(imagePaths[0]);
            return new Bitmap(src);
        }
        int cols = 2, rows = (imagePaths.Count + 1) / 2;
        int cellW = 1240, cellH = 1750; // 半页 A4 纵向单元格
        var canvas = new Bitmap(cellW * cols, cellH * rows);
        using var g = Graphics.FromImage(canvas);
        g.Clear(Color.White);
        g.InterpolationMode = InterpolationMode.HighQualityBicubic;
        for (int i = 0; i < imagePaths.Count; i++)
        {
            using var src = Image.FromFile(imagePaths[i]);
            int r = i / cols, c = i % cols;
            var scale = Math.Min((cellW - 20) / (double)src.Width, (cellH - 20) / (double)src.Height);
            int w = Math.Max(1, (int)(src.Width * scale)), h = Math.Max(1, (int)(src.Height * scale));
            g.DrawImage(src, c * cellW + (cellW - w) / 2, r * cellH + (cellH - h) / 2, w, h);
        }
        return canvas;
    }
}
