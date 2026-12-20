# 每日安排 · DailyPlan

极简、亮色卡片、完全离线、常驻系统托盘的 Windows 每日计时与学习记录工具。  
技术栈与参考项目 `WallpaperDeskClock` 同路线：**C# + .NET Framework 4.x WinForms + GDI+，系统 `csc.exe` 直接编译成单个 exe**，无 WebView、无 SQLite、无 NuGet、无第三方依赖。

## 截图

| 主界面 | 学习记录 |
| --- | --- |
| <img src="docs/main.png" alt="主界面" width="100%" /> | <img src="docs/notes.png" alt="学习记录" width="100%" /> |

**设置页**

<img src="docs/settings.png" alt="设置" width="100%" />

**数据查看**

<img src="docs/data.png" alt="数据查看" width="100%" />

**运行状态**

<img src="docs/stats.png" alt="运行状态" width="60%" />

应用图标由 `assets/icon-source.svg` 原样生成：**透明背景，不重上色、不额外加投影**。浅蓝 `#98C4D8` 是偏移的阴影层，奶油 `#EFD9A0` 是表盘，`#FEFEFE` 是两处高光；exe、标题栏、页头和桌面快捷方式使用它。

系统托盘使用单独重绘的 `DailyPlan.tray.ico`（源文件 `assets/tray-icon-source.svg`）：保留奶油表盘与浅蓝投影，但增加深色 `#22384A` 描边、加粗的 `#1E5D79` 指针和更大占幅，专门保证缩到 16/20/24 px 时仍能看清。`docs/tray-icon.png` 是 64 px 预览，`docs/tray-preview.png` 对比了 16–48 px 在深色/浅色任务栏上的实际大小与 3 倍放大效果。

## 快速开始

1. 双击桌面 `DailyPlan` 快捷方式，或直接运行 `DailyPlan.exe`。需要 Windows 10/11 自带的 .NET Framework 4.x，无需安装、无需管理员权限。
2. 首次运行自动生成默认计时器：学习 3 小时、锻炼 1 小时、户外 0.5 小时。
3. 主界面点击任意一行即可开始/暂停；同一时刻只运行一个计时器，点击另一个会自动暂停当前。主界面固定只占 3 张计时卡片的高度，第 4 个及以后在列表内用滚轮**按整行**滚动，不会出现半截卡片或文字叠到页头/底栏。
4. 所有窗口都是标准浅色标题栏窗体：拖动标题栏即可移动，按 `Esc` 或点标题栏 `×` 关闭。关闭主界面只是销毁窗口，计时继续在托盘中运行；首次关闭主窗会弹出一次托盘提示。单击托盘图标重新打开，右键打开菜单。
5. 设置页勾选“开机自动启动”后写入 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，登录后以 `--autostart` 静默驻留托盘。**默认不修改开机启动项。**

命令行参数（主要给测试/便携使用）：

```text
DailyPlan.exe --data-dir D:\DailyPlanData   把数据放到指定目录，不读写开机启动项
DailyPlan.exe --autostart                   启动后只驻留托盘，不显示主界面
```

## 功能

