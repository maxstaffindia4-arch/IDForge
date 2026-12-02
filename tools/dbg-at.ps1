param([int]$X,[int]$Y)
Add-Type @"
using System;using System.Runtime.InteropServices;
public class MA2{
 [StructLayout(LayoutKind.Sequential)]public struct PT{public int x,y;}
 [DllImport("user32.dll")]public static extern IntPtr WindowFromPoint(PT p);
 [DllImport("user32.dll")]public static extern int GetClassName(IntPtr h,System.Text.StringBuilder s,int n);
 [DllImport("user32.dll")]public static extern int GetWindowText(IntPtr h,System.Text.StringBuilder s,int n);
}
"@
$pp=New-Object MA2+PT;$pp.x=$X;$pp.y=$Y
$h=[MA2]::WindowFromPoint($pp)
$c=New-Object System.Text.StringBuilder 256;$t=New-Object System.Text.StringBuilder 256
[MA2]::GetClassName($h,$c,256)|Out-Null;[MA2]::GetWindowText($h,$t,256)|Out-Null
Write-Host "at $X,$Y : class=$c title='$t'"
