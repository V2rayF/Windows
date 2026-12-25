#requires -Version 7.0
# Run from the extracted source package on Windows x64.
[CmdletBinding()]
param([string]$Dotnet = 'dotnet.exe', [string]$CoreArchive = "$PSScriptRoot/v2rayN-windows-64.zip")
$ErrorActionPreference = 'Stop'
. "$PSScriptRoot/installer/CoreFiles.ps1"
$CoreArchive = (Resolve-Path -LiteralPath $CoreArchive).Path
$out = Join-Path $PSScriptRoot 'output'
if (Test-Path -LiteralPath $out) { throw 'Use a fresh extraction or move the existing output folder first.' }
$stage = Join-Path $out 'publish'
$app = Join-Path $out 'V2rayF'
$env:AVALONIA_TELEMETRY_OPTOUT = '1'
$env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Push-Location $PSScriptRoot
try {
    & $Dotnet publish 'v2rayN/v2rayN.Desktop/v2rayN.Desktop.csproj' -c Release -r win-x64 --self-contained true --output $stage --artifacts-path "$out/artifacts" --disable-build-servers -maxcpucount:1 -nodeReuse:false -p:UseSharedCompilation=false -p:V2rayFBeta=true -p:DebugType=None -p:DebugSymbols=false -p:IncludeSourceRevisionInInformationalVersion=false "-p:PathMap=$PSScriptRoot=/_/src" "-p:RestoreConfigFile=$PSScriptRoot/NuGet.Config"
    if ($LASTEXITCODE) { throw 'Build failed' }
    & "$PSScriptRoot/Copy-Program.ps1" -Publish $stage -Destination $app
    Add-V2rayFCoreFiles -Archive $CoreArchive -Destination $app -RuleDirectory "$PSScriptRoot/v2rayN/v2rayN.Desktop/OfflineRules"
    foreach ($name in 'LICENSE.txt','START-HERE.html','THIRD-PARTY-NOTICES.txt','licenses') {
        Copy-Item -LiteralPath "$PSScriptRoot/$name" -Destination $app -Recurse
    }
    Write-Host "Portable application: $app"
} finally { Pop-Location }
