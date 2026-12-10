# Validation status

## 2026-12-08 · 0.2.21 Long monetary fields (local Preview)

RuleVersion2026-12-08.1. Total line now requires a complete anchored label/net/tax pattern rather than exact text left of an inferred amount boundary. Captured full totals preserve currency signs/leading digits. Body amounts and taxes prefer complete monetary tokens by their right edges; ambiguous candidates fail. Existing two-decimal, line/control sums and net+tax=gross checks remain unchanged, as do company/month rules.

TDD source original Tianjin1185000invoice failed before and passes after (net1150485.44,tax34514.56,gross1185000).13positive/negative checks pass: real original, million, long body, long tax, commas, small, bad gross/item/tax, duplicate/missing totals, excess precision and overlapping unit-price/amount refusal. Initial synthetic unit-price overlap was diagnosed and retained as a negative fixture, not silently admitted. Existing62synthetic/real checks zero failures;19worker protocol checks; all-project Release0warnings/errors and full desktop self-test exit0. Final single-file13parser checks plus company guard pass. Evidence artifacts/long-amount-20261208/red/,diagnostic/,final/,package/,protocol/,regression.txt,state-checks.txt. Original PDF unchanged; parsed company remains the removed institute, not eligible for Chengwei export.

LocalPreview0.2.21EXE74196588bytes,SHA256B7C5C57CA63C0BB2B6F8C8D06470F4D7092665B3D0B5FD8A918486C95232ACE6. No GitHub push/publication; stable remains0.2.20. ExistingNETSDK1244publish warning retained. Sample coverage is not an independent10000-invoice99.9%acceptance or universal layout guarantee.

## 2026-12-08 · 0.2.19 No repeated old-error popup after successful export

Reproduced a real export with one eligible invoice and one failed/excluded invoice: output succeeded, but End() raised IssuesChanged again merely because historical Issues remained. End now accepts showExistingIssues (default true); only the successful-export completion passes false. Existing records remain available through manual error details, and Report/new export failures retain notification behavior.

TDD real-worker regression: old behavior failed the successful-export notification assertion; fixed source and final single-file package pass all6checks (initial import error notification, blocked problem invoice, real successful export, no repeated notification, retained old records, new failure notification). Source Release0warnings/errors, full self-test exit0. Evidence artifacts/export-notification-20261208/red/,green/,package/,state-checks.txt,publish-result.txt. No recognition/dedup/workbook-content changes.

Local0.2.19Preview EXE74,194,164bytes,SHA2561794279C6744470779CACE5832FF429232AC952ED4A78C66C7712C6FD33B0838. Not uploaded toGitHub; existingNETSDK1244publish warning remains. Notification-flow validation does not extend accuracy or Office compatibility acceptance.

## 2026-12-08 · 0.2.18 Failed-PDF dedup, company removal and single-sheet exports

Implemented the previously investigated gap: background discovery computes SHA256; failed rows retain hash and original recognition error. Whole-task hash ledger includes failed records, fixes original import ownership across purposes/renaming/batches and duplicate correction permissions. Invoice-number dedup/conflict checks remain after parsing/correction. Retry-failure now replaces stale successful data and revalidates, so retry cannot hide duplicates. Original-owner removal still does not promote copies. Removed the research-institute company from defaults and updated configuration checks.

New exports contain only 已开票; delete other sheets on the copied workbook, preserve style resources but do not reinsert 未开票 XML or its shared strings. Write footer directly without inserting two rows, remove A:F fill, freeze first row only. An old WPS workbook conversion exposed a missing ySplit despite native COM FreezePanes; retained failing stderr and fixed by normalizing pane XML after export. Source files remain unchanged. Legacy dual-sheet inputs and new single-sheet history both work.

Evidence artifacts/refinement-20261208/: TDD company/dedup/retry and old-layout failures; final13actual failed-invoice/config assertions; full self-test exit0/state29of29;15substitute UI checks;29two-engine protocol checks;27capacity/correction/cross-save/tamper checks; independent layout checks for single sheet, frozen first row, no footer fill and unchanged below-footer marker after month adjustment; both legacy Office inputs converted and reread. Final single-file self-test,13dedup, layout/export/history and14engine/config checks exit0. Malformed early test-fixture failures and subsequent corrected-namespace/ordered-cell/shared-string/whitespace test fixes preserved separately; these are not claimed as product fixes. Latest legacy WPS conversion artifact is corrected; original failing stderr remains in legacy/wps-convert.stderr.txt.

Local0.2.18Preview:74,192,927bytes,SHA25627EDA6A132F0F2C88CC26655D74C6DAEE534F55227819EB6C521339A1427BA9B. Not uploaded. Publish retainsNETSDK1244warning; no independent10,000-invoice99.9%, clean WPS-only or broad Office compatibility acceptance claimed. Earlier investigation and unbilled-sheet-preservation records below describe historical behavior superseded by this user-approved change.

## 2026-12-08 · Failed-invoice correction/dedup investigation (unfixed)

Read-only C# probe reproduced the user's85CNY restaurant PDF sequence: monthly parse fails, first substitute corrected becomes eligible, second substitute corrected becomes duplicate; counted85once. Failed rows carry Data=null and Revalidate excludes them, so only a successful parse/correction registers invoice identity and first-row ownership. Failed imports currently lack a PDF-hash duplicate layer: this is a gap in whole-task deduplication, not a completed acceptance case. Also reproduced two duplicate substitute rows when a monthly row already owns identity, or when an earlier eligible substitute is removed and two duplicates remain (no promotion). These are conditional explanations, not proof of the earlier user's unrecorded operation. No production logic or release changes. Evidence and limits: [investigation](duplicate-correction-investigation.zh-CN.md), artifacts/duplicate-explanation-20261208/.

## 2026-12-08 · 0.2.17 Cached preview tab switching (local Preview)

