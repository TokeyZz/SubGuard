$ErrorActionPreference = "SilentlyContinue"
foreach ($name in @("FF14-SubGuard-Reminder", "FF14-SubGuard-DailyColdStart")) {
    if (Get-ScheduledTask -TaskName $name) {
        Unregister-ScheduledTask -TaskName $name -Confirm:$false
        Write-Output "[OK] 已移除计划任务：$name"
    } else {
        Write-Output "[跳过] 未找到计划任务：$name"
    }
}
