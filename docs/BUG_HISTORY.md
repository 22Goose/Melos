# Melos 回归检查索引

此页保留架构规则与播放器兼容性回归标题。详细回归用例见 tests/AFMediaBar.Layout.Tests。为保护反馈人的隐私，公开版本省略原始报告与内部记录。

1. **`RULE-01` 绝不复用长生命周期 SMTC 管理器做跳转回读，也绝不在后台轮询定时器里循环新建管理器**：长生命周期 `GlobalSystemMediaTransportControlsSessionManager` 对 QQ 音乐时间轴存在 5~10 秒缓存滞后（`BUG-012`）；反之，在高频后台定时器里反复 `RequestAsync()` 会导致 WinRT 线程与句柄持续泄漏（`BUG-046`）。正确做法是后台监控用单一事件驱动实例，仅在用户主动拖拽跳转期间按需 `RequestAsync()`。
2. **`RULE-02` 绝不在跳转等待首 400ms 内触发跨进程 UIA `FindBar`，也绝不让悬停预热抢占跳转互斥锁 `Gate`**：跨进程 UIA 树遍历会同步锁住 QQ 音乐 `TXGuiFoundation` 主 UI 线程，导致调进度瞬间卡顿；预热若与真实跳转共用同一 `SemaphoreSlim Gate`，悬停即点会被慢扫描阻塞（`BUG-013`）。
3. **`RULE-03` 绝不用 `string` 覆盖 XAML `<ToolTip>` 控件实例**：把声明式 `<ToolTip>` 替换成字符串并在过期后 `SetValue` 还原，会触发 WPF 致命异常 `ToolTip cannot have a logical or visual parent` 导致进程闪退（`BUG-042`）。临时状态提示必须走独立内联文本条。
4. **`RULE-04` 绝不在 WPF UI（STA）线程的 `WndProc` / `WM_POWERBROADCAST` 回调内同步执行压缩 GC 或 `GC.WaitForPendingFinalizers()`**：锁屏/息屏电源广播在 STA 线程同步等待 COM 终结器会引发跨线程互等死锁（`BUG-044`）。UI 线程只做无阻塞节流，重度 LOH 压缩与工作集交还必须下放串行后台工作线程。
5. **`RULE-05` 绝不在 `MemoryPruneLevel.Idle` 档停掉轮询型播放器时间轴**：酷狗音乐、foobar2000 DUI 依赖周期读取窗口状态推进进度与歌词；用户静听不操作键鼠进入 `Idle` 后若停表，第 2 首歌起进度与歌词永久停摆（`BUG-017`）。只允许在 `Idle` 降频保活，直到 `MemoryPruneLevel.DisplayOff` 才停表。
6. **`RULE-06` 绝不在悬停预热时 `ShowWindow` 唤醒隐藏/最小化播放器，且后台探测窗口释放时必须同步隐藏伴生辅助窗**：后台 `SW_SHOWNOACTIVATE` 唤醒 QQ 音乐主窗会带出附属绿点白条辅助窗，仅隐藏主窗会残留不可点击的白色小条（`BUG-031`）；网易云 CEF 宿主一旦调用 `ShowWindow` 更会弹窗抢焦点（`BUG-022`）。
7. **`RULE-07` 绝不对跨进程 `SetParent` 到 `Shell_TrayWnd` 的子窗执行同步重绘、同步 `ShowWindow` 或跨线程 `Dispatcher.Invoke`**：跨进程 `SetParent` 会隐式 `AttachThreadInput`，与 Explorer 构成 AB-BA 死锁温床（`BUG-001`、`BUG-002`、`BUG-003`）。必须做到：`SetParent` 前置 `WS_EX_NOPARENTNOTIFY`、`WM_MOUSEACTIVATE` 直返 `MA_NOACTIVATE`、`SetWindowRgn` 必传 `bRedraw: false` + 异步 `InvalidateRect`（失败退回 `0×0` 空区域而非 `IntPtr.Zero`）、`Visibility` 与 `SHAppBarMessage` 前先用 `SendMessageTimeoutW(WM_NULL, 120ms)` 探活、所有非 UI 线程改走 `BeginInvoke`。
8. **`RULE-08` 绝不在 240 Hz 拖拽缩放逐帧修改 HWND 尺寸，绝不在固定包络激活时覆写 `PanelRoot.Margin` / `Window.Width`，绝不在热路径分配未冻结画刷或漏解绑 `VisualBrush`**：逐帧 `SetWindowPos` 会与 WPF MIL 异步位图错位引发跳闪（`BUG-032`）；固定包络下改写边距/宽度会导致按 `Esc` 裁切右侧 110 DIP（`BUG-034`）；未冻结画刷与未置空的 `VisualBrush.Visual` 会直接引发内存与句柄上涨（`BUG-048`）。
9. **`RULE-09` 绝不让高频只读刷新消费单次确认状态机，也绝不用纯半径容差放行未移动的跳转回读**：歌词帧刷新必须调无副作用 `PanelSeekConfirmation.Peek` 而非 `Read`，防止提前吞掉 `TimedOut` 反馈（`BUG-011`）；长曲目像素容差大于小步长跳转量时，必须校验朝目标方向的真实位移并排除自然播放轨迹（`BUG-011`、`BUG-021`）。
10. **`RULE-10` 切换会话后核对当前页面归属，直接管理后台进程**。异步渲染完成前不能读取前一会话的内容。避免使用多层外壳启动常驻进程，退出时确认子进程一同退出。

## 播放器兼容性问题

### BUG-064｜网易云 `3.1.44` 在跨屏 / 混合 DPI 副屏下 CEF MSAA 坐标垂直偏移 156 px 导致全部拖动跳转失效并误抢焦点

### BUG-065｜网易云 `3.1.44` 底部播放/暂停按钮 MSAA Role 变为 `57`（`ROLE_SYSTEM_BUTTONMENU`）导致关 SMTC 后台播控失效

### BUG-066｜网易云 `3.1.44`「相似歌曲」切歌时 SMTC 标题滞后数秒，兜底逻辑误把上一首歌名贴到新 song id 上

### BUG-067｜网易云 `3.1.44` 切歌时 `WindowsMediaController` 事件延迟 6–8 秒且兜底空读误落入 2 秒空闲休眠，导致新曲元数据与进度卡滞

### BUG-068｜酷狗 `20.1.61` 限免/VIP 试听曲目将底栏时间文本覆写为 `'限时免费听'` 且锁争用误算空读清零进度，导致「下一首没进度/歌词不动」

### BUG-069｜酷狗 `20.1.61` `kugou_ui` 常驻 `WS_EX_LAYERED` 且最小化客户区缩为 `276×45`，导致最小化/托盘态拖动进度 100% 失效

### BUG-070｜酷狗 `FindFooter` 未跳过不可见的歌词写真子树 `root/2`，导致 MSAA 扫描与拖动卡滞 2.5–15 秒

### BUG-071｜酷狗取消喜欢触发模态「安全验证」后禁用主窗并霸占信号量锁 3.4 秒

### BUG-072｜酷狗跑马灯标题 `shift=9` 必判失配，且 SMTC 将专辑名置于 `AlbumArtist` `《...》` 削弱高清封面匹配

