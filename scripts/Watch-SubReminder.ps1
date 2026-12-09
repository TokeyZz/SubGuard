param(
    [int]$AutoLaunchAfterMinutes = 30, # 未启动游戏时：首次提醒后多少分钟未上线/未取消，自动冷启动收艇（0 = 关闭自动冷启动）
    [int]$RepeatMinutes = 0,           # 0 = 同一批归航只提醒一次不打扰；填如 180 表示每 3 小时温和复提一次
    [switch]$Silent,                   # 勾选则完全静音弹窗（仅右下角滑入通知）
    [switch]$TestToast                 # 立即发送一条测试右下角通知（不抢焦点）
)

$ErrorActionPreference = "SilentlyContinue"

$SubGuardDir   = Join-Path $env:APPDATA "XIVLauncherCN\pluginConfigs\SubGuard"
$StateFile     = Join-Path $SubGuardDir "state.json"
$ArConfigFile  = Join-Path $env:APPDATA "XIVLauncherCN\pluginConfigs\AutoRetainer\DefaultConfig.json"
$ToastState    = Join-Path $SubGuardDir "toast_state.json"
$ColdStartPs1  = Join-Path $PSScriptRoot "Start-FF14AutoSub.ps1"

function Send-DesktopToast([string]$Title, [string]$Line1, [string]$Line2) {
    [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
    [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null

    $t  = [System.Security.SecurityElement]::Escape($Title)
    $l1 = [System.Security.SecurityElement]::Escape($Line1)
    $l2 = [System.Security.SecurityElement]::Escape($Line2)
    $audioXml = if ($Silent) { '<audio silent="true"/>' } else { '<audio src="ms-winsoundevent:Notification.Default"/>' }

    # 标准普通 Toast：不抢键盘鼠标焦点、不弹模态窗；玩全屏游戏时自动服从 Windows 专注助手静默进通知中心
    $xmlStr = @"
<toast duration="short">
  <visual>
    <binding template="ToastGeneric">
      <text>$t</text>
      <text>$l1</text>
      <text>$l2</text>
    </binding>
  </visual>
  $audioXml
</toast>
"@
    $xml = New-Object Windows.Data.Xml.Dom.XmlDocument
    $xml.LoadXml($xmlStr)
    $toast = New-Object Windows.UI.Notifications.ToastNotification $xml
    $appId = "{1AC14E77-02E7-4E5D-B744-2EB1AE5198B7}\WindowsPowerShell\v1.0\powershell.exe"
    [Windows.UI.Notifications.ToastNotificationManager]::CreateToastNotifier($appId).Show($toast)
}

function Save-ToastState($Obj) {
    New-Item -ItemType Directory -Force -Path $SubGuardDir | Out-Null
    $Obj | ConvertTo-Json | Set-Content -Path $ToastState -Encoding UTF8
}

if ($TestToast) {
    Send-DesktopToast `
        "FF14 潜水艇归航提醒（测试）" `
        "有 4 艘潜水艇已归航：潜水艇-1、潜水艇-2、潜水艇-3、潜水艇-4" `
        "${AutoLaunchAfterMinutes} 分钟后若未上线或未取消，将自动冷启动收艇（此通知不抢焦点）。"
    Write-Output "已发送测试右下角通知。"
    exit 0
}

# 游戏正在运行时直接静默退出（游戏内由 SubGuard 的不点不取消弹窗 + 30 分钟超时自动收艇接管）
if (Get-Process -Name "ffxiv_dx11" -ErrorAction SilentlyContinue) {
    exit 0
}

$nowUnix = [DateTimeOffset]::UtcNow.ToUnixTimeSeconds()
$readyMap = @{} # key: "charKey:slot" -> @{ Char; Sub; ReturnTime }

# 1. 优先读取 SubGuard 写入的实时状态
if (Test-Path $StateFile) {
    try {
        $data = Get-Content $StateFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -ne $data -and $null -ne $data.Characters) {
            foreach ($prop in $data.Characters.PSObject.Properties) {
                $charKey = $prop.Name
                $ch = $prop.Value
                $charName = if ($ch.Name) { $ch.Name } else { $charKey }
                foreach ($sub in $ch.Submarines) {
                    if ($sub.ReturnTime -gt 0 -and $sub.ReturnTime -le $nowUnix) {
                        $k = "${charKey}:$($sub.Slot)"
                        $readyMap[$k] = @{
                            Char       = $charName
                            Sub        = if ($sub.Name) { $sub.Name } else { "潜水艇 #$($sub.Slot + 1)" }
                            ReturnTime = [long]$sub.ReturnTime
                        }
                    }
                }
            }
        }
    } catch {}
}

# 2. 兜底补充读取 AutoRetainer 离线数据（若存在且 SubGuard 尚未覆盖）
if (Test-Path $ArConfigFile) {
    try {
        $ar = Get-Content $ArConfigFile -Raw -Encoding UTF8 | ConvertFrom-Json
        if ($null -ne $ar -and $null -ne $ar.OfflineData) {
            foreach ($ch in $ar.OfflineData) {
                if (-not $ch.CID -or -not $ch.OfflineSubmarineData) { continue }
                $charKey = [string]$ch.CID
                $charName = if ($ch.Name) { $ch.Name } else { $charKey }
                $slot = 0
                foreach ($sub in $ch.OfflineSubmarineData) {
                    $k = "${charKey}:${slot}"
                    if (-not $readyMap.ContainsKey($k) -and $sub.ReturnTime -gt 0 -and $sub.ReturnTime -le $nowUnix) {
                        $readyMap[$k] = @{
                            Char       = $charName
                            Sub        = if ($sub.Name) { $sub.Name } else { "潜水艇 #$($slot + 1)" }
                            ReturnTime = [long]$sub.ReturnTime
                        }
                    }
                    $slot++
                }
            }
        }
    } catch {}
}

if ($readyMap.Count -eq 0) {
    exit 0
}

# 计算当前归航批次签名
$sigParts  = $readyMap.Keys | Sort-Object | ForEach-Object { "${_}:$($readyMap[$_].ReturnTime)" }
$signature = ($sigParts -join "|")

$prevSig          = ""
$prevFirstTime    = 0L
$prevLastTime     = 0L
$prevAutoLaunched = $false
$prevSkipped      = $false

if (Test-Path $ToastState) {
    try {
        $ts = Get-Content $ToastState -Raw -Encoding UTF8 | ConvertFrom-Json
        $prevSig          = [string]$ts.LastSignature
        $prevFirstTime    = if ($ts.FirstNotifiedUnix) { [long]$ts.FirstNotifiedUnix } else { [long]$ts.LastNotifiedUnix }
        $prevLastTime     = [long]$ts.LastNotifiedUnix
        $prevAutoLaunched = [bool]$ts.AutoLaunched
        $prevSkipped      = [bool]$ts.Skipped
    } catch {}
}

$names = ($readyMap.Values | ForEach-Object { $_.Sub } | Select-Object -First 4) -join "、"
if ($readyMap.Count -gt 4) { $names += " 等" }

# 情况 A：新一批归航，首次提醒并开始 30 分钟倒计时
if ($signature -ne $prevSig) {
    $line2 = if ($AutoLaunchAfterMinutes -gt 0) {
        "${AutoLaunchAfterMinutes} 分钟内若未上线或未跳过，将自动冷启动收艇。"
    } else {
        "当前未运行 FF14，空了可点冷启动或上线一键收艇。"
    }

    Send-DesktopToast "FF14 潜水艇已归航（共 $($readyMap.Count) 艘）" "已返回：$names" $line2

    Save-ToastState @{
        LastSignature     = $signature
        FirstNotifiedUnix = $nowUnix
        LastNotifiedUnix  = $nowUnix
        AutoLaunched      = $false
        Skipped           = $false
    }
    exit 0
}

# 情况 B：同一批归航，已满 30 分钟未上线且未跳过且尚未触发过冷启动 -> 自动冷启动收艇！
if ($AutoLaunchAfterMinutes -gt 0 -and (-not $prevAutoLaunched) -and (-not $prevSkipped)) {
    if (($nowUnix - $prevFirstTime) -ge ($AutoLaunchAfterMinutes * 60)) {
        # 先落盘标记 AutoLaunched = $true，防止并发或下一次 5 分钟轮询重复拉起
        Save-ToastState @{
            LastSignature     = $signature
            FirstNotifiedUnix = $prevFirstTime
            LastNotifiedUnix  = $nowUnix
            AutoLaunched      = $true
            Skipped           = $false
        }

        Send-DesktopToast `
            "FF14 正在自动冷启动收艇" `
            "已满 ${AutoLaunchAfterMinutes} 分钟未处理归航潜水艇（$names）" `
            "正在自动启动游戏收艇，收完后将自动退出。"

        if (Test-Path $ColdStartPs1) {
            & $ColdStartPs1
        }
        exit 0
    }
}

# 情况 C：可选复提（默认 RepeatMinutes = 0 不重复打扰）
if ($RepeatMinutes -gt 0 -and ($nowUnix - $prevLastTime) -ge ($RepeatMinutes * 60)) {
    Send-DesktopToast "FF14 潜水艇仍待收取（共 $($readyMap.Count) 艘）" "已返回：$names" "可手动上线或双击冷启动快捷方式一键收艇。"
    Save-ToastState @{
        LastSignature     = $signature
        FirstNotifiedUnix = $prevFirstTime
        LastNotifiedUnix  = $nowUnix
        AutoLaunched      = $prevAutoLaunched
        Skipped           = $prevSkipped
    }
}
