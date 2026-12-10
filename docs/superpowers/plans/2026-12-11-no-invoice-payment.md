# 无票报销（付款截图）与替票对冲 实现计划

> **For agentic workers:** REQUIRED SUB-SKILL: Use superpowers:subagent-driven-development (recommended) or superpowers:executing-plans to implement this plan task-by-task. Steps use checkbox (`- [ ]`) syntax for tracking.

**Goal:** 在报销单整理助手新增「无票报销」页签接管付款截图，与替票做总额对冲，重算导出金额并支持已开票/未开票/全部三种导出。

**Architecture:** 数据模型 `NoInvoicePayment` 放共享 Core；金额计算抽成纯函数 `AmountMath`（Core，两端共用）；Worker 端扩展 `Discover`（图片扫描）、`Office.Export`（三模式布局 + 图片嵌入 + JSON 元数据持久化）、`ReadHistory`（回读无票）；Desktop 端把页签从二态扩为三态，无票用独立集合与可编辑列表，导出改组合按钮。全程最小改动，不动现有发票识别与回读链路。

**Tech Stack:** C# / .NET 8 / WPF（Desktop）、控制台 Worker（COM 互操作 Excel/WPS）、System.IO.Compression / SharpCompress、OOXML（WorkbookPackage 直读 xlsx 包）、无新增第三方依赖。

**Spec:** `docs/superpowers/specs/2026-12-11-no-invoice-payment-design.md`

## Global Constraints

- 导出新版本文件名必须自动加时间戳；新建导出保持原文件名不变（本次三种导出均属新建导出，保持原名但加后缀区分，不加时间戳）。
- 功能修改遵循最小改动原则：不重构、不动无关代码；修改代码需详细中文注释。
- 修改后必须测试通过才能交付（Worker 协议测试 + 桌面端 `--self-test` + 端到端夹具）。
- 办公软件 Excel 与 WPS 双兼容，交叉另存后仍可回读。
- 替票只在有票/无票间 redistributes，**绝不导致公司多报**：总应付恒等于 有票金额 + 无票金额。
- 新生成文档命名以中文为主；本计划文件按项目既有 `docs/superpowers/plans/` 惯例命名。
- **防御性设计**：所有命令必须容忍乱序点击与空状态——无票页签无记录时导出不崩、未确认时导出正确排除、删除最后一条后汇总归零、切换页签不丢已编辑未确认的数据、重复导入同一图片不抛异常。每个命令入口做空值与边界守卫。

## Review Focus

（以下五类输入/条件最可能让真实用户踩坑，每个在对应任务里都有测试钉住。）

1. **替票 > 无票时已开票 sheet 的动态行号**：超额时「应付款」从 days+4 移到 days+6，替票附件锚点与回读行号判定必须同步，否则历史回读判错用途。→ Task 3、Task 6。
2. **WPS 另存后 JSON 元数据保留**：`CW_NOPAY:` 单元格经 WPS 打开另存后内容不丢，否则无票历史回读失败。→ Task 4、Task 6。
3. **图片 OLE 嵌入在 WPS 下的缩略图与双击打开**：嵌入的图片在 Excel/WPS 单元格内显示缩略图、双击可打开原图。→ Task 4、Task 12。
4. **无票记录未确认 / 跨月 / 金额异常不计入合计与导出**：待确认、非本月、金额≤0 或超两位小数的记录必须被排除在合计与导出之外。→ Task 1、Task 8、Task 11。
5. **单独导出已开票时的超额说明**：仅导出已开票 sheet 时，若该任务替票超额，已开票 sheet 仍须正确写出「未开票金额 / 新开票可付金额 / 应付款」并引用无票金额。→ Task 3、Task 6。
6. **乱序操作与空状态防御**：用户可能以任意顺序点击按钮（先导出再导入、无票空状态导出、删除全部后导出、未确认就导出、切页签再回来），程序不得崩溃或给出错误金额；每个命令入口必须有空值/边界守卫。→ Task 8、Task 9、Task 11、Task 12。

---