### BUG-073｜酷我 `9.6.0.0` 在 175% DPI 屏下内部量化缩放为 `1.50x`，`KuwoFooter.Read` 硬用系统 DPI 导致 100% 返回 `null`

### BUG-074｜酷我 `VipMusicPageDlg` 弹窗禁用主窗拦断播控，且最小化/托盘态 `KuwoFooter` 与 `WM_APPCOMMAND` / `TryOpen` 全失效

### BUG-075｜酷我 `KuwoFooter.FindHeart` 5 个单像素边缘探针在 `1.50x` 下全部落空导致红心 100% 失效

### BUG-076｜酷我真实音频由 `KwService.exe` 输出而非 `kwmusic.exe`，导致音频会话/频谱/独立音量失配

### BUG-077｜酷我独立模式缺少共享内存实时进度、拖动跳转、在线逐字歌词与高清封面，且保留无效循环死钮

### BUG-448｜整版发布时网站与便携包检查误用三段版本号
- **版本 / 提交**　V2.0 发布预检 · P1
- **来源**　本机发布演练，安装器与应用将末位为零的版本 2.0.0 显示为 V2.0。
- **涉及文件**　website/scripts/verify-downloads.mjs、tests/release-consistency.test.mjs、InstallerPrerequisiteTests.cs。
- **根因**　网站直接拼接清单中的数字版本，下载检查也将数字版本拼入文件名，和发布脚本的标签不同。
- **修复**　网站按发布脚本规则生成标签，便携包测试直接调用应用的版本显示策略。保留精确的 URL、字节数和摘要检查。
- **回归锚点**　BUG-448 版本标签用例覆盖零修订、非零补丁、四段版本和错误标签。DownloadsAndConnectionGuide_Bug378 同时核对发布页、安装包与便携包。

### BUG-449｜混合缩放下拖动起点偏移，局部遮挡检查可能漏掉按钮
- **版本 / 提交**　V2.0 → V2.0.1 · P1
- **来源**　不同缩放下胶囊点不动的反馈。代码复核与坐标回放发现以下两条路径，尚不能据此确认所有原始反馈的根因。
- **涉及文件**　TaskbarWindow.xaml.cs、TaskbarClickDiagnostic.cs。
- **根因**　布局按 WPF 画布比例放置，拖动却按任务栏比例读取起点。两者暂时不一致时，600 像素在 150% 画布上是 400 个逻辑单位，按 125% 还原却只有 500 像素。另有局部遮挡只覆盖胶囊两端或上下区域，原中线九点会漏掉。
- **修复**　拖动使用与布局一致的画布横纵比例，未定位时不启动拖动。手动检查遮挡时增加两端和上下区域采样，不发送点击，不增加常驻轮询。
- **回归锚点**　TaskbarInputBoundaryTests.Bug449、TaskbarClickDiagnosticTests.Bug449。覆盖横竖任务栏、负屏幕坐标、混合比例换算与隐藏测试窗口的物理区域。

### BUG-450｜更新清单已写入，但 Pages 构建请求返回 403
- **版本 / 提交**　V2.0 → V2.0.1 · P1
- **来源**　GitHub Actions 49157498260。发布安装包与写入两个分支成功，主动请求重新生成官网返回 403，最终检查超时。稍后公开清单已更新。
- **涉及文件**　.github/workflows/release.yml、DeliveryBoundaryTests.cs。
- **根因**　两个写入清单的任务只声明内容写权限，缺少 Pages 构建权限。
- **修复**　仅给发布与重试任务声明 Pages 写权限，保留线上版本和安装包摘要校验。
- **回归锚点**　DeliveryBoundaryTests.Bug450，另需实发时验证 Pages 实际响应。

### BUG-451｜面板设置贴靠播放卡片时底边高出一截
- **版本 / 提交**　V2.0 后续设计修订 · P2
- **来源**　用户截图。175% 缩放下，右侧设置面板比左侧播放卡片高约 17 像素。
- **涉及文件**　FullPanelPreferencesWindow.xaml、FullPanelPreferencesWindow.xaml.cs、FullPanelPreferencesWindow.Controls.cs、PanelLyricTimingControl.xaml。
- **根因**　定位时把包含透明阴影的外窗与卡片内容对齐，忽略了内侧的阴影留白。分数缩放下，两侧留白合并取整还会带来一像素的浮动。
- **修复**　先对齐可见表面，再换算为物理窗口坐标。逐边对阴影取整，保持底部或顶部锚点。统一四张背景预览的高度，重排常用选项和歌词校准。
- **回归锚点**　FullPanelPresentationSettingsTests 的 Bug451 用例覆盖左右侧、上下边、负屏幕坐标、100% 到 225% 缩放及横向空间不足的情况。

### BUG-452｜汽水音乐的任务栏浮窗在部分缩放下截住胶囊点击
- **版本 / 提交**　V2.0 → V2.0.1 · P1
- **来源**　Windows 10 22H2 真实来宾，1920×1200。100% 下 19 个位置全落入汽水音乐，125% 下 5 个位置被挡，150% 下该浮窗消失。
- **涉及文件**　TaskbarOverlayOwnerPolicy.cs、TaskbarOccupiedAreaProbe.cs、TaskbarOccupiedAreaServiceTests.cs。
- **根因**　汽水的 Chromium 小窗从横向任务栏顶边向下伸出屏幕。之前只把系统控件和完全落在任务栏内的受支持工具条计为占用，小窗即使实际接收鼠标也被排除。
- **修复**　沿用任务栏命中取样。实际命中且进程、窗口类、尺寸和边缘均符合汽水小窗时，在自动避让中扣除它占用的位置。普通浮窗与单纯处于上层的透明窗口不参与，无需转发点击或关闭其他程序。
- **回归锚点**　TaskbarOccupiedAreaServiceTests.Bug452，覆盖 100% 到 200% 实测窗口，包括 175% 缩放下底边对齐而顶边高出 2 像素的情况及反例。

### BUG-453｜更新直连持续低速时无法利用更快的下载线路
- **版本 / 提交**　V2.0.2 · P2
- **来源**　更新耗时较长的用户反馈。本机曾耗时 4 分 46 秒完成默认网络的安装包下载与校验，未在反馈人设备上复现。
- **涉及文件**　UpdateDownloadStart.cs、UpdatePackageDownloader.cs、UpdateService.cs、UpdateCeremonyCardWindow.xaml.cs。
- **根因**　下载器按固定顺序尝试，直连持续收到数据时不会触发空闲超时，后续加速地址也就没有机会参与选择。
- **修复**　测速和安装包下载独立于应用代理，检查更新和其他功能沿用原网络设置。用户发起下载且无可用本地副本时才并行试读最多四条线路，复测开头突发高速的线路，选取实测较快的响应并复用首段和连接。初期持续低速且有测速合格的备用线路时可换线一次，保留原线路兜底。选路时显示独立提示并允许取消。每次重试独立下载并核验整包 SHA-256。
- **回归锚点**　UpdateDownloadRoutingTests.Bug453、UpdatePackageRecoveryTests.Bug453。覆盖响应头快但传输慢、错误页、超时、取消、摘要不符、单源、复用和回退。

