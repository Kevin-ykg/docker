param([switch]$LocalOnly)
$ErrorActionPreference = 'Stop'
$App = Join-Path $PSScriptRoot 'build\app\Release\VisionDeployLab.exe'
if (-not (Test-Path -LiteralPath $App)) { & "$PSScriptRoot\scripts\build.ps1" }
if (-not $LocalOnly) {
    if (Get-Command docker -ErrorAction SilentlyContinue) {
        & docker compose -f "$PSScriptRoot\docker\compose.yaml" up -d --wait --wait-timeout 90
        if ($LASTEXITCODE -ne 0) { Write-Warning 'Docker unavailable. Starting the local desktop path.' }
    } else { Write-Warning 'Docker CLI not found. Starting the local desktop path.' }
}
Start-Process -FilePath $App -WorkingDirectory $PSScriptRoot -WindowStyle Normal