Reproduced with two real PDFs in an actual offscreen WPF window: six purpose switches created six additional preview worker jobs and new image instances; mean preview-ready411.70ms (setter12.43–222.90ms). Reason: SelectedInvoice always called LoadPreviewAsync, which cleared the image and started a fresh isolated renderer, even for a previously displayed page. No repeat recognition was involved.

Added per-task LRU frozen-image cache keyed by full path, file length, modification ticks and page, with64MiB pixel budget. Warm hits replace the current image without launching workers or clearing the preview. First views retain isolated PDF rendering, while PNG reading/decoding now runs on a background thread; generation checks still reject outdated results. Reset/shutdown clears the cache. File metadata is checked before reuse and again after rendering, not a substitute for export's PDF hash verification.

TDD: original runtime reproduction failed (6repeat jobs) and cache-boundary checks initially failed compilation because the cache type was absent; evidence artifacts/preview-switch-20261208/red/. After fix, dev mean5.48ms with0repeat jobs/same image instances; final single-file mean6.05ms with0repeat jobs. Final package also passed file-change invalidation, cache budget/page isolation/clear, and new-task cache reset checks. Source Release0warnings/errors; full self-test exit0, existing15substitute UI integration checks exit0. Preserved outputs in green/, package/, state-checks.txt, ui-checks.txt and publish-result.txt. This is a two-document local observation, not a guaranteed switching latency for all machines or large lists.

Local EXE artifacts/release/preview/ReimbursementAssistant-0.2.17-win-x64.exe,74,189,268bytes,SHA256734653D755B684729AC1076C3672C7FDAF3AF53E3BD779009AEEBB0E1A808579. Not uploaded toGitHub; existingNETSDK1244publish warning retained. No new recognition/Office compatibility acceptance claim.

## 2026-12-08 · 0.2.16 Purpose tab styling (local Preview)

MainWindow.xaml now uses 50px-minimum-height, 156px-minimum-width purpose tabs, 16px semibold labels and 22px native Fluent calendar/receipt icons. Selected tabs use teal fill, inactive tabs use a quiet outlined surface; keyboard-focus and disabled states remain visible. Removed the repeated list title, aligned import/errors beside the tabs. Shared-preview and purpose bindings unchanged. Header host uses a horizontal StackPanel to avoid TabPanel trimming custom item margins.

Release build: 0 warnings/errors; full self-test exit0 (29/29 state checks plus existing layout/interaction checks); inspected actual 1440/1000 screenshots, no header clipping. Evidence: artifacts/purpose-tabs-20261208/. Local0.2.16 EXE74,182,217bytes, SHA256 C1A208872973457DF43B74D755E0B55FE6661DD00F11F405173211C425B41FA3. Not uploaded to GitHub; existing NETSDK1244 publish warning remains. This UI-only change does not constitute new recognition or Office compatibility acceptance.

## 2026-12-08 · 0.2.15 Company substitute invoices (local Preview)

Implemented monthly/substitute list tabs with shared current WPF PDF preview, import recognition and whole-task deduplication including history. Substitute invoices require the current reimbursement month and company, and allow correction only while recognition failed. Export supports either side empty after UI confirmation, separate monthly/substitute totals, payable SUM formula, one PDF per cell across the substitute row, column expansion, correction notes and historical role recovery by anchors.

Validation: all-project Release build 0 warnings/errors; state checks red26/29 to green29/29, full self-test exit0; 15 actual WPF integration checks; 29 Excel/WPS protocol checks; 27 expanded-capacity/corrected-substitute/cross-save/tampered-amount checks; two old workbook reads; 48 existing synthetic recognition checks with zero failures. Final single-file EXE self-test and 15 UI checks exit0; final EXE mixed export/history checks pass for Excel and WPS. Evidence, first-run failure and limitations: [substitute validation](substitute-invoices-validation.zh-CN.md), artifacts/substitute-20261208/. One initial expanded export returned Access denied; preserved without claiming a root-cause fix, clean stable-fixture rerun passed. Publish retains existing NETSDK1244 extraction-mode warning.

Local Preview EXE: artifacts/release/preview/ReimbursementAssistant-0.2.15-win-x64.exe, 74,181,716 bytes, SHA256 B93C4338D7E9ADA3AEA1A58AB8AA89D89E66D9CEE2EB6D18CD805FDF64E9F467. Not uploaded to GitHub. No independent 10,000-invoice/99.9%, clean WPS-only or broad Office compatibility claim. Pre-existing Desktop packages.lock.json changes preserved unchanged.

## 0.2.11 required correction fields and navigation guard (latest)

Unified correction labels; eight mandatory fields disable Save when missing/invalid, backed by save-entry validation. Switching invoice during correction raises a modal-warning event and retains preview/draft. New worksheet notes use the correction label while accepting old labels for deduplication. Final EXE passed 38 UI/state assertions, 27 correction/Office protocol checks and self-test. [Evidence and limits](correction-validation-0.2.11.zh-CN.md).


## 0.2.10 compact corrections and worksheet notes (latest)

Compact inline labels/two-column editing, dark dropdown, category-ordered subtypes, merged goods/rail names and legacy correction compatibility implemented. Reasons append to date-matched notes with invoice numbers, preserving existing rich text/formulas and deduplicating multiline reasons. Fixed mixed-bold DBNull during Office append. 62 parser regressions, subtype专项, final 27 correction/Office checks, 16 UI checks and self-test passed; four rich/formula Office cases passed. [Detailed evidence](correction-validation-0.2.10.zh-CN.md).


## Full functional/performance test run (2026-12-07)

