# 界面与图标改造指引

Lisrain 2.0.0 在 v1.3.2 的固定 1100×780 设计稿 WinForms 工具面板上把可见品牌改为 Lisrain，并重绘主线胶囊；可执行文件为 `Lisrain.exe`，仓库名、命名空间、配置目录和启动项值名等内部标识仍保留 licinm 兼容。没有 XAML，也没有网页视图，绝大多数外观由 GDI+ 在窗口、按钮和开关上直接绘制。下面按“想改什么”列出入口；方法名比行号稳定，建议用编辑器搜索。界面入口、布局、配色、绘制、状态转换、托盘和生命周期代码均已补中文注释，先读源码分组说明，再按本指引定位。

程序元数据中 `<AssemblyName>Lisrain</AssemblyName>`、`<AssemblyTitle>Lisrain</AssemblyTitle>` 与 `<Product>Lisrain</Product>` 让产物为 `Lisrain.exe`，任务管理器进程名显示 Lisrain；配置目录 `%LOCALAPPDATA%\licinm`、日志文件 licinm.log、开机启动项值名 `licinm`、单实例互斥名和命名空间仍保留，避免破坏已有用户数据。内置卸载器的目标与助手校验已改为 `Lisrain.exe`，发布资产名也已同步为 `Lisrain.exe`。

## 0. 先读源码里的中文注释

| 想看什么 | 从这里开始 |
| --- | --- |
| 整个窗口的层次与改造顺序 | [MainWindow.cs](../MainWindow.cs) 类顶部 `/// <summary>` 的“三层”说明：`BuildControls`/`LayoutControls` 摆真实子控件，`Paint*` 画背景和装饰，`ApplyStatus`/`Update*` 把状态翻成文案和颜色。 |
| 色板、字体、字段职责 | `MainWindow.cs` 文件顶部按“全局基础色板 / 非界面服务 / 真实 WinForms 子控件 / 自绘字体 / 状态快照 / 视觉动画 / 设计稿尺寸”分组，各字段行尾或上方有用途和归属说明。字体字段均由窗口持有并在 `Dispose` 回收，`_fOutputTitle` 因长设备名会自动重建。 |
| 按钮位置、点击区与缩放 | `LayoutControls` 上方注释说明固定设计稿；`P(...)` 负责逻辑到物理换算；`OnPaint`、`OnAnimationTick` 说明自绘与局部刷新为何用同一套逻辑坐标。 |
| 每个自绘控件怎么画 | [SoftButton.cs](../Controls/SoftButton.cs) 顶部说明圆角工具、按钮属性、`OnPaint` 和 `DrawIcon`（含 `refresh` 蒙版与其余矢量图标）；[SoftToggle.cs](../Controls/SoftToggle.cs) 顶部说明胶囊开关属性及 `OnPaint`；[DevicePicker.cs](../Controls/DevicePicker.cs) 顶部说明下拉框属性、文本/箭头、弹出菜单配色和 `Dispose`。 |
| 颜色、文案和更新状态 | `MainWindow` 的 `CapsulePalette`/`CapsuleFor`、`SetChip`、`ApplyStatus`、`UpdateOutputCard`、`UpdateActions`、`ApplyUpdateStatus`、`UpdateUpdateButton` 的 XML 注释或上方行内注释说明了输入、输出与调用时机。 |
| 界面如何启动、显示和退出 | [App.xaml.cs](../App.xaml.cs) 的 `Program` 和 `LicinmContext` 注释说明单实例、UI 同步上下文、`--background`、事件排队（`PostToUi`）、更新助手和退出顺序；[TrayIcon.cs](../Services/TrayIcon.cs) 说明托盘图标来源、五项菜单和悬停状态。 |
| 外圆角为何不用画布遮罩 | [WindowCorners.cs](../Services/WindowCorners.cs) 的 `Apply` XML 注释说明 DWM 优先、GDI 区域回退和资源所有权。 |

## 1. 程序图标、托盘图标与窗口中的品牌标志是三个地方