### BUG-454｜已连接但歌名为空时仍提示重新配置播放器
- **版本 / 提交**　V2.0.2 · P2
- **来源**　用户反馈已开启 Spotify 相关设置，播放时仍提示「还没传来歌名」。已用模拟会话复现两条路径显示同一提示，反馈设备的实际连接状态尚未核实。
- **涉及文件**　RunningPlayerDiagnosticService.cs、TaskbarFullPanelWindow.xaml.cs、ExtraFeaturesViewModel.cs、ExtraFeaturesPage.xaml、MainWindow.xaml.cs、MediaSourceMenu.cs。
- **根因**　面板将「有音频活动但未连接」与「已连接但标题为空」合并，设置页的指引也沿用首次接入步骤。会话变化和诊断结果到达时间不同，旧结果还可能遮住当前播放器。
- **修复**　按连接状态显示下一步。已连接时保留重新检测和选源，手动选择时可恢复自动跟随。设置页在来源或歌名有无变化时更新诊断。打开切换菜单时读取可选来源及歌名，仍按原会话键选择。Spotify 重试提示按 Windows 是否显示歌名提供排查建议。
- **回归锚点**　ConnectionFeedbackTests.Bug454、ConnectionGuideTargetTests.Bug454、MediaSourceMenuTests.Bug454、SettingsPersistenceServiceTests.Bug454。覆盖音频活动、空标题、允许列表、旧扫描结果、多来源、标题恢复和页面退出。

### BUG-455｜更新提示和安装确认的主按钮偏离正文左边缘
- **版本 / 提交**　V2.0.2 · P3
- **来源**　用户提供的安装确认截图。用中文手动安装状态复现，主按钮比标题和版本标记向右偏约 27 DIP。
- **涉及文件**　UpdateCeremonyCardWindow.xaml、StringsEn.cs、UpdateWindowAndCapsuleTests.cs。
- **根因**　底部横向堆叠容器按文案计算宽度并整体靠右，文字长度决定按钮组的起点。
- **修复**　两组按钮分别沿用日志和正文的实际宽度，主按钮填充余量。单按钮保留提示空间，长文案可以自然扩展。失败时将前往下载页的链接放到左侧，避免挤开重试按钮。缩短英文下次启动安装按钮的文字。
- **回归锚点**　UpdateWindowAndCapsuleTests.Bug455，另以 192 DPI 离屏渲染核对中英文的更新、安装和重播状态。

### BUG-456｜默认卡片的大面积蓝色封面偏灰
- **版本 / 提交**　V2.0.2 后续 · P3
- **来源**　用户提供的 Lovefool 卡片截图，已用截图中的封面取色复现。
- **涉及文件**　PanelColorFieldPolicy.cs、TaskbarFullPanelWindow.Appearance.cs。
- **根因**　深色卡片叠加灰黑底色，蓝色主光和黄色反光大范围混合，进一步降低了饱和度。
- **修复**　按主色面积和色度保留底色，限制互补色反光强度，歌词对比度不足时降低提亮幅度。保留纸白、黑白及柔和配色的处理。
- **回归锚点**　PanelColorFieldPolicyTests.Bug456，覆盖蓝黄封面、低彩度背景和多色相歌词对比度。

### BUG-457｜播放卡片设置齿轮残留圆形底和焦点环
- **版本 / 提交**　V2.0.2 后续 · P3
- **来源**　用户反馈右上角齿轮悬停、点击和静置时的表现。
- **涉及文件**　HiFiPanelResources.xaml、TaskbarFullPanelWindow.xaml、TaskbarFullPanelWindow.Preferences.cs。
- **根因**　按钮将键盘焦点、方形封面背景和固定状态分别画成圆形，实心图标跟随固定状态。
- **修复**　移除圆底和环，悬停显示线框，按下和本卡片设置打开时填白，静置渐隐。键盘焦点保留下划线，更新角标独立显示。
- **回归锚点**　FullPanelResizeTests.Bug457，另用离屏卡片核对图标各状态。

### BUG-458｜展开卡片首句上方留空，末句下方缺少上下文
- **版本 / 提交**　V2.0.2 后续 · P3
- **来源**　《CHIHIRO》开头及中段的双语卡片截图，与 Melos Suite 三行原稿对照。
- **涉及文件**　TaskbarFullPanelWindow.Lyrics.cs、LyricMotion.cs、Preferences.cs、TaskbarFullPanelWindow.xaml。
- **根因**　缺少前一句时仍保留行高。第三行限定为滚轮模式的后续行，双语和平面模式均隐藏它，末句也没有前两句的数据。
- **修复**　按有效歌词选择三行，首尾复用第三个槽位，统一译文、定位和切句几何。间奏保留专用光丝空间。
- **回归锚点**　MelosSuiteTests.Bug458_BilingualEdgeRowsStayInOrderAndSeekToTheVisibleLine、Bug458_ShortSongsHaveNoDuplicateEdgeRow。

### BUG-459｜切歌或频谱采集时任务栏可能失去响应
- **版本 / 提交**　V2.0.3 · P1
- **来源**　在同时使用播放器和任务栏美化工具的环境中收到多次反馈。未获得故障时的线程栈，未证实特定播放器或第三方工具导致死锁。
- **涉及文件**　AudioMonitorService、AudioCapturePump、AppIconService、CapsuleResizeCoordinator、TaskbarWindow、TaskbarFullPanelWindow、UpdateService、UiFreezeWatchdog。
- **根因**　已确认频谱读取和设备重连在界面线程执行。主题通知即使只改变强调色，也会重设图标和胶囊表面。尺寸动画在不同像素宽度重复提交裁剪区域。以上为可达的阻塞或重复调用路径，现场整条任务栏卡死的直接触发条件待确认。
- **修复**　按需在同一后台线程采集、计算和释放音频设备，界面读取最近结果。按实际变化刷新图标和表面，伸缩期间复用安全范围内的绘制区域，保留精确点击和读屏支持。保护卡片激活，异步等待更新设置写入。卡顿时仅在本机原有日志中附当前操作名。
- **回归锚点**　TaskbarStallTests.Bug459、TaskbarInputBoundaryTests.Bug449、UpdateThreadingTests、SettingsActivationGuardTests。覆盖采集阻塞、息屏与重置、首尾对齐、五档缩放、焦点变化和退出取消。

### BUG-460｜暗色封面卡片发灰，逐字高亮与进度条取色不一致

