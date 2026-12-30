# licinm

把手机通过蓝牙传来的声音，接到 Windows 电脑的默认扬声器上。界面里的电平、波形和输出设备均来自电脑端实际接收的音频与系统状态。

![licinm 正在播放手机声音](docs/screenshots/playing-live.png)

## 下载与使用

**当前稳定版：v1.3.0（`main` 分支，固定尺寸界面，内置托盘卸载）**

- [下载 licinm.exe](https://github.com/tianqsdyy1/licinm/releases/download/v1.3.0/licinm.exe)
- [下载 licinm.exe.sha256](https://github.com/tianqsdyy1/licinm/releases/download/v1.3.0/licinm.exe.sha256)
- 发布页：[GitHub Releases · v1.3.0](https://github.com/tianqsdyy1/licinm/releases/tag/v1.3.0)

仓库目前是**私有**的，以上链接需要有权访问该仓库的 GitHub 账号；公开仓库后，这两个资产链接也可直接匿名下载。

| 项目 | 值 |
| --- | --- |
| 版本 | v1.3.0（文件版本 1.3.0.0） |
| 系统与架构 | Windows 10 2004（内部版本 19041）及以上，64 位 |
| 文件 | 单个自包含便携 EXE，自带 .NET 8 运行时，无需安装运行时或解压依赖文件 |
| 大小 | 72,344,429 字节 |
| SHA-256 | `31d5c96ad7e0b4ae873f2cf223f097184281f2021929007dfc973a7404600180` |

下载后可核对校验值：

```powershell
(Get-FileHash .\licinm.exe -Algorithm SHA256).Hash.ToLowerInvariant()
```

1. 把 `licinm.exe` 放到一个普通可写文件夹，双击即可使用。单文件首次启动会按需解包到系统管理的临时缓存，之后从原位置运行；不要把程序放在只读目录或压缩包预览里。
2. 确认手机已与电脑完成蓝牙配对，并在手机、电脑上启用蓝牙媒体音频（A2DP）。这是通过 Windows `AudioPlaybackConnection` 把电脑作为手机音频接收端的工具，不替代蓝牙驱动，也不负责首次配对。
3. 在左侧「接管哪一台」选择手机，点击 **接管手机音频**。
4. 看到「已接通，等待声音」后，在手机上播放音乐或视频。电脑端收到实际声音后会显示「声音正在流过」、实时 dBFS 电平和当前输出设备名称。
5. 不需要时点击 **交还手机声音**，声音回到手机。关闭按钮默认隐藏到托盘，蓝牙接收可继续在后台工作；要彻底退出，请用托盘菜单或主界面的「退出 licinm」。双击托盘图标可以重新打开窗口。

## 界面与功能

- **实际输出观察**：只有系统输出设备的总线上确实有音频信号，界面才显示「正在播放」。峰值来自系统音频表，不是动画模拟；它只能证明该输出设备有声音，不能单独辨认声源是不是手机。
- **输出位置**：显示系统当前默认播放设备，声音跟随 Windows 默认输出。licinm 不擅自切换默认设备，也不修改系统或应用音量。若 licinm 这一路在音量合成器中被静音，界面只提醒，不会擅自取消静音。
- **亲手交还后不自动反抢**：在主界面或托盘点「交还手机声音」后，本次运行会锁住自动接管。锁存期间不会自动重连、重试、守候或唤醒接收通道；关闭到托盘、重新显示窗口、手机反复靠近都不会清除它。只有再次明确点「接管手机音频」，或重启 licinm，才恢复自动接管。该锁只保存在当前进程内，不写入设置，也不改写偏好开关。
- **离开时守候，回来时接上**（仅在没有亲手交还时）：接收链路意外关闭后，先按 2、4、8、15、30、45 秒退避尝试；连续失败或刚接通即断开则进入「守候中」，释放接收连接，不再反复呼叫手机。守候时只读取 Windows 会话空闲时间；空闲至少约 12 秒后，你重新使用鼠标或键盘，才开启新一轮恢复。亲手交还后不会守候。
- **自动修复无声**：开启后，刚接通且从未收到实际输出，约 6 秒、12 秒各短暂唤醒一次接收通道；若已经播放过，持续静音约 20 秒后才开始检查，此后约 6 秒再检查一次。每次只把 licinm 这一路静音约 0.65 秒再恢复，不改系统音量、不换设备，最多两次。之后仍无实际输出会提示「蓝牙连着，但耳机里还没有声音」。这是针对已接通却静音的轻量恢复，不保证修复所有蓝牙驱动或系统层故障。
- **单实例**：再次运行会唤出已运行的 licinm，不会启动第二个接管实例。

### 偏好开关与首次启动

| 开关 | 全新配置默认 | 行为 |
| --- | --- | --- |
| 自动修复无声 | 关 | 卡住无声时轻推这一路音频通道，见上 |
| 接管上次的手机 | 关 | 开启后，下次启动自动连接上次保存的设备 |
| 随电脑启动 | 关 | 写入当前用户启动项，以安静驻留托盘方式启动 |
| 定期检查更新 | **开** | 最多每 24 小时查询一次最新正式版，允许随时手动检查 |
| 自动更新 | 关 | 开启后，发现更高版本并校验通过会自动下载安装；关闭时由你点「下载并更新」 |

全新配置只有「定期检查更新」默认开启，界面上的其余四项偏好默认关闭。已有设置文件中的选择会保留；缺少设置文件时若发现遗留的随电脑启动项，会清除它，使新配置与界面上的关闭状态一致。「关闭到托盘」是 `settings.json` 里的内部行为设置，默认开启，不在这五个按钮中。

### 软件更新

- 左侧「定期检查更新」与「自动更新」独立；每次查询间隔 24 小时，上次检查时间为空、已过期或异常落在未来时立即检查。任何时候都能点更新条右侧按钮手动检查；发现新版后按钮会变成「下载并更新」，失败时可「重试更新」。
- 更新源固定为仓库 `tianqsdyy1/licinm` 的 GitHub Releases 最新正式版。只接受精确名为 `licinm.exe` 的单个 EXE，大小不超过 300 MiB；优先核对发布资产摘要，其次核对同版 `licinm.exe.sha256`，再核对下载字节的 SHA-256。缺少校验值、大小不符、超时或哈希不符都会丢弃下载并保留当前程序。
- 校验通过后，由下载的同一 EXE 作为助手等待旧进程退出，把新版替换到原路径并保留 `.previous` 备份；新版本若启动失败会恢复旧版并重启。原本隐藏到托盘时以 `--background` 安静重启，主窗口可见时保持可见。替换失败或网络失败不会损坏当前运行版本。
- 当前 v1.3.0 已作为正式 Release 发布，附有 `licinm.exe` 与 `licinm.exe.sha256`。**仓库仍为私有，其他用户匿名请求 Releases 会得到 HTTP 404，在线更新要等仓库公开后才能对其他人实际工作。** 详见 [在线更新与发布说明](docs/releases.md)。

### 界面与资源占用

- v1.3.0 稳定版是固定尺寸工具面板：默认 1100 × 780 逻辑像素，居中显示，按系统 DPI 缩放；不提供最大化，不能拖动边缘改大小，按住任意非按钮的绘制区域可拖动窗口。外框在 Windows 11 使用 DWM 原生抗锯齿圆角，旧系统回退为窗口区域裁圆。v1.3.0 新增托盘菜单「卸载 licinm…」，详见下方卸载章节。
- 刷新图标使用矢量圆弧和实心箭头，文字、波形、卡片和控件由 WinForms / GDI+ 自绘，无 WPF 界面、无 NAudio、无第三方 NuGet 包。关闭到托盘或最小化后停止界面动画并释放物理工作集，不强行截断已提交的私有内存。
- 自适应窗口大小、绿色侧栏收窄和米色主区伸缩正在独立分支 `feat/responsive-ui` 开发，**没有并入 main，也不包含在本发布版中**。界面与图标的换肤入口见 [界面与图标改造指引](docs/redesign-guide.md)。

## 本机数据与升级

- 不录音、不上传，不保存音频内容。设置与日志默认在 `%LOCALAPPDATA%\licinm\`；若不可写会回退到临时目录。日志超过约 1.5 MB 时在下一次写入前轮换为 `licinm.log.old`，只保留当前日志与上一份备份。
- 更新检查只向 GitHub 请求版本信息，下载只访问发布中指定的资产地址；不会把手机名称、设备 ID、日志或设置发给这些地址。更新包只保存在本机 `Updates\`，替换成功后由新进程清理下载副本。
- 从 v1.1.0 或更早的文件夹版迁移时，请先退出旧程序，把 `licinm.exe` 放到单独的普通可写文件夹运行，不要与旧版依赖文件混放。之后更新器可在原路径替换同一个单文件。
- 可在 PowerShell 检查 `icacls .\licinm.exe`，正常产物不应带 `Low Mandatory Level`。若以低完整性权限启动，程序不能写回正常用户注册表或注册托盘图标，界面会给出提示。

## 卸载

licinm 是便携单文件，没有安装程序、系统服务、驱动、计划任务或控制面板卸载项，也不会写入 `Program Files`。

### 方式一：托盘内置卸载（v1.3.0 及以上）

1. 在任务栏通知区域找到 licinm 图标（收起时点 `^`），右键选择 **「卸载 licinm…」**。窗口在运行时也可以直接操作托盘图标。
2. 确认对话框会列出清理范围，默认按钮是「否」，只有主动点「是」才会开始。请先保存好其他工作。
3. 程序会交还音频、彻底退出，并由临时卸载助手完成以下操作：
   - 删除当前 `licinm.exe`、`licinm.exe.sha256`，以及同目录的更新备份 `licinm.exe.previous`、暂存文件 `licinm.exe.update-new`。
   - 移除指向当前程序的当前用户启动项 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run\licinm`。
   - 删除 `%LOCALAPPDATA%\licinm\`（设置、记住的设备、日志和更新缓存），以及可能回退使用的 `%TEMP%\licinm\`。**这些数据无法恢复。**
   - 清理临时卸载助手目录，并尝试清理 `%TEMP%\.net\licinm\` 单文件解包缓存。
4. 它只删除 licinm 自己的文件，不删除程序所在的整个文件夹，也不碰同目录的其他文件。若程序放在专用文件夹，卸载后手动删除空文件夹即可。若某项未能清理，程序会列出剩余位置，按下列方式二手工处理。

### 方式二：手动卸载

适用于旧版本、无法启动、拒绝内置清理或部分清理失败的情况：

1. **彻底退出程序**：在主界面点「退出 licinm」，或右键任务栏托盘里的 licinm 图标选择退出。只点窗口右上角关闭按钮只是隐藏到托盘，程序仍在运行。退出后可在任务管理器或 PowerShell 的 `Get-Process licinm` 确认没有实例。
2. **关闭随电脑启动**：退出前先在左侧把「随电脑启动」关掉，程序会删除自己的启动项。如果已删除程序或无法再打开，可手动只删除 licinm 的值：

   ```powershell
   Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'licinm' -ErrorAction SilentlyContinue
   ```

   这只删除当前用户下名为 `licinm` 的启动值，不影响其他程序。不关闭它会残留一条指向已删除 EXE 的登录启动命令。
3. **删除程序本身**：删除你保存的 `licinm.exe`，以及下载的 `licinm.exe.sha256`。如果当初为它建了专用文件夹，直接删除整个文件夹；若目录里还有更新留下的 `licinm.exe.previous` 或 `licinm.exe.update-new`，也一并删除。不要删除共用目录中的其他文件。不知道程序放在哪时，可在退出前运行 `(Get-Process licinm).Path` 查看实际路径。
4. **可选：删除本机数据**：确认程序已退出后，删除 `%LOCALAPPDATA%\licinm\` 会清除 `settings.json`（包括已记住的设备）、`Logs\` 诊断日志和 `Updates\` 更新缓存，下次安装会回到全新配置。若日志或设置在受限环境中曾回退到 `%TEMP%\licinm\`，也一并删除即可：

   ```powershell
   Remove-Item -LiteralPath "$env:LOCALAPPDATA\licinm" -Recurse -Force -ErrorAction SilentlyContinue
   Remove-Item -LiteralPath (Join-Path $env:TEMP 'licinm') -Recurse -Force -ErrorAction SilentlyContinue
   ```

   这些设置和日志删除后无法恢复；只想保留偏好时跳过这一步即可。
5. **可选：清理运行时解包缓存**：单文件 EXE 运行时会把自带运行时解压到 `%TEMP%\.net\licinm\`。退出后可运行 `Remove-Item -LiteralPath (Join-Path $env:TEMP '.net\licinm') -Recurse -Force -ErrorAction SilentlyContinue` 回收空间；它只影响 licinm 的解包缓存，下次运行会重新生成，不删也不影响卸载。

托盘图标退出后消失，若 Explorer 仍短暂显示旧图标属于缓存。完成前两步并删除 EXE 后，licinm 不会驻留、开机自启或继续占用音频连接。

## 验证范围与已知边界

- 真实蓝牙手机、默认音频输出、实际回环电平和自动无声唤醒的验证来自 v1.1.0、v1.2.0 的实机测试及早期版本；v1.2.1 调整首次偏好、刷新图标和固定窗口信息，v1.3.0 增加托盘卸载，没有改动音频或恢复逻辑。v1.1.0 曾以每 20 ms 采样 45 秒、随后 120 秒播放与交还操作验证工作集峰值约 40.91 MiB；单文件版因自带解包运行时有不同的私有内存数值，上述数字不是所有版本的硬性上限，也不是 v1.3.0 的重新实测值。
- v1.3.0 由 main 构建为单文件，已核对文件版本 1.3.0.0、大小、SHA-256，并安装到 `dist\licinm.exe`；新配置仅「定期检查更新」开启，旧配置保留。固定尺寸、圆角、拖动、停止动画和矢量刷新图标沿用已核验的 v1.2.1 界面。
- 内置卸载使用仅在测试构建中启用的隔离数据路径，在独立的普通权限单文件副本上实测：确认后主进程退出，目标 EXE、校验文件、更新备份、应用数据目录和助手目录均被清理，同目录无关文件保留，测试启动项移除并还原。正式安装目录未执行卸载，以免删除本机正在使用的程序和用户设置；真实硬件、驱动和不同权限环境仍可能有差异。
- 更新器的端到端替换（手动校验更新、`--background` 自动更新、旧进程退出、哈希校验、回滚与清理）是在隔离的 1.1.1 测试载荷和本地版本源上验证的；受仓库私有状态限制，没有宣称从 GitHub 线上完成过公开版自动升级。
- 界面状态验证覆盖已接通、等待声音、正在播放、提醒无声、交还与再次接管；v1.2.1 的界面构建在本机 150% 系统缩放（144 DPI）下核对了排版与点击区，其余 DPI 通过同一套 `DeviceDpi / 96` 逻辑像素换算适配。自动修复的实际效果取决于蓝牙驱动故障位置，不保证对所有硬件通用。

![licinm 亲手交还后暂停自动接管](docs/screenshots/manual-handback.png)

## 源码与构建

- 技术栈：C#、WinForms、GDI+ 自绘控件、Windows 蓝牙 `AudioPlaybackConnection`（WinRT 投影）、原始 COM 音频端点观察。目标框架 `net8.0-windows10.0.19041.0`，发布 `win-x64`。源码解释性注释、README 和文档使用中文。
- 主要文件：`MainWindow.cs`（固定布局与绘制）、`Controls/`（自绘按钮、开关、设备选择器）、`Services/PlaybackService.cs`（接管、恢复与状态）、`Services/AudioEndpointObserver.cs`（只读端点与音频表）、`Services/SettingsStore.cs`（偏好与默认值）、`Services/WindowCorners.cs`（圆角）、`Services/UpdateService.cs` 与 `Services/UpdateInstaller.cs`（查询、下载校验、替换回滚）、`Services/Uninstaller.cs`（托盘卸载助手）、`App.xaml.cs` 与 `Services/TrayIcon.cs`（生命周期、单实例、托盘）。
- 文档：[在线更新与发布说明](docs/releases.md)、[界面与图标改造指引](docs/redesign-guide.md)。
- 仓库只保存源码和文档，不跟踪 `dist/`、`bin/`、`obj/` 等构建产物；可下载的 EXE 在 GitHub Releases。

```powershell
# 普通（非低完整性）的 .NET 8 SDK 环境；项目不引用第三方包。
# 输出目录位于普通可写文件夹，不要直接输出到 dist 或受限工作区。
dotnet publish licinm.csproj -c Release -r win-x64 --self-contained true `
  -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
  -p:EnableCompressionInSingleFile=true -p:DebugType=None -p:DebugSymbols=false `
  -o .\publish
.\publish\licinm.exe
```

开发时直接 `dotnet run` 或多文件构建产物不能走单文件自更新替换，这是预期限制；自更新验证请用上面的单文件命令。
