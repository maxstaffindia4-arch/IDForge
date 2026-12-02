Add-Type -AssemblyName System.Drawing
Add-Type @"
using System;using System.Runtime.InteropServices;
public class MP{
 [DllImport("user32.dll")]public static extern bool GetWindowRect(IntPtr h,out RECT r);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 public struct RECT{public int Left,Top,Right,Bottom;}
}
"@
$p=Get-Process IDForge | Select-Object -First 1
[MP]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null
Start-Sleep -Milliseconds 400
$r=New-Object MP+RECT;[MP]::GetWindowRect([IntPtr]$p.MainWindowHandle,[ref]$r)|Out-Null
$w=$r.Right-$r.Left;$h=$r.Bottom-$r.Top
$bmp=New-Object System.Drawing.Bitmap($w,$h)
$g=[System.Drawing.Graphics]::FromImage($bmp)
$g.CopyFromScreen($r.Left,$r.Top,0,0,$bmp.Size)
# sample a vertical strip at x=500 (inside content area) every 40px
for($y=80;$y -lt $h-20;$y+=40){
  $px=$bmp.GetPixel(500,$y)
  Write-Host ("y={0} rgb({1},{2},{3})" -f $y,$px.R,$px.G,$px.B)
}
$bmp.Save("F:\Web Design\ID Card Tool\docs\redesign\shots\_dbg-860.png")