| 想改的部分 | 文件与入口 | 说明 |
| --- | --- | --- |
| EXE 文件图标、桌面快捷方式图标、任务栏图标、托盘图标、窗口左上角图标 | [Assets/Lisrain.ico](../Assets/Lisrain.ico) 与 [licinm.csproj](../licinm.csproj) 的 `<ApplicationIcon>` | 当前都由这一个多尺寸 ICO 提供，造型与窗口内左上角品牌标志一致：蓝青斜向渐变圆角方块、三根浅雾白圆头竖条。包含 16、20、24、32、40、48、64、128、256 多个尺寸，小尺寸单独栅格化保证托盘清晰。`Services/TrayIcon.cs` 的 `NotifyIcon` 和 `MainWindow` 构造函数都使用 `Icon.ExtractAssociatedIcon(进程路径)`，所以换图标通常不需要改 C#；改 `PaintBrandMark` 造型后应同步重新生成 ICO。 |
| 窗口内左上角的大号方形标志与 Lisrain 字标 | `MainWindow.PaintRail` 里的 `var brand = new RectangleF(...)`、`PaintBrandMark` 与 `DrawText(g, "Lisrain", ...)` | 这里不读取 ICO，而是自己画：64×64 圆角方块只用一层墨蓝 → 石板蓝 → 浅青灰的斜向渐变表达阴雨天的冷湿气氛，不画雨线、云雾、山形或光斑；前景沿用 main 的三根高低错落的圆头声音竖条（高 32%/58%/43%，中心 31%/50%/69%，宽 10.5%），颜色为浅雾白。全部裁在圆角内，不响应鼠标。右侧“Lisrain”是 `_fBrand` 字标，旧的英文副标和右下角旧口号均已移除；隐私锁与“只在本机处理 · 不录音、不上传”现整体右对齐在主区右下角。只换 ICO 不会改变这里；换成自己的美术标志可用缓存 `Bitmap` 配合 `DrawImage`，并在 `Dispose` 释放。 |
| 动画、按钮里的播放、下载、刷新、退出等小图标 | `Controls/SoftButton.cs` 的 `DrawIcon` switch | 这些大多是矢量路径，不是字体图标。`"play"`、`"stop"`、`"return"`、`"refresh"`、`"sparkle"`、`"download"`、`"folder"`、`"exit"`、`"trash"`、`"minimize"` 等名字与 `BuildControls`、`UpdateUpdateButton`、`UpdateActions` 中的赋值对应。其中 `"refresh"` 由 `DrawRefreshMark` 绘制：`CreateRefreshMark` 把参考图 18×17 的灰阶覆盖度存为透明蒙版，`DrawRefreshMark` 只按按钮文字颜色着色并用高质量插值保持宽高比，保留左上折角的原始形状。不要用普通三角箭头加圆弧来近似它；要换造型应先换参考图和对应蒙版数据。新增一个名字时在 switch 增加分支即可；也可整体替换为自己的图标字体或位图。 |

`Assets/licinm-launcher.png` 与 `Assets/licinm-launcher.ico` 是早期设计素材，当前项目没有引用，改运行外观时不用动它们。换图标后 Windows 可能继续显示旧缓存；重新构建到新文件名，或让 Explorer 刷新图标缓存后再判断效果。

## 2. 配色

- [MainWindow.cs](../MainWindow.cs) 文件顶部 `RailTop`、`RailSurface`、`Paper`、`Ink`、`MutedInk`、`PlayingInk`、`WarmInk`、`WarningInk`、`DarkAction`、`WarmAction`、`UpdatePanel` 是全局色板：深青侧栏、暖米白主区、正文颜色、操作色、更新卡底色。
- `MainWindow.CapsuleFor` 按 `LinkState` 返回 `CapsulePalette`（背景左右渐变、边线和柔光）；需要重做状态气氛时改这里。连线颜色不在这里重复定义，而是统一复用 `SetChip` 写出的 `_chipDot`：右上状态胶囊圆点、直线和三股波浪同色。
- `MainWindow.PaintRail` 画深青侧栏、右上柔光、右下细圆环、调用 `PaintBrandMark` 绘制蓝青渐变上的三根竖条声音标志、Lisrain 字标、文案与版本号；`PaintMain` 画重点眉题、右上状态胶囊、标题、更新卡；`PaintConnectionCapsule` 画手机到电脑的大胶囊、细直线与三股波浪；`PaintCards` 画电平与输出两张卡，并把隐私锁和“只在本机处理 · 不录音、不上传”整体右对齐到主区右下角。它们内部还有少量 `Color.FromArgb`，换整套色板时要逐个看，不能只改文件顶部常量。
- `Controls/SoftToggle.cs` 的 `SurfaceColor`、`HoverTint`、`PillOnColor`、`PillOffColor`、`TitleColor`、`HintColor` 是整行底色、悬停淡色、开启/关闭胶囊轨道色和两行文字颜色；禁用态的灰青字、胶囊和旋钮位置由 `OnPaint` 内的局部颜色及几何决定。`MainWindow.ConfigureToggle` 把五个开关统一设为侧栏深色背景；不要再给其中某一个单独设置浅色底，否则会变成白色补丁块。
- `Controls/SoftButton.cs` 的 `FillColor`、`HoverFillColor`、`PressedFillColor`、`OutlineColor`、`TextColor`、`DisabledFillColor`、`DisabledTextColor`、`Radius` 是按钮肤色。`MainWindow.BuildControls` 和 `UpdateActions` 会按用途改这些属性；只改默认值不一定覆盖所有实际按钮。
- `Controls/DevicePicker.cs` 自己画下拉框底色、箭头和菜单；托盘菜单 `Services/TrayIcon.cs` 则是原生 WinForms 菜单，默认跟随 Windows 主题，不参与上面的自绘色板。

