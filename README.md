# 报销单代填工具 · Reimbursement Assistant

Windows 本地报销整理工具，采用 C# / .NET 10 / WPF / WPF UI。导入电子发票 PDF、ZIP 或文件夹，核对、勾选后导出包含 PDF 原件的月度 Excel 报销单。

当前本地版本：0.2.12 功能测试版。支持异常票人工纠正及购方信息补录、住宿消费日期确认，修改留痕并重新校验。扫描件OCR和发票联网验真不在范围内；99.9%整票正确率尚未通过独立验收。

## 下载与运行

历史发布包从本仓库Releases获取；本次0.2.12为本地Preview，文件位于`artifacts/release/preview/ReimbursementAssistant-0.2.12-win-x64.exe`，未上传。Windows x64上直接运行，无需另装.NET。导出需要Excel或WPS桌面版；首次运行会释放本地依赖缓存。当前结果见[0.2.9验证报告](docs/recognition-validation-0.2.9.zh-CN.md)。

![主界面演示](docs/images/main-window-demo.png)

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

[项目需求](docs/requirements.zh-CN.md) · [架构](docs/architecture.md) · [验证记录](docs/validation.md)

本机开发样票及实际 Excel/WPS 路径已验证，不代表所有版式或办公软件版本通过。独立识别率验收集、干净 WPS-only 环境、真实在线更新服务器及完整极端异常验收尚未完成。

真实发票、报销结果、运行日志和历史研究目录不上传至本仓库。第三方许可见 `third-party/THIRD-PARTY-NOTICES.txt`；本项目自身目前未另行指定开源许可证，公开托管不自动授予额外授权。


在线更新仅接受正式版；测试版不进入自动更新候选。导入主按钮选择PDF/ZIP/RAR，右侧箭头导入文件夹。压缩格式仅ZIP/RAR。维护者发布流程见[更新与发布说明](docs/updates.zh-CN.md)。