A fresh 0.2.9 run passed 62 parser checks, 27 ordinary protocol checks, 27 correction/Office checks, 14 WPF correction checks, existing desktop self-test and four supplemental archive/config groups. Thirty isolated worker measurements averaged 0.608 seconds, P95 0.702 seconds; maximum sampled worker RSS 113.33 MiB. No SLA acceptance is implied. AC-22 requires all-category selection while implementation/tests select current category: unresolved requirements discrepancy. Full acceptance remains incomplete. See [test cases](full-test-cases-0.2.9.md) and [test report](full-test-report-0.2.9.md). Raw evidence: `artifacts/full-validation-20261207/`.


## 0.2.9 manual correction and stricter identity checks (2026-12-07, latest)

Missing buyer name/tax ID still fails automatic recognition, but both may now be manually supplied and revalidated against the selected company. This supersedes the 0.2.8 restriction. The inline editor preserves drafts on error, cancels without changes, and retains original blanks, failures, reasons and revision history. Eligibility is called “可报销”. Lodging defaults to issue date minus recognized nights/days (missing means one), with an explicit inference label and manual date correction. Multiple invoices require independent complete structures; associated original-invoice numbers no longer imply multiple invoices.

62 same-source checks passed (48 synthetic/business plus 14 real invoices). The final single-file EXE passed 27 ordinary protocol checks and 27 correction protocol checks, including Excel/WPS export, history, append, and all four combinations of native Excel/WPS resaving. Workbook-linked Custom XML survives native part renaming; PDF hashes and correction records are revalidated on read/export. Actual WPF correction checks passed 14/14; desktop self-test exited 0 with 26/26 state checks and 11 local HTTP update fixtures.

Local Preview: `artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe`, 74,172,925 bytes; SHA256 `07F6F09882D2AC1CD4991C65EB4CB879E721EAC4AE1E6635781C7EB1899D808A`. Publish retains the existing NETSDK1244 warning. Detailed evidence and boundaries: [0.2.9 validation](recognition-validation-0.2.9.zh-CN.md). This does not establish 99.9% accuracy or broad Office compatibility; no release was uploaded. Earlier sections are historical.

## 0.2.8 structured recognition (2026-12-07, historical)

Buyer name and buyer tax ID are both mandatory, superseding earlier optional-tax checks. Recognition now positively verifies railway/general invoice structures and separates item-table extraction from category rules. Unknown structures, insufficient evidence and conflicting item rules fail explicitly; route addresses and seller names cannot enter the classifier. PDFium text extraction handles the observed railway CID-font incompatibility in PdfPig without OCR or modifying originals. Export reparses original files and reconciles their hashes and business fields.

50 developer checks passed (36 synthetic/business checks and 14 external real cases). The real batch yielded 13 accepted invoices totaling CNY5767.72; the CNY85 invoice with a blank buyer tax ID was correctly rejected. The final EXE passed 27 protocol checks, including five invalid-export guards and Excel/WPS new/read/append/read flows. Existing desktop self-test exited 0. Solution Release build: 0 warnings/errors; single-file publish retained the existing NETSDK1244 compatibility-mode warning.

Detailed evidence, artifact hash and remaining scope limitations: [recognition validation](recognition-validation-0.2.8.zh-CN.md). This is a local Preview, not an uploaded release or independent 99.9% acceptance. Earlier validation below describes older implementations and does not override the new required-buyer policy.

Version 0.2.0, Windows x64 functional preview, 2026-12-07.

The English-layout source tree was rebuilt successfully. The release executable is 73,019,894 bytes (73.02 MB), SHA256 259BDB489C19CA2A128882A1FFFCA291E2CD908E1157C6695D093C40F7A25210. This exactly matches the preceding UI-interaction release, confirming that directory organization did not change its executable content.

The rebuilt release passed --self-test and the existing real-PDF integration check. Self-test covers 20 state rules, company/month locking, selection/filtering, protected historical rows, confirmation-based removal, WPF layouts/animation, mixed file/folder importing, large currency display, PDF refitting and offline update signature checks. The independent update helper path and executable hash are also checked in the single-file build.

Existing developer validation covered Excel and WPS creation, append and original-PDF extraction; corrupt historical totals and malformed PDF/ZIP cases were rejected. No real invoice fixtures or exported workbooks are included in Git. Standalone --integration-test requires an external local invoice catalog and is not reproducible from public source alone.

Run the UI self-test on Windows after publishing:

```powershell
$p = Start-Process 'artifacts/publish/win-x64/Chengwei.Reimbursement.Desktop.exe' -ArgumentList '--self-test' -Wait -PassThru
$p.ExitCode
```

Self-test logs may be located in the .NET single-file extraction cache. Exit code zero means the checks passed. Optional --capture renders clearly labeled demonstration layouts; it does not certify all native mouse/keyboard interactions.

Not accepted: 99.9% recognition on an independent labeled dataset; clean WPS-only machines; broad Office/version compatibility; real update-server installation/rollback; every exceptional resource scenario. PDF recognition is local and is not authenticity verification.

## 0.2.1 UI and archive changes (2026-12-07)

The key-information header and anomaly description use warning/error colors. Recognized values remain dark. The toggle uses a fixed vector chevron and an invariant white background. Summary shows selected, eligible (including selected) and excluded (including eligible unchecked) counts.

The custom WPF import window was removed. Both import buttons use Windows IFileOpenDialog, with a native additional button to import selected items including directories, or the current directory when nothing is selected. The standard dialog Open button opens directories for navigation. COM creation, options, event subscriptions and customization passed an automated interface check. An actual desktop test was stopped by the user's physical Escape key before full selection/confirmation could be verified; native mixed-selection behavior is not claimed as manually accepted.

SharpCompress 0.50.12 is used in the isolated worker, without requiring installed WinRAR. Actual RAR, ZIP, 7z, TAR and TAR.GZ fixtures passed extraction and original-PDF hash comparison, including the final published executable. XZ/BZip2 and other declared formats depend on library support and have not been independently exercised in this run. Encrypted archives require prior decryption; damaged archives report isolated errors. Tests use local ignored artifacts, never public invoice fixtures.

