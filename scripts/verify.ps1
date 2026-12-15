param([ValidateSet('Debug','Release')][string]$Configuration='Release',[switch]$Cycle,[int]$Experiment=0)
$ErrorActionPreference='Stop'
$App=Join-Path $PSScriptRoot "..\build\app\$Configuration\VisionDeployLab.exe"
$Arguments = if ($Cycle) { '--verify --cycle' } else { '--verify' }
if ($Experiment) { $Arguments = "--verify --experiment=$Experiment" }
$Task=Start-Process -FilePath $App -ArgumentList $Arguments -WindowStyle Hidden -PassThru -Wait
if ($Task.ExitCode -ne 0) {
    Get-Content -LiteralPath "$PSScriptRoot\..\results\acceptance.json" -Tail 8 -Encoding UTF8 -ErrorAction SilentlyContinue
    throw "Desktop verification failed: $($Task.ExitCode)"
}
Get-Content -LiteralPath "$PSScriptRoot\..\results\verify.log" -Encoding UTF8 -Tail 8