## Task 1: 数据模型与金额计算纯函数（Core）

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Core/Contracts.cs`（追加 record，不动现有类型）
- Create: `reimbursement-assistant/src/Reimbursement.Core/AmountMath.cs`
- Test: `reimbursement-assistant/src/Reimbursement.Worker/EngineChecks.cs`（在现有金额断言区追加，Worker 引用 Core 可直接测）

**Interfaces:**
- Produces: `NoInvoicePayment` record（Task 2/3/8 共用）；`AmountMath` 静态方法（Task 3/7 共用）

- [ ] **Step 1: 在 EngineChecks 写金额计算失败断言**

在 `EngineChecks.Run` 现有断言区追加（用例：有票1000、替票150、无票100 → 有效替票100、替票无效50、有票应付1100、无票应付0、总应付1100；及替票50、无票100 → 有效50、无效0、无票应付50）。断言调用尚未存在的 `AmountMath.*`。

- [ ] **Step 2: 运行 Worker Mode=test 验证失败**

Run: `dotnet run --project reimbursement-assistant/src/Reimbursement.Worker -- test`（或项目既有 test 启动方式）
Expected: 编译失败，`AmountMath` 未定义。

- [ ] **Step 3: 实现 `NoInvoicePayment` 与 `AmountMath`**

在 `Contracts.cs` 追加（与 `Invoice` 同文件，两端共享）：

```csharp
public record NoInvoicePayment(string Path, string Sha256, string Date, string Category, decimal Amount, bool Confirmed, string Origin = "", string? Note = null);
```

新建 `AmountMath.cs`：

```csharp
public static class AmountMath
{
    public static decimal EffectiveSubstitute(decimal substitute, decimal noInvoice) => Math.Min(substitute, noInvoice);
    public static decimal VoidSubstitute(decimal substitute, decimal noInvoice) => Math.Max(substitute - noInvoice, 0m);
    public static decimal InvoicedPayable(decimal invoiced, decimal substitute, decimal noInvoice) => invoiced + EffectiveSubstitute(substitute, noInvoice);
    public static decimal NoInvoicePayable(decimal substitute, decimal noInvoice) => Math.Max(noInvoice - substitute, 0m);
    public static decimal TotalPayable(decimal invoiced, decimal noInvoice) => invoiced + noInvoice;
}
```

金额判等由调用方用 `BusinessRules.MoneyEquals`；本类只返回原始计算值。

- [ ] **Step 4: 运行 Worker Mode=test 验证通过**

Expected: 新增断言 PASS。

- [ ] **Step 5: Commit**

```
git add src/Reimbursement.Core/Contracts.cs src/Reimbursement.Core/AmountMath.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(core): 新增无票付款模型与替票对冲金额计算"
```

---

## Task 2: 扩展契约 + Worker 图片扫描（discover-images）

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Core/Contracts.cs`（`WorkerRequest` 加字段、`WorkerResult` 加字段）
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/WorkerOperations.cs`（`Discover` 按 `ImagesOnly` 切换扩展名集合）
- Test: `reimbursement-assistant/src/Reimbursement.Worker/EngineChecks.cs`

**Interfaces:**
- Consumes: `NoInvoicePayment`（Task 1）
- Produces: `WorkerRequest.ImagesOnly`、`WorkerRequest.ExportMode`、`WorkerRequest.NoInvoicePayments`、`WorkerResult.NoInvoicePayments`（Task 3/5/9/10 使用）

- [ ] **Step 1: 在 EngineChecks 写图片扫描失败断言**

构造含 jpg/png + 一个无关 txt 的临时文件夹，调 `WorkerOperations.Run(new("discover", dir, Inputs:[folder], ImagesOnly:true))`，断言返回 Files 只含两张图片、txt 被静默跳过、Errors 为空。

- [ ] **Step 2: 运行 Worker Mode=test 验证失败**

Expected: 编译失败，`ImagesOnly` 未定义。

- [ ] **Step 3: 扩展契约字段**

在 `WorkerRequest` record 追加可选字段（保持默认值不破坏现有调用）：

```csharp
bool ImagesOnly = false, string ExportMode = "all", List<NoInvoicePayment>? NoInvoicePayments = null
```

在 `WorkerResult` record 追加：

```csharp
List<NoInvoicePayment>? NoInvoicePayments = null
```

- [ ] **Step 4: 实现 Discover 图片分支**

在 `WorkerOperations.Discover`（L91-153）中，把扩展名判断从硬编码 `.pdf` 改为：当 `r.ImagesOnly` 为 true 时，收集扩展名属于 `{".jpg",".jpeg",".png",".heic"}` 的文件（计算 SHA256 加入 result），否则维持原 `.pdf` 逻辑；非匹配文件继续静默跳过（现有注释与行为保留）。压缩包递归解压逻辑不变，解压出的条目按同样规则判断。

- [ ] **Step 5: 运行 Worker Mode=test 验证通过**

Expected: 图片扫描断言 PASS；现有 discover PDF 断言仍 PASS（无回归）。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Core/Contracts.cs src/Reimbursement.Worker/WorkerOperations.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(worker): 契约扩展无票字段，discover 支持图片扫描"
```

