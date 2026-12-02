param([string]$DataDir = "C:\Users\Max\AppData\Local\Temp\idforge-rec-shots-f8f12c77")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Drawing
Add-Type -TypeDefinition @'
using System;using System.Runtime.InteropServices;
public static class PM {
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint m,IntPtr w,IntPtr l);
 [DllImport("user32.dll")] public static extern bool PrintWindow(IntPtr h,IntPtr dc,uint f);
 [DllImport("user32.dll")] public static extern IntPtr GetWindowDC(IntPtr h);
 [DllImport("user32.dll")] public static extern int ReleaseDC(IntPtr h,IntPtr dc);
 [DllImport("gdi32.dll")] public static extern bool BitBlt(IntPtr d,int x,int y,int w,int hh,IntPtr s,int sx,int sy,uint rop);
 [DllImport("user32.dll")] public static extern bool GetClientRect(IntPtr h,out R r);
 public struct R{public int L,T,Rt,B;}
}
'@
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$proc=Start-Process $exe -PassThru
Start-Sleep -Seconds 4
$hwnd=$proc.MainWindowHandle
function Post-Key([int]$vk,[bool]$up){
  $base = if($up){0xC0000001}else{0x00000001}
  $lp=[IntPtr]($base -bor ($vk -shl 16))
  $msg = if($up){0x101}else{0x100}
  [PM]::PostMessage($hwnd, $msg, [IntPtr]$vk, $lp)|Out-Null
}
# Ctrl down, '3' down/up, Ctrl up
Post-Key 0x11 $false
Post-Key 0x33 $false
Post-Key 0x33 $true
Post-Key 0x11 $true
Start-Sleep -Seconds 2
$ae=[System.Windows.Automation.AutomationElement]::FromHandle($hwnd)
$cond=New-Object System.Windows.Automation.PropertyCondition([System.Windows.Automation.AutomationElement]::AutomationIdProperty,'LstRecords')
$grid=$ae.FindFirst([System.Windows.Automation.TreeScope]::Descendants,$cond)
Write-Host "grid after posted Ctrl+3: $([bool]$grid)  title=$($proc.MainWindowTitle)"
# PrintWindow capture test
$cr=New-Object PM+R; [PM]::GetClientRect($hwnd,[ref]$cr)|Out-Null
$w=$cr.Rt-$cr.L; $h=$cr.B-$cr.T
$bmp=New-Object System.Drawing.Bitmap $w,$h
$g=[System.Drawing.Graphics]::FromImage($bmp)
$hdc=$g.GetHdc()
$wdc=[PM]::GetWindowDC($hwnd)
[PM]::BitBlt($hdc,0,0,$w,$h,$wdc,0,0,0x00CC0020)|Out-Null   # SRCCOPY from window DC incl non-client? try client via GetDC
[PM]::ReleaseDC($hwnd,$wdc)|Out-Null
$g.ReleaseHdc($hdc)
$bmp.Save("F:\Web Design\ID Card Tool\docs\redesign\shots\_dbg-printwin.png")
$bmp.Dispose();$g.Dispose()
Write-Host "saved _dbg-printwin.png"
Stop-Process -Id $proc.Id -Force
