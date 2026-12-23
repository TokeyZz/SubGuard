# SubGuard 后续规划 (Roadmap)

## 1. 潜水艇产物记录与金币收益统计 ✅ 已完成（v1.2.0.0）
- **目标**：自动记录每次收艇获得的产物明细，并自动折算为等价金币（Gil），汇总查看总收益、日均收益、各艇表现与产物 Top 榜。
- **已实现**：
  - 游戏内 `SubGuard` 插件在部队工房内高频读取 `Submersible.Data[i].GatheredData`，无论手动收艇还是 `AutoRetainer` 极速自动收艇都能按 `(CID, Slot, ReturnTime)` 去重精准记录，并附带航线字母（如 `O-J`），写入共享 `loot_history.json`。
  - 折算定价：沉船首饰等不可上板子卖店品直接按 Lumina `Item.PriceLow`（NPC 回收价）即时折算；可交易材料自动对接 Universalis 国服 API（默认角色本服，支持手动指定服务器或大区）查板子价，并保留 NPC 卖店保底价。
  - 游戏内 `/sg` 面板与桌面端 `SubGuardManager.exe` 均新增 **「收益统计」** 页，支持 `全部 / 今天 / 近 7 天 / 近 30 天` 筛选、一键刷新板子价与清空历史记录。

## 2. 桌面端自动更新（`SubGuardManager.exe`） ✅ 已完成（v1.1.0.0）
- **目标**：桌面端启动或定时检查 GitHub Releases 最新版本，支持开关控制、手动检查更新与一键静默覆盖升级。
- **已实现**：
  - `SubGuardManager.csproj` / `SubGuardSetup.csproj` 统一维护版本号（`v1.1.0.0`），`UpdateService` 优先走 GitHub Releases API 并在触发限流时自动回退无限制重定向解析。
  - 「托盘、更新与日志」页新增「自动检查桌面端更新」独立开关（关闭后完全不主动联网）、手动检查更新按钮、更新日志预览、下载进度条与「一键更新」。
  - `SubGuardManager-Setup.exe` 新增 `--silent --dir <目录> --wait-pid <PID>` 静默覆盖升级模式，下载校验通过后自动平滑替换原目录主程序并重启。

## 3. 识别并标记“被他人 / 外部收过的潜水艇” ✅ 已完成（v1.3.0.0）
- **目标**：当部队中其他人（或自己在其他设备/未开插件时）提前把已归航的潜水艇收走并重派后，本机再次进入工房同步时能够自动识别并打上醒目标记，避免收益统计中出现“收完了但没数据”的疑惑。
- **已实现**：
  - **自动判定**：`ScanWorkshopMemory()` 在对比前先同步扫描产物，若某槽位从「已过期的旧归航时间」直接跳变为「未来的新归航时间」，且本机 `loot_history.json` 中无对应旧 `VoyageKey` 记录、且 `AutoRetainer` 未在本机操作，自动判定为**他人/外部已收**；下一次本机正常收完后自动清除卡片标记。
  - **数据记录与统计隔离**：在 `loot_history.json` 写入带 `CollectedExternally = true` 的记录（不计入均趟收益分母），并在 `state.json` 同步保存 `ExternalCollectedReturnTime` / `ExternalCollectedDetectedAtUnix`。
  - **双端展示**：游戏内 `/sg` 与桌面端 `SubGuardManager` 的舰队概览卡片、收益流水与 KPI 汇总均展示醒目的 **`他人/外部已收`** 琥珀徽章与悬停详情，并输出聊天框提醒。

## 4. 按收艇次数收益走势曲线与对比表 ✅ 已完成（v1.4.0.0）
- **目标**：取消按自然日细分切页，双端统一全景展示坐标走势曲线图与 6 列每次变化对比表（较上次 & 较近 5 次均值涨跌）。

## 5. 一键 A 游精简模式 ✅ 已完成（v1.5.0.0）
- **目标**：开启后自动备份 Dalamud 三层插件开关状态（`DefaultProfile`/`SavedProfiles`、`installedPlugins` 清单与 `DevPluginLoadLocations`/`DevPluginSettings`），仅保留收艇必需的 4 个核心插件及自定义额外白名单，大幅加速冷启动并防无关插件报错；关闭时按项精准还原，不覆盖 A 游期间卫月与插件更新。