- **亮色卡片界面**：排版参考 `WallpaperDeskClock`——浅灰蓝底 `#F3F7F9`、白色圆角卡片、除主窗外的页头图标 + 标题 + 副标题、分组小标题、白底细边框按钮和蓝色主按钮。主色取自新图标的浅蓝并压深为 `#2F7491` 以保证文字对比度；奶油色只用于“已达标”等完成态。Win11 下启用 DWM 圆角并强制浅色标题栏。
- **每显示器 DPI 感知**：参考 clock 的 `ScaledForm`，所有窗口自己接管 `WM_DPICHANGED`。主窗在 96↔120 DPI 切换时释放并重建字体/画刷/画笔、客户区、3 行视口与底部控件；设置/记录/数据查看/运行状态继承 `DpiForm`，缩放整棵控件树并同步 OwnerDraw 缓存字体与行高。跨屏拖动后卡片、滚动条、按钮和字体保持同一比例，拖回原屏恢复原始尺寸。
- **极简主界面**：标准浅色标题栏窗 + 自绘计时卡片：进行中为浅蓝底/深蓝计时数字，已达标为奶油底/琥珀色数字，待机为白底。内容区页头只保留应用图标和日期，不再显示“每日安排 / 今日计时 / 共 N 项”；窗口固定为 420×444，恰好容纳 3 张卡片，上下留白进一步压缩（页头顶部 6px、底部 8px，卡片区上下各留 6px），卡片高度 110、卡片间距 8，计时数字 37px、圆形按钮 46px。第 4 项起出现滚动条；滚动采用整行步进，只绘制完整落在 3 行可视区内的卡片（`TextRenderer` 不服从 GDI+ 裁剪，半行绘制会越过裁剪区叠字，因此不能按像素偏移）。底部只显示“准备开始”或“计时进行中”，不再带“自动保存”字样。
- **学习记录 / 设置 / 数据查看 / 运行状态**：全部重排为同系列浅色卡片窗；设置页按“计时器列表 → 编辑计时器 → 启动与日切 → 导出与数据”分区，运行状态沿用 clock 的窄卡片 + 右侧大号等宽数字布局。
- **清除单个计时器今日计时**：设置页选中某个计时器后点红色“清除计时”，弹窗确认（默认按钮“否”）后只清除该计时器当天的累计与片段；计时器本身、其他计时器、历史日期都不受影响。若它正在运行会先暂停。
- **永久删除计时器**：设置页选中后点红色“删除计时”，弹窗确认（默认按钮“否”）。删除后立即从主界面和设置列表消失、不能恢复；若正在运行会先暂停，并清除它今天的累计与片段。更早历史日期仍保留在数据查看、导出与原始日志中。实现上是在 `timers.tsv` 追加删除墓碑版本（归档列写 `2`），不篡改旧版本，因此重启后删除状态仍然有效。
- **数据查看**：设置页“查看数据”或托盘菜单“查看数据…”打开。左侧看每个计时器的实际累计时间、目标与完成度；右上逐段列出每次暂停保存的起止时刻和时长（正在运行的片段标为“进行中”并实时更新）；右下只读预览当天学习记录。支持前一天/今天/后一天切换。
- **计时**：正计时到目标，达到目标托盘气泡提示一次并继续累计超时，不强制停表。
- **设置页**：新增、改名、修改目标（小时/分钟分开，不再重叠）、上移/下移、归档/恢复、清除计时、删除计时；修改目标只影响当天及以后，历史目标保留。可改每日重置时间（默认 0 点，可改 4 点等）。窗口保持 600×734，上下留白压缩后卡片高度调整为 168/190/134/97，列表行高 39，编辑区输入框高 36，主要操作按钮高 38。
- **学习记录**：按天查看，每条记录是独立纯文本文件，保存创建时间和最后修改时间；支持 `Ctrl+Enter` 保存、编辑、移入回收目录。未保存切换时会询问。
- **导出给 AI**：设置页一键导出近 7 天 / 近 30 天 / 全部，生成 `exports/ai-context.md` 和 `exports/daily-export.json`。导出不只是完成度：Markdown 增加“计时片段（每次暂停保存一段）”，JSON 增加 `segments` 数组（`timer_id / timer_name / start_at / end_at / duration_sec / running`），每段起止时间和时长都能直接查看。不调用任何网络或 AI 接口。
- **系统托盘 + 运行状态**：参考 `WallpaperDeskClock` 的 `StatsForm`，托盘菜单增加“运行状态”，每秒刷新进程 ID、CPU 占用、专用工作集、线程数、运行时长。
- **本地备份**：每天首次启动把 `data/` 复制到 `backups/YYYY-MM-DD/`，保留最近 14 天。
- **硬件扩展**：本轮不实现串口/网络。计时逻辑在 `TimerEngine` 中独立于界面，后续可加硬件适配器。

## 托盘、启动方式与文件完整性

启动方式与参考项目 `WallpaperDeskClock` 一致：

- 桌面 `DailyPlan` 快捷方式**直接指向 `DailyPlan.exe`**，没有 PowerShell / VBS / CMD 启动器；
- 托盘就是 `NotifyIcon { Icon = LoadAppIcon(), Text = "每日安排", Visible = true }`，之后挂菜单，没有定时重注册、没有动态改托盘图标；托盘专用 ICO 按系统小图标尺寸加载，缺失时回退到 exe 旁边的 `DailyPlan.ico`；
- 开机自启写 `HKCU\Software\Microsoft\Windows\CurrentVersion\Run`，值为 `"DailyPlan.exe" --autostart`。

**托盘图标不显示的一个关键原因是文件完整性标签**：如果程序目录是从沙箱/受限工作区继承的 `Low Mandatory Level`，从该目录启动的进程也会是低完整性级别，Explorer 会忽略它的托盘图标，写 `HKCU\...\Run` 也会被拒绝。参考项目目录是 `Medium`，所以正常。

本目录已经用下面的命令恢复为正常的 Medium：

```bat
icacls "C:\Users\xkzm\Desktop\Deepseek Harnesss\每日安排" /setintegritylevel (OI)(CI)M
```

`build\unblock.ps1` 还会在每次编译后把 `DailyPlan.exe` 的完整性级别设为 Medium，并清除 `Zone.Identifier`。

### SmartScreen