Before these changes, the revised black-field test failed on the old UI. After changes: Release build 0 errors/0 warnings, 20 state checks, WPF layouts, native COM interfaces, information formatting and preview refitting passed in the development build. The final 0.2.1 package is 74,116,682 bytes (74.12 MB). SHA256: 0A34E375F3618DD087D7AFEC9E767A901598C4C590240B0A540D45F9872F4818. UI self-tests were not rerun after the user's Escape interruption; final headless archive checks passed. Full recognition accuracy and Office compatibility limitations remain unchanged.

## 0.2.2 stable-only updates and native folder import

Current default build channel is Preview. The UI identifies the current channel but offers only stable online updates. GitHub prereleases/drafts and preview manifests are rejected independently. Schema-v2 signatures bind version, asset URL, SHA256, architecture and channel. Release metadata/tag, repository asset path and digest are checked. HTTPS redirects are restricted to GitHub official hosts; body reads time out, downloads can be cancelled, and partial files are removed. Install checks write permission, waits for the old process, atomically replaces the EXE, runs a no-window health probe and waits for the new UI ready marker; failures restore the old bytes and restart the old application. Failure details are shown on the restored app's next startup.

Research sources and the maintainer workflow are documented in updates.zh-CN.md. The earlier custom COM import dialog was replaced with Fluent SplitButton + Microsoft.Win32.OpenFileDialog/OpenFolderDialog. Main click imports PDF/ZIP/RAR; the arrow offers folder import. Drag/drop still accepts folders and files. Archive detection is restricted to actual ZIP/RAR streams as well as supported filename extensions.

Validation performed: existing 20 state checks, WPF layout and preview animation checks passed in the development build; 11 local HTTP update fixtures passed, covering stable discovery/download, prerelease/draft exclusion, preview-manifest exclusion, missing assets, version mismatch, signature/digest failures, cancellation, no stable release and HTTPS downgrade refusal. Final package also passed the headless protocol checks, publisher signature verification (preview correctly not eligible), and update health probe. An invalid executable install in ignored temporary files failed and restored the original bytes. ZIP/RAR import passed; 7z/TAR were rejected. Tests and private signing keys remain outside tracked source.

Live checks: the anonymous GitHub API returned HTTP403 rate limiting, handled without offering updates; the maintainer-authenticated API confirmed HTTP404 for the latest stable release because only prereleases exist. No token is shipped in the application. A stable release was not fabricated/promoted just for testing. Actual folder-selection UI and full successful replacement/restart were not manually accepted: desktop testing was stopped by the user's Escape key. They remain review items, not claimed completed acceptance. Office and 99.9% recognition boundaries are unchanged.

Local Stable-channel build and publisher manifest signature verification also passed; it was not published as a formal release. ZIP/RAR extracted PDFs matched the original SHA256; a 7z renamed to .zip was rejected.

## Startup window restyle and single-window flow

The startup window now uses the program-wide name 报销单批量代填助手 in its title bar and the same dark theme resources as the main window, restyled per the approved mockup: header title with subtitle, two cards with icon chips (document-add / folder), a lock hint before the fixed company/month note, folder icon on the 选择报销单 button and arrow icons on the action buttons. App startup now shows only the startup window; the main window is created hidden and shown only after a choice is made, and 返回启动页 hides the main window while the startup dialog is open. Closing the startup window exits the program (the closing path shuts the worker down). Demo mode keeps the old direct-to-main behavior.

Validation: Release build 0 warnings/0 errors; full --self-test suite passed (26/26 state checks plus XAML/layout/update/interaction checks). A live run confirmed the process exposes exactly one visible window (the startup window, title 报销单批量代填助手) before a choice is made; a window capture verified the dark theme, unified title and icon chips (artifacts/startup-verify.png, DPI-clipped). Home-click hiding behavior was reviewed but not manually driven end-to-end.


## 2026-12-07：0.2.12列表与缺项提示

纠正后通过校验的票显示“纠正/可报销”，仅改变显示文字，资格状态保持原逻辑。文件列权重1.45→2.1，费用列1→0.8，金额152→112px，状态116px；首列表头留空。保存允许点击检查，缺项一次列出，仍禁止提交。本项纠正UI回归通过，新增多缺项及纠正状态断言；自检进程退出1，现有采集日志无对应失败原因，未计为通过。证据artifacts/list-final2；尚需继续定位自检异常。程序0.2.12，SHA256 EECB7C63165ECF9AA257E9500148B1251A0432DFCE221F1C4991BAF8BF66BCBE。


后续定位：自检失败为旧LayoutChecks硬编码金额列>=140px，与新要求112px冲突，已将检查下限同步为105px。最终包SHA256=BDFF795944BD3D56460D2B78418CA6FC4C038C3D8495E587B62F2B767B9C8E42；此前退出记录保留。


## 2026-12-07：发票金额金融口径判等优化（最新，未发布）

按金融行业金额口径统一判等与写入边界，最小改动、不改识别行为与既有错误文案：

