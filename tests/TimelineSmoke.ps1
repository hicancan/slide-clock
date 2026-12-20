param([Parameter(Mandatory)][string]$Executable)
# The same native EXE and timing loop. With a separate profile, disabled display outputs and dry-run audio,
# this test never opens a slide, changes production settings, or plays through a speaker.
$ErrorActionPreference='Stop'
$dir = [IO.Directory]::CreateTempSubdirectory('slideclock-timeline-').FullName
$spec = Join-Path $dir 'settings.json'
$log = Join-Path $dir 'events.log'
$span=@{Until=0;Seconds=1.0}
function Mark($id,$when,$seconds) {
    @{Id=$id;When=$when;Seconds=$seconds;Color=0;ColorSpan=$span;Motion=0;MotionSpan=$span;Sound='tone'}
}
$points=@((Mark 'open' 0 0),(Mark 'first' 2 1),(Mark 'near' 1 1),(Mark 'zero' 3 0))
@{Seconds=3;Warning=0;SoundEnabled=$true;ShowHourglass=$false;DisplayMode='custom';SelectedDisplayIds=@();Timeline=@{Points=$points}} |
    ConvertTo-Json -Depth 8 | Set-Content -LiteralPath $spec -Encoding utf8NoBOM
$before=(Get-FileHash -LiteralPath $spec).Hash
$proc=$null
try {
    $proc=Start-Process -FilePath (Resolve-Path -LiteralPath $Executable).Path -PassThru -ArgumentList @(
        '--diagnostic-log',('"{0}"' -f $log),'--diagnostic-profile',('"{0}"' -f $dir),'--diagnostic-cue-test','--diagnostic-audio-dry-run')
    $wait=[Diagnostics.Stopwatch]::StartNew()
    do {
        Start-Sleep -Milliseconds 100
        if ($proc.HasExited) {throw "EXE exited before completing the timeline: $($proc.ExitCode)"}
        $lines=@(Get-Content -LiteralPath $log -ErrorAction SilentlyContinue)
    } while(-not ($lines -match ' sound dry-run End tone$') -and $wait.Elapsed.TotalSeconds -lt 30)
    $observed=@($lines | Where-Object {$_ -match ' cue (Start|Warning|End)$'} | ForEach-Object {($_ -split ' cue ')[-1]})
    if(($observed -join ',') -ne 'Start,Warning,Warning,End'){throw "Wrong cue sequence: $($observed -join ','). Log: $log"}
    $sounds=@($lines | Where-Object {$_ -match ' sound dry-run '} | ForEach-Object {($_ -split ' sound dry-run ')[-1]})
    if(($sounds -join ',') -ne 'Start tone,Warning tone,Warning tone,End tone'){throw "Wrong audio delivery: $($sounds -join ','). Log: $log"}
    if((Get-FileHash $spec).Hash -ne $before){throw 'Read-only diagnostic settings changed'}
    "PASS standalone EXE: exact order of four user-configured points; local sound dry-run at each; no window targets; settings unchanged. Log: $log"
}finally{
    if($proc){$proc.Refresh();if(!$proc.HasExited){$proc.Kill();[void]$proc.WaitForExit(3000)}}
}
