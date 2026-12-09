param(
    [string]$DailyColdStartTime = "08:30",     # 每天定时冷启动时间（24小时制 HH:mm）
    [switch]$SkipDailyColdStart,               # 加上此参数则只装“右下角提醒”，不装“每天定时冷启动”
    [int]$ReminderIntervalMinutes = 5,         # 未启动游戏时每几分钟静默检查一次归航状态
    [switch]$CreateDesktopShortcut             # 是否顺便在桌面放一个“一键冷启动收艇”快捷方式
)

$ErrorActionPreference = "Stop"

$HiddenVbs     = Join-Path $PSScriptRoot "Run-Hidden.vbs"
$ColdStartPs1  = Join-Path $PSScriptRoot "Start-FF14AutoSub.ps1"
$ReminderPs1   = Join-Path $PSScriptRoot "Watch-SubReminder.ps1"

$principal = New-ScheduledTaskPrincipal -UserId $env:USERNAME -LogonType Interactive -RunLevel Limited
$settings  = New-ScheduledTaskSettingsSet -AllowStartIfOnBatteries -DontStopIfGoingOnBatteries -StartWhenAvailable -MultipleInstances IgnoreNew

# 1. 注册“未开游戏时右下角温和提醒”定时任务（通过 Run-Hidden.vbs 运行，完全无黑框）
$remAction  = New-ScheduledTaskAction -Execute "wscript.exe" -Argument "`"$HiddenVbs`" `"$ReminderPs1`""
$remTrigger = New-ScheduledTaskTrigger -Once -At (Get-Date).AddMinutes(1) `
    -RepetitionInterval (New-TimeSpan -Minutes $ReminderIntervalMinutes) `
    -RepetitionDuration (New-TimeSpan -Days 3650)

Register-ScheduledTask -TaskName "FF14-SubGuard-Reminder" `
    -Action $remAction `
    -Trigger $remTrigger `
    -Principal $principal `
    -Settings $settings `
    -Description "未启动 FF14 时定时静默检查潜水艇归航，通过右下角非强制 Toast 提醒。" `
    -Force | Out-Null

Write-Output "[OK] 已注册后台提醒任务：FF14-SubGuard-Reminder（每 $ReminderIntervalMinutes 分钟静默检查，不抢焦点）"

# 2. 注册“每天定时冷启动自动收艇”任务
if (-not $SkipDailyColdStart) {
    $csAction  = New-ScheduledTaskAction -Execute "wscript.exe" -Argument "`"$HiddenVbs`" `"$ColdStartPs1`""
    $csTrigger = New-ScheduledTaskTrigger -Daily -At $DailyColdStartTime

    Register-ScheduledTask -TaskName "FF14-SubGuard-DailyColdStart" `
        -Action $csAction `
        -Trigger $csTrigger `
        -Principal $principal `
        -Settings $settings `
        -Description "每天定时冷启动 XIVLauncherCN 自动登录并点击启动游戏完成收艇。" `
        -Force | Out-Null

    Write-Output "[OK] 已注册每日冷启动任务：FF14-SubGuard-DailyColdStart（每天 $DailyColdStartTime）"
}

# 3. 创建快捷方式（放一份在项目目录，可选放桌面）
$sh = New-Object -ComObject WScript.Shell
$localLnk = Join-Path $PSScriptRoot "一键冷启动收艇.lnk"
$sc = $sh.CreateShortcut($localLnk)
$sc.TargetPath = "wscript.exe"
$sc.Arguments  = "`"$HiddenVbs`" `"$ColdStartPs1`""
$sc.WorkingDirectory = $PSScriptRoot
$sc.IconLocation = "E:\weiyue\lanweiyue\XIVLauncherCN.exe,0"
$sc.Save()
Write-Output "[OK] 已生成快捷方式：$localLnk"

$skipPs1  = Join-Path $PSScriptRoot "Skip-NextAutoColdStart.ps1"
$skipLnk  = Join-Path $PSScriptRoot "跳过本轮自动冷启动.lnk"
$sc2 = $sh.CreateShortcut($skipLnk)
$sc2.TargetPath = "wscript.exe"
$sc2.Arguments  = "`"$HiddenVbs`" `"$skipPs1`""
$sc2.WorkingDirectory = $PSScriptRoot
$sc2.IconLocation = "shell32.dll,131"
$sc2.Save()
Write-Output "[OK] 已生成快捷方式：$skipLnk"

if ($CreateDesktopShortcut) {
    $deskLnk = Join-Path ([Environment]::GetFolderPath("Desktop")) "FF14一键冷启动收艇.lnk"
    Copy-Item -Path $localLnk -Destination $deskLnk -Force
    Write-Output "[OK] 已复制快捷方式到桌面：$deskLnk"
}
