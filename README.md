# SubGuard — FF14 潜水艇全自动管家（游戏内插件 + 桌面冷启动管家）

<p align="center">
  <img src="assets/icon.png" width="96" alt="SubGuard Icon" />
</p>

**SubGuard** 是一套专为《最终幻想14》国服（`XIVLauncherCN` / 卫月 Dalamud API 15）打造的部队潜水艇全天候托管方案，由两部分无缝协作：

- **游戏内卫月插件 `SubGuard`**（[plugin/](plugin/)）：游玩时常驻归航提醒、一键回工房自动收艇、收艇产物自动记录与金币收益统计（沉船首饰 NPC 价 + 可交易材料 Universalis 板子价）、自动识别并标记**「他人/外部已收」**潜水艇、国服买青磷水确认框自动点「是」、冷启动自动登录收艇并退游戏、`/sg` 实时配置体检与说明页。
- **Windows 桌面端管家 `SubGuardManager.exe`**（[desktop/](desktop/)）：游戏未启动时极低占用静默常驻（开机待机约 `2 MB` 内存 / `0%` CPU）、不抢焦点右下角软件独立弹窗 + 风铃提示音（无视系统通知静音）、**一键 A 游精简模式**（自动备份并暂禁非必要常规/开发插件，仅留 4 个收艇核心防报错加速启动，回归一键精准还原）、归航弹窗点击或超时自动冷启动 `XIVLauncherCN`、按收艇次数走势曲线与对比表、离线插件配置一键初始化/修复、支持开关控制的 GitHub 自动/手动检查更新与静默覆盖升级。

---

## 快速安装

### 1. 安装游戏内卫月插件（推荐通过自定义插件库一键安装与自动更新）

1. 游戏内输入 `/xlsettings` → **实验性（Experimental）** → **自定义插件库（Custom Plugin Repositories）**；
2. 添加以下插件库地址并保存：
   ```text
   https://raw.githubusercontent.com/TokeyZz/DalamudPlugins/main/repo.json
   ```
3. 输入 `/xlplugins` 搜索 **SubGuard** 安装并启用（同时需安装依赖插件：`Lifestream`、`vnavmesh`、`AutoRetainer`）。
4. 也可在 [Releases](https://github.com/TokeyZz/SubGuard/releases/latest) 手动下载 `SubGuard.dll` / `SubGuard.zip` 放入 `%APPDATA%\XIVLauncherCN\devPlugins\SubGuard\`。

### 2. 安装配套桌面端 `SubGuardManager`

1. 前往 [GitHub Releases](https://github.com/TokeyZz/SubGuard/releases/latest) 下载 **`SubGuardManager-Setup.exe`** 并运行安装（需本机已安装 [.NET 10 Desktop Runtime](https://dotnet.microsoft.com/download/dotnet/10.0)）。
2. 首次在游戏内 `/lifestream` → `House Registration` → `Free Company House` 录入部队房进门与进工房路径，并进一次部队工房打开航行管制面板同步 4 艘艇。
3. 退出 FF14 后，打开桌面端 **「配置体检与修复」** 页，点击 **「一键初始化 / 修复」** 即可自动备份并安全配好 `AutoRetainer` 与 `XIVLauncherCN` 关键项。

---

## 双端配合流程

```text
[未开游戏] SubGuardManager.exe（后台 ~2MB 内存）
   ├── 监控 state.json → 归航弹出不抢焦点浮窗 + 独立轻柔风铃音
   ├── 点击弹窗立即收艇 / 弹窗超时未点 → 写入 coldstart.flag → 拉起 XIVLauncherCN（短期登录态失效时自动点「登录」续期）并自动点击「启动游戏」
   └── 兼容启动器自更新「更新日志」弹窗，检测到「更新游戏」自动安全跳过

[游戏运行中] SubGuard 卫月插件（Dalamud API 15）
   ├── 实时扫描工房内存同步精确归航时间到 state.json，并自动捕获收艇产物写入 loot_history.json（NPC 卖店价 + Universalis 板子价）
   ├── 平时游玩：常驻归航提醒（副本/战斗/过场自动暂隐）→ 一键或超时回工房收艇，收完自动 /ays m d 交还控制权
   ├── 国服买油防卡：仅在工房自动化期间自动确认青磷水「是/否」弹窗
   └── 冷启动模式：识别 coldstart.flag → 标题界面自动登录 → 联动 Lifestream + AutoRetainer 收艇/修理/重派 → 自动安全关闭游戏
```

---

## 游戏内常用命令

| 命令 | 说明 |
| :--- | :--- |
| `/sg` 或 `/subguard` | 打开 / 关闭主控面板（含实时配置体检与使用说明页签） |
| `/sg collect` | 立即一键回部队工房自动收艇，收完交还控制权 |
| `/sg stop` | 急停并关闭 `AutoRetainer` / `Lifestream` 自动化 |
| `/sg test` | 预览游戏内归航常驻提醒弹窗 |

---

## 目录结构

- `plugin/` — Dalamud API 15 游戏内插件源码（`SubGuard.dll`）
- `desktop/` — WPF 现代暗黑风桌面端管家源码（`SubGuardManager.exe`）
- `installer/` — 桌面端向导安装包源码（`SubGuardManager-Setup.exe`）
- `assets/` — 软件与插件库图标资源（`icon.png`）
- `scripts/` — 早期纯 PowerShell 辅助脚本归档
