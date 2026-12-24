$ErrorActionPreference='Stop'
Set-Location $PSScriptRoot
$dst="$PSScriptRoot/MotionBench"
New-Item -ItemType Directory -Force -Path "$dst/examples","$PSScriptRoot/tactical/measure"|Out-Null
robocopy "$PSScriptRoot/artifacts/diorama-player" $dst /E /NFL /NDL /NJH /NJS /NP /XD "*DoNotShip*" "*BackUpThisFolder*" |Out-Null
if($LASTEXITCODE -gt 7){throw 'copy failed'}
Copy-Item 'artifacts/p2/regular.replay.json' "$dst/examples/showcase-1.replay.json"
foreach($mode in 'ordinary'){
  foreach($i in 3){
    $name="$PSScriptRoot/tactical/measure/$mode-$i"
    if(Test-Path "$name.txt"){if($i -lt 3 -or (Test-Path "$name.csv")){continue}}
    $flags=@('-p3-bench',$name,'-screen-fullscreen','0','-screen-width','1600','-screen-height','900','-force-d3d11','-logFile',"$name.log")
    if($mode -eq 'finals'){$flags+='-finals'}
    if($i -ge 3){$flags+='-sustain'}
    $p=Start-Process "$dst/TuringDiorama.exe" -ArgumentList $flags -WindowStyle Hidden -PassThru
    if(!$p.WaitForExit(130000)){throw "timeout $($p.Id)"}
    if($p.ExitCode -or !(Test-Path "$name.txt") -or ($i -ge 3 -and !(Test-Path "$name.csv"))){throw "failed $name"}
    Add-Content tactical/measure/status.txt "$mode $i $(Get-Date -Format o)"
  }
}
exit 0
