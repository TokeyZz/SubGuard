param(
    [string]$LauncherPath = "E:\weiyue\lanweiyue\XIVLauncherCN.exe",
    [string]$AccountArg = "",          # 单号留空；多号可填 "账号名|Sdo" 或 "账号名|WeGame"
    [int]$TimeoutSeconds = 300,        # 放宽到 5 分钟，兼容启动器自更新下载+重启流程
    [switch]$SilentToast
)

$ErrorActionPreference = "Stop"

$ConfigDir = Join-Path $env:APPDATA "XIVLauncherCN\pluginConfigs\SubGuard"
$FlagFile  = Join-Path $ConfigDir "coldstart.flag"
$LogFile   = Join-Path $PSScriptRoot "ff14_coldstart.log"

function Write-Log([string]$Msg) {
    $line = "[$(Get-Date -Format 'yyyy-MM-dd HH:mm:ss')] $Msg"
    Write-Output $line
    try { Add-Content -Path $LogFile -Value $line -Encoding UTF8 } catch {}
}

function Send-GentleToast([string]$Title, [string]$Body) {
    try {
        [Windows.UI.Notifications.ToastNotificationManager, Windows.UI.Notifications, ContentType = WindowsRuntime] | Out-Null
        [Windows.Data.Xml.Dom.XmlDocument, Windows.Data.Xml.Dom.XmlDocument, ContentType = WindowsRuntime] | Out-Null

        $escTitle = [System.Security.SecurityElement]::Escape($Title)
        $escBody  = [System.Security.SecurityElement]::Escape($Body)
        $audioXml = if ($SilentToast) { '<audio silent="true"/>' } else { '<audio src="ms-winsoundevent:Notification.Default"/>' }

        $xmlStr = @"
<toast>
  <visual>
    <binding template="ToastGeneric">
      <text>$escTitle</text>
      <text>$escBody</text>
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
    } catch {
        Write-Log "发送桌面通知失败：$($_.Exception.Message)"
    }
}

function Clear-ColdStartFlag {
    if (Test-Path $FlagFile) {
        Remove-Item -Path $FlagFile -Force -ErrorAction SilentlyContinue
    }
}

# 通用按钮查找：同时兼容直接 Content="文字" 的 Button，以及内部嵌套 TextBlock 的 Button
function Find-ButtonByText($Window, [string]$Label, $Walker) {
    $btnCond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Button)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Label))
    )
    $directBtn = $Window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $btnCond)
    if ($null -ne $directBtn) {
        return $directBtn
    }

    $txtCond = New-Object System.Windows.Automation.AndCondition(
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::ControlTypeProperty, [System.Windows.Automation.ControlType]::Text)),
        (New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::NameProperty, $Label))
    )
    $txtNode = $Window.FindFirst([System.Windows.Automation.TreeScope]::Descendants, $txtCond)
    if ($null -eq $txtNode) {
        return $null
    }

    $cur = $txtNode
    while ($null -ne $cur -and $cur.Current.ControlType -ne [System.Windows.Automation.ControlType]::Button) {
        $cur = $Walker.GetParent($cur)
    }
    return $cur
}

# 1. 如果游戏已经在运行，不重复冷启动
if (Get-Process -Name "ffxiv_dx11" -ErrorAction SilentlyContinue) {
    Write-Log "检测到 ffxiv_dx11 已在运行，跳过冷启动。"
    exit 0
}

if (-not (Test-Path $LauncherPath)) {
    Write-Log "错误：找不到启动器 $LauncherPath"
    Send-GentleToast "FF14 冷启动失败" "找不到启动器：$LauncherPath"
    exit 1
}

# 2. 写入冷启动标记，让游戏内的 SubGuard 区分“定时冷启动”与“平时手动游玩”
New-Item -ItemType Directory -Force -Path $ConfigDir | Out-Null
Set-Content -Path $FlagFile -Value ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds().ToString()) -Encoding UTF8
Write-Log "已写入冷启动标记：$FlagFile"

Add-Type -AssemblyName UIAutomationClient
Add-Type -AssemblyName UIAutomationTypes

