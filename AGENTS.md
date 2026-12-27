# DeskCraft 项目规则（跨工具共享）

> 本文件是 Antigravity / Qoder / WorkBuddy 三个工具共享的唯一规则源。
> 三个工具都打开 `<项目根目录>` 这个文件夹，
> 就会自动读到同一份规则。改规则只改这里，不要复制出第二份。

## 项目概况

- 项目名称：DeskCraft（MC 3D 桌宠与微缩生态箱）
- 技术栈：C# / WPF / .NET Framework 4.8 / x64
- 正式发布文件：`DeskCraft.exe`（项目根目录那一个，唯一正式版）

## 常用命令

- 构建并发布：在项目目录运行 `powershell -NoProfile -ExecutionPolicy Bypass -File build.ps1`
  （它会自动 `dotnet build`、关闭正在运行的桌宠、把新 exe 覆盖到根目录）
- 单独构建：`dotnet build DesktopPet.csproj -c Release -p:Platform=x64`
- 版本号位置：`DesktopPet.csproj` 里的 `Version` / `AssemblyVersion` / `FileVersion` / `ProductVersion` **四处必须一起改**
- 回滚基线：`git log --oneline` 看历史，`git diff` 看未提交改动；每次发布后提交一次，提交信息写清版本号与验证结果

## 发布与备份约定

- 改功能/修 bug 前，先把当前能用的 `DeskCraft.exe` 备份到 `backups\`，文件名含版本号和时间。
- 每次成功发布后，`backups\` 里**只保留最近两份** exe，更旧的删除。
- **普通 bug 修复例外**：从开始修到用户明确说"修好了"之前，`backups\` 冻结——不新增、不删除、不清理，每轮构建直接覆盖根目录 exe。修完再恢复备份和清理。
- 判断不准是修复还是新功能时，按修复处理：先冻结备份，等用户确认。
- 每次实际发布都必须递增版本号（语义化：修复涨补丁号，新功能涨次版本号），四处版本号一起改，不能倒退或重复。动手前先读 exe 属性和备份文件的实际版本，以最高者为基准往上加，不要信旧对话里的数字。
- 发布后确认：根目录只有一个正式 `DeskCraft.exe`，版本号已递增，备份可恢复。

## Handoff 更新日志约定

- `handoff.md` 是持续维护的交接与更新日志主文档，**原地增量追加**，不另起新版本号文件。
- 功能/大版本更新：发布后在 `handoff.md` 顶部状态栏更新版本号和备份信息，并在更新日志区增量追加本次功能和关键改动文件。
- Bug 修复：仅在有必要记录（关键踩坑/架构影响）时做最小修改；无需记录就不改，节约额度。

## 任务反馈约定

- 耗时任务要在界面显示开始、完成或失败反馈；部分失败要明确标出，不能当全部完成。
- 错误信息在界面可见，并保留可查看的消息记录；后台日志只能补充，不能是唯一反馈途径。

## 防打架约定（三个工具共用同一目录时必读）

本项目**已是 git 仓库**（2026-12-06 初始化，首个提交 `c33ef96` 为 v1.9.0.5 基线）。
`bin/` `obj/` `logs/` `backups/` `*.zip` `__srctest/` 已在 `.gitignore` 中忽略，不要提交。
git 只作**回滚与留痕**，仍然靠以下规矩防两个工具互相覆盖：

- **一次只让一个 agent 写代码**。同一时刻只能有一个工具在改源码。换工具前，先让前一个停下，别两个一起改同一批文件。
- **动共享文件前先抢锁**。要改 `DeskCraft.exe`、`backups\`、`handoff.md` 这些所有工具都会碰的文件，先抢全局锁，做完立刻释放：
  - 抢锁：`powershell -NoProfile -ExecutionPolicy Bypass -File resource-lock.ps1 acquire -Name desktoppet-release -Agent <你的名字> -WaitSec 120`
  - 释放：`powershell -NoProfile -ExecutionPolicy Bypass -File resource-lock.ps1 release -Name desktoppet-release -Agent <你的名字>`
  - `<你的名字>` 用 `qoder` / `antigravity` / `workbuddy` 这种，谁抢的谁才能释放。
- **看到锁文件就停手**。抢不到锁说明别的工具正在动，等它释放，不要删锁、不要硬改。
- **改代码前后留痕**。在 `handoff.md` 追加一行：谁、什么时候、改了什么、验证结果。别只靠对话传递。

## 代码模块化与拆分约定

- **单文件体积控制**：新功能尽量控制单文件在 800 行以内；超过 1500 行的核心类原则上不再继续堆入新职责。
- **渐进拆分、拒绝大停工重写**：强共享状态的大类（渲染器、窗体、视图）优先用 C# `partial class` 按职责拆分为多个文件（零外部改动、零性能损耗）；无状态复用逻辑（如贴图解码与首帧裁剪、方块材质分类）统一收口到单一底层方法或工具类，杜绝同类逻辑多处复制。
- **渲染器职责边界**：`MinecraftSkinRenderer` 按 `主干与动作 / 贴图与材质 / 场景缓存与光照 / 基岩模型与皮肤 / 光栅化` 五块保持边界清晰，后续新增方块、光照或动画按职责落到对应文件。

## 防错红线（踩过的坑写在这里）

- 不要在没有备份的情况下覆盖正在使用的正式 exe。
- 不要同时运行两个构建（`build.ps1` 会强制关闭 DeskCraft 进程，两个一起跑会互相踩）。
- WPF UI 文本禁止使用系统 Emoji（.NET Framework 4.8 WPF 会退化为黑白轮廓）；图标使用 `assets\ui\` 嵌入 PNG 或原生矢量/圆点，快捷菜单列表统一经 `StripEmoji` 过滤。
