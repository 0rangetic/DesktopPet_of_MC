# DeskCraft · MC 3D 桌宠与微缩生态箱

<p align="center">
  <img src="DesktopPet-icon.png" alt="DeskCraft 草地方块图标" width="72" />
</p>

<p align="center">
  <strong>把 Minecraft 角色、建筑与女仆搬上 Windows 桌面 —— 跟着系统音频律动，陪你专注工作，还能与游戏存档双向共生。</strong><br />
  <sub>当前正式版本：<code>v2.5.0.1</code> · 纯 C# / WPF 单体程序 + 自研 3D 软件光栅器，零游戏引擎依赖</sub>
</p>

<p align="center">
  <a href="https://github.com/0rangetic/DesktopPet_of_MC/releases/latest"><img src="https://img.shields.io/github/v/release/0rangetic/DesktopPet_of_MC?label=Release&color=2A9D8F" alt="Latest Release" /></a>
  <a href="LICENSE"><img src="https://img.shields.io/badge/License-MIT-blue.svg" alt="MIT License" /></a>
  <img src="https://img.shields.io/badge/Platform-Windows%2010%2F11%20x64-0078D4" alt="Windows 10/11 x64" />
</p>

<p align="center">
  <img src="screenshots/hero-sakura-balcony.jpg" alt="多人舞台同框实机效果" width="620" />
</p>

---

## 30 秒快速上手