## 3. 字体

`MainWindow` 顶部 `_fBrand`、`_fSlogan`、`_fHeadline`、`_fDetail`、`_fLevel`、`_fDb`、`_fCardCaption`、`_fUpdateText` 等字段分别控件标题、正文、数字与说明的字号和字重。主按钮在 `BuildControls` 中单独设置了 `_primaryButton.Font` / `_secondaryButton.Font`；缺少字体时 Windows 会回退到微软雅黑等系统字体。`SoftButton.OnPaint` 使用 `Microsoft YaHei UI` 的 `TextGdi.FontSize(控件高度)`，要改按钮字体也要同步那里。字体字段由窗口持有，若新增字体应遵循现有模式并在释放时回收；`_fOutputTitle` 会随长设备名动态重建，属于特殊情况。

## 4. 尺寸和布局：位置与自绘必须一起改

[MainWindow.cs](../MainWindow.cs) 的布局约定：

- `DesignWidth = 1100`、`DesignHeight = 780`、`RailWidth = 300` 定义固定设计稿的逻辑像素。稳定版窗口不提供最大化或拖动边缘改动大小，仍按 `DeviceDpi / 96` 适配系统显示缩放。
- `MainWindow` 用 `StartPosition = FormStartPosition.Manual`，`ShowMainWindow` 每次打开窗口都先调用 `CenterOnScreen`。`CenterOnScreen` 取得 `Screen.FromHandle(Handle).WorkingArea`，按已经定稿的 `Width`、`Height` 计算物理位置并赋给 `Location`，因此从托盘打开、再次运行触发单实例信号或普通启动都会落在当前显示器正中央，不再沿用上次拖动的位置。不要改回只写 `FormStartPosition.CenterScreen`：构造函数为了托盘后台启动会提前访问 `Handle`，系统居中发生在最终 `ClientSize` 与 DPI 尺寸确定之前，随后改变大小会留下偏移。
- `LayoutControls` 放置实际可点击控件（设备选择框、刷新、主/次按钮、底部按钮、更新按钮和五个开关）。左侧「卸载 Lisrain…」是自绘 `SoftButton`，位于 `RailUninstallTop = 638`，宽 252、高 34；点击只触发 `MainWindow.UninstallRequested`，由 `LicinmContext.ConfirmUninstall` 显示确认框并调用清理助手。坐标以逻辑像素写，交给 WinForms 的 Bounds 前用 `P(...)` 转成物理像素。
- 右上角最小化和关闭键共用 `WindowButtonWidth=38`、`WindowButtonHeight=34`、`WindowButtonTop=8`、`WindowButtonRight=8`，紧贴窗口右上角；`LayoutControls` 排真实点击区，`PaintMain` 用同一组常量向左避让状态胶囊 14 逻辑像素。改尺寸或边距时两处必须一起改。
- 无边框窗体没有系统标题栏，`MainWindow.WndProc` 把父窗口绘制区的 `WM_NCHITTEST` 从 `HTCLIENT` 改为 `HTCAPTION`，由 Windows 原生处理按住拖动；`MaximizeBox=false` 防止双击标题区最大化。按钮、开关和设备选择器是真实子控件，保留自己的点击与拖动处理，不要在上层拦截所有鼠标消息，否则会抢走这些操作。
- 圆角外框由 `Services/WindowCorners.cs` 统一处理：`MainWindow` 在创建句柄和尺寸变化时调用 `RefreshWindowCorners`。支持的系统用 `DwmSetWindowAttribute(DWMWA_WINDOW_CORNER_PREFERENCE, DWMWCP_ROUND)` 让桌面合成器抗锯齿并透出真正的外角，不需要自己画遮罩；调用失败时才用 `CreateRoundRectRgn` / `SetWindowRgn` 为旧系统裁出圆角，成功交给系统拥有的区域不要再手动释放。不要用四角贴背景色的假圆角，也不要给整个窗体套 WinForms `Region` 而影响 Windows 11 原生的抗锯齿和阴影。
- `PaintRail`、`PaintMain`、`UpdatePanelRect`、`StageTop`、`StageHeightFor`、`PaintCards` 决定背景、标题区、手机到电脑的连线胶囊、两张信息卡和更新条的位置；旧方法名 `StageTop`/`StageHeightFor` 现在表示胶囊区域，不是旧声波舞台。GDI+ 的 `Graphics` 已经整体缩放成逻辑坐标，不要再对 `new RectangleF` 套 `P()`，否则会出现双倍缩放、控件盖住按钮或内容出底。
- `CountDetailLines` 会估算正文需要一行、两行还是三行，据此移动连线胶囊与下方卡片；更新卡位于两张卡下方。若大幅改文案、卡片高度或更新卡尺寸，这三个表达式要一起核对。
- `OnAnimationTick` 和 `OnPaint` 中计算了需要局部刷新的胶囊物理矩形，`PaintConnectionCapsule` 用该矩形的逻辑坐标绘制。大改胶囊位置后要同步更新这两个地方，否则动画可能在错误区域重绘，或让工作集/CPU 无谓上升。固定布局后不再有窄栏、拖动缩放的响应式分支。

