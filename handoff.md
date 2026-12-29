# DeskCraft 研发交接与更新日志

- **当前正式版本**：`2.7.0.2`（2026-12-29，可维护性优化：4个超1500行核心类按职责`partial class`拆分 + 新增零依赖单元测试工程 `tests\DeskCraft.Tests`）
- **正式发布文件**：`DeskCraft.exe`（`FileVersion=2.7.0.2`，`952,320 B`）
- **最近备份**：`backups\DeskCraft_v2.7.0.1_20261229_1204.exe`、`backups\DeskCraft_v2.7.0.0_20261229_1159.exe`
- **永久归档**：`archive\DeskCraft_v1.30.0.4.exe`（`FileVersion=1.30.0.4`，去播放器化前的最终版）
- **桥接 Mod**：`desktoppet-bridge-1.3.0.jar`（已编译并安装至 `<MC 1.20.1 实例目录>\mods\`，旧版 `1.2.0` 已移至 `backups\desktoppet-bridge-1.2.0_old.jar`）
- **版本控制**：git 仓库（基线 `c33ef96`，v2.2 留档 `508c631`，v2.3 留档 `716e3b1`，UI/动画合并 `fad1ef4`）；完整历史交接记录已归档于 git 历史，可通过 `git show 0184739:handoff.md` 查阅
- **下一步方向**：有空开 MC 1.20.1 时实机复测 `desktoppet-bridge-1.3.0.jar` 下的家园拓印（`/deskcraft snapshot`）、原版《成书》手信（`/deskcraft debug letter` / 讲台与雕纹书架）、跨次元魂符新手期行李封印（与火共舞 / 召唤女仆解封 + `/deskcraft claim`）与 Buff；后续规划：TNT/核弹炸生态箱整活彩蛋
- **待用户实测（游戏内，本机无 MC 进程无法替代）**：
  1. MC 1.20.1 启动验证 `desktoppet-bridge-1.3.0.jar` 实时同步、`次元零食箱`、原创 Buff（「归心似箭」「女仆的祝福」）与跨次元日记
  2. 存档家园微缩拓印：点击「拓印女仆小屋(9×7×9)」或执行 `/deskcraft snapshot`
  3. 双端《成书》手信：`/deskcraft debug letter` 发放测试成书放入讲台/雕纹书架；《书与笔》抄送寄回桌面
  4. 跨次元魂符与新手期封印：满装转出/转入新档后老物品带紫色封印提示且女仆战力不受影响，新塞物品可自由存取，掉落/混入玩家背包自动回收不丢物，达成「与火共舞」或「召唤女仆」永久解封（含满包 `/deskcraft claim`）
- **更新时间**：`2026-12-29`

---

## 架构与关键踩坑备忘（给接手 Agent）

- **渲染与缩放边界**：3D 渲染为纯 CPU 2× SSAA 软件光栅器，支持 PNG 皮肤与 `.bbmodel` 骨骼树 FK；**严禁再做场景分层独立缩放**（`v1.7.1.0` 已证伪撤回，统一走包围盒自动取景 + 滚轮 `UserZoom`）。
- **骨骼与建筑变换**：`DrawSkinBox` 旋转顺序为 `RotY*RotX*RotZ`；`.bbmodel` 关键帧 `Rx/Ry/Px` 需取反；大建筑（最大边 `> 6`）保持底座静止，小舞台（`≤ 6`）保留音乐弹跳。
- **配置与持久化隔离**：`PetProfile` 新增字段必须同步补齐 `Normalize` / 序列化 / 读取三处（漏一处会在读配置时被清空）；`pet-bond.json` 不可与每日清零的 `pet-life.json` 混用；AI 密钥走 Windows DPAPI 存 `ai-config.json`。
- **性能、DPI 与系统集成**：窗口隐藏即停渲染（`IsVisibleChanged` 控制 `animTimer`）与全屏轮询（`presenceTimer` 900ms）必须解耦；拖曳走 DIP 增量（`GetCursorDipPoint`）防高 DPI 位移放大；全局热键 `Ctrl+Alt+P` 被占自动退让 `H / D / Shift+P`；自启动仅写 HKCU Run 键，不堆回退链。
- **设置页 UI 约束**：4 个代码控制 `Visibility` 的元素（`TargetSongPanel`、`CustomStepsPanel`、`SwitchNowButton`、`MultiPetSlotsPanel`）严禁放进 `Expander`；颜色一律走 `DynamicResource` 兼容深浅双主题。
- **MC 桥接与好感平衡**：MC 桥接 Mod 为 **Forge 1.20.1**（`mc-bridge-mod/`，注意并非 Fabric），本地 `127.0.0.1:28945` 反射车万女仆 1.5.3（好感阈值 `0/64/192/384`）；摸头好感 10 分钟冷却、每日摸头上限 3 点、全局每日同步上限 12 点，`QueueFavorabilityDeltaAsync` 返回实际入账数后才飘字。
- **构建排除与并发锁**：`__srctest\**` 已在 `DesktopPet.csproj` 排除，避免 SDK 通配符误编源码副本；多工具共用工作区，动 `DesktopPet.exe` / `backups\` / `handoff.md` 前必须先抢 `desktoppet-release` 锁。

---

## 近期版本日志（v1.22.0.0 ~ v2.7.0.2）

### v2.7.0.2 (2026-12-29) — 四大核心类 partial 拆分与纯逻辑单元测试（antigravity）
- **渐进拆分（零接口/逻辑改动，同目录前缀归组）**：
  - `McMaidSyncService`（2384行 → 4文件）：主干、`NbtBackup`、`Assets`、`CrossDim`（均≤1087行）
  - `DesktopPetWindow`（2474行 → 3文件）：主干、`Presence`、`Transitions`（均≤1430行）
  - `DesktopPetView`（2102行 → 3文件）：主干、`PomodoroAndLife`、`McCard`（均≤1310行）
  - `DesktopPetController`（1720行 → 3文件）：主干、`MultiPetMerge`、`McBridge`（均≤1097行）
- **单元测试底座**：新增零 NuGet 依赖测试工程 `tests\DeskCraft.Tests`（`net48`/`x64`，已在 `DesktopPet.csproj` 排除），通过 `[assembly: InternalsVisibleTo("DeskCraft.Tests")]` 覆盖原子写无 BOM/备份、配置 `Normalize`/`Clone`、好感等级映射、Molang 预编译与热键格式化 6 组用例。
- **验证**：`build.ps1` **0 警告 0 错误**；`DeskCraft.Tests` **PASS (6/6)**；`src\` 下全部 `.cs` 文件已降至 1500 行以内；`backups\` 仅保留最近两份（`2.7.0.1`、`2.7.0.0`）。

### v2.7.0.1 (2026-12-29) — 可靠性、并发安全与数据原子写入批量修复（antigravity）
- **统一原子写入与去BOM**：在 `DesktopPetStore` 新增 `WriteAllTextAtomic`（无BOM UTF-8 + 唯一 `.tmp` + `File.Replace`/`File.Move`），替换 `DesktopPetConfig`、`PetBondService`、`DesktopPetAiService`、`DesktopPetLife`、`CrossDimLetterService` 与 `McMaidSyncService` 的全部直接覆盖或伪原子 `File.Copy` 写点，并在关键读写 `catch` 中补充 `DesktopPetLogger.Warn`。
- **McMaidSyncService 并发与网络修复**：`FlushPendingToMcAsync` 增加 `SemaphoreSlim` 互斥、先内存移出（drain）再发送、失败条目合并回写（绝不 `Clear()`）及 5 次死信丢弃上限；`QueueFavorabilityDeltaAsync` 合并为单锁原子操作消除摸头冷却 TOCTOU；`HttpRequestAsync` 增加 `CancellationTokenSource` 注册 `req.Abort()` 使 800ms 异步超时真正生效；移除 `McMaidSyncService` 与 `CrossDimLetterService` 的共享 `JavaScriptSerializer` 实例字段。
- **稳定性与P2收口**：`DesktopPetAudioMeter.SetEnabled` 改为后台线程池回收旧线程（避免 UI 线程 `Join(1500)`）；`DesktopPetLogger.Write` 将 `EnsureLogFile()` 移入锁内；`SystemMediaSessionReader` 异常时清空 `cachedManager` 实现自愈；`SettingsWindow` 补齐 `ConfigChanged` 解绑、`DebugWindow` 补齐 `async void` 异常捕获；`README.md` 同步修正 3 处过时描述。
- **Java 桥接 Mod 源码修复（待本地有 Gradle 环境时重编 Jar）**：`BridgeHttpServer.java` 保存并关闭 daemon 线程池、将 `/status` 版本更新为 `1.3.0`；`CrossDimLetterStorage.java` 与 `CrossDimDiaryStorage.java` 防御性剥离前导 `\uFEFF`。
- **验证**：`build.ps1` **0 警告 0 错误**；根目录 `DeskCraft.exe` 版本 `2.7.0.1`（`952,320 B`）；`backups\` 仅保留最近两份（`2.7.0.0`、`2.6.0.1`）。本机当前未找到 `gradlew.bat`/`gradle`，Java Mod 未在本轮重编。

### desktoppet-bridge 1.3.0 (2026-12-27) — 跨次元魂符「新手期行李封印」（antigravity）
- **核心机制**：取消转出时清空背包限制，保留女仆全套装备与AI战力；新存档未达成 `minecraft:nether/obtain_blaze_rod`（与火共舞）或 `touhou_little_maid:base/spawn_maid`（召唤女仆）前，仅封印老档带入的物品（`DeskCraftSeal` NBT + 紫色 Tooltip），新塞物品自由存取。
- **持久化与回收**：新增存档级 `SavedData`（[MaidSealSavedData.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/MaidSealSavedData.java)）存储 `unlockedPlayers` 与 `vaultByPlayer`；新增 [MaidInventorySealManager.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/MaidInventorySealManager.java) 实现 GUI 槽位代理、`EntityJoinLevelEvent`/`EntityItemPickupEvent` 掉落瞬间回收、`PlayerContainerEvent.Close` 与 5s 低频兜底收回、永久解封与延迟补解封，以及 `/deskcraft claim` 幂等领取命令。
- **验证**：Gradle 8.8 `build --no-daemon` 通过（0 错误）；产出 `desktoppet-bridge-1.3.0.jar`（`115,100 B`），已部署至 `D:\PCLce\.minecraft\versions\1.20.1-Forge_47.4.20\mods\`，旧版 `1.2.0` 归档至 `backups\desktoppet-bridge-1.2.0_old.jar`。

### v2.7.0.0 (2026-12-27) — 移除窗沿停靠（空中露台）功能（antigravity）
- **移除内容**：删除 `src/Companion/WindowPerchService.cs` 及 `DesktopPetConfig.cs`、`DesktopPetController.cs`、`DesktopPetWindow.xaml.cs`、`DebugWindow.xaml`、`DebugWindow.xaml.cs` 中的全部窗沿停靠逻辑、配置项、右键菜单项、诊断标签页与 `SetWinEventHook` 钩子。
- **保留内容**：将 `IsShellOrWallpaperWindow`（含 Wallpaper Engine 进程 10s 缓存）与 `IsMaximizedWithCaption` 内联至 `DesktopPetWindow.xaml.cs` 供 `CheckFullscreenHide` 使用，完整保留切桌面防消失与放宽版 `ClampToScreenBounds()` 屏幕边界兜底。
- **验证**：`build.ps1` 0警告0错误，全仓库 0 处 `WindowPerch`/停靠残留引用；根目录 `DeskCraft.exe` 版本 `2.7.0.0`（`949,760 B`）；`backups\` 仅保留最近两份（`2.6.0.1`、`2.5.1.1`）。

### v2.6.0.1 (2026-12-27) — 切桌面消失修复、放宽屏幕钳制与 WinEventHook 瞬时停靠（antigravity）
- **修复切桌面消失**（[WindowPerchService.cs](src/Companion/WindowPerchService.cs)、[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：`CheckFullscreenHide()` 此前未排除桌面壳/Wallpaper 宿主窗与普通带标题栏最大化窗口，导致切桌面（`Progman`/`WorkerW` 矩形覆盖整屏）时误判为全屏并隐藏；现复用 `IsShellOrWallpaperWindow` 与 `IsMaximizedWithCaption` 直接排除。
- **放宽屏幕边界兜底**（[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：`ClampToScreenBounds()` 改为至少保留 `min(40%, 72 DIP)` 可抓取区域在虚拟屏幕内，允许贴边微探、只防完全飞出屏幕。
- **瞬时窗沿停靠**（[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)、[WindowPerchService.cs](src/Companion/WindowPerchService.cs)）：引入 `SetWinEventHook`（`EVENT_SYSTEM_FOREGROUND` + `EVENT_OBJECT_LOCATIONCHANGE`）零延迟唤醒；同一目标窗口移动时直接紧贴（`snapIfSameWindow`），切换新窗口以 16ms 高频快速过渡，到位后回落 200ms 兜底。
- **验证**：`build.ps1` 0警告0错误，根目录 `DeskCraft.exe` 版本 `2.6.0.1`（`964,096 B`）；普通 bug 修复期间冻结 `backups\` 未新增/删除。

### v2.6.0.0 (2026-12-27) — 窗沿停靠防误捕、屏幕边界兜底与本机媒体感知聊天（antigravity）
- **窗沿停靠过滤**（[WindowPerchService.cs](src/Companion/WindowPerchService.cs)）：新增 `DWMWA_CLOAKED`、`GWL_EXSTYLE` 判定，排除幽灵隐藏窗、`WS_EX_TOOLWINDOW`（非 `WS_EX_APPWINDOW`）工具浮窗/桌面歌词、`WS_EX_NOACTIVATE`/`WS_EX_TRANSPARENT` 浮层、无标题栏置顶透明窗、带歌词特征的浮窗以及 Wallpaper Engine 进程（`wallpaper32`/`wallpaper64`/`webwallpaper32`/`ui32`，带 10s PID 缓存）。
- **全链路屏幕边界兜底**（[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：新增 `ClampToScreenBounds()`（带重入保护 `isClampingPosition`），基于 DIP 单位虚拟屏幕范围钳制；接入 `OnPetMouseMove`、`OnPerchTick`、`OnPetMouseWheel`、`ApplyConfig`、`LocationChanged` 与 `SystemEvents.DisplaySettingsChanged`（退出时解绑）。
- **本机媒体感知注入**（[SystemMediaSessionReader.cs](src/Audio/SystemMediaSessionReader.cs)、[DesktopPetController.cs](src/App/DesktopPetController.cs)、[DesktopPetAiService.cs](src/Companion/DesktopPetAiService.cs)、[OfflineChatResponder.cs](src/Companion/OfflineChatResponder.cs)）：通过 WinRT SMTC 反射零依赖读取当前正在播放/暂停的媒体标题与歌手（带超时与异常兜底），在后台线程获取后注入 `ChatAsync`、`ReactToPatAsync` 与离线回复。
- **清理锐评文案**（[DesktopPetView.xaml](src/UI/DesktopPetView.xaml)、[DesktopPetController.cs](src/App/DesktopPetController.cs)、[DesktopPetAudioMeter.cs](src/Audio/DesktopPetAudioMeter.cs)）：移除设置页 AI 卡片中的“锐评当前正在听的歌曲”文案及残留注释。
- **验证**：`build.ps1` 0警告0错误，根目录 `DeskCraft.exe` 版本 `2.6.0.0`（`963,072 B`）；反射实测 `SystemMediaSessionReader.GetListeningSummary()` 成功返回 `当前正在播放：《風の私語》 - 秋葵AKIAOI`。

### v2.5.1.1 (2026-12-27) — 动态方块贴图首帧裁剪修复与渲染器模块化拆分（antigravity）
- **修复点**（[MinecraftSkinRenderer.Textures.cs](src/Rendering/MinecraftSkinRenderer.Textures.cs)）：统一`DecodeBitmapToTex2D`/`DecodeBitmapToFrames`，`GetBlockTex`（含overlay）与`GetBlockTexTinted`走`LoadTextureBytes(..., cropVerticalStrip: true)`，修复海晶灯（16×80）等54张垂直拼帧方块贴图压扁问题；自定义Bedrock模型贴图保持`false`防误伤。
- **架构拆分与规则**（[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)、[MinecraftSkinRenderer.Scene.cs](src/Rendering/MinecraftSkinRenderer.Scene.cs)、[MinecraftSkinRenderer.Bedrock.cs](src/Rendering/MinecraftSkinRenderer.Bedrock.cs)、[MinecraftSkinRenderer.Rasterizer.cs](src/Rendering/MinecraftSkinRenderer.Rasterizer.cs)、[AGENTS.md](AGENTS.md)）：`MinecraftSkinRenderer.cs`（3746行）拆分为5个`partial`文件（主干、`Scene`、`Textures`、`Bedrock`、`Rasterizer`），`IsEmissiveBlock`收口委托至`MinecraftBlockGeometry.IsEmissiveMaterial`；在`AGENTS.md`新增代码模块化与拆分约定。
- **验证**：`build.ps1` 0警告0错误，根目录`DeskCraft.exe`版本`2.5.1.1`（`953,344 B`）。

### v2.5.1.0 (2026-12-27) — 存储与性能深度优化及1小时长跑零泄漏验收（antigravity）
- **存储打包与图标瘦身**（[BlockTextureAssetStore.cs](src/Rendering/BlockTextureAssetStore.cs)、[app.ico](app.ico)、[DesktopPet.csproj](DesktopPet.csproj)、[App.xaml.cs](src/App/App.xaml.cs)、[build-debug.ps1](build-debug.ps1)）：
  - 将`assets/block/`1,112个散装PNG打包为`assets/blocks.zip`（DEFLATED-9，431,388B，1,112/1,112 SHA-256字节级一致）；`assets/`文件数`1,137→26`（`-97.7%`），NTFS 4KB簇占用`4,960KB→900KB`（`-81.9%`）。兼容散装材质包优先与旧`assets\block`路径回退；`ZipArchive`改用一次性`MemoryStream`并在场景/裂纹加载完毕后立即`ReleaseArchive()`（消除.NET Framework 4.8逐条目4KB读放大）。
  - `app.ico`的128×128帧无损转PNG-in-ICO（`105.5KB→41.1KB`，`-61.0%`）；移除重复清单资源`DesktopPet.AppIcon.ico`改由`Icon.ExtractAssociatedIcon`提取；11个`assets/ui/*.png`无损zlib-9重压（省1,304B）。正式版`DeskCraft.exe`体积`1,120,256B→954,880B`（`-14.8%`）。
- **懒加载与渲染热路径提速**（[BedrockModelLoader.cs](src/Rendering/BedrockModelLoader.cs)、[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)、[MinecraftBlockModelLoader.cs](src/Rendering/MinecraftBlockModelLoader.cs)、[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：
  - Bedrock变体贴图仅校验前24字节PNG头并按需解码/切换释放；新增帧级相机投影参数缓存、零旋转快速路径、扫描线精确X裁剪增量`RasterTriangle`（基准测试180三角面@768×768由`105.08ms→54.42ms`，`1.93×`提速且`alphaEdgeDiff=0`）、`PollLightingTune`轮询`1s→5s`及HWND/DPI缓存。
- **音频FFT与后台零异常/零I/O优化**（[DesktopPetAudioMeter.cs](src/Audio/DesktopPetAudioMeter.cs)、[McMaidSyncService.cs](src/Companion/McMaidSyncService.cs)、[CrossDimLetterService.cs](src/Companion/CrossDimLetterService.cs)、[PetBondService.cs](src/Companion/PetBondService.cs)、[DesktopPetController.cs](src/App/DesktopPetController.cs)）：
  - 预计算FFT窗函数/位反转表/旋转因子并移至排空包后计算，深静音稳态停止写零并将轮询间隔升至50ms；
  - 新增`IsBridgePortListening()`（`GetActiveTcpListeners()`）消除MC离线时HTTP连接异常展开，结合30s退避与离线跳过`/diary`；新增`BackupDatCache`及JSON `LastWriteTimeUtc`缓存；`PetBondService.Tick`与`McMaidSyncService.TickOfflineHunger`实施写盘合并并在`Dispose()`调用`Flush()`。
- **验证与1小时长跑（`--debug-sandbox`，AMD Ryzen 9 8940HX）**：
  - 构建：`build.ps1`与`build-debug.ps1`均0警告0错误；`blocks.zip`1,112/1,112 SHA-256一致；`Icon.ExtractAssociatedIcon`与128×128 `app.ico`校验通过。
  - 3分钟同条件对比：`Wake/Idle`同姿态`Cpu1C` `10.83%→9.60%`（`-11.4%`），`WsMB` `213.19→198.06MB`（`-7.1%`），`PmMB` `191.77→190.13MB`，线程`22.36→17.67`（`-21.0%`），句柄`1,802→1,692`（`-6.1%`），启动异常`16→0`，3分钟异常`192→1`（`-99.5%`），启动读I/O `1,154→850`（`-26.3%`），稳态读写I/O `192/3→0/0`。
  - 1小时连续运行（59.85m / 359点，`Study` 30fps）：`Cpu1C`均值`15.57%`（整机`0.49%`、斜率`-0.069%/h`），`WsMB`斜率`-9.76MB/h`，`PmMB`斜率`-0.86MB/h`，`HeapMB`斜率`-0.35MB/h`，`LOH`恒定`17.79MB`（`+0.000MB/h`），`GDI`恒定`36`（`+0.000/h`），句柄斜率`-4.26/h`，`GC` `+84/+7/+1`，异常仅`+10/h`（较基线折算`-99.7%`），1小时磁盘读写增量严格为`0/0`，日志`0 WARN / 0 ERROR`。

### v2.5.0.1 (2026-12-26) — 高档位缓冲收缩与LOH自动紧缩补丁（antigravity）
- **LOH与内存回落**（[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)、[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)、[SettingsWindow.xaml.cs](src/UI/SettingsWindow.xaml.cs)）：限制静态场景烘焙缓冲仅在`≤1024`档常驻；新增`TrimScratchBuffers(activeMaxDim)`与带10s冷却的非阻塞`CompactLohIfIdle()`，在降档/全隐藏/关闭设置页时自动释放或收缩共享缓冲并紧缩LOH碎片。
- **验证**：`build.ps1` 0警告0错误；镜像用户真实`SizePx=362.9`配置实测（21s）：`Cpu1C 7.02%~8.98%`、`WS 200.36~216.85MB`、`PM 172.73~190.09MB`、`Heap 24.59MB`、`LOH 17.73MB`、`GC 7/3/1`稳定零新增（对比此前实抓`WS 407.86MB / PM 371.47MB / LOH 126.73MB`大幅回落）。

### v2.5.0.0 (2026-12-26) — 第二阶段结构化性能优化与游戏并发验收（antigravity）
- **静态`.litematic`场景层Color+Depth烘焙**（[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)）：拆分`StaticOpaqueBlocks`/`StaticTransparentBlocks`与`DynamicBlocks`（红石灯/信标/火焰），相机/分辨率/光照未变时通过`Buffer.BlockCopy`复用烘焙帧，并在切分辨率/隐藏/释放时销毁缓冲；复用`reusablePrevBedrockTextures`。
- **1.5×超采样+低动态自适应降帧**（[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：默认超采样倍率由`2.0`降至`1.5`；非交互/无音乐状态下`Idle`/`Focus`降至66ms、`Sleep`降至90ms，交互即恢复满帧。
- **Molang表达式预编译**（[BedrockModelLoader.cs](src/Rendering/BedrockModelLoader.cs)、[BedrockAnimationPlayer.cs](src/Rendering/BedrockAnimationPlayer.cs)）：递归下降预编译为委托缓存（支持`+ - * / ()`、一元正负号、`math.sin/cos/abs`、`query.anim_time`/`q.anim_time`），保留除零/NaN防护与懒编译兜底；`IsInternalOrModAnimation`前缀/精确表提升为`static readonly`。
- **窗沿探测缓存与分档轮询**（[WindowPerchService.cs](src/Companion/WindowPerchService.cs)、[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：复用静态`StringBuilder`并缓存前景HWND/RECT与2s元数据；滑动吸附33ms，到位/空闲回落120ms。
- **实机对比与游戏并发验收（`--debug-sandbox`，AMD Ryzen 9 8940HX）**：
  - 未开游戏：`A_Default_PNG_768` Cpu1C `21.39%→5.46%`（`-74.5%`）；`C_Res_2048_Winefox` `63.36%→10.88%`（`-82.8%`，LOH `36.87→10.73MB`）；`D1_Multi_768_4pet` `25.82%→7.03%`（`-72.8%`）。
  - 游戏并发（`THE FINALS`，整机CPU 69%~74%、内存3.8GB）：自动隐藏`G1` Cpu1C `0.47%`（整机`0.01%`）；90s隐藏长跑`0.41%`且GC `7/3/1→7/3/1`零新增；强制同屏`G2`（2048）Cpu1C `28.84%`、Pm `170MB`、UI消息泵延迟`Avg 3.81ms / P95 19.70ms / P99 21.78ms / Max 24.44ms`、>50ms卡顿0次、无响应0次。
- **验证**：`build.ps1` 0警告0错误，多路PAL审查与`GLM-5.3-Flash`终审签核通过；已达性能目标，无需启动第三阶段SIMD/多线程/GPU重构。

### v2.4.1.0 (2026-12-26) — 第一阶段P0性能优化（antigravity）
- **运行态全隐藏节能门控**（[DesktopPetController.cs](src/App/DesktopPetController.cs)）：新增`HasAnyActivePetWindow()`/`RefreshRuntimeActivity()`，在`SyncActiveWindow`、`ToggleAllPetsVisible`、`SetPetEnabled`统一门控`audioMeter`、`bondTimer`、`mcSyncTimer`并在Tick入口防御早退（保持启动自动恢复首宠逻辑不变）。
- **DPI感知智能分辨率+多开自动降档+缓冲复用**（[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)、[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)）：按`SizePx×dpiScale×2.0`推导有效渲染分辨率（受限于用户配置上限；≥2窗封顶768、≥4窗封顶512）；`EnsureScratchBuffers`改为只增不重分配并配合`sharedLastSsW`越界保护清脏行。
- **热路径零分配与加载期预计算**（[BedrockModelLoader.cs](src/Rendering/BedrockModelLoader.cs)、[BedrockAnimationPlayer.cs](src/Rendering/BedrockAnimationPlayer.cs)、[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)）：预筛选缓存`AmbientParallels`、复用`reusablePoseMap`原地叠加、候选数组改`static readonly`；`reusableBeaconBeams`改为`struct`、预计算`BeaconStainedColorMap`实现O(1)查表、复用`reusableGuestSlots`。
- **三处缓存改定容LRU**（[MinecraftSkinRenderer.cs](src/Rendering/MinecraftSkinRenderer.cs)）：新增内部`LruCache<TKey, TValue>`替换`extraSkinCache`(16)、`blendedLampCache`(32)、`sharedBlockTexCache`(512)。
- **实机前后对比（`--debug-sandbox`，AMD Ryzen 9 8940HX）**：
  - `C_Res_2048_Winefox`：Cpu1C `63.36%→23.92%`（`-62.2%`），Pm `208.09→163.78MB`（`-21.3%`），LOH `36.87→6.23MB`（`-83.1%`），GC `9/4/2→7/3/1`
  - `D1_Multi_768_4pet`：Cpu1C `25.82%→16.88%`（`-34.6%`）
  - `D2_Multi_2048_4pet`：Cpu1C `83.83%→18.66%`（`-77.7%`），Pm `460.89→220.67MB`（`-52.1%`），LOH `144.12→6.23MB`（`-95.7%`），GC `12/4/2→10/3/1`
  - `D3_Multi_768_4pet_AllScene`：Cpu1C `56.24%→35.16%`（`-37.5%`）
  - `A_Default_PNG_768`：Cpu1C `21.39%→26.08%`（单次噪声/690→768未触发降档，GC/LOH持平`5/2/1`、`4.89MB`）
- **验证**：`build.ps1` 0警告0错误，`pal.analyze`终审评级**A–（8.5/10）**。

### v2.4.0.0 (2026-12-25) — 窗沿空中露台 + 家园微缩拓印 + 双端《成书》手信 + Debug调试版 + 新UI/入离场合并（antigravity）
- **合入 UI 与动画大改版**（`8904502`、`dbe6ba1`）：5 套清新柔和插画风主题、插画图标、动态液体背景与快捷菜单重绘；酒狐自然语言动作重绑、MC 破屏入场与末影珍珠离场动画。
- **Debug 调试版底座**（[DesktopPet.csproj](DesktopPet.csproj)、[build-debug.ps1](build-debug.ps1)、[DebugWindow.xaml](src/UI/DebugWindow.xaml)、[mock-mc-bridge.ps1](mock-mc-bridge.ps1)）：分离 Debug/Release 输出、支持 `--debug`/`--debug-sandbox` 数据沙盒隔离；右键「更多」与托盘直达开发者调试面板；`build-debug.ps1` 自动同步 `assets\item` 与 `assets\sound`。
- **窗沿空中露台 & 无钩子节奏感知**（[WindowPerchService.cs](src/Companion/WindowPerchService.cs)、[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：`33ms` 平滑吸附（约 200ms 到位）、Z 序回退命中、区分真全屏与普通最大化窗口、入离场动画避让、手动拖拽自动解除并持久化。
- **末影珍珠离场打磨**（[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)）：延长飞行时长并约束终点于 `FxCanvas` 内，附发光像素圆球兜底防止丢珠。
- **存档家园一键微缩拓印**（[HomeSnapshotStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/HomeSnapshotStorage.java)、[LitematicParser.cs](src/Rendering/LitematicParser.cs)）：Mod `1.2.0` 扫描 `9×7×9` 方块与完整属性导出 `home-snapshot.json`，桌面端一键热加载。
- **双端《成书》手信**（[CrossDimLetterStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/CrossDimLetterStorage.java)、[CrossDimLetterService.cs](src/Companion/CrossDimLetterService.cs)、[DesktopPetView.xaml](src/UI/DesktopPetView.xaml)）：MC 原版 `written_book`（兼容讲台/雕纹书架）+ Windows 桌面像素成书图标信箱 + 设置页「立即同步信箱」按钮。

### v2.3.0.0 (2026-12-18) — 跨次元魂符·跨存档搬家 + Mod 1.1.0 首次编入 v2.2（antigravity）
- **Mod 首次编入 v2.2 内容并升级至 1.1.0**（[PassportStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/PassportStorage.java)、[DesktopPetBridgeMod.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/DesktopPetBridgeMod.java)、[BridgeHttpServer.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/BridgeHttpServer.java)）：
  - 复用缓存 Gradle 8.10.2 将 v2.2 原创 Buff/日记源码与新增跨次元魂符护照一并编入 `desktoppet-bridge-1.1.0.jar` 并安装至 MC 1.20.1 `mods` 目录。
  - 复用车万女仆原版 `smart_slab_has_maid` / `smart_slab_empty` 的 `MaidInfo` 完整实体 NBT，在 `%LOCALAPPDATA%\DeskCraft\maid-passport.json` 实现单槽位原子转出（写后读回 SNBT 一致性校验，通过才替换为空魂符）与安全转入（改写 `Owner` 为当前玩家、清理 `UUID`/`MaidRestrictCenter`/`Leash`/`Passengers`、校验 `ForgeRegistries.ITEMS` 存在性后发还魂符并标记 `consumed`）。
  - 严格转出白名单：盔甲栏/主副手/饰品栏仅放行 `minecraft:`（排除潜影盒/收纳袋等容器）与 `touhou_little_maid:` 物品；`MaidInventory`/`MaidHideInventory`/`MaidTaskInventory`/`MaidBackpackData` 必须清空，否则整体拒绝并逐条列出阻塞项。
  - 注册指令 `/deskcraft passport export|import|status` 及 HTTP 端点 `GET /passport`、`POST /passport/export`、`POST /passport/import`。
- **桌面端接入**（[McMaidSyncService.cs](src/Companion/McMaidSyncService.cs)、[DesktopPetController.cs](src/App/DesktopPetController.cs)、[DesktopPetView.xaml](src/UI/DesktopPetView.xaml)、[DesktopPetView.xaml.cs](src/UI/DesktopPetView.xaml.cs)）：
  - 新增本地护照读取与桥接操作封装；在 MC 同步轮询中监听护照状态变化，转出时触发可见桌宠 `PlayEntranceAnimation` 招手入场，消耗时弹窗提示。
  - 设置页 `CardMc` 新增「跨次元魂符（跨存档搬家）」折叠区（转出/转入/刷新按钮及阻塞清单展示）。

### v2.2.0.0 (2026-12-17) — 跨次元原创Buff + 旅行酒狐跨次元记忆闭环（antigravity）
- **Mod端原创Buff与跨次元日记**（[DesktopPetBridgeMod.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/DesktopPetBridgeMod.java)、[CrossDimDiaryStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/CrossDimDiaryStorage.java)、[CrossDimEvents.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/CrossDimEvents.java)、[BridgeHttpServer.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/BridgeHttpServer.java)）：
  - 注册 2 个原创 `MobEffect`：「归心似箭（`homeward_bound`）」——面朝绑定女仆/家的方向奔跑时自动获得移速与跳跃加成；「女仆的祝福（`maid_blessing`）」——苦力怕主动逃离持有该Buff的玩家。
  - 新增共享日记 `%LOCALAPPDATA%\DeskCraft\mc-cross-diary.json` 与 `/bless`、`/diary` HTTP 端点：支持桌面完成番茄钟/深夜陪伴后发放离线或实时祝福、爱心粒子与聊天栏迎回台词；记录跨维度/阵亡的宅家留守与同行出游双轨足迹。
  - 注：Java 源码与中英文语言文件已就绪，待有 JDK/Gradle 环境编译 `desktoppet-bridge-1.0.0.jar`。
- **桌宠端跨次元闭环接入**（[McMaidSyncService.cs](src/Companion/McMaidSyncService.cs)、[DesktopPetController.cs](src/App/DesktopPetController.cs)）：
  - 番茄钟专注完成时向 MC 推送「归心似箭」+「女仆的祝福」（离线自动暂存）；深夜聊天自动记录现实日记。
  - 定时轮询 MC 足迹并弹出桌面回忆气泡，同时注入 `[MC跨次元记忆]` 至 AI 对话与摸头上下文。

### v2.1.0.0 (2026-12-16) — 产品重新定位与去播放器化瘦身（antigravity）
- **删除播放器强耦合模块**：彻底移除 [DesktopPetLyricProvider.cs](src/Audio/DesktopPetLyricProvider.cs)、[NetEaseTransport.cs](src/Audio/NetEaseTransport.cs)、[SongNavigation.cs](src/Audio/SongNavigation.cs)、[ProcessAudioCapture.cs](src/Audio/ProcessAudioCapture.cs)。
- **音频律动退级为系统总音频**（[DesktopPetAudioMeter.cs](src/Audio/DesktopPetAudioMeter.cs)）：移除播放器进程检测，统一采用系统默认输出设备 WASAPI Loopback 总音频采集，继续驱动桌宠鼓点律动与红石灯 6 频段频谱。
- **番茄钟退级为自定义提示音效**（[PomodoroTimerService.cs](src/Companion/PomodoroTimerService.cs)、[DesktopPetConfig.cs](src/App/DesktopPetConfig.cs)、[DesktopPetView.xaml](src/UI/DesktopPetView.xaml)）：移除 `WaitingSongEnd` 等曲完切歌、立即切歌与歌曲链接解析；专注结束动作简化为「仅桌面提示（`notify_only`）」与「播放自定义提示音效（`play_sound`，未指定则回退系统提示音）」，并保留「试听音效」。
- **清理 AI「锐评歌曲」与歌名/封面联动**（[DesktopPetAiService.cs](src/Companion/DesktopPetAiService.cs)、[OfflineChatResponder.cs](src/Companion/OfflineChatResponder.cs)、[DesktopPetController.cs](src/App/DesktopPetController.cs)、[App.xaml.cs](src/App/App.xaml.cs)、[DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs)、[SettingsWindow.xaml](src/UI/SettingsWindow.xaml)）：移除设置页/托盘/右键菜单的锐评歌曲入口，移除后台播放器轮询与专辑封面取色。

### v1.30.0.4 (2026-12-11) — 补丁收敛与体验修复（antigravity）
- **Bedrock `.json`（酒狐等）模型动画与贴图修复**（[BedrockModelLoader.cs](BedrockModelLoader.cs)、[BedrockAnimationPlayer.cs](BedrockAnimationPlayer.cs)）：过滤跨模型变体贴图与尺寸不匹配贴图，解析配套 `.animation.json` / `.main.animation.json` 骨骼关键帧并兼容 `"loop": true` 循环标志。
- **零食袋图标异步预加载 & 旧路径回退**（`McMaidSyncService` / `PetQuickMenuWindow`）：异步批量预加载 MC 食物图标并兼容旧存档路径回退。

### v1.30.0.0 (2026-12-11) — 多开单只隐藏/显示 + 性能与内存优化 + 多人动作菜单恢复（antigravity）
- **多开单只独立隐藏/显示**（[DesktopPetWindow.xaml.cs](DesktopPetWindow.xaml.cs)、[DesktopPetController.cs](DesktopPetController.cs)、[DesktopPetView.xaml](DesktopPetView.xaml)、[DesktopPetView.xaml.cs](DesktopPetView.xaml.cs)）：右键底栏「✕ 隐藏桌宠」多开时改为调用 `HideSinglePet` 隐藏当前这一只（保留配置、先放回访客），彻底删除移入「更多 → 🗑 移除这只桌宠」；设置页新增「👁 隐藏当前 / 显示当前」按钮，并在下拉列表标注`（已隐藏）`。
- **内存与多开流畅度优化**（`v1.29.0.1` ~ `v1.29.0.2`）：默认渲染分辨率降为 `768×768`（新增 `512`/`768` 档位），共享临时光栅缓冲 `sharedSsBgra`/`sharedSsZBuf` 与跨窗方块贴图缓存，窗口隐藏/关闭释放 `WriteableBitmap`；动画定时器降为 `DispatcherPriority.Background` 优先响应交互，多开自适应帧率 + 真实 `dt` 驱动，ZBuffer 改用 `invZ` + `Array.Clear` 脏行清零与局部 `WritePixels`。
- **多人阵型动作 & 截屏合体修复**（`v1.29.0.3` ~ `v1.29.0.4`）：右键「动作」菜单恢复 6 个多人阵型动作与齐舞/错拍切换；新增 `hiddenByMerge` 防止全屏截屏后把做客中的访客窗口重新弹出。

### v1.29.0.0 (2026-12-11) — 正版玩家皮肤拉取 + 场景植物渲染与交互修复（antigravity）
- **正版玩家皮肤一键拉取**（[MojangSkinFetcher.cs](MojangSkinFetcher.cs)、[DesktopPetView.xaml](DesktopPetView.xaml)、[DesktopPetView.xaml.cs](DesktopPetView.xaml.cs)）：在外观设置区新增「正版玩家 ID + 拉取正版皮肤」入口，通过 Mojang 官方接口获取 UUID 与皮肤 PNG，校验 PNG 文件头后缓存至 `%LOCALAPPDATA%\DeskCraft\skins\{name}_{hash8}.png`（自动清理同玩家旧缓存），后续离线可用。
- **树叶与花草/盆栽渲染修复**（[MinecraftBlockGeometry.cs](MinecraftBlockGeometry.cs)、[LitematicParser.cs](LitematicParser.cs)、[MinecraftSkinRenderer.cs](MinecraftSkinRenderer.cs)）：为原版树叶/草/蕨补充生物群系绿染（樱花/杜鹃/苍白橡木保持原色）；新增 `DrawCrossPlant` 双面 X 型交叉花片渲染、双格高花上下半贴图、`potted_*` 盆栽植物叠加及贴地花瓣薄片，并禁止植物剔除下方地面顶面。
- **交互全面修复**（`v1.28.0.1`）：修复多宠合体宿主隐藏/删除变幽灵、合体过渡并发锁、滚轮缩放未写盘、入场/分体透明度重置、左右键抢占捕获、设置页 6 位自定义色/热键单键劫持/滑杆防抖/导航高亮、番茄钟旧配置写盘与 `WaitingSongEnd` 退出竞态、生活作息 `Quiet` 卡死及 AI 记忆清空复活等交互问题。

### v1.28.0.0 (2026-12-11) — 离线陪伴聊天、摸头候选池扩充与开源准备
- **内置离线聊天**（[OfflineChatResponder.cs](OfflineChatResponder.cs)、[DesktopPetAiService.cs](DesktopPetAiService.cs)、[DesktopPetView.xaml.cs](DesktopPetView.xaml.cs)）：未配置 API Key 时自动进入内置离线陪伴模式（支持时段问候、情绪安抚、当前曲目/番茄钟/好感上下文回应及防复读），配置错误仍保留真实报错。
- **摸头候选池与 AI 惊喜**（[PatReactionPool.cs](PatReactionPool.cs)、[DesktopPetWindow.xaml.cs](DesktopPetWindow.xaml.cs)、[DesktopPetController.cs](DesktopPetController.cs)）：陌生/熟悉/亲近各 25 条 + 连点彩蛋 20 条 + 深夜/放歌专属 12 条（共 107 条，最近 10 条防复读）；已配置 API Key 时按 45 秒冷却偶发触发 AI 摸头回应（不污染对话历史）。
- **锐评歌曲改名与无 Key 禁用**（[DesktopPetView.xaml](DesktopPetView.xaml)、[App.xaml.cs](App.xaml.cs)、[DesktopPetWindow.xaml.cs](DesktopPetWindow.xaml.cs)）：三处入口统一更名为「锐评歌曲」，未配置 API Key 时禁用/隐藏。
- **开源仓库准备**：新增 MIT [LICENSE](LICENSE)、[.github/ISSUE_TEMPLATE/bug_report.yml](.github/ISSUE_TEMPLATE/bug_report.yml)，更新 [README.md](README.md) 下载/AI/兼容性说明，并在 [.gitignore](.gitignore) 忽略 `*.lnk`。
- **验证**：`build.ps1` 0 警告 0 错误，antigravity 于 2026-12-11 19:49 发布 `v1.28.0.0` 至根目录 `DeskCraft.exe`。

### v1.27.0.0 (2026-12-11) — 品牌与程序全量更名为 DeskCraft
- **程序与构建**（[DesktopPet.csproj](DesktopPet.csproj)、[build.ps1](build.ps1)、[AutoStartService.cs](AutoStartService.cs)）：`AssemblyName` 与 `Product` 改为 `DeskCraft`，正式输出 `DeskCraft.exe`（移除根目录旧 `DesktopPet.exe`），注册表自启动项同步改为 `DeskCraft`。
- **数据目录与桥接 Mod**（[DesktopPetConfig.cs](DesktopPetConfig.cs)、[DesktopPetAiService.cs](DesktopPetAiService.cs)、[MinecraftSkinRenderer.cs](MinecraftSkinRenderer.cs)、[SnackPantryStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/SnackPantryStorage.java)）：全部本地数据路径由 `%LOCALAPPDATA%\DesktopPet\` 迁至 `%LOCALAPPDATA%\DeskCraft\`（Java 源码已同步修改，待有 Gradle 环境重编 jar）。
- **界面与文档统一**：`App.xaml.cs`、`SettingsWindow.xaml`、`DesktopPetView.xaml`、`DesktopPetWindow.xaml`、`LogWindow.xaml(.cs)`、`DesktopPetController.cs`、`README.md`、`AGENTS.md` 全部统一为 `DeskCraft`（保留内部 C# 命名空间 `DesktopPet.*` 与 Mod ID `desktoppet_bridge`）。

### v1.26.0.0 (2026-12-11) — 应用图标更换为草地方块
- 去除沿用的网易云音乐 logo 换色版 `app.ico`，由 `DesktopPet-icon.png`（1024×1024 RGBA）生成 8 尺寸透明背景 [app.ico](app.ico)，主程序与托盘图标共用。
- `build.ps1` 0 警告 0 错误，二进制比对确认旧图标图层已彻底移除。

### v1.25.0.1 (2026-12-11) — 好感系统 Bug 修复与摸头平衡调整
- **摸头好感平衡**（[McMaidSyncService.cs](McMaidSyncService.cs)）：全局每日同步上限 `DailyFavSyncCap` 下调为 `12`，新增摸头 10 分钟冷却与每日最多 `3` 点（持久化于 `mc-sync-quota.json`）。
- **显示与入账一致**（[DesktopPetController.cs](DesktopPetController.cs)）：`QueueFavorabilityDeltaAsync` 返回实际入账点数，离线队列同步乐观更新缓存，`applied > 0` 时才同步亲密度并飘字 `+N 好感 ♥`。

### v1.25.0.0 (2026-12-11) — 绑定女仆自动生成人设 + 锐评提示词瘦身
- **角色人设联动**（[McMaidSyncService.cs](McMaidSyncService.cs)、[DesktopPetConfig.cs](DesktopPetConfig.cs)、[DesktopPetView.xaml.cs](DesktopPetView.xaml.cs)）：新增 10 位车万角色性格速写，绑定时自动生成人设；支持备份原人设、解绑还原、手改后清标记不覆盖。
- **锐评提示词瘦身**（[DesktopPetAiService.cs](DesktopPetAiService.cs)）：移除硬编码桌宠身份句，统一由 system 人设承接，保留多视角闲聊语气。

### v1.24.0.0 ~ v1.24.2.0 (2026-12-11) — 设置页标题栏导航条 + 界面层旧名清零
- **跳转导航条**（[SettingsWindow.xaml](SettingsWindow.xaml)、[SettingsWindow.xaml.cs](SettingsWindow.xaml.cs)、[DesktopPetView.xaml.cs](DesktopPetView.xaml.cs)）：标题栏新增 6 项 `WrapPanel` 跳转按钮，支持滚动跟随高亮与 900ms 卡片到位淡出提示。
- **界面改版**（[DesktopPetView.xaml](DesktopPetView.xaml)、[LogWindow.xaml](LogWindow.xaml)、[DesktopPetWindow.xaml](DesktopPetWindow.xaml)）：窗口/页面/日志标题与皮肤引导提示统一改版为 `MC 桌宠`（品牌层 `Product` 与托盘文案暂保留）。

### v1.23.0.0 (2026-12-11) — 设置页重排 + 按钮去 emoji + 文案与 README 重写
- 卡片按使用频率重排为「外观 → 律动 → 番茄钟 → AI → 作息 → MC 联动」；全量清理 4 个 XAML 窗口及代码动态赋值的按钮 emoji（保留几何功能符号与色值圆点）；重写设置页说明与 `README.md`。

### v1.22.0.0 (2026-12-11) — 设置页 UI 改造：折叠降密度 + 语义字阶 + 强调色收敛
- 新增 `SectionExpanderStyle` 将 4 处低频设置收进默认收起的 `Expander`；新增 `BodyNoteStyle` / `CaptionStyle` / `FieldLabelStyle` 语义字阶（走 `DynamicResource`）；全页强调按钮收敛为每卡 1 个。

---

## 历史里程碑归档（v1.1.0.0 ~ v1.21.0.0）

| 版本号 | 日期 | 核心成果 |
| :--- | :--- | :--- |
| `v1.21.0.0` | 2026-12-11 | VPet 浮层全面精修：提取 MC 原版 16×16 食物图标，独立「动作」「更多」毛玻璃二级面板，移除旧原生 `ContextMenu`，聊天框失焦自动收起 |
| `v1.20.0.0` | 2026-12-10 | 绑定 MC 女仆自动同步本地/自定义包 `.bbmodel` 与 `.png` 皮肤，并自动对齐 `.bbmodel` 内嵌多贴图索引 |
| `v1.19.0.0` | 2026-12-10 | VPet 风格右键毛玻璃浮层与连续喂食面板、MC 离线每 45 分钟饱食度自然消耗（下限 0 不掉血）、摸头/投喂头顶飘字反馈 |
| `v1.18.0.0` | 2026-12-10 | Forge 1.20.1 桥接 Mod（`127.0.0.1:28945` 实时同步 + `次元零食箱` GUI/漏斗/红石上升沿传食）与离线存档快照降级/上线补发队列 |
| `v1.16.0.0` | 2026-12-09 | 桌宠尺寸上限放宽至 `1000 px`、镜头缩放 `4.0×`，支持 `1024 / 1536 / 2048` 三档动态高清渲染分辨率 |
| `v1.13.0.0 ~ v1.15.0.3` | 2026-12-09 | `.bbmodel` 骨骼树 FK 与关键帧/Molang 动画引擎、内嵌多贴图切换、YSM 专属动作轮盘、并行眨眼/耳动/摇尾巴与做客同框修复 |
| `v1.12.0.0` | 2026-12-09 | 轻陪伴养成 v2：摸头/聊天/番茄钟/音乐陪伴收益接入亲密度，按档位解锁 `Wave`/`SitSwing`/`Sleep` 与空闲不打扰缓播 |
| `v1.11.0.0` | 2026-12-08 | 桌面 MC 微缩生态箱：昼夜双光源（3D BFS 不穿墙暖光 + Voxel AO + `lighting-tune.json` 热重载）、原版 JSON 方块模型解析与大建筑自适应 |
| `v1.10.0.0` | 2026-12-08 | AI 持久化记忆（`ai-memory.json` 10 轮短期 + 每 4 轮后台提炼长期摘要）、锐评隔离与关系/心情注入 |
| `v1.9.0.0 ~ v1.9.0.5` | 2026-12-06 | 场景一键展开/收起、多开拖拽/右键串门合并同框（含盔甲架上限与分开还原）及启动入场动画 |
| `v1.8.0.0 ~ v1.8.2.1` | 2026-12-06 | 亲密度与心情基础模型（`PetBondService.cs`）、空闲自主小动作（`TryIdleAct`）、HKCU Run 开机自启动（延迟 10 秒） |
| `v1.7.0.0 ~ v1.7.2.2` | 2026-12-05 ~ 06 | 隐藏即停渲染、多屏全屏自动隐藏、退让式全局热键、`DesktopPetLogger` 统一日志与 `LogWindow` / `--logs` 应急模式 |
| `v1.6.0.0` | 2026-12-05 | 可编辑生活作息表（8 段默认模板）与低/中/高三档随机事件气泡 |
| `v1.3.1.0 ~ v1.5.0.0` | 2026-12-05 | 多模式番茄钟（经典/破冰/校园/心流/自定义 + 5 分钟顺延）、歌词精准定位诊断与去公式化多视角锐评 |
| `v1.1.0.0 ~ v1.2.0.0` | 2026-12-05 | 剥离旧工具箱残留、独立 DPAPI 加密 AI 配置、QQ/网易云/酷狗多播放器适配、内置材质与 `.litematic` 投影预设 |

---

## 最近维护留痕
- 2026-12-11 antigravity：压缩 `handoff.md`（历史明细归档至 git 历史 `0184739`），并按 `v1.26.0.0` 项目现状重写 `README.md`。
- 2026-12-11 antigravity：发布 `v1.27.0.0`，完成 `DeskCraft` 全量品牌、可执行文件（`DeskCraft.exe`）与数据目录（`%LOCALAPPDATA%\DeskCraft\`）更名；`build.ps1` 0 警告 0 错误通过。
- 2026-12-11 workbuddy：扩充美化双人舞台投影素材 `<MC实例目录>/schematics/8.litematic`（5×6×5 / 27 块 → 5×7×7 / 76 块；阶梯黑石托底 + 正面小台阶 + 对称翼状灯架 + 唱片机 C 位；13 盏红石灯保留律动主视觉）。原底稿摘要（如需回滚）：27 块 = redstone_lamp×20 + gold_block×5 + shroomlight×2，Position=(4,0,4)/Size=(-5,6,-5)。生成器 `.workbuddy/stage_gen.py`。按 `LitematicParser.cs` 同款算法端到端验证：双盔甲架锚点 (3.5,2,2.5)/(1.5,2,2.5) 不变、脚下菌光体对齐、头顶与正前方净空。纯素材改动，不涉及 exe 发布 / 版本号 / 备份。
- 2026-12-11 workbuddy（同日再改，用户要求背后红石灯改「矩形频段墙谱」）：`8.litematic` 迭代为 **6×7×7 / 98 块**，红石灯收拢为 z=0 单层 **6 列×4 行=24 盏规整矩形墙**（此前是翼状散灯，会污染频段列包围盒）。依据 `MinecraftSkinRenderer.cs` 的 `EvaluateRedstoneLampIntensity`(meter 模式)：列轴取红石灯包围盒跨度最大的水平轴、bandIdx=round(colNorm×5) 映射 6 个 FFT 频段、每列自下而上填充。6 列正好 1:1 对应 6 频段，墙中心 x=2.5 对齐双人 C 位；宽度 5→6 仍在 7 格内。顶沿菌光暖光带、底沿金块+中央 jukebox、两侧云杉栅栏，头顶/正前方净空保持。渲染器同款算法验证通过（bandIdx=[0..5]、阶梯填充模拟正常）。纯素材改动，无 exe/版本/备份变动。
- 2026-12-11 workbuddy（第三次微调，用户指出 duo 与菌光体不对称）：`8.litematic` 盔甲架锚点由 (1.5,2,2.5)/(3.5,2,2.5) 改为 **(1.5,2,2.5)/(4.5,2,2.5)**，菌光体基座方块由 x=1/3 改为 **x=1/4**，中线金块拆为 x=2/3 两块（98 块不变）。原因：6 格宽墙的方块中心(x+0.5)中心=3.0，原 duo 中心 2.5 偏左半格；现墙/锚点/菌光三者中心均=3.0，高台行呈 `B M G G M B` 严格镜像。频谱墙 bbox 与 bandIdx=[0..5] 不受影响，净空保持。纯素材改动。
- 2026-12-11 workbuddy（第四次微调，用户要求下界主题加两团火焰）：`8.litematic` 在高台前沿左右角 **(0,2,3)/(5,2,3)** 各放 1 格 `minecraft:fire`（替换原该处云杉栅栏，栅栏仅保留 z=2 两格），总块数仍 98。已确认渲染器原生支持：交叉面片几何(0.9 格宽)、isEmissive、`fire_0` 动画帧+橙色贴图 fallback；fire 不参与红石灯包围盒，6 频段映射 bandIdx=[0..5] 不变。端到端验证：火焰坐标/对称/频谱墙/头顶与正前方净空全通过。纯素材改动，无 exe/版本/备份变动。
- 2026-12-11 workbuddy（同日回退上一步火焰）：用户反馈火焰渲染形态不符预期（"井字变十字"），要求改了就回退。核查确认工作区 .cs 改动均为其他工具遗留、本次未改任何渲染源码；火焰"十字交叉面片"是 `MinecraftBlockGeometry.cs` 既有实现，非本次引入。已将 `8.litematic` 恢复至加火前状态：palette 移除 fire（回到 9 项），(0,2,3)/(5,2,3) 恢复云杉栅栏（4 格栅栏全回到位），总块数 98。端到端验证：无 fire、锚点/频谱墙/对称不变。纯素材改动。
- 2026-12-16 antigravity：发布 `v2.1.0.0`（原定 `1.31.0.0` 升级为 `2.1.0.0`），并将 `v1.30.0.4` 永久归档至 `archive\DeskCraft_v1.30.0.4.exe`；完成去播放器化重新定位瘦身，`build.ps1` 0 警告 0 错误通过。
- 2026-12-17 antigravity：发布 `v2.2.0.0`，落地跨次元原创Buff（「归心似箭」「女仆的祝福」）与旅行酒狐双轨跨次元记忆闭环（C# 端 `build.ps1` 0 警告 0 错误通过；`mc-bridge-mod` Java 源码与语言文件已写入，待有 Gradle 环境编译 jar）。
- 2026-12-18 antigravity：发布 `v2.3.0.0`，实装「跨次元魂符（跨存档搬家）」并首次将 v2.2+v2.3 Mod 源码编入 `desktoppet-bridge-1.1.0.jar` 安装至 mods 目录；Gradle `build` 与 `build.ps1`（0 警告 0 错误）通过，游戏内全链路待实测。
- 2026-12-22 antigravity：落地 **Debug 调试版底座 + 窗沿空中露台 + 存档家园微缩拓印 + 双端《成书》手信 + Mod 1.2.0**（根目录正式版 `DeskCraft.exe` 保持 `2.3.0.0` 未改动）：
  - 更新 [IDEAS.md](IDEAS.md) 锁定零 API Key 路线；改造 [DesktopPet.csproj](DesktopPet.csproj) 分离 `Debug`/`Release` 输出并新增 [build-debug.ps1](build-debug.ps1)、[DebugWindow.xaml](src/UI/DebugWindow.xaml) 与 `--debug` / `--debug-sandbox` 沙盒隔离。
  - 新增 [WindowPerchService.cs](src/Companion/WindowPerchService.cs) 实现无钩子窗沿停靠与 `GetLastInputInfo` 节奏感知，接入 [DesktopPetWindow.xaml.cs](src/UI/DesktopPetWindow.xaml.cs) 右键「停靠窗沿」开关。
  - 新增 [HomeSnapshotStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/HomeSnapshotStorage.java) 与 [CrossDimLetterStorage.java](mc-bridge-mod/src/main/java/com/desktoppet/bridge/CrossDimLetterStorage.java)，编入 `desktoppet-bridge-1.2.0.jar` 并安装至 `mods/`（旧 `1.1.0` 已移至 `backups\desktoppet-bridge-1.1.0_old.jar`）；桌面端接入 [LitematicParser.cs](src/Rendering/LitematicParser.cs) JSON 快照直读与 [CrossDimLetterService.cs](src/Companion/CrossDimLetterService.cs) 桌面《成书》图标信箱。
  - 验证：`build-debug.ps1`（Debug 0 警告 0 错误）、`dotnet build -c Release -p:Platform=x64`（Release 0 警告 0 错误）、Gradle `1.2.0` 编译通过。
- 2026-12-25 antigravity：正式发布 `v2.4.0.0` 至根目录 `DeskCraft.exe`（备份 `DeskCraft_v2.3.0.0_20261225_2130.exe`，清理 `v2.1.0.0` 旧备份）；合入 `8904502`/`dbe6ba1` 后修复窗沿停靠 Z 序回退/延迟/最大化判定、末影珍珠离场可视性与资源同步、新增设置页「立即同步信箱」与右键调试面板入口；`build.ps1` 与 `build-debug.ps1` 均 0 警告 0 错误通过。
- 2026-12-27 antigravity：发布 `v2.5.1.0` 至根目录 `DeskCraft.exe`（备份 `DeskCraft_v2.5.0.1_20261227_0809.exe`，清理 `v2.4.1.0` 旧备份）；完成 `assets/blocks.zip` 单文件打包、图标去重无损压缩、Bedrock变体贴图懒加载、增量扫描线光栅器、音频FFT预计算及MC离线探活零异常/写盘合并优化；`build.ps1` 与 `build-debug.ps1` 均 0 警告 0 错误通过，完成 1 小时连续运行零泄漏验收（0 WARN/ERROR、0 稳态I/O、LOH +0.000MB/h）。