1. 前往 [Releases](https://github.com/0rangetic/DesktopPet_of_MC/releases/latest) 下载 `DeskCraft_v2.5.0.1.zip` 并**完整解压**。
2. 双击 `DeskCraft/DeskCraft.exe` 启动，右键桌宠或系统托盘图标打开设置。
3. 在「桌宠外观与投影」中输入**正版 Minecraft 玩家 ID** 点击「拉取正版皮肤」（自动缓存本地，后续离线可用），或直接导入 `.png` / `.bbmodel` / `.json` 模型，再导入同级 `预设场景包/` 中的 `.litematic`（或通过 MC 联动一键拓印女仆小屋）即可开始陪伴。

---

## 这是什么

一个常驻 Windows 桌面的 3D 陪伴工具，专注三件事：

1. **好看** —— 内置 5 套清新柔和插画风主题与动态液体背景，支持导入 64×64 / 128×128 皮肤或 YSM / Blockbench `.bbmodel` 骨骼模型，把你的 `.litematic` 建筑或 MC 存档小屋变成悬浮在桌面上的昼夜微缩生态箱。
2. **好用** —— 支持**窗沿空中露台**平滑停靠在活动窗口右上角（无钩子空闲节奏感知）、多节奏番茄钟与生活作息表；全屏应用自动隐藏并停渲染，不抢性能不碍事。
3. **好玩** —— 破屏入场与末影珍珠离场特效、捕获系统总音频节拍驱动红石灯与舞步、右键毛玻璃浮层可喂食/聊天，还能与 MC 1.20.1 车万女仆跨次元双向联动（含跨存档搬家魂符、家园一键拓印、双端《成书》手信与原创跨次元 Buff）。

---

## 主要功能

### 1. 3D 桌宠与微缩生态箱
- **正版皮肤一键拉取 & 多格式模型**：支持输入**正版玩家 ID** 从 Mojang 接口一键获取皮肤（缓存本地、离线可用，自动识别 Alex 细臂 / Steve 粗臂）；同时支持本地 64×64 / 128×128 `.png` 皮肤、Blockbench `.bbmodel` 以及 Bedrock `.json`（车万女仆等）骨骼模型（支持专属动作轮盘、并行眨眼/耳动/摇尾巴与内嵌多贴图一键切换）。
- **建筑投影、家园拓印与多宠同框**：导入任意 `.litematic` 投影（或直接读取桥接 Mod 导出的 `home-snapshot.json`），按包围盒自动居中并匹配相机；支持原版楼梯、台阶、栅栏、墙、活板门、地毯、灯笼、蜡烛、火把、玻璃板、花盆与盆栽、单/双格花草及树叶生物群系着色；支持多只桌宠独立运行、拖拽靠近或右键「去找 TA 玩」合体串门，场景支持一键展开/收起。
- **真实昼夜双光源**：跟随系统时间在白天、黄昏、夜晚间平滑切换（也可手动锁定生态光影），入夜后室内灯火亮起，采用 3D BFS 体素暖光传播与 Voxel AO 角落阴影，光照不穿墙。
- **高清渲染、极致低占用与破屏入/离场**：默认 `768×768` 高效渲染（可选 `512` / `768` / `1024` / `1536` / `2048` 档位），支持 **DPI感知智能分辨率与多开自动降档**、**静态场景Color+Depth烘焙复用**、**低动态自适应降帧**、**Molang表达式预编译** 与 **LOH非阻塞自动紧缩**。常规单核CPU仅 **5.5%~10.9%**（全屏游戏自动隐藏 **<0.5%**，高负载游戏同屏零卡顿）；启动带 MC 破屏裂纹入场，隐藏带末影珍珠飞出传送音效与粒子离场。

### 2. 5 套插画风主题与窗沿空中露台
- **5 套主题与动态液体背景**：设置页与快捷浮层全面重绘为清新柔和插画风主题，配套定制插画图标与轻量动态液体背景，兼容深浅双模式。
- **右键毛玻璃浮层与轻陪伴养成**：右键弹出圆角毛玻璃面板，实时显示女仆名称、MC 在线/桌面陪伴徽章及好感、饱食度、血量三条进度条；搭配独立的「喂食」「动作」「更多」二级面板与原版 16×16 食物图标。
- **窗沿空中露台（零钩子节奏感知）**：右键「更多 → 停靠窗沿（空中露台）」，桌宠以 ~200ms 阻尼平滑停靠在当前活动窗口右上角（普通最大化窗口自动停靠标题栏下方内侧避让关闭按钮，真全屏自动隐藏，手动拖拽自动解除停靠）；仅通过 Win32 `GetLastInputInfo` 读取空闲秒数，绝不挂全局键盘钩子。

### 3. 系统音频律动（零播放器耦合）
- 基于 NAudio WASAPI Loopback 实时捕获系统默认输出设备的总音频流，分析节拍脉冲与 6 频段频谱能量，驱动红石灯（彗星追光、频谱墙、星空闪烁）、信标光柱与角色舞步随音乐流转，不绑定任何特定音乐播放器。

### 4. 专注番茄钟与生活作息
- **多种专注节奏**：内置经典 `25/5`、渐进破冰、校园 `45/10`、深度心流 `52/17` 与自定义序列，支持 `+5 min` 心流顺延。
- **专注结束动作**：简化为「仅桌面提示」与「播放自定义提示音效（未指定则回退系统提示音）」。
- **可编辑作息表**：支持分段设置学习、吃饭、放松、玩耍、睡觉等时段，搭配低/中/高三档随机生活事件。

### 5. AI 陪伴、长期记忆与离线聊天
- **使用前提（零 API Key 完整可玩）**：**未配置 API Key 时自动进入内置离线陪伴模式**（支持时段问候、情绪安抚、番茄钟/好感上下文回应及防复读），**所有 MC 联动、家园拓印、双端《成书》手信、窗沿停靠均不依赖 API Key**；配置 API Key 后可解锁完整大语言模型对话与长期记忆摘要。
- **配置入口与接口类型**：右键桌宠或托盘图标 → 打开设置 → **「AI 陪伴与人设」**卡片 → 展开折叠区，填写 **OpenAI 兼容接口**（Chat Completions）的地址、模型名与 API Key。
- **Key 存储位置**：API Key 经 Windows DPAPI 加密后保存在本机 `%LOCALAPPDATA%\DeskCraft\` 目录下，仅本地存储，不会上传到第三方仓库。

### 6. Minecraft 车万女仆跨次元联动（Mod `1.2.0`）
- **在线实时同步 + 离线无缝衔接**：配套 **Forge 1.20.1** 桥接 Mod（源码在 [mc-bridge-mod/](mc-bridge-mod/)），MC 运行时通过本地 `127.0.0.1:28945` 实时读写女仆好感、饱食度与血量；关闭 MC 后自动降级读取存档备份，桌面互动收益自动排队并在下次进存档时补发。
- **跨次元魂符（跨存档搬家）**：复用车万女仆原版魂符 NBT，在 `%LOCALAPPDATA%\DeskCraft\maid-passport.json` 实现单槽位原子转出与安全转入（带严格白名单与阻塞项清单，绝不静默丢装备）。
- **存档家园一键微缩拓印**：免装 Litematica，点击「拓印女仆小屋 (9×7×9)」或游戏内执行 `/deskcraft snapshot`，扫描女仆周围方块与完整属性热加载至桌面微缩生态箱。
- **双端《成书》手信**：使用原版 `minecraft:written_book`（兼容讲台与雕纹书架），并在用户手动开启后于 Windows 桌面创建带像素成书图标的 `DeskCraft 次元信箱` 文件夹，支持放入 `回信*.txt` 与 MC 双向寄信。
- **原创跨次元 Buff 与旅行酒狐记忆**：桌面完成专注/深夜陪伴后向 MC 发放「归心似箭」（面朝家奔跑提速跳跃）与「女仆的祝福」（苦力怕主动逃离）；共享 `mc-cross-diary.json` 记录宅家留守与同行出游双轨足迹。
- **次元零食箱**：支持 GUI 手动传送、漏斗输入与红石脉冲上升沿自动将食物同步到桌面零食袋，放入《书与笔》/《成书》可抄送寄往桌面。

### 7. 不碍事与便捷运维
- **自动隐藏与停渲染**：支持全屏应用/游戏自动隐藏（多屏按显示器独立判定），窗口不可见时自动停止渲染定时器大幅降低 CPU 占用。
- **全局热键与开机自启**：默认 `Ctrl+Alt+P` 一键隐藏/恢复（可在设置页自定义），支持可选开机延迟 10 秒静默自启动。
- **运行日志与崩溃捕获**：内置实时日志窗口（托盘、设置页或 `DeskCraft.exe --logs` 应急模式可打开），异常自动落盘并弹窗提示。

---

## 实机截图与示例投影

| 白昼自然光 | 夜晚双光源 |
| :---: | :---: |
| <img src="screenshots/cabin-day.jpg" alt="白昼樱花木阳台实机截图" width="380" /> | <img src="screenshots/cabin-night.jpg" alt="夜晚樱花木阳台实机截图" width="380" /> |

<p align="center">
  <img src="screenshots/quick-menu-mc-online.jpg" alt="右键毛玻璃浮层与 MC 在线联动实机截图" width="420" /><br />
  <sub>右键毛玻璃快捷浮层（MC 在线实时联动状态）</sub>
</p>

> **截图中的皮肤与模型出处声明**（本仓库及 Release 均**不包含**以下任何角色模型与皮肤文件）：
> - [才羽桃井(支持ETF) - LittleSkin](https://littleskin.cn/skinlib/show/614333)
> - [碧蓝档案-才羽绿 - LittleSkin](https://littleskin.cn/skinlib/show/255931)
> - [风又音理 - LittleSkin](https://littleskin.cn/skinlib/show/486788)
> - [狩叶・朗姆柯妮 - LittleSkin](https://littleskin.cn/skinlib/show/838605)
> - Mod《车万女仆（Touhou Little Maid）》内置模型：大正女仆酒狐

Release 压缩包同级附带精选 `预设场景包/`（含樱花木阳台、村庄、舞台等 `.litematic` 投影与说明），解压后直接导入即可体验，也可从自己的存档导出建筑或使用家园一键拓印。

---

## 下载与运行

### 从 Release 下载运行（推荐）
1. 前往仓库 [Releases](../../releases) 页面下载最新压缩包 `DeskCraft_v2.5.0.1.zip`，可核对同页附带的 `SHA256SUMS.txt` 校验文件完整性。
2. **完整解压到独立文件夹**（请勿在压缩包内直接双击运行）。
3. 双击解压目录 `DeskCraft/` 中的 `DeskCraft.exe` 启动；右键系统托盘图标或桌宠可打开设置、切换显示/隐藏、查看运行日志或退出。
   - **首次运行提示**：在代码签名正式生效前（或新版本初期信誉积累期），若 Windows SmartScreen 弹出「Windows 已保护你的电脑」，点击**「更多信息 → 仍要运行」**即可。
4. 如需联动 MC 1.20.1 车万女仆，将同级的 `desktoppet-bridge-1.2.0.jar` 放入游戏 `mods/` 文件夹即可。

**下载包内容说明：**
- **已包含**：`DeskCraft/` 主程序、运行依赖与内置资源、`desktoppet-bridge-1.2.0.jar`（MC 1.20.1 桥接 Mod）、`预设场景包/`（精选 `.litematic` 场景与说明）。同页另附独立干净源码包 `DeskCraft_Source_v2.5.0.1.zip`。
- **未包含**：任何个人配置、缓存角色、AI API Key 或测试投影。

### 从源码构建
需要可构建 `.NET Framework 4.8`（`x64`）的 .NET SDK：

```powershell
# 正式发布构建
powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1

# 开发者 Debug 沙盒构建（不覆盖正式版、数据隔离至 DeskCraft_Debug）
powershell -NoProfile -ExecutionPolicy Bypass -File build-debug.ps1 -Run -Sandbox
```

配套 Forge 1.20.1 桥接 Mod 源码位于 [mc-bridge-mod/](mc-bridge-mod/)。开发规范见 [AGENTS.md](AGENTS.md)，研发交接与版本演进见 [handoff.md](handoff.md)。

---

## 首次配置

设置页标题栏提供跳转导航条（支持滚动跟随高亮），6 张设置卡片按使用频率从上往下排列，低频参数默认收起在折叠区内：

| 顺序 | 卡片 | 要做的事 |
| :---: | :--- | :--- |
| 1 | 桌宠外观与投影 | 输入正版 ID 拉取皮肤（或导入 `.png` / `.bbmodel` / `.json`）、选择 `.litematic` 建筑投影 |
| 2 | 音频律动与桌面行为 | 调尺寸、透明度、鼓点灵敏度、渲染分辨率、主题与防打扰 |
| 3 | 专注番茄钟 | 选专注节奏、设时长与自定义提示音效 |
| 4 | AI 陪伴与人设 | 启用人设与离线/在线对话（接口地址 / 模型 / API Key 在折叠区） |
| 5 | 生活作息与随机事件 | 启用作息表与事件频率（时段明细在折叠区） |
| 6 | MC 女仆联动 | 绑定女仆、跨次元魂符、家园一键拓印与双端《成书》手信 |

几件容易卡住的事：
- **方块材质**：仓库不含 Mojang 原版贴图。Release 包内已随附 `assets\block\`，源码运行可在设置页指定材质包目录；未配置时会退回内置像素色块。
- **投影站位**：建议在投影里放至少 1 个盔甲架，多只同框可用命名牌编号（如 `1`、`2`、`3`）区分站位。
- **光影调参**：首次渲染后会在 `%LOCALAPPDATA%\DeskCraft\lighting-tune.json` 生成参数文件，修改保存后 1 秒内热重载。
- **全局热键**：默认 `Ctrl+Alt+P` 隐藏/恢复，若被其他软件占用会在托盘提示；可在设置页点击热键框直接按新组合键修改。

---

## 系统要求与兼容性

- **系统与运行环境**：Windows 10 / 11（64 位），需要 `.NET Framework 4.8`（Windows 10 1903 及以上与 Windows 11 通常已内置，无需额外安装）。
- **MC 联动前置（可选）**：Minecraft Forge 1.20.1 与车万女仆（Touhou Little Maid）模组。
- **已知限制**：
  - 床、画、展示框、旗帜、头颅等方块实体暂不支持完整原版模型，会退回简化占位几何。
  - 上万方块的大型投影在纯 CPU 光栅下帧率明显下降，日常建议 `6×6×6 ~ 12×10×12` 规模。
  - 未配置 AI API Key 时使用内置离线陪伴聊天；所有 MC 联动功能均不依赖 API Key。

<details>
<summary>技术实现（面向开发者）</summary>

- **客户端**：C# / WPF / .NET Framework 4.8（`x64`），UI 采用 ModernWpf + 5 套自定义插画风主题引擎。
- **3D 软件光栅器**：自研 2× SSAA 软件光栅器，支持透视背面剔除、Alpha 混合、3D BFS 体素光照传播、Voxel AO 角落阴影，以及 Blockbench `.bbmodel` 骨骼树 FK 与轻量 Molang 关键帧插值。
- **投影与快照**：纯 C# 的 GZip + NBT `.litematic` 解析器，并兼容桥接 Mod 导出的 `home-snapshot.json`。
- **音频捕获**：NAudio WASAPI Loopback 系统总音频捕获与实时节拍/6 频段频谱分析。
- **MC 桥接**：Forge 1.20.1 Mod 在本地 `127.0.0.1:28945` 暴露 HTTP 服务，反射读写 `EntityMaid` / `FavorabilityManager`，并通过 `%LOCALAPPDATA%\DeskCraft\` 下的 JSON 状态文件与桌面端协同。

</details>

---

## 开源协议与声明

- 源码按 [MIT License](LICENSE) 开源。
- **非官方声明**：本项目是独立的 Minecraft 粉丝向工具，与 Mojang AB / Microsoft 无任何关联。请在遵守 Minecraft EULA 的前提下使用你自己的本地资源包与皮肤文件。

### 代码签名政策（Code Signing Policy）

- **签名机制**：本项目的官方 GitHub Actions 发布流水线产物计划使用 [SignPath.io](https://signpath.io/) 提供的免费代码签名服务，并使用由 [SignPath Foundation](https://signpath.org/) 颁发的开源代码签名证书进行签名。
- **团队角色**：本项目的代码提交者（Committers）与审核者（Reviewers）均为仓库维护者（`0rangetic`）。
- **隐私与安全承诺**：本项目基于 MIT 协议完全开源，不包含任何遥测、广告或捆绑软件；所有外部网络请求均由用户主动触发（如输入正版 ID 拉取皮肤、或用户自行配置 AI API 接口后发起对话）。