## 5. 对外文案、状态与动作

外观大改通常不需要动音频服务。界面接收的是 `LinkStatus`（`Models/LinkModels.cs`）和 `UpdateStatus`：

- `MainWindow.ApplyStatus` 把连接的阶段、标题、说明、电平传给各个显示状态；`SetChip` 决定右上“正在播放 / 已接通 · 等声音”等胶囊文字和色点；`UpdateOutputCard` 决定输出卡标题、说明和扬声器图标；`UpdateActions` 决定主按钮是“接管手机音频”还是“交还手机声音”，次按钮是“修复无声”“重新连接”“立即重试”等。
- `PaintConnectionCapsule` 用 `CapsuleFor` 画随 `LinkState` 变化的胶囊背景，左侧手机、右侧电脑；未接通时两者间只有一条水平直线，接通后 `EnsureWirePens` 缓存的三支同色圆头笔围着始终可见的直线由左向右传递小振幅波浪。三股波浪复用 `_chipDot`（与右上状态胶囊同色），振幅约 3.8 逻辑像素并随 `_flowEnergy` 变化，`_wireWave` 控制从 0 到 1 的展开并在断开时收回直线。它只是装饰动画，不读取真实音频采样；电平仍由 `_status.Peak` 经阻尼驱动。改视觉时保留“没实际输出不能宣称正在播放”和手动交还锁的提示，否则功能测试仍可能通过但界面会误导。
- 更新界面由 `UpdateStatus` 驱动：`OnUpdateStatusChanged` → `ApplyUpdateStatus` 设置 `_updateStatus`，`UpdateUpdateButton` 选择按钮文字、图标与可用状态，`PaintUpdatePanel` 画状态文字颜色。`OnUpdateClick` 按状态分别调用手动检查或下载；实际网络、计划与下载位于 `UpdateService`，替换退出由 `UpdateInstaller` 完成。
- `MainWindow.UpdateDeviceRoster` 把 `PlaybackService.Current.Devices` 转交给 `DevicePicker`，或在没有设备时显示占位文案；设备选择后的 `OnDeviceSelectionChanged` 保存上次设备并更新自动接管目标。
- `OnPreferenceChanged` 把五个开关写回 `AppSettings`；`OnPrimaryClick`、`OnSecondaryClick` 分别调用服务的显式接管/手动交还和修复/重连方法。改按钮标题不应顺便改 AutomationId 或行为分支。

## 6. 托盘、启动和退出

`App.xaml.cs` 的 `LicinmContext` 负责创建服务、窗口、托盘菜单和更新器，处理单实例唤醒、隐藏到托盘、退出时的交还与释放。[Services/TrayIcon.cs](../Services/TrayIcon.cs) 只管托盘图标、菜单和悬停状态文字，不发送气泡或系统通知；菜单是打开、接管或交还、打开运行日志、退出。卸载入口在 `MainWindow` 的 `_uninstallButton`，不要在托盘菜单重新添加。关闭主窗口只是隐藏，真正退出是 `BeginExit`。改主窗口外观一般不需要改变这些生命周期规则。

## 7. 改动的验收清单

1. 先改一份小设计：主色、字体、ICON 名称和布局坐标分开提交，避免把绘制错误与业务逻辑改动混在一起。
2. 在 100%、125%、150% 等系统缩放下看主窗口、五种以上连接状态、三条更新状态和长设备名；检查按钮点击区、文字截断、胶囊局部重绘和更新条是否重叠，并确认三股波浪同色且振幅克制。旧版截图只能作外观参考，不能当新布局的硬指标。
3. 确认颜色和字体资源、缓存位图、画笔在窗口关闭或换肤后释放；不要在 55 ms 动画里每帧创建大位图或几十个新画笔。连线开启时只复用三条波浪笔，断开时不再调用 `EnsureWirePens`；隐藏后停画，内存才不会被重新设计推高。
4. 替换图标后重新发布单文件 EXE，并确认 EXE 图标、任务栏、托盘和品牌大标志四处一致；改版本号后同步更新 README 截图与说明。
