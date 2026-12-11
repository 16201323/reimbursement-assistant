using System.Text.RegularExpressions;
using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 无票导入的图片闸门：对每张图 OCR 一次，判断是否为有效付款账单，并提取日期/金额/类别。
/// 进程内单例；所有 await 加 ConfigureAwait(false)，避免在 UI 线程同步等待时死锁。
/// 引擎不可用或单张出错时降级：不放行改为「无法识别」拒绝（仍列入可见名单），绝不崩。
/// </summary>
internal sealed class NoInvoiceImageGate
{
    public static NoInvoiceImageGate Shared { get; } = new();

    private readonly Lazy<OcrEngine?> _engine = new(() => OcrEngine.TryCreateFromUserProfileLanguages());

    /// <summary>单张图的判定结果。Accepted=false 时 Reason 给出拒绝原因；Date/Amount/Category 仅在 Accepted 时有意义。</summary>
    public sealed record ImageDecision(bool Accepted, string? Reason, DateTime? Date, decimal? Amount, string Category, string Note);

    /// <param name="Decisions">key=图片路径（忽略大小写）</param>
    public sealed record GateResult(Dictionary<string, ImageDecision> Decisions, bool EngineAvailable, string? Notice);

    public async Task<GateResult> FilterAsync(IReadOnlyList<string> imagePaths, CancellationToken cancel = default)
    {
        var decisions = new Dictionary<string, ImageDecision>(StringComparer.OrdinalIgnoreCase);
        if (imagePaths is null || imagePaths.Count == 0)
            return new GateResult(decisions, _engine.Value is not null, null);

        var engine = _engine.Value;
        if (engine is null)
            return new GateResult(decisions, false,
                "当前系统未安装中文 OCR 语言包，无法自动识别账单截图，已改为正常导入（请手动核对金额与日期）。");

        foreach (var path in imagePaths.Distinct(StringComparer.OrdinalIgnoreCase))
        {
            cancel.ThrowIfCancellationRequested();
            if (string.IsNullOrWhiteSpace(path) || !File.Exists(path))
            {
                decisions[path] = new ImageDecision(false, "文件不存在或不可读取", null, null, "", "");
                continue;
            }

            Windows.Media.Ocr.OcrResult? ocr = null;
            try { ocr = await RecognizeAsync(engine, path, cancel).ConfigureAwait(false); }
            catch (OperationCanceledException) { throw; }
            catch { /* 单张 OCR 失败不影响其余图片：按无法识别处理 */ }

            var text = ocr?.Text;
            var (accepted, reason) = PaymentBillClassifier.Classify(text);
            if (!accepted)
            {
                decisions[path] = new ImageDecision(false, reason, null, null, "", "");
                continue;
            }

            // 构造 OCR 行/词位置快照，供备注按版面位置配对：双列详情页（微信）标签与值分列两侧、
            // 同行同 Y，纯文本里不相邻，不传位置会取到标签本身而非真实备注值。
            IReadOnlyList<PaymentInfoExtractor.OcrLine>? lines = null;
            if (ocr is not null)
            {
                lines = ocr.Lines.Select(l => new PaymentInfoExtractor.OcrLine(
                    l.Text,
                    l.Words.Select(w => new PaymentInfoExtractor.OcrToken(w.Text, w.BoundingRect.X, w.BoundingRect.Y, w.BoundingRect.Width, w.BoundingRect.Height)).ToList()
                )).ToList();
            }
            var ext = PaymentInfoExtractor.Extract(text, lines);
            decisions[path] = new ImageDecision(true, null, ext.Date, ext.Amount, ext.Category, ext.Note);
        }

        return new GateResult(decisions, true, null);
    }

    // 返回 OcrResult（含 Text 与 Lines/Words 位置），调用方按需取文本和构造位置快照。
    private static async Task<Windows.Media.Ocr.OcrResult?> RecognizeAsync(OcrEngine engine, string path, CancellationToken cancel)
    {
        var file = await StorageFile.GetFileFromPathAsync(path).AsTask(cancel).ConfigureAwait(false);
        using var stream = await file.OpenAsync(FileAccessMode.Read).AsTask(cancel).ConfigureAwait(false);
        var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(cancel).ConfigureAwait(false);
        using var bitmap = await decoder.GetSoftwareBitmapAsync().AsTask(cancel).ConfigureAwait(false);
        if (bitmap is null) return null;
        return await engine.RecognizeAsync(bitmap).AsTask(cancel).ConfigureAwait(false);
    }
}
