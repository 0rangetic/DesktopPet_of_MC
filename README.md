# 音乐桌宠与番茄钟（DesktopPet）

独立运行的 Windows 桌面音乐伴侣与专注工具（从「网易云工具箱」剥离独立）。无需启动工具箱主程序，即可独立运行并与网易云音乐客户端保持轻度联动。

---

## 核心特性

- **Minecraft 3D 舞台模式**：纯 C# `1024×1024` 软渲染器，支持 64×64 / 128×128 皮肤加载、多盔甲架同框、`.litematic` 投影解析（含半砖/楼梯/灯笼/门等真实方块几何、红石灯频谱、信标光柱）及多种互动动作。滚轮可整体缩放视角。
- **播放器进程音频律动**：通过 WASAPI 进程回环捕获正在运行的音乐播放器音频（512 点 FFT），已适配 QQ音乐 / 网易云 / 酷狗 / 酷我 / Spotify / Apple Music / 洛雪 / foobar2000 / MusicBee，驱动主歌/副歌 Drop 演出编排与红石频谱灯。
- **专注番茄钟与“本曲播完自动切歌”**：内置专注/短休/长休计时器，支持专注结束时暂停或等待当前曲目播完后自动切到指定网易云歌曲/本地音频。
- **AI 陪听与“锐评当前歌曲”**：结合当前曲目、LRC 实时歌词切片、切歌/循环轨迹与音频氛围摘要，对正在听的歌进行简短锐评与对话。
- **主题与专辑色同步**：设置窗支持跟随 Windows 深/浅色模式与手动切换，并支持将设置页强调色（Accent Color）实时同步为当前专辑封面主色（与 3D 信标同源）。
- **不碍事三件套**：`Ctrl+Alt+P` 一键隐藏/恢复全部桌宠（全局热键，全屏游戏中也生效；**该组合被其他程序占用时会自动退让到 `Ctrl+Alt+H` → `Ctrl+Alt+D` → `Ctrl+Alt+Shift+P`，实际生效的组合以托盘图标提示和日志 `[热键]` 行为准**）；桌宠隐藏或全屏应用占屏时**停止渲染**，后台不空烧 CPU；全屏检测按**前台窗口所在显示器**判定，副屏、负坐标屏同样会正确隐藏。

---

## 快速运行与构建

### 运行方式
- 直接双击根目录的 `DesktopPet.exe` 启动（**请勿运行 `obj\` 目录下的中间产物**）。
- 程序采用单实例互斥体（`Local\DesktopPetStandaloneMutex`），启动后常驻系统托盘：
  - **双击托盘图标**：打开「桌宠与番茄钟」设置窗口（关闭窗口时最小化隐藏到托盘，不会退出程序）。
  - **右键托盘图标**：支持 **开启/隐藏桌宠**、**立即锐评当前歌曲**、**打开设置与番茄钟**、**退出桌宠**。

### 构建命令
环境要求：.NET Framework 4.8 SDK / `dotnet` CLI（`x64`）。

```powershell
powershell -NoProfile -ExecutionPolicy Bypass -File .\build.ps1
```

`build.ps1` 会自动完成：
1. 调用 `dotnet build DesktopPet.csproj -c Release -p:Platform=x64` 编译。
2. 终止运行中的 `DesktopPet` 进程，并将 `DesktopPet.exe` 及 `ModernWpf*.dll`、`System.ValueTuple.dll` 复制到项目根目录。
3. 对根目录与 `bin\x64\Release\` 下的 `DesktopPet.exe` 执行 `icacls ... /setintegritylevel Medium`，避免沙箱构建继承 Low 完整性级别导致无法读写 `%LOCALAPPDATA%`。

---

## 与网易云音乐 / 工具箱的轻度联动

本程序与「网易云工具箱」之间**零 IPC / 零进程依赖**，即使完全关闭工具箱也能正常联动：

1. **曲目、进度与专辑色感知**：通过 `NetEaseTransport.cs` 直接读取 Windows SMTC（System Media Transport Controls）获取当前播放器的歌名、歌手、播放状态、时间轴及专辑封面主色（优先 QQ音乐 / 网易云 / 酷狗）；切歌/播放控制同样通过 SMTC 触发，网易云另支持 `orpheus://` 协议直连。
2. **实时歌词切片**：`DesktopPetLyricProvider.cs` 按歌名与歌手直接请求网易云公开 LRC 歌词接口（2.5 秒短超时 + 24 首 LRU 内存缓存）。
3. **AI 配置双层回退**：`DesktopPetAiService.cs` 按以下顺序读取 OpenAI 兼容接口配置：
   - **优先**读取独立配置：`%LOCALAPPDATA%\DesktopPet\ai-config.json`
   - **回退**只读复用工具箱配置：`%LOCALAPPDATA%\NeteaseToolbox\Profile\portrait-ai.json`（保留 `CurrentUser` 作用域的 DPAPI 密钥解密）
