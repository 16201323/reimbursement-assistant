# 财务平台「报销单处理」扩展：无票截图核验 + 防篡改金额重算 + 打印增强

## 一、背景与目标

财务平台「报销单处理」当前只处理「已开票」sheet 的发票 PDF：导入 → 提取内嵌 PDF → 识别票面 → 展示发票明细 → 导出/打印 PDF。

本次扩展目标：
1. 支持任意形态的报销单：纯有票、纯无票、两者都有。
2. 准确识别发票与无票截图的状态。
3. **所有金额由系统重新识别/计算得出，不信任报销单单元格里填的数字**（防篡改）：发票金额读嵌入 PDF 票面；无票金额以 `CW_NOPAY` JSON 为准（不做截图 OCR），并用 JSON 记录的截图 Sha256 校验嵌入图片是否被替换。
4. UI 增加「无票截图明细」面板与金额展示（金额从底部移到左侧列表）。
5. 打印支持截图、批量打印与打印参数设置（单双面、横竖、纸张等）。

## 二、用户确认的决策（需求边界）

| 决策点 | 结论 |
|---|---|
| 替票如何区分 | 已开票 sheet「总计」行**以上**的发票 = 正常有票；「总计」行**以下**的 = 替票（总计行后直接是替票，无额外小标题行） |
| 无票金额来源 | 以 `CW_NOPAY` JSON 金额为准，**不做截图 OCR** |
| 无票侧防篡改 | 校验 JSON 记录的每张截图 Sha256 与实际嵌入图片 hash 是否一致，不一致标异常 |
| 金额差异处理 | 识别值与报销单单元格值不一致 → 高亮提示，**不阻断**导出/打印 |
| 左侧金额展示 | 方案 A：主行显示总应付+截图数，行内展开条显示 5 项金额明细 |
| 右侧面板 | 两者都有时用标签页（发票明细 / 无票截图明细）；只有一种时直显对应面板 |
| 无票截图状态口径 | 含金额差异状态：已验证 / 截图异常 / 金额差异 |
| 打印范围 | 成套打印，可切换 全部 / 仅发票 / 仅截图 |
| 截图导出 | 支持（与发票 PDF 导出并列） |
| 底部金额栏 | **取消**，金额全部移到左侧列表 |

## 三、现状分析（改造前）

