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
