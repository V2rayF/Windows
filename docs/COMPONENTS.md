# Offline components in V2rayF 1.0.1

The 25 bundled engine and routing files are unchanged from Beta 2 r10.

Both Windows packages include the same three unmodified engines. Download their source from the links below. The build references and original notices are also in [licenses/ENGINE-SOURCES.txt](../src/licenses/ENGINE-SOURCES.txt) in the application and source packages. See the [per-file hashes](../src/installer/cores.sha256) for all 25 bundled files.

| Program | Matching source | Build instructions | License |
| --- | --- | --- | --- |
| Xray 26.11.9 | [676eaf6](https://github.com/XTLS/Xray-core/archive/676eaf66f8f05d4d558ee7a74b4736623d3feeb9.zip) | [Windows x64 workflow](https://github.com/XTLS/Xray-core/blob/676eaf66f8f05d4d558ee7a74b4736623d3feeb9/.github/workflows/release.yml) | [MPL 2.0](../src/licenses/Xray-MPL-2.0.txt) |
| sing-box 1.14.3 | [7054cac](https://github.com/SagerNet/sing-box/archive/7054cac5124465ffdb145870d7c01885566711b1.zip) | [Release workflow](https://github.com/SagerNet/sing-box/blob/7054cac5124465ffdb145870d7c01885566711b1/.github/workflows/build.yml) | [GPL v3 or later and naming notice](../src/licenses/sing-box-LICENSE.txt) |
| Mihomo 1.19.29 | [e26714a](https://github.com/MetaCubeX/mihomo/archive/e26714a181ac0e2fa803453c0a8e9a9ce94e31cb.zip) | [Build and CA refresh](https://github.com/MetaCubeX/mihomo/blob/e26714a181ac0e2fa803453c0a8e9a9ce94e31cb/.github/workflows/build.yml) | [GPL v3](../src/licenses/Mihomo-GPL-3.0.txt) |

The Windows binaries were compared with the official [Xray](https://github.com/XTLS/Xray-core/releases/tag/v26.11.9), [sing-box](https://github.com/SagerNet/sing-box/releases/tag/v1.14.3) and [Mihomo](https://github.com/MetaCubeX/mihomo/releases/tag/v1.19.29) archives. The upstream Mihomo build refreshes the CA file before compiling. Its executable matches the official release, including its modified-tree flag.

The sing-box archive also supplies `libcronet.dll`. See [cronet-go](https://github.com/SagerNet/cronet-go/tree/0d28acc44093df24b2526dea3d6ffefd6b0a54f0) and its [native source](https://github.com/SagerNet/naiveproxy/tree/72a06c9fca0e2d228588c7f3074bf7efff3ff686). The AMD64 Wintun DLL matches the [0.14.1 distribution](https://www.wintun.net/builds/wintun-0.14.1.zip). Its [prebuilt license](../src/licenses/Wintun-Binaries.txt) applies. This build excludes the optional UWP loopback helper.

## What changed in r9

The 25 offline files include five upstream program files and 20 routing files. Of these, 23 are unchanged from r8. The two exceptions are `bin/geosite.dat` and `bin/srss/geosite-category-ads-all.srs`. On 21 December 2026 V2rayF contributors rebuilt the advertising category in both formats. Dan Pollock's contribution to the previous combined list [limits commercial redistribution](https://someonewhocares.org/hosts/hosts). We replaced that entire input group.

The new category combines 917 records from [v2fly/domain-list-community](https://github.com/v2fly/domain-list-community/releases/tag/20261221094014) with 55,773 suffixes from The EasyList authors (https://easylist.to/) and the EasyList China contributors. Removing 92 overlaps leaves **56,598 records**. The previous category contained 217,168. This affects matching when a rule uses that category. The other 1,569 GeoSite groups are byte-identical. A single suffix can match many sites, so these counts do not measure blocking effectiveness.

See the [editable suffixes](../src/installer/EasyList-domains.txt), [rebuild script](../src/installer/Rebuild-Rules.py), [instructions](../src/README.md#routing-sources-and-dependency-notices) and [input hashes and license choices](../src/licenses/ROUTING-SOURCES.txt). The EasyList subscription identifies [dual licensing](https://easylist.to/pages/licence.html). This build uses its [GPL v3 option](../src/licenses/EasyList-GPL-3.0.txt). The community data retains its [MIT notice](../src/licenses/domain-list-community-MIT.txt).

The change applies to the shipped files and recovery from the pinned core archive. A separate routing update can install different lists. Existing personal data can remain in place after an upgrade.

## Dependency and attribution guide

The application, build scripts and Setup are available in [src](../src/) under the [GPL v3](../LICENSE). The engines run separately. Their source links, upstream licenses, build instructions and the [main notice](../src/THIRD-PARTY-NOTICES.txt) accompany the application and its source.

| Component | Source and applicable notices |
| --- | --- |
| Windows client, service and Setup | [v2rayN upstream snapshot](https://github.com/2dust/v2rayN/tree/91d1cbe55aeb5fc416353e10b7fa29c2299b9c98), [V2rayF sources](../src/), [GlobalHotKeys](../src/licenses/GlobalHotKeys.txt) |
| .NET and packages | [68 NuGet packages with versions, sources and SHA-512 digests](../src/licenses/NUGET-SOURCES.txt), [nested notices](../src/licenses/NUGET-ADDITIONAL.txt), [runtime license](../src/licenses/Microsoft.NETCore.App.Runtime.win-x64-LICENSE.txt) and [runtime third-party notices](../src/licenses/Microsoft.NETCore.App.Runtime.win-x64-THIRD-PARTY-NOTICES.txt) |
| Go code in the three engines | [268 module versions and source archives](../src/licenses/GO-MODULES.txt), [module license texts](../src/licenses/GO-NOTICES.txt) and [runtimes and additional credits](../src/licenses/GO-RUNTIME.txt) |
| libcronet and graphics | [Chromium source notices](../src/licenses/CHROMIUM-NOTICES.txt), [ANGLE](../src/licenses/Avalonia.Angle.Windows.Natives-LICENSE.txt), [SkiaSharp](../src/licenses/SkiaSharp.NativeAssets.Win32-THIRD-PARTY-NOTICES.txt), [HarfBuzzSharp](../src/licenses/HarfBuzzSharp.NativeAssets.Win32-THIRD-PARTY-NOTICES.txt) |
| Certificate stores, PAC and SQLite | [Embedded data sources](../src/licenses/EMBEDDED-DATA.txt), [CCADB agreement](../src/licenses/CDLA-Permissive-2.0.txt), [Chromium BSD](../src/licenses/Chromium-LICENSE.txt) and [SQLite package terms](../src/licenses/Unlicense.txt) |
| Font and country flags | [Noto Sans SC](../src/licenses/NotoSansSC-OFL.txt) and [flag-icons](../src/licenses/flag-icons.txt) |
| GeoSite and GeoIP | [All routing sources, dates and changes](../src/licenses/ROUTING-SOURCES.txt), [SRS converter](../src/licenses/SRS-converters.txt), [domain-list-custom](../src/licenses/domain-list-custom-MIT.txt), [dnsmasq-china-list](../src/licenses/dnsmasq-China-WTFPL.txt), [WindowsSpyBlocker](../src/licenses/WindowsSpyBlocker-MIT.txt) and [china-operator-ip](../src/licenses/China-operator-MIT.txt) |

The package inventory includes build tools and dependencies restored for other platforms. Source notices can cover more code than was linked into the Windows binaries. Preserve the [complete licenses directory](../src/licenses/) when copying either distribution.

## Routing data

[GFWList](https://github.com/gfwlist/gfwlist/tree/a6a05373d52d1438605c48f715a0aa76a8701f22) and its contributors supply rules converted by the [upstream GeoSite pipeline](https://github.com/Loyalsoldier/v2ray-rules-dat/blob/186f503ea5b368a227e8d153bde51b20d39f8112/.github/workflows/run.yml). The [LGPL 2.1 text](../src/licenses/GFWList-LGPL-2.1.txt), [original list](../src/installer/GFWList-upstream.txt) and [all 4,474 compiled GFW entries in editable form](../src/installer/GFW-domains.txt) are included. Keep the list attribution with the SRS conversion. The [older PAC script](../src/v2rayN/ServiceLib/Sample/pac) also credits [Loukky](https://github.com/Loukky/gfwlist-by-loukky) through the embedded data notice.

This product includes GeoLite Data created by [MaxMind](https://www.maxmind.com/). The [upstream pipeline](https://github.com/2dust/v2rayN-core-bin/blob/dba8f9b8c4ab05a679bfea57c65548f4734a0fc3/.github/workflows/update-rules.yml) combines country and routing data in multiple formats. The bundled Country database was built on 17 December 2026 UTC. The [GeoLite CC BY-SA 4.0 terms](../src/licenses/GeoLite-CC-BY-SA-4.0.txt) apply to copyrightable GeoLite elements. The IP databases are unchanged in r9.

Keep routing files up to date. Replace old GeoLite data promptly and remove old copies within 30 days of a newer database release. See the [GeoLite terms](https://www.maxmind.com/en/geolite/eula) and [update guidance](https://dev.maxmind.com/geoip/geolite2-free-geolocation-data/). Before distributing an older package, review its data dates and refresh or withdraw stale downloads.

## Redistributing this build

Keep the corresponding source ZIP, checksums and notices available with both binaries. Preserve the upstream terms for the external programs and datasets. The Wintun license covers distribution alongside software using its permitted API. Do not offer the DLL separately. Keep the sing-box name and association restriction intact.

For a new build, compare each program with its publisher's release, review the data feeds and regenerate the inventories for any changed version. Verify the signed or published upstream digests where available. Confirm that the downloadable source, archive contents, local notices and data dates agree. The current checks apply to the pinned inputs only.

Return to the [project](../README.md) or [build V2rayF](../src/README.md).