- **版本 / 提交**　V2.0.3 后续 · P3
- **来源**　《Broken String》双语卡片截图，深蓝暗纹配橙红花，进度条偏珊瑚，已唱歌词接近灰白。
- **涉及文件**　PanelColorFieldPolicy.cs、PanelColorFieldPolicy.Focus.cs、TaskbarFullPanelWindow.Appearance.cs、DesktopMusicCardWindow.xaml、DesktopMusicCardWindow.xaml.cs、DesktopMusicCardWindow.Styles.cs。
- **根因**　按绝对彩度判断暗色封面时低估了深蓝的饱和度，互补色大面积叠加使底色发灰。歌词取自背景色，进度条则独立取色。桌面卡片还会以按钮前景色覆盖当前歌词，方形封面另有固定白色画刷。柔和配色还把不透明播放键当作背景光斑压暗。
- **修复**　按暗部可用色域和覆盖面积保留底色，互补色保留在局部反光。默认展开卡片和独立桌面卡片的逐字高亮、未唱文字、译文和上下句沿用进度条取到的封面色，按背景和光斑亮度校正对比度。柔和配色单独处理实心播放键。
- **回归锚点**　PanelColorFieldPolicyTests.Bug460_WarmProgressPigmentColorsWordsWithoutRepaintingDarkBlueField、Bug460_AlbumInkKeepsContrastAcrossHuesAndPaperWithoutColoringGrays、DesktopSecondaryLyricTests.Bug460_DesktopLyricBrushTracksTheArtworkWhenChangingSongs。

### BUG-461｜MusicPlayer2 内嵌歌词被跳过，胶囊优先中文时大卡丢失原文，部分有词歌曲只显示旋律

- **版本 / 提交**　V2.0.4 后续 · P1
- **来源**　本地歌曲内嵌歌词与网上版本不同或搜不到。另有展开卡片在人声段只显示旋律的截图。按截图曲目复测时，能重现联网取词超时，缺少现场日志，无法确定当时的唯一原因。
- **涉及文件**　MusicPlayer2LocalLyrics、LyricsService、MediaSnapshotBuilder、LrclibLyricsProvider、PanelMelodyPolicy、LyricLanguagePresentationPolicy、TaskBarMediaControl、TaskbarFullPanelWindow.Lyrics、DesktopMusicCardWindow.Styles。
- **根因**　原取词入口只看曲目信息和联网来源，切回时又会复用旧结果。各界面共用译文替换规则。联网搜索在慢连接下过早放弃，前后两次更新还可能因当前行是否保留而把补出的行尾当作间奏或尾奏。
- **修复**　对 MusicPlayer2 在后台校验当前本机音轨。按内嵌同步歌词、同名同步 LRC、本地纯文本的顺序读取，均不可用才联网。纯文本标出估算时间，禁用展开卡片的按行跳转。重选时重新读本地，同一曲目刷新进度不读盘。优先中文限定在胶囊，卡片保留双语。利用剩余取词时间等待慢来源，已有更可靠的结果时提前返回。以当前文档和明确时间标记识别间奏，缺少结束时间时保留歌词。
- **回归锚点**　MusicPlayer2LocalLyricsTests、LrclibExactLookupTests.Bug461、PanelMelodyPolicyTests.Bug461、PausedScrubCancellationTests.Bug461、IslandLyricsDisplayTests、DesktopLyricsDisplayTests。覆盖重选、取消、同名异版、无词回退、暂停时歌词晚到及双语切换。

### BUG-462｜间奏时专注模式切换到封面或空白，卡片旋律无法关闭

- **版本 / 提交**　V2.0.4 后续 · P3
- **来源**　用户反馈长间奏时歌词区域表现不一致，希望临近开唱时有轻量的行内提示，并能关闭卡片旋律。
- **涉及文件**　Assets/Focus/media-timeline.js、multiline.js、viewer.js、FocusLyricsWindow.cs、PanelMelodyStage.cs、TaskbarFullPanelWindow.Lyrics.cs、TaskbarFullPanelWindow.LyricMotion.cs、TaskbarFullPanelWindow.Melody.cs、FullPanelPresentationSettings.cs。
- **根因**　专注模式把已知歌词间奏和整曲无同步歌词共用同一占位画面。卡片的旋律样式也没有关闭选项。
- **修复**　有时间标记的长间奏单独占一行，低调显示圆点，按播放位置依次点亮后收起并让下句接上。短换气保留上一句，尾奏不预告开唱。卡片提供静态圆点和关闭选项，保留自动及两种原有样式。本项不处理歌词来源或时间识别问题。
- **回归锚点**　PanelMelodyPolicyTests.Bug462_QuietDotsAndOffSurviveSettingsAndStyleResolution、Bug462_OnlyTheVocalPickupLightsDotsAndTheyClearBeforeTheLyricMoves、tests/focus-paused-cue-timing.test.mjs。

### BUG-463｜浅色卡片打开面板设置后，齿轮发白并带断续深边

- **版本 / 提交**　V2.0.5 后续 · P3
- **来源**　用户提供的浅色歌词卡截图，原版在 192 DPI 离屏复现。
- **涉及文件**　TaskbarFullPanelWindow.xaml、TaskbarFullPanelWindow.Preferences.cs、TaskbarFullPanelWindow.xaml.cs、HiFiPanelResources.xaml、OklchColor.cs。
- **根因**　按下或打开设置时强制白色填充，背后叠放了 1.18 倍深色齿轮。两层齿形的边缘在浅色底上无法重合。宽幅和方形裁切也可能让同一封面的右上角明暗相反。
- **修复**　只保留一枚齿轮，按下和打开仅改变填充。歌词卡跟随播放控件的前景色，直接覆盖照片时复用取色缩略图判断裁切区域的明暗，离开封面布局时恢复动态前景。打开时转过一齿，减少动效时保持静止。
- **回归锚点**　FullPanelResizeTests.Bug457_GearUsesOnlyTheGlyphForPressedAndOpenFeedback、Bug463_SettingsGearReadsTheVisibleCropAndReleasesInkOnLayoutChange。

### BUG-464｜暗底封面的局部暖色和蓝色印字在卡片上混成灰褐色

- **版本 / 提交**　V2.0.5 后续 · P3
- **来源**　用户提供的《Stitches》展开卡片截图，使用截图封面区域和缩小后的 JPEG 样本复现。
- **涉及文件**　PanelColorFieldPolicy.cs、PanelColorFieldPolicy.Pigments.cs、TaskbarFullPanelWindow.Appearance.cs、DesktopMusicCardWindow.xaml.cs。
- **根因**　暗背景近乎无彩色时，中央暖色被选为主色，蓝色印字被投到另一层光。印字缩小后还会被大色块阈值过滤掉。
- **修复**　暗底、中央局部暖色和边缘成片异色同时存在时，用印字色为深底定色。用同一色相绘制展开卡片和桌面卡片的歌词与进度条。继续过滤孤立噪点，保留大面积暖色封面的原色。
- **回归锚点**　PanelColorFieldPolicyTests.Bug464_DarkPortraitKeepsCoherentBlueTypeEvenOnSmallThumbnails、Bug464_MarginalNoiseOrAFullWarmBackdropCannotChooseTheInk。

### BUG-465｜浅色纸边包围彩色照片时，默认卡片误用灰暗底色

- **版本 / 提交**　V2.0.5 后续 · P3
- **来源**　用户提供的《Hollywood Bowl》截图，奶油色纸边、红字和暖色照片。
- **涉及文件**　PanelColorFieldPolicy.cs、PanelColorFieldPolicy.Pigments.cs、TaskbarFullPanelWindow.Appearance.cs、DesktopMusicCardWindow.xaml.cs。
- **根因**　内嵌照片的彩色面积过大，导致整张封面未通过浅色纸张判断。纸边和暖色照片合并成低彩度主色。
- **修复**　核对上沿与中部两侧是否都有大面积浅色留白，用纸色衔接亮面，按印字颜色校正歌词与进度条。仅上方有天空的照片仍沿用原来的取色。
- **回归锚点**　PanelColorFieldPolicyTests.Bug465_PaperFrameCarriesItsPrintedInkButAnOpenSkyDoesNot。