---

## Task 3: 已开票 sheet 改造——替票超额动态布局 + 有效替票

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/Office.cs`（`OfficeJob` 加字段；`Export` 已开票区改造）
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/WorkerOperations.cs`（`Export` 把 `r.NoInvoicePayments`/`r.ExportMode` 传入 OfficeJob）
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/InvoiceLayout.cs`（行号动态化，若现有写死则改）
- Test: `reimbursement-assistant/src/Reimbursement.Worker/EngineChecks.cs`

**Interfaces:**
- Consumes: `AmountMath`（Task 1）、`WorkerRequest.NoInvoicePayments/ExportMode`（Task 2）
- Produces: 已开票 sheet 超额布局（Task 6 回读判定依赖其行结构）

- [ ] **Step 1: 在 EngineChecks 写已开票超额布局失败断言**

合成数据：有票月度若干、替票合计 150、无票合计 100（`NoInvoicePayments` 传已确认记录），`ExportMode="invoiced"` 导出到临时 xlsx，回读断言：E(days+3)="新开票" 且 F=150；E(days+4)="未开票金额" 且 F=100；E(days+5)="新开票可付金额" 且 F=100；E(days+6)="应付款" 且 F=月度合计+100。另合成替票 50≤无票 100，断言应付款在 days+4、无超额说明行。

- [ ] **Step 2: 运行 Worker Mode=test 验证失败**

Expected: 编译失败或断言失败（OfficeJob 无 NoInvoices/ExportMode 字段，现有应发仍写死原始替票合计）。

- [ ] **Step 3: 扩展 OfficeJob 字段**

在 `OfficeJob` record 追加：`List<NoInvoicePayment>? NoInvoices = null, string ExportMode = "all"`。`WorkerOperations.Export`（L187）构造 OfficeJob 时传入 `NoInvoices: r.NoInvoicePayments, ExportMode: r.ExportMode`。

- [ ] **Step 4: 改造 Office.Export 已开票区**

现有逻辑（L28-29 及后续）：只保留已开票 sheet，days+3 写「新开票」F=替票合计，days+4 写「应发」F=SUM(总计, 新开票)。改造为：

1. 计算 `noInvoiceTotal = job.NoInvoices?.Where(n=>n.Confirmed).Sum(n=>n.Amount) ?? 0`、`substituteTotal`、`monthlyTotal`。
2. 「新开票」行 F 列写 `substituteTotal`（原始上传额，保持现有）。
3. 若 `substituteTotal <= noInvoiceTotal`：days+4 写「应付款」F = `AmountMath.InvoicedPayable(monthlyTotal, substituteTotal, noInvoiceTotal)`（即月度+替票，全部有效）。
4. 若 `substituteTotal > noInvoiceTotal`：days+4 写「未开票金额」F=noInvoiceTotal；days+5 写「新开票可付金额」F=`AmountMath.EffectiveSubstitute(...)`；days+6 写「应付款」F=月度+有效替票。
5. 替票附件嵌入位置不变（仍在 days+3 行 G 列起），但下方说明行插入时不覆盖附件。
6. 现有「应发」公式 `SUM(F{totalRow}:F{totalRow+1})` 仅在替票全部有效时成立；超额时「应付款」改为写入计算值（非公式），或公式改为引用「新开票可付金额」单元格——实现时选不被 WPS 重算破坏的方式，回读以写入值为准。

所有改动加中文注释说明超额规则。现有非超额路径行为不变（回归保护）。

- [ ] **Step 5: 运行 Worker Mode=test 验证通过**

Expected: 超额与非超额两组断言 PASS；现有替票协议断言仍 PASS。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Worker/Office.cs src/Reimbursement.Worker/WorkerOperations.cs src/Reimbursement.Worker/InvoiceLayout.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(worker): 已开票导出支持替票超额动态布局与有效替票"
```

