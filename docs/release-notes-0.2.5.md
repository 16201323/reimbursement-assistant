# 0.2.5 · 修复在线更新检查受 GitHub 匿名限流

- 检查更新不再调用 `api.github.com`（匿名每 IP 每小时仅 60 次，极易触发 403 导致整步失败），改用 GitHub 免配额的 latest 资产端点 `github.com/{repo}/releases/latest/download/update-manifest.json`，自动获取最新正式版签名清单。
- 重定向链（github.com → release-assets.githubusercontent.com）仍全部经过可信主机白名单与 HTTPS 校验；签名、SHA256、仓库归属、下载地址与版本自洽性校验全部保留，安全性不下降。
- 自检覆盖更新为 11 项，含新增的「下载地址与清单版本不一致拒绝」；端到端实测线上清单下载与验签通过。
- 本版本为修复检查更新限流的过渡版：0.2.3 及更早版本无法自动获得此修复（其检查逻辑是旧的），需手动安装一次 0.2.5，此后在线更新永久不再受匿名配额影响。

Windows x64 单文件。导出仍需 Excel 或 WPS 桌面版。识别为本地解析，不代表发票真伪核验。
