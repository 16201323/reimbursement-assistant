namespace Reimbursement.Desktop.Services;

// ===== Task 6：打印参数与页面编排模型 =====
// 这些类型是打印管线的「不可变配置 / 纯数据描述」，不持有渲染结果，便于纯函数编排与单元测试。

// 打印范围：全部 / 仅发票 / 仅无票截图
public enum PrintRange { All, InvoicesOnly, ShotsOnly, SubstitutesOnly }

// 截图排版：单张一页 / 两张一页 / 四张一页（多张时拼到同一页的网格画布）
public enum ShotLayout { SinglePerPage, TwoPerPage, FourPerPage }

// 打印方向：自动（按内容位图宽高判定）/ 强制纵向 / 强制横向
public enum PrintOrientation { Auto, Portrait, Landscape }

// 打印参数集合（不可变 record）。
// Copies 仅在打印时按 collation 展开，不影响 CollectPrintPages 的「单份页面数」编排。
public record PrintOptions(
    PrintRange Range = PrintRange.All,
    ShotLayout ShotLayout = ShotLayout.SinglePerPage,
    PrintOrientation Orientation = PrintOrientation.Auto,
    bool Duplex = false,
    string? PaperName = null,
    int Copies = 1, bool ShortEdge = false);

// 一个待打印页面的描述（纯数据，不持有渲染结果）：
//   发票页：IsImage=false，PdfPath + PdfPage 指明渲染 PDF 的哪一页；
//   截图页：IsImage=true，ImagePaths 含本页要拼的一张或多张截图路径（排版分组已在此确定）。
public sealed record PrintPageItem(bool IsImage, string? PdfPath, int PdfPage, List<string>? ImagePaths);