- `Core/Contracts.cs`：新增 `BusinessRules.MoneyEquals`（双方先按分 `MidpointRounding.AwayFromZero` 舍入再精确比较，替代 epsilon 容差）；`Validate` 增加“金额须精确到分”，超过两位小数（如 1.005）判“金额异常”。
- `Worker/Office.cs`：每日分类金额写入 COM `Value2` 前显式按分舍入再转 double；月度总计勾稽改用 `MoneyEquals`（“原件金额与月度汇总不一致”文案不变）。
- `Worker/WorkbookVerifier.cs`：删除本地 epsilon `MoneyEquals`，每日分类/每日小计/月度合计三处改调 `BusinessRules.MoneyEquals`。
- `Worker/WorkerOperations.cs`：历史回读四处 `1e-8` 容差改 `MoneyEquals`（每日金额/每日小计/月度分类合计/总额，错误文案不变）。
- `Worker/RecognitionCorrections.cs`：`Inspect` 降级草稿说明追加“价税合计为降级提取，未经明细勾稽，保存时以重新识别结果为准”。
- `Worker/RecognitionInvoices.cs`：`Money()` 仅补 fail-closed 中文注释，严格两位小数正则与抛错行为不变。
- `Desktop/Views/InvoiceCorrectionEditor.xaml`：价税合计输入框加 ToolTip 提示须与原票一致；`IsReadOnly` 绑定不变，保持可编辑以免阻塞降级/补录流程。
- `Worker/EngineChecks.cs`：新增 6 项断言（5 项 MoneyEquals 分级判等 + 1 项 Validate 精确到分），计数文案 6→14。

验证（本轮原始证据 `artifacts/money-standard-20261207/`）：TDD 先红后绿——运行红灯“金额精确到分”（退出1）、编译红灯 CS0117，实现后绿灯。Core/Worker/Desktop/tests 四项目 Release 构建均 0 警告 0 错误；Worker `Mode=test` 14/14 退出0；桌面 `--self-test` 45 PASS/0 FAIL 退出0；62 项同源回归 0 失败（48 合成/业务 + 14 真实票，13 张 5767.72 元）；`verify_worker.py` 27/27（Excel/WPS 新建/回读/追加）；`verify_corrections.py` 27/27（含四组交叉另存）；`--correction-test` 40 PASS/0 FAIL 退出0。`RuleVersion` 保持 `2026-12-07.3`，识别正则与既有错误文案未改。

边界：未重新打包单文件 EXE、未 bump 版本号（仍 0.2.12）、未上传 GitHub。金额判等改为按分舍入后精确比较，不放宽识别 fail-closed 规则；降级标注仅提示，保存仍以重新识别勾稽为准。本轮为本机既有样例回归，不构成 99.9% 独立验收、干净 WPS-only 或广泛 Office 版本兼容结论。

最终0.2.12对齐新列宽检查后桌面自检退出0，纠正UI回归40项通过；必填不完整时允许点击检查，一次提示缺项，仍不应用纠正。

## 2026-12-09：财务模块布局与流程修复，0.2.24 本地预览（未上传）

用户确认采用启动页右上方“财务专用”按钮，弹窗登录并选择功能。移除启动页底部两段文字，恢复两个宽卡片；财务业务窗口全局单例，本次运行登录有效。报销处理页统一使用主窗口的青绿 SplitButton 与 NativeImportDialog（XLSX/ZIP/RAR、多选文件夹），批量工具栏独立于左右表格，支持分栏调整；年终奖页重排输入、结果和有界滚动拆分表。

崩溃根因：本机日志 20:07:50、20:12:47 均记录 CommonDialog.ShowDialog(Window owner) 抛 InvalidOperationException，调用来自 FinanceViewModel.PickAndImportFilesAsync。原代码使用隐藏的 Application.MainWindow 作 Owner，且异常从 async void 命令冒出。现传入可见 FinanceWindow，文件、文件夹、导出选择框均使用该 Owner，命令边界记录错误并提示。

同步修复：不同报销单提取PDF使用同一extract_0001.pdf等名字互相覆盖（改为每次提取独立目录）；导入即提取PDF并展示张数；导出无需先识别、导出前SHA256复核、同名目录追加后缀；选择统计和按钮状态刷新；取消异常向外传播、停止后续阶段；单行打印先确认打印机和份数；打印读取失败不再静默跳过、无效指定打印机不再偷偷改用默认机；纸张方向提前在QueryPageSettings设置。保留本轮开始时既有的去重和抗占用拷贝改动。

年终奖修复：先合并工资和奖金，再减全年扣除额，避免工资未用完扣除额时多算税；两方案同税额不再错误推荐A；负数、文本解析失败、decimal溢出显示输入提示并隐藏结果；多税率明细显示实际税率组合。

验证与证据（artifacts/finance-refinement-20261209/）：
- 年终奖新增用例先红（Compare(0,0,0,0,50000).TaxMerge应为0，旧代码1500），修复后Worker通过；首次红灯结果见本次工具执行记录，后续同名result已由绿灯覆盖，未把重建记录冒充原始红灯文件。
- Desktop Release构建0警告0错误。单文件发布保留既有NETSDK1244兼容提取警告。
- 开发版、最终单文件EXE完整 --self-test 均退出0；最终记录published-self-test.txt。含既有状态、更新、主窗、财务窗口及PDFium渲染自检。
- 新增 --finance-test：开发版和最终单文件EXE均20项通过，最终原始结果published/workflow.txt。实际打开并取消原生文件/文件夹框，验证隐藏主窗与正确Owner；真实WPS 2025-07与Excel 2026-04两份报销单，验证独立缓存、重复导入、未识别导出、全部导出PDF SHA256、同名目录、单行打印确认事件、识别、取消扫描、源文件只读，以及奖金扣除/同额/负数/溢出。
- 截图已检查启动页、财务登录/功能选择、发票表、年终奖两方案及总包拆分，证据screenshots/；截图发票数据为合成演示，不代表真实增值税票UI验收。git diff --check通过。

产物：artifacts/release/preview/ReimbursementAssistant-0.2.24-win-x64.exe，74,241,786字节，SHA256 E9F63B6828E7F6698FA140F647B77192984CAE2CDFBDFF241E7DC6A965FCFE25。仅本地Preview，未提交、未推送、未上传GitHub，线上版本不变。

