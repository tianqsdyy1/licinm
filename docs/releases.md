# 在线更新与发布说明

Lisrain 2.0.0 的更新渠道读取公开仓库 `tianqsdyy1/Lisrain` 的最新正式 Release：`GET https://api.github.com/repos/tianqsdyy1/Lisrain/releases/latest`。查询、下载与安装逻辑分别在 [Services/UpdateService.cs](../Services/UpdateService.cs) 和 [Services/UpdateInstaller.cs](../Services/UpdateInstaller.cs)；界面入口在 [MainWindow.cs](../MainWindow.cs) 和 [App.xaml.cs](../App.xaml.cs)。

## 先决条件

1. **仓库必须是公开的，且至少存在一个已发布的正式 Release。** 私有仓库的 Release API 和资产下载链接对匿名请求返回 404。程序不会索取或保存 GitHub 令牌，也不会把用户数据发到发布页。
2. 目标 Release 不能是草稿或预览版。版本标签要和编译进 EXE 的版本比较，只有更新的一方才会被提供或自动安装；同版时只显示已是最新。
3. 升级对象是单个自包含 EXE。文件夹版、`dotnet run` 产物或只有 DLL 的发布不能走原地替换，界面会提示无法自动替换。2.0.0 把可执行文件名改为 `Lisrain.exe`，旧的 `licinm.exe` 版本不会自动跨文件名替换，需要手动换用新版。

## 每次发布的文件

- 资产名必须精确为 `Lisrain.exe`，不能带额外后缀或版本号；它是 `PublishSingleFile=true` 的自包含输出，体积约 70–75 MiB（压缩后大小随版本变化）。
- 只需上传 `Lisrain.exe`。GitHub Release API 会在 `assets[].digest` 返回 `sha256:...`，程序优先使用它；若旧资产没有 digest，才回退读取可选的 `Lisrain.exe.sha256`。不需要在 Releases 里单独放校验文件。
- 仓库里的 Release 标签、Release 标题与附件可以展示给人看，但程序只取尾版本号与上述资产名。建议资产和标签使用同一版本。

发布 PowerShell 示例（需要 GitHub CLI）：

```powershell
# 1) 确认 licinm.csproj 的 Version/FileVersion 与应用清单版本，然后构建单文件。
dotnet publish .\licinm.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish

# 2) 核对产物。
Get-Item .\publish\Lisrain.exe | Select-Object Length, @{n='Version';e={$_.VersionInfo.FileVersion}}

# 3) 发布正式版，只上传单文件。
gh release create v2.0.0 .\publish\Lisrain.exe `
  --repo tianqsdyy1/Lisrain --title "Lisrain v2.0.0" --notes "更新说明…" --latest
```

GitHub 网页手工发布也可：为目标版本新建 tag、选正式版（不要勾选 prerelease，不要保留为草稿），上传 `Lisrain.exe`；也可以用 GitHub REST API 先建草稿、上传资产、核对摘要后再发布。不要只上传 ZIP 或给 EXE 改别的名字，否则更新器会报告没有有效的更新包。

## 客户端行为

- 两个偏好是 `PeriodicUpdateCheck` 与 `AutoUpdate`：全新配置中前者默认开启、后者默认关闭，已有设置文件中的值保留。只有定期检查开启时才会按 `LastUpdateCheckUtc` 排下一次，最多每 24 小时自动查一次。手动按钮不受 24 小时限制。
- 手动检查或下载时，程序在主界面显示进度。自动更新关闭时，即使定期查到新版也只在主界面更新条中提示、不下载，不会向系统通知中心弹消息；打开时则自动继续。查询最多 20 秒、校验文件最多 15 秒，下载没有总时长限制但受 300 MiB 与发布大小约束。
- 下载先落到应用数据目录的 `Updates\licinm-<版本>.exe.part`（数据目录仍为兼容旧配置保留 `licinm` 名称），长度、大小上限与 SHA-256 全部通过才改名成待安装 EXE。校验失败、超时、HTTP 错误或缺摘要只影响状态提示和临时文件，不会结束当前播放，也不会替换程序。
- 通过后以同一份已校验 EXE 启动临时助手（`--apply-update`），旧进程先退出并交还手机音频。助手最多等旧进程 45 秒，再核对自身与目标卷上的 `.update-new` 副本摘要，然后 `File.Replace` 保留 `.previous` 备份并换入新版。它不请求管理员权限，不修改系统目录。新进程若启动立刻崩溃，助手恢复旧 EXE 并重启旧版。
- 原本隐藏到托盘，更新后带 `--background` 安静重启；用户正在看主窗口则恢复可见窗口。新进程接管原有偏好，不需要重新配置。
- 新进程启动后清理下载副本。刚接替时助手正在退出，第一次可能删不到，约 4 秒后会再清一次，最终更新目录只剩空目录或必要的未完成临时文件。

## 发布检查

- 公开仓库后，用未登录的请求访问 `https://api.github.com/repos/tianqsdyy1/Lisrain/releases/latest` 和 `Lisrain.exe` 资产链接，应返回正常 JSON 与 HTTP 200。
- 用隔离的可写副本测试在线更新：应用更新关闭时只提示、不下载；手动更新能校验、替换并保留偏好；原本隐藏时更新后仍隐藏。
- 只公开清理过个人隐私的仓库内容；确认没有本机路径、真实设备名、日志、Cookie、令牌或构建产物。构建输出 `bin/`、`obj/`、`dist/` 和发布目录不应进入版本库。
