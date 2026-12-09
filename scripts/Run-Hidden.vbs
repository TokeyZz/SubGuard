' 静默运行 PowerShell 脚本（窗口模式 0 = 完全隐藏，绝不闪烁黑框打断全屏游戏）
Dim args, scriptPath, i, cmd
If WScript.Arguments.Count < 1 Then WScript.Quit 1
scriptPath = WScript.Arguments(0)
cmd = "powershell.exe -NoProfile -ExecutionPolicy Bypass -WindowStyle Hidden -File """ & scriptPath & """"
For i = 1 To WScript.Arguments.Count - 1
    cmd = cmd & " """ & WScript.Arguments(i) & """"
Next
CreateObject("WScript.Shell").Run cmd, 0, False