**现有链路**（[FinanceViewModel.cs](file:///D:/Work/诚纬公司/诚纬公司报销单整理助手/reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs) + [FinanceOperations.cs](file:///D:/Work/诚纬公司/诚纬公司报销单整理助手/reimbursement-assistant/src/Reimbursement.Worker/FinanceOperations.cs)）：
- `finance-scan`：扫描 xlsx/zip/rar/文件夹，合法性判定要求「含已开票 sheet + 含 OLE 附件」。
- `finance-extract`：只提取「已开票」sheet 的 OLE 内嵌 PDF；**已保留每张 PDF 的行列位置**（`InvoiceLayout.Anchor` → `Sources` 中 `R{row}C{col}`）。
- `finance-recognize`：`Invoices.Parse` 批量识别 PDF。
- `finance-export`：导出 PDF 到文件夹。
- 打印：[PrintService.cs](file:///D:/Work/诚纬公司/诚纬公司报销单整理助手/reimbursement-assistant/src/Reimbursement.Desktop/Services/PrintService.cs) 用 PDFium 把 PDF 页渲染为位图 → 单次 `PrintDocument` 作业；方向按页面宽高自动判；**无单双面设置，不支持图片**。
- UI：左侧列表（文件/PDF数/状态/操作）+ 右侧发票明细；无金额汇总、无截图面板。

**可复用能力**：`WorkbookPackage.ReadNoInvoiceMeta`（读 `CW_NOPAY` JSON）、`InvoiceLayout.Anchor`（行列定位）、`AmountMath`（对冲计算）、主程序导出无票时的 OLE 嵌入逻辑（反向即为提取逻辑）。

## 四、设计

### 4.1 Worker 端

#### 4.1.1 合法性判定放宽与形态检测（`IsValidReimbursement`）

改为：xlsx 可打开 **且** 含「已开票」**或**「未开票」任一 sheet 即合法；两者都无则拒绝（原因分层返回）。
检测结果在 `WorkerResult` 回传形态标记 `HasInvoiced` / `HasNoInvoice`（`DiscoveredFile` 扩展字段或 `Meta` 字典），供 UI 驱动面板适配。

#### 4.1.2 `finance-extract` 扩展

保持一次调用完成全部提取，输出分三类：
- **正常有票 PDF**：已开票 sheet 中 `Row < totalRow` 的 OLE 对象。
- **替票 PDF**：已开票 sheet 中 `Row > totalRow` 的 OLE 对象。
- **截图图片**：未开票 sheet 的 OLE 嵌入图片（提取原始图片字节 + 行列位置 + Sha256）。

**总计行定位**：解析已开票 sheet XML，扫描所有行找首个单元格文本含「总计」的行号 `totalRow`（不区分列，避免模板列调整失效）。找不到 `totalRow` 时全部 PDF 视为正常有票、替票为 0，并记录一条 `Warning`（不阻断）。

**截图提取实现**：复用 `WorkbookPackage` 的 OLE 读取链路（与 `ReadOlePdf` 同级，新增 `ReadOleImage` 从 Ole10Native 包提取图片原始字节，或直接取 `xl/media/` 下的图片部件——以主程序导出时的嵌入方式为准，实现时核对待测模板确认）。每张截图输出为 `DiscoveredFile`，`Sources` 含 `R{row}C{col}`，`Sha256` 为图片字节哈希。

#### 4.1.3 新增 `finance-summarize`：金额重算 + 差异核验

输入：报销单路径。输出 `FinanceSummary`：
```
InvoicedAmount    正常有票合计（Invoices.Parse 正常票 PDF 价税合计）
SubstituteAmount  替票合计（Invoices.Parse 替票 PDF 价税合计）
NoInvoiceAmount   无票合计（CW_NOPAY JSON 金额合计）
VoidSubstitute    max(替票 - 无票, 0)     —— AmountMath 纯计算
TotalPayable      有票 + 无票             —— AmountMath 纯计算
Discrepancies     差异项列表（见下）
ScreenshotIssues  截图异常列表（Sha256 不匹配的截图序号+原因）
```

**差异对比**（高亮用，不阻断）：
- 读取报销单单元格中填报的「有票合计」「替票合计」「无票合计」（具体单元格坐标：实现时解析真实模板确定，优先按「总计」行金额列与未开票末尾对冲行定位；定位失败则跳过差异对比、不报错）。
- 与系统识别值逐项对比，差值超过 `BusinessRules.MoneyEquals` 容差（按分）的记入 `Discrepancies`，含字段名、单元格值、识别值、差值。

**截图校验**：`CW_NOPAY` JSON 中每条记录的 `Sha256` 与提取到的对应截图实际 hash 比对，不一致记入 `ScreenshotIssues`（疑似截图被替换）。JSON 中无对应记录或截图多余/缺失也记入。

> 说明：无票金额信 JSON 是用户明确决策。无票侧唯一防篡改手段是截图 Sha256 校验——若报销单被篡改了 JSON 金额但截图未换，金额无法被本系统证伪（这是接受的权衡，因截图 OCR 不可靠）。

#### 4.1.4 `finance-export` 扩展

支持导出图片：`Inputs` 可为 PDF 或图片路径；图片按 `序号_日期_类别_金额` 命名导出到目标子文件夹的 `截图/` 子目录。

### 4.2 Desktop 端

#### 4.2.1 数据模型扩展

`FinanceReimbursementRow`（[FinanceViewModel.cs:448](file:///D:/Work/诚纬公司/诚纬公司报销单整理助手/reimbursement-assistant/src/Reimbursement.Desktop/ViewModels/FinanceViewModel.cs#L448)）新增：
- `int ShotCount` / `string ShotCountText`
- `bool HasInvoiced` / `bool HasNoInvoice`（驱动右侧标签页可见性）
- `FinanceSummary? Summary`（5 项金额 + 差异标记，行内展开绑定）
- `List<DiscoveredFile>? ExtractedShots`
- `List<NoInvoicePayment>? NoInvoiceMeta`（来自 JSON，供截图明细展示日期/类别/金额）
- `bool HasDiscrepancy` → 总应付列高亮

新增 `FinanceShotRow`（无票截图明细行）：序号、付款日期、费用类别、金额、状态（已验证/截图异常/金额差异）、状态颜色、图片路径、Sha256、操作（预览/打印/导出）。

`WorkerResult` / `DiscoveredFile` 可能需扩展字段承载形态标记与分类结果——优先用现有 `Meta` 字典或新增属性，避免 breaking change。

#### 4.2.2 左侧列表（方案 A：主行 + 行内展开）

`FinanceWindow.xaml` 左侧 `DataGrid`：
- 主行列：勾选 / 文件·来源 / PDF数 / **截图数** / 状态 / **总应付** / 操作
- `RowDetailsTemplate`：展开条横排显示 5 项——有票报销 ¥x ｜ 无票报销 ¥x ｜ 替票 ¥x ｜ 替票无效 ¥x ｜ 总应付 ¥x
- 有差异的项文字标黄/标红；纯无票单的有票/替票显示「—」
- 总应付列：`HasDiscrepancy` 时高亮

#### 4.2.3 右侧明细面板

`TabControl`（仅当 `HasInvoiced && HasNoInvoice` 时显示标签栏；否则隐藏标签栏直显单个面板）：
- **发票明细**（现有，保留）：新增「分类」列标注 正常/替票（取自提取时的分类）。
- **无票截图明细**（新增）：序号、付款日期、费用类别、金额、状态、操作（预览/打印/导出）。
- 选中报销单时：若已提取则直接展示；未提取则触发懒加载提取 + summarize。

#### 4.2.4 打印扩展

**`PrintService` 统一管线**：抽象「打印页」为位图来源——PDF 页（PDFium 渲染）与截图图片（直接加载）都归一化为 `Bitmap`，在同一个 `PrintDocument` 单次作业里逐页绘制（复用现有 `PrintPage` 缩放居中逻辑）。

**新增 `PrintOptions`**：`PrinterName`、`Copies`、`Duplex`（单面/长边/短边，映射 `PrinterSettings.Duplex`）、`Landscape`（自动/纵向/横向，覆盖现有按宽高自动判）、`PaperSize`（A4/Letter/自动）、`Range`（全部/仅发票/仅截图）、`ShotLayout`（每张单独一页/每页拼 2 张/每页拼 4 张）、`Separator`（每份报销单之间分页）。

**打印设置弹窗**（新窗口或 `PrintDialog` 扩展）：点打印按钮弹出，确认后调 `PrintService.PrintAsync` 重载（接受 `PrintOptions` + 图片路径列表）。批量打印 = 选中多份报销单 → 收集所有页 → 一次作业 → 进度条 + 取消。

截图拼图：`ShotLayout` 非「单页」时，把多张截图按网格排版到同一页位图（留白边距、标注序号），再送入打印管线。

#### 4.2.5 截图导出

「导出所选报销单」时，若该单有截图，在子文件夹下建 `截图/` 目录导出图片（复用 `finance-export` 扩展）。按钮文案保持「导出所选报销单的发票 PDF」还是改为「导出所选报销单」——实现时确认，倾向改为后者以覆盖截图。

### 4.3 错误处理

- 所有异常中文化（现有 `UserMessage.From` 机制）。
- 形态检测失败、总计行找不到、JSON 解析失败、截图 hash 不匹配：均记为警告/异常状态展示，**不阻断**该单其余操作。
- 取消操作沿用现有 `CancellationTokenSource` 机制。

### 4.4 测试（`FinanceChecks` 扩展）

覆盖：
1. 三种形态解析：纯有票、纯无票、两者都有 → 形态标记正确。
2. 替票分类：构造含「总计」行的测试单 → 正常票/替票分类正确；无总计行 → 全部归正常、替票为 0、有警告。
3. 金额汇总：已知票面金额的测试单 → 5 项金额计算正确（含 AmountMath 对冲）。
4. 差异标记：篡改单元格金额 → `Discrepancies` 非空。
5. 截图校验：替换截图 → `ScreenshotIssues` 非空。
6. UI 断言：列表显示截图数与总应付、右侧标签页在单种时隐藏 / 双种时显示、行内展开 5 项金额（参考现有 `FinanceChecks` 的窗口级断言模式）。

测试数据：用现有测试报销单（`EngineChecks` 中的模板路径）构造；纯无票形态可能需新增测试样本。

## 五、验收标准

1. 导入纯有票 / 纯无票 / 两者都有的报销单，均能正确识别形态并展示对应面板。
2. 替票按「总计」行正确分类；无总计行时降级不报错。
3. 5 项金额由系统重算，篡改单元格金额后列表/明细正确高亮差异。
4. 截图 Sha256 被替换时正确标异常。
5. 左侧列表显示截图数与总应付，行内展开显示 5 项金额；纯无票单有票/替票显示「—」。
6. 右侧面板：双种用标签页、单种直显。
7. 打印支持发票 + 截图成套打印，参数（单双面/横竖/纸张/份数/范围/排版）生效；批量打印一次作业完成。
8. 截图可导出。
9. self-test 全量回归 0 FAIL。

## 六、不做的事（YAGNI / 明确排除）

- 不做截图 OCR 金额识别（用户决策：无票金额信 JSON）。
- 不做金额差异阻断（只高亮）。
- 不改报销单模板格式、不改主程序导出逻辑。
- 不做远程模板同步（模板随 EXE 内嵌，已有机制）。
- 不做打印预览界面（先直打；如需预览后续迭代）。

## 七、实现时需核对的开放细节（写代码前确认，不阻塞 spec）

1. 未开票 sheet 截图的嵌入方式（Ole10Native 包 vs `xl/media` 直接部件）——以真实模板为准，决定 `ReadOleImage` 实现。
2. 「总计」行的金额列坐标、未开票末尾对冲行坐标——用于差异对比读取单元格值；定位失败时降级跳过差异对比。
3. `DiscoveredFile` 扩展形态标记的承载方式（新增属性 vs `Meta` 字典）——以不破坏现有契约为准。
