using Windows.Graphics.Imaging;
using Windows.Media.Ocr;
using Windows.Storage;
using Reimbursement.Desktop.Services;

namespace Reimbursement.Desktop.Services.Ocr;

/// <summary>
/// 批量 OCR 判定：从一批图片里找出「发票/铁路客票类」截图，供无票页签排除。
///
/// 防御性契约（绝不阻断导入，用户机器可能没装中文 OCR 语言包）：
/// - 引擎不可用 → 返回空排除集 + EngineAvailable=false + 降级提示，调用方照常全量导入。
/// - 单张图片 OCR 出错 → 该张不排除（不误杀），记日志，继续处理其余。
/// - 空输入 / 取消 → 立即返回，不抛异常。
/// </summary>
internal sealed class InvoiceImageFilter
{
    /// <param name="Excluded">应排除的图片路径（与传入列表同字符串，OrdinalIgnoreCase 匹配）</param>
    /// <param name="EngineAvailable">OCR 引擎是否可用；false 时调用方应降级全量导入并提示</param>
    /// <param name="Notice">引擎不可用时给用户的降级提示</param>
    public sealed record FilterResult(HashSet<string> Excluded, bool EngineAvailable, string? Notice);

    /// <summary>进程内单例：OcrEngine 复用，无状态。</summary>
    public static readonly InvoiceImageFilter Shared = new();

    public async Task<FilterResult> FilterAsync(IReadOnlyList<string> imagePaths, CancellationToken ct)
    {
        var excluded = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        if (imagePaths.Count == 0) return new FilterResult(excluded, true, null);

        // 探测引擎：用户未装中文 OCR 语言包时返回 null，整体降级。
        OcrEngine? engine;
        try { engine = OcrEngine.TryCreateFromUserProfileLanguages(); }
        catch (Exception ex) { LocalFiles.Log("无票截图 OCR 引擎初始化失败", ex); engine = null; }

        if (engine == null)
            return new FilterResult(excluded, false,
                "未检测到可用的中文 OCR 引擎，无法自动识别并排除发票/铁路客票截图，已按原样导入全部图片，请人工核对。");

        foreach (var path in imagePaths)
        {
            ct.ThrowIfCancellationRequested();
            if (string.IsNullOrEmpty(path)) continue;
            try
            {
                // 全部 ConfigureAwait(false)：OCR 是服务逻辑，续作不应回封到 UI 线程，
                // 否则在 UI 线程上同步等待（如自检 .GetResult()）会触发同步上下文死锁。
                var file = await StorageFile.GetFileFromPathAsync(path).AsTask(ct).ConfigureAwait(false);
                using var stream = await file.OpenAsync(FileAccessMode.Read).AsTask(ct).ConfigureAwait(false);
                var decoder = await BitmapDecoder.CreateAsync(stream).AsTask(ct).ConfigureAwait(false);
                using var bitmap = await decoder.GetSoftwareBitmapAsync().AsTask(ct).ConfigureAwait(false);
                var result = await engine.RecognizeAsync(bitmap).AsTask(ct).ConfigureAwait(false);
                var (isInvoice, _) = InvoiceKeywordClassifier.Classify(result.Text);
                if (isInvoice) excluded.Add(path);
            }
            catch (OperationCanceledException) { throw; }
            catch (Exception ex)
            {
                // 单张失败不误杀：按「不是发票」处理并继续，日志保留排查。
                LocalFiles.Log("无票截图 OCR 判定失败：" + path, ex);
            }
        }
        return new FilterResult(excluded, true, null);
    }
}
