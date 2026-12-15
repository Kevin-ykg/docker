param([ValidateSet('Debug','Release')][string]$Configuration='Release',[switch]$Rebuild)
$ErrorActionPreference = 'Stop'
$VS = & "$([Environment]::GetFolderPath('ProgramFilesX86'))\Microsoft Visual Studio\Installer\vswhere.exe" -latest -products * -requires Microsoft.VisualStudio.Component.VC.Tools.x86.x64 -property installationPath
if (-not $VS) { throw 'Install Visual Studio with C++ desktop tools.' }
$Target = if ($Rebuild) { 'Rebuild' } else { 'Build' }
& "$VS\MSBuild\Current\Bin\MSBuild.exe" "$PSScriptRoot\..\VisionDeployLab.sln" -restore /t:$Target /m:2 /nologo /verbosity:minimal /p:Platform=x64 /p:Configuration=$Configuration /p:NuGetAudit=false
if ($LASTEXITCODE -ne 0) { throw 'Build failed.' }
