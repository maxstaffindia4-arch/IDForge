Add-Type @"
using System;using System.Runtime.InteropServices;using System.Text;
public class W{
 [StructLayout(LayoutKind.Sequential)]public struct PT{public int x,y;}
 [DllImport("user32.dll")]public static extern IntPtr WindowFromPoint(PT p);
 [DllImport("user32.dll")]public static extern int GetClassName(IntPtr h,StringBuilder s,int n);
 [DllImport("user32.dll")]public static extern int GetWindowText(IntPtr h,StringBuilder s,int n);
}
"@
foreach($pt in @(@(1285,849),@(700,55))){
  $pp=New-Object W+PT;$pp.x=$pt[0];$pp.y=$pt[1]
  $h=[W]::WindowFromPoint($pp)
  $c=New-Object System.Text.StringBuilder 256;$t=New-Object System.Text.StringBuilder 256
  [W]::GetClassName($h,$c,256)|Out-Null;[W]::GetWindowText($h,$t,256)|Out-Null
  Write-Host ("point {0},{1}: hwnd={2} class={3} title='{4}'" -f $pt[0],$pt[1],$h,$c,$t)
}
