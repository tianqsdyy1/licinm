# 在线更新与发布说明

v1.3.2 的更新渠道读取公开仓库 `tianqsdyy1/licinm` 的最新正式 Release：`GET https://api.github.com/repos/tianqsdyy1/licinm/releases/latest`。查询、下载与安装逻辑分别在 [Services/UpdateService.cs](../Services/UpdateService.cs) 和 [Services/UpdateInstaller.cs](../Services/UpdateInstaller.cs)；界面入口在 [MainWindow.cs](../MainWindow.cs) 和 [App.xaml.cs](../App.xaml.cs)。

## 先决条件

1. **仓库必须是公开的，且至少存在一个已发布的正式 Release。** 私有仓库的 Release API 和资产下载链接对匿名请求返回 404；只给仓库链接不能绕过认证。程序不会索取或保存 GitHub 令牌，也不会把用户数据发到发布页。
2. 目标 Release 不能是草稿或预览版。版本标签要和编译进 EXE 的版本比较，只有更新的一方才会被提供或自动安装；例如 `v1.3.2` 比 `v1.3.1` 新，`v1.3.2` 与自身同版时只显示已是最新。
3. 升级的是**单个自包含 EXE**。文件夹版、`dotnet run` 产物或只有 DLL 的发布不能走原地替换助手，界面会提示无法自动替换。v1.1.0 及更早版本没有更新器，首次迁移到 v1.2.x 的单文件版需要手动下载并放到新的普通可写文件夹。

## 每次发布的文件

- 资产名必须精确为 `licinm.exe`，不能带额外后缀或版本号；它是 `PublishSingleFile=true` 的单文件自包含输出，体积约 70–75 MiB（压缩后大小随版本变化）。
- 同名校验资产必须为 `licinm.exe.sha256`；内容是一行 64 位十六进制 SHA-256，大小写均可，也允许 `hash  文件名` 的标准校验格式。新版 GitHub 可能同时在 Release API 的 `assets[].digest` 返回 `sha256:...`，程序优先用它，没有该字段才读取校验资产。
- 仓库里的 Release 标签、Release 标题与附件可以展示给人看，但程序只取尾版本号与上述两个资产名。建议资产和标签使用同一版本。

发布的 PowerShell 示例（GitHub CLI 需已登录；示例中的 `v1.3.2` 与实际构建版本必须一致）：

```powershell
# 1) 提升 licinm.csproj 的 Version/FileVersion 与应用清单版本，然后构建单文件。
dotnet publish .\licinm.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish

# 2) 校验产物；.sha256 写成不带路径的裸哈希，便于跨机器核对。
Get-Item .\publish\licinm.exe | Select-Object Length, @{n='Version';e={$_.VersionInfo.FileVersion}}
$hash = (Get-FileHash .\publish\licinm.exe -Algorithm SHA256).Hash.ToLowerInvariant()
[IO.File]::WriteAllText((Join-Path $PWD 'publish\licinm.exe.sha256'), $hash + "`n", [Text.UTF8Encoding]::new($false))

# 3) 在已确认清理的仓库上发布正式版并上传两个附件；要让其他人的应用匿名更新，仓库必须公开。
gh release create v1.3.2 .\publish\licinm.exe .\publish\licinm.exe.sha256 `
  --repo tianqsdyy1/licinm --title "licinm v1.3.2" --notes "更新说明…" --latest
```

GitHub 网页手工发布也可：为目标版本新建 tag、选正式版（不要勾选 prerelease，不要保留为草稿），上传这两个文件；也可以用 GitHub REST API 先建草稿、上传资产、核对摘要后再发布。不要只上传 ZIP 或给 EXE 改别的名字，否则更新器会报告没有有效的更新包。

## 客户端行为

- 两个偏好是 `PeriodicUpdateCheck` 与 `AutoUpdate`：全新配置中前者默认开启、后者默认关闭，已有设置文件中的值保留。只有定期检查开启时才会在启动和运行期间按 `LastUpdateCheckUtc` 排下一次，最多每 24 小时自动查一次；当前时间已到期则启动后较快查询。上次检查时间为空、超过 24 小时或异常地位于未来都按立即到期处理。手动按钮不受 24 小时限制。
- 手动检查或下载时，程序在主界面显示进度。自动更新关闭时，即使定期查到新版也只在主界面更新条中提示、不下载，不会向系统通知中心弹消息；打开时则自动继续。查询最多 20 秒、校验文件最多 15 秒，下载没有总时长限制但受 300 MiB 与发布大小约束；下载期间不会把安装包当脚本执行。
- 下载先落到应用数据目录的 `Updates\licinm-<版本>.exe.part`，长度、大小上限与 SHA-256 全通过才改名成待安装 EXE。校验失败、超时、HTTP 错误或缺哈希只影响状态提示和临时文件，不会结束当前播放，更不会替换原 `licinm.exe`。
- 通过后以同一份已校验 EXE 启动临时助手（`--apply-update`），旧进程先退出并交还手机音频。助手最多等旧进程 45 秒，再核对自身与目标卷上的 `.update-new` 副本哈希，然后 `File.Replace` 保留 `.previous` 备份并换入新版。它不请求管理员权限，不修改系统目录。新进程若启动立刻崩溃，助手恢复旧 EXE 并重启旧版。
- 原本隐藏到托盘，更新后带 `--background` 安静重启；用户正在看主窗口则恢复可见窗口。新进程接管原有偏好，不需要重新配置。
- 新进程启动后清理下载副本。刚接替时助手正在退出，第一次可能删不到，约 4 秒后会再清一次，所以日志里可能短暂看到一条无法删除的提示，但更新目录最终应只剩空目录或必要的未完成临时文件。

## 当前发布状态与上线前核对

- v1.3.2 作为正式 Release 发布，资产 `licinm.exe`（72,344,900 字节）与 `licinm.exe.sha256` 均已上传；EXE 的 SHA-256 为 `a9b3d5098f91db0e1a500fe714ddc23a79c9275bd1fc53f55f83f8ed6f4419a7`。该版从 main 构建，修正后台安静启动后首次从托盘打开时的窗口居中；保留固定尺寸界面、参考图轮廓刷新图标、首次偏好修正、内置清理助手与窗口内卸载入口，仍无自动系统通知。
- 仓库当前仍是私有的，所以其他用户无法匿名使用该 Release 自动更新：匿名访问 `https://api.github.com/repos/tianqsdyy1/licinm/releases/latest` 会返回 404。公开仓库前请先确认隐私和历史清理，并重新核对在线更新。
- 断开登录凭据或用匿名浏览器隐身窗口访问 `https://api.github.com/repos/tianqsdyy1/licinm/releases/latest` 与两个资产 URL；公开仓库才应返回正常 JSON 和 HTTP 200。私有仓库时返回 404，界面提示“没有找到发布信息（HTTP 404）。仓库需为公开状态，并至少发布一个正式版本。”这是预期提示，不代表下载损坏。
- 用旧版单文件在隔离的可写副本里测试：校验通过、版本升级、升级后偏好保留、隐藏模式仍隐藏、手动交还锁行为不变。验证替换失败时应保留原安装和日志，不要用生产目录做破坏性测试。
- 只公开已经清理个人隐私的当前树；旧提交仍可能保留旧文档或截图，公开前应重写历史或换一个全新仓库，不能把“删除当前文件”当成历史已清除。发布前确认仓库中没有本机路径、真实设备名、日志、Cookie、令牌或构建产物。
- 本说明描述的是仓库 API 的在线更新条件与流程；实际发布了哪个版本、仓库是否公开，以 GitHub 当时的状态为准。
