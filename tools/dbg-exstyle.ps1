$ErrorActionPreference='Stop'
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public struct LLPT2{public int X,Y;}
public static class ES {
 [DllImport("user32.dll")] public static extern int GetWindowLong(IntPtr h,int i);
 [DllImport("user32.dll",SetLastError=true)] public static extern int SetWindowLong(IntPtr h,int i,int v);
 [DllImport("user32.dll",SetLastError=true,EntryPoint="SetWindowLongPtr")] public static extern IntPtr SetWindowLongPtr64(IntPtr h,int i,IntPtr v);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr ins,int x,int y,int cx,int cy,uint f);
 [DllImport("user32.dll")] public static extern bool DestroyWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(LLPT2 p);
}
'@
Add-Type -AssemblyName System.Drawing
foreach($h in @([IntPtr]133474)){
  $ex=[ES]::GetWindowLong($h,-20)
  Write-Host ("hwnd={0} exstyle=0x{1:X8}" -f $h,$ex)
  $new=$ex -bor 0x00080020   # WS_EX_LAYERED | WS_EX_TRANSPARENT
  $r1=[ES]::SetWindowLong($h,-20,$new)
  Write-Host "setwindowlong ret=$r1 err=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
  [ES]::SetWindowPos($h,[IntPtr]::Zero,0,0,0,0,0x0020 -bor 0x0001 -bor 0x0002 -bor 0x0010)|Out-Null # FRAMECHANGED|NOSIZE|NOMOVE|NOACTIVATE
  Start-Sleep -Milliseconds 300
  $pt=New-Object LLPT2; $pt.X=456; $pt.Y=366
  $wh=[ES]::WindowFromPoint($pt)
  Write-Host "windowfrompoint now: $wh"
}
