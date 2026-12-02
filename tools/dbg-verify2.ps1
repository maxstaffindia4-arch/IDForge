param([string]$DataDir="C:\Users\Max\AppData\Local\Temp\idforge-thumb-test")
$ErrorActionPreference='Stop'
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes
Add-Type @"
using System;using System.Runtime.InteropServices;
public class M3{
 [DllImport("user32.dll")]public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")]public static extern void mouse_event(uint f,uint x,uint y,uint d,UIntPtr e);
 [DllImport("user32.dll")]public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32.dll")]public static extern bool MoveWindow(IntPtr h,int x,int y,int w,int ht,bool r);
}
"@
$AE=[System.Windows.Automation.AutomationElement]; $CT=[System.Windows.Automation.ControlType]
$exe="F:\Web Design\ID Card Tool\publish\idforge\IDForge.exe"
$env:IDFORGE_DATA_DIR=$DataDir
$p=Start-Process $exe -PassThru
Start-Sleep -Seconds 6
function Get-Main {
  $wc=New-Object System.Windows.Automation.PropertyCondition($AE::ProcessIdProperty,$p.Id)
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,$wc)
  return ($wins | Where-Object {$_.Current.ControlType -eq $CT::Window} | Select-Object -First 1)
}
function Click-El($el){
  $r=$el.Current.BoundingRectangle
  [M3]::SetForegroundWindow([IntPtr]$p.MainWindowHandle)|Out-Null; Start-Sleep -Milliseconds 300
  [M3]::SetCursorPos([int]($r.X+$r.Width/2),[int]($r.Y+$r.Height/2))|Out-Null; Start-Sleep -Milliseconds 120
  [M3]::mouse_event(2,0,0,0,[UIntPtr]::Zero);Start-Sleep -Milliseconds 60;[M3]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
}
function Find($root,$id){ return $root.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::AutomationIdProperty,$id))) }
$mw=Get-Main
# size to 1280x800 client-ish
[M3]::MoveWindow([IntPtr]$p.MainWindowHandle,100,50,1296,850,$true)|Out-Null
Start-Sleep -Milliseconds 800
# pre-click title bar then nav to records
$wr=$mw.Current.BoundingRectangle
[M3]::SetCursorPos([int]($wr.X+$wr.Width/2),[int]($wr.Y+10))|Out-Null
[M3]::mouse_event(2,0,0,0,[UIntPtr]::Zero);[M3]::mouse_event(4,0,0,0,[UIntPtr]::Zero)
Start-Sleep -Milliseconds 400
$nav=Find $mw "NavRecords"; if($nav){Click-El $nav}
Start-Sleep -Seconds 3
$mw=Get-Main
$cnt=Find $mw "TxtRecordCount"
Write-Host "count text: $($cnt.Current.Name)"
# live search test
$search=Find $mw "TxtSearch"
try{$vp=$search.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern);$vp.SetValue("Thumb User 07")}catch{Write-Host "no valuepattern"}
Start-Sleep -Seconds 2
$mw=Get-Main;$cnt=Find $mw "TxtRecordCount"
Write-Host "after search 'Thumb User 07': $($cnt.Current.Name)"
$dg=$mw.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataGrid)))
$rows=$dg.FindAll([System.Windows.Automation.TreeScope]::Children,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataItem)))
Write-Host "grid rows now: $($rows.Count)"
# check auto-selected detail pane has content
$info=Find $mw "TxtRecordInfo"; Write-Host "detail name: $($info.Current.Name)"
# clear search
try{$vp.SetValue("")}catch{}
Start-Sleep -Milliseconds 800
# delete flow for undo banner
$mw=Get-Main
$row=$dg.FindFirst([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::DataItem)))
if($row){$rr=$row.Current.BoundingRectangle;[M3]::SetCursorPos([int]($rr.X+80),[int]($rr.Y+8))|Out-Null;[M3]::mouse_event(2,0,0,0,[UIntPtr]::Zero);[M3]::mouse_event(4,0,0,0,[UIntPtr]::Zero)}
Start-Sleep -Seconds 1
$del=Find $mw "BtnDeleteRec"
Write-Host "delete enabled: $($del.Current.IsEnabled)"
if($del.Current.IsEnabled){Click-El $del;Start-Sleep -Milliseconds 800
  # find confirm dialog, click Delete/confirm button
  $wins=$AE::RootElement.FindAll([System.Windows.Automation.TreeScope]::Children,[System.Windows.Automation.Condition]::TrueCondition)
  $dlg=$null;foreach($w in $wins){if($w.Current.Name -match "Delete"){ $dlg=$w;break}}
  if($dlg){Write-Host "dlg: $($dlg.Current.Name)"
    $btns=$dlg.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button)))
    foreach($b in $btns){Write-Host "  dlgbtn: $($b.Current.Name)"}
    # click the destructive/confirm one (usually 'Delete' or 'Move to Deleted')
    foreach($b in $btns){if($b.Current.Name -match "Delete|Move|Yes"){try{$b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()}catch{};break}}
  } else {Write-Host "no confirm dlg found"}
  Start-Sleep -Seconds 1
  $mw=Get-Main
  $undo=Find $mw "PnlUndo"
  if($undo){$vis=$undo.Current.IsOffscreen; Write-Host "PnlUndo offscreen=$vis"}
  $ub=Find $mw "BtnDeleteRec" # noop
  # find Undo button inside PnlUndo by name
  $allb=$mw.FindAll([System.Windows.Automation.TreeScope]::Descendants,(New-Object System.Windows.Automation.PropertyCondition($AE::ControlTypeProperty,$CT::Button)))
  foreach($b in $allb){if($b.Current.Name -eq "Undo"){$r=$b.Current.BoundingRectangle;Write-Host ("Undo btn w={0:F0} h={1:F0}" -f $r.Width,$r.Height)}}
}
Start-Sleep -Seconds 1
$cl=Join-Path $DataDir "crash.log"
if(Test-Path $cl){Write-Host "crash.log: $((Get-Item $cl).Length) bytes"}else{Write-Host "no crash.log"}
Write-Host "alive: $(-not $p.HasExited)"
