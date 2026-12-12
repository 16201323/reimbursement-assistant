# Finance reliability implementation plan

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [x]`) syntax for tracking.

**Goal** 让每份报销单能由原件重算，错误可定位，替票不增加总应付。

**Architecture** Core 约束录入和对冲。Worker 共用财务核验逻辑，导出后按请求比对，历史以原件恢复。Desktop 区分待审和核算完成。

**Tech Stack** .NET 10、WPF、PdfPig、PDFium、Excel COM、OOXML。

---

基线见 [逐项复现与用例](../../review-2026-12-12.zh-CN.md)。在同一工作区逐组执行，保留已有修改与审查结果。

- [x] F01、F03、L02、L03。用 `tests/settlement_regression.py` 验证 `24 + min(27.15,0) == 24` 和两笔 1.005 拒收。修改 `src/Reimbursement.Core/AmountMath.cs`、`src/Reimbursement.Desktop/Models/NoInvoiceRow.cs` 和 `ViewModels/MainViewModel.NoInvoice.cs`，取消失效选择，输入与持久化均校验分精度。
- [x] F02、F04–F07、L01、L04、L05。对 `src/Reimbursement.Worker/{Office,WorkerOperations,FinanceOperations,WorkbookPackage}.cs` 引入分范围上下文与回读核验。三模式本文件应付应为 64、51.15、12.85，纯无票可重开，F33 变动一元、D4 变动一分均报差异。运行 `dotnet build src/Reimbursement.Worker -c Release` 和上述测试。
- [x] R01。修改 `src/Reimbursement.Worker/RecognitionInvoices.cs`、`RecognitionLayout.cs`，按表头与合计位置聚合，保留冲突拒收。运行 `dotnet run --project tests/RecognitionChecks` 和 13 组几何夹具及 15 份样本。
- [x] U01–U07。修改 `src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs`、`Views/FinanceWindow.xaml(.cs)`、`Views/PrintDialogWindow.xaml(.cs)`、`Services/PrintService.cs`、`MainWindow.xaml(.cs)`。测试已确认选择、未保存提醒、截图预览、差异状态、同目录与分组双面页序。
- [x] 构建 Desktop，运行 `--self-test`，复核两端真实文件，记录通过项、未验项和证据路径到 `docs/validation.md` 及上级状态文件。
