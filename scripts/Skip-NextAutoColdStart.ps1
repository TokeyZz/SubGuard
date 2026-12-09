$ErrorActionPreference = "SilentlyContinue"

$SubGuardDir = Join-Path $env:APPDATA "XIVLauncherCN\pluginConfigs\SubGuard"
$ToastState  = Join-Path $SubGuardDir "toast_state.json"

function Send-SkipToast([string]$Title, [string]$Body) {
    [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
    [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null
    $t = [System.Security.SecurityElement]::Escape($Title)
    $b = [System.Security.SecurityElement]::Escape($Body)
    $xmlStr = "<toast duration='short'><visual><binding template='ToastGeneric'><text>$t</text><text>$b</text></binding></visual><audio silent='true'/></toast>"
    $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
    $xml.LoadXml($xmlStr)
    $toast = New-Object Windows.UI.Notifications.ToastNotification $xml
    $appId = "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe"
    [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId).Show($toast)
}

if (Test-Path $ToastState) {
    $ts = Get-Content $ToastState -Raw -Encoding UTF8 | ConvertFrom-Json
    @{
        LastSignature     = [string]$ts.LastSignature
        FirstNotifiedUnix = [long]$ts.FirstNotifiedUnix
        LastNotifiedUnix  = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
        AutoLaunched      = [bool]$ts.AutoLaunched
        Skipped           = $true
    } | ConvertTo-Json | Set-Content -Path $ToastState -Encoding UTF8
    Send-SkipToast "FF14 已取消本轮自动冷启动" "本批归航潜水艇不再在 30 分钟后自动拉起游戏（下批新归航会恢复正常）。"
} else {
    Send-SkipToast "FF14 暂无待执行的自动冷启动" "当前没有正在倒计时的离线归航提醒。"
}