边界：本轮未提交实际物理打印作业，打印清晰度、方向、份数及连续出纸仍待现场实测；验证了设置事件和PDFium渲染，不等同整条真机打印验收。未做万票准确率、广泛Office版本兼容或所有资源异常验收。窗口退出保活修复经代码检查，未单独做真实进程生命周期自动化验收。

## 2026-12-09：财务平台返回、单票操作及占用提示，0.2.25 本地预览

用户补充要求已落实：启动页高度650→570，财务入口使用青绿主按钮；登录成功后解除平台Owner并关闭启动窗，财务平台新增“返回启动窗口”。统一ApplicationNavigation供程序启动、员工返回和财务返回使用。已登录再次进入免重登，财务业务窗保持单例；业务页的“财务平台”按钮能实际打开平台，不再以关闭窗口冒充返回。

报销单列表行级Tooltip/无障碍名称明确为“导出该报销单的全部发票 PDF”“打印该报销单的全部发票 PDF”；批量按钮同为蓝色主按钮，文字明确为所选报销单的发票PDF。右侧每票新增预览、导出、打印三个图标，单票导出支持识别失败票，使用SaveFileDialog并核对缓存SHA256，临时文件写完后原子替换目标；缓存校验失败保留既有目标。单票打印先弹设置确认，仅携带该PDF全部页面，取消不提交打印。

占用处理：共享读写锁可正常读取；独占锁在界面标“文件占用”并警告关闭Excel/WPS后重新导入，未进行识别；普通导入错误标“导入失败”。Worker仅将Win32共享/锁冲突32/33判为占用，不把任意IOException误判占用；缓存使用CreateNew，禁止源/缓存同路径，失败只删除本次创建的缓存副本。

“报销单_202612_正常.xlsx”消失疑问：本轮只读搜索最初在发票pdf/测试专用-全/12月发票找到同名文件及13张导出PDF；随后用户明确确认是自己剪切到常用路径。没有执行恢复、移动或删除该用户文件，不归因为程序删除。仍增加源文件保护回归。

验证原始证据：artifacts/finance-platform-20261209/。
- 占用状态先红：red/workflow.txt保留旧代码独占锁仍标“异常”的失败；修复后开发版final-development/workflow.txt和最终单文件published/workflow.txt均29项通过。
- 实际打开取消原生文件/文件夹框；共享锁导入、独占锁提示与解除占用重试；独立缓存、重复导入、批量导出hash、单票导出hash、缓存校验失败保留旧文件、失败票原件导出；单票打印实际打开确认框并取消（不提交打印）；任务清理后源xlsx仍存在且SHA256不变。
- 最终单文件完整 --self-test --capture退出0，published-self-test.txt含新增5项真实WPF交互：登录关闭启动窗且平台独立、平台保活、业务单例、实际返回启动窗、免重登再次进入关闭启动窗。Worker Mode=test 32项通过（worker/job.json.result.json）。
- 发布包截图screenshots/已检查启动页、财务平台与发票操作列，批量按钮在已选状态同色同尺寸；演示票为合成数据，不声称真实税率正样本UI验收。
- Desktop Release构建0警告0错误；Publish日志artifacts/logs/20261209-211947/publish.log保留既有NETSDK1244提取兼容警告；git diff --check通过。

产物：artifacts/release/preview/ReimbursementAssistant-0.2.25-win-x64.exe，74,247,406字节，SHA256 4B990E9C296382200B3970AEA7C31EFDD0B74599466E1731F042A4BA1C995C3D。仅本地Preview，未提交、未推送、未上传GitHub。

边界：本轮没有实际物理打印作业，未声称真机清晰度/方向/连续出纸验收；占用测试为开发机FileStream共享/独占锁模型，不等同所有WPS/Excel保存竞争条件。未做万票正确率、广泛Office版本或全部资源异常验收。

## 2026-12-09：财务平台重开主题、美化与PDF四段命名，0.2.26 本地预览

用户反馈关闭平台后从报销处理页重开出现白底、文字不可见。代码缺口：FinanceAccessWindow重建时未显式同步WPF-UI深色主题，内容Grid没有独立背景，依赖可能由FluentWindow改变的Window背景。补充“关闭后重开+模拟浅色状态”回归先失败（theme-red.txt），随后在构造前及Loaded/Activated显式恢复Dark，根Grid独立Canvas背景；静态窗口引用清理绑定具体实例，重复打开恢复最小化状态。此证据证明主题状态变化路径的缺口与修复；未把模拟浅色当作用户现场所有触发因素已穷尽。

平台重做为760×490双功能卡片，分离登录卡片与功能入口，沿用现有蓝/青绿令牌，保留键盘焦点及hover反馈。返回启动页移到右上角，员工主窗同名返回按钮增加同款ArrowLeft24和间距。发票明细类型显示为普票/专票/铁路/其他，底层完整类型不改变。

财务导出PDF统一：序号_发票号码_销方名称_总金额.pdf，序号至少两位、金额InvariantCulture两位小数、非法文件字符转下划线、同名自动避让。新FinancePdfNames用于批量/单票；PDF提取结果携带可选FinanceMetadata供单票命名，旧协议字段仍可省略。命名元数据仅为辅助，不修改既有报销识别资格。销方按票面销售区域或明确单位字段提取，与购方区分；无法确认写“未知销方”等，绝不由购方或固定公司推测。失败票也独立尝试明确票号、销方、小写金额。

真实47.69元增值税发票输出名称：01_26932000002065022896_宁波得力电子商务有限公司_47.69.pdf，见metadata-real.json。现有铁路夹具能读到票号/220.00元但没有可靠销方字段，文件名明确未知销方；部分不支持夹具仍可能未知金额，不声称所有票字段完整。