---

## Task 4: 未开票 sheet 新增——写入 + 图片嵌入 + JSON 元数据

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/Office.cs`（`Export` 新增未开票 sheet 分支与三模式 sheet 保留控制）
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/WorkbookPackage.cs`（如需辅助定位未开票 sheet / 写单元格，复用现有 Cells 与写包能力）
- Test: `reimbursement-assistant/src/Reimbursement.Worker/EngineChecks.cs`

**Interfaces:**
- Consumes: `NoInvoicePayment`、`AmountMath`（Task 1）、OfficeJob 新字段（Task 3）
- Produces: 未开票 sheet 含数据/图片/`CW_NOPAY:` JSON（Task 5 回读依赖）

- [ ] **Step 1: 在 EngineChecks 写未开票导出失败断言**

合成无票已确认记录若干 + 替票 100，`ExportMode="uninvoiced"` 导出，回读未开票 sheet 断言：日期分类金额写入正确；总计行 F=无票合计；days+3「新开票」F=有效替票；days+4「应付款」F=无票应付；存在带 `CW_NOPAY:` 前缀的单元格且解析 JSON 记录数与嵌入图片数一致；OLE 嵌入对象数 = 无票记录数。

- [ ] **Step 2: 运行 Worker Mode=test 验证失败**

Expected: 失败（未开票 sheet 未被写入）。

- [ ] **Step 3: 实现未开票 sheet 写入**

在 `Office.Export` 增加未开票分支：

1. **sheet 保留控制**：现有 L29 删除所有非已开票 sheet。改为按 `ExportMode`：`invoiced` 只保留已开票；`uninvoiced` 只保留未开票（模板的「未开票」sheet 改名为活动 sheet，或复制已开票结构改名）；`all` 两个都保留。模板本身含「未开票」「已开票」两 sheet（结构一致），直接复用，无需新建。
2. **写入数据**：未开票 sheet 与已开票同结构（表头 + 日期行 + 总计）。把已确认无票记录按（日期, 分类）汇总写入 B-E 列，F 列当日小计（复用现有写单元格辅助），总计行 SUM。
3. **尾部行**：总计行下方 days+3 写「新开票」F=`AmountMath.EffectiveSubstitute(替票, 无票)`；days+4 写「应付款」F=`AmountMath.NoInvoicePayable(...)`。
4. **图片嵌入**：在未开票 sheet G 列起，用现有 `OLEObjects.Add` 机制嵌入每张无票图片（与 PDF 嵌入同方法，源文件为图片路径），`Placement=2` 随单元格缩放；实现时验证缩略图显示，若某图无法缩略则降级图标+备注（不阻塞）。
5. **JSON 元数据**：把已确认无票记录序列化为 JSON（字段：Date, Category, Amount, Sha256, Confirmed），前缀 `CW_NOPAY:` 写入未开票 sheet 数据区外的固定单元格（选总计/应付款区域下方若干行的 A 列，或远端列如 ZZ1），该单元格字体颜色设为白色（或行高 0），不影响视觉。超 32767 字符则拆分到多个同前缀单元格。

所有写入用现有 COM 单元格操作；加中文注释。

- [ ] **Step 4: 运行 Worker Mode=test 验证通过**

Expected: 未开票断言 PASS；已开票断言仍 PASS。

- [ ] **Step 5: Commit**

```
git add src/Reimbursement.Worker/Office.cs src/Reimbursement.Worker/WorkbookPackage.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(worker): 未开票 sheet 写入、图片嵌入与 JSON 元数据持久化"
```

---