# 3. 拉起 XIVLauncherCN
$xlProc = Get-Process -Name "XIVLauncherCN" -ErrorAction SilentlyContinue | Select-Object -First 1
if (-not $xlProc) {
    Write-Log "正在启动 XIVLauncherCN ($LauncherPath)..."
    if ([string]::IsNullOrWhiteSpace($AccountArg)) {
        Start-Process -FilePath $LauncherPath | Out-Null
    } else {
        Start-Process -FilePath $LauncherPath -ArgumentList "--account", $AccountArg | Out-Null
    }
}

# 4. 轮询所有 XIVLauncherCN 窗口：
#    - 兼容启动器自更新后的【更新日志】模态弹窗（自动点【确定】让 Velopack 完成安装并重启）
#    - 检测到【更新游戏】时安全中止并温和提示
#    - 检测到【启动游戏】时自动触发点击
$deadline           = (Get-Date).AddSeconds($TimeoutSeconds)
$clickedStartGame   = $false
$changelogClickedAt = [DateTime]::MinValue
$walker             = [System.Windows.Automation.TreeWalker]::ControlViewWalker

while ((Get-Date) -lt $deadline) {
    if (Get-Process -Name "ffxiv_dx11" -ErrorAction SilentlyContinue) {
        Write-Log "检测到 ffxiv_dx11 已成功启动，冷启动脚本完成。"
        exit 0
    }

    $procs = Get-Process -Name "XIVLauncherCN" -ErrorAction SilentlyContinue
    foreach ($p in $procs) {
        try {
            $pidCond = New-Object System.Windows.Automation.PropertyCondition(
                [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $p.Id
            )
            # 使用 FindAll 遍历该进程的所有顶层窗口（主窗口 + 更新日志/提示弹窗）
            $wins = [System.Windows.Automation.AutomationElement]::RootElement.FindAll(
                [System.Windows.Automation.TreeScope]::Children, $pidCond
            )
            if ($null -eq $wins -or $wins.Count -eq 0) { continue }

            foreach ($win in $wins) {
                $winName = $win.Current.Name

                # 4a. 兼容启动器自更新【更新日志】弹窗 (ChangelogWindow: Title="更新日志", Button="确定")
                if ($winName -eq "更新日志" -and ((Get-Date) - $changelogClickedAt).TotalSeconds -ge 5) {
                    $okBtn = Find-ButtonByText $win "确定" $walker
                    if ($null -ne $okBtn -and $okBtn.Current.IsEnabled) {
                        $okBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                        $changelogClickedAt = Get-Date
                        $clickedStartGame = $false
                        # 刷新冷启动标记时间戳，防止启动器自更新耗时较长导致标记过期
                        Set-Content -Path $FlagFile -Value ([DateTimeOffset]::UtcNow.ToUnixTimeSeconds().ToString()) -Encoding UTF8
                        Write-Log "检测到启动器自更新【更新日志】弹窗，已自动点击【确定】，等待启动器安装更新并重启..."
                        continue
                    }
                }

                # 4b. 若按钮显示“更新游戏”，安全中止并温和提示，不盲目点击
                $updBtn = Find-ButtonByText $win "更新游戏" $walker
                if ($null -ne $updBtn) {
                    Write-Log "检测到【更新游戏】按钮，安全中止冷启动。"
                    Clear-ColdStartFlag
                    Send-GentleToast "FF14 冷启动暂停" "启动器提示需要【更新游戏】，已自动跳过本次冷启动。"
                    exit 2
                }

                # 4c. 查找“启动游戏”按钮并触发点击
                if (-not $clickedStartGame) {
                    $startBtn = Find-ButtonByText $win "启动游戏" $walker
                    if ($null -ne $startBtn -and $startBtn.Current.IsEnabled) {
                        $startBtn.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
                        $clickedStartGame = $true
                        Write-Log "已自动触发【启动游戏】按钮，等待 ffxiv_dx11 拉起..."
                    }
                }
            }
        } catch {
            # 界面切换或更新重启瞬间元素可能失效，忽略后继续轮询
        }
    }

    Start-Sleep -Seconds 2
}

Write-Log "超时：在 ${TimeoutSeconds} 秒内未成功拉起 ffxiv_dx11（可能触发了风控/验证码或快速登录凭据已失效）。"
Clear-ColdStartFlag
Send-GentleToast "FF14 冷启动未完成" "超时未拉起游戏（可能需要手动确认登录或游戏更新）。"
exit 3