### BUG-466｜透明弹窗和设置页的部分中文小字边缘发硬

- **版本 / 提交**　V2.0.5 后续 · P3
- **来源**　用户反馈部分中文有锯齿。代码中发现多套渲染策略。未取得反馈机器的逐像素对照。
- **涉及文件**　Views/Windows 下的窗口、PopupGlassResources.xaml、HiFiPanelResources.xaml、SettingsAppearanceResources.xaml、GradFlowColorPicker.cs。
- **根因**　部分透明表面依赖自动文字渲染，个别模板又启用面向不透明底的 ClearType 提示，导致相同文字在窗口、弹层和浮层里采用不同的抗锯齿策略。简繁文案在三种内置字重中均有字形。
- **修复**　WPF 窗口、菜单和浮层统一使用 Ideal 排版与灰度抗锯齿。保留用户选用的字体、WebView 排版及系统高对比度颜色。
- **回归锚点**　QuickPanelTests.Bug466_WindowsAndPopupTemplatesUseGrayAntialiasing、Bug466_AllThreeBundledFacesCoverBothChineseTranslations。离屏检查常规、中等、粗体在 100%、125%、150%、175%、200% 下的汉字边缘。

### BUG-467｜设置页首次显示时开关位置与实际值不符，胶囊底色不能完整回显

- **版本 / 提交**　V2.0.5 后续 · P3
- **来源**　用户希望精简卡片设置及胶囊右键菜单。新布局在本机 175% 缩放下首次切到歌词页时，已开启的歌词滚轮和下句预告都显示为关闭。
- **涉及文件**　FullPanelPreferencesWindow.xaml、FullPanelPreferencesWindow.Controls.cs、FullPanelPreferencesWindow.xaml.cs、TaskbarWindow.xaml、TaskbarWindow.xaml.cs、PlayerSketch.cs。
- **根因**　折叠的页面收到选中事件时，开关模板中的滑块尚未创建。原右键菜单用一个是否跟随封面的开关表示四种底色，无法区分透明、磨砂和纯色。
- **修复**　滑块加载时读取当前值并直接定位，后续切换再按动效偏好过渡。底色改为四个可直接选择的示意图，点击后从设置回读唯一选中项，重复选择也不取消。间奏与无歌词分别保存。歌词示例限制标签宽度，避免英文挤掉下句预告。
- **回归锚点**　QuickPanelTests.Bug467_InitiallyHiddenSwitchUsesItsSavedValueWhenTheTemplateAppears、Bug467_EveryMaterialAndMelodyChoiceHasADistinctVisibleSketch。隔离桌面复查首次切页、连续选择、下句预览和两组旋律样式。

### BUG-468｜foobar2000 缩到托盘后同步歌词停住