## Task 5: ReadHistory 恢复无票 + 勾稽校验

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/WorkerOperations.cs`（`ReadHistory` 读未开票 JSON）
- Test: `reimbursement-assistant/src/Reimbursement.Worker/EngineChecks.cs`

**Interfaces:**
- Consumes: 未开票 sheet 的 `CW_NOPAY:` 单元格（Task 4）
- Produces: `WorkerResult.NoInvoicePayments`（Task 10 消费）

- [ ] **Step 1: 在 EngineChecks 写无票回读失败断言**

用 Task 4 导出的含无票 xlsx（先 WPS/Excel 另存一次模拟交叉保存），调 `ReadHistory`，断言返回的 `NoInvoicePayments` 记录数、金额、日期、分类与写入一致，且 `Confirmed=true`；若文件无 `CW_NOPAY:` 单元格则返回空列表（旧版报销单兼容）。

- [ ] **Step 2: 运行 Worker Mode=test 验证失败**

Expected: 失败（ReadHistory 不返回 NoInvoicePayments）。

- [ ] **Step 3: 实现无票回读**

在 `ReadHistory`（L193-264）中，读完已开票发票后，追加：取「未开票」sheet，用 `WorkbookPackage.Cells` 扫描值以 `CW_NOPAY:` 开头的单元格，拼接（若拆分）去前缀，`JsonSerializer.Deserialize<List<NoInvoicePayment>>` 解析，与该 sheet 的 OLE 嵌入图片按 Sha256 匹配补全 Path，结果赋给返回 `WorkerResult.NoInvoicePayments`。找不到前缀单元格时返回 null（不报错，兼容旧版）。勾稽：解析出的无票合计与未开票 sheet 总计行用 `MoneyEquals` 校验，不一致抛错。

- [ ] **Step 4: 运行 Worker Mode=test 验证通过**

Expected: 回读断言 PASS（含交叉另存后的文件）。

- [ ] **Step 5: Commit**

```
git add src/Reimbursement.Worker/WorkerOperations.cs src/Reimbursement.Worker/EngineChecks.cs
git commit -m "feat(worker): 历史回读恢复无票记录并勾稽"
```

---

## Task 6: Worker 端协议测试补全（覆盖 Review Focus 1/2/5）

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Worker/EngineChecks.cs`

**Interfaces:** 无新增接口；本任务为测试覆盖收口。

- [ ] **Step 1: 追加全量导出（all 模式）断言**

合成有票+替票+无票，`ExportMode="all"` 导出，断言两 sheet 共存：已开票超额布局正确、未开票布局正确、两 sheet 的「新开票」金额一致（均为有效替票）、有票应付+无票应付=总应付。

- [ ] **Step 2: 追加 WPS 交叉另存后回读断言（Review Focus 2）**

导出 all 模式文件 → 用 WPS COM 打开另存为新文件 → 再 ReadHistory，断言无票记录不丢、金额一致。若环境无 WPS 则标记为需手动验证（在断言注释说明），但 Excel 路径必须自动通过。

- [ ] **Step 3: 追加单独导出已开票超额说明断言（Review Focus 5）**

仅 `ExportMode="invoiced"`，替票超额，断言已开票 sheet 仍写出未开票金额/新开票可付金额/应付款三行，金额引用无票合计。

- [ ] **Step 4: 运行 Worker Mode=test 全绿**

Expected: 全部协议断言 PASS，无回归。

- [ ] **Step 5: Commit**

```
git add src/Reimbursement.Worker/EngineChecks.cs
git commit -m "test(worker): 补全无票导出三模式与交叉另存回读协议用例"
```

---

## Task 7: UI 页签三态 + 改名 + 底部汇总

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/MainViewModel.Purposes.cs`
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/MainWindow.xaml`（TabControl 与底部汇总）
- Test: `reimbursement-assistant/src/Reimbursement.Desktop/Checks/NoInvoiceChecks.cs`（Task 11 统一补，本任务先编译通过）

**Interfaces:**
- Consumes: `AmountMath`（Task 1）
- Produces: 三态页签与底部汇总属性（Task 8/9 依赖）

- [ ] **Step 1: 扩展页签状态为三态**

在 `InvoicePurposes` 追加 `public const string NoInvoice = "NoInvoice";`（仅 UI 页签用，不写入任何 `Invoice.Purpose`）。在 `MainViewModel.Purposes.cs` 把 `ActivePurpose`/`PurposeIndex` 映射从 2 项扩为 3 项（0=有票报销 Monthly、1=替票 Substitute、2=无票报销 NoInvoice）；`IsVisibleRow` 对 `NoInvoice` 返回 false（无票页签不显示发票列表）。

- [ ] **Step 2: 改名 + 新增页签（XAML）**

`MainWindow.xaml` L71-72：第一个 TabItem 文案「月度报销」→「有票报销」；第二个「公司替票」→「替票」；新增第三个 TabItem「无票报销」（图标 SymbolIcon 选图片类，如 `Image24`）。`PurposeIndex` 绑定保持 TwoWay。

