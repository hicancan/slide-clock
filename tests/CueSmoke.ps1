param(
 [Parameter(Mandatory)][string]$Executable,
 [Parameter(Mandatory)][string]$ApprovedWave,
 [Parameter(Mandatory)][string]$OpeningWave,
 [string]$EndWave,
 [string]$OutputRoot=[IO.Path]::GetTempPath()
)
# No PowerPoint, settings window or global settings. Native smoke uses digital silence.
$ErrorActionPreference='Stop'
$exe=(Resolve-Path -LiteralPath $Executable).Path
$wave=(Resolve-Path -LiteralPath $ApprovedWave).Path
$open=(Resolve-Path -LiteralPath $OpeningWave).Path
$close=if($EndWave){(Resolve-Path -LiteralPath $EndWave).Path}else{$wave} # Format fixture only, never audible.
$out=Join-Path $OutputRoot ([Guid]::NewGuid().ToString('N'))
[void](New-Item -ItemType Directory -Path $out)
function Smoke([string]$name,[int]$seconds,[int]$warning,[bool]$on,[string]$file,[string]$load,[string]$cueType,[switch]$End,[switch]$Native,[switch]$StartVoice,[switch]$EndVoice){
 $profile=Join-Path $out $name
 [void](New-Item -ItemType Directory -Path $profile)
 if($file -eq 'fixture'){Copy-Item -LiteralPath $wave -Destination (Join-Path $profile 'warning-30.wav')}
 if($StartVoice){Copy-Item -LiteralPath $open -Destination (Join-Path $profile 'start.wav')}
 if($EndVoice){Copy-Item -LiteralPath $close -Destination (Join-Path $profile 'end.wav')}
 if($file -eq 'bad'){[IO.File]::WriteAllBytes((Join-Path $profile 'warning-30.wav'),[byte[]](1,2,3,4))}
 if($file -eq 'silent'){
  $m=[IO.MemoryStream]::new()
  $w=[IO.BinaryWriter]::new($m)
  try {
   $w.Write([Text.Encoding]::ASCII.GetBytes('RIFF'));$w.Write([int]516)
   $w.Write([Text.Encoding]::ASCII.GetBytes('WAVEfmt '));$w.Write([int]16)
   $w.Write([int16]1);$w.Write([int16]1);$w.Write([int]24000);$w.Write([int]48000)
   $w.Write([int16]2);$w.Write([int16]16)
   $w.Write([Text.Encoding]::ASCII.GetBytes('data'));$w.Write([int]480);$w.Write([byte[]]::new(480))
   [IO.File]::WriteAllBytes((Join-Path $profile 'warning-30.wav'),$m.ToArray())
  } finally {$w.Dispose();$m.Dispose()}
 }
 $settings=[ordered]@{Seconds=$seconds;Warning=$warning;SoundEnabled=$on;ShowHourglass=$false;DisplayMode='custom';SelectedDisplayIds=@()}
 $persist=(Join-Path $profile 'settings.json')
 $settings|ConvertTo-Json|Set-Content -LiteralPath $persist -Encoding utf8NoBOM
 $before=(Get-FileHash -LiteralPath $persist).Hash
 $log=Join-Path $profile 'events.log'
 $launch=@('--diagnostic-log',('"{0}"'-f $log),'--diagnostic-profile',('"{0}"'-f $profile),'--diagnostic-cue-test')
 if(!$Native){$launch+='--diagnostic-audio-dry-run'}
 $me=Start-Process -FilePath $exe -ArgumentList $launch -PassThru
 $mode=if($Native){'played'}else{'dry-run'}
 $begin=if(!$on){'sound muted Start'}elseif($StartVoice){"sound $mode Start voice"}else{'sound skipped Start reason=missing'}
 $expected=if(!$on){'sound muted Warning'}else{"sound $mode Warning $cueType"}
 $final=if(!$on){'sound muted End'}elseif($EndVoice){"sound $mode End voice"}else{"sound $mode End tone"}
 function HasOnce([string]$s) {@($lines -match (' '+[regex]::Escape($s)+'$')).Count -eq 1}
 try{
  $start=[Diagnostics.Stopwatch]::StartNew()
  do{
   $me.Refresh()
   if($me.HasExited){throw "$name exited early with $($me.ExitCode)"}
   $lines=@(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue)
   if((HasOnce $expected) -and (!$End -or (HasOnce $final))){break}
   Start-Sleep -Milliseconds 100
  }while($start.Elapsed.TotalSeconds -lt ($(if($End){$seconds}else{$seconds-$warning})+12))
  if(!(HasOnce $begin)){throw "$name expected once: $begin. Log: $log"}
  if(!(HasOnce $expected)){throw "$name expected once: $expected. Log: $log"}
  if($End -and !(HasOnce $final)){throw "$name expected once: $final. Log: $log"}
  if($load -and !(HasOnce $load)){throw "$name expected: $load. Log: $log"}
  if(!(HasOnce 'cue Start') -or !(HasOnce 'cue Warning') -or ($End -and !(HasOnce 'cue End'))){throw "$name session cues repeated or missing"}
  if(!$on -and ($lines -match 'audio (start|warning-30|end) |sound dry-run|sound played')){throw 'Muted mode loaded or played sound'}
  if($StartVoice -and $on -and $warning -eq 30){
   $startLine=@($lines -match ' manual$')[0];$warningLine=@($lines -match ' cue Warning$')[0]
   $a=[DateTimeOffset]::Parse(($startLine.Split(' ')[0]));$b=[DateTimeOffset]::Parse(($warningLine.Split(' ')[0]))
   if(($b-$a).TotalSeconds -gt 2.1){throw 'Opening sound delayed the monotonic timer'}
  }
  if((Get-FileHash -LiteralPath $persist).Hash -ne $before){throw 'Diagnostic settings were written'}
  "PASS $name : $begin; $expected$(if($End){'; '+$final})"
 }finally{
  $me.Refresh();if(!$me.HasExited){Stop-Process -InputObject $me}
  foreach($item in @{ 'warning-30.wav'=$wave; 'start.wav'=$open; 'end.wav'=$close }.GetEnumerator()){
   $copy=Join-Path $profile $item.Key
   if(Test-Path -LiteralPath $copy){
    if(($item.Key -ne 'warning-30.wav' -or $file -eq 'fixture') -and (Get-FileHash -LiteralPath $copy).Hash -ne (Get-FileHash -LiteralPath $item.Value).Hash){throw 'Original fixture changed'}
    Remove-Item -LiteralPath $copy
   }
  }
 }
}
Smoke 'original-exact-threshold' 31 30 $true fixture 'audio warning-30 ready' voice -End -StartVoice -EndVoice
Smoke 'allowed-missing' 31 30 $true none 'audio Warning tone reason=missing' tone
Smoke 'allowed-invalid' 31 30 $true bad 'audio Warning tone reason=invalid' tone
Smoke 'different-threshold' 3 1 $true fixture 'audio Warning tone reason=threshold-mismatch' tone -End
Smoke 'muted' 3 1 $false fixture '' '' -End -StartVoice -EndVoice
Smoke 'native-memory-audio' 31 30 $true silent 'audio warning-30 ready' voice -Native
"LOGDIR $out"
