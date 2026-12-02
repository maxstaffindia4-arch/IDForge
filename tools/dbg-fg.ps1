Add-Type @"
using System;using System.Runtime.InteropServices;
public class MF{
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")]public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")]public static extern bool AttachThreadInput(uint a,uint b,bool f);
 [DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int c);
 [DllImport("kernel32.dll")]public static extern uint GetCurrentThreadId();
}
"@
$p=Get-Process IDForge | Select-Object -First 1
$h=[IntPtr]$p.MainWindowHandle
$fg=[MF]::GetForegroundWindow()
$fgpid=0;$fgthread=[MF]::GetWindowThreadProcessId($fg,[ref]$fgpid)
$cur=[MF]::GetCurrentThreadId()
$appthread=[MF]::GetWindowThreadProcessId($h,[ref]([uint32]$ap=0))
Write-Host "fgthread=$fgthread cur=$cur appthread=$appthread"
[MF]::AttachThreadInput($cur,$fgthread,$true)|Out-Null
[MF]::ShowWindow($h,9)|Out-Null
$ok=[MF]::SetForegroundWindow($h)
[MF]::AttachThreadInput($cur,$fgthread,$false)|Out-Null
Start-Sleep -Milliseconds 400
$fg2=[MF]::GetForegroundWindow();$fp2=0;[MF]::GetWindowThreadProcessId($fg2,[ref]$fp2)|Out-Null
Write-Host "setfg=$ok now fg pid=$fp2"
