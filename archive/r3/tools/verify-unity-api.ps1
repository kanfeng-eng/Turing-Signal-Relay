param(
    [Parameter(Mandatory=$true)][string]$EditorDirectory,
    [string]$Compiler,
    [string]$UiAssembly,
    [string]$Dotnet = 'dotnet'
)
$ErrorActionPreference = 'Stop'
$taskRoot = Split-Path -Parent $PSScriptRoot
$taskManaged = Join-Path $EditorDirectory 'Data\Managed'
$taskStandard = Join-Path $EditorDirectory 'Data\NetStandard\ref\2.1.0\netstandard.dll'
if (!(Test-Path -LiteralPath $taskStandard)) { throw 'Expected Unity .NET Standard 2.1 reference assembly.' }
$taskReferences = Get-ChildItem -LiteralPath $taskManaged -Recurse -Filter '*.dll' |
    Where-Object Name -Match '^Unity(Engine|Editor)\.' |
    Group-Object Name | ForEach-Object {
        # Prefer modular references in Managed/UnityEngine over root compatibility DLLs.
        $taskReference = $_.Group | Sort-Object { $_.FullName.Length } -Descending | Select-Object -First 1
        '/reference:' + $taskReference.FullName
    }
$taskReferences += '/reference:' + $taskStandard
if (!$UiAssembly) { $UiAssembly = Join-Path $taskRoot 'game\Library\ScriptAssemblies\UnityEngine.UI.dll' }
if (!(Test-Path -LiteralPath $UiAssembly)) { throw 'Pass -UiAssembly pointing to UnityEngine.UI.dll imported from the pinned com.unity.ugui 2.0.0 package.' }
$taskReferences += '/reference:' + $UiAssembly
$taskSources = Get-ChildItem (Join-Path $taskRoot 'game\Assets\Game') -Recurse -Filter '*.cs' | ForEach-Object FullName
$taskOutput = Join-Path $taskRoot 'artifacts\checks'
New-Item -ItemType Directory -Force -Path $taskOutput | Out-Null
$taskCompilerArguments = @('/nologo','/noconfig','/nostdlib+','/langversion:9.0','/target:library',"/out:$taskOutput\UnityApiCheck.dll")
$taskCompilerArguments += $taskReferences
$taskCompilerArguments += $taskSources
if ($Compiler) {
    & $Compiler @taskCompilerArguments
} else {
    $taskDotnet = (Get-Command $Dotnet -ErrorAction Stop).Source
    $taskSdkVersion = & $taskDotnet --version
    if ($LASTEXITCODE -ne 0) { throw 'Could not resolve the .NET SDK for Unity API compilation.' }
    $taskRoslyn = Join-Path (Split-Path -Parent $taskDotnet) "sdk\$taskSdkVersion\Roslyn\bincore\csc.dll"
    if (!(Test-Path -LiteralPath $taskRoslyn)) { throw 'The selected .NET SDK does not contain the Roslyn compiler.' }
    & $taskDotnet $taskRoslyn @taskCompilerArguments
}
if ($LASTEXITCODE -ne 0) { throw 'Unity API reference compilation failed.' }
Write-Output 'PASS: source compiles against installed Unity API references; Editor import and runtime are not tested.'
