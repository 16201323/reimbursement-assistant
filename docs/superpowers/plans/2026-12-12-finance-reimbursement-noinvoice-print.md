# 财务平台报销单处理扩展 实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 财务平台「报销单处理」支持纯有票/纯无票/两者都有三种形态，金额由系统重算防篡改，UI 增加截图数与金额展示、无票截图明细面板，打印支持截图与参数设置。

**Architecture:** Worker 端扩展 `finance-extract`（提取截图 + 按总计行给发票分类）与新增 `finance-summarize`（读票面/JSON 重算金额 + 差异对比 + 截图 Sha256 校验）；Desktop 端扩展 `FinanceViewModel` 数据模型、`FinanceWindow.xaml` 列表（方案 A 行内展开）与右侧标签页面板，`PrintService` 统一 PDF+图片打印管线并新增打印参数弹窗。所有金额不读 xlsx 单元格。

**Tech Stack:** C# / .NET 10 / WPF / WPF DataGrid RowDetails / PDFium (PDF 渲染) / System.Drawing.Printing / OpenXml zip 解析（WorkbookPackage）。

**Spec:** [2026-12-12-finance-reimbursement-noinvoice-print-design.md](file:///D:/Work/诚纬公司/诚纬公司报销单整理助手/reimbursement-assistant/docs/superpowers/specs/2026-12-12-finance-reimbursement-noinvoice-print-design.md)

## Global Constraints

- 最少改动、不动无关代码；修改需**详细中文注释**；改完测试通过才能交付。
- TDD：先 RED 后 GREEN；无断言处改完跑 self-test 全量回归。
- 仅本地 commit，**绝不 push**；commit 前确认 `packages.lock.json` 未改动。
- 编译前必杀残留进程：`Stop-Process -Name "Chengwei.Reimbursement.Desktop" -Force`（也杀 EXCEL）。
- 状态文档（不进 git）：`已验证技术方案与状态.md`，倒序顶部插入。
- 新文档中文名。
- 构建命令：`dotnet build src/Reimbursement.Desktop -c Release --nologo -v q`（cwd = `reimbursement-assistant`）。
- self-test：`$exe = src\Reimbursement.Desktop\bin\Release\net10.0-windows10.0.19041.0\Chengwei.Reimbursement.Desktop.exe`；`Start-Process $exe -ArgumentList "--self-test" -PassThru -Wait`；查同目录 `state-checks.txt` 的 `^FAIL` 计数为 0。
- 金额判等用 `BusinessRules.MoneyEquals`（按分四舍五入），不直接 `==`。

## Review Focus

1. **纯无票报销单（无已开票 sheet）**：导入不应被拒；右侧只显示截图明细、列表有票/替票显示「—」，总应付 = 无票金额。
2. **无总计行的已开票 sheet**：所有发票归正常、替票为 0，记录警告但不抛异常中断。
3. **截图被替换（篡改）**：JSON 记录的 Sha256 与实际嵌入图片 hash 不一致时，截图明细标「截图异常」、列表不阻断。
4. **金额单元格被篡改**：识别值与报销单单元格值差异超过 1 分时，列表总应付列与展开明细高亮，但导出/打印仍可进行。
5. **打印混合 PDF+截图**：单张打印与批量打印都走同一次 PrintDocument 作业；截图拼图排版、单双面、方向参数实际生效（不只是 UI 可点）。

---

### Task 1: Worker 形态检测 + 合法性放宽 + 发票分类打标

**Files:**
- Modify: `src/Reimbursement.Core/Contracts.cs`（`DiscoveredFile` 加 `Kind` 与形态属性）
- Modify: `src/Reimbursement.Worker/FinanceOperations.cs`（`IsValidReimbursement`、`finance-extract`）
- Create: `src/Reimbursement.Worker/FinanceTotalRow.cs`（总计行定位纯函数）
- Test: `src/Reimbursement.Worker/EngineChecks.cs`（追加断言）

**Interfaces:**
- Consumes: `WorkbookPackage.Read(p)`、`WorkbookPackage.Cells(p, sheet)`、`WorkbookPackage.TrySheetPart(p, name)`、`InvoiceLayout.Anchor(p, sheet, obj)`（现有）
- Produces:
  - `DiscoveredFile` 扩展：`string? Kind = null`（取值常量见下）、`bool HasInvoiced = false`、`bool HasNoInvoice = false`
  - `FinanceFileKinds` 常量类：`InvoiceNormal = "invoice-normal"`、`InvoiceSubstitute = "invoice-substitute"`、`Shot = "shot"`
  - `FinanceTotalRow.Find(Dictionary<string,byte[]> package) => int?`：扫描已开票 sheet 找 A 列文本等于"总计"的行号，找不到返回 null

- [ ] **Step 1: 写失败测试——总计行定位**

在 `EngineChecks.cs` 现有 Run 内追加：用 `WorkbookPackage.Read` 打开测试模板（`EngineChecks` 中已有的 `D:\Work\诚纬公司\诚纬公司报销单整理助手\报销单模板\11月度报销单-空白模板.xlsx` 或现成测试报销单），断言 `FinanceTotalRow.Find(pkg)` 对含总计行的单据返回非 null 且 > 1；对不含已开票的包返回 null。

- [ ] **Step 2: 构建验证 RED**

Run: `dotnet build src/Reimbursement.Desktop -c Release --nologo -v q`
Expected: 编译失败 `CS0103` / `CS0234`（`FinanceTotalRow` 不存在）。

- [ ] **Step 3: 实现 `FinanceTotalRow.Find`**

在 `src/Reimbursement.Worker/FinanceTotalRow.cs` 新建静态类：`TrySheetPart(p,"已开票")` 为空 → 返回 null；否则 `Cells(p, sheet)` 找 `key` 匹配 `^A\d+$` 且 `value == "总计"` 的项，解析行号返回；无匹配返回 null。加中文注释说明定位规则（A 列文本"总计"，与 `RestoreTypography` 现有口径一致）。

- [ ] **Step 4: 扩展 `DiscoveredFile` + `IsValidReimbursement` 放宽**

`Contracts.cs`：`DiscoveredFile` 末尾追加 `string? Kind = null, bool HasInvoiced = false, bool HasNoInvoice = false`；新建 `FinanceFileKinds` 常量类。
`FinanceOperations.IsValidReimbursement`：改为「含已开票或未开票任一 sheet 即合法」（用 `TrySheetPart` 判空），两者都无时返回失败原因；合法时设置 `result` 源文件的 `HasInvoiced`/`HasNoInvoice`。

- [ ] **Step 5: `finance-extract` 给 PDF 打 `Kind` 分类**

提取已开票 PDF 时，调用 `FinanceTotalRow.Find(p)` 得 `totalRow`；`totalRow == null` → 全部 `Kind = InvoiceNormal` 并记一条 `Warning`（不抛异常）；否则 `pos.Row < totalRow` → `InvoiceNormal`，`pos.Row > totalRow` → `InvoiceSubstitute`。把 `Kind` 写入返回的 `DiscoveredFile`。加中文注释。

- [ ] **Step 6: 跑测试验证 GREEN**

Run: 构建 + `Start-Process $exe -ArgumentList "--self-test" -PassThru -Wait`；查 `state-checks.txt` `^FAIL` 计数 = 0。
Expected: 0 FAIL。

- [ ] **Step 7: Commit**

```
git add src/Reimbursement.Core/Contracts.cs src/Reimbursement.Worker/FinanceOperations.cs src/Reimbursement.Worker/FinanceTotalRow.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(finance): 报销单形态检测放宽与发票按总计行分类打标"
```

---

### Task 2: Worker 提取未开票 sheet 截图

**Files:**
- Modify: `src/Reimbursement.Worker/WorkerOperations.cs`（新增 `ReadOleImage`）
- Modify: `src/Reimbursement.Worker/FinanceOperations.cs`（`finance-extract` 提取截图）
- Test: `src/Reimbursement.Worker/EngineChecks.cs`（追加断言）

**Interfaces:**
- Consumes: `WorkbookPackage.Read`、`InvoiceLayout.Anchor`、`ReadOlePdf`（现有，L322）
- Produces:
  - `WorkerOperations.ReadOleImage(string storageFile) => byte[]`：读 Ole10Native 流，按图片文件头（PNG `89 50 4E 47` / JPG `FF D8 FF`）定位 payload，返回原始图片字节
  - `finance-extract` 返回的 `DiscoveredFile` 中，截图 `Kind = FinanceFileKinds.Shot`，`Sha256` = 图片字节哈希，`Sources` 含 `R{row}C{col}`，文件扩展名 `.png`/`.jpg`

- [ ] **Step 1: 写失败测试——截图提取数量与 hash**

`EngineChecks.cs` 追加：构造一份含未开票截图的测试报销单（用主程序导出过无票的现成样本，或在测试里临时生成），调 `finance-extract`，断言返回的 `Files` 中 `Kind == Shot` 的数量等于嵌入截图数、且每个 `Sha256` 非空。

- [ ] **Step 2: 构建验证 RED**

Run: `dotnet build ...`
Expected: 编译失败（`ReadOleImage` 不存在 或 extract 未返回截图 → 断言数量不符抛异常）。

- [ ] **Step 3: 实现 `ReadOleImage`**

镜像 `ReadOlePdf`（L322）：打开 Ole10Native 流读全部字节，扫描 PNG/JPG 文件头确定 `start`，按其前 4 字节 DWORD 长度取 payload（与 PDF 同包格式）；校验尾部标记（PNG `IEND` / JPG `FF D9`）；失败抛 `InvalidDataException("附件不是图片文件包")`。加中文注释。

- [ ] **Step 4: `finance-extract` 提取未开票截图**

在 `FinanceExtract` 中：`TrySheetPart(p,"未开票")` 非空时，解析其 `oleObject` → rels → 取嵌入二进制 → `ReadOleImage` → 写 `extract_shot_{n}.png`（按实际头判扩展名）→ 计算 `Sha256` → `InvoiceLayout.Anchor` 取位置 → 组装 `DiscoveredFile { Kind = Shot, Sources = [..,"R{r}C{c}"], Sha256 = hash }` 加入结果。先返回 PDF 后返回截图（或按位置排序，保持稳定）。加中文注释说明未开票截图提取链路。

- [ ] **Step 5: 跑测试验证 GREEN**

构建 + self-test，Expected: 0 FAIL。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Worker/WorkerOperations.cs src/Reimbursement.Worker/FinanceOperations.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(finance): 提取未开票 sheet 内嵌截图并计算 hash"
```

---

### Task 3: Worker 新增 `finance-summarize`——金额重算 + 差异 + 截图校验

**Files:**
- Modify: `src/Reimbursement.Core/Contracts.cs`（新增 `FinanceSummary` record）
- Modify: `src/Reimbursement.Worker/FinanceOperations.cs`（新增 `Summarize` 分支）
- Modify: `src/Reimbursement.Worker/Program.cs`（mode 路由，如需要）
- Test: `src/Reimbursement.Worker/EngineChecks.cs`（追加断言）

**Interfaces:**
- Consumes: Task 1 的 `Kind` 分类、Task 2 的截图 + `Sha256`、`Invoices.Parse`、`WorkbookPackage.ReadNoInvoiceMeta`、`AmountMath.Summarize`
- Produces:
  - `FinanceSummary` record：
    ```csharp
    public record FinanceSummary(
        decimal InvoicedAmount, decimal SubstituteAmount, decimal NoInvoiceAmount,
        decimal VoidSubstitute, decimal TotalPayable,
        List<FinanceDiscrepancy> Discrepancies, List<string> ScreenshotIssues);
    public record FinanceDiscrepancy(string Field, decimal CellValue, decimal RecognizedValue, decimal Diff);
    ```
  - `WorkerResult` 追加 `FinanceSummary? Summary = null`
  - `WorkerRequest("finance-summarize", workDir) { File = 源xlsx路径 }` → 返回 `result.Summary`

- [ ] **Step 1: 写失败测试——金额汇总正确性**

`EngineChecks.cs` 追加：用已知票面金额的测试报销单调 `finance-summarize`，断言 `Summary.InvoicedAmount`/`SubstituteAmount`/`NoInvoiceAmount` 等于预期（从构造时的发票/截图金额得出），`VoidSubstitute`/`TotalPayable` 符合 `AmountMath.Summarize` 口径。再构造一个篡改单元格金额的样本，断言 `Discrepancies` 非空。

- [ ] **Step 2: 构建验证 RED**

Expected: 编译失败（`FinanceSummary` / `finance-summarize` 不存在）。

- [ ] **Step 3: 定义 `FinanceSummary` + 路由**

`Contracts.cs` 加 record（如上签名）；`WorkerResult` 加 `FinanceSummary? Summary`；`Program.cs` 的 mode 分发加 `"finance-summarize"` → `FinanceOperations.Summarize`（参照现有 `"finance-extract"` 分发写法）。

- [ ] **Step 4: 实现 `FinanceOperations.Summarize`**

```
pkg = Read(file)
// 1. 提取并分类 PDF（复用 Task1/2 的提取逻辑，或内部调用提取辅助）
// 2. 正常票合计 = Invoices.Parse(Kind==InvoiceNormal 的 PDF).Amount 求和
// 3. 替票合计 = Invoices.Parse(Kind==InvoiceSubstitute 的 PDF).Amount 求和
// 4. meta = ReadNoInvoiceMeta(pkg)；无票合计 = meta.Where(Confirmed).Sum(Amount)
// 5. 截图校验：meta 中每条 Sha256 与提取的实际截图 hash 比对，不一致记入 ScreenshotIssues
// 6. math = AmountMath.Summarize(invoiced, noInvoice, substitute)
// 7. 差异对比：读 xlsx 单元格填报值（总计行金额列 / 未开票末尾对冲行），与识别值逐项比，超 1 分记入 Discrepancies；单元格定位失败则跳过差异（不报错）
// 8. 返回 FinanceSummary
```
加详细中文注释，特别标注「金额全部来自票面/JSON，不读单元格填报值；单元格值仅用于差异对比」。

- [ ] **Step 5: 跑测试验证 GREEN**

构建 + self-test，Expected: 0 FAIL。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Core/Contracts.cs src/Reimbursement.Worker/FinanceOperations.cs src/Reimbursement.Worker/Program.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(finance): 新增 finance-summarize 金额重算与篡改差异校验"
```

---

### Task 4: Desktop 列表展示——截图数 + 总应付 + 行内展开 5 项（方案 A）

**Files:**
- Modify: `src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs`（`FinanceReimbursementRow` 扩展、VM 调用 summarize）
- Modify: `src/Reimbursement.Desktop/Views/FinanceWindow.xaml`（左侧 DataGrid 加列 + RowDetails）
- Test: `src/Reimbursement.Desktop/Checks/FinanceChecks.cs`（追加窗口级断言）

**Interfaces:**
- Consumes: Task 3 的 `FinanceSummary`、`WorkerRequest("finance-summarize")`
- Produces:
  - `FinanceReimbursementRow` 扩展属性：`int ShotCount`、`string ShotCountText`、`bool HasInvoiced`、`bool HasNoInvoice`、`FinanceSummary? Summary`、`bool HasDiscrepancy`、`bool ShowAmountDetails`（控制展开）
  - 展开明细展示属性：`InvoicedText`、`NoInvoiceText`、`SubstituteText`、`VoidSubstituteText`、`TotalPayableText`（纯无票时前两项显示「—」）

- [ ] **Step 1: 写失败测试——列表列与展开绑定**

`FinanceChecks.cs` 追加：实例化 `FinanceWindow`，断言左侧 DataGrid 存在「截图数」「总应付」列头；灌一条含 `Summary` 的合成 `FinanceReimbursementRow`，断言 `ShotCountText`、`TotalPayableText` 与展开 5 项文本符合预期；纯无票样本断言有票/替票文本为「—」。

- [ ] **Step 2: 构建验证 RED**

Expected: 编译失败（`Summary` / `ShotCount` 等属性不存在）或 XAML 绑定找不到属性。

- [ ] **Step 3: 扩展 `FinanceReimbursementRow` + VM 集成 summarize**

`FinanceViewModel.cs`：`FinanceReimbursementRow` 加上述属性（金额文本用 `?.ToString("N2") ?? "—"`）；`ExtractRowAsync` 或选中时追加调用 `finance-summarize`，把 `result.Summary` 赋给行，刷新 `HasDiscrepancy`。加中文注释说明 summarize 懒加载时机（选中/提取后）。

- [ ] **Step 4: `FinanceWindow.xaml` 左侧列表改造（方案 A）**

左侧 `DataGrid`：加「截图数」列（绑定 `ShotCountText`）、「总应付」列（绑定 `TotalPayableText`，`HasDiscrepancy` 时前景色高亮）；加 `RowDetailsTemplate`，展开条横排 5 项金额（有票/无票/替票/替票无效/总应付），差异项标色；保留原有 PDF数/状态/操作列。加中文注释。

- [ ] **Step 5: 跑测试验证 GREEN**

构建 + self-test（含 `--capture` 可选截图人工看布局），Expected: 0 FAIL。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs src/Reimbursement.Desktop/Views/FinanceWindow.xaml src/Reimbursement.Desktop/Checks/FinanceChecks.cs
git commit -m "feat(finance): 列表显示截图数与总应付，行内展开 5 项金额"
```

---

### Task 5: Desktop 右侧面板——标签页适配 + 无票截图明细

**Files:**
- Modify: `src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs`（新增 `FinanceShotRow`、截图明细集合、标签页可见性）
- Modify: `src/Reimbursement.Desktop/Views/FinanceWindow.xaml`（右侧 TabControl）
- Test: `src/Reimbursement.Desktop/Checks/FinanceChecks.cs`（追加断言）

**Interfaces:**
- Consumes: Task 2 的截图 `DiscoveredFile`（`Kind=Shot`、`Sha256`、位置）、Task 3 的 `NoInvoicePayments`（来自 summarize 或单独读取）
- Produces:
  - `FinanceShotRow`：`int Index`、`string Date`、`string Category`、`string AmountText`、`string Status`、`string StatusColor`、`string? ImagePath`、`string Sha256`、`bool IsSuspicious`
  - `FinanceViewModel`：`ObservableCollection<FinanceShotRow> Shots`、`bool ShowInvoiceTab`、`bool ShowShotTab`、`bool ShowBothTabs`（驱动 TabControl 标签栏显隐）

- [ ] **Step 1: 写失败测试——标签页显隐与截图明细**

`FinanceChecks.cs` 追加：灌三种形态合成行（纯有票/纯无票/两者都有），断言 `ShowInvoiceTab`/`ShowShotTab` 正确；两者都有时断言 `Shots` 集合按 JSON 元数据填充日期/类别/金额，截图 hash 不匹配时 `Status` 为「截图异常」。

- [ ] **Step 2: 构建验证 RED**

Expected: 编译失败（`FinanceShotRow` / `Shots` 不存在）。

- [ ] **Step 3: 实现 `FinanceShotRow` + 截图明细加载**

`FinanceViewModel.cs`：新增 `FinanceShotRow` 类（含 `From(NoInvoicePayment meta, DiscoveredFile? shot)` 工厂）；`LoadDetail` 扩展：选中行时，若 `HasNoInvoice` 则用该行的 `NoInvoiceMeta` + `ExtractedShots` 填充 `Shots`，状态规则：hash 匹配 →「已验证」，不匹配/缺失 →「截图异常」，金额差异 → 追加差异标记。加中文注释。

- [ ] **Step 4: `FinanceWindow.xaml` 右侧 TabControl**

右侧用 `TabControl`：`ShowBothTabs` 时显示标签栏（发票明细 / 无票截图明细）；单种时隐藏标签栏、只显示对应面板（用 `Style`/触发器或内容切换）。无票截图明细 DataGrid 列：序号、付款日期、费用类别、金额、状态、操作（预览/打印/导出）。加中文注释。

- [ ] **Step 5: 跑测试验证 GREEN**

构建 + self-test，Expected: 0 FAIL。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs src/Reimbursement.Desktop/Views/FinanceWindow.xaml src/Reimbursement.Desktop/Checks/FinanceChecks.cs
git commit -m "feat(finance): 右侧面板标签页适配与无票截图明细"
```

---

### Task 6: Desktop 打印扩展——统一管线 + 打印参数 + 批量

**Files:**
- Create: `src/Reimbursement.Desktop/Services/PrintOptions.cs`
- Modify: `src/Reimbursement.Desktop/Services/PrintService.cs`（统一管线 + 接受图片）
- Create/Modify: `src/Reimbursement.Desktop/Views/PrintDialogWindow.xaml`（加参数控件，已存在则扩展）
- Modify: `src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs`（打印集成截图）
- Test: `src/Reimbursement.Desktop/Checks/FinanceChecks.cs`（追加断言，打印逻辑用不实际出纸的 mock/离线验证）

**Interfaces:**
- Consumes: Task 2 的截图路径、现有 `PrintService.PrintAsync`
- Produces:
  - `PrintOptions` record/class：`string? PrinterName`、`int Copies=1`、`Duplex Duplex=Duplex.Simplex`、`PrintOrientation Orientation=PrintOrientation.Auto`、`string Paper="A4"`、`PrintRange Range=PrintRange.All`、`ShotLayout ShotLayout=ShotLayout.SinglePerPage`、`bool Separator=false`
  - 枚举 `PrintRange { All, InvoicesOnly, ShotsOnly }`、`ShotLayout { SinglePerPage, TwoPerPage, FourPerPage }`、`PrintOrientation { Auto, Portrait, Landscape }`
  - `PrintService.PrintAsync(List<string> pdfPaths, List<string> shotPaths, PrintOptions options, ...) => int`（重载，统一管线）

- [ ] **Step 1: 写失败测试——打印管线归一化与参数**

`FinanceChecks.cs` 追加：断言 `PrintOptions` 默认值；构造混合 PDF+图片路径列表，调 `PrintService` 的页收集逻辑（抽一个可测试的纯函数 `CollectPrintPages`，不实际打印），断言页面数量与排序正确（按报销单顺序，范围过滤生效）。

- [ ] **Step 2: 构建验证 RED**

Expected: 编译失败（`PrintOptions` / 新重载不存在）。

- [ ] **Step 3: 定义 `PrintOptions` + 枚举**

新建 `PrintOptions.cs`，含上述 record 与枚举，加中文注释说明每个参数映射到哪个打印 API。

- [ ] **Step 4: `PrintService` 统一管线**

抽象「打印页」为位图来源：PDF 页（现有 PDFium 渲染）与截图图片（`Image.FromFile`）都归一化为 `Bitmap`；新增 `CollectPrintPages(pdfPaths, shotPaths, options)` 纯函数按范围/拼图生成页面序列；`PrintAsync` 重载接受 `PrintOptions`，把 `Duplex`/`Orientation`/`PaperSize` 应用到 `PrinterSettings`/`PageSettings`；方向非 Auto 时覆盖现有按宽高自动判。加详细中文注释。

- [ ] **Step 5: 打印设置弹窗参数控件**

`PrintDialogWindow`：加单双面（单选组映射 `Duplex`）、方向（单选映射 `PrintOrientation`）、纸张（下拉）、范围（分段按钮映射 `PrintRange`）、截图排版（单选映射 `ShotLayout`）；确认后回传 `PrintOptions`。加中文注释。

- [ ] **Step 6: VM 集成——批量打印含截图**

`FinanceViewModel`：`PrintSelectedAsync` 收集所选报销单的 PDF 路径 + 截图路径，传给 `RunPrintAsync`（新重载接受 `PrintOptions`）；单份打印同样支持截图。加中文注释。

- [ ] **Step 7: 跑测试验证 GREEN**

构建 + self-test（打印不出纸，仅验证管线与参数映射），Expected: 0 FAIL。实体打印效果留待现场验证（在状态文档标注）。

- [ ] **Step 8: Commit**

```
git add src/Reimbursement.Desktop/Services/PrintOptions.cs src/Reimbursement.Desktop/Services/PrintService.cs src/Reimbursement.Desktop/Views/PrintDialogWindow.xaml src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs src/Reimbursement.Desktop/Checks/FinanceChecks.cs
git commit -m "feat(finance): 打印统一管线支持截图与单双面/横竖参数"
```

---

### Task 7: 截图导出 + 全量回归 + 状态文档

**Files:**
- Modify: `src/Reimbursement.Worker/FinanceOperations.cs`（`finance-export` 支持图片）
- Modify: `src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs`（导出含截图）
- Test: `src/Reimbursement.Worker/EngineChecks.cs` / `FinanceChecks.cs`（追加断言）
- 状态文档：`已验证技术方案与状态.md`（不进 git）

**Interfaces:**
- Consumes: Task 2 的截图 `DiscoveredFile`
- Produces: `finance-export` 图片导出到目标子文件夹 `截图/` 目录

- [ ] **Step 1: 写失败测试——截图导出文件存在**

`EngineChecks.cs` 或 `FinanceChecks.cs` 追加：对含截图的报销单调导出，断言目标子文件夹下 `截图/` 目录存在且文件数 == 截图数。

- [ ] **Step 2: 构建验证 RED**

Expected: 断言失败（截图未导出）。

- [ ] **Step 3: 实现截图导出**

`FinanceOperations.Export`：`Inputs` 中的图片路径（非 `.pdf`）复制到 `Path.Combine(target, "截图")`，文件名按 `序号_日期_类别_金额` 命名（无元数据时用 `截图_{n}`）；`FinanceViewModel.ExportRowsToAsync` 把 `ExtractedShots` 路径一并传给 export。加中文注释。

- [ ] **Step 4: 全量回归**

构建 Release（0 错误）→ self-test（`state-checks.txt` 0 条 `^FAIL`，RESULT 全 passed）→ 确认 `packages.lock.json` 无实际改动（有行尾伪差异则还原）。

- [ ] **Step 5: 更新状态文档**

`已验证技术方案与状态.md` 顶部倒序插入：本功能 7 个任务完成情况、验证结果（self-test 0 FAIL）、未验证项（实体打印效果留现场）。

- [ ] **Step 6: Commit（不含状态文档）**

```
git add src/Reimbursement.Worker/FinanceOperations.cs src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs src/Reimbursement.Worker/EngineChecks.cs src/Reimbursement.Desktop/Checks/FinanceChecks.cs
git commit -m "feat(finance): 截图导出与全量回归通过"
```

---

## Self-Review 记录

1. **Spec 覆盖**：spec 各节均有对应任务——形态检测/合法性放宽→T1；替票分类→T1；截图提取→T2；金额重算+差异+截图校验→T3；列表方案A→T4；右侧标签页+截图明细→T5；打印参数+批量→T6；截图导出→T7。无遗漏。
2. **Step 扫描**：每步可执行单一动作；测试步骤给了断言要点，实现步骤给了确切签名/文件/规则，无"TODO"式空话。
3. **类型一致性**：`DiscoveredFile.Kind` 在 T1 定义，T2/T3 消费；`FinanceSummary` 在 T3 定义，T4/T5 消费；`PrintOptions` 在 T6 定义并自消费。命名前后一致。
4. **Review Focus**：5 项易踩坑均已挂到对应任务测试——纯无票→T4/T5 断言；无总计行→T1 断言+注释；截图替换→T3/T5 断言；金额篡改→T3/T4 断言；混合打印→T6 断言。
5. **比例**：计划约为 spec 的 1.5 倍，以签名/测试要点为主，未转录实现体，符合"plan 不超过 code"。