`DailyPlan.exe` 与 `WallpaperDeskClock.exe` 一样没有商业代码签名证书。两者都是本地 `csc.exe` 编译、无网络来源标记的 exe。若 Windows 仍对某个**新编译的 exe 哈希**弹出“Windows 已保护你的电脑”，这是 SmartScreen 的未签名应用信誉机制，不是托盘代码或启动器能解决的。可选：

1. 点一次“更多信息 → 仍要运行”，Windows 会记住这个固定 exe，之后直接双击 exe 或快捷方式不再提示；
2. 使用受信任的代码签名证书签名（唯一能在新机器/新哈希上稳定通过的方式）。

本程序**不安装任何根证书、不修改 Defender/SmartScreen 全局设置，也不再使用隐藏启动器绕行**。

## 数据目录

默认都在 `DailyPlan.exe` 同目录，便携运行：

```text
DailyPlan.exe
DailyPlan.ico                 图标（也可只保留 exe，图标已内嵌）
DailyPlan.tray.ico            托盘专用高对比重绘图标（缺失时回退到 DailyPlan.ico）
config/settings.ini           day_start_hour=0
data/timers.tsv               计时器版本化定义，只追加
data/days/YYYY-MM-DD.log      当天计时事件，制表符分隔，只追加
data/notes/YYYY-MM-DD/*.txt   每条学习记录一个文件
data/trash/                   被删除的记录文件
exports/ai-context.md         给 AI 的 Markdown 摘要
exports/daily-export.json     固定结构 JSON
backups/YYYY-MM-DD/           每日备份，保留 14 天
logs/error.log                只记异常，256 KB 轮转
```

### 计时事件

```text
S  2026-12-20T01:05:00.000Z  study
H  2026-12-20T01:05:15.000Z  study
P  2026-12-20T01:35:00.000Z  study  1800
R  2026-12-20T02:00:00.000Z  study
```

实际用制表符分隔。`S` 开始一段，`H` 是 15 秒心跳，`P` 是暂停/结算及该段秒数（**每按一次暂停就追加一条独立 P 记录，这就是一段学习时间的持久化片段**），`R` 是设置页“清除计时”写入的重置事件：只把该计时器当天累计归零，旧事件保留用于审计，数据查看和导出从 R 之后重新计算。

- 运行中由托管核心 `TimerEngine` 负责状态；界面 250 ms 刷新只负责重绘，不写数据库；暂停、切换、退出、睡眠截断、跨日拆分都会把当前段写成一条 P 片段。
- 崩溃或断电后重启，只结算到最后一条 `H`，最多损失 15 秒；停机时间不算。
- 系统休眠导致心跳间隔超过 45 秒时，在最后心跳处截断，醒来后另起一段。
- 跨过日切时间自动在边界拆段：旧日写 `P`，新日写 `S`。
- 暂停/退出时立即落盘并 `Flush(true)`。

### 学习记录文件

```text
created=2026-12-20T01:12:03.000Z
updated=2026-12-20T01:12:03.000Z
---
读完所有权章节，仍然不理解 Pin。
```

删除是移动到 `data/trash/`，不直接抹掉。

## 内存验收

口径与参考项目一致：**任务管理器“内存”列 = 专用工作集 `PrivateWorkingSetSize`**，通过 `GetProcessMemoryInfo` EX2 读取；不是包含共享页的 `WorkingSet64`。

实测环境：Windows 11，.NET Framework 4.8，数据目录隔离。亮色版用 `tools\measure.ps1 -Cycles 3` 复测了主窗开关；四窗口同时打开一行保留上一版采样作量级参考。

| 场景 | 专用工作集 | 专用提交（PrivateUsage） |
| --- | ---: | ---: |
| 托盘待机（亮色版，无窗口、无计时） | 0.39 MB | 20.71 MB |
| 主界面打开、空闲（亮色版 3 轮） | 5.64 MB（首次）/ 3.40–4.26 MB（后续） | 21.9 MB 左右 |
| 关闭主窗回到托盘（亮色版） | 0.30 MB（修剪后；单次采样 3.29 MB） | 21.9 MB 左右 |
| 主界面 + 设置 + 记录 + 运行状态（上一版全开参考） | 6.48 MB | 22.73 MB |

- 亮色版复测中，托盘待机与关闭主窗修剪后都低于 1 MB；主窗空闲首次 5.64 MB、后续稳定在 3.4–4.3 MB。
- 上一版四个窗口全开时专用工作集 6.48 MB；本轮只重排界面，未重新采样四窗同时打开。
- 专用提交约 21–23 MB，是 .NET Framework/WinForms 运行时保留的已提交虚拟内存，不是常驻物理内存；参考项目的 3–4 MB 也是专用工作集口径。**如果你的硬约束包含“提交大小也必须 ≤10 MB”，这套托管栈不满足，需要换原生 C++/Win32 重写。**

内存控制手段：

