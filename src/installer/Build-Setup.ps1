#requires -Version 7.0
[CmdletBinding()]
param([Parameter(Mandatory)][string]$Portable, [Parameter(Mandatory)][string]$Output,
      [Parameter(Mandatory)][string]$Branding, [string]$Dotnet = 'dotnet.exe',
      [string]$NetworkService = "$PSScriptRoot/../output/artifacts/obj/ServiceLib/release/V2rayF.Network.exe")
$ErrorActionPreference = 'Stop'
$broker = (Resolve-Path -LiteralPath $NetworkService).Path
if ([Reflection.AssemblyName]::GetAssemblyName($broker).Name -ne 'V2rayF.Network') { throw 'Unexpected network service' }
$zip = (Resolve-Path -LiteralPath $Portable).Path
$brand = (Resolve-Path -LiteralPath $Branding).Path
$version = '1.0.0-beta.2'
$id = "V2rayF-$version"
$work = New-Item -ItemType Directory -Path $Output
$target = Join-Path $work.FullName "$id-offline-setup-windows-x64.exe"
. "$PSScriptRoot/CoreFiles.ps1"
$cores = Get-V2rayFCoreFiles
$fw = Join-Path $env:SystemRoot 'Microsoft.NET/Framework64/v4.0.30319'
$sdk = & $Dotnet --list-sdks | Where-Object { $_ -match '^10\.0\.\d+ ' } | Select-Object -Last 1
if ($sdk -notmatch '^(\S+) \[(.+)\]$') { throw 'Install a .NET 10 SDK to compile Setup.' }
$compiler = "$($Matches[2])/$($Matches[1])/Roslyn/bincore/csc.dll"
$palette = Join-Path $brand '../../Common/ShellPalette.cs'
$colors = foreach ($line in Get-Content -LiteralPath $palette) {
    if ($line -match 'SolidColorBrush (\w+) \{ get; \} = Pair\("(#[0-9A-F]+)", "(#[0-9A-F]+)"\)') {
        "$($Matches[1]) $($Matches[2]) $($Matches[3])"
    }
}
if ($colors.Count -lt 22) { throw 'Unexpected V2rayF color palette.' }
$colors | Set-Content "$work/palette.txt" -Encoding ascii
$flags = @('/nologo','/nostdlib','/noconfig','/target:winexe','/platform:x64','/optimize+','/deterministic+','/utf8output',
    "/win32icon:$brand/V2rayF.ico","/win32manifest:$PSScriptRoot/Setup.manifest",
    "/resource:$work/palette.txt,Palette","/resource:$brand/V2rayF.png,Logo","/resource:$PSScriptRoot/Setup.xaml,View")
foreach ($ref in 'mscorlib','System','System.Core','System.Xml','System.Drawing','System.Windows.Forms','System.IO.Compression',
         'Microsoft.CSharp','System.Xaml','WPF/WindowsBase','WPF/PresentationCore','WPF/PresentationFramework') {
    $flags += "/reference:$fw/$ref.dll"
}
$archive = [IO.Compression.ZipFile]::OpenRead($zip)
try {
    $listing = foreach ($entry in $archive.Entries) {
        if (!$entry.Name) { continue }
        if (!$entry.FullName.StartsWith("$id/")) { throw "Wrong version in $zip" }
        $leaf = $entry.FullName.Substring($id.Length+1)
        $core = $cores.ContainsKey($leaf)
        if (!$core -and $leaf -notmatch '^(licenses/[\w.+-]+\.txt|V2rayF\.exe|v2rayN\.png|av_libglesv2\.dll|e_sqlite3\.dll|libHarfBuzzSharp\.dll|libSkiaSharp\.dll|START-HERE\.html|LICENSE\.txt|THIRD-PARTY-NOTICES\.txt)$') { throw "Unexpected payload $leaf" }
        $stream = $entry.Open()
        try { $hash = [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) }
        finally { $stream.Dispose() }
        if ($core) {
            if ($hash -cne $cores[$leaf]) { throw "Unverified core $leaf" }
            [void]$cores.Remove($leaf)
        }
        "$hash $leaf"
    }
    if ($cores.Count -or $listing.Count -lt 36 -or !($listing -match ' V2rayF\.exe$')) { throw 'Incomplete offline ZIP' }
} finally { $archive.Dispose() }
$listing | Set-Content "$work/files.txt" -Encoding ascii
$flags += @("/resource:$work/files.txt,Files", "/resource:$broker,NetworkService", "$PSScriptRoot/Setup.cs", "$PSScriptRoot/FolderPicker.cs", "$PSScriptRoot/Install.cs")
& $Dotnet $compiler @flags /define:REMOVE "/out:$work/Uninstall.exe"
if ($LASTEXITCODE) { throw 'Uninstaller compilation failed' }
& $Dotnet $compiler @flags "/resource:$work/Uninstall.exe,Remover" "/resource:$zip,Portable" "/out:$target"
if ($LASTEXITCODE) { throw 'Setup compilation failed' }
Write-Host "Setup ready at $target"
