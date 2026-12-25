# V2rayF 1.0.0 offline edition for Windows x64

V2rayF contributors modified the Windows desktop application and shared services of
[2dust/v2rayN](https://github.com/2dust/v2rayN) on 24 December 2026. This independent
fork derives from upstream version 7.25.6 at commit
91d1cbe55aeb5fc416353e10b7fa29c2299b9c98. The included GlobalHotKeys source
comes from [2dust/GlobalHotKeys](https://github.com/2dust/GlobalHotKeys)
at e507a76804b3500f84c14aae89447b3f9ea2a8ea.

The archive includes the Avalonia frontend, ServiceLib, the UDP helper, GlobalHotKeys,
branding, resources and build scripts for the Windows x64 binary. It captures the actual
working files for this release. No Git checkout or submodule initialization is needed.
V2rayF changes include Quick Switch, session routes, list and grid views, country
filtering and sorting, English and Persian UI changes, Windows connection modes,
switch protection, the optional V2rayF.Network service and the offline setup workflow.

## Rebuild

1. Extract to a short writable path on Windows x64. Use PowerShell 7 and .NET 10 SDK
   x64. The reference build used SDK 10.0.403 with runtime 10.0.14.
2. Put the original [Windows x64 core bundle](https://raw.githubusercontent.com/2dust/v2rayN-core-bin/dba8f9b8c4ab05a679bfea57c65548f4734a0fc3/v2rayN-windows-64.zip)
   beside Build.ps1 as `v2rayN-windows-64.zip` or specify its path with
   `-CoreArchive`. Only the build process needs this input. The Portable ZIP
   and Setup include 25 verified files. The UWP helper is excluded. The script checks the ZIP digest and
   individual hashes in installer/cores.sha256. This source package covers
   V2rayF and Setup. See [engine sources and build references](licenses/ENGINE-SOURCES.txt) for the separate programs and routing data.
3. From the extracted source folder run the command below. NuGet restores dependencies
   from nuget.org. To select a specific SDK installation, use the Dotnet parameter with
   an absolute path to dotnet.exe.

~~~powershell
.\Build.ps1
~~~

4. Use the complete output/V2rayF folder. The executable is self-contained.
   Keep the native DLLs beside it. A fresh copy launches as the current user.
   The assembly name v2rayN remains in use for resource lookup and compatibility.
5. Keep the bin subdirectory with the executable for offline first launch.
   The executable engines match the upstream binaries. V2rayF replaces the
   advertising category in two routing files during packaging and recovery.

## Routing sources and dependency notices

Read [embedded data and root store terms](licenses/EMBEDDED-DATA.txt),
[routing data credits](licenses/ROUTING-SOURCES.txt) and
[third-party notices](THIRD-PARTY-NOTICES.txt) before redistribution.
The source includes the original GFWList snapshot, the exact GFW suffixes,
the normalized EasyList input and the compiled replacement group. See
[Go modules](licenses/GO-MODULES.txt), [native notices](licenses/CHROMIUM-NOTICES.txt)
and [NuGet packages](licenses/NUGET-SOURCES.txt) for dependencies.

To reproduce the two changed files, put the pinned core ZIP and
[dlc.dat](https://github.com/v2fly/domain-list-community/releases/download/20261221094014/dlc.dat)
in the extracted source directory. Use Python 3.10 or later after the regular
build above. Choose a new output directory. The script runs the verified
sing-box compiler locally. No Python installation is needed for normal use.

~~~powershell
python ./installer/Rebuild-Rules.py ./v2rayN-windows-64.zip ./dlc.dat ./output/V2rayF/bin/sing_box/sing-box.exe ./rules-check
Get-FileHash ./rules-check/ads.group, ./rules-check/ads.srs, ./rules-check/geosite.dat
~~~

Compare ads.group and ads.srs with the files in v2rayN/v2rayN.Desktop/OfflineRules.
Compare geosite.dat and ads.srs with the corresponding entries in installer/cores.sha256.
The optional --easylist argument verifies the extraction against the exact
original combined subscription. The normalized input is included because
the download URL changes over time. Do not copy the original core ZIP into a release.

The historical V2rayFBeta build property selects the Windows distribution settings for the stable version. It enables the core installer, isolated
fallback storage, fresh-install proxy defaults and the upstream GUI update guard.
The source build only creates local files. It does not launch or install the application.
NuGet metadata, SDK versions and timestamps can affect binary hashes.

## Build the installer

The installer supports personal and machine-wide installs. It uses Windows Presentation Foundation and the Windows
.NET Framework 4.8 component, also used by the optional network service. The
application includes its own .NET 10 runtime. Setup embeds the exact Portable
archive and the network service built by the same job. Setup verifies
each extracted file and registers an uninstaller for the selected scope.
Machine installs use Program Files and a shared service by default. Run these commands from the extracted source after Build.ps1.

~~~powershell
$id = 'V2rayF-1.0.0'
New-Item -ItemType Directory -Path output/portable
Copy-Item output/V2rayF "output/portable/$id" -Recurse
[IO.Compression.ZipFile]::CreateFromDirectory("$PWD/output/portable", "$PWD/output/$id-offline-portable-windows-x64.zip")
./installer/Build-Setup.ps1 -Portable "output/$id-offline-portable-windows-x64.zip" -Output output/setup -Branding v2rayN/v2rayN.Desktop/Branding/Windows
~~~

## License

Copyright © 2017–2026 2dust and contributors. Modifications © 2026 V2rayF contributors.
The modified application is distributed under GNU GPL version 3, without warranty.
See LICENSE.txt, THIRD-PARTY-NOTICES.txt and licenses for details. Keep these files
with redistributions and provide matching source under the terms of the license.
