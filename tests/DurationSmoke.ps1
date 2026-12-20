param([Parameter(Mandatory)][string]$Executable,[switch]$AllowTestWindows,[switch]$RunPowerPoint)
# Only isolated test profiles and synthetic local WAVs/decks. The PowerPoint path refuses any pre-existing session.
$ErrorActionPreference='Stop'
if(!$AllowTestWindows){throw 'Confirm the isolated Windows test in advance.'}
if($RunPowerPoint -and (Get-Process POWERPNT,SlideClock -ErrorAction SilentlyContinue)){
 throw 'Existing PowerPoint or SlideClock process. No live application was touched.'
}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase,System.Windows.Forms
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class DurationWindows
{
    private delegate bool EnumProc(IntPtr h,IntPtr data);
    [DllImport("user32")] private static extern bool EnumWindows(EnumProc f,IntPtr data);
    [DllImport("user32", CharSet=CharSet.Unicode)] private static extern int GetClassName(IntPtr h,System.Text.StringBuilder value,int n);
    [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
    [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr window);
    [DllImport("user32")] private static extern bool IsWindowVisible(IntPtr h);
    [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr window,out uint pid);
    [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr window);
    [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h,IntPtr a,int x,int y,int w,int z,uint flags);
    public static IntPtr[] Huds(uint owner) {
        var found=new System.Collections.Generic.List<IntPtr>();
        EnumWindows((h,p)=>{GetWindowThreadProcessId(h,out var pid);if(pid!=owner||!IsWindowVisible(h))return true;
            var name=new System.Text.StringBuilder(256);GetClassName(h,name,256);
            if(name.ToString()=="Linen.PassiveHud.v1")found.Add(h);
            return true;},IntPtr.Zero);
        return found.ToArray();
    }
}
'@
$AE=[Windows.Automation.AutomationElement]
$Value=[Windows.Automation.ValuePattern]::Pattern
$Invoke=[Windows.Automation.InvokePattern]::Pattern
$Toggle=[Windows.Automation.TogglePattern]::Pattern
$children=[Windows.Automation.TreeScope]::Children
$all=[Windows.Automation.TreeScope]::Descendants
$exe=(Resolve-Path -LiteralPath $Executable).Path
$homeRun=[IO.Directory]::CreateTempSubdirectory('slideclock-duration-').FullName
$spec=Join-Path $homeRun settings.json
$log=Join-Path $homeRun events.log
$process=$null;$ppt=$null;$ownDecks=@()
function Prop($key,$value){[Windows.Automation.PropertyCondition]::new($key,$value)}
function WaitFor([scriptblock]$condition,[string]$why,[int]$max=10){
 $sw=[Diagnostics.Stopwatch]::StartNew()
 do {
  if($process -and $process.HasExited){throw "Candidate exited $($process.ExitCode): $why. $log"}
  try{$result=&$condition;if($result){return $result}}catch [Windows.Automation.ElementNotAvailableException]{}
  Start-Sleep -Milliseconds 60
 }while($sw.Elapsed.TotalSeconds -lt $max)
 throw "$why ($log)"
}
function SettingsWindow {
 foreach($el in $AE::RootElement.FindAll($children,(Prop $AE::ProcessIdProperty $process.Id))) {
  if($el.Current.Name -eq 'SlideClock'){return $el}
 }
}
function Element($id){$settings.FindFirst($all,(Prop $AE::AutomationIdProperty $id))}
function Click($id){$el=WaitFor {Element $id} "Missing $id";$el.GetCurrentPattern($Invoke).Invoke()}
function GetValue($id){(Element $id).GetCurrentPattern($Value).Current.Value}
function SetValue($id,$text){(Element $id).GetCurrentPattern($Value).SetValue($text)}
function Focus($id){
 $el=WaitFor {Element $id} "Missing $id"
 [void][DurationWindows]::SetForegroundWindow([IntPtr]$settings.Current.NativeWindowHandle)
 $el.SetFocus()
 [void](WaitFor {($AE::FocusedElement.Current.ProcessId -eq $process.Id) -and $AE::FocusedElement.Current.AutomationId -eq $id} "Could not verify isolated $id focus")
}
function Key([IntPtr]$handle,[string]$key){
 [void][DurationWindows]::SetForegroundWindow($handle)
 [void](WaitFor {[DurationWindows]::GetForegroundWindow() -eq $handle} "Cannot safely send key to $handle")
 if([DurationWindows]::GetForegroundWindow() -ne $handle){throw 'Focus changed; no key was sent'}
 [System.Windows.Forms.SendKeys]::SendWait($key)
}
function SettingKey([string]$key){Key ([IntPtr]$settings.Current.NativeWindowHandle) $key}
function State($text){(Element 'Status').Current.Name -eq $text}
function Countdown($text){(Element 'Countdown').Current.Name -eq $text}
function ReadCfg { if(Test-Path -LiteralPath $spec){ return (Get-Content -Raw -LiteralPath $spec|ConvertFrom-Json) } }
function Events([string]$pattern){if(!(Test-Path -LiteralPath $log)){return 0};@((Get-Content -LiteralPath $log) -match $pattern).Count}
function Huds{[DurationWindows]::Huds([uint32]$process.Id)}
function WriteCfg($v){$v|ConvertTo-Json -Depth 8|Set-Content -LiteralPath $spec -Encoding utf8NoBOM}
function PutWave([string]$path){
 $file=[IO.File]::Create($path);$w=[IO.BinaryWriter]::new($file)
 try {
  $w.Write([Text.Encoding]::ASCII.GetBytes('RIFF'));$w.Write([int]4836)
  $w.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '));$w.Write([int]16)
  $w.Write([int16]1);$w.Write([int16]1);$w.Write([int]24000);$w.Write([int]48000);$w.Write([int16]2);$w.Write([int16]16)
  $w.Write([Text.Encoding]::ASCII.GetBytes('data'));$w.Write([int]4800);$w.Write([byte[]]::new(4800))
 } finally {$w.Dispose()}
}
function EnterDuration([int]$minutes,[int]$seconds){
 Focus 'DurationMinutes';SetValue 'DurationMinutes' ([string]$minutes)
 Focus 'DurationSeconds';SetValue 'DurationSeconds' ([string]$seconds);SettingKey '{ENTER}'
}
function Show($deck){
 $opt=$deck.SlideShowSettings;$opt.ShowType=1;$opt.ShowPresenterView=0;$opt.LoopUntilStopped=0
 $opt.Run()
}
function Draft([string]$name) {
 $p=$ppt.Presentations.Add(-1);$null=$p.Slides.Add(1,12);$null=$p.Slides.Add(2,12)
 $p.SaveAs((Join-Path $homeRun $name),24);return $p
}
function ExitCandidate {
 Click 'Quit'
 if(!$process.WaitForExit(5000)){throw 'Candidate did not exit from its own settings'}
}
try {
 if($RunPowerPoint){
  $legacy=[ordered]@{Seconds=5;Warning=1;SoundEnabled=$true;DisplayMode='all';OnZero='ExitSlideShow';Timeline=@{Points=@()}}
  $span=@{Until=0;Seconds=2}
  $n=0;foreach($name in @('start.wav','warning-30.wav','end.wav','tone')){
   $kind=@(0,1,3,4)[$n]
   $legacy.Timeline.Points += @{Id="$n";When=$kind;Seconds=$(if($kind -eq 1){1}else{0});
    Color=0;ColorSpan=$span;Motion=0;MotionSpan=$span;Sound=$name}
   if($name.EndsWith('.wav')){PutWave (Join-Path $homeRun $name)}
   $n++
  }
  WriteCfg $legacy
  $office=(Get-ChildItem "$env:windir/assembly/GAC_MSIL/office/*/office.dll"|Select-Object -First 1).FullName
  [void][Reflection.Assembly]::LoadFrom($office)
  $interop=[Reflection.Assembly]::LoadFrom((Get-Item "$env:windir/assembly/GAC_MSIL/Microsoft.Office.Interop.PowerPoint/15.0.0.0__71e9bce111e9429c/Microsoft.Office.Interop.PowerPoint.dll").FullName)
  $showHandle=$interop.GetType('Microsoft.Office.Interop.PowerPoint.SlideShowWindow').GetProperty('HWND')
  if(Get-Process POWERPNT,SlideClock -ErrorAction SilentlyContinue){throw 'A real show or app opened before the rehearsal could start; no live session was touched'}
  $ppt=New-Object -ComObject PowerPoint.Application;$ppt.Visible=-1
  $A=Draft 'SlideClockSmoke-A.pptx';$ownDecks+=,$A
  $B=Draft 'SlideClockSmoke-B.pptx';$ownDecks+=,$B
  $existing=Show $A
 }else{
  WriteCfg @{Seconds=40;Warning=11;Opacity=67;SoundEnabled=$false;OnlyPlayback=$false;
    DisplayMode='custom';SelectedDisplayIds=@();ShowHourglass=$false;HudCaption='旧设置'}
  $asset=Join-Path (New-Item -ItemType Directory (Join-Path $homeRun sounds)).FullName 'keep.wav'
  PutWave $asset;$assetHash=(Get-FileHash -LiteralPath $asset).Hash
 }
 $flag=if($RunPowerPoint){'--diagnostic-show-test'}else{'--diagnostic-editor-test'}
 $process=Start-Process $exe -PassThru -ArgumentList @('--diagnostic-log',('"{0}"' -f $log),
    '--diagnostic-profile',('"{0}"' -f $homeRun),'--diagnostic-audio-dry-run',$flag)
 $settings=WaitFor {SettingsWindow} 'No native settings window'
 if(!$RunPowerPoint){
  if((GetValue 'DurationMinutes') -ne '00' -or (GetValue 'DurationSeconds') -ne '40' -or
    !(Countdown '00:40') -or (Element 'AutoExit').GetCurrentPattern($Toggle).Current.ToggleState -ne 'Off'){
   throw 'Legacy timing or previous safe zero behavior changed on opening'
  }
  'PASS old 40-second muted profile is preserved without auto-exit'
  Focus 'DurationMinutes';SetValue 'DurationMinutes' '5';SettingKey '{TAB}'
  [void](WaitFor {$AE::FocusedElement.Current.AutomationId -eq 'DurationSeconds'} 'Tab did not jump to native seconds field')
  SetValue 'DurationSeconds' '7';Start-Sleep -Milliseconds 600
  if((ReadCfg).Seconds -ne 40 -or !(Countdown '00:40')){throw 'Draft or between-fields Tab committed intermediate digits'}
  SettingKey '{ENTER}'
  [void](WaitFor {(ReadCfg).Seconds -eq 307 -and (Countdown '05:07')} 'Enter did not commit and refresh the duration')
  if((GetValue 'DurationMinutes') -ne '05' -or (GetValue 'DurationSeconds') -ne '07'){throw 'Committed fields are not padded'}
  if((Element 'DurationPreset5').Current.ItemStatus){throw 'A non-exact duration highlighted a preset'}
  SetValue 'DurationSeconds' '60';SettingKey '{ENTER}'
  Start-Sleep -Milliseconds 450
  if((ReadCfg).Seconds -ne 307 -or !(Countdown '05:07')){throw 'Invalid seconds were committed'}
  Click 'MainAction'
  Start-Sleep -Milliseconds 300
  if((Events ' manual$') -ne 0){throw 'Invalid draft silently started prior duration'}
  Focus 'DurationSeconds';SettingKey '{ESC}'
  if((GetValue 'DurationSeconds') -ne '07'){throw 'Escape did not restore the committed seconds'}
  'PASS two fields, Tab, Enter, invalid seconds and Esc behave as one accessible field'
  foreach($m in @(2,3,5,10)){
   Click "DurationPreset$m"
   [void](WaitFor {(ReadCfg).Seconds -eq ($m*60) -and (Countdown ('{0:00}:00' -f $m))} "Preset $m failed")
   foreach($n in @(2,3,5,10)){
    if(([bool](Element "DurationPreset$n").Current.ItemStatus) -ne ($n -eq $m)){throw 'Preset selection not exclusive and exact'}
   }
  }
  $h=[IntPtr]$settings.Current.NativeWindowHandle;$dpi=[DurationWindows]::GetDpiForWindow($h)/96d
  [void][DurationWindows]::SetWindowPos($h,[IntPtr]::Zero,0,0,[int](390*$dpi),[int](560*$dpi),0x0002 -bor 0x0004 -bor 0x0010)
  Start-Sleep -Milliseconds 250
  $view=(Element 'SettingsScroll').GetCurrentPattern([Windows.Automation.ScrollPattern]::Pattern)
  if($view.Current.HorizontallyScrollable){throw 'Narrow settings scroll horizontally'}
  Click 'RestoreDefaults'
  [void](WaitFor {
   $p=ReadCfg;$p.Seconds -eq 180 -and $p.Warning -eq 30 -and $p.OnZero -eq 'ExitSlideShow' -and
    $p.SoundEnabled -and $p.DisplayMode -eq 'all' -and $p.ShowHourglass -and $p.Opacity -eq 85 -and
    $p.HudCaption -eq '剩余时间' -and ($p.Timeline.Points.Sound -join ',') -eq 'start.wav,warning-30.wav,end.wav' -and
    (Countdown '03:00')
  } 'Restore default changed only part of the profile')
  if((Get-FileHash -LiteralPath $asset).Hash -ne $assetHash -or (Events ' manual$') -ne 0){throw 'Restore modified a sound or started a run'}
  'PASS exact 2/3/5/10 presets, narrow layout, restoring settings never launches or deletes sounds'
  ExitCandidate
  $process=Start-Process $exe -PassThru -ArgumentList @('--diagnostic-log',('"{0}"' -f $log),
    '--diagnostic-profile',('"{0}"' -f $homeRun),'--diagnostic-audio-dry-run',$flag)
  $settings=WaitFor {SettingsWindow} 'No settings after restart'
  if((Element 'AutoExit').GetCurrentPattern($Toggle).Current.ToggleState -ne 'On' -or !(Countdown '03:00')){
   throw 'Persisted duration or exit rule did not survive restart'
  }
  'PASS duration and behavior survived real EXE restart'
 }else{
  [void](WaitFor {State '正在观察已有放映'} 'No passive attachment to an already active PowerPoint show' 20)
  Start-Sleep -Milliseconds 5500
  if($ppt.SlideShowWindows.Count -ne 1 -or @(Huds).Count -ne 0 -or (Events ' begin \d+') -ne 0){
   throw 'Candidate adopted or closed a slideshow already running on launch'
  }
  Key ([IntPtr]([int]$showHandle.GetValue($existing))) '{ESC}'
  [void](WaitFor {$ppt.SlideShowWindows.Count -eq 0 -and (State '监听就绪')} 'Escape did not end existing slideshow')
  'PASS startup did not start or exit an already open unowned show'
  Click 'MainAction';[void](WaitFor {(Events ' manual-expiry$') -eq 1 -and (Countdown '00:00')} 'Manual run did not expire' 8)
  $watch=Show $B
  [void](WaitFor {(Events ' begin .*SlideClockSmoke-B') -eq 1 -and @(Huds).Count -gt 0} 'A genuine new show did not take over expired manual timer')
  if(Countdown '00:00'){throw 'New session inherited the stale 00:00'}
  $h=[IntPtr]([int]$showHandle.GetValue($watch))
  Key $h '{RIGHT}'
  [void](WaitFor {$watch.View.CurrentShowPosition -eq 2} 'Right arrow was not received by PowerPoint' 2)
  Key $h '{ESC}'
  [void](WaitFor {$ppt.SlideShowWindows.Count -eq 0 -and @(Huds).Count -eq 0} 'Actual early Escape left a stale HUD')
  $warning=Events ' cue Warning$'; $endVoice=Events ' sound dry-run End voice$'
  Start-Sleep -Milliseconds 5200
  if((Events ' cue Warning$') -ne $warning -or (Events ' sound dry-run End voice$') -ne $endVoice){throw 'Early Escape failed to cancel future reminders'}
  'PASS expired manual session is replaced by new real slideshow; Right and Escape remain PowerPoint keys, no late reminders'
  $voice=Events ' sound dry-run End voice$';$exitCue=Events ' sound dry-run End tone$'
  $on=[Diagnostics.Stopwatch]::StartNew()
  $watch=Show $A
  [void](WaitFor {(Events ' begin .*SlideClockSmoke-A') -eq 1} 'Did not capture owned A')
  [void](WaitFor {$ppt.SlideShowWindows.Count -eq 0 -and @(Huds).Count -eq 0} 'Owned slideshow or HUD did not close at its own zero' 9)
  if($on.Elapsed.TotalSeconds -lt 4.6 -or $ppt.Presentations.Count -ne 2){throw 'Hard exit was premature or closed a deck'}
  [void](WaitFor {(Events ' sound dry-run End voice$') -eq ($voice+1)} 'Hard exit lost its final voice cue')
  if((Events ' sound dry-run End tone$') -ne $exitCue){throw 'Hard exit also delivered optional Leave tone'}
  'PASS default hard exit only ends the owned slideshow, not PowerPoint/decks; zero sound survives once'
  $auto=(Element 'AutoExit').GetCurrentPattern($Toggle);if($auto.Current.ToggleState -eq 'On'){$auto.Toggle()}
  [void](WaitFor {(ReadCfg).OnZero -eq 'Continue'} 'Continue selection did not persist')
  $watch=Show $A
  [void](WaitFor {(Events ' reminder .*SlideClockSmoke-A') -eq 1 -and (Countdown '00:00')} 'Continue mode did not keep the timer at zero' 9)
  if($ppt.SlideShowWindows.Count -ne 1 -or @(Huds).Count -eq 0){throw 'Continue still closed slideshow'}
  Key ([IntPtr]([int]$showHandle.GetValue($watch))) '{ESC}'
  [void](WaitFor {@(Huds).Count -eq 0 -and $ppt.SlideShowWindows.Count -eq 0} 'Escape after zero left an overlay')
  'PASS explicit Continue persists, leaves slideshow running and cleans up on Escape after zero'
 }
 ExitCandidate
 "LOG $log"
}finally{
 if($process -and !$process.HasExited){$process.Kill();[void]$process.WaitForExit(3000)}
 foreach($p in $ownDecks){try{$p.Close()}catch{}}
 if($ppt){try{if($ppt.Presentations.Count -eq 0){$ppt.Quit()}}catch{}}
}
