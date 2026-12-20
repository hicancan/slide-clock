param([Parameter(Mandatory)] [string]$Executable)
# Real visible overlays; arrange a short desktop test slot before running. No mouse steps or opening user decks.
$ErrorActionPreference='Stop'
if(Get-Process SlideClock,POWERPNT -ErrorAction SilentlyContinue){throw 'An existing SlideClock or PowerPoint process is present; no changes made.'}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms,System.Drawing
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DisplaySmokeNative {
 private delegate bool EnumProc(IntPtr h,IntPtr data);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h,System.Text.StringBuilder title,int n);
 public static IntPtr[] Huds(uint owner) {
  var windows=new System.Collections.Generic.List<IntPtr>();
  EnumWindows((h,p)=>{GetWindowThreadProcessId(h,out var pid);if(pid!=owner||!IsWindowVisible(h))return true;
   var cl=new System.Text.StringBuilder(256);GetClassName(h,cl,256);if(cl.ToString()=="Linen.PassiveHud.v1")windows.Add(h);
   return true;},IntPtr.Zero);
  return windows.ToArray();
 }
 [DllImport("user32.dll")] private static extern bool EnumWindows(EnumProc f,IntPtr p);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] private static extern int GetWindowText(IntPtr h,System.Text.StringBuilder title,int n);
 public static IntPtr FindSettings(uint owner) {
  IntPtr result=IntPtr.Zero;
  EnumWindows((h,p)=>{GetWindowThreadProcessId(h,out var pid);if(pid!=owner||!IsWindowVisible(h))return true;
   var title=new System.Text.StringBuilder(256);GetWindowText(h,title,256);
   if(title.ToString().Contains("SlideClock")){result=h;return false;}return true;},IntPtr.Zero);
  return result;
 }
 [StructLayout(LayoutKind.Sequential)] public struct P {public int x,y;}
 [StructLayout(LayoutKind.Sequential)] public struct R {public int l,t,r,b;}
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(P value,uint flags);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out R r);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern long GetWindowLongPtr(IntPtr h,int index);
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h,uint flag);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
}
'@
[void][DisplaySmokeNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
$monitors=@([Windows.Forms.Screen]::AllScreens | Group-Object { $_.Bounds.ToString() } | % { $_.Group[0] } | Sort-Object @{e='Primary';Descending=$true},@{e={ $_.Bounds.X }},@{e={ $_.Bounds.Y }},DeviceName)
if($monitors.Count -lt 2){throw 'Windows currently has fewer than two active independent logical desktops.'}
$ae=[Windows.Automation.AutomationElement];$desc=[Windows.Automation.TreeScope]::Descendants
function Eventually($check,$message,[int]$ms=4500){
 $t=[Diagnostics.Stopwatch]::StartNew()
 do {try{if(& $check){return}}catch{};Start-Sleep -Milliseconds 75}while($t.ElapsedMilliseconds -lt $ms)
 throw $message
}
function UI($id) {
 $condition=[Windows.Automation.PropertyCondition]::new($ae::AutomationIdProperty,$id)
 $deadline=[Diagnostics.Stopwatch]::StartNew()
 do{
  $e=$root.FindFirst($desc,$condition)
  if($e){return $e}
  Start-Sleep -Milliseconds 60
 }while($deadline.ElapsedMilliseconds -lt 500)
 throw "Missing $id"
}
function Mode($label){$c=[Windows.Automation.PropertyCondition]::new($ae::NameProperty,$label);$x=(UI "DisplayMode").FindFirst($desc,$c);if(!$x){throw "Missing mode $label"};$x.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()}
function Number($id,$value){$x=UI $id;$p=$null;if($x.TryGetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern,[ref]$p)){$p.SetValue([double]$value)}else{$x.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue([string]$value)}}
function Click($id){(UI $id).GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()}
function Huds{[DisplaySmokeNative]::Huds($app.Id)}
function ForMonitor($monitor){$p=[DisplaySmokeNative+P]::new();$p.x=$monitor.Bounds.X+100;$p.y=$monitor.Bounds.Y+100;[DisplaySmokeNative]::MonitorFromPoint($p,0)}
function IsOn($h,$monitor){[DisplaySmokeNative]::MonitorFromWindow($h,0) -eq (ForMonitor $monitor)}
function OpaqueDigits([IntPtr]$hwnd) {
 # Only read inside our own test window, after setting 100% opacity.
 $r=[DisplaySmokeNative+R]::new()
 if(![DisplaySmokeNative]::GetWindowRect($hwnd,[ref]$r)){throw 'could not measure rendered timer'}
 $size=[Drawing.Size]::new($r.r-$r.l,$r.b-$r.t)
 $bmp=[Drawing.Bitmap]::new($size.Width,$size.Height)
 try {
  $g=[Drawing.Graphics]::FromImage($bmp)
  try{$g.CopyFromScreen([Drawing.Point]::new($r.l,$r.t),[Drawing.Point]::Empty,$size)}
  finally{$g.Dispose()}
  $mask=[bool[]]::new(64*28)
  for($x=0;$x -lt 64;$x++){for($y=0;$y -lt 28;$y++){
   $c=$bmp.GetPixel([int]($size.Width*(.12+.76*$x/64)),[int]($size.Height*(.40+.53*$y/28)))
   $mask[$y*64+$x]=$c.R -gt 130 -and $c.G -gt 130 -and $c.B -gt 130
  }}
  return ,$mask
 } finally {$bmp.Dispose()}
}
function SameMask([bool[]]$a,[bool[]]$b){
 $common=0;$paint=0
 for($i=0;$i -lt $a.Length;$i++){
  if($a[$i] -or $b[$i]){$paint++}
  if($a[$i] -and $b[$i]){$common++}
 }
 $paint -gt 30 -and $common/$paint -gt 0.61
}
$dir=[IO.Directory]::CreateTempSubdirectory("slideclock-display-").FullName
$log=Join-Path $dir status.txt
$exe=(Resolve-Path $Executable).Path
$app=Start-Process $exe -ArgumentList @('--diagnostic-audio-dry-run','--diagnostic-log',('"{0}"' -f $log)) -PassThru
try{
 Eventually {(Test-Path $log) -and ((Get-Content $log -Raw) -match 'tray-ready')} 'application did not start'
 if(@(Huds).Count){throw 'unexpected overlay on startup'}
 Start-Process $exe
 Eventually {[DisplaySmokeNative]::FindSettings($app.Id).ToInt64() -ne 0} 'settings did not open'
 $root=$ae::FromHandle([DisplaySmokeNative]::FindSettings($app.Id))
 Eventually {(UI 'IdentifyDisplay1').Current.IsEnabled} 'active displays not listed'
 for($i=0;$i -lt $monitors.Count;$i++){
  $n=$i+1;$m=$monitors[$i];Click "IdentifyDisplay$n"
  Eventually {$f=@(Huds);$f.Count -eq 1 -and (IsOn $f[0] $m)} "display $n did not show the single identification window"
  if((Get-Content $log -Raw) -notmatch "identified display $n"){throw "wrong app label for display $n"}
  Eventually {@(Huds).Count -eq 0} "display $n label did not expire" 2300
  "PASS display $n identifies only $($m.DeviceName) at $($m.Bounds), then the badge disappears"
 }
 (UI 'Opacity').GetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern).SetValue(100.0);Click 'MainAction'
 Eventually {@(Huds).Count -eq $monitors.Count} 'all-displays manual timer did not create one HUD per screen'
 $identifyAvailable=$false
 try{$identifyAvailable=(UI 'IdentifyDisplay1').Current.IsEnabled}catch{}
 if($identifyAvailable){throw 'identify still enabled during timer'}
 $owned=@(Huds);foreach($m in $monitors){if(@($owned | ? { IsOn $_ $m }).Count -ne 1){throw 'logical display duplicate/missing HUD'}}
 Eventually {
  $a=(UI 'Countdown').Current.Name
  $base=OpaqueDigits $owned[0]
  $correct=$true
  for($i=1;$i -lt $owned.Count;$i++){if(!(SameMask $base (OpaqueDigits $owned[$i]))){$correct=$false}}
  $correct -and $a -eq (UI 'Countdown').Current.Name
 } 'the visible countdown shapes did not match while the same second was shown' 2100
 'PASS all active screens show the same sampled digits; identify disabled while timing'
 Click 'PauseTimer'
 Eventually {(UI 'Status').Current.Name -eq '计时已暂停'} 'timer did not pause'
 $frozen=(UI 'Countdown').Current.Name
 Start-Sleep -Milliseconds 1120
 if((UI 'Countdown').Current.Name -ne $frozen){throw 'paused timer advanced'}
 Mode '指定画面';Eventually {@(Huds).Count -eq 0} 'empty custom mode did not remove all HUDs'
 $c=(UI 'DisplayChoice2').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern);$c.Toggle()
 Eventually {$f=@(Huds);$f.Count -eq 1 -and (IsOn $f[0] $monitors[1])} 'custom selection did not target only screen 2'
 Mode '所有画面';Eventually {@(Huds).Count -eq $monitors.Count} 'all-screen mode did not restore all passive windows'
 Mode '指定画面';Eventually {$f=@(Huds);$f.Count -eq 1 -and (IsOn $f[0] $monitors[1])} 'selection lost when switching modes'
 Mode '跟随放映';Eventually {@(Huds).Count -eq 0} 'manual playback-only must not assume a screen without selection'
 Mode '所有画面';Click 'PauseTimer'
 Eventually {(UI 'Status').Current.Name -eq '手动计时'} 'timer did not resume'
 'PASS pause freezes timer; custom empty has no HUD; checkbox affects only chosen screen and survives mode changes'
 Click 'MainAction';Eventually {@(Huds).Count -eq 0} 'timer left a stale overlay'
 Number 'DurationMinutes' 0;Number 'DurationSeconds' 3
 Click 'MainAction';Eventually {(Get-Content $log -Raw) -match 'manual-expiry'} 'timer did not reach expiry'
 $lines=Get-Content $log
 if(@($lines -match ' cue Warning$').Count -ne 0 -or @($lines -match ' cue End$').Count -ne 1 -or
    @($lines -match ' sound dry-run End tone$').Count -ne 1 -or @($lines -match ' sound played ').Count -ne 0){
   throw 'Expected one zero cue, no short-duration warning, and no speaker playback.'
 }
 'PASS one zero cue and no out-of-range warning across all outputs'
 Click 'MainAction';Eventually {@(Huds).Count -eq 0} 'ending expired timer did not clear displays'
 Click 'Quit';Eventually {$app.Refresh();$app.HasExited} 'application did not exit'
 'PASS end removes all overlays and releases desktop'
 Write-Output "LOG $log"
}finally{
 $app.Refresh();if(!$app.HasExited){Stop-Process -Id $app.Id}
}
