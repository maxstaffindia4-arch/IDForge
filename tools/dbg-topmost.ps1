Add-Type @"
using System;using System.Runtime.InteropServices;
public class MT{
 [DllImport("user32.dll")]public static extern bool SetWindowPos(IntPtr h,IntPtr ins,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
}
"@
$p=Get-Process IDForge | Select-Object -First 1
# HWND_TOPMOST=-1, flags: NOSIZE|NOMOVE|NOACTIVATE = 0x1|0x2|0x10 = 0x13
[MT]::SetWindowPos([IntPtr]$p.MainWindowHandle,[IntPtr](-1),0,0,0,0,0x13)|Out-Null
[MT]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 500
