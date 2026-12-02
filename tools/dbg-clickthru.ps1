param([int]$X,[int]$Y)
Add-Type @"
using System;using System.Runtime.InteropServices;
public class MC{
 [StructLayout(LayoutKind.Sequential)]public struct PT{public int x,y;}
 [DllImport("user32.dll")]public static extern IntPtr WindowFromPoint(PT p);
 [DllImport("user32.dll")]public static extern int GetClassName(IntPtr h,System.Text.StringBuilder s,int n);
 [DllImport("user32.dll")]public static extern int GetWindowLong(IntPtr h,int i);
 [DllImport("user32.dll")]public static extern int SetWindowLong(IntPtr h,int i,int v);
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
}
"@
$pp=New-Object MC+PT;$pp.x=$X;$pp.y=$Y
$h=[MC]::WindowFromPoint($pp)
$c=New-Object System.Text.StringBuilder 256;[MC]::GetClassName($h,$c,256)|Out-Null
Write-Host "at $X,$Y : $c"
if($c -notmatch 'HwndWrapper'){
  $ex=[MC]::GetWindowLong($h,-20)
  [MC]::SetWindowLong($h,-20,($ex -bor 0x80000 -bor 0x20))|Out-Null  # LAYERED|TRANSPARENT
  Write-Host "made click-through"
}
[MC]::SetCursorPos($X,$Y)|Out-Null;Start-Sleep -Milliseconds 150
[MC]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[MC]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
