# DeskCraft 研发交接与更新日志

- **当前正式版本**：`1.27.0.0`（2026-12-11 16:49，品牌、程序名 `DeskCraft.exe` 与数据目录 `%LOCALAPPDATA%\DeskCraft\` 全量更名；此前 `1.26.0.0`：草地方块图标）
- **正式发布文件**：`DeskCraft.exe`（638.5 KB / 653824 bytes / `FileVersion=1.27.0.0`）
- **最近备份**：`backups\DesktopPet_v1.26.0.0_20261211_164819.exe`、`backups\DesktopPet_v1.25.0.1_20261211_162526.exe`
- **版本控制**：git 仓库（基线 `c33ef96`，最近提交 `0184739`）；完整历史交接记录已归档于 git 历史，可通过 `git show 0184739:handoff.md` 查阅
- **下一步方向**：重新编译 `mc-bridge-mod`（本机无 Gradle 环境，需在有 Gradle/JDK 的环境编译 `desktoppet-bridge-1.0.0.jar` 使次元零食箱同步写入 `%LOCALAPPDATA%\DeskCraft\`）；实机测试 MC 1.20.1 车万女仆双向同步、次元零食箱与桌面投喂链路；后续规划：轻量联机串门
- **待用户实测（本机无法替代）**：
  1. MC 1.20.1 启动验证 `desktoppet-bridge-1.0.0.jar` 实时同步、`次元零食箱`（GUI / 漏斗 / 红石上升沿）与桌面投喂
  2. `v1.25.0.0` 绑定女仆自动生成人设（已有绑定需重选女仆触发）与瘦身后锐评手感
  3. `v1.22`~`v1.24` 设置页首屏密度、折叠区回填、标题栏导航条窄屏换行与滚动高亮
  4. `v1.14`~`v1.15` YSM `.bbmodel` 导入、多贴图切换、专属动作轮盘、并行眨眼/耳动/摇尾巴与做客同框
- **更新时间**：`2026-12-11`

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

## 近期版本日志（v1.22.0.0 ~ v1.27.0.0）

### v1.27.0.0 (2026-12-11) — 品牌与程序全量更名为 DeskCraft
- **程序与构建**（[DesktopPet.csproj](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPet.csproj)、[build.ps1](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/build.ps1)、[AutoStartService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/AutoStartService.cs)）：`AssemblyName` 与 `Product` 改为 `DeskCraft`，正式输出 `DeskCraft.exe`（移除根目录旧 `DesktopPet.exe`），注册表自启动项同步改为 `DeskCraft`。
- **数据目录与桥接 Mod**（[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)、[DesktopPetAiService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetAiService.cs)、[MinecraftSkinRenderer.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/MinecraftSkinRenderer.cs)、[SnackPantryStorage.java](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/mc-bridge-mod/src/main/java/com/desktoppet/bridge/SnackPantryStorage.java)）：全部本地数据路径由 `%LOCALAPPDATA%\DesktopPet\` 迁至 `%LOCALAPPDATA%\DeskCraft\`（Java 源码已同步修改，待有 Gradle 环境重编 jar）。
- **界面与文档统一**：`App.xaml.cs`、`SettingsWindow.xaml`、`DesktopPetView.xaml`、`DesktopPetWindow.xaml`、`LogWindow.xaml(.cs)`、`DesktopPetController.cs`、`README.md`、`AGENTS.md` 全部统一为 `DeskCraft`（保留内部 C# 命名空间 `DesktopPet.*` 与 Mod ID `desktoppet_bridge`）。

### v1.26.0.0 (2026-12-11) — 应用图标更换为草地方块
- 去除沿用的网易云音乐 logo 换色版 `app.ico`，由 `DesktopPet-icon.png`（1024×1024 RGBA）生成 8 尺寸透明背景 [app.ico](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/app.ico)，主程序与托盘图标共用。
- `build.ps1` 0 警告 0 错误，二进制比对确认旧图标图层已彻底移除。

### v1.25.0.1 (2026-12-11) — 好感系统 Bug 修复与摸头平衡调整
- **摸头好感平衡**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)）：全局每日同步上限 `DailyFavSyncCap` 下调为 `12`，新增摸头 10 分钟冷却与每日最多 `3` 点（持久化于 `mc-sync-quota.json`）。
- **显示与入账一致**（[DesktopPetController.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetController.cs)）：`QueueFavorabilityDeltaAsync` 返回实际入账点数，离线队列同步乐观更新缓存，`applied > 0` 时才同步亲密度并飘字 `+N 好感 ♥`。

### v1.25.0.0 (2026-12-11) — 绑定女仆自动生成人设 + 锐评提示词瘦身
- **角色人设联动**（[McMaidSyncService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/McMaidSyncService.cs)、[DesktopPetConfig.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetConfig.cs)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：新增 10 位车万角色性格速写，绑定时自动生成人设；支持备份原人设、解绑还原、手改后清标记不覆盖。
- **锐评提示词瘦身**（[DesktopPetAiService.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetAiService.cs)）：移除硬编码桌宠身份句，统一由 system 人设承接，保留多视角闲聊语气。

### v1.24.0.0 ~ v1.24.2.0 (2026-12-11) — 设置页标题栏导航条 + 界面层旧名清零
- **跳转导航条**（[SettingsWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/SettingsWindow.xaml)、[SettingsWindow.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/SettingsWindow.xaml.cs)、[DesktopPetView.xaml.cs](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml.cs)）：标题栏新增 6 项 `WrapPanel` 跳转按钮，支持滚动跟随高亮与 900ms 卡片到位淡出提示。
- **界面改版**（[DesktopPetView.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetView.xaml)、[LogWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/LogWindow.xaml)、[DesktopPetWindow.xaml](file:///c:/Users/Zhang%20Kaiyu/Documents/ChatGPT/DesktopPet/DesktopPetWindow.xaml)）：窗口/页面/日志标题与皮肤引导提示统一改版为 `MC 桌宠`（品牌层 `Product` 与托盘文案暂保留）。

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
