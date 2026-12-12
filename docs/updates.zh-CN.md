# 更新与发布

客户端仅使用正式版通道，不提供切换到测试版的选项。“关于/检查更新”同时显示当前安装的是测试版还是正式版。

发现更新调用本仓库GitHub最新正式版API；再次检查draft/prerelease和数值版本标签。正式Release需包含Windows x64 EXE及update-manifest.json；清单必须标记stable、版本与GitHub标签一致、RSA签名有效、文件地址属于本仓库。GitHub资产摘要（如提供）也需与清单一致。下载后核对完整SHA256，安装前再核对暂存副本。只有用户主动选择安装，且没有后台任务/未导出内容，才退出并替换。

v0.3.1 是本次发布前的正式版基线；v0.3.2 发布后，更新检查应推荐 v0.3.2。GitHub API限流、断网或检查失败不会影响报销；限流时稍后手动重试。旧版客户端尚未内置仓库及公钥，首次需手动安装0.2.2或更新版本，此后可接收正式版更新。

## 本地构建

Windows + .NET10 SDK。普通开发者不需要私钥即可构建测试版（不会生成可发布的签名清单）：

```powershell
./scripts/Publish.ps1 -Channel Preview
```

维护者签名/发布需要PowerShell7、GitHub CLI登录，以及本地签名私钥。首次初始化自己的发布签名：

```powershell
./scripts/Initialize-UpdateSigning.ps1
```

该脚本生成.private/update-signing-key.pem，并将公钥写入源码配置JSON。私钥已被Git忽略，不能上传到GitHub；需自行备份，丢失后不能继续用原公钥给老客户端签名。现有项目已初始化，日常不需要重新生成或替换密钥。

## 测试版与正式版

```powershell
# 测试版：默认行为，不进入在线更新候选
./scripts/Publish.ps1 -Channel Preview
# 正式版：仅在维护者完成验收后使用
./scripts/Publish.ps1 -Channel Stable
```

产物分别在artifacts/release/preview和artifacts/release/stable。附带EXE、SHA256SUMS.txt及签名update-manifest.json；EXE版本从csproj读取。正式版与测试版有独立构建标记。使用不同的递增版本号，勿用正式包覆盖已发布的测试版同名标签。

源码提交并推送后，可发布到GitHub：

```powershell
./scripts/Publish-GitHubRelease.ps1 -Channel Preview
./scripts/Publish-GitHubRelease.ps1 -Channel Stable
```

脚本会按通道设置GitHub的prerelease标记，不覆盖既有标签。Stable是维护者明确发布正式版的操作，不会因为构建成功而自动视为需求验收通过。当前0.2.2仍为测试版，不能为测试更新而把它改成正式版。

## 导入交互调研

采用WPF官方OpenFileDialog与OpenFolderDialog，通过Fluent SplitButton集中入口：点击主体选文件，点击右侧箭头选择文件夹。放弃此前非标准的原生混选附加按钮。文件与文件夹也可直接拖入主窗。

参考：[微软WPF原生对话框](https://learn.microsoft.com/en-us/dotnet/desktop/wpf/windows/how-to-open-common-system-dialog-box)、[微软通用对话框设计指南](https://learn.microsoft.com/en-us/windows/win32/uxguide/win-common-dlg)、[GitHub最新正式版API](https://docs.github.com/en/rest/releases/releases#get-the-latest-release)。
