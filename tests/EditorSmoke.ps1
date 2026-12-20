param([Parameter(Mandatory)][string]$Executable,[switch]$AllowTestWindow,[switch]$TestImport)
$ErrorActionPreference='Stop'
if(!$AllowTestWindow){throw 'Allow the isolated Windows test UI first.'}
Add-Type -AssemblyName UIAutomationClient,UIAutomationTypes,WindowsBase
Add-Type @'
using System;
using System.Runtime.InteropServices;
public static class EditorWindows {
 [DllImport("user32")] public static extern IntPtr GetForegroundWindow();
 [DllImport("user32")] public static extern IntPtr GetWindow(IntPtr h,uint how);
 [DllImport("user32")] public static extern uint GetWindowThreadProcessId(IntPtr h,out uint id);
 [DllImport("user32")] public static extern bool SetForegroundWindow(IntPtr h);
 [DllImport("user32")] public static extern uint GetDpiForWindow(IntPtr h);
 [DllImport("user32")] public static extern bool SetWindowPos(IntPtr h,IntPtr after,int x,int y,int w,int height,uint flags);
}
'@
$ae=[Windows.Automation.AutomationElement];$sub=[Windows.Automation.TreeScope]::Descendants;$children=[Windows.Automation.TreeScope]::Children
$invoke=[Windows.Automation.InvokePattern]::Pattern
function Prop($p,$v) { [Windows.Automation.PropertyCondition]::new($p,$v) }
function WaitUi([scriptblock]$q,[string]$failure){
 $sw=[Diagnostics.Stopwatch]::StartNew()
 do{
  if($proc.HasExited){throw "Candidate exited: $($proc.ExitCode). $failure; log $log"}
  try{$r=& $q;if($null -ne $r -and $r -ne $false){return $r}}catch [Windows.Automation.ElementNotAvailableException]{}
  Start-Sleep -Milliseconds 100
 }while($sw.ElapsedMilliseconds -lt 12000)
 throw "$failure; log $log"
}
function WindowNamed($name){
 $roots=$ae::RootElement.FindAll($children,(Prop $ae::ProcessIdProperty $proc.Id))
 foreach($r in $roots){if($r.Current.Name -eq $name){return $r}}
}
function GetEl($parent,$key){$parent.FindFirst($sub,(Prop $ae::AutomationIdProperty $key))}
function ByName($parent,$name){$parent.FindFirst($sub,(Prop $ae::NameProperty $name))}
function Click($parent,$key){$e=WaitUi {GetEl $parent $key} "No element $key";$e.GetCurrentPattern($invoke).Invoke()}
function FilePicker([IntPtr]$owner){
 # UI Automation often exposes an owned modal as a child of the owner rather than a Desktop root.
 $ownerElement=$ae::FromHandle($owner)
 $nameControl=GetEl $ownerElement 'FileNameControlHost'
 if($nameControl){
   $ancestor=$nameControl;$walker=[Windows.Automation.TreeWalker]::RawViewWalker
   for($j=0;$j -lt 14 -and $ancestor;$j++){
     if($ancestor.Current.ClassName -eq '#32770' -or ($ancestor.Current.ControlType -eq [Windows.Automation.ControlType]::Window -and (GetEl $ancestor '1'))){return $ancestor}
     $ancestor=$walker.GetParent($ancestor)
   }
 }
 foreach($w in $ae::RootElement.FindAll($children,([Windows.Automation.Condition]::TrueCondition))){
  $h=[IntPtr]$w.Current.NativeWindowHandle
  if($h -eq [IntPtr]::Zero -or $h -eq $owner -or $w.Current.IsOffscreen){continue}
  $seen=$false;$chain=$h
  for($i=0;$i -lt 10 -and $chain -ne [IntPtr]::Zero;$i++){
    $chain=[EditorWindows]::GetWindow($chain,4)
    if($chain -eq $owner){$seen=$true;break}
  }
  if($seen -and (GetEl $w 'FileNameControlHost')){return $w}
  if(!$script:pickerDiag -and $h -eq [EditorWindows]::GetForegroundWindow()){
    $script:pickerDiag="FG class=$($w.Current.ClassName) pid=$($w.Current.ProcessId) test=$($proc.Id) ownerMatch=$seen pickerOwn=$h realEditor=$owner parent=$([EditorWindows]::GetWindow($h,4))"
  }
 }
}
function Silence([string]$path){
 $f=[IO.File]::Create($path);$wr=[IO.BinaryWriter]::new($f)
 try{$wr.Write([Text.Encoding]::ASCII.GetBytes('RIFF'));$wr.Write([int]4836);$wr.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '));$wr.Write([int]16);
  $wr.Write([int16]1);$wr.Write([int16]1);$wr.Write([int]24000);$wr.Write([int]48000);$wr.Write([int16]2);$wr.Write([int16]16);
  $wr.Write([Text.Encoding]::ASCII.GetBytes('data'));$wr.Write([int]4800);$wr.Write([byte[]]::new(4800))
 }finally{$wr.Dispose()}
}
$before=[EditorWindows]::GetForegroundWindow()
$dir=[IO.Directory]::CreateTempSubdirectory('slideclock-editor-').FullName
$spec=Join-Path $dir settings.json
$log=Join-Path $dir events.log
@{Seconds=180;Warning=30;SoundEnabled=$false;DisplayMode='custom';SelectedDisplayIds=@()} | ConvertTo-Json -Depth 5 | Set-Content -LiteralPath $spec -Encoding utf8NoBOM
$proc=$null
try{
 $proc=Start-Process -FilePath (Resolve-Path -LiteralPath $Executable).Path -PassThru -ArgumentList @('--diagnostic-log',('"{0}"' -f $log),'--diagnostic-profile',('"{0}"' -f $dir),'--diagnostic-audio-dry-run','--diagnostic-editor-test')
 $base=WaitUi {WindowNamed 'SlideClock'} 'No settings window'
 Click $base 'OpenTimeline'
 $win=WaitUi {WindowNamed '提醒时间线'} 'No timeline window'
 $null=WaitUi {GetEl $win 'PickSound'} 'No point inspector'
 'PASS settings > Edit opens a separate native timeline and inspector'
 Click $win 'AddReminder'
 $null=WaitUi {(GetEl $win 'UndoTimeline').Current.IsEnabled} 'Undo was not enabled after adding'
 Click $win 'UndoTimeline'
 $null=WaitUi {!((GetEl $win 'UndoTimeline').Current.IsEnabled)} 'Undo did not restore the starting state'
 Click $win 'AddReminder'
 Click $win 'PickSound'
 $dialog=WaitUi {GetEl $win 'ChooseReminderSound'} 'No sound dialog'
 $radio=WaitUi {ByName $dialog '提示铃'} 'No tone choice'
 $radio.GetCurrentPattern([Windows.Automation.SelectionItemPattern]::Pattern).Select()
 $listen=WaitUi {ByName $dialog '试听 提示铃'} 'No local tone preview button'
 if($listen.Current.IsEnabled){throw 'Muted device offered audible preview'}
 $ok=WaitUi {ByName $dialog '使用这个声音'} 'No dialog action'
 $ok.GetCurrentPattern($invoke).Invoke()
 $null=WaitUi {(GetEl $win 'PickSound').Current.Name -match '提示铃'} 'Selection did not return to inspector'
 'PASS add > undo, native sound selection, muted audition disabled'
 $expectedKey='tone'
 if($TestImport){
    $testWave=Join-Path $dir '试播片段.wav'
    Silence $testWave
    $expectedKey=(Get-FileHash $testWave).Hash.ToLowerInvariant()+'.wav'
    Click $win 'PickSound'
    $dialog=WaitUi {GetEl $win 'ChooseReminderSound'} 'Sound chooser did not reopen'
    Click $dialog 'ImportSound'
    $script:pickerDiag=$null
    try{$picker=WaitUi { $x=FilePicker ([IntPtr]$win.Current.NativeWindowHandle);if($x){return $x}; if(ByName $dialog '没能打开音频文件，请重试。'){throw 'The native picker raised an exception'} } 'Native file picker not owned by this test window; no input sent'}catch{Write-Host $script:pickerDiag;throw}
    $fileControl=WaitUi {GetEl $picker 'FileNameControlHost'} 'No verified filename field'
    $input=WaitUi {$fileControl.FindFirst($sub,(Prop $ae::ControlTypeProperty ([Windows.Automation.ControlType]::Edit)))} 'Missing Edit inside filename control'
    $input.GetCurrentPattern([Windows.Automation.ValuePattern]::Pattern).SetValue($testWave)
    $open=WaitUi {GetEl $picker '1'} 'File picker has no Open command'
    $open.GetCurrentPattern($invoke).Invoke()
    $ok=WaitUi {if((ByName $dialog '试播片段') -and (ByName $dialog '使用这个声音').Current.IsEnabled){return ByName $dialog '使用这个声音'}} 'Import did not show a named local asset'
    $ok.GetCurrentPattern($invoke).Invoke()
    $null=WaitUi {(GetEl $win 'PickSound').Current.Name -match '试播片段'} 'Imported sound was not applied'
    $readback=Join-Path (Join-Path $dir 'sounds') $expectedKey
    if(!(Test-Path $readback) -or (Get-FileHash $readback).Hash -ne (Get-FileHash $testWave).Hash){throw 'Imported copy is not byte-preserving'}
    $focused=$ae::FocusedElement
    if(!$focused -or $focused.Current.AutomationId -ne 'PickSound'){throw 'Keyboard focus did not return to the sound setting'}
    'PASS real native file picker imported a synthetic silent WAV, preserved bytes and display title, returned focus; no speaker playback'
 }
 $h=[IntPtr]$win.Current.NativeWindowHandle
 if($h -eq [IntPtr]::Zero){throw 'No native editor window'}
 $scale=[EditorWindows]::GetDpiForWindow($h)/96.0
 [void][EditorWindows]::SetWindowPos($h,[IntPtr]::Zero,0,0,[int](510*$scale),[int](560*$scale),0x0002 -bor 0x0004 -bor 0x0010)
 Start-Sleep -Milliseconds 350
 $apply=WaitUi {GetEl $win 'SaveTimeline'} 'No save at narrow width'
 if($apply.Current.IsOffscreen){throw 'Narrow editor lost its footer'}
 $apply.GetCurrentPattern($invoke).Invoke()
 $null=WaitUi {$cfg=Get-Content -Raw $spec|ConvertFrom-Json;$cfg.Timeline.Points.Count -eq 4 -and $cfg.Timeline.Points[-1].Sound -eq $expectedKey} 'Saved file did not contain four points'
 'PASS narrow editing retains a visible Save and persists four reminders to the isolated profile'
 Click $base 'OpenTimeline';$win=WaitUi {WindowNamed '提醒时间线'} 'Reopen failed';Click $win 'AddReminder';Click $win 'CancelTimeline'
 $cfg=Get-Content -Raw $spec|ConvertFrom-Json
 if($cfg.Timeline.Points.Count -ne 4){throw 'Cancel overwrote saved reminders'}
 Click $base 'Quit'
 if(!$proc.WaitForExit(5000)){throw 'Exit did not terminate the candidate'}
 "PASS reopen/cancel did not rewrite the saved profile; isolated timer exited. Log: $log"
}finally{
 if($proc){ if(!$proc.HasExited){$proc.Kill();[void]$proc.WaitForExit(3000)}}
 if($before -ne [IntPtr]::Zero -and [EditorWindows]::GetForegroundWindow() -eq [IntPtr]::Zero){[void][EditorWindows]::SetForegroundWindow($before)}
}
