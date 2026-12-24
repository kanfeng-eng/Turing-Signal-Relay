param(
    [string]$EditorDirectory = 'C:\Program Files\Unity\Hub\Editor\6000.6.8f1\Editor',
    [string]$OutputDirectory,
    [string]$ReplayDirectory,
    [string]$DecisiveDirectory,
    [string]$FrontlineReplay
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
if (!$OutputDirectory) { $OutputDirectory = Join-Path $taskRoot ('artifacts\webgl-' + (Get-Date -Format 'yyyyMMdd-HHmmss')) }
$taskOutput = [IO.Path]::GetFullPath($OutputDirectory)
if (Test-Path -LiteralPath $taskOutput) { throw 'Use a new output directory.' }
$taskEditor = Join-Path $EditorDirectory 'Unity.exe'
if (!(Test-Path -LiteralPath $taskEditor)) { throw 'Unity Editor was not found.' }
$taskProject = Join-Path $taskOutput 'project\game'
New-Item -ItemType Directory -Path $taskProject -Force | Out-Null
foreach ($taskFolder in @('Assets','Packages','ProjectSettings')) {
    Copy-Item -LiteralPath (Join-Path $taskRoot ('game\' + $taskFolder)) -Destination $taskProject -Recurse
}
$taskSite = Join-Path $taskOutput 'observer'
$taskLog = Join-Path $taskOutput 'build.log'
$taskArgs = @('-batchmode','-nographics','-quit','-buildTarget','WebGL','-projectPath',('"' + $taskProject + '"'),
    '-executeMethod','TuringSignalRelay.Editor.BuildObserverWebGL.Build','-observerWebOutput',('"' + $taskSite + '"'),
    '-logFile',('"' + $taskLog + '"'))
if ($ReplayDirectory) { $taskArgs += @('-observerReplayDirectory', ('"' + [IO.Path]::GetFullPath($ReplayDirectory) + '"')) }
if ($DecisiveDirectory) {
    if (!$ReplayDirectory) { throw 'DecisiveDirectory also requires ReplayDirectory.' }
    $taskArgs += @('-observerDecisiveDirectory', ('"' + [IO.Path]::GetFullPath($DecisiveDirectory) + '"'))
}
if ($FrontlineReplay) {
    if (!$ReplayDirectory) { throw 'FrontlineReplay also requires ReplayDirectory.' }
    $taskArgs += @('-observerFrontlineReplay', ('"' + [IO.Path]::GetFullPath($FrontlineReplay) + '"'))
}
$taskProcess = Start-Process -FilePath $taskEditor -ArgumentList $taskArgs -WindowStyle Hidden -PassThru
[ordered]@{ status='building'; project=$taskProject; site=$taskSite; log=$taskLog; processId=$taskProcess.Id } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskOutput 'build-state.json') -Encoding utf8
Write-Output "WebGL build started. Process $($taskProcess.Id). Log: $taskLog"
$taskProcess.WaitForExit()
if ($taskProcess.ExitCode -ne 0 -or !(Select-String -LiteralPath $taskLog -SimpleMatch 'OBSERVER_WEBGL_BUILD_COMPLETED' -Quiet)) {
    throw "WebGL build did not complete. Inspect $taskLog"
}
$taskBytes = (Get-ChildItem -LiteralPath $taskSite -File -Recurse | Measure-Object -Property Length -Sum).Sum
[ordered]@{ status='built'; project=$taskProject; site=$taskSite; log=$taskLog; bytes=$taskBytes } |
    ConvertTo-Json | Set-Content -LiteralPath (Join-Path $taskOutput 'build-state.json') -Encoding utf8
Write-Output "PASS: WebGL build and completion marker verified. Site: $taskSite; bytes: $taskBytes"