证据目录artifacts/finance-polish-20261209/：
- theme-red.txt保留主题回归红灯；self-test.txt为开发版绿灯。最终EXE --self-test --capture退出0，published-self-test.txt含7项导航检查：实际登录/返回/免重登/单例、浅色状态后重开、从业务窗连续关闭重开平台三次背景及入口正常。
- 开发与最终单文件 --finance-test 各31项通过，published/workflow.txt：新增批量四段名称和单票同源检查；保留占用、缓存、PDF SHA256、单票确认取消及源文件只读等既有回归。
- RecognitionChecks 51项0失败（recognition.txt），含新增销方/购方隔离及失败票命名字段测试。Worker Mode=test 32项通过（worker/job.json.result.json）。
- 已检查最终包screenshots/中的平台登录/功能、明细简称和按钮截图；界面发票示例为合成数据。
- Desktop Release编译0警告0错误；单文件Publish保留既有NETSDK1244兼容提取警告，日志artifacts/logs/20261209-215508/publish.log；git diff --check通过。

最终本地EXE：artifacts/release/preview/ReimbursementAssistant-0.2.26-win-x64.exe，74,253,753字节，SHA256 BD307507DE6A615A561D2CD3ED7EAA2367CC3A6A060E7E26B3DD1D6B44DD0979。未提交、未推送、未上传GitHub，线上不变。

边界：本轮无实际物理打印作业；命名辅助提取不是新增票种识别/真伪查验，缺字段明确未知。不代表独立万票正确率或广泛Office版本兼容验收。

## 2026-12-09：年终奖界面统一及指定工作簿只读审计

用户要求页签删除“两”字、切换页风格与整体一致，并核对财务专用/工资年终奖测算表（含总包拆分，3 页签）.xlsx。界面已改为“年终奖方案”，沿用全局深蓝/青绿与字体；横向完整圆角页签、移除空错误提示占位与结果滚动区默认外框，金额输入右对齐，拆分明细自适应列和细分隔线，禁用字符串占比排序。FinanceChecks截图等待Dispatcher空闲与DataGrid列宽完成，避免延迟渲染截图空白。

验证：Desktop Release构建0警告0错误；--self-test --capture退出0，已检查两页真实WPF截图。原始记录artifacts/bonus-ui-audit-20261209/。本轮未打包发布，未改Core或ViewModel计算算法，工作区其他在途改动保留。

审计结论：不是严格按该工作簿实现。表格包含25比例+6临界点共31候选，程序仅25；比例奖金表格取整元/程序分；表格先截零工资税基再加奖金，与其“奖金使用剩余扣除”说明冲突，程序先合并收入扣除；中间税额舍入时点、并列最优标记也不同。25组输入以原始公式独立Decimal求值并对比实际C#输出，保留完整公式和JSON证据，源工作簿SHA256前后不变。示例总包200000/保险36000/专项24000：表格奖金36000、税2960；程序奖金33333.33、税3146.67，多税186.67。详见docs/bonus-logic-audit.zh-CN.md。独立求值非Excel/WPS原生重算，不代表税务政策、全部输入或全部Office兼容验收。

## 2026-12-09：财务平台功能卡片内容居中

按用户截图要求，仅调整FinanceAccessWindow.xaml两张功能卡：图标水平居中、标题与两行说明居中、入口文字与箭头组合居中；保持原有垂直居中、配色、尺寸和点击行为。Desktop Release构建0警告0错误，现有--self-test --capture退出0，真实截图已检查。证据：artifacts/finance-card-center-20261209/（build.txt、state-checks.txt、财务平台.png）。未重新打包或发布。

## 2026-12-09：财务发票预览弹窗支持滚轮缩放与拖动

用户要求参考整理报销单的发票预览交互。根因：PdfPreviewControl原来只有ScaleTransform按钮，没有滚轮/拖动事件；Fit仅设100%。本轮在原控件接入与InvoicePreview一致的滚轮每格8%缩放、左键捕获与滚动偏移平移；缩放限制2%–400%，保留缩放按钮和翻页。图像Stretch=None，按视口与48px边距计算适应比例；初次加载/切页自动适配、适应模式下窗口变化重新适配，手动缩放后保持用户比例。滚动条不拦截其原有操作，失去捕获/卸载/关闭时释放拖动状态。

验证按TDD保留原始记录：artifacts/finance-preview-20261209/red/state-checks.txt明确失败“财务预览滚轮向上应放大”，随后green/build.txt为Release构建0警告0错误，green/state-checks.txt完整自检退出0。新增PdfPreviewChecks使用真实WPF控件、合成大尺寸页和原生鼠标按键/位置验证滚轮方向、上下限、实际适应窗口、双向拖动偏移、释放捕获与窗口缩放；再生成两页PDF经真实Worker渲染，验证下一页、新页图像、返回第一页缓存及按钮缩放。自检恢复鼠标位置，不提交打印任务。现有主界面与财务回归通过。

范围：合成页和自生成PDF交互验证，不代表全部真实票型/高DPI组合验收。本轮未重打包、未发布，原PDF和业务计算未改动。

## 2026-12-09：新增劳务税费与安徽水利基金工具——政策核对和设计阶段

已只读读取水利工作簿全部五页，保留公式清单与SHA256（438ABAA8A0602E7A0545677895EAFCE9D2948FE74B375471214F149E131DA3F8）于artifacts/finance-tax-tools-20261209/。查验2026年第28号、2026年第10号、2018年第61号、财税2016年12号、皖财综2022年299号和2026年196号等官方来源。截图只有劳务输入区，不含完整结果公式，不声称逐格还原。

发现：水利台账“减征90%”应为按90%征收；划型需考虑适用行业营业收入/资产指标；当期销售额免征判断与认定计费基数不得混同（安徽公开收费清单列上年收入口径）；台账固定费率并未全表联动、申报额与实缴文案混用、零申报汇总判空、固定2026优惠跨期风险。拟用四入口、两个独立窗口、Core独立算法，水利测算/台账/检查/政策页，沿用现有风格与会话生命周期。设计docs/superpowers/specs/2026-12-09-finance-tax-tools-design.md待用户确认，尚未实施功能代码或运行新功能测试，未打包发布。

