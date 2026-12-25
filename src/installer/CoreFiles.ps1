#requires -Version 7.0
# Fixed, reviewed upstream bundle. Never search an installed client or a user's profile.
function Get-V2rayFCoreFiles {
    $expected = [Collections.Generic.Dictionary[string,string]]::new([StringComparer]::Ordinal)
    foreach ($line in Get-Content -LiteralPath "$PSScriptRoot/cores.sha256") {
        if ($line -cnotmatch '^([0-9A-F]{64})  (bin/(?:(?:xray|sing_box|mihomo|srss)/)?[A-Za-z0-9_-]+\.(?:dat|mmdb|metadb|srs|exe|dll))$') {
            throw 'Invalid core manifest'
        }
        $expected.Add($Matches[2],$Matches[1])
    }
    if ($expected.Count -ne 25) { throw 'Incomplete core manifest' }
    foreach ($file in 'xray/xray.exe','xray/wintun.dll','sing_box/sing-box.exe','sing_box/libcronet.dll','mihomo/mihomo.exe','geoip.dat','geosite.dat','Country.mmdb') {
        if (!$expected.ContainsKey("bin/$file")) { throw "Missing $file" }
    }
    return $expected
}

function Add-V2rayFCoreFiles {
    param([Parameter(Mandatory)][string]$Archive, [Parameter(Mandatory)][string]$Destination,
          [Parameter(Mandatory)][string]$RuleDirectory)
    $assets = (Get-Item -LiteralPath $RuleDirectory).FullName
    if (!('V2rayF.Release.RuleOverlay' -as [type])) {
        Add-Type -Path "$assets/RuleOverlay.cs"
    }
    $resource = [Func[string,IO.Stream]]{ param($leaf) [IO.File]::OpenRead("$assets/$leaf") }
    $expected = Get-V2rayFCoreFiles
    $digest = '67EC1E13DE9AEF377ECE98F2AFB55AA7FDEEE89E5FC262662B2EF00F759DC93F'
    $folder = (Get-Item -LiteralPath $Destination).FullName
    if (Test-Path -LiteralPath "$folder/bin") { throw 'Core staging requires a fresh application directory.' }
    $stream = [IO.File]::OpenRead((Resolve-Path -LiteralPath $Archive).Path)
    try {
        if ($stream.Length -ne 81987294 -or [Convert]::ToHexString([Security.Cryptography.SHA256]::HashData($stream)) -cne $digest) {
            throw 'Core archive differs from the pinned release.'
        }
        $stream.Position = 0
        $zip = [IO.Compression.ZipArchive]::new($stream,[IO.Compression.ZipArchiveMode]::Read,$true)
        try {
            foreach ($entry in $zip.Entries) {
                if (!$entry.Name) { continue }
                if (!$entry.FullName.StartsWith('v2rayN-windows-64/',[StringComparison]::Ordinal)) { throw 'Incorrect archive root.' }
                $name = $entry.FullName.Substring('v2rayN-windows-64/'.Length)
                if ($name -ceq 'bin/EnableLoopback.exe') { continue }
                if (!$expected.ContainsKey($name)) { throw "Unexpected or duplicate core file $name" }
                $path = Join-Path $folder $name
                [IO.Directory]::CreateDirectory((Split-Path $path -Parent)) | Out-Null
                $payload = [V2rayF.Release.RuleOverlay]::Open($entry,$resource)
                try {
                    $target = [IO.File]::Open($path,[IO.FileMode]::CreateNew,[IO.FileAccess]::Write,[IO.FileShare]::None)
                    try { $payload.CopyTo($target) } finally { $target.Dispose() }
                } finally { $payload.Dispose() }
                if ((Get-FileHash -LiteralPath $path).Hash -cne $expected[$name]) { throw "Core hash mismatch $name" }
                [void]$expected.Remove($name)
            }
            if ($expected.Count) { throw 'Missing core files.' }
        } finally { $zip.Dispose() }
    } finally { $stream.Dispose() }
}
