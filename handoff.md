# DesktopPet 研发交接与更新日志

- **当前正式版本**：`1.26.0.0`（应用图标更换为草地方块，去除沿用的网易云音乐 logo 换色版；此前 1.25.0.1：好感显示与入账一致性修复）
- **正式发布文件**：`DesktopPet.exe`（638.5 KB / 653824 bytes / 2026-12-11 16:26）
- **最近备份**：`backups\DesktopPet_v1.25.0.1_20261211_162526.exe`、`backups\DesktopPet_v1.25.0.0_20261211_160512.exe`。
- **版本控制**：项目已于 2026-12-06 20:39 初始化为 git 仓库，首个提交 `c33ef96` 为 v1.9.0.5 基线（1170 个文件）。`bin/ obj/ logs/ backups/ *.zip __srctest/` 已忽略。最近提交 `3c2c386`（v1.26.0.0 图标发布），此前 `7e34f26`（模组与图标入库）、`138078e`（3 个遗留源码入库 + v1.25.0.1 固化）。
- **下一步方向**：实机测试 MC 1.20.1 车万女仆双向同步、次元零食箱（GUI 手动 + 红石上升沿 + 漏斗）与桌面投喂链路；后续规划：轻量联机串门。
- **待用户实测（本机环境无法替代）**：① v1.18.0.0 启动 MC 1.20.1 验证 `desktoppet-bridge-1.0.0.jar` 实时同步、`次元零食箱` 红石脉冲/漏斗转换与右键「🍱 投喂零食」；② v1.15.0.3 YSM 去做客同框保持模型、PNG ↔ YSM 单人动作同步及膝盖弯曲观感；③ v1.15.0.0 YSM 专属动作轮盘与并行眨眼/摇尾巴效果；④ v1.14.0.0 设置页导入 `.bbmodel` 与右键「🎨 切换模型贴图」。
- **更新时间**：2026-12-11 16:26

---

## 更新日志

### v1.26.0.0 (2026-12-11) — 应用图标更换为草地方块
- 2026-12-11 16:26 workbuddy：更换应用图标（视觉身份改版，版本 1.25.0.1 → 1.26.0.0）。旧 `app.ico` 是从其他项目带出的网易云音乐 logo 换色版，有第三方商标风险；改为与项目定位一致的 Minecraft 草地方块图标。
  - **图标源文件**：`DesktopPet-icon.png`（1024×1024 RGBA，用户提供的草地方块方案）与 `DesktopPet-icon.svg`，已随 `7e34f26` 纳入版本控制。
  - **图标生成**（[app.ico](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/app.ico)）：由 PNG 生成 8 尺寸 ICO（16/20/24/32/48/64/128/256），全部为透明背景；`csproj` 的 `ApplicationIcon` 与嵌入式资源 `DesktopPet.AppIcon.ico`（托盘图标用）共用同一文件，一处替换全局生效。16px 放大检查轮廓清晰。
  - **验证**：`build.ps1` 编译 0 警告 0 错误；根目录 `DesktopPet.exe` 653824 bytes / `FileVersion=1.26.0.0`，与构建产物一致；从 exe 二进制中比对图标图层字节，确认新草地方块图层已嵌入、旧网易云图层已彻底消失；`backups\` 已清理至最近两份（v1.25.0.1 / v1.25.0.0）。

### 工作区整理与构建验证（2026-12-11 16:05~16:26）— 不涨版本号
> 接续分享会话《评估项目设置页面 UI 改造清单》，处理多任务并行遗留的工作区问题。本轮 git 整理**未改业务代码、未改版本号**。

- **构建验证**：单独构建 `dotnet build DesktopPet.csproj -c Release -p:Platform=x64` 通过（0 警告 0 错误）。此方式只输出 `bin\`，不覆盖根目录正式 exe、不需抢锁，适合纯验证。
- **遗留源码入库**（`138078e`）：`BedrockAnimationPlayer.cs`、`BedrockModelLoader.cs`、`PetQuickMenuWindow.xaml.cs` 三个**被引用但从未跟踪**的源码纳入版本控制——此前 `git clean` 会导致编译失败。连同 v1.25.0.0~1.25.0.1 期间累积的已发布改动一起固化（14 文件，2657 行）。提交前后抢/放 `desktoppet-release` 锁。
- **模组与图标入库**（`7e34f26`）：`mc-bridge-mod\`（Fabric 模组 27 个源码/资源文件，`.gradle/` 与 `build/` 已由 gitignore 排除）与 `DesktopPet-icon.png` / `.svg` 纳入版本控制，避免未跟踪资源被误清理。
- **工作区安全状况核对**：已跟踪文件零未提交改动、锁空闲、正式 exe 与源码构建产物一致、backups 两份可恢复。核心资产安全；截图/视频/生成图片等可再生资源仍留在工作区未入库。
- **防打架提醒**：三个工具共用同一目录；动 `DesktopPet.exe` / `backups\` / `handoff.md` 前必须先抢 `desktoppet-release` 锁，一次只让一个工具写代码。

### v1.25.0.1 (2026-12-11) — 好感系统 Bug 修复与摸头平衡调整
- 2026-12-11 16:06 antigravity：修复摸头好感“显示加了实际没加”的 Bug，并按方案 A 调整摸头好感平衡性（版本 1.25.0.0 → 1.25.0.1）。
  - **摸头好感平衡**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)）：全局每日桌面端同步上限 `DailyFavSyncCap` 从 `24` 下调至 `12`；新增摸头专属 **10 分钟冷却**（`PatFavCooldownSec = 600`）与**每日最多 3 点**（`DailyPatFavCap = 3`，持久化于 `mc-sync-quota.json` 的 `patSent` 字段）。
  - **显示与入账一致**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)）：`QueueFavorabilityDeltaAsync` 改为返回实际入账点数 `Task<int>`；MC 离线进入待同步队列时同步乐观更新 `cachedMaids[maidUuid].Favorability` 与 `FavorabilityLevel`；`DesktopPetController.ApplyMcFavorabilityDeltaAsync` 仅在 `applied > 0` 时同步 `bond.SyncFromMcFavorability` 并弹出 `+N 好感 ♥` 飘字（冷却或达到上限时不再误导性飘字）。
  - **验证**：`build.ps1` 编译 0 警告 0 错误；根目录 `DesktopPet.exe` 654848 bytes / `FileVersion=1.25.0.1`；`backups\` 已清理至最近两份（v1.25.0.0 / v1.24.2.0）。

### v1.25.0.0 (2026-12-11) — 绑定女仆自动生成人设 + 锐评提示词瘦身
- 2026-12-11 15:04 workbuddy：绑定 MC 女仆时按角色自动生成 AI 人设，并给锐评提示词瘦身（新功能，版本 1.24.2.0 → 1.25.0.0）。按用户要求先改人设、再动提示词，两条一起发布。
  - **背景**：绑定车万女仆后，AI 侧只拿到一串数值状态（`McMaidSyncService.DescribeForAi`：在线/休假、女仆名、好感度、饱食度、血量、工作），没有任何角色设定，说的还是「番茄钟学习监督桌宠」，人设与女仆割裂。
  - **角色识别与人设生成**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)）：新增 `CharacterTraits`（10 个车万角色性格速写：灵梦 / 魔理沙 / 咲夜 / 蕾米莉亚 / 芙兰 / 恋恋 / 早苗 / 妖梦 / 幽幽子 / 琪露诺）与 `TryBuildPersonaForMaid`，沿用 `ModelAliases` 从 `YsmModelId` / `ModelId` / 名称识别角色；识别不到（例如 winefox 酒狐）退回按女仆名生成的通用人设，不硬编性格。
  - **绑定 / 解绑 / 手改三态**（[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：`PetProfile` 新增 `AiPersonaBeforeMaid` / `AiPersonaFromMaid`，Normalize、序列化、读取三处同步补齐（漏一处就会在每次读配置时被清空）。绑定时只有「当前人设不是女仆生成的」才记一次备份，换绑别的女仆不会覆盖原人设；解除绑定还原备份；点预设或手改人设则清标记，解除绑定不再还原。`OnAiPersonaLostFocus` 改为「内容没变就不动」，避免只是点一下别处就把自动生成标记洗掉。
  - **设置页**（[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)）：「绑定女仆」行新增默认勾选的「绑定时同步人设」复选框，绑定结果与皮肤同步结果一起显示在 MC 状态栏。
  - **锐评提示词瘦身**（[DesktopPetAiService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetAiService.cs)）：`CommentCurrentSongAsync` 去掉身份句「你是陪我听歌的桌宠，不是点评员」，改为「这一轮只接一句闲聊，别写乐评、别打分」；v1.5.0.0 调出来的视角轮换与口语化语气原样保留。身份统一交给 system 人设（绑定后即女仆角色），避免 prompt 与人设打架。
  - **验证**：`build.ps1` 编译 0 警告 0 错误；根目录 `DesktopPet.exe` 652288 bytes / `FileVersion=1.25.0.0`，根目录仅一个正式 exe；`backups\` 已清理至最近两份（v1.24.2.0 / v1.24.1.0）。
  - **待用户实机确认**：① 已有绑定不会自动回填人设（避免静默覆盖手写人设），需要在「绑定女仆」下拉框重新选一次才会套用；② 角色识别是否命中实际女仆模型，未命中会在状态栏提示「未识别到具体车万角色」；③ 瘦身后的锐评是否仍保持「不写乐评」的闲聊感。

### v1.24.1.0 (2026-12-11) — 设置页标题改版（身份前置）
- 2026-12-11 14:46 workbuddy：设置页三处标题文案改版（文案调整，版本 1.24.0.0 → 1.24.1.0）。命名方案与改动范围均由用户选定：**方案 A**（身份前置 + 功能补充）、**只改界面不动品牌层**。
  - **三处标题**（[SettingsWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/SettingsWindow.xaml)、[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)）：窗口标题栏 `桌宠与番茄钟` → `MC 桌宠`；标题栏左上角 `音乐桌宠与番茄钟` → `设置`；页面大标题卡 `音乐桌宠与番茄钟` → `MC 桌宠 · 音乐与专注`。
  - **改动理由**：原名把功能当身份（"音乐桌宠与番茄钟"只提功能），看不出与 Minecraft 的关联；改为身份前置后，任务栏一眼可认出是 MC 工具。同时消除原「标题栏左上角」与「页面大标题卡」文字完全相同、上下紧挨的重复，三处各司其职：任务栏识别身份 / 说明窗口用途 / 讲定位。
  - **范围边界**：品牌层**未动** —— `DesktopPet.csproj` 的 `Product`、托盘提示（`App.xaml.cs` 4 处）、`README.md` 标题均保持 `音乐桌宠与番茄钟`，待命名用顺手后再一次性统一。
  - **未纳入 v1.24.1.0 范围的界面文案**：`LogWindow.xaml` 标题、`DesktopPetWindow.xaml` 皮肤引导提示 —— 已在 **v1.24.2.0** 完成，见下条。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 649216 bytes / `FileVersion=1.24.1.0`；`backups\` 已清理至最近两份。

### v1.24.2.0 (2026-12-11) — 界面层旧名清零
- 2026-12-11 14:52 workbuddy：补齐 v1.24.1.0 未纳入的两处界面文案（文案调整，版本 1.24.1.0 → 1.24.2.0）。
  - **日志窗口标题**（[LogWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/LogWindow.xaml)）：`运行日志 - 音乐桌宠与番茄钟` → `运行日志 - MC 桌宠`。
  - **桌宠皮肤引导提示**（[DesktopPetWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml)）：`右键打开「桌宠与番茄钟」导入 .png 皮肤即可显示 3D 角色` → `右键打开「MC 桌宠」导入 .png 皮肤即可显示 3D 角色`。该提示在未导入皮肤时显示，用户看到概率高，原文案指向的窗口名已不存在。
  - **范围**：至此 **XAML 界面层已无旧名残留**（已全量 grep 确认）。品牌层仍按约定保留 `音乐桌宠与番茄钟` —— `DesktopPet.csproj` 的 `Product`、`App.xaml.cs` 托盘相关 4 处、`README.md` 标题，待统一。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 649216 bytes / `FileVersion=1.24.2.0`；`backups\` 已清理至最近两份（v1.24.1.0 / v1.24.0.0）。

### v1.24.0.0 (2026-12-11) — 设置页标题栏导航条
- 2026-12-11 14:41 workbuddy：设置页标题栏新增跳转导航条（新功能，版本 1.23.0.0 → 1.24.0.0）。形态、跳转行为、跟随高亮三项均由用户选定：独立细条长标签 / 只跳转不展开折叠区 / 滚动跟随高亮。
  - **导航条**（[SettingsWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/SettingsWindow.xaml)）：标题栏 `Grid` 新增第二行，用 `WrapPanel` 放 6 个 `Button`，文案与卡片标题一致（桌宠外观与投影 / 音乐律动与桌面行为 / 专注番茄钟 / AI 陪听与人设 / 生活作息 / MC 联动）。用 `WrapPanel` 而非 `StackPanel` 是为了窄窗口下自动换行、不截断文字。新增 `NavItemStyle` / `NavItemActiveStyle` 两套样式，当前项用 `PetAccentSoftBrush` 底 + `PetAccentBorderBrush` 描边 + `PetOnAccentSoftBrush` 文字，全部走 `DynamicResource`，深浅主题与强调色跟随均不受影响。
  - **跳转与高亮**（[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：6 张卡片加 `x:Name`（`CardAppearance` / `CardRhythm` / `CardPomodoro` / `CardAi` / `CardLife` / `CardMc`），`ScrollViewer` 命名 `PageScroll`。新增 `public void ScrollToCard(string)`，用 `TransformToAncestor(PageScroll)` 算卡片相对偏移后 `ScrollToVerticalOffset`，顶部留 16px 余量；选它而非 `BringIntoView()` 是因为后者只保证卡片「露出」而可能停在半截。
  - **跟随高亮**：新增 `public event Action<string> CurrentCardChanged`，监听 `PageScroll.ScrollChanged`，以「视口顶部 + 96px」为探测线判定当前卡片；已滚到底部时强制判定为最后一张，否则末卡顶部永远够不到视口顶端会一直不高亮。`SetCurrentCard` 做「值未变才通知」判断，避免滚动时每帧刷样式。
  - **到位提示**：每张卡片内加一个 `Opacity=0` 的 `Border` 覆盖层（`CardXxxFlash`），跳转时用 `DoubleAnimation` 从 0.55 淡出到 0（900ms CubicEase）。不改卡片本身 `Background`，避免与 `DynamicResource` 打架。折叠区不自动展开，保持 v1.22 调好的首屏密度。
  - **跨容器接线**（[SettingsWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/SettingsWindow.xaml.cs)）：原先 `RootHost.Children.Add(new DesktopPetView(...))` 没留引用，改为存 `settingsView` 字段并订阅 `CurrentCardChanged`，导航按钮 `Tag` 存卡片名，点击时调 `ScrollToCard`。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 649216 bytes / `FileVersion=1.24.0.0`；XAML 解析通过，81 个 `x:Name` 无重复，6 个导航按钮 `Tag`→卡片名映射逐个核对一致；已确认卡片直接挂在 `PageScroll` 的 `StackPanel` 下，`TransformToAncestor` 可正确求值。`backups\` 已清理至最近两份（v1.23.0.0 / v1.22.0.0）。
  - **待用户实机确认**：导航条在最小宽度 780 下换行后的观感、跳转到位精度、滚动跟随高亮是否有抖动、到位提示的强度是否合适。

### v1.23.0.0 (2026-12-11) — 设置页重排 + 按钮去 emoji + 文案与 README 重写
- 2026-12-11 14:35 workbuddy：设置页卡片按使用频率重排、按钮 emoji 全部清理、标题与说明文案重写，并重写 README（新功能，版本 1.22.0.0 → 1.23.0.0）。
  - **卡片按使用频率重排**（[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)）：原「番茄钟居首」改为「外观 → 律动 → 番茄钟 → AI → 作息 → MC 联动」，即先定「它长什么样」，再调「怎么动」，功能模块靠后。脚本按卡片注释边界整体搬移，68 个 `x:Name` 无重复，4 个 `Expander` 与 4 个代码控制 `Visibility` 的元素位置均校验通过。顺带修掉原卡片4 缺 `Margin` 导致重排后与下一张粘连的问题。
  - **按钮 emoji 全清**：`DesktopPetView.xaml`(32 个按钮) / `SettingsWindow.xaml` / `LogWindow.xaml` / `PetQuickMenuWindow.xaml` 的 `Button` 文案 emoji 全部移除，含 6 处代码动态赋值（`TogglePetButton`、`PauseResumeButton`、`CopyButton`、`ThemeToggleButton`）。按约定保留 `↺ ✕ ▶ ← ⋯ ＋ ✓` 几何功能符号与下拉框颜色圆点（🔴🔵🟢🟣🟠 承载色值信息）。按钮 emoji 残留校验为 0。
  - **文案重写**：标题卡副标题改为「把 Minecraft 角色和建筑搬上桌面：它会跟着你放的歌律动、陪你专注工作，也能和存档里的女仆双向互动。」；卡片1 标题改「桌宠外观与投影」、卡片2 改「音乐律动与桌面行为」，说明从技术参数罗列改为用户视角的表述。
  - **README 重写**（[README.md](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/README.md)）：原文停留在「3D 生态箱」且声称「尚未发布预编译包」，与现状严重脱节。新版明确三件事定位（好看 / 好用 / 好玩），按桌宠与场景、音乐律动、番茄钟与作息、AI 陪听、MC 女仆联动五块组织，新增「首次配置」表格对应设置页 6 张卡片顺序，补上 MC 联动依赖与构建说明。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 643584 bytes / `FileVersion=1.23.0.0`；`backups\` 已清理至最近两份（v1.22.0.0 / v1.21.2.0）。
  - **待用户实机确认**：重排后的首屏观感与阅读顺序是否顺手、去掉 emoji 后按钮是否仍易辨识（尤其「＋ 召唤新桌宠」「✕ 送走当前」这类靠符号区分的操作）、README 定位表述是否准确。

### v1.22.0.0 (2026-12-11) — 设置页 UI 改造：折叠降密度 + 语义字阶 + 强调色收敛
- 2026-12-11 14:01 workbuddy：按重写后的改造清单实装设置页 UI（新功能，版本 1.21.2.0 → 1.22.0.0）。
  - **次要设置折叠降密度**（[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)）：新增 `SectionExpanderStyle`，把 4 处低频设置收进默认收起的 `Expander` —— 卡片2「灯光效果与角色组合预设（进阶）」、卡片3「接口配置（地址 / 模型 / API Key）」、卡片5「作息表时段编辑」、卡片6「存档绑定与女仆扫描」。主流程（选桌宠 / 导入皮肤 / 启用人设 / 锐评 / 开关类）全部留在折叠区外。
  - **语义字阶样式**：新增 `BodyNoteStyle`(12.5) / `CaptionStyle`(11.5) / `FieldLabelStyle`(13)，替换原先散落的硬编码 `FontSize` + `Foreground` 组合；颜色一律走 `DynamicResource`，深浅双主题不受影响。
  - **强调按钮每卡片收敛为 1 个**：`SwitchNowButton`（🎶 立即切到目标曲）去掉 `AccentButtonStyle` 降级为次级按钮，避免与卡片1 主按钮「🍅 开始专注」同时出现两个强调色。全页强调按钮由 5 个收敛为 4 个：开启桌宠 / 开始专注 / 导入皮肤 / 立即锐评。
  - **安全边界**：`TargetSongPanel`、`CustomStepsPanel`、`SwitchNowButton`、`MultiPetSlotsPanel` 四个由代码控制 `Visibility` 的元素保持在折叠区外，避免代码设 `Visible` 时被折叠区吞掉；已用脚本校验 68 个 `x:Name` 无重复、上述 4 个元素均未被 `Expander` 包裹。
  - **未采纳原清单的两条**：① 倒计时改深色 `#1A1917` —— 会打掉夜间主题（夜间 ink 为 `#EDE6D9`），且现状已是强调色 34px/Bold 非「浅米黄看不清」；② 去掉描边改用 `#E6E4DE` 填充分层 —— 实测卡片 `#EEEDE8` 对控件底 `#E6E4DE` 仅 **1.08:1**、对描边 `#D0CFC8` 仅 1.33:1，均远低于 WCAG 1.4.11 的 3:1 门槛，去描边后输入框会糊进卡片。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 643584 bytes / `FileVersion=1.22.0.0`；`backups\` 已清理至最近两份（v1.21.2.0 / v1.20.0.0）。
  - **待用户实机确认**：折叠区默认收起后的首屏观感、4 个折叠标题在深浅主题下的可读性；折叠区内的下拉框/输入框在首次展开时是否正常回填当前配置值。

