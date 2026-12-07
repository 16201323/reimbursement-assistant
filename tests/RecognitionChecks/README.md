# Recognition regression checks

Run on Windows with .NET 10 support and the existing PdfPig package. The fixture generator needs Python with PyMuPDF (`pymupdf`); this is a test-only dependency, never required by the application. Synthetic PDFs are marked as test material and written to ignored `artifacts/recognition-checks/`.

```powershell
$env:DOTNET_CLI_TELEMETRY_OPTOUT='1'
dotnet run --project tests/RecognitionChecks -c Release
```

For real developer samples, pass an external JSON array. Never commit real invoice files, extracted texts or case catalogs.

```json
[
  {"Path":"C:/private/example.pdf","Number":"26300000000000000001","Category":"住宿费","Amount":100.00,"Date":"2026-12-07","TaxNumber":"91340102MAKN8GLW7H","Buyer":"测试购买公司","Error":null},
  {"Path":"C:/private/missing-tax.pdf","Number":null,"Category":null,"Amount":0,"Date":null,"TaxNumber":null,"Buyer":null,"Error":"购买方税号"}
]
```

```powershell
dotnet run --project tests/RecognitionChecks -c Release -- C:/private/cases.json
```

The runner checks every case and writes `results.json`, returns nonzero on any failure, and exercises the same production parser source. A passing sample run does not establish general recognition accuracy. An optional `--layout <pdf>` diagnostic prints glyph coordinates; keep that output private.

发布EXE的外部14票标注检查、错误导出拦截及可选Excel/WPS回读流程：

```powershell
python tests/RecognitionChecks/verify_worker.py artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe C:/private/cases.json artifacts/recognition-published --template assets/templates/reimbursement-template.xlsx
```

该协议脚本针对本次14票开发批次核对13成功、1缺税号失败及5767.72元；替换批次时须同步修改独立预期，不能据此扩大识别率结论。

0.2.9同源回归共48项合成/业务检查；带外部14票时共62项。自动缺购方仍失败，人工补录允许通过公司/月份/重复等重新校验，原始空值必须保留。人工结果不能计入自动成功数。

人工纠正协议使用前面生成的测试PDF。Office流程需要本机已安装Excel和WPS，原生另存辅助程序由此测试项目构建，未指定`--resave-helper`时不执行四种交叉保存：

```powershell
python tests/RecognitionChecks/verify_corrections.py artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe artifacts/recognition-checks artifacts/correction-final assets/templates/reimbursement-template.xlsx --real-cases C:/private/cases.json --resave-helper tests/RecognitionChecks/bin/Release/net10.0-windows/RecognitionChecks.exe
```

带本次外部样本和另存辅助程序时共27项；输出各任务请求、结果、工作簿和`summary.json`。另存调用独立Office实例并关闭自建实例，不操作用户已有窗口。不要同时运行多组Office回归。

实际WPF草稿编辑与保存测试（需先生成夹具）：

```powershell
$p = Start-Process artifacts/release/preview/ReimbursementAssistant-0.2.9-win-x64.exe -ArgumentList '--correction-test "artifacts/recognition-checks" "artifacts/correction-ui-final"' -WindowStyle Hidden -Wait -PassThru
$p.ExitCode
```

输出14项检查及界面截图。截图是自动驱动的实际控件渲染，不代表全部人工交互验收。结果范围及最终EXE摘要见[0.2.9验证报告](../../docs/recognition-validation-0.2.9.zh-CN.md)。