- 启动只建 `AppContext` + `NotifyIcon`，不预创建任何窗体。
- 设置、记录窗口打开才创建，关闭即 `Dispose`，丢掉引用后 `GC.Collect` + `SetProcessWorkingSetSize(GetCurrentProcess(), -1, -1)`；用伪句柄，不依赖 `Process.Handle` 权限。
- 主界面自绘，缓存字体/画刷，仅可见时开 250 ms UI 定时器且只在秒变化时重绘。
- 心跳定时器只在有计时器运行时开启；托盘空闲时没有周期任务。
- 导出逐日流式读写，不把全部历史载入内存。
- 不调用 `GC.Collect` 轮询，只在启动、关窗、导出后修剪。

复测：

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File tools\measure.ps1 -Cycles 5
```

## 从源码构建与测试

```bat
build\build.bat           :: 编译 DailyPlan.exe
build\build.bat test      :: 编译并运行核心自测（77 项）
build\test-ui.bat         :: 编译并运行 UI 事件链自测（40 项）
build\shots.bat           :: 重新生成 docs 下的界面截图
build\gen-icon.ps1        :: 从 assets\icon-source.svg 重新生成 DailyPlan.ico
build\gen-tray-icon.ps1   :: 从 assets\tray-icon-source.svg 重新生成 DailyPlan.tray.ico
build\unblock.ps1         :: 清除 Zone.Identifier，并把 exe 完整性级别设为 Medium
```

当前测试结果：

- 核心自测：77 项通过，覆盖默认计时器、开始/暂停/切换、达标提示、崩溃恢复、休眠截断、跨日拆分、目标历史、归档、排序、记录增改删、AI 导出（含 Markdown/JSON 计时片段）、逐段暂停保存、按计时器清除今日计时及重启后保持归零、清除运行中计时器、永久删除计时器（墓碑持久化、今天数据清除、历史日期保留、导出保留、删除运行中计时器）、日切时间。
- UI 事件链：40 项通过，覆盖托盘菜单精简与数据入口、主窗/设置/记录/数据查看/运行状态的按需创建与关闭销毁、设置页增改归档排序、清除所选计时器今日计时、删除计时器及列表移除、日切设置落盘、记录新增与编辑、数据查看片段数量与记录预览、主窗整行滚动与越界保护、运行状态内存显示。

源码结构：

```text
src/
  Program.cs       入口、单实例、自启动注册表、Win32 声明
  AppContext.cs    托盘、心跳调度、窗口生命周期、内存修剪、导出入口
  Paths.cs         目录约定、原子写、追加日志、错误日志、每日备份
  Settings.cs      settings.ini、时间/日期/时长工具
  TimerCore.cs     计时状态机、事件日志、恢复、历史目标查询
  Notes.cs         纯文本学习记录
  Exporter.cs      ai-context.md / daily-export.json
  Theme.cs         亮色配色、DWM 浅色标题栏、Card/SoftButton/SoftSwitch/FieldBox/LogoBox
  DpiForm.cs       每显示器 DPI 基类：WM_DPICHANGED、控件树/字体缩放、精确客户区修正
  MainForm.cs      浅色标准标题栏主窗 + 自绘计时卡片
  SettingsForm.cs  四张卡片的浅色设置窗
  NotesForm.cs     日期导航 + 记录列表 + 正文编辑的浅色记录窗
  DataForm.cs      数据查看：计时总览 + 逐段片段 + 只读学习记录预览
  StatsForm.cs     运行状态窗（PID/CPU/专用工作集/线程/运行时长）
tools/measure.ps1  真实进程内存采样（外部 GetProcessMemoryInfo）
tests/             核心自测、UI 事件链、离屏截图、DpiProbe 跨屏 DPI 探针
```

## 已知边界

- 只支持 Windows 10/11。
- 不联网、不自动更新、不做云同步。
- 默认单计时器运行；底层分段时间模型支持以后扩展多活，但当前界面按单活处理。
- “清除计时”只清除所选计时器当天的累计和片段，不会删除计时器定义，也不会改写历史日期；清除记录以 R 事件保留在当天日志中。
- “删除计时”是永久移除定义，不能恢复；今天的累计/片段会清除，更早历史日期仍保留用于数据查看与导出。
- 混合 DPI 的实时重排依赖 Windows 10 1703+ 的 Per-Monitor V2（程序清单已声明）。主窗设计客户区现为 420×444（100%），125% 对应 525×555；其余窗口已在左屏 100%（96 DPI）↔ 右屏 125%（120 DPI）实测：设置 600×734 ↔ 750×918，记录 660×686 ↔ 825×858，数据查看 840×672 ↔ 1050×840，运行状态 340×356 ↔ 425×445；往返后均精确恢复原尺寸。
- 开机自启动默认关闭，需要在设置页手动勾选。
