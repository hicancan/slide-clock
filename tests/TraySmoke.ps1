param([Parameter(Mandatory)] [string]$Executable,[switch]$AllowPointer)
# Coordinate with the desktop user first. Only click the verified SlideClock icon, not screen coordinates from memory.
$ErrorActionPreference='Stop'
if(!$AllowPointer){throw 'The desktop user must approve the guarded real mouse test.'}
if(Get-Process SlideClock,POWERPNT -ErrorAction SilentlyContinue){throw 'Existing PowerPoint or SlideClock; desktop left alone.'}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class TrayNative {
 [StructLayout(LayoutKind.Sequential)] public struct Point{public int x,y;}
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr ctx);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out Point p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint data,IntPtr extra);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint msg,IntPtr p,IntPtr l);
}
'@
[void][TrayNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
$ae=[Windows.Automation.AutomationElement];$children=[Windows.Automation.TreeScope]::Children;$desc=[Windows.Automation.TreeScope]::Descendants;$all=[Windows.Automation.Condition]::TrueCondition
function Wait-For([scriptblock]$c,[string]$label){
 $sw=[Diagnostics.Stopwatch]::StartNew()
 do {if(& $c){return};Start-Sleep -Milliseconds 100} while($sw.ElapsedMilliseconds -lt 5500)
 throw $label
}
function Logged([string]$s){(Test-Path -LiteralPath $log) -and @(@(Get-Content -LiteralPath $log) -match $s).Count -gt 0}
function Shells{
 $ae::RootElement.FindAll($children,$all) | Where-Object {try{$_.Current.ClassName -in @('Shell_TrayWnd','Shell_SecondaryTrayWnd','TopLevelWindowForOverflowXamlIsland','NotifyIconOverflowWindow','ControlCenterWindow')}catch{ $false }}
}
function LocateIcon{
 foreach($shell in (Shells)){foreach($el in $shell.FindAll($desc,$all)){
  try{if($el.Current.Name -like 'SlideClock · *' -and !$el.Current.IsOffscreen -and $el.Current.BoundingRectangle.Width -gt 4){return $el}}catch{}
 }}
}
function EnsureIcon{
 if($i=LocateIcon){return $i}
 foreach($shell in (Shells)){
  foreach($el in $shell.FindAll($desc,$all)){
   try{
    if($el.Current.Name -match '显示隐藏的图标|显示隐藏图标|Show hidden icons'){
     $p=$null;if($el.TryGetCurrentPattern([Windows.Automation.InvokePattern]::Pattern,[ref]$p)){ $p.Invoke(); Wait-For { LocateIcon } 'SlideClock not visible in overflow';return (LocateIcon) }
    }
   }catch{}
  }
 }
 throw 'No visible verified SlideClock tray icon on this Explorer build; no pointer event was sent.'
}
function ClickIcon([bool]$right){
 $i=EnsureIcon
 $r=$i.Current.BoundingRectangle;$x=[int]($r.X+$r.Width/2);$y=[int]($r.Y+$r.Height/2)
 $hit=$ae::FromPoint([Windows.Point]::new($x,$y))
 $id=$i.GetRuntimeId() -join '-'
 $walk=[Windows.Automation.TreeWalker]::RawViewWalker
 $match=$false
 for($n=0;$n -lt 4 -and $hit;$n++){
  if(($hit.GetRuntimeId() -join '-') -eq $id){$match=$true;break}
  $hit=$walk.GetParent($hit)
 }
 if(!$match){throw 'Tray icon is no longer the hit target; pointer was not sent.'}
 [void][TrayNative]::SetCursorPos($x,$y)
 if($right){[TrayNative]::mouse_event(8,0,0,0,[IntPtr]::Zero);[TrayNative]::mouse_event(16,0,0,0,[IntPtr]::Zero)}
 else{[TrayNative]::mouse_event(2,0,0,0,[IntPtr]::Zero);[TrayNative]::mouse_event(4,0,0,0,[IntPtr]::Zero)}
}
$dir=[IO.Directory]::CreateTempSubdirectory("slideclock-tray-").FullName
$log=Join-Path $dir status.txt
$proc=Start-Process -FilePath (Resolve-Path $Executable).Path -ArgumentList @('--diagnostic-log',('"{0}"' -f $log)) -PassThru
$previous=[TrayNative+Point]::new();[void][TrayNative]::GetCursorPos([ref]$previous)
try{
 Wait-For {Logged 'tray-ready'} 'Tray not ready'
 ClickIcon $false;Wait-For {Logged 'settings shown: tray single left click'} 'One actual left click did not open settings'
 'PASS real single left click opened settings'
 $p=$ae::RootElement.FindAll($children,$all) | Where-Object { $_.Current.ProcessId -eq $proc.Id -and $_.Current.Name -eq 'SlideClock'} | Select-Object -First 1
 if(!$p){throw 'Cannot verify the target settings window'}
 [void][TrayNative]::PostMessage([IntPtr]($p.Current.NativeWindowHandle),0x10,[IntPtr]::Zero,[IntPtr]::Zero)
 Wait-For {Logged 'settings hidden'} 'Settings did not hide'
 ClickIcon $true;Wait-For {Logged 'tray menu opened'} 'One actual right click did not open the app menu'
 $cond=[Windows.Automation.AndCondition]::new([Windows.Automation.PropertyCondition]::new($ae::NameProperty,'退出'),[Windows.Automation.PropertyCondition]::new($ae::ProcessIdProperty,$proc.Id))
 $quit=$ae::RootElement.FindFirst($desc,$cond)
 if(!$quit){throw 'App menu opened, but native Exit menu item could not be located by UIA'}
 $quit.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern).Invoke()
 Wait-For {$proc.Refresh();$proc.HasExited} 'The native tray exit item did not stop the assistant'
 'PASS real right click opened native app menu; Exit item stopped the process'
}finally{
 [void][TrayNative]::SetCursorPos($previous.x,$previous.y)
 $proc.Refresh();if(!$proc.HasExited){Stop-Process -Id $proc.Id}
}
