# 报销单代填工具 · Reimbursement Assistant

Windows 本地报销整理工具，采用 C# / .NET 10 / WPF / WPF UI。导入电子发票 PDF、ZIP 或文件夹，核对、勾选后导出包含 PDF 原件的月度 Excel 报销单。

当前版本：0.3.2（stable 通道）。支持异常票人工纠正及购方信息补录、住宿消费日期确认，修改留痕并重新校验；提供财务平台（报销单处理、年终奖/劳务报酬/水利基金测算、税收分类编码查询）。扫描件OCR和发票联网验真不在范围内；99.9%整票正确率尚未通过独立验收。完整人工验收矩阵、实体打印及新版真实航空票验收尚未完成，详见本版[发布说明](docs/release-notes-0.3.2.md)与[验证记录](docs/validation.md)。

## 下载与运行

从本仓库 Releases 下载 [0.3.2 Windows x64 正式版](https://github.com/16201323/reimbursement-assistant/releases/download/v0.3.2/-0.3.2-win-x64.exe)。本地打包文件名为 `诚纬报销单批量代填助手-0.3.2-win-x64.exe`；GitHub 页面显示中文资产标签，但下载时会把文件名规范化为 `-0.3.2-win-x64.exe`，下载后可按需改回中文名。无需另装 .NET；导出需要 Excel 或 WPS 桌面版，首次运行会释放本地依赖缓存。本次变更见 [0.3.2 发布说明](docs/release-notes-0.3.2.md)。

![主界面演示](docs/images/main-window-demo.png)

## 财务平台

启动页「财务专用」登录后进入财务工作台（运行内免重登、业务窗口单例），当前提供五张入口卡片：

- **报销单处理**：导入已生成的报销单（xlsx），提取内嵌发票 PDF，识别票面并展示明细，支持批量导出与打印。
- **年终奖个税测算**：输入全年收入与扣除额，比较单独计税与并入综合所得两种方式。
- **劳务报酬测算**：劳务报酬所得个税计算。
- **水利基金测算**：水利建设基金计算。
- **商品税收分类编码查询**：内置 4719 条编码基线，支持编码/名称/简称/同义词模糊搜索、大类筛选、双击复制编码；数据来源为国家税务总局税收分类编码表（快审计整理发布），仅供参考，开票以电子发票服务平台为准。

### 报销单处理扩展（0.3.2）

在「报销单处理」基础上扩展（已通过桌面自检与 EngineChecks 全量验证，实体打印效果留待现场验证）：

- 支持纯有票 / 纯无票 / 两者都有三种形态；无总计行的已开票 sheet 记警告但不中断。
- 金额由票面与 JSON 元数据重算，不读取单元格填报值；单元格金额被篡改时高亮差异，但不阻断导出与打印。
- 提取未开票 sheet 内嵌截图并按 Sha256 校验，截图被替换时标「截图异常」。
- 列表显示发票数、截图数与总应付，行内展开 5 项金额；右侧标签页按形态显示发票明细 / 无票截图明细。
- 统一打印管线，PDF 与截图走同一次打印作业，支持单双面、方向、纸张、范围与截图排版参数。
- 导出目录按 `目标/报销单/发票` 与 `目标/报销单/截图` 结构化组织，同名自动加后缀防覆盖。

本轮 UI 优化：

- 复选框列冻结（`FrozenColumnCount=1`）并删除重复分隔条，防止首列被裁切。
- 列表移除「PDF数」「截图数」两列，移至行展开区顶部显示。
- 「状态」列改为形态合并标签（有票 / 无票 / 替票按需拼接）；修复导出时截图被误当 PDF 的问题。
- 右侧两个标签页美化（圆角卡片样式），标签增加图标。
- 工具栏重组为「批量导出」「批量打印」两组 SplitButton，打印带范围预设并锁定。
- 行展开可切换：点击行展开，再次点击同一行收起。

## 源码目录

```text
src/
  Reimbursement.Desktop/   主界面、MVVM、任务交互与更新
  Reimbursement.Core/      数据合同、配置与业务校验
    Config/settings.default.json
  Reimbursement.Worker/    PDF/ZIP、PDFium、Office 导出与历史回读
assets/templates/          空白报销模板
scripts/                   构建发布脚本
third-party/               随附第三方许可
artifacts/                 本地生成的程序和日志（Git忽略）
```

Worker 源码共享编译到发布 EXE，通过 `--worker` 入口在独立进程执行。运行时仅打包一次，保留任务隔离、取消与超时保护。

## 构建

需要 Windows 和可构建 .NET 10 的 SDK。首次还原 NuGet 依赖需要网络。

双击根目录 `build.cmd`，或执行：

```powershell
./scripts/Publish.ps1
```

Release 文件生成在 `artifacts/release/`，同时生成 `SHA256SUMS.txt`。原始构建产物和日志位于 `artifacts/publish/`、`artifacts/logs/`。更新发布前应先关闭对应输出目录正在运行的程序。

## 配置

修改 `src/Reimbursement.Core/Config/settings.default.json` 后重新打包，配置会嵌入 EXE。公司只能在此文件预写，不提供运行时公司编辑入口；公司列表以随包配置为准。

本仓库按项目维护者要求保留实际预置公司资料。运行时其他用户偏好存放于 `%LOCALAPPDATA%/Chengwei/Reimbursement/settings.json`，日志位于同级 `Logs` 目录。在线更新地址和 RSA 公钥未配置时不联网检查更新，不影响报销。

## 验证与边界

[项目需求](docs/requirements.zh-CN.md) · [架构](docs/architecture.md) · [验证记录](docs/validation.md) · [0.3.0 发布说明](docs/release-notes-0.3.0.md)

本机开发样票及实际 Excel/WPS 路径已验证，不代表所有版式或办公软件版本通过。独立识别率验收集、干净 WPS-only 环境、真实在线更新服务器及完整极端异常验收尚未完成。

真实发票、报销结果、运行日志和历史研究目录不上传至本仓库。第三方许可见 `third-party/THIRD-PARTY-NOTICES.txt`；本项目自身目前未另行指定开源许可证，公开托管不自动授予额外授权。


在线更新仅接受正式版；测试版不进入自动更新候选。导入主按钮选择PDF/ZIP/RAR，右侧箭头导入文件夹。压缩格式仅ZIP/RAR。维护者发布流程见[更新与发布说明](docs/updates.zh-CN.md)。
