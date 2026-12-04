Add-Type -AssemblyName System.Windows.Forms
Add-Type @"
using System;using System.Runtime.InteropServices;
public class F{[DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);[DllImport("user32.dll")]public static extern bool ShowWindow(IntPtr h,int c);}
"@
$proc=Get-Process IDForge | Select-Object -First 1
[F]::ShowWindow($proc.MainWindowHandle,9)|Out-Null
[F]::SetForegroundWindow($proc.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 500
[System.Windows.Forms.SendKeys]::SendWait('^3')
Start-Sleep -Milliseconds 2000
' sent ctrl+3'