- [ ] **Step 3: 重写底部汇总**

在 `Purposes.cs` 把 `BreakdownText`（或相关属性）改为五行汇总的拼接字符串，绑定到底部 L120：`有票报销 ¥X　｜　无票报销 ¥Y　｜　替票 ¥Z　｜　替票无效 ¥W　｜　总应付 ¥T`。其中 `Y` 仅计已确认无票；`W`（替票无效）仅当 Z>Y 时显示，否则该项省略。新增 `NoInvoiceAmount`、`VoidSubstituteAmount`、`TotalPayable` 等计算属性，`Refresh()` 时通知。复用 `AmountMath`。

- [ ] **Step 4: 编译 Desktop 验证通过**

Run: `dotnet build src/Reimbursement.Desktop -c Release`
Expected: 0 警告 0 错误（页签显示与汇总属性编译通过）。

- [ ] **Step 5: Commit**

```
git add src/Reimbursement.Desktop/ViewModels/MainViewModel.Purposes.cs src/Reimbursement.Desktop/MainWindow.xaml
git commit -m "feat(ui): 页签扩为三态并改名，底部汇总展示替票对冲"
```

---

## Task 8: 无票页签列表 + 编辑确认 + 预览 + 导入流程

**Files:**
- Create: `reimbursement-assistant/src/Reimbursement.Desktop/Models/NoInvoiceRow.cs`
- Create: `reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/MainViewModel.NoInvoice.cs`
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/MainViewModel.Runtime.cs`（`ImportAsync` 无票分支）
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/MainWindow.xaml`（无票页签的可编辑 DataGrid + 预览分支）
- Test: `reimbursement-assistant/src/Reimbursement.Desktop/Checks/NoInvoiceChecks.cs`（Task 11 补）

**Interfaces:**
- Consumes: `NoInvoicePayment`、`WorkerRequest.ImagesOnly`（Task 2）、三态页签（Task 7）
- Produces: `NoInvoicePayments` 集合、`SelectedNoInvoice`、确认命令（Task 9/10 依赖）

- [ ] **Step 1: 实现 NoInvoiceRow 模型**

新建 `NoInvoiceRow`（`ObservableObject`），属性：`Path`、`Sha256`、`Date`（DateTime?，可编辑）、`Category`（可编辑，下拉 Categories[1..]）、`Amount`（decimal，可编辑）、`Confirmed`（bool）、`Origin`、`FileName`、确认状态文案。确认按钮命令由 VM 提供（见下）。

- [ ] **Step 2: 实现无票 VM 逻辑（新 partial）**

新建 `MainViewModel.NoInvoice.cs`：`ObservableCollection<NoInvoiceRow> NoInvoicePayments`；`SelectedNoInvoice`；`ConfirmNoInvoiceCommand`（对当前选中行：校验日期属本月、金额>0 且精确到分、分类已选，通过则置 Confirmed=true 并 Refresh 汇总，失败给 Notice）；金额/日期/分类变更后置 Confirmed=false（需重新确认）。`NoInvoiceAmount` 仅求和 Confirmed 的记录。

- [ ] **Step 3: 导入流程**

在 `MainViewModel.Runtime.cs` 的 `ImportAsync`：当 `ActivePurpose==InvoicePurposes.NoInvoice` 时，调 `_worker.RunAsync(new("discover", dir, Inputs:paths, ImagesOnly:true))`，对返回的每个图片文件生成 `NoInvoiceRow`（Confirmed=false，金额 0，日期空，分类空），加入 `NoInvoicePayments`，选中第一条触发预览。非图片已在 Worker 静默跳过。

- [ ] **Step 4: 无票页签可编辑列表（XAML）**

在无票页签内容区放一个 DataGrid（与发票列表并列，按 ActivePurpose 切换可见），列：缩略图/文件名、消费日期（DatePicker 模板列）、消费大类（ComboBox 模板列）、金额（TextBox 模板列，右对齐）、确认状态、确认按钮、移除按钮。选中行 → 右侧预览区显示图片（`SelectedNoInvoice` 变化时，`LoadPreviewAsync` 增加分支：若选中的是 NoInvoiceRow 且是图片文件，直接 `BitmapImage` 加载本地路径显示，不走 Worker PDF 渲染）。

