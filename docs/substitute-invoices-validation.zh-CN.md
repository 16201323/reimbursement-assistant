# 公司替票验证记录 · 2026-12-08

本次在正式英文工程实现，不修改旧“源代码”工程。新增用途字段、用途页签及统计，沿用当前 WPF 列表、PDF 预览、识别/纠正及全局发票集合。Office 导出按用途分离每日明细和替票行，历史从附件锚点恢复用途。原件重新识别和摘要核验、纠正记录、备注与未开票页保留继续有效。

## 已完成验证

- Release 全部项目构建：0 警告、0 错误。
- TDD 失败证据：新增状态断言在旧实现报告 ActivePurpose/EmptySideWarning 缺失（26/29）；旧 Worker 不识别用途，未知用途未被专门拒绝。证据 `artifacts/substitute-20261208/red-state.txt`、`red-worker/`。
- WPF 状态自检：29/29，无失败；完整 `--self-test` 退出0，包括既有窗口布局、交互、更新校验等检查。
- 真实 WPF 替票集成：15 项通过。包括跨页签全局重复与定位、选择隔离、金额拆分、单侧空提示条件、正常住宿替票只读、识别失败纠正、保存前禁止切换、保存后用途保留及恢复只读、复用同一预览控件。
- 双引擎基础协议：29 项通过，覆盖 Excel/WPS 各自混合、仅月度、仅替票的新建/回读/追加，重复用途及未知用途拒绝。
- 扩列与边界协议：27 项通过。13 张真实票＋1 张人工补录合成票作为替票，超过原12个附件位置触发扩列；Excel/WPS 均可回读，四组跨软件另存用途和人工纠正记录完整；替票合计或应发缓存篡改为0.01均拒绝。
- 两个旧版无替票区域 Excel/WPS 工作簿均可回读，每份2张恢复为月度报销。
- 原合成识别回归48项，0失败。真实票另外在替票协议中逐张重新识别，不更改识别规则版本2026-12-07.3。
- 保存并检查1440/1000宽度实际WPF截图；宽窗口同屏PDF核对，窄窗口沿用现有列表/PDF切换。

原始证据统一在 `artifacts/substitute-20261208/`，包括 `worker/`、`edges-final/`、`legacy/`、`ui-checks.txt`、`green-state.txt`、`recognition-regression.txt`、截图及发布结果。首次 `edges/` 扩列试跑返回 Access denied，已保留原请求/失败结果；随后运行旧请求时合成票因另一轮识别回归重建而摘要变化，被正确拦截。停止重建夹具后在独立 `edges-final/` 完整通过；未将首次失败删除或宣称已定位其根因。

## 交付与边界

本地0.2.15 Preview单文件 EXE，尚未上传GitHub。产物 `artifacts/release/preview/ReimbursementAssistant-0.2.15-win-x64.exe`，74,181,716字节，SHA256=`B93C4338D7E9ADA3AEA1A58AB8AA89D89E66D9CEE2EB6D18CD805FDF64E9F467`。最终包 `--self-test`、15项 `--substitute-test` 均退出0（见 published-state-checks.txt、published-ui-checks.txt）。发布构建保留既有NETSDK1244单文件兼容解包警告，普通Release构建0警告0错误。用户原有packages.lock.json改动保留，发布前后文件摘要一致。

当前验证仅限本机已安装Excel/WPS及已有样例，不代表独立10000票99.9%准确率、干净WPS-only或广泛Office版本兼容验收。页签只隔离列表操作，不隔离查重、公司月份锁定和任务进度。全局查重范围为当前任务及所读历史工作簿，不新增长期跨单数据库。