### v1.21.0.0 (2026-12-11) — VPet 浮层全面精修与真实食物图标
- 2026-12-11 00:01 antigravity：完成右键浮层 6 项实机体验优化与旧原生菜单退休（新功能，版本 1.20.0.0 → 1.21.0.0）。
  - **喂食真实物品图标**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)、[PetQuickMenuWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetQuickMenuWindow.xaml.cs)）：新增 `TryLoadMcItemIcon` 从 MC 版本 jar 提取原版 16×16 食物 PNG 像素风清晰缩放显示，Mod 食物自动匹配分类 Emoji。
  - **独立「🎭 动作」与「⋯ 更多」毛玻璃二级面板**（[PetQuickMenuWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetQuickMenuWindow.xaml)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：彻底移除老式系统 `ContextMenu`，动作/贴图切换、生态光影、锐评歌曲、串门/分开玩、重置视角、鼠标穿透均在统一毛玻璃浮层内完成；底部「✕ 隐藏」明确为「✕ 隐藏桌宠」。
  - **聊天框自动收起与专注暂停修复**（[DesktopPetWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：聊天输入条失去焦点或 5 秒无操作自动隐藏；专注按钮基于 `IsPaused` 准确切换「开始专注 / 暂停专注 / 继续专注」。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 633856 bytes / `FileVersion=1.21.0.0`；`backups\` 已清理至最近两份。

### v1.20.0.0 (2026-12-10) — 绑定 MC 女仆时自动同步皮肤与模型
- 2026-12-10 23:20 antigravity：新增绑定女仆时的皮肤/模型自动匹配与切换（新功能，版本 1.19.0.0 → 1.20.0.0）。
  - **智能匹配与多贴图对齐**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)）：新增 `TryResolveSkinForMaid`，结合女仆 `YsmModelId`、`ModelId`、名称及中英文别名（如 `winefox` ↔ `酒狐`），依次检索本地预设/皮肤目录及 MC `tlm_custom_pack`、`config\yes_steve_model\custom` 中的 `.bbmodel` / `.png`，并按 `YsmModelTexture` 自动对齐 `.bbmodel` 内嵌贴图索引。
  - **设置页开关与即时应用**（[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：新增默认勾选的「绑定时同步皮肤」复选框，绑定下拉框选中后自动切换皮肤并显示匹配结果（未命中时保留原皮肤不覆盖）。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 631808 bytes / `FileVersion=1.20.0.0`；`backups\` 已清理至最近两份。

### v1.19.0.0 (2026-12-10) — VPet 风格右键快捷浮层 + 桌面饱食度流逝 + 飘字强反馈
- 2026-12-10 23:18 antigravity：重做右键交互为 VPet 风格快捷浮层与独立喂食面板，恢复离线饱食度时间流逝并新增头顶飘字反馈（新功能，版本 1.18.0.1 → 1.19.0.0）。
  - **VPet 风格右键浮层与喂食面板**（[PetQuickMenuWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetQuickMenuWindow.xaml)、[PetQuickMenuWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetQuickMenuWindow.xaml.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：右键弹出圆角毛玻璃浮层，顶部展示女仆名称、MC 在线/桌面陪伴徽章及好感/饱食/血量三条进度条；中部 2×3 快捷按钮（喂食、聊天、动作、场景、专注、设置）；点击「🍱 喂食」切换为独立零食袋面板支持连续投喂并实时刷新进度条；底部保留「⋯ 完整菜单」入口。
  - **桌面离线饱食度时间流逝**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)）：MC 离线时在桌宠运行期间按每 45 分钟 `-1` 点饱食度自然消耗（下限 `0`，不掉血不饿死，持久化至 `mc-offline-hunger.json`，防休眠跨天误扣）。
  - **头顶飘字强反馈**（[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：新增 `ShowFloatingFeedback()`，摸头飘字 `+1 好感 ♥`，投喂飘字 `+N 饱食  +M 好感 ♥` 并配合弹簧弹跳与台词。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 628224 bytes / `FileVersion=1.19.0.0`；`backups\` 已清理至最近两份。

### v1.18.0.0 (2026-12-10) — MC 1.20.1 车万女仆双向同步 + 「次元零食箱」
- 2026-12-10 22:38 antigravity：完成 Forge 1.20.1 桥接 Mod（含红石脉冲次元零食箱）与 DesktopPet 双向同步集成（新功能，版本 1.17.0.0 → 1.18.0.0）。
  - **Forge 1.20.1 桥接 Mod**（[mc-bridge-mod/](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/build.gradle)）：
    - 本地 HTTP 服务 `127.0.0.1:28945`（[BridgeHttpServer.java](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/src/main/java/com/desktoppet/bridge/BridgeHttpServer.java)、[MaidReflectionHelper.java](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/src/main/java/com/desktoppet/bridge/MaidReflectionHelper.java)）：反射读写 `EntityMaid` / `FavorabilityManager`（实测车万女仆 1.5.3 好感阈值 `0 / 64 / 192 / 384`），提供 `/status`、`/maids`、`/maid/favorability`、`/maid/feed`。
    - **次元零食箱**（`desktoppet_bridge:snack_box`，[SnackBoxBlock.java](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/src/main/java/com/desktoppet/bridge/SnackBoxBlock.java)、[SnackBoxBlockEntity.java](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/src/main/java/com/desktoppet/bridge/SnackBoxBlockEntity.java)、[SnackPantryStorage.java](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/src/main/java/com/desktoppet/bridge/SnackPantryStorage.java)）：9 格容器支持漏斗输入、GUI「传送到桌面」按钮与红石信号上升沿自动转换，识别原版/Mod 食物并原子写入 `%LOCALAPPDATA%\DesktopPet\mc-snack-pantry.json`。已编译 `desktoppet-bridge-1.0.0.jar`（39,373 bytes）并部署至 `D:\PCLce\.minecraft\versions\1.20.1-Forge_47.4.20\mods\`。
  - **DesktopPet 双向联动**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)、[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)、[PetBondService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetBondService.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)、[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：
    - 在线直连桥接 Mod 实时读写，离线自动降级读取 `data\maid_backups\*.dat` 快照（离线暂停饥饿/掉血），桌宠摸头/聊天/专注/音乐/投喂收益记录至 `mc-pending-deltas.json` 并在 MC 上线时自动补发。
    - 设置页新增「Minecraft 车万女仆双向联动」绑定面板；桌宠右键顶部展示好感等级/饱食/血量与「🍱 投喂零食」子菜单；低饱食/低血量触发 30 分钟冷却轻气泡提醒；AI 对话注入 MC 女仆实时状态。
  - **验证**：Gradle `build` 成功（`desktoppet-bridge-1.0.0.jar` 已部署）；`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 608768 bytes / `FileVersion=1.18.0.0`；`backups\` 已清理至最近两份。

### v1.16.0.0 (2026-12-09) — 更大缩放上限 + 可切换高清渲染分辨率
- 2026-12-09 22:55 antigravity：放宽桌宠缩放上限并支持 1024 / 1536 / 2048 三档渲染分辨率（新功能，版本 1.15.0.3 → 1.16.0.0）。
  - **更大缩放上限**（[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)、[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)）：桌宠显示尺寸 `SizePx` 滚轮与设置滑块上限统一放宽至 `1000 px`；3D 内部镜头缩放 `UserZoom` 上限从 `2.4f` 放宽至 `4.0f`。
  - **动态高清分辨率**（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)、[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：将渲染缓冲改为动态可重建的 `1024×1024` / `1536×1536` / `2048×2048`（默认 `2048×2048`），`Project()` 焦距按 `ssW / 1024f` 等比自适应以保持画面占比一致，设置页新增「渲染分辨率」下拉框并持久化至 `RenderResolution`。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 569856 bytes / `FileVersion=1.16.0.0`；`backups\` 已清理至最近两份。

### 宣传视频物料（2026-12-09 22:47）— 不涨版本号
- antigravity：v1.15.0.3 实测确认，备份解冻；新增 `docs/launch/2026-12-09-发布物料_v1.md`（分镜 + 逐镜头录制清单）与 `2026-12-09-字幕_v1.srt`。下一步：用户录素材，由 agent 用 ffmpeg 剪辑成片。

### v1.15.0.1 ~ v1.15.0.3 (2026-12-09) — YSM 修复与同框/动作映射适配
- **2026-12-09 21:07 antigravity（v1.15.0.1）**：修复 `.bbmodel` 动画关键帧 X/Y 轴旋转与 X 轴位移手性反向导致的膝盖反折（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs#L2486-L2501) `RenderBedrockBone` 对 `bp.Rx`、`bp.Ry`、`bp.Px` 取反），并通过酒狐动态 GIF 验证。`DesktopPet.exe` 567296 bytes / `FileVersion=1.15.0.1`。
- **2026-12-09 21:13 antigravity（v1.15.0.2）**：修复多盔甲架 Litematic 场景下使用 `.bbmodel` 模型时因 `skinTex == null` 引发的 `NullReferenceException` 崩溃（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs#L870-L878) 补齐 `bedrockModel` 分流与 `DrawSkinQuad` 空纹理兜底）。`DesktopPet.exe` 567296 bytes / `FileVersion=1.15.0.2`。
- **2026-12-09 22:20 antigravity（v1.15.0.3）**：修复 YSM 模型去做客时回退为 PNG 的问题（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs) `LoadedSkin` 与 `GetOrLoadExtraSkin` 支持 `.bbmodel` 访客渲染），并完善 PNG ↔ YSM 单人动作映射（[BedrockAnimationPlayer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/BedrockAnimationPlayer.cs#L28-L82) `Music`/`SpinDance`/`DjBeat`/`Pat`/`Bow`/`Salute`/`Think` 等区分映射，多人合作动作回退 `idle`）。`DesktopPet.exe` 568320 bytes / `FileVersion=1.15.0.3`。

### v1.15.0.0 (2026-12-09) — YSM 专属动作轮盘替换 + 并行眨眼/耳动/摇尾巴
- 2026-12-09 21:03 antigravity：完成 YSM 专属动作轮盘替换、安全并行环境轨道叠加与去传统位移防穿模（新功能，版本 1.14.0.0 → 1.15.0.0）。
  - **专属动作筛选与并行轨道叠加**（[BedrockAnimationPlayer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/BedrockAnimationPlayer.cs)）：新增 `GetPlayableAnimations` 过滤 `tac:*`、`carryon:*`、`vehicle$`、`gui` 等模组/内部轨道并按优先级排序；新增 `SampleWithAmbientParallels` 自动叠加含 `ear`/`tail`/`hair`/`eyelid`/`eyebrow`/`eyedot`/`foxeye` 且不含整体/特效骨骼的 `pre_parallel`/`parallel` 轨道（实现眨眼、耳动、摇尾巴叠加）。
  - **YSM 专属轮盘与防穿模**（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：`RenderBedrockModel` 优先使用 `BedrockAnimationOverride` 并移除传统 `BodyY` 垂直位移干扰；加载 `.bbmodel` 时右键「🎭 动作轮盘」自动替换为模型自带专属动作列表（顶部保留「自动」）。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 567296 bytes / `FileVersion=1.15.0.0`；`backups\` 已清理至最近两份。

### v1.14.0.0 (2026-12-09) — `.bbmodel` 导入放行与内嵌多贴图切换（阶段 3）
- 2026-12-09 20:49 antigravity：完成 `.bbmodel` 设置页导入放行与右键内嵌多贴图一键切换（新功能，版本 1.13.0.0 → 1.14.0.0）。
  - **配置与路径放行**（[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)）：`IsValidMinecraftSkinPath` 放行 `.bbmodel` 文件；`DesktopPetConfig` 与 `PetProfile` 新增 `BedrockTextureIndex` 持久化字段。
  - **导入与贴图切换 UI**（[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)、[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)）：设置页导入皮肤对话框支持选择 `.png` 或 `.bbmodel`；当模型包含多套内嵌贴图时，桌宠右键菜单自动显示「🎨 切换模型贴图」子菜单并持久化当前选择（例如酒狐红白 `skin.png` / 蓝白 `winefox_blue.png`）。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 562688 bytes / `FileVersion=1.14.0.0`；`backups\` 已清理至最近两份。

### v1.13.0.0 (2026-12-09) — YSM / Blockbench `.bbmodel` 骨骼树与关键帧动画引擎
- 2026-12-09 20:43 antigravity：完成 `.bbmodel` 原生模型加载、骨骼树 FK 渲染与关键帧动画播放（阶段 1 + 阶段 2，版本 1.12.0.0 → 1.13.0.0）。
  - **`.bbmodel` 解析器**（[BedrockModelLoader.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/BedrockModelLoader.cs)）：解析 `resolution`、内嵌 Base64 贴图、490+ 方块元素的 `from`/`to`/`origin`/`rotation`/`inflate` 与逐面 UV、`outliner` 嵌套骨骼树及 `animations` 关键帧轨道。
  - **关键帧与 Molang 播放器**（[BedrockAnimationPlayer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/BedrockAnimationPlayer.cs)）：支持线性插值、`loop`/`hold`/`once` 与轻量 Molang（`query.anim_time`、`math.sin`/`cos` 角度制及四则运算），并自动映射至 `Idle` / `Walk` / `SitSwing` / `Sleep` / `Wave` / `Music` 等现有动作池。
  - **骨骼树 FK 渲染接入**（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)）：`LoadSkin` 自动识别 `.bbmodel`，在 `RenderBedrockModel` 中按父子骨骼递归变换并复用透视投影与光影管线，头部骨骼叠加鼠标视线追踪。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 560640 bytes / `FileVersion=1.13.0.0`；已用 `d:\Edge_Download\大正女仆酒狐.bbmodel` 渲染 `Idle`/`SitSwing`/`Music` 动态 GIF 验证。

### v1.12.0.0 (2026-12-09) — 轻陪伴养成 v2：陪伴收益接入 + 亲密度动作池解锁
- 2026-12-09 20:24 antigravity：完成「路线 A：桌面生态挂件为主 + 轻陪伴养成为辅」升级并定版发布（新功能，版本 1.11.0.0 → 1.12.0.0）。
  - **陪伴收益与防刷边界**（[PetBondService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetBondService.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)）：界面仍仅展示「相处 N 天 · 档位」，不暴露亲密度数值，暂不加破冰系数；摸头增加 30 秒收益冷却；聊天成功接入 `RecordChat`；番茄钟仅在成功完成（`TotalCompleted` 递增）时单次奖励（`FocusWeight=8.0`）；音乐陪伴仅在播放中、窗口可见且非休眠跳变（`elapsed <= 2min`）时按分钟累计，每 10 分钟奖励一次（`MusicWeight=2.0`），每日上限 6 次。
  - **动作池解锁与不抢操作缓播**（[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：`TryIdleAct()` 按档位解锁动作——熟悉（`≥30`）解锁 `Wave` 与 `SitSwing`，亲近（`≥70`）仅在距上次交互 `≥10 分钟` 时以 15% 低概率触发 `Sleep`；跨档升级提示与番茄钟完成庆祝通过 `TryFlushPendingFeedback()` 缓播，若正在拖拽、交互、专注、安静时段或不可见则延后至空闲时补播。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 546304 bytes / `FileVersion=1.12.0.0`；`backups\` 已清理至最近 2 份。待用户实机按上述节奏与边界测试。

### v1.11.0.0 (2026-12-08) — 桌面 MC 微缩生态箱：昼夜双光源 + 原版 JSON 模型解析 + 大建筑适配
- 2026-12-08 16:18 antigravity：完成桌面 MC 微缩生态箱系列升级并定版发布（新功能，版本 1.10.0.0 → 1.11.0.0）。
  - **昼夜双光源与热重载**（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)、[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)）：按屋顶遮挡区分室内/室外、3D BFS 不穿墙体素暖光扩散、Voxel AO 角落阴影；支持 `%LOCALAPPDATA%\DesktopPet\lighting-tune.json` 1 秒热重载及右键「🌤 生态光影」（跟随时间/白天/黄昏/夜晚）。
  - **原版 `blockstates` + `models/block` JSON 解析器**（[MinecraftBlockModelLoader.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftBlockModelLoader.cs)）：支持 `variants`/`multipart`、`parent` 继承与旋转，1×1×1 旋转方块（如熔炉）正确识别为完整立方体。
  - **大建筑自适应与分流律动**（[LitematicParser.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/LitematicParser.cs)、[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)、[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)）：移除 6×6×6 尺寸拦截，按包围盒中心与半径自动适配相机，修复大建筑单人盔甲架旋转偏移；最大边长 `> 6` 的大建筑保持底座静止，小舞台（`≤ 6`）保留音乐弹跳。
  - **透视剔除与方块/流体/火焰完善**（[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)、[MinecraftBlockGeometry.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftBlockGeometry.cs)）：改用透视视线点积背面剔除；新增 `fire_0`/`soul_fire_0` 16fps 动态火焰帧动画、水/岩浆邻接剔除、熔炉/高炉/烟熏炉朝向正面与 `lit` 切换、蜡烛 UV 裁剪与 `lit` 贴图（蜡烛/炉子不做 BFS 光源）、石英/半砖/楼梯/栅栏变体及箱子回退。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 542208 bytes / `FileVersion=1.11.0.0`；用户实机验证单人木屋及多人樱花石英露台效果通过。

### v1.10.0.0 (2026-12-08) — AI 持久化记忆 + 关系心情注入
- 2026-12-08 12:39 antigravity：新增桌宠 AI 跨重启记忆与关系感知（新功能，版本 1.9.0.6 → 1.10.0.0）。
  - **持久化短期对话 + 锐评隔离**（[DesktopPetAiService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetAiService.cs)）：对话历史按 `petId` 持久化到 `%LOCALAPPDATA%\DesktopPet\ai-memory.json`，短期窗口扩至 10 轮（20 条）；歌曲锐评只读取记忆、不再把长系统提示词塞入历史，避免挤掉正常聊天上下文；`ClearHistory` 同步清空持久化文件。
  - **后台长期记忆提炼**（[DesktopPetAiService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetAiService.cs)）：每累计 4 轮新对话异步调用模型将近期对话合并提炼进 `summary`（≤300 字），下次对话自动注入 `[长期记忆]`，不阻塞前台回复。
  - **亲密度与心情注入**（[PetBondService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/PetBondService.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)）：新增 `DescribeForAi(petId)`，把相处天数、关系档位（陌生/熟悉/亲近）、心情及对应语气提示注入 `[关系与心情]`。
  - **验证**：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 520704 bytes / `FileVersion=1.10.0.0`；AI 实机对话与后台摘要生成待用户实机体验。

### 工程基建与发布准备（2026-12-06 20:40）— 不涨版本号
> 用户决定「全停新功能」，转入优化 / 打包 / 拍视频收尾。本轮**未改业务代码、未改版本号、未动 backups 清理**。

- **git 基线**：`git init` + 首次提交 `c33ef96`（1170 文件，3.5 MB）。此前项目无版本控制，任何一次错误的覆盖都不可恢复，这是收尾阶段必须补的第一件事。`.gitignore` 排除 `bin/ obj/ logs/ backups/ *.zip __srctest/`。
- **发布包**：`DesktopPet_v1.9.0.5.zip`（1,343,146 字节 / 1131 条目）= exe + config + 4 个依赖 dll + System.ValueTuple.dll + README + app.ico + `assets\`。用系统 `tar.exe -a` 打包（`Compress-Archive` 会独占读文件，用户开着程序时必失败）。`tar -t` 完整性通过。
- **备份**：补 `DesktopPet_v1.9.0.5_20261206_2040.exe`（514048 字节，与根目录正式版一致）。
- **文档修正**：README 热键说明补「被占用时自动退让到 Ctrl+Alt+H/D，以托盘提示为准」。依据是日志 22 条 `[WARN] [热键] Ctrl+Alt+P 注册失败`——原文案会让新用户按 P 无反应。
- **新增** `docs/launch/2026-12-06-发布物料.md`：定位三选一、75 秒分镜表、录制避坑（桌面清空个人文件、音乐版权）、标题/简介/标签、发布前检查清单。
- **代办**：① 用户确认后可清理 backups 至两份；② README 之外的首次体验问题（AI Key 缺省、SMTC `总长=0`）尚未处理，等用户定优先级。

### v1.9.0.0 (2026-12-06) — 场景一键开关 + 多开走近合并同框 + 入场动画
- 2026-12-06 17:31 antigravity：补充做客同框两条边界保护——有伙伴做客中禁止关闭场景，且按宿主 `.litematic` 盔甲架数量限制最大访客数（`ArmorStands.Count - 1`），满员时右键灰显「已满」、拖近弹提示不合并（版本 1.9.0.4 → 1.9.0.5）。改动 [DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)、[DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 514048 bytes / FileVersion=1.9.0.5。
- 2026-12-06 17:26 antigravity：记录宿主做客前的 `McSceneEnabled` 状态，分开玩到只剩最后一人时自动恢复该状态（版本 1.9.0.3 → 1.9.0.4）。改动 [DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs) 与 [DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 513024 bytes / FileVersion=1.9.0.4。
- 2026-12-06 17:21 antigravity：修复合并同框后右键「收起/展开场景」无效及旧静态槽位覆盖访客的问题，并将设置页「同框角色槽位」UI 归档隐藏留作后续 DLC（版本 1.9.0.2 → 1.9.0.3）。改动 [DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)、[DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 512512 bytes / FileVersion=1.9.0.3。
- 2026-12-06 17:07 antigravity：设置页同框角色槽位列表新增「清空」按钮并同步空位文案为「空气（不显示）」（版本 1.9.0.1 → 1.9.0.2）。改动 [DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs#L780-L920) 与 [DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 512512 bytes / FileVersion=1.9.0.2。
- 2026-12-06 17:03 antigravity：将 Litematic 场景未配置的多余同框槽位默认改为空气，并把 `guest:*` 合体访客按顺序填入空位（版本 1.9.0.0 → 1.9.0.1）。改动 [MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs#L478-L518) 与 [DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 512000 bytes / FileVersion=1.9.0.1。
- **场景一键开关**：[DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs) 右键菜单顶层新增「展开/收起场景」，经 `ToggleSceneRequested` → `TogglePetScene()` 切换当前桌宠 `McSceneEnabled`（同步首只全局开关）。
- **多开靠近合并同框**：
  - 两种触发：拖拽桌宠松手且中心距 `< 150px`（`DragFinished` → `HandlePetDragFinished`），或右键「🚶 去找 TA 玩」（`VisitPetRequested` → `StartMergeSequence`）。
  - 过场与合体：`WalkToAndFadeOut()` 播 `Walk` 走近目标 → 轻弹跳淡出隐藏；[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs) 运行时记录 `mergedGuests`（不写盘，重启自动恢复独立），`BuildWindowConfig()` 将访客动态注入宿主 `MultiPetSlots` 并自动展开宿主场景，宿主弹跳气泡「欢迎来做客~」。
  - 分开还原：宿主右键「👋 分开玩」→ `SplitGuest()` 移出访客槽位，访客在宿主旁 `Show()` 并播入场动画。
- **启动入场动画**：`PlayEntranceAnimation()` 在 `OnLoaded`（及分开还原）时执行 0.55s 淡入 + 上浮 18 DIP 落位 + 果冻回弹，非安静/专注时段依 `PatIntensity` 播 `Wave` 或 `Curious` 并弹轻气泡。
- 2026-12-06 16:57 antigravity：完成 `v1.9.0.0` 新功能并发布。改动 [DesktopPetWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml.cs)、[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)、[DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 511488 bytes / FileVersion=1.9.0.0；待用户实机测试。

### v1.8.2.0 (2026-12-06) — 它开始自己找事做
- 2026-12-06 16:39 antigravity：修复 `Stretch` / `Think` / `Curious` 自主动作穿模（bugfix，版本 1.8.2.0 → 1.8.2.1，备份冻结未动）。根因：`DrawSkinBox` 旋转顺序为 `RotY*RotX*RotZ`，右臂 `rz > 0` / 左臂 `rz < 0` 会向内插进躯干与头部，且 `bodyRoll != 0` 时头/臂 pivot 未联动导致肩颈错位。改动仅 [MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs) 与 [DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)：`Stretch` 双臂 Z 轴符号反转为外展并移除 `tgtBodyRoll`、`Think` 右臂改微外展 `-0.08f` 并收温和、`Curious` 移除 `tgtBodyRoll` 并减小歪头与前抬角度。验证：`build.ps1` 编译 0 警告 0 错误，根目录 `DesktopPet.exe` 503296 bytes / FileVersion=1.8.2.1，待用户实机观感确认。
- **依据**：读了 Desktop Goose v0.31 的实现。`config.ini` 暴露了它的真实机制——`MinWanderingTimeSeconds=20` / `MaxWanderingTimeSeconds=40` / `FirstWanderTimeSeconds=20` / `AttackRandomly=False`（最烦的行为出厂关）；`ModMain.cs` 与 `GooseModdingAPI.dll` 的函数表（`ChooseRandomTask` / `SetTaskToRoaming` / `IsGooseAtTarget` / `ParametersTable`）说明它是**任务驱动**，不是随机播动画。结论：值得抄的是「有目标的主动 + 明确的冷却 + 最烦的默认关」，不是「捣乱」。
- **新增 `TryIdleAct()`**：窗口每帧检查一次真实时钟，到点随机挑一个动作——`Curious` 东张西望 3 秒 / `Think` 发呆 4 秒 / `Stretch` 伸懒腰 4 秒；30% / 25% 概率配一句气泡。
- **节奏**：首次 45 秒，之后每次间隔 **45–120 秒**随机（比 Goose 的 20–40 秒更疏，因为陪伴类软件不该每半分钟动一次）。用 `DateTime.UtcNow` 而非 `animPhase`——后者是 `+= 0.033` 的累加值，在 17 fps 下会比真实时间慢约一半。
- **不打扰的判定**：番茄钟专注中 / 作息为安静时段 / 正在放歌 / 正在拖动 / AI 说话中 / 窗口不可见，一律跳过（错过就等下一轮，不补做）。
- **复用现有接口**：只调 `PlayLifePose()` 与 `ShowLifeBubble()`，**零渲染改动、零新增姿态**。这两个方法本身已内含音乐与专注保护，形成双层过滤。
- **发布**：1.8.1.1 → 1.8.2.0，build 0 警告 0 错误，exe 492 KB / 16:29:35。
- **下一步（用户已确认方向）**：按亲密度加门槛——熟悉（≥30）才挥手（`Wave`）与坐下晃腿（`SitSwing`），亲近（≥70）才打盹（`Sleep`）。这一步才真正补上「熟悉之后有新东西」。

- 2026-12-06 16:29 workbuddy：实现「自己找事做」第一版（新功能，版本 1.8.1.1 → 1.8.2.0）。依据 Desktop Goose v0.31 的三条机制（明确冷却、任务有目标、最烦的默认关），只抄调度不抄捣乱。改动仅 `DesktopPetWindow.xaml.cs` 单文件：新增 `nextIdleActUtc` 字段（`DateTime.UtcNow`，非 `animPhase`）、`TryIdleAct()` 方法、`OnLoaded` 设首次 45 秒、`OnAnimationTick` 在 `hiddenByFullscreen` 早退之后调用。动作只用现成 `Curious` / `Think` / `Stretch` + `PlayLifePose()` / `ShowLifeBubble()`，**零渲染改动、零新增姿态、零配置字段**。过滤：专注中 / 作息安静 / 放歌 / 拖动 / AI 说话 / 不可见 一律跳过，错过不补做。验证：`dotnet build -c Release -p:Platform=x64` 0 警告 0 错误；`build.ps1` 发布，根目录 exe 492 KB / 16:29:35，四处版本 1.8.2.0。**未验证**：45–120 秒的节奏手感和「自主动作是否可感知」只能实机看，本机无法替代；音乐/专注过滤只做了代码路径确认，未在放歌与番茄钟同时运行下实测。

### v1.8.1.1 (2026-12-06) — 陌生期不该是冷淡期
- **背景**：用户提出「陌生状态会不会造成流失」。判断：流失的根源不是「有关系成长」，而是**「陌生被做成了冷漠」**——用户摸一下，宠物没反应或像 bug，他立刻关掉，根本等不到第 3 天熟悉。
- **姿态改判**：陌生阶段不再用 `McPetPose.Pat`（被摸、低头享受），改用 **`McPetPose.Curious`**（歪头 + 双手微抬 + 缓慢左右摆，`MinecraftSkinRenderer.cs:823`）。同样的成本，观感从「它躲了一下」变成「它在打量你」。新增 `patPose` 字段，姿态仲裁第 526 行改为按亲密度取值。
- **时长**：`1.1 + intensity × 1.7` → **`1.4 + intensity × 1.4`**。陌生时 1.1 秒太短，容易让人以为没触发；现在陌生 1.4 秒、亲近 2.8 秒。
- **台词改语气**：陌生档从「你、你是谁来着…」（像失忆式拒绝）改为「你好呀…你是？」「（有点好奇地打量你）」——**疑问是好奇，不是不认识你**。
- **初次见面主动开口**：`OnLoaded` 后延迟 4 秒，若从未互动过（`PatCount==0 && ChatCount==0 && !Greeted`）弹一次「你好呀，我是刚搬来的…（摸摸头试试？）」。`Greeted` 落盘，只弹一次。这是防陌生期流失最直接的一招——让它先说话，而不是等用户来摸。
- **发布**：1.8.1.0 → 1.8.1.1，build 0 警告 0 错误，exe 491 KB / 16:19:35。
- **另一半风险（未解决，需记住）**：陌生期的问题可以用姿态和台词遮盖，但「熟悉之后没有新东西」盖不住。若 30→70 之间只有台词变化、没有主动行为变化，用户会在第 10 天觉得被骗。**主动行为（看你、往你那边挪）必须在后续 2–3 版内跟上，否则这条成长线是空头支票。**

### v1.8.1.0 (2026-12-06) — 关系状态最小版
- **范围**：只做「单只桌宠」的第一步——亲密度 + 心情，**只接摸头一处**，不改渲染、不改姿态系统、不做面板。
- **新文件 `PetBondService.cs`**：状态存 `%LOCALAPPDATA%\DesktopPet\pet-bond.json`，按 `petId` 分块。**不复用 `pet-life.json`**——那个文件在 `Date != today` 时整体作废（当日气泡配额逻辑），亲密度塞进去等于每天清零。
- **只存两个值**：`bond`（0–100，边际递减）、`mood`（0–1，向 0.5 衰减，时间常数 4 小时）。精力 / 无聊 / 专注**不存**，由作息与番茄钟现算。
- **曲线实测**（脚本模拟，非实机）：单次摸头权重 2.4，`bond += 2.4 × (1 − bond/100)`。**熟悉（30）≈3 天、亲近（70）≈10 天、85 ≈16 天、95 ≈25 天**（按每天 5 次摸头计）。对话权重 6.0，一次对话约等于两次半摸头。
- **表现**：`PatIntensity = bond×0.75 + mood×0.25` 映射到摸头时长 `1.1 + intensity×1.7` 秒与台词分档——陌生阶段短促冷淡（「唔…」「你、你是谁来着…」），亲近阶段停留更久（「再摸一会儿也可以哦」）。零渲染改动。
- **刷新节奏**：`bondTimer` 1 分钟一次做心情回落，`DispatcherPriority.Background`，**不进渲染循环**。
- **设置页**：一行只读「相处 N 天 · 熟悉」+「让它记得你」开关 +「重置当前桌宠关系」。开关关掉 → `PatIntensity` 恒返回 0.5、`Record` 不再累加，行为回到无状态。
- **发布**：1.8.0.1 → 1.8.1.0，build 0 警告 0 错误，根目录 exe 490 KB / 16:16:04。
- **未验证**：曲线是脚本模拟，**未在实机跑满 3 天**；「陌生阶段短促冷淡」的观感需要用户实摸确认。验证高亲密度表现的方法：临时把 `pet-bond.json` 里的 `bond` 改成 80 再重启。

### v1.8.0.1 (2026-12-06) — 砍掉三级回退，自启动只写注册表
- **起因**：用户指出「三级回退太离谱」。核查后认同：VPet 同样有开机启动开关（`Setting.StartUPBoot`，键名 `startboot`），落到系统层面就是注册表一条，没有回退链。三级回退（Run → .lnk → .vbs + 50 行 COM 反射）是我在本机测不通时用「堆兜底」掩盖不确定性，属过度设计。
- **改动**：`AutoStartService.cs` 从 ~180 行砍到 ~85 行，只保留 HKCU Run 键的 `Enable/Disable/IsEnabled`；删除启动文件夹快捷方式与 VBS 分支。
- **失败行为**：写入失败只记 WARN 并返回错误，设置页把开关**自动弹回未勾选**，让用户当场看见「没生效」，而不是悄悄换一套机制。
- **发布**：1.8.0.0 → 1.8.0.1，build 0 警告 0 错误，根目录 exe 484 KB / 16:03:27。
- **已验证（用户 16:09 实测）**：手动双击后勾选「开机自动启动」，开关保持勾选、未弹回，日志写入成功——**HKCU Run 键在本机真实可写**，此前失败纯属 Agent 沙箱降权所致。自启动功能确认可用。

### v1.8.0.0 (2026-12-06) — 开机自启动 + 新增桌宠默认不带场景
> **注**：本版的三级回退（Run → .lnk → .vbs）已在 v1.8.0.1 中移除，视为过度设计。以下原始记录保留以便追溯。
- **性能基线实测**（见 `docs/specs/perf-baseline.md`）：6 只桌宠 141.7% 单核 / 322 MB，内存不随只数暴涨；**帧率被环境锁在 17 fps 且与负载无关**（主显示适配器为 MuMu Virtual Display，VRAM 0，WPF 走软件合成）；降分辨率到 680 仅省 13% CPU，**像素填充不是瓶颈**；隐藏后 CPU 降 92.5%（153.8%→11.5%），验证 v1.7.2.0 的停渲染修复有效。
- **开机自启动**：新增 `AutoStartService.cs` + 配置字段 `AutoStart`（默认 **false**，不替用户决定）+ 设置页「行为」组开关。
  - 写入方式三级回退：**HKCU Run 键 → 启动文件夹 `DesktopPet.lnk`（COM 反射）→ 启动文件夹 `DesktopPet.vbs`（无窗口）**。企业/校园电脑与部分安全软件会把 Run 键锁成只读，回退链路为这类环境准备。
  - `--autostart` 启动延迟 **10 秒**才创建窗口（避开开机争抢磁盘/CPU），并设 `ShowActivated = false` 不抢焦点；此模式下 `Enabled=false` 也不弹设置窗。
  - **退出语义**：托盘「退出」= 移除 Run 项 / 删除启动文件夹残留，本次开机不再拉起；`AutoStart` 偏好保留，下次手动启动时启动流程会重新写回，不会变成「退出后再也起不来」。
  - 每次启动按 `config.AutoStart` 校正一次注册表路径（用户搬动安装目录后自动修好）。
- **新增桌宠默认不带场景**：`SpawnNewPet` 的 `McSceneEnabled` 由「继承上一只」改为 `false`。这是「场景默认只跟一只」的落地方式——能力未削减，用户仍可在设置页对任意一只手动开启。
- **已验证**：`--autostart` 延迟 10 秒生效（15:57:29 启动 → 15:57:39 创建窗口）；build 0 警告 0 错误。
- **未验证项（如实记录）**：注册表 / 启动文件夹的实际写入在本机 Agent 环境被安全策略拦截（`Run` 键 ACL 含 `NT AUTHORITY\RESTRICTED: ReadKey`，COM 与启动文件夹写入同样被拦），**三级回退只在编译与逻辑层面确认，未取得写入成功的实证**。需用户手动双击 exe 并在设置页勾选后，看日志 `[自启动]` 那一行判定走的是哪一级。
- **发布**：1.7.2.2 → 1.8.0.0，根目录 exe 485 KB / 15:58:02。

### v1.7.2.2 (2026-12-06) — 关掉自动隐藏时同步停掉全屏轮询
- **背景**：用户只有单屏，认为不需要「全屏自动隐藏」，希望它是可开关的——该开关**本来就有**（设置页「全屏应用/游戏时自动隐藏」，`HideOnFullscreen`，默认 true），无需新增 UI。
- **改动**：新增 `SyncPresenceTimer()`，`ApplyConfig` 与 `OnLoaded` 都走它。`HideOnFullscreen=false` 时连 `presenceTimer` 一起 `Stop()`，不再每 900ms 调一次 `GetForegroundWindow`；重新打开时恢复轮询，并顺手把此前被全屏隐藏的窗口放回（`hiddenByUser` 为真时不动）。
- **未验证项（如实记录）**：`v1.7.2.0` 的「按显示器判定全屏」只有单屏环境，**无法实机验证副屏/负坐标屏分支**；代码路径已审，但不算已验证。等有第二块屏再补测。
- **发布**：1.7.2.1 → 1.7.2.2，build 0 警告 0 错误，根目录 exe 480 KB / 13:43:05。


### v1.7.2.1 (2026-12-06) — 热键被占用时自动退让
- **实测反馈**：用户报「全局热键未生效」，查 `logs\desktop-pet-20261206.log:21` 为 `[WARN] [热键] Ctrl+Alt+P 注册失败（可能已被其他程序占用）`——机制本身正常，是组合键被系统里其他程序占走了。
- **改为候选列表**：`Ctrl+Alt+P → Ctrl+Alt+H → Ctrl+Alt+D → Ctrl+Alt+Shift+P`，逐个尝试，首个成功即生效，其余失败写 WARN 说明被占用；全部失败才判定热键不可用（托盘菜单仍可隐藏）。
- **加 `MOD_NOREPEAT`**（0x4000），避免按住不放重复触发。
- **可见性**：托盘图标提示文本追加实际生效的组合（`音乐桌宠与番茄钟（Ctrl+Alt+H 隐藏/恢复）`），日志也记录一行「全局热键已注册：X」；热键触发时气泡回执带实际组合。
- **发布**：1.7.2.0 → 1.7.2.1，build 0 警告 0 错误，根目录 exe 480 KB / 13:32:02。
- **实测确认**：本机 `Ctrl+Alt+P` 被占用、退让到 `Ctrl+Alt+H` 后热键生效（用户 13:33 确认）。此后启动日志里每次都会有一条「Ctrl+Alt+P 注册失败」的 WARN，属正常退让，不是故障。


### v1.7.2.0 (2026-12-06) — 不碍事三件套（依据真实用户吐槽）
- **隐藏即停渲染**：`DesktopPetWindow` 订阅 `IsVisibleChanged`，不可见（托盘/热键/全屏）时 `animTimer.Stop()`，恢复可见立即 `Start()`。此前定时器常驻 33ms，窗口 `Visibility.Hidden` 后仍全速渲染——正是 VPet #451「挂后台把前台游戏挤崩」和「浪费电脑性能」那类反馈。
- **全屏检测按显示器判定**：原判据 `PrimaryScreenWidth/Height` + `rc.Left<=2 && rc.Top<=2` 只认主屏原点，副屏全屏不会隐藏（对应 Desktop Mate 那条多屏 + 任务栏差评）。改用 `MonitorFromWindow` + `GetMonitorInfo`，判断前台窗口是否铺满**它所在那台显示器**的 `rcMonitor`，保留主屏回退。
- **检测与渲染解耦**：新增 `presenceTimer`（900ms）专管全屏轮询，从 `OnAnimationTick` 移出——否则「隐藏即停渲染」会让全屏状态再也检测不到，桌宠永远回不来。
- **全局热键 Ctrl+Alt+P**：`DesktopPetController` 用 HWND_MESSAGE 消息专用窗口注册 `RegisterHotKey`，不依赖任何桌宠窗口（全部隐藏时仍有效）；注册失败只写 WARN 不阻断启动。托盘消息回执「已隐藏/已恢复全部桌宠」。
- **状态互斥**：新增 `hiddenByUser` 标记 + `SetHiddenByUser()`。`CheckFullscreenHide` 在用户主动隐藏时直接返回（否则全屏结束会把热键隐藏的桌宠弹回来）；`SyncActiveWindow` 不再对主动隐藏的窗口强制 `Show()`；`SetPetEnabled(true)` 时清除该标记。
- **发布**：1.7.1.1 → 1.7.2.0（新功能涨次版本号），build 0 警告 0 错误，根目录 exe 480 KB / 12:50:03。
- **待实测**（需实机，无法静态验证）：① 隐藏后任务管理器 CPU 是否归零、恢复是否无跳帧；② 副屏全屏是否隐藏、退出是否恢复；③ Ctrl+Alt+P 在普通窗口/全屏游戏下是否都生效；④ 热键隐藏后进出全屏，桌宠不应被自动弹出。


### v1.7.1.1 (2026-12-06) — 回滚 1.7.1.0 的场景独立缩放
- **撤回原因**：用户实测「不行」。设计判断失误——把缩放锚点放在「角色脚下地面」并只压缩场景层，导致场景朝脚底收缩、角色不变，观感是「巨人站在缩小地砖上」，比原版更怪。且用户指出**整体等比缩放本来就由滚轮 `UserZoom` 提供**，这一层是重复能力。
- **回滚范围**（逐处撤销，`grep SceneScreenScale|SceneScaleSlider|sceneLayerActive` 已确认为空）：`MinecraftSkinRenderer`（属性/字段/每帧 anchor/`Project()` 分支全删）、`DesktopPetConfig`（字段、`Normalize()` 夹紧、Save/Load 键）、`DesktopPetWindow`（传值）、`DesktopPetView.xaml(.cs)`（滑杆与 `OnSceneScaleChanged`）、`README.md`。
- **发布**：1.7.1.0 → 1.7.1.1（回滚按补丁号递增，版本号不回退），build 0 警告 0 错误，根目录 exe 476 KB / 12:39:58；二进制内已无「场景占屏」文案与相关字段。
- **归档**：`backups\DesktopPet_v1.7.1.0_20261206_1232_scene-scale-archive.exe` 保留该次尝试，供以后重新评估。
- **结论（写给以后）**：投影缩放这条线不该按「场景层单独缩放」做。若要解决大投影占屏，只有两条可行方向——① 按 litematic 包围盒自动取景（整体等比，靠 `UserZoom`/窗口尺寸配合）；② 场景折叠/紧凑模式（`McSceneEnabled` 已有开关可复用）。**不要再做分层缩放。**

### v1.7.1.0 (2026-12-06) — 场景占屏独立缩放【已撤回，见 v1.7.1.1】
- **渲染层**：`MinecraftSkinRenderer` 新增 `SceneScreenScale`（0.5–1.2）。场景层单独做二维缩放，锚点取「角色脚下地面」（世界原点投影），角色与多盔甲架保持原尺寸——解决「大投影必须拉大窗口才放得下、拉大后又占满屏幕」的结构问题。实现为 `Project()` 内 `sceneLayerActive` 分支 + 每帧只算一次 anchor，不改相机常数。
- **配置**：`DesktopPetConfig.McSceneScreenScale`（默认 `1.0`）；`Normalize()` 夹紧 0.5–1.2 并处理 NaN/Infinity；Save/Load 新键 `McSceneScreenScale`，旧配置缺键自动回退 1.0（已核对现有 `desktop-pet.json` 确无此键，向后兼容）。
- **窗口/UI**：`DesktopPetWindow.ApplyConfig` 把值传给渲染器（滑杆实时生效）；设置页场景行新增「场景占屏：」滑杆 + 百分比，`OnSceneScaleChanged` 走 `CommitConfig`，`SyncFromConfig` 回填。
- **发布**：1.7.0.1 → 1.7.1.0（新功能，涨次版本号），build 0 警告 0 错误，根目录 exe 478 KB / 12:32:23。
- **已知取舍**：场景压缩后角色相对显大（解耦的必然结果，靠滑杆找平衡）；场景层用 `camCenter`、角色层用 `camCenter - worldOffset`，两套取景中心仍未统一，偏轴 litematic 可能轻微错位，留待后续统一。


### v1.7.0.1 (2026-12-05) — 文案清理与配置健壮性修复
- **设置页文案**：`DesktopPetView.xaml` 产品介绍去掉已删除的 Live2D / VPet 差分宣传，改为「以 Minecraft 3D 角色为核心：支持自定义皮肤、Litematic 投影场景、同框多角色、音乐律动与专注番茄钟」。
- **程序元数据**：`DesktopPet.csproj` 的 `Product` / `Description` / `Copyright` 三处 UTF-8 乱码修复（URL 编码被按 Latin-1 解码所致），文件属性正常显示中文产品名与版权。
- **多桌宠槽位清洗**：`DesktopPetConfig.cs` 新增 `NormalizeMultiPetSlots()`，配置级槽位与 `PetProfile.MultiPetSlots` 共用（剔除空槽位/空 SlotKey、按 SlotKey 去重、`SanitizeMinecraftSkinPath` 清洗、`PoseOverride` 兜底 `follow`）；`Save()` 与启动加载都会 `Normalize()`，写入即生效。
- **构建修复**：`DesktopPet.csproj` 排除 `__srctest\**`（Compile / Page / ApplicationDefinition / EmbeddedResource / None），此前 SDK 默认通配符把源码包自检副本一并编入，根目录构建报 738 个 CS0579/CS0111。
- **文档**：`README.md` 音频律动与曲目感知改为实际支持的多播放器范围、文件表去掉「网易云进程」表述、新增「内置 Minecraft 资源（不在源码包内）」小节；`DesktopPetAudioMeter.cs` 类注释同步。
- **发布**：1.7.0.0 → 1.7.0.1（补丁号，四处版本同步），build 0 警告 0 错误，根目录 exe 已覆盖（476 KB）；备份按修复期约定冻结，未新增/清理。待用户实测设置页文案、文件属性与多桌宠槽位。

- 2026-12-05 22:50 workbuddy：发布 1.7.0.1（文案/元数据/配置/构建修复）。`build.ps1` 编译 0 警告 0 错误并覆盖根目录 exe；核对 FileVersion=1.7.0.1、ProductName=音乐桌宠与番茄钟、说明与版权中文正确、根目录仅一个 `DesktopPet.exe`（476 KB，22:50:22）；`backups\` 保持 v1.5.1.0 / v1.6.0.0 两份未动；原运行中的桌宠（pid 49900）已被 build 关闭，需用户手动重开。**待办**：源码包 `DesktopPet_Source_v1.7.0.0.zip` 与发布包 `DesktopPet_v1.7.0.0.zip` 尚未按 1.7.0.1 重新打包。


- 2026-12-05 22:47 workbuddy：多桌宠嵌套槽位皮肤路径清洗 + README 资源说明（配置健壮性修复，版本未动 1.7.0.0）。`DesktopPetConfig.cs` 新增 `NormalizeMultiPetSlots()`（剔除空槽位与空 SlotKey、按 SlotKey 去重、`SanitizeMinecraftSkinPath` 清洗皮肤路径、`PoseOverride` 兜底 `follow`），配置级槽位原内联去重块改为调用它，`PetProfile.MultiPetSlots` 由裸 `Clone()` 改为走同一函数——旧版本残留在嵌套槽位的普通图片/差分层路径不再被原样保留（此前渲染端有 `File.Exists` 兜底不致崩溃，但会当皮肤贴图用导致错误 UV）。验证：`dotnet build -c Release -p:Platform=x64` 0 警告 0 错误；`Save()` 与启动加载均调用 `Normalize()`，写入即生效；读取现有 `desktop-pet.json` 核对，4 个槽位（SlotKey 1/2/3/4）皮肤均指向仍存在的 `D:\Edge_Download\*.png`，本次清洗不会误删。`README.md` 新增「6. 内置 Minecraft 资源（不在源码包内）」小节（assets 只在发布包、build.ps1 不复制），并修正文件表里 `DesktopPetAudioMeter.cs` 的「网易云进程」表述。根目录正式 exe 与 `backups\` 仍未动。

- 2026-12-05 22:38 workbuddy：修复根目录构建被 `__srctest\` 阻断（构建配置修复，不改业务逻辑，版本未动 1.7.0.0）。`DesktopPet.csproj` 新增 ItemGroup，对 `__srctest\**` 执行 `Compile` / `Page` / `ApplicationDefinition` / `EmbeddedResource` / `None` 五项排除——保留源码包自检副本的同时让主工程正常编译（此前 SDK 默认通配符把副本一并编入，报 738 个 CS0579/CS0111 重复定义）。验证：`dotnet build -c Release -p:Platform=x64` 与 `-t:Rebuild` 均 0 警告 0 错误；产物 `bin\x64\Release\DesktopPet.exe`（477 KB）版本资源 ProductName=音乐桌宠与番茄钟、说明与版权中文正常、FileVersion 仍 1.7.0.0；`obj\x64\Release\__srctest` 已空，确认副本未参与编译。根目录正式 `DesktopPet.exe` 与 `backups\` 仍未动，待版本递增后统一发布。

- 2026-12-05 22:12 workbuddy：P0 文案清理（纯文档/元数据修复，不改功能，版本未动 1.7.0.0）。改动 `DesktopPetView.xaml` 设置页产品介绍——去掉已删除的 Live2D / VPet 差分宣传，改为「以 Minecraft 3D 角色为核心：支持自定义皮肤、Litematic 投影场景、同框多角色、音乐律动与专注番茄钟」；`DesktopPet.csproj` 修复 `Product` / `Description` / `Copyright` 三处 UTF-8 乱码（URL 编码被按 Latin-1 解码所致），现正确显示「音乐桌宠与番茄钟」；`README.md` 第 10 行音频律动改为实际支持的 9 个播放器范围、第 43 行曲目感知去掉「网易云专属」表述；`DesktopPetAudioMeter.cs` 类注释同步为多播放器。验证：根目录 `__srctest\` 自检副本会被 SDK 默认通配符卷入编译（738 个重复定义错误），故将纯源码复制到临时目录编译，结果 0 警告 0 错误，产物版本资源 ProductName=音乐桌宠与番茄钟、说明与版权中文正确、FileVersion 仍 1.7.0.0；根目录 exe 未覆盖，`backups\` 未动。**遗留**：`__srctest\` 导致 build.ps1 当前无法在根目录构建，待用户决定处理方式（加编译排除项或移出项目目录）。

### v1.7.0.0 (2026-12-05) — 运行日志与一键反馈（分发定位问题）
- **统一日志**：新增 `DesktopPetLogger.cs`。日志优先写入**程序目录** `logs\desktop-pet-yyyyMMdd.log`（绿色版分发时就在 exe 旁边，方便让用户打包发回），程序目录不可写（如装在 Program Files）时回退 `%LOCALAPPDATA%\DesktopPet\logs`；单文件超过 2 MB 自动轮转为 `.1`，只保留 7 天。
- **记录内容**：`[INFO]/[WARN]/[ERROR]` 三级。启动环境（版本 / OS / x64 / .NET）、程序与配置目录、控制器就绪、桌宠窗口创建、切歌、任务完成/失败、AI 请求失败（含堆栈，API Key 已脱敏）、歌词诊断。
- **崩溃捕获**：`App.xaml.cs` 订阅 `DispatcherUnhandledException`、`AppDomain.UnhandledException`、`TaskScheduler.UnobservedTaskException`，崩溃写盘并只弹一次提示（可直接打开日志），避免分发后“无声闪退”。
- **日志窗口**：新增 `LogWindow.xaml(.cs)`，显示日志尾部 800 行，支持每 2 秒自动刷新、自动跟随最新、手动刷新、复制全部（附环境信息与文件路径）、打开日志文件夹、清空；刷新时保护用户已选中的文本，文件未变化不重复读盘。
- **三个入口**：托盘菜单「📜 查看运行日志 / 📂 打开日志文件夹」；设置窗口顶栏「📜 运行日志」按钮；`DesktopPet.exe --logs` 应急模式（跳过单实例检查，只开日志窗口，主程序运行中也能单独打开）。
- **健壮性**：单只桌宠窗口创建失败不再中断整次启动，写 ERROR 并向托盘报“部分失败”。
- **发布**：1.6.0.0 → 1.7.0.0，四处版本同步；build 0 警告 0 错误；发布前备份 v1.6.0.0，发布后清理 v1.4.0.0，备份保留 v1.5.1.0 / v1.6.0.0。待用户实测三个入口与崩溃提示。

- 2026-12-05 17:41 workbuddy：新增运行日志功能（新功能，版本 1.6.0.0 → 1.7.0.0）。接手时发现前一会话残留 `desktoppet-release` 锁（持有 pid 已退出）、1.6.0.0 已发布但源码刚停写；经用户确认在原代码上继续。改动 `App.xaml.cs`（全局崩溃捕获、托盘两项、--logs 模式）、`DesktopPetController.cs`（启动/切歌/建窗失败埋点）、`DesktopPetAiService.cs`（AI 失败与歌词诊断入主日志）；新增 `DesktopPetLogger.cs`、`LogWindow.xaml(.cs)`；`SettingsWindow.xaml(.cs)` 加日志按钮。验证：dotnet build 0 警告 0 错误；`--logs` 模式窗口正常打开、正式版根目录 `logs\desktop-pet-20261205.log` 正常写入中文；正常模式启动日志完整记录两只桌宠创建与切歌。注意：`logs\` 目录由程序自动生成，打包分发时不必带。

### v1.6.0.0 (2026-12-05) — 生活作息表与随机事件
- **新增 `DesktopPetLife.cs`**：`LifeActivities`（睡觉/起床/学习/吃饭/放松/玩耍/犯困七类，含默认姿态与静默判定）、`LifeBlockConfig`（起止分钟 + 活动 + 姿态）、`PetLifeService`（20 秒 tick 的作息调度 + 低频随机事件）。
- **配置层**：`DesktopPetConfig.cs` 新增 `LifeScheduleEnabled` / `LifeEventFrequency`(low|mid|high) / `LifeBlocks`；`Normalize()` 校验时间归一到 0-1439、姿态非法回退 `auto`、按开始时间排序、空表回退内置学生党模板（8 段，含 23:00→00:30 跨零点）；Load/Save 双向持久化。
- **调度规则**：睡觉/犯困时段完全静默；专注中只放无声小动作、不弹气泡；音乐律动期间不打断舞步；随机事件只由第一只可见桌宠出声（多开不群聊）；低/中/高三档分别控制投放间隔与每日气泡配额（10/20/36）。
- **姿态仲裁**：`DesktopPetWindow.xaml.cs` 在音乐之后、兜底之前插入「随机事件姿态 → 作息时段姿态」两层，修掉了原来「没音乐没专注就永远睡觉」的写死逻辑（`!LifeScheduleEnabled` 时仍保留旧的睡觉行为）。
- **设置界面**：`DesktopPetView.xaml(.cs)` 新增「生活作息与随机事件」卡片：启用开关、事件频率下拉、当前时段实时显示、逐行编辑（开始/结束时间、活动、姿态、说明、删除）、添加时段、恢复默认作息。
- **运行时状态**：`%LOCALAPPDATA%\DesktopPet\pet-life.json` 独立存放当日气泡计数与各事件上次触发时间，跨天自动清零，避免污染主配置、也避免多开互相覆盖。
- **发布**：发布前备份 v1.5.1.0（17:26:55），四处版本同步升到 1.6.0.0，build 0 警告 0 错误；冒烟测试确认设置窗可正常创建与渲染；发布后清理最旧备份，最终保留 v1.4.0.0 / v1.5.1.0 两份。待用户实测作息切换与事件频率手感。

- 2026-12-05 17:45 workbuddy：实现生活作息表 + 随机事件（新功能，版本 1.5.1.0 → 1.6.0.0）。改动前备份 v1.5.1.0。新增 `DesktopPetLife.cs`；改 `DesktopPetConfig.cs`（配置字段/归一化/读写）、`DesktopPetController.cs`（服务托管、主宠路由、作息上下文）、`DesktopPetWindow.xaml.cs`（姿态仲裁插入两层 + 气泡/小动作入口）、`DesktopPetView.xaml(.cs)`（作息编辑卡片）。验证：dotnet build 0 警告 0 错误；临时置 Enabled=false 启动，设置窗标题正常出现且进程存活，确认 XAML 与代码后台无异常，随后恢复原配置并重启桌宠。备份已恢复常规策略（保留两份）。

### 架构精简（Minecraft 3D 唯一渲染后端）
- **彻底移除 Live2D 与 WebView2**：删除 `DesktopPetLive2DWindow.cs`、`Microsoft.Web.WebView2.*.dll`、`WebView2Loader.dll` 及 `DesktopPet.csproj` 相关引用。
- **彻底移除普通图片/差分图模式**：删除 `DesktopPetView.xaml(.cs)` 中的渲染模式切换、Live2D 导入及普通图片/VPet 文件夹导入残留。
- **Controller 与配置精简**：`DesktopPetController.cs` 统一仅管理 `minecraftWindow`；`DesktopPetConfig.cs` 移除 `RenderMode` 与 `ResolveLive2DModelJson`，并在 `Normalize()` 中对主配置、角色预设及多桌宠槽位的 `SkinPath` 执行 Minecraft 皮肤 PNG 合法性校验与幂等迁移。

### v1.2.0.0 (2026-12-05) — 内置 MC 方块材质与投影预设（开箱即用）
- **随包内置资源**：在程序目录下打包 `assets\block\`（1112 个方块贴图）与 `assets\schematics\`（7 个 `.litematic` 投影预设）。
- **脱敏默认回退**：`DesktopPetConfig.cs` 的 `Normalize()` 使用 `AppDomain.CurrentDomain.BaseDirectory` 相对路径，在未选择外部目录或路径失效时自动回退至内置 `assets\block` 与 `assets\schematics`（默认 `67.litematic`），无硬编码本机路径或 API 密钥。

### v1.1.0.0 (2026-12-05) — 剥离工具箱残留与主流播放器通用化改造
- **彻底清理网易云工具箱残留**：
  - 全局命名空间由 `NeteaseToolbox` / `NeteaseToolbox.Wpf` 重构为 `DesktopPet` / `DesktopPet.Wpf`（同步更新 `DesktopPet.csproj` 与全部 `.cs` / `.xaml`）。
  - 移除 `DesktopPetConfig.cs` 对 `%LOCALAPPDATA%\NeteaseToolbox\desktop-pet.json` 的旧配置迁移逻辑。
  - 移除 `DesktopPetAiService.cs` 对 `%LOCALAPPDATA%\NeteaseToolbox\Profile\portrait-ai.json` 的回退读取。
  - 资源键 `ToolboxGlassCardBrush` / `ToolboxGlassCardBorderBrush` 重命名为 `PetGlassCardBrush` / `PetGlassCardBorderBrush`。
- **独立 AI 配置界面**：
  - 在 `DesktopPetView.xaml`「AI 陪听对话与人设」卡片中新增接口地址、模型名称、API Key（DPAPI 加密）及保存按钮，独立存储于 `%LOCALAPPDATA%\DesktopPet\ai-config.json`。
- **主流音乐播放器通用化（优先兼容 QQ音乐）**：
  - `DesktopPetAudioMeter.cs`：`FindMusicPlayerPid` 按优先级自动匹配 `QQMusic`（QQ音乐）、`cloudmusic`（网易云音乐）、`KuGou`（酷狗音乐）进程捕获音频流。
  - `NetEaseTransport.cs`：`FindSession` 优先匹配 `qqmusic` / `cloudmusic` / `kugou` 的 Windows SMTC 会话，并支持回退到系统当前活跃媒体会话。
  - 全面通用化 `DesktopPetWindow.xaml`、`DesktopPetView.xaml`、`DesktopPetView.xaml.cs`、`DesktopPetWindow.xaml.cs`、`PomodoroTimerService.cs`、`ProcessAudioCapture.cs` 中的“网易云”强绑定文案。

- 2026-12-05 16:30 workbuddy：接手多开 bug 修复（备份冻结、版本号不变）。改动前状态：源码/exe 最后构建 15:16，版本 1.2.0.0，备份 2 份未动；修复目标为多开后模型全同且设置改不动。
- 2026-12-05 16:30 workbuddy 验证：`DesktopPetView.xaml.cs` 设置改为按选中宠物读写（皮肤/投影/槽位/红石灯/信标色/人设/预设），并镜像到全局作新宠物默认值；`DesktopPetController.cs` 重置位置改为每只宠物独立错峰。build.ps1 成功，0 警告 0 错误；根目录 exe 仍 1.2.0.0，备份 2 份未动，待用户确认修复结果。
- 2026-12-05 16:43 workbuddy：继续修用户反馈的对话广播与重名问题。改动前：AI 对话/锐评对所有可见窗口广播并共用全局人设；召唤命名只按数量生成，现有两只均叫“桌宠 2”。
- 2026-12-05 16:47 workbuddy 验证：`DesktopPetController.cs` 的 AI 对话/锐评改为按发起窗口的宠物 ID 定向思考、气泡与回复，并使用该宠物人设；托盘全局锐评保持广播。`SpawnNewPet` 与 `Normalize()` 改为生成/修正不重复名称。首次 build 因并行工具正在写 `PomodoroTimerService.cs` 报缺 using，待其写完后重试成功（0 警告 0 错误）。根目录 exe 已覆盖，四处版本现为 1.3.0.0；并行工具新增了 v1.2.0.0 备份，修复期未清理，待用户确认后恢复备份策略。
- 2026-12-05 16:52 workbuddy 发布 v1.3.1.0：用户确认前述 bug 已修好，恢复正式发布流程。默认编号从 1 开始；`Normalize()` 把“桌宠 N / 主桌宠”重排为连续编号（自定义名称不变），`SpawnNewPet` 从 1 起找空位。发布前备份 v1.3.0.0（16:50:50），四处版本同步升到 1.3.1.0，build 0 警告 0 错误；发布后清理旧备份，最终仅保留 v1.2.0.0 与 v1.3.0.0 两份。
- 2026-12-05 16:42 workbuddy：接手 Antigravity 未完成的歌词定位 bug（备份冻结延续、版本号不变）。实测网易云 search/lyric 接口正常返回完整 LRC，排除歌词源问题。修复 `NetEaseTransport.cs`：① 取消 `EndTime>0` 硬前提，播放器只报 Position 时也能定位；② 媒体属性偶发空结果时复用最近 20 秒有效标题，避免 TrackKey 抖动重置 fallback 时钟；③ `Unknown` 状态不再误判为暂停/恢复；④ 外推补偿限制在 15 秒内防止跳到歌尾。构建成功 0 警告 0 错误，根目录 exe 覆盖为 1.2.0.0，备份 2 份未动，待用户实测确认。
- 2026-12-05 16:49 workbuddy：用户反馈"歌词错乱但看不到 AI 实际收到哪句"，新增歌词提取诊断输出。`DesktopPetLyricProvider.cs` 的 `GetCurrentLyricSnippet` 记录曲目/状态/时间轴/进度/总长/歌词行数/命中行号/选中原文/注入AI文本到 `LastDiagnostic`；`DesktopPetAiService.cs` 新增 `LyricDiagnostic` 事件并在锐评拼 prompt 时触发；`DesktopPetController.cs` 订阅并写入 UI 消息记录（"歌词提取诊断"）。构建时并行工具将版本升至 1.3.0.0（含其对话定向修复），本次诊断随新版 exe 一起发布；根目录 exe 已覆盖，备份 3 份（含并行工具新增 v1.2.0.0），修复期未清理。待用户实测。
- 2026-12-05 17:00 workbuddy：用户反馈看不到 UI 消息记录，改用日志文件诊断：`DesktopPetAiService.cs` 新增 `LyricDiagnosticLogPath`（`%LOCALAPPDATA%\DesktopPet\lyric-diagnostic.log`）与 `AppendLyricDiagnosticLog`，每次锐评以"时间戳 + 诊断"追加一行。实测《蹴っ飛ばした毛布》两个搜索 ID（1394538522/1399789327）歌词内容一致、`[01:06.093]`/`[01:33.157]` 时间戳正确解析，歌词源与解析均排除。构建成功 0 警告 0 错误，根目录 exe 覆盖为 1.3.1.0（并行工具递增），诊断代码已含。待用户再触发一次锐评后读取日志定位。
- 2026-12-05 17:21 workbuddy：修用户反馈的拖曳位移放大 bug（备份冻结中）。根因：`DesktopPetWindow.xaml.cs` 拖曳用 `PointToScreen`（物理像素）差值直接赋给 `Left/Top`（DIP），PerMonitorV2 下 125%/150% 缩放会把位移放大同样倍数，桌宠跑得比鼠标快并冲出屏幕。改法：新增 `GetCursorDipPoint()`（`GetCursorPos` ÷ `VisualTreeHelper.GetDpi` 缩放），拖曳改为 DIP 增量步进 `Left += stepX`，跨不同缩放比显示器时不跳变；移除多余的 `dragStartWindow`。build 0 警告 0 错误，根目录 exe 升级到 1.5.1.0，备份仍为 2 份未动（修复期冻结）。

### v1.3.1.0 (2026-12-05) — 学生党多模式番茄钟节奏（接手 Antigravity 未完成对话）
- **配置层**：`DesktopPetConfig.cs` 新增 `PomodoroPreset` / `CustomPomodoroSteps`（含 `PomodoroPresetMode`、`PomodoroStepConfig`），`Normalize()` 校验并回退 classic，Load/Save 双向持久化；旧配置无新字段时幂等回退经典 25/5。
- **状态机**：`PomodoroTimerService.cs` 重写为循环步骤队列（`PomodoroStepBuilder` + `currentSteps` / `currentStepIndex`），支持 classic / progressive(10→3→15→3→25→15) / campus45 / deep52 / custom 五套节奏；休息结束自动走队列下一步；`switch_after_song` 完成后归队而非写死 `StartBreak`；新增 `ExtendFocus(5)` 心流顺延（同步 `remaining`/`totalDuration`/`phaseStartRemaining` 三字段）；快照新增 `StepLabel` 显示在胶囊；破冰首步完成弹鼓励气泡。
- **UI**：`DesktopPetView.xaml(.cs)` 加节奏下拉、自定义序列输入（F/S/L + 分钟）、+5min 顺延按钮；`DesktopPetWindow.xaml.cs` 右键菜单加"专注节奏"子菜单与顺延项；`DesktopPetController.cs` 暴露 `PomodoroPresetChangeRequested` 并持久化。
- **发布**：并行工具期间版本推进到 1.3.1.0（四处一致），exe 已包含本次全部改动（16:52 构建，0 警告 0 错误）；备份保留最近两份（v1.2.0.0 / v1.3.0.0），更旧的 v1.0/v1.1 已清理。
- 2026-12-05 16:52 workbuddy：按用户批准的 Antigravity+Gemini 合并方案完成五套节奏、心流顺延与步骤队列，构建发布成功；多开配置克隆路径与 `switch_after_song` 队列归位已核对，待用户实测各模式流转。

### v1.4.0.0 (2026-12-05) — 锐评下调当前歌词权重
- **用户确认**：诊断日志显示进度 45.9s 命中 `[43.2s]どうか今、ふたりに愛を`，选中原文与注入 AI 文本一致，歌词定位 bug 已修好；用户提出希望锐评不要过度围绕当前这句歌词。
- **prompt 改动**：`DesktopPetAiService.cs` 锐评分支把歌词从"当前唱到的歌词"降级为"此刻飘过的一句歌词（仅供顺带参考，不必围绕它展开）"；指令由"请优先结合这句歌词或我的听歌习惯"改为"主要结合这首歌的整体气质、歌名和听歌习惯；歌词只作轻量参考，不要围绕它逐句解读"。system 上下文音频参考说明由"优先以歌名和歌词为准"改为"仅作背景参考"。
- **注入行数不变**：仍按进度取命中行前后共 4 句，保留歌词定位修复成果，仅降低其在生成中的指令权重。
- **发布**：发布前备份 v1.3.1.0（17:04:30），四处版本同步升到 1.4.0.0，build 0 警告 0 错误；发布后清理最旧备份，最终仅保留 v1.3.0.0 / v1.3.1.0 两份。待用户实测锐评是否不再机械围绕当前歌词。

### v1.5.0.0 (2026-12-05) — 锐评去公式化：场景化接话 + 视角轮换
- **用户反馈**：v1.4.0.0 降歌词权重后锐评"太公式化、没人味"。根因：指令式 prompt（"请锐评一句"）让模型进入交作业模式；抽走歌词后抽象素材（整体气质/听歌习惯）没有具体抓手，只能产出套话；prompt 结构固定 + 历史累积导致输出趋同。
- **prompt 改动**：`DesktopPetAiService.cs` 锐评请求改为场景化括号 —— "（我们正一起听《X》，刚好唱到「…」；…）"，歌词从"解读对象"回归"情绪线索"；加入 `CommentAngles` 四条切入视角（对歌词即时反应 / 歌名联想 / 听歌习惯玩笑 / 自言自语）按次轮换；指令改成"你是陪我听歌的桌宠，不是点评员……像平时聊天那样随口说一句，口语化、带点你自己的小情绪"。无歌词分支也统一为场景化构造。
- **采样参数**：`temperature` 0.85→1.1，新增 `top_p` 0.92、`presence_penalty` 0.4，提升多样性并抑制历史重复。
- **发布**：发布前备份 v1.4.0.0（17:11:43），四处版本同步升到 1.5.0.0，build 0 警告 0 错误；发布后清理最旧备份，最终仅保留 v1.3.1.0 / v1.4.0.0 两份。待用户实测锐评是否摆脱公式化。

- 2026-12-10 15:05 antigravity：v1.17.0.0 自定义热键。DesktopPetConfig.cs 新增 HotkeyMods/HotkeyKey（默认 Ctrl+Alt+P）；DesktopPetController.cs 删除 P/H/D/Shift+P 四键自动回退，启动只试配置组合，新增 TrySetHotkey（试注册=冲突检测，失败恢复旧热键）与 FormatHotkey；DesktopPetView.xaml(.cs) 行为区新增热键录入框与状态文字，不做组合合理性校验。构建 0 警告 0 错误，exe 1.17.0.0，备份 1.16.0.0 已存。待用户实测：录入、被占用提示、重启后保留。