4. **旧配置自动迁移**：首次启动时若 `%LOCALAPPDATA%\DesktopPet\desktop-pet.json` 不存在，而旧目录 `%LOCALAPPDATA%\NeteaseToolbox\desktop-pet.json` 存在，会自动将其复制迁移到新目录（不删除旧文件）。

---

## 目录与核心文件结构

### 1. 项目与独立外壳
| 文件 | 职责 |
| :--- | :--- |
| `DesktopPet.csproj` | SDK 风格工程文件（`net48` / `x64` / WPF + WinForms / `ModernWpfUI 0.9.6`） |
| `build.ps1` | Release 构建、根目录部署与 `Medium` 完整性级别设置脚本 |
| `App.xaml` / `App.xaml.cs` | 应用入口、单实例互斥体、系统托盘图标与右键菜单、主题与专辑色同步 |
| `SettingsWindow.xaml(.cs)` | 独立设置窗口壳，顶部提供主题色下拉选择与深/浅色切换按钮，内嵌 `DesktopPetView` |

### 2. 控制与配置
| 文件 | 职责 |
| :--- | :--- |
| `DesktopPetController.cs` | 核心控制器：生命周期、切歌轨迹追踪、音频/番茄钟协调、AI 对话与锐评调度 |
| `DesktopPetConfig.cs` | 配置模型（含 `UiAccentMode`、`MultiPetSlots` 等）与 `.tmp` 原子保存 / `.bak` 恢复 |
| `DesktopPetView.xaml(.cs)` | 「桌宠与番茄钟」完整设置面板 UI |

### 3. 渲染与音频
| 文件 | 职责 |
| :--- | :--- |
| `DesktopPetWindow.xaml(.cs)` | Minecraft 3D 透明置顶悬浮窗、鼠标拖拽/缩放/旋转、摸头/气泡/右键菜单 |
| `MinecraftSkinRenderer.cs` | Minecraft 3D 人物与场景 Z-Buffer 软渲染引擎 |
| `MinecraftBlockGeometry.cs` | 16 类非完整方块真实几何构建与缓存 |
| `LitematicParser.cs` | `.litematic` NBT 投影解析与多盔甲架提取 |
| `DesktopPetAudioMeter.cs` | 多播放器进程 WASAPI 音频捕获与 512 点 FFT 节拍/段落分析 |
| `ProcessAudioCapture.cs` | Windows 进程音频环回底层封装 |

### 4. AI 陪听、番茄钟与网易云通信
| 文件 | 职责 |
| :--- | :--- |
| `DesktopPetAiService.cs` | OpenAI 兼容接口对话与“锐评当前歌曲”实现 |
| `DesktopPetLyricProvider.cs` | 网易云公开歌词拉取与当前进度 LRC 切片 |
| `PomodoroTimerService.cs` | 番茄钟状态机与“本曲播完自动切歌”调度 |
| `NetEaseTransport.cs` | Windows SMTC 曲目/时间轴/专辑主色读取与播放控制 |
| `SongNavigation.cs` | `orpheus://` 协议唤醒网易云播放指定歌曲 |

### 5. 本地依赖 DLL
- `NAudio.Core.dll`、`NAudio.Wasapi.dll`

### 6. 内置 Minecraft 资源（不在源码包内）
- `assets\block\`（1112 张方块贴图）与 `assets\schematics\`（7 个 `.litematic` 投影预设）**只随发布包 `DesktopPet_v*.zip` 提供**，源码包 `DesktopPet_Source_v*.zip` 不含这两套资源。
- `build.ps1` 只负责编译与同步 exe/dll，**不会复制 `assets\`**。单独解压源码包构建出的程序没有内置方块与场景，需要先从发布包取回 `assets\` 放到程序目录，才能获得完整的内置场景体验。

---

## 本地数据与配置路径

- **桌宠主配置**：`%LOCALAPPDATA%\DesktopPet\desktop-pet.json`（含 `.bak` 自动备份）
- **独立 AI 接口配置（可选）**：`%LOCALAPPDATA%\DesktopPet\ai-config.json`（结构与工具箱 `portrait-ai.json` 兼容，支持 `url`、`model`、`api_key` 或 DPAPI 加密字段 `secret`）

---

## 后续修订与开发注意事项

1. **命名空间现状**：为保持从原项目平滑迁移，C# 代码暂保留 `NeteaseToolbox` / `NeteaseToolbox.Wpf` 命名空间，程序集输出名已独立为 `DesktopPet`。后续如需重构命名空间，需同步修改 `App.xaml`、`SettingsWindow.xaml`、`DesktopPetView.xaml`、`DesktopPetWindow.xaml` 的 `x:Class` 与 `DesktopPet.csproj` 的 `StartupObject`。
2. **编译后请务必运行 `build.ps1`**：直接 `dotnet build` 只会输出到 `bin\x64\Release\`，不会自动同步根目录 `DesktopPet.exe` 或修正文件完整性级别（Low 权限会导致运行时异常）。
3. **保持低耦合边界**：请勿引入对「网易云工具箱」主进程或源码的强依赖；如需扩展联动能力，优先通过 SMTC、本地只读配置或轻量命名事件实现。
