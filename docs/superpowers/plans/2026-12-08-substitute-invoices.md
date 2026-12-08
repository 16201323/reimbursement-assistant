# 公司替票 Implementation Plan

**Goal:** 当前程序支持月度报销/公司替票双列表、统一识别去重、单侧确认导出及完整历史追加。

**Architecture:** Invoice 增加用途，Invoices 保留全局集合，VisibleInvoices 按用途及类别过滤。共享预览和 Worker 流程；Office 和独立回读根据用途分离金额与对象定位。

**Tech Stack:** C#/.NET 10/WPF，PDFium/PdfPig，Excel/WPS COM，OOXML。

执行方式：当前会话顺序实施，用户已明确授权，不额外请求实施确认。

- [x] 先在 Desktop/Checks/StateChecks.cs 增加双列表选择与空侧提醒断言，运行自检观察缺少用途接口失败；增加纠正权限和 Worker 端导出/历史集成回归。
- [x] Core/Contracts.cs：Invoice 添加默认 Monthly 用途，公开白名单校验。Desktop/Models/InvoiceRow.cs 保存失败票用途；MainViewModel.Purposes.cs 管理当前用途、预览记忆与金额。过滤采用 `row.Purpose == ActivePurpose && (IsSubstitute || Category == "全部" || row.Category == Category)`。
- [x] MainViewModel.Runtime.cs/Corrections.cs：导入时冻结用途，重识别/纠正保留用途；LocateFirstCommand 切换首票用途。替票纠正资格严格 `row.Status == "识别失败"`。MainWindow.xaml 沿用列表控件增加页签和统计，MainWindow.xaml.cs 导出前弹空侧确认。
- [x] Worker/Office.cs：只把 Monthly 计入明细，在总计后插入/复用两行，G 起按 Identity 排替票；扩最后附件区容量到覆盖替票数。WorkbookVerifier.cs 校验用途对应锚点、三项金额和公式。
- [x] Worker/WorkerOperations.cs：重新识别保留用途；ReadHistory 从 OLE 锚点恢复用途，分类日汇总排除替票；核对新开票和应发，旧文件无新区兼容。RecognitionWorkbookCorrections.cs 纠正备注按用途定位。
- [x] 运行 `dotnet build src/Reimbursement.Desktop -c Release`、桌面 `--self-test`、识别回归和两引擎真实导出回读；保存 artifacts/substitute-20261208 原始输出，更新需求及验证记录，构建本地可运行包，不擅自上传发布。
