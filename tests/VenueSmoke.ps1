param([Parameter(Mandatory)] [string]$Executable,[switch]$UiOnly,[switch]$PointerSmoke)
# Starts a real, isolated desktop rehearsal. Refuses to touch any already-running PowerPoint or SlideClock.
$ErrorActionPreference='Stop'
if(Get-Process POWERPNT,SlideClock -ErrorAction SilentlyContinue){throw 'Close any live PowerPoint / SlideClock before this rehearsal.'}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,System.Windows.Forms
$officePIA=(Get-ChildItem "$env:windir/assembly/GAC_MSIL/office/*/office.dll"|Sort-Object FullName -Descending|Select-Object -First 1).FullName;[void][Reflection.Assembly]::LoadFrom($officePIA)
$pptPIA=[Reflection.Assembly]::LoadFrom((Get-Item "$env:windir/assembly/GAC_MSIL/Microsoft.Office.Interop.PowerPoint/15.0.0.0__71e9bce111e9429c/Microsoft.Office.Interop.PowerPoint.dll").FullName)
$handleProp=$pptPIA.GetType("Microsoft.Office.Interop.PowerPoint.SlideShowWindow").GetProperty("HWND")
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class VenueNative {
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
 [DllImport("user32.dll")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32.dll")] public static extern IntPtr SetThreadDpiAwarenessContext(IntPtr value);
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromPoint(P value,uint flags);
 [DllImport("user32.dll")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int cy,uint flags);
 [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h,uint msg,IntPtr wp,IntPtr lp);
 [DllImport("user32.dll")] public static extern bool GetWindowRect(IntPtr h,out R r);
 [DllImport("user32.dll")] public static extern IntPtr WindowFromPoint(P point);
 [DllImport("user32.dll")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint pid);
 [DllImport("user32.dll")] public static extern bool GetCursorPos(out P p);
 [DllImport("user32.dll")] public static extern bool SetCursorPos(int x,int y);
 [DllImport("user32.dll")] public static extern void mouse_event(uint flags,uint x,uint y,uint d,IntPtr extra);
 [DllImport("user32.dll", CharSet=CharSet.Unicode)] public static extern IntPtr FindWindow(string cl,string title);
 [DllImport("user32.dll")] public static extern long GetWindowLongPtr(IntPtr h,int index);
 [DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32.dll")] public static extern IntPtr MonitorFromWindow(IntPtr h,uint flag);
 [DllImport("user32.dll")] public static extern bool IsWindowVisible(IntPtr h);
 [DllImport("user32.dll")] public static extern bool GetLayeredWindowAttributes(IntPtr h,out uint key,out byte alpha,out uint flags);
}
'@
$T=[Windows.Automation.TreeScope];$AE=[Windows.Automation.AutomationElement]
function Wait-True([scriptblock]$Check,[string]$Why,[int]$Seconds=14){$t=[Diagnostics.Stopwatch]::StartNew();do{if(& $Check){return};Start-Sleep -Milliseconds 90}while($t.Elapsed.TotalSeconds -lt $Seconds);throw "Timeout: $Why"}
function UI([string]$id){$c=[Windows.Automation.PropertyCondition]::new($AE::AutomationIdProperty,$id);$el=$window.FindFirst([Windows.Automation.TreeScope]::Descendants,$c);if(!$el){$all=$window.FindAll([Windows.Automation.TreeScope]::Descendants,[Windows.Automation.Condition]::TrueCondition);throw ("Missing $id. Controls: "+(($all|% {$_.Current.AutomationId+":"+$_.Current.Name}) -join " | "))};$el}
function Mode([string]$name){$m=UI "DisplayMode";$c=[Windows.Automation.PropertyCondition]::new($AE::NameProperty,$name);$x=$m.FindFirst([Windows.Automation.TreeScope]::Descendants,$c);if(!$x){throw "Missing mode: $name"};$x.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern)}
function Click([string]$id){$el=UI $id;$p=$el.GetCurrentPattern([Windows.Automation.InvokePattern]::Pattern);$p.Invoke()}
function SetValue([string]$id,[string]$value){$e=UI $id; $p=$null; if($e.TryGetCurrentPattern([Windows.Automation.RangeValuePattern]::Pattern,[ref]$p)){$p.SetValue([double]$value)}else{$e.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($value)}}
function Logged([string]$pattern){(Test-Path $log) -and @(@(Get-Content $log -Encoding UTF8) -match $pattern).Count -gt 0}
function SumLines([string]$pattern){if(!(Test-Path $log)){return 0};return @(@(Get-Content $log -Encoding UTF8) -match $pattern).Count}
function Pass([string]$v){[Console]::WriteLine("PASS $v")}
function Alive($pres){$n=[int]$ppt.SlideShowWindows.Count;for($j=1;$j -le $n;$j++){if($ppt.SlideShowWindows.Item($j).Presentation.FullName -eq $pres.FullName){return $true}};return $false}
function Make($folder,$name){
 $p=$ppt.Presentations.Add(-1);$null=$p.Slides.Add(1,12);$null=$p.Slides.Add(2,12);$path=Join-Path $folder "$name.pptx";$p.SaveAs($path,24);$p.Close();return $path
}
function Present($p){$s=$p.SlideShowSettings;$s.ShowType=2; $s.LoopUntilStopped=0;$s.ShowPresenterView=0; return $s.Run()}
$run=[IO.Directory]::CreateTempSubdirectory("slideclock-venue-").FullName
$zoneA=New-Item -ItemType Directory (Join-Path $run 'test-a')
$zoneB=New-Item -ItemType Directory (Join-Path $run 'test-b')
$log=Join-Path $run status.txt
$exepath=(Resolve-Path $Executable).Path
$app=Start-Process $exepath -ArgumentList @('--diagnostic-audio-dry-run','--diagnostic-log',('"{0}"' -f $log),'--diagnostic-profile',('"{0}"' -f $run)) -PassThru
$ours=@()
function SettingsHandle {
 [VenueNative]::FindSettings([uint32]$app.Id)
}
function WindowReady { $app.Refresh(); !$app.HasExited -and (SettingsHandle).ToInt64() -ne 0 }
function CheckLayout([int]$n){
 $p=[VenueNative+R]::new();[void][VenueNative]::GetWindowRect($settings,[ref]$p)
 $dpi=[VenueNative]::GetDpiForWindow($settings);$ratio=$dpi/96.0
 $sz=[Math]::Round($n*$ratio);[void][VenueNative]::SetWindowPos($settings,[IntPtr]::Zero,$p.l,$p.t,$sz,($p.b-$p.t),0x0016)
 Start-Sleep -Milliseconds 350
 $sc=UI 'SettingsScroll';$pattern=$sc.GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern)
 if($pattern.Current.HorizontallyScrollable){throw "Horizontal scrolling at $n DIP"}
 $v=(UI 'Duration').Current.BoundingRectangle;$o=(UI 'Opacity').Current.BoundingRectangle
 if($n -lt 500 -and $o.Top -le $v.Top){throw 'Narrow form did not stack'}
 if($n -gt 700 -and $o.Left -le $v.Left){throw 'Wide form did not become a second column'}
 if(($o.Width/$ratio) -gt 180){throw 'Opacity control expanded with window'}
 if((UI 'MainAction').Current.IsOffscreen){throw 'Primary action scrolled away'}
 Pass "layout revised to $n DIP at $dpi DPI: no horizontal scrolling, short opacity, action stays visible"
}
function MatchMon([IntPtr]$h,[System.Windows.Forms.Screen]$screen){
 $p=[VenueNative+P]::new();$p.x=$screen.Bounds.X+100;$p.y=$screen.Bounds.Y+100
 [VenueNative]::MonitorFromWindow($h,0) -eq [VenueNative]::MonitorFromPoint($p,0)
}
function MoveShow($s,[System.Windows.Forms.Screen]$screen){
 $h=[IntPtr]([int]$handleProp.GetValue($s));$b=$screen.WorkingArea
 [void][VenueNative]::SetWindowPos($h,[IntPtr]::Zero,$b.X+50,$b.Y+80,([Math]::Min(950,$b.Width-150)),([Math]::Min(650,$b.Height-160)),0x0014)
 return $h
}
function DesktopMonitors{
 [void][VenueNative]::SetThreadDpiAwarenessContext([IntPtr](-4))
 @([System.Windows.Forms.Screen]::AllScreens)
}
try{
 Wait-True {$app.Refresh();if($app.HasExited){throw "Process exited $($app.ExitCode)"}; Logged 'tray-ready'} 'tray without UI'
 if((WindowReady) -or (Logged 'settings shown') -or (Logged ' ready$')){throw 'First launch showed settings or claimed Office was ready'}
 Pass 'first launch is tray only, waiting for PowerPoint'
 $second=Start-Process $exepath -PassThru;Wait-True {WindowReady} 'second launch opens settings'
 $settings=SettingsHandle
 $window=$AE::FromHandle($settings)
 Wait-True { !( (UI 'MainAction').Current.IsOffscreen ) } 'visible action'
 if((UI 'AutoExit').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -ne [Windows.Automation.ToggleState]::On){throw 'hard exit not on by default'}
 Pass 'settings opened without starting a duplicate; hard exit initially on'
 CheckLayout 372;CheckLayout 810
 [void][VenueNative]::PostMessage($settings,0x0010,[IntPtr]::Zero,[IntPtr]::Zero)
 Wait-True {(![VenueNative]::IsWindowVisible($settings)) -and (Logged 'settings hidden')} 'close leaves app in tray'
 if($app.HasExited){throw 'Closing settings stopped the assistant'}
 $second=Start-Process $exepath -PassThru;Wait-True {[VenueNative]::IsWindowVisible($settings)} 'restore settings'
 Pass 'close hides; process and settings can be restored'
 if($UiOnly){
  Click 'Quit';Wait-True {$app.Refresh();$app.HasExited} 'quit from console'; Pass 'explicit exit';Write-Output "LOG $log";return
 }
 SetValue 'DurationMinutes' '0';SetValue 'DurationSeconds' '5';Start-Sleep -Milliseconds 350
 Click 'MainAction';Wait-True {Logged 'manual-expiry'} 'manual elapsed' 8
 if((UI 'Status').Current.Name -ne '时间到'){throw 'no manual reminder'}
 Click 'MainAction';Wait-True { (UI 'MainAction').Current.Name -eq '开始手动计时' } 'manual ended'
 Pass 'manual/PDF mode works without Office and never closes anything'
 $ppt=New-Object -ComObject PowerPoint.Application; $ppt.Visible=-1
 $aPath=Make $zoneA.FullName 'SC-A';$bPath=Make $zoneB.FullName 'SC-B'
 $a=$ppt.Presentations.Open($aPath,-1,0,-1);$ours+=,$a;$b=$ppt.Presentations.Open($bPath,-1,0,-1);$ours+=,$b
 [void](New-Object -ComObject WScript.Shell).AppActivate($app.Id)
 Wait-True {Logged ' ready$'} 'actual PowerPoint COM connection' 20
 if(Logged ' begin \d+'){throw 'editing triggered timing'}
 Pass 'automatically attached to Office, editing did not start the timer'
 (UI 'AutoExit').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern).Toggle()
 $s=Present $a;Wait-True {Logged 'begin .*SC-A'} 'A start event'
 $monitors=@(DesktopMonitors | Group-Object { $_.Bounds.ToString() } | ForEach-Object { $_.Group[0] })
 Wait-True {([VenueNative]::Huds($app.Id)).Count -eq $monitors.Count} 'default creates all HUD windows'
 foreach($screen in $monitors){
  $seen=@([VenueNative]::Huds($app.Id) | Where-Object { MatchMon $_ $screen })
  if($seen.Count -ne 1){throw "Expected one HUD on $($screen.DeviceName)"}
  $ex=[VenueNative]::GetWindowLongPtr($seen[0],-20)
  if(($ex -band 0x080800A8) -ne 0x080800A8 -or [VenueNative]::GetForegroundWindow() -eq $seen[0]){throw 'HUD style/activation failed'}
 }
 Pass 'default uses one passive HUD on each distinct display'
 if(!(Mode '所有画面').Current.IsSelected){throw 'all displays should be default'}
 (Mode '跟随放映').Select()
 foreach($screen in $monitors){
  $showH=MoveShow $s $screen
  Wait-True {$only=[VenueNative]::Huds($app.Id);$only.Count -eq 1 -and (MatchMon $showH $screen) -and (MatchMon $only[0] $screen)} "only on actual PowerPoint monitor $($screen.DeviceName)"
  Pass "playback-only follows $($screen.DeviceName) at $($screen.Bounds)"
 }
 (Mode '所有画面').Select()
 Wait-True {([VenueNative]::Huds($app.Id)).Count -eq $monitors.Count} 'all displays restored'
 Wait-True {Logged 'reminder .*SC-A'} 'configured Continue finishes with reminder'
 if(!(Alive $a)){throw 'Continue closed a PowerPoint show'}
 $s.View.Exit()
 Wait-True {([VenueNative]::Huds($app.Id)).Count -eq 0} 'all overlays cleared on show exit'
 Wait-True { try{(UI 'AutoExit').Current.IsEnabled}catch{$false} } 'autoexit option only while idle'
 Pass 'configured Continue left the PowerPoint show running'
 $toggle=(UI 'AutoExit').GetCurrentPattern([Windows.Automation.TogglePattern]::Pattern)
 if($toggle.Current.ToggleState -eq [Windows.Automation.ToggleState]::Off){$toggle.Toggle()}
 Start-Sleep -Milliseconds 250
 $bs=SumLines 'begin .*SC-A'
 $s=Present $a;Wait-True {(SumLines 'begin .*SC-A') -eq ($bs+1)} 'A enters'
 Start-Sleep -Milliseconds 3200;$s.View.Exit()
 $s2=Present $b;Wait-True {Logged 'begin .*SC-B'} 'B enters from a different folder'
 Start-Sleep -Milliseconds 2300
 if(!(Alive $b)){throw 'A original deadline stopped B'}
 Wait-True {!(Alive $b)} 'only B ends on its own deadline' 7
 Wait-True {Logged 'exit .*SC-B'} 'B own receipt'
 if($ppt.Presentations.Count -ne 2){throw 'timeout closed a document'}
 Pass 'global two-directory recognition; rapid A → B safe; only B show exits on its own deadline'
 $bs=SumLines 'begin .*SC-A';$s=Present $a;Wait-True {(SumLines 'begin .*SC-A') -eq ($bs+1)} 'same deck A start';Start-Sleep -Milliseconds 3200;$s.View.Exit();$again=Present $a;Wait-True {(SumLines 'begin .*SC-A') -eq ($bs+2)} 'same deck reopen';Start-Sleep -Milliseconds 2300
 if(!(Alive $a)){throw 'old deadline closed reopened A'};Wait-True {!(Alive $a)} 'new A deadline' 7;Pass 'same file reopened, deadline reset by fresh generation'
 if($PointerSmoke){
  $full=$b.SlideShowSettings;$full.ShowType=1;$full.ShowPresenterView=0;$bshow=$full.Run()
  $screenH=[IntPtr]([int]$handleProp.GetValue($bshow));$screenMonitor=[VenueNative]::MonitorFromWindow($screenH,0)
  Wait-True {@([VenueNative]::Huds($app.Id) | Where-Object {[VenueNative]::MonitorFromWindow($_,0) -eq $screenMonitor}).Count -eq 1} 'fullscreen HUD'
  $hud=@([VenueNative]::Huds($app.Id) | Where-Object {[VenueNative]::MonitorFromWindow($_,0) -eq $screenMonitor})[0]
  $r=[VenueNative+R]::new();[void][VenueNative]::GetWindowRect($hud,[ref]$r)
  $pt=[VenueNative+P]::new();$pt.x=($r.l+$r.r)/2;$pt.y=($r.t+$r.b)/2;[uint32]$showPid=0;[uint32]$hitPid=0;[void][VenueNative]::GetWindowThreadProcessId($screenH,[ref]$showPid);$hit=[VenueNative]::WindowFromPoint($pt);[void][VenueNative]::GetWindowThreadProcessId($hit,[ref]$hitPid)
  if(!$showPid -or $hitPid -ne $showPid){throw "HUD centre does not hit the test PowerPoint: expected $showPid observed $hitPid"}
  $old=[VenueNative+P]::new();[void][VenueNative]::GetCursorPos([ref]$old);try{
   [void][VenueNative]::SetCursorPos($pt.x,$pt.y);$before=$bshow.View.CurrentShowPosition
   [uint32]$check=0;[void][VenueNative]::GetWindowThreadProcessId([VenueNative]::WindowFromPoint($pt),[ref]$check);if($check -ne $showPid){throw 'Window changed; click not sent'}
   [VenueNative]::mouse_event(2,0,0,0,[IntPtr]::Zero);[VenueNative]::mouse_event(4,0,0,0,[IntPtr]::Zero);Wait-True {$bshow.View.CurrentShowPosition -gt $before} 'click underneath HUD advanced test slideshow' 2
  }finally{[void][VenueNative]::SetCursorPos($old.x,$old.y)}
  $bshow.View.Exit();Pass 'full-screen slideshow advances on click through HUD; cursor restored'
 }
 Click 'Quit';Wait-True {$app.Refresh();$app.HasExited} 'quit from console'
 Pass 'normal exit';Write-Output "LOG $log";Get-Content $log
}finally{
 foreach($p in $ours){try{$p.Close()}catch{}}
 if($ppt){try{if($ppt.Presentations.Count -eq 0){$ppt.Quit()}}catch{}}
 if(!$app.HasExited){try{Click 'Quit'}catch{};Start-Sleep -Milliseconds 750;$app.Refresh();if(!$app.HasExited){Stop-Process -Id $app.Id}}
}
