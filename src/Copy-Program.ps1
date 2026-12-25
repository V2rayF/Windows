param([Parameter(Mandatory)][string]$Publish,[Parameter(Mandatory)][string]$Destination)
$ErrorActionPreference = 'Stop'
$files = 'v2rayN.exe','v2rayN.png','av_libglesv2.dll','e_sqlite3.dll','libHarfBuzzSharp.dll','libSkiaSharp.dll'
$version = [Diagnostics.FileVersionInfo]::GetVersionInfo((Resolve-Path "$Publish/v2rayN.exe").Path)
if ($version.ProductName -ne 'V2rayF' -or $version.ProductVersion -ne '1.0.0-beta.2') { throw 'Wrong product or version' }
foreach ($file in Get-ChildItem -LiteralPath $Publish -Force) {
    if ($file.Name -notin $files -and $file.Name -notin 'libHarfBuzzSharp.pdb','libSkiaSharp.pdb','v2rayN.icns') {
        throw "Unexpected publish output $($file.Name)"
    }
}
New-Item $Destination -ItemType Directory | Out-Null
foreach ($name in $files) {
    $target = if ($name -eq 'v2rayN.exe') { 'V2rayF.exe' } else { $name }
    Copy-Item -LiteralPath "$Publish/$name" -Destination "$Destination/$target"
}