- [ ] **Step 5: 编译验证通过**

Run: `dotnet build src/Reimbursement.Desktop -c Release`
Expected: 0 错误。

- [ ] **Step 6: Commit**

```
git add src/Reimbursement.Desktop/Models/NoInvoiceRow.cs src/Reimbursement.Desktop/ViewModels/MainViewModel.NoInvoice.cs src/Reimbursement.Desktop/ViewModels/MainViewModel.Runtime.cs src/Reimbursement.Desktop/MainWindow.xaml
git commit -m "feat(ui): 无票页签可编辑列表、确认流程与图片预览导入"
```

---

## Task 9: 导出组合按钮 + 三模式 UI + 文件命名

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/MainWindow.xaml`（导出按钮改 SplitButton）
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/MainViewModel.cs`（ExportCommand 带参数）
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/MainViewModel.Runtime.cs`（`ExportAsync` 接受 mode，传无票数据，命名加后缀）
- 视情况: `App.xaml.cs`（导出对话框订阅处，把选择的 mode 传给 ExportAsync）

**Interfaces:**
- Consumes: 三态页签（Task 7）、`NoInvoicePayments`（Task 8）、`WorkerRequest.ExportMode/NoInvoicePayments`（Task 2）
- Produces: 三种导出入口

- [ ] **Step 1: 导出按钮改组合按钮**

把 `MainWindow.xaml` L122 的导出 `ui:Button` 改为 `ui:SplitButton`（仿 L74 导入按钮），主按钮文案「导出报销单」，Flyout 下拉三项：「导出已开票报销单」「导出未开票报销单」「导出全部报销单」，分别 CommandParameter 传 `invoiced`/`uninvoiced`/`all`。主按钮点击默认 `all`。

- [ ] **Step 2: ExportCommand 与 ExportAsync 支持 mode**

`ExportCommand` 改为带参数（`RelayCommand` 的 canExecute 不变，execute 取 `p as string ?? "all"`）。`ExportAsync(string target, string mode)`：构造导出 `selected`（发票）和 `noInvoices`（`NoInvoicePayments` 中 Confirmed 的转成 `NoInvoicePayment`），WorkerRequest 传 `ExportMode:mode, NoInvoicePayments:noInvoices`。`CanExport` 扩展为：有票已选 >0 或 无票已确认 >0。

- [ ] **Step 3: 文件命名加后缀**

`ExportAsync` 生成的目标文件名按 mode 加后缀：`invoiced`→`-已开票报销单`、`uninvoiced`→`-未开票报销单`、`all`→`-报销单`（保留现有不加时间戳的新建导出规则）。与现有「不覆盖模板/原件/历史单」校验保持一致。

- [ ] **Step 4: 编译 + 手动烟测**

Run: `dotnet build src/Reimbursement.Desktop -c Release`（0 错误）；本地运行导出三项，确认文件生成且命名正确。

- [ ] **Step 5: Commit**

```
git add src/Reimbursement.Desktop/MainWindow.xaml src/Reimbursement.Desktop/ViewModels/MainViewModel.cs src/Reimbursement.Desktop/ViewModels/MainViewModel.Runtime.cs
git commit -m "feat(ui): 导出改组合按钮，支持已开票/未开票/全部三模式与命名区分"
```

---

## Task 10: 历史回读恢复无票到 UI

**Files:**
- Modify: `reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/MainViewModel.Runtime.cs`（`ReadHistoryAsync`）

**Interfaces:**
- Consumes: `WorkerResult.NoInvoicePayments`（Task 5）
- Produces: 历史无票记录在 UI 恢复

- [ ] **Step 1: 实现回读恢复**

在 `ReadHistoryAsync`（L184-197）拿到 `result` 后，若 `result.NoInvoicePayments` 非空，清空现有 `NoInvoicePayments`，逐条生成 `NoInvoiceRow`（Confirmed=true，标记为历史/只读，金额日期分类来自回读），加入集合并 Refresh 汇总。空则不动。

- [ ] **Step 2: 编译 + 烟测**

用之前导出的含无票报销单重新导入，确认无票记录出现在无票页签且汇总正确。

- [ ] **Step 3: Commit**

```
git add src/Reimbursement.Desktop/ViewModels/MainViewModel.Runtime.cs
git commit -m "feat(ui): 历史回读恢复无票记录到界面"
```

---

## Task 11: WPF 自检覆盖（覆盖 Review Focus 4、6）

**Files:**
- Create: `reimbursement-assistant/src/Reimbursement.Desktop/Checks/NoInvoiceChecks.cs`
- Modify: 自检收集处（`SelfTests.cs` 或等价入口，注册 `NoInvoiceChecks.RunAsync`）

- [ ] **Step 1: 编写 NoInvoiceChecks**

仿 `SubstituteChecks.cs` 范式（实例化 MainViewModel，调方法，Assert），覆盖：
1. 三页签切换正常（PurposeIndex 0/1/2），无票页签空列表提示正确。
2. 导入图片生成待确认记录，不计入 `NoInvoiceAmount` 与导出；确认后计入（Review Focus 4）。
3. 金额≤0 / 跨月 / 未填分类时确认被拒，Notice 提示，仍不计入。
4. 底部汇总：替票>无票时显示「替票无效」项，替票≤无票时隐藏；总应付=有票+无票。
5. 导出组合按钮三项可用且参数正确。
6. **乱序操作（Review Focus 6）**：无票页签空状态下点导出不崩并提示；无票全未确认时点导出正确排除（不抛异常）；删除全部无票记录后 `NoInvoiceAmount` 归零、汇总正确；先切到替票页签再切回无票，已编辑未确认的字段不丢失；在无票金额为 0 时确认被拒。
7. **重复与并发防御**：同一图片重复导入不抛异常（生成两条独立待确认记录，由用户处理）；快速连点确认按钮不会重复计入。

- [ ] **Step 2: 注册自检并运行**

Run: `桌面端 --self-test`
Expected: 新增断言全部 PASS，现有自检无回归。

- [ ] **Step 3: Commit**

```
git add src/Reimbursement.Desktop/Checks/NoInvoiceChecks.cs <自检入口文件>
git commit -m "test(ui): 新增无票页签与替票对冲 WPF 自检"
```

---

## Task 12: 端到端验证 + 编译全绿 + 交付

- [ ] **Step 1: 三项目 Release 编译**

Run: 项目既有发布编译命令（三项目 Reimbursement.Core / Worker / Desktop）
Expected: 0 警告 0 错误。

- [ ] **Step 2: Worker 协议测试全绿**

Run: `Worker Mode=test`
Expected: 含无票协议在内全部通过，无回归（现有合成识别 48 项、替票 15 项、双引擎协议不退化）。

- [ ] **Step 3: 桌面端自测试全绿**

Run: `桌面端 --self-test`
Expected: 含新增 NoInvoiceChecks 在内全部通过。

- [ ] **Step 4: 端到端夹具（Review Focus 3）**

用真实图片（微信/支付宝截图）+ 真实发票合成任务，覆盖替票≤无票与替票>无票两种场景，分别执行三种导出，在 Excel 与 WPS 中打开验证：缩略图显示、双击打开、未开票/已开票布局与金额、交叉另存后回读。记录结果。

- [ ] **Step 5: 更新状态文档**

把本次验证结果写入 `已验证技术方案与状态.md`（保留原始结果，如实标注），并在版本规划中登记该功能。

- [ ] **Step 6: Commit（不推送，除非用户明确要求）**

```
git add -A
git commit -m "chore: 无票报销功能端到端验证通过"
```

---

## 自检（Self-Review）

- **Spec 覆盖**：§3 金额规则→Task1/7；§4 无票页签→Task8；§5 底部汇总→Task7；§6 数据模型→Task1/8；§7 导出三模式与布局→Task3/4/9；§8 历史回读→Task5/10；§9 校验→Task3/5/11；§10 测试→Task6/11/12；§11 不做事项已遵守（无 OCR、不逐笔匹配、不改 Invoice.Purpose 常量）。无遗漏。
- **Review Focus 覆盖**：1→Task3/6；2→Task4/6；3→Task4/12；4→Task1/8/11；5→Task3/6。全部钉住。
- **类型一致**：`NoInvoicePayment`、`AmountMath.*`、`WorkerRequest.NoInvoicePayments/ExportMode/ImagesOnly`、`OfficeJob.NoInvoices/ExportMode` 在各任务间命名一致。
- **比例**：计划长度与 spec 相当，以签名和断言为主，未抄写实现体，符合要求。