- **版本 / 提交**　V2.0.5 后续 · P2
- **来源**　[GitHub #16](https://github.com/Yourkaikai/Melos/issues/16)。反馈环境为 2.26.3 Asion。本机使用官方 2.26.4 x64 默认界面、两首静音曲目和“Minimize hides, close exits”复现隐藏窗口后漏读。
- **涉及文件**　FoobarClientTimeline.cs、MediaSessionService.cs、MediaSessionService.PlaybackMode.cs、三语连接指引。
- **根因**　主窗口不可见时，两条无插件读取路径都提前跳过播放器。实测托盘内的状态栏仍持续更新，旧逻辑却在连续三次空读后删除时钟。
- **修复**　优先从同一播放器读取实时进度。隐藏窗口关联新歌需要匹配标题。已知窗口暂时无读数时，系统会话可沿用同曲同进程的时钟，按倍速推进并在暂停时结算。换歌、停止或窗口失效后不得复用旧读数。没有系统会话时要求隐藏窗口唯一且歌名和时长均有效。无插件进度继续只读。
- **回归锚点**　FoobarAdaptationTests.Bug468_HiddenPlayerPrefersActualTimeEvenOnABackwardSeek、Bug468_NeverApplyTheLastTrayClockToANewSongOrStoppedPlayer、MediaSourceSelectionTests.Bug468_HiddenFoobarRetainsOnlyItsOwnClockThroughRepeatedPolls。实播检查连续五次状态栏读数、定时测试歌词、暂停恢复、托盘切歌与停止。

### BUG-469｜手动选择的浏览器切歌后断连，首次歌词未命中后等待过久

- **版本 / 提交**　V2.0.5 后续 · P2
- **来源**　[GitHub #22](https://github.com/Yourkaikai/Melos/issues/22)。反馈环境为 Windows 10 上的 Edge Listen 1 扩展。原机上报的应用标识与等待时长仍待核实。
- **涉及文件**　MediaSessionSelectionService.cs、MediaSessionService.cs、MediaSourceKindPolicy.cs、MediaSourceNameFormatter.cs、MediaSnapshotBuilder.cs。
- **根因**　3 秒后会同时释放旧画面和手动选择。普通浏览器不能自动选回。查询未命中时原有 30 秒空结果缓存会抑制同曲补查，不能据此推断一次等待的实际总时长。
- **修复**　旧画面最多保留 3 秒，手选浏览器可等 15 秒。前 3 秒内仅在没有歧义时接受同家族替代，之后要求原标识。恢复时跳过无状态、视频和图片会话。只有明确的 Listen 1 扩展标识进入专用来源。浏览器歌曲首次未命中且有歌词显示需求时，3 秒后补查一次，换歌取消，连续未命中沿用正常缓存。普通网页仍需用户放行并选择。
- **回归锚点**　MediaSourceSelectionTests.Bug469_ManualBrowserKeepsItsChoiceLongerThanTheOldSong、Bug469_DisconnectClearsStaleWebPlaybackWithoutClearingTheManualChoice、MediaSnapshotBuilderLyricsTests.Bug469_BrowserMissRetriesOnceForTheCurrentRecordingOnly、Bug469_TwoBrowserMissesAreCachedAndDesktopDoesNotRetry、Bug469_AnIndependentCardCanRequestLyricsWithCapsuleLyricsOff、MediaSourceCompatibilityTests.Bug469_OnlyExplicitListenOneIdentityEnablesAutomaticSelection。

### BUG-470｜MoeKoe Music 桌面版从默认来源中遗漏

- **版本 / 提交**　V2.0.5 后续 · P2
- **来源**　[GitHub #18](https://github.com/Yourkaikai/Melos/issues/18)。反馈者在 Windows 媒体中心能看到播放器，未提供实际应用标识。
- **涉及文件**　MediaSourceKindPolicy.cs、MediaSourceProcessResolver.cs、MediaSourceNameFormatter.cs、RunningPlayerDiagnosticService.cs。
- **根因**　默认支持来源未收录该客户端，关闭其他来源时会过滤其独立标识。
- **修复**　按应用标识 cn.MoeKoe.Music 和客户端名称识别独立来源，同步归类名称、音频进程和连接诊断。保留用户指定的来源列表，不借用酷狗桌面版的控制权限。
- **回归锚点**　MediaSourceCompatibilityTests.Bug470_MoeKoeIsRecognizedWithoutOptingIntoOtherSources。检查三种桌面标识、跨别名授权、独立白名单和诊断。未覆盖原客户端实播。

### BUG-471｜媒体会话关闭时读取播放状态可能出现空引用

- **版本 / 提交**　V2.0.5 后续 · P3
- **来源**　本机内存回收日志中的播放状态读取警告。日志缺少调用栈。
- **涉及文件**　MediaSessionGuard.cs、MemoryPruneCoordinator.cs、MediaSessionSelectionService.cs、MediaSessionService.cs。
- **根因**　检查会话后，播放器仍可能退出并清空控制对象，系统也可能返回空的播放信息。旧读取路径对两者都直接取值。
- **修复**　共用判空读取。失效会话不声明正在播放，内存回收继续检查其他会话，保留其他异常日志。
- **回归锚点**　MediaSourceSelectionTests.Bug471_ClosedSessionDoesNotClaimPlayback。覆盖失去控制对象的会话。

### BUG-472｜网易云没有暴露进度条时，点击跳转只得到未确认提示

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　用户截图《讨厌红楼梦》1:05 / 4:02。本机网易云 3.1.45，日志显示 46.15、65.11、61.12 秒均未找到进度条，未派发命令。系统时间轴为 0/0。
- **涉及文件**　NetEaseProgress.cs、NetEaseTransport.cs、NetEaseMediaProvider.cs、MediaSessionService.cs、PanelSeekConfirmation.cs、NetEaseSeekButton、TaskbarFullPanelWindow、DesktopMusicCardWindow。
- **根因**　CEF 无障碍树返回空文档。原有协议只允许网易云在前台时使用，后台缺少可用路径。协议本身可能唤起播放器。悬停预读还可能占用实际跳转的锁。
- **修复**　保留安静的原生跳转，预读独立互斥。确认没有发出指令且客户端支持协议时，两种卡片提供带时间的一次性“打开网易云并跳到…”操作。点击前重查请求、来源和录音，发出后按真实时钟和方向确认。切歌、新请求、过期均作废。常规后台操作不启动协议。
- **回归锚点**　NetEaseRouteTests.Bug472_OpeningNetEaseIsExplicitSingleUseAndRecordingBound、NetEaseTransportTests.Bug472_HoverNeverHoldsTheSeekGateOrOpensThePlayer。本机暂停态用 WPF 按钮事件和播放器实测 65.11 → 68.22 秒。两种卡片中英文 192 DPI 离屏命中通过。

### BUG-473｜MusicPlayer2 多首 MP3 的内嵌歌词被跳过或显示乱码

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　用户反馈多首 MP3 漏读。复测使用独立构造的 MP3 和 MusicPlayer2 2.78 的播放列表样本，未取得反馈者原曲。
- **涉及文件**　MusicPlayer2LocalLyrics.cs、MusicPlayer2LocalLyricsTests.cs。
- **根因**　ID3 多歌手分隔形式、切歌时列表写入时序、扩展歌词标签、错标 Latin-1 的中文及按 MPEG 帧计时的同步歌词均可造成漏读或错误显示。部分标签将多行 LRC 拼成一行。
- **修复**　核实当前本地文件与录音，短暂重试未完成的写入，按顺序匹配歌手，补充歌词字段、编码恢复、时间单位和连写时间戳处理。优先使用内嵌同步歌词、同名 LRC 和本地纯文本，仅在缺少本地结果时联网。保留无时间轴标识。
- **回归锚点**　MusicPlayer2LocalLyricsTests.Bug473_*。43 份文件中 42 份返回本地歌词，未标记为歌词的 SYLT 不采纳。另测重复时间标签、错歌、旧缓存、偏移和纯文本。损坏的 NUL 分隔标签可能只读到第一行。
- **V2.0.6 用户复测**　2026-12-15，反馈者使用 MusicPlayer2 复测，确认 MP3 已优先显示文件内嵌的歌词。

### BUG-474｜任务栏胶囊缺少红心，最薄布局的进度条还会抢占按钮下沿

- **版本 / 提交**　V2.0.5 后续 · P2
- **来源**　用户希望在胶囊收藏，独立保留隐藏频谱。离屏命中复现厚度 70% 时按钮下沿触发进度条。
- **涉及文件**　TaskBarMediaControl.Favorite.cs、TaskbarWindow、MainWindow、TaskbarRestLayoutPolicy、CapsulePreviewLayout、ExperienceSettings、DisplayModesPage 和本地化资源。
- **根因**　收藏状态只接到卡片，胶囊缺少布局与交互入口。薄胶囊透明进度热区与播放、红心的下沿重叠。
- **修复**　新增可独立开关、排序和预览的红心，默认关闭。沿用播放器收藏状态与曲目校验，确认后才填实。极窄、待机、竖向或不支持时让位。调整进度条热区，保留进度线本身可拖动。
- **回归锚点**　CapsuleFavoriteTests.Bug474_*、TaskbarRestLayoutPolicyTests。100%、125%、150%、200% 离屏命中，简中、繁中、英文 192 DPI 菜单。未写入用户歌单。
- **V2.0.6 用户复测**　2026-12-15，反馈者在任务栏胶囊点击红心，确认收藏状态实时同步到 MusicPlayer2。

### BUG-475｜Noto Sans SC 小字边缘发硬，逐字歌词排版随缩放偏移

- **版本 / 提交**　V2.0.5 后续 · P2
- **来源**　用户转述应用和歌词中文发糊、有锯齿。本机用内置 Noto Sans SC 在深浅底对比五档缩放。
- **涉及文件**　KineticLyricPresenter.cs、TaskbarFullPanelWindow.Visuals.cs、窗口 XAML、弹层和设置文字样式。
- **根因**　透明表面灰度模式下固定提示的细笔画有明显台阶。逐字控件各自取整导致排版宽度与歌词光标使用的测量值不一致。窗口初始化时取得的字体不会跟随之后的字体切换。
- **修复**　沿用 Ideal 和灰度渲染，统一透明表面的平滑字形提示。整行保持像素对齐，逐字保留小数宽度。动态字体或 DPI 改变时重新测量当前歌词，保留播放进度。
- **回归锚点**　QuickPanelTests.Bug475_*。100% 至 200% 的五档离屏缩放及来回切换、运行时换字体。12 个汉字在 100% 时从 240 DIP 校正为测量值 234 DIP。未覆盖反馈者显示器。

### BUG-476｜波点音乐从历史记录识别下一曲时，进度停在曲尾

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　用户反馈切歌后出现 3:41 / 3:41、3:21 / 3:21，胶囊停在末句，展开卡缺歌词。旧版读取器在 SQLite 样本上把新歌第 5 秒算成第 65 秒，暂停时又从第 51 秒退回 0。
- **涉及文件**　BodianLocalStateReader.cs、BodianMusicMediaProvider.cs、BodianProgressReader.cs、BodianMusicProviderTests.cs。
- **根因**　日志缺失时沿用前一曲时钟。历史时间可能早于进程启动或已超过整首歌时长，旧暂停事件也可能跨曲生效。错误的曲尾位置遇到有明确末句结束时间且尾奏足够长的歌词时，会触发展开卡尾奏状态。
- **修复**　采用 eea3f6b 的只读 SQLite 快照和数据库回归用例，按进程会话、历史序号、曲目和起播时间维护锚点。区别暂停、恢复、同曲重播及延迟到达的日志。串行化重启的轮询。可见窗口在独立后台任务里核对曲名与底部进度条，用百分比纠正明显偏差。隐藏时保留日志或历史时钟估算。未修改通用尾奏判断。
- **回归锚点**　BodianMusicProviderTests.BodianShorterSongStartsInItsVocalLineInsteadOfInheritingThePreviousOutro、BodianClockFreezesAndResumesOnDatabaseOnlyAudioEdges。旧主机及 Win10、Win11 日志脱敏回放。隔离桌面波点 1.1.7+18 暂停实测 64% → 24% → 0%，258 秒曲目读回 165.12 → 61.92 → 0 秒。

### BUG-477｜网易云跳转成功前，任务栏胶囊会先退回旧位置

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　用户提供的日志中，三次胶囊按下至成功回读分别耗时 1977、1936、1943 毫秒，目标与回读为 72.08 → 72.19、98.27 → 98.34、132.56 → 132.63 秒。
- **涉及文件**　TaskBarMediaControl.xaml.cs、TaskbarWindow.xaml.cs、MainWindowViewModel.cs、NetEaseProgress.cs、三语提示、NetEaseRouteTests.cs、NetEaseTransportTests.cs。
- **根因**　胶囊只固定显示目标 650 毫秒，超过后立即重绘旧时钟。异步命令执行中还会拒绝下一次点击。日志明示无障碍树重试后仍为空，后续确认符合该版本前台客户端协议路径，不能据此推断找到了进度条。
- **修复**　与卡片共享跳转顺序和方向性回读判断，等待时固定目标，歌词仍使用实时时钟。切歌、超时、明确失败或新请求结束旧预览。网易云已在前台且有验证过的协议时，原生控件空读后省去额外冷启动等待。未在前台时普通跳转禁止用协议拉起客户端，后台不可用时复用胶囊已有时间提示。显式打开网易云按钮仍需主动点击。
- **回归锚点**　NetEaseRouteTests.Bug477_CapsuleHoldsTheClickedSecondAcrossDelayedPlayerReports、NetEaseTransportTests.Bug477_UnreachableBackgroundSeekNeverRunsTheClientOrClaimsSuccess。中英文 192 DPI 控件逐帧回放上述时序，覆盖暂停、连续跳转、失败、超时和同名换曲。本机网易云 3.1.45 托盘且未暴露原生进度条时，实测不弹窗、不派发、不误报成功。

### BUG-478｜网易云最小化后还能定位进度条，按下却没有跳转

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　本机网易云 3.1.45、双屏、175% 缩放。展开时连续五次跳转成功，最小化后目标 65.51 秒未确认。仅恢复子窗口再用旧坐标时，目标 25.08 秒，播放器从 28.38 秒自然前进到 30.40 秒。
- **涉及文件**　NetEaseProgress.cs、NetEaseProgress.Minimized.cs、ChromiumAccessibility.cs、SodaClientControls.cs、NetEaseTransportTests.cs。
- **根因**　最小化时浏览器子窗口缩到 0×0，渲染窗口临时挂到另一个隐藏窗口，旧控件仍可读。重连时渲染窗口为 1890×1318，实际接收输入的父窗口为 1080×753，按前者换算出的纵坐标 1175 已越界。另有仅按进程缓存空读 30 秒的问题，窗口状态改变后仍可能被拦截。
- **修复**　仅在主动跳转且已最小化时临时调整同进程的折叠子窗口，不显示或激活主窗口。等控件重新挂回，用命名进度条、文档边界和接收输入的窗口尺寸换算，派发前再验证窗口与录音。只按播放器时钟确认，结束或中断时恢复仍由本次操作控制的尺寸。可见时提前定位，空文档通过 IAccessible2 请求网页控件，预读失败不阻塞点击。窗口状态变化后不复用旧失败记录。
- **回归锚点**　NetEaseTransportTests.Bug478_* 覆盖 100%、125%、150%、175%、200% 的坐标、空读状态变化及不激活约束。175% 真机最小化两次 30.17 → 30.208 秒、33.878 → 33.984 秒。窗口曾展开且进度条仍可读的托盘状态两次 76.80 → 76.615 秒、80.417 → 80.197 秒。两组均未观察到抢焦点或弹窗。隔离窗口模拟两次中途取消都未派发点击并恢复 0×0。从启动起就隐藏且控件树持续为空仍不能保证可跳转。

### BUG-479｜任务栏不响应时，切换胶囊显隐会阻塞界面

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　MusicPlayer2 与 TranslucentTB 并用时有整条任务栏冻结的反馈。用独立线程的隐藏父窗口延迟回复 520 毫秒，旧同步检查占用界面线程约 119 毫秒。该实验复现短暂停顿，尚不能确定现场长期冻结的原因。
- **涉及文件**　TaskbarWindow.xaml.cs、TaskbarRecoveryPolicy.cs、TaskbarDeadlockAndAutoHideTests.cs、TaskbarOwnerRecoveryTests.cs、HistoricalBugRegressionTests.cs。
- **根因**　显隐前在界面线程等待任务栏响应。停用胶囊时，后台已收到回复仍要在界面线程再等一次。
- **修复**　沿用后台有时限的响应检查，同一窗口一次只等待一个结果。回到界面线程后重新读取显隐意图，核对子窗口、父窗口、所有者、父线程和进程，忽略过期或缺失的回复。停用时隐藏前复用本轮检查，改挂窗口前仍重新检查。
- **回归锚点**　TaskbarDeadlockAndAutoHideTests.Bug479_* 及 Bug414_*。两个真实隐藏窗口按父子关系挂接，父窗口故意不回应，子窗口仍能处理界面工作。超时和过期都不会放行，恢复后可再次检测。

### BUG-480｜暂停跳词后只剩行末几个字，部分窄布局和带空白的逐字歌词会报错

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　中文字体和跨屏检查。300 宽的歌词区中，暂停时从长行换到较短行，新行右缘停在约 40 的位置。另在宽度 82 和带前导全角空格的计时歌词上复现两种异常。
- **涉及文件**　KineticLyricPresenter.cs、KineticLyricViewportTests.cs。
- **根因**　换行前后的布局可能还没更新，旧行宽度参与新行的平移。极窄视口下渐隐长度的上限小于下限。逐字索引使用未裁剪文本，超过实际显示文本的范围。
- **修复**　使用当前行的测量宽度。按比例限制渐隐长度。以显示文本生成索引，保留原始词级时间。
- **回归锚点**　KineticLyricViewportTests.Bug480_*。三项测试修复前均失败。100% 至 200% 五档离屏和 175% 与 100% 实体屏间三次往返，右缘均恢复到约 290。隐藏窗口的播放键、红心和进度条共 21 次坐标命中通过。

### BUG-481｜foobar2000 多栏状态条读不到时钟，托盘重复读数会重置歌词位置

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　托盘状态歌词停住的反馈。隐藏 Win32 多栏状态条首栏仅有 FLAC 等格式信息时，第二栏的 12/220 和 45/172 均被旧读取器读成 0/0。
- **涉及文件**　FoobarClientTimeline.cs、FoobarBeefwebProvider.cs、FoobarAdaptationTests.cs。
- **根因**　只读首栏会漏掉其他栏的完整时钟和停止提示。无插件且系统会话缺失时，同一皮肤重复返回同一秒仍会刷新基准时间。
- **修复**　逐栏查找完整读数，不拼接跨栏时间，明确停止时丢弃旧时钟。只在播放中、同进程同窗口同曲且读数相同时保留原时间。切歌、换窗口和跳转采用新读数。
- **回归锚点**　FoobarAdaptationTests.Bug481_* 和无插件回退轮询。真实标准控件复测能读出两个时间和停止状态，未覆盖不提供状态栏的自绘皮肤。

### BUG-482｜手选浏览器重连时，旧来源可能把播放命令发给其他标签

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　排查 Listen 1 在 Edge 切歌断连的反馈时，通过会话样本复现旧命令入口绕过等待状态访问目录的行为。未在用户机器观察到误控。
- **涉及文件**　MediaSessionSelectionService.cs、MediaSessionService.cs、MediaSourceSelectionTests.cs。
- **根因**　浏览器的多个标签可能共用来源标识。重连时只查看按标识合并的条目会漏掉歧义，等待期间继续按旧键取会话还会绕过筛选。
- **修复**　重连时要求原生候选唯一并排除视频、图片。失联期间禁止使用旧键进行控制，保留正常手选和原有重连时限。
- **回归锚点**　MediaSourceSelectionTests.Bug482_*。覆盖同标识多标签、不同浏览器和失联后 1、8、16 秒发出命令。仅凭浏览器标识无法确定网站，仍需手选。

### BUG-483｜手选浏览器的两个同名会话关掉一个后，剩下的音乐没有重新接上

- **版本 / 提交**　V2.0.5 后续 · P1
- **来源**　跟进 BUG-482。测试程序用同一个测试标识创建两个真实 Windows 媒体会话，关闭先建立的会话后，系统仍报告一个可用来源，播放器目录连续 15 次读取为空。主动刷新原有目录后立即恢复。
- **涉及文件**　MediaSessionSelectionService.cs、MediaSourceSelectionTests.cs。
- **根因**　播放器目录按来源标识合并条目。移除第一项可能连同唯一的目录记录一起移除，存活的第二项没有新的打开事件。只刷新本地列表无法发现它。
- **修复**　仅在手选浏览器的重连期检查。目录缺项且系统仍能唯一确认原标识的音频时，复用现有会话管理器补查一次。重连仍需通过来源和媒体类型检查。恢复、清除选择后重置补查标记。
- **回归锚点**　MediaSourceSelectionTests.Bug483_*，覆盖自动选源、重连过期、重复请求及第二次失联。Windows 双会话探针在两个来源并存时拒绝选择，剩下一个后首轮检查已读到新标题。测试会话由本地程序生成，未使用真实浏览器扩展。

### BUG-484｜升级后首次展开卡片重复介绍早已上线的胶囊配色

- **版本 / 提交**　V2.0.7 · P2
- **来源**　从 V2.0.5 升级后，首次展开出现「已更新至 V2.0.6」和「让胶囊底色跟随封面」。本机前后两份配置的胶囊底色均为透明。
- **涉及文件**　MainWindow.xaml.cs、TaskbarFullPanelWindow.xaml 与后台代码、三语资源、SettingsPersistenceServiceTests.cs、FirstRunPlayerScanTests.cs。
- **根因**　启动时只比较已读版本与当前版本，任意升级都将同一张封面取色介绍排入下次展开，遮住正常播放内容。更新检查和实际配色未参与这个判断。
- **修复**　移除升级介绍的排队、弹层及专用试用逻辑。只在全新安装时显示首次使用说明。显示设置中的手动预览、用户材质及真正有更新时的红点保持独立。
- **回归锚点**　SettingsPersistenceServiceTests.Bug484_* 覆盖无版本、旧版、重开、回退与四种材质。FirstRunPlayerScanTests.Bug484_* 核对三种语言。ConnectionFeedbackTests.Bug484_* 检查紧凑卡片的歌词可见性、播控与更新标记。WheelTooltipAndStartupPolicyTests 检查首次引导和更新红点。

### BUG-485｜缩放压力测试偶发把无效进程句柄的读数当作资源泄漏

- **版本 / 提交**　V2.0.7 后续 · 仅测试
- **来源**　GitHub Actions 49549506072 首次构建中，1,000 次操作后的 GDI 数从 143 降到 0，重跑通过。独立进程在两次取数之间触发回收，可复现计数归零且 Win32 错误为 87。
- **涉及文件**　OpticalResizeAndCursorTests.cs。
- **根因**　测试只留了临时 Process 的裸句柄。垃圾回收可能在第二次取数前释放其所有者，导致取数失败。未在该次 CI 中直接记录到回收事件。
- **修复**　保留 Process 到测试结束，用 SafeProcessHandle 传入系统调用。返回 0 时检查错误码，区分取数失败与真实零计数。保持原有的 1,000 次循环和前后相等断言。
- **回归锚点**　OpticalResizeAndCursorTests.OpticalResizeHotPath_RepeatedCursorAndSpotlightUpdates_ProduceZeroGdiOrUserHandleGrowth。独立探针在回收后确认 GDI 1 → 1、USER 2 → 2。

### BUG-486｜卡片尾奏只剩居中的圆点，无法切换到歌词行

- **版本 / 提交**　V2.0.7 后续 · P3
- **来源**　用户反馈《尘埃》4:19 / 4:41 只见居中的圆点。截图无法确认当时的歌词时间标记，使用有明确尾句结束时间的测试歌词复现了同一布局。
- **涉及文件**　PanelMelodyStage.cs、TaskbarFullPanelWindow（Lyrics、LyricMotion、Melody、Preferences）、DesktopMusicCardWindow.xaml.cs、FullPanelPresentationSettings.cs、FullPanelPreferencesWindow 及三语文案。
- **根因**　圆点用是否存在下一句同时决定横向位置和开唱提示。尾奏与无歌词都会居中，尾奏还隐藏了上一行。设置只能选择样式。
- **修复**　歌词页和圆点样式菜单共用“圆点显示在歌词行中”，默认开启，保留用户选定的两组样式。尾奏将最后一句非空歌词与下方圆点成组排列。没有后续歌词时不做开唱倒计时，关闭位置开关可恢复居中。
- **回归锚点**　PanelMelodyPolicyTests.Bug486_* 覆盖旧设置与读写、左边距和居中、尾句与空标记。离屏验证双语、紧凑、滚轮、暂停、拖回演唱及两个入口联动。
