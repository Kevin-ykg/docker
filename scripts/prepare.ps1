param([switch]$Portable)
$ErrorActionPreference = "Stop"
$Root = Split-Path $PSScriptRoot
$Ort = Join-Path $env:USERPROFILE '.nuget\packages\microsoft.ml.onnxruntime\1.24.4'
$Ink = Join-Path $Root '..\..\YOLO\VisionTensorRT\models\white_ink_residue'
$Base = 'residual_yolov8m.b1-4-8.fp32'
foreach ($Folder in 'build','models','results','deps\ort\include','deps\ort\lib') {
    New-Item -ItemType Directory -Force -Path (Join-Path $Root $Folder) | Out-Null
}
if (-not $Portable) {
    $Meta = Get-Content -LiteralPath (Join-Path $Ink "$Base.json") -Raw | ConvertFrom-Json
    foreach ($Format in 'engine','onnx') {
        $Path = Join-Path $Ink "$Base.$Format"
        $Expected = if ($Format -eq 'engine') { $Meta.engineSha256 } else { $Meta.sourceSha256 }
        if ((Get-FileHash -LiteralPath $Path).Hash -ne $Expected) { throw "Model hash mismatch: $Format" }
        if ($Format -eq 'onnx') { Copy-Item -LiteralPath $Path -Destination (Join-Path $Root 'models\ink.onnx') }
    }
}
if (-not (Test-Path -LiteralPath "$Ort\runtimes\linux-x64\native\libonnxruntime.so")) {
    $Restore = Join-Path $Root 'build\restore-ort.csproj'
    '<Project Sdk="Microsoft.NET.Sdk"><PropertyGroup><TargetFramework>net10.0</TargetFramework></PropertyGroup><ItemGroup><PackageDownload Include="Microsoft.ML.OnnxRuntime" Version="[1.24.4]" /></ItemGroup></Project>' | Set-Content -LiteralPath $Restore -Encoding UTF8
    & dotnet restore $Restore --packages "$env:USERPROFILE\.nuget\packages" -p:NuGetAudit=false
    if ($LASTEXITCODE -ne 0) { throw 'ONNX Runtime restore failed.' }
}
Copy-Item -Path "$Ort\build\native\include\*" -Destination "$Root\deps\ort\include"
Copy-Item -LiteralPath "$Ort\runtimes\linux-x64\native\libonnxruntime.so" -Destination "$Root\deps\ort\lib"
if (-not (Test-Path -LiteralPath "$Root\deps\json.hpp")) {
    Invoke-WebRequest -Uri 'https://raw.githubusercontent.com/nlohmann/json/v3.11.3/single_include/nlohmann/json.hpp' -OutFile "$Root\deps\json.hpp"
}
if ((Get-FileHash -LiteralPath "$Root\deps\json.hpp").Hash -ne '9BEA4C8066EF4A1C206B2BE5A36302F8926F7FDC6087AF5D20B417D0CF103EA6') {
    throw 'Unexpected json.hpp hash. Check nlohmann/json v3.11.3.'
}
Write-Output 'Docker build context prepared. Check models/ for your ONNX files.'