## 2026-12-09：劳务税费及安徽水利工具实施完成（本机开发版）

此前同日“政策核对与设计阶段”由本条更新：用户确认按真实政策实现，并要求独立政策弹窗及政府下载链接；功能代码现已完成。本轮未打包、未发布，未改年终奖算法，保留工作区其他在途修改。

### 劳务报酬测算

Core/LaborTaxCalculator.cs：decimal分项按分、1%/3%及1000元门槛、三项附加及减免、允许扣除税费单列、一般劳务20/30/40%预扣、已缴不重复代扣、实际转账与最终净到手分别展示。按VAT/附加跳变分段反算并同源回代，扫描分舍入邻域取满足目标的最低合同价。界面支持服务/扣缴方式、付款日期、目标净额或合同价、累计销售额与已确认税费；范围外要求明示税费，不自动把“不扣缴”当免税。日期按电脑当天默认，规则覆盖2026-11-01至2027-12-31，范围外不默算。

### 安徽水利测算与台账

Core/WaterFundCalculator.cs：免征判断销售额与本期认定基数独立；主体0.6/0.4‰、月10万/季30万含等号优先免征、2026中小微0.9、2027不延续。UI四页签对应测算、申报台账、22项检查、政策参数。按公司年度JSON保存、原子替换与备份，零与空分别处理，申报额/实缴额分开、月季重叠拒绝、历史快照不被未来参数变更悄悄重算；损坏文件和已打开后的外部变更均禁止覆盖。新记录计费基数及依据必填，避免将当期销售额或上年全年收入直接重复代入。

### 政策弹窗和政府下载

两个独立可滚动弹窗分别说明适用条件、期限与本表修正，并提供政府原文、文件下载、复制链接。链接仅允许HTTPS政府域名。实测三项HTTP 200：2026年第28号附件application/pdf且PDF文件头；皖财综2022年299号、2026延续文件政府文本下载application/msword且attachment文件名.doc（官网自身为HTML格式Word文本下载，不冒称原生docx/PDF）。其余无独立附件的提供政府原文，由网站下载或浏览器打印保存。证据download-links.json。未把仅政府域名检查称为全部外链永久有效验收。

### 界面及复用

四卡片工作台沿用深蓝/青绿、内容居中；登录保持760×490紧凑，登录后900×800展示四卡；两个业务窗复用FinanceSession/RelayCommand/ObservableObject/DesignTokens，新增TaxTools共享样式、TaxFormViewModel字段校验和结果复制。业务窗单例和返回平台延用现有流程。

### 验证证据

artifacts/finance-tax-tools-20261209/：
- red/core-build.txt保留新API缺失的编译红灯；green/core.txt：80项独立期望/边界/反算断言通过。
- green/desktop-build.txt：Release构建0警告0错误。
- green/state-checks.txt：最终完整--self-test --capture退出0，共87条PASS；新测试覆盖非法输入清空旧结论、正反算/已缴/范围外、2026/2027、月季切换/免征、台账保存恢复/空零/差一分/重复期/损坏及外部变更、检查恢复、政策窗口/链接来源、单例/保活和最小窗口。
- red/quarter-switch.txt与quarter-diagnostic.txt保留真实WPF月切季回写-1导致结果不可用的失败；修正仅忽略列表切换时的无效过渡索引，最终index=3、payable=0验证通过。
- screenshots/已逐张检查四入口、紧凑登录、两个测算页、台账/检查、两个政策弹窗、最小窗口。截图台账为合成演示，不是实际申报记录。
- 源水利xlsx SHA256前后仍为438ABAA8A0602E7A0545677895EAFCE9D2948FE74B375471214F149E131DA3F8；git diff --check通过。

边界：未替用户认定中小微或实际计费基数，未直接提交税务申报；未做所有真实凭证组合、所有高DPI/多显示器或税务机关端实报验收；新政策需更新当前核验版本。台账当前为本地JSON，不包含新增Excel导入导出需求。未将此次测试称为独立税务合规认证、万票识别或Office兼容验收。

## 2026-12-09：0.2.27 正式发布完成

源码提交a2e96555450639ab7e64cd201cc28eee35b82044已推送main；GitHub v0.2.27为Stable/Latest，非草稿、非预发布。EXE74294724字节，SHA256 9B9FFB7AC9C529FF04122182586AFC8D5E742C8DEEF8ECF06F166D1911DBC276；EXE、SHA256SUMS.txt与签名update-manifest.json三资产均uploaded，远端EXE摘要及字节数与本地一致。最终正式单文件--self-test退出0，88条PASS；清单公钥验签通过。证据artifacts/published-0.2.27-checks.txt、artifacts/release-0.2.27-build.txt和artifacts/logs/20261209-234811/。发布链接https://github.com/16201323/reimbursement-assistant/releases/tag/v0.2.27 。不扩展此前税务、真实票型或物理打印验收范围。

## 2026-12-10：0.2.28 正式发布完成

源码提交688ecf9b1763fe4ab218f8c4364890519aa8da34已推送main；GitHub v0.2.28为Stable/Latest，非草稿、非预发布。EXE74615618字节，SHA256 8D234DA890C3F6E4ECBA20E877F2C474EA1CBF55FF918DA200E3BCAE2E603163；EXE、SHA256SUMS.txt与签名update-manifest.json三资产均uploaded，远端EXE摘要及字节数与本地一致。最终正式单文件--self-test退出0；清单公钥验签通过。发布链接https://github.com/16201323/reimbursement-assistant/releases/tag/v0.2.28 。不扩展此前税务、真实票型或物理打印验收范围。
