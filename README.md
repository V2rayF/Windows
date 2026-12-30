<p align="center">
  <img src="docs/images/v2rayf.png" alt="V2rayF icon" width="92">
</p>
<h1 align="center">V2rayF</h1>
<p align="center">
  An open-source V2Ray client for Windows with visual proxy chaining.<br>
  Built on <a href="https://github.com/2dust/v2rayN">v2rayN</a> · Windows x64 · <strong>English</strong> · <a href="README.fa.md" lang="fa">فارسی</a>
</p>

<p align="center">
  <a href="https://github.com/V2rayF/Windows/releases/tag/v1.0.2"><img src="docs/images/download-beta.svg" width="318" alt="Download 1.0.2 for Windows x64"></a>
</p>

## Build proxy chains visually

**Use a working proxy to reach one your network blocks.** Suppose you need a Dutch IP address. Your network blocks direct access to your Amsterdam proxy, but Istanbul still works. If Istanbul can reach Amsterdam, set Istanbul as the **entry** and Amsterdam as the **exit**.

![A two-hop proxy chain from Istanbul to Amsterdam, with the add-hop control between the servers and the server list below](docs/images/V2rayF-Chain-List-Dark.png)

*The names and timings illustrate the controls. Click the result at the right to test the whole chain.*

Websites see the Amsterdam exit’s public IP for requests that follow this route. When censorship limits which proxies you can reach directly, you can keep a working entry and try exits in other countries.

[Chain setup and troubleshooting](docs/PROXY-CHAINS.md) · [V2rayF vs v2rayN](docs/V2RAYF-VS-V2RAYN.md)

## Download [V2rayF 1.0.2](https://github.com/V2rayF/Windows/releases/tag/v1.0.2)

**Upgrading from r9 or earlier?** Download 1.0.2 manually. Versions 1.0.1, 1.0.0 and Beta 2 r10 can find this release through the Windows system proxy. Stable builds check for newer stable releases. Use **Help → Check for V2rayF updates** to check now. The **Update** button appears when a newer compatible release is available. You choose when to [download and install it](docs/TESTING.md#check-for-client-updates).

[**Setup for Windows x64**](https://github.com/V2rayF/Windows/releases/download/v1.0.2/V2rayF-1.0.2-offline-setup-windows-x64.exe) · [**Portable ZIP**](https://github.com/V2rayF/Windows/releases/download/v1.0.2/V2rayF-1.0.2-offline-portable-windows-x64.zip) · [Application source](https://github.com/V2rayF/Windows/releases/download/v1.0.2/V2rayF-1.0.2-offline-source.zip) · [SHA-256](https://github.com/V2rayF/Windows/releases/download/v1.0.2/SHA256SUMS.txt)

**TUN fix in 1.0.2.** When a server works in Proxy but apps lose access in TUN, the Windows network service can now prepare the first Xray server address on IPv4-only connections. This also covers supported chains on IPv4-only and IPv6-only networks. [Check your connection and DNS settings](docs/TESTING.md#how-v2rayf-finds-your-server).

Both editions include .NET 10, Xray, sing-box, Mihomo and routing data for offline installation. **Bring your own server profiles or subscription.** This release is unsigned. [Verify the checksum](docs/TESTING.md#choose-an-edition) before running it.

- **Setup** installs for your account by default. **Install for all users** uses Program Files and preselects the optional network service. With the service installed, users can activate TUN without another administrator prompt. One session controls TUN at a time. Select **Stop** in that session to hand over control.
- **Portable** runs from a writable folder. Extract the entire ZIP and run `V2rayF.exe`.

Tested on Windows 11 x64. Windows 10 has not been verified. Setup and the optional service require Windows .NET Framework 4.8. [See the routing data changes in r9](docs/COMPONENTS.md#what-changed-in-r9).

**Using TUN?** The top-left dot turns green when the local connection is active. Select TUN again to reconnect. [Check the connection and see how to retry](docs/TESTING.md#check-the-active-tun-connection).

## Try a two-hop chain

1. Import two trusted profiles. You can paste a server link into the main window with **Ctrl+V**.
2. Right-click the **exit** you want (Amsterdam) and select **Connect via…**. You can do this even if that server fails a direct test.
3. Click the **entry** you can reach (Istanbul). Check the order in the route bar. **You choose the exit first, but traffic reaches the entry first.**
4. For a browser that follows Windows proxy settings, select **Proxy** mode and **Global** routing. Click the chain result to retest. Check the public IP in that browser using a service you trust.

Already using the exit? Hover over the line between your computer and the exit, click **+**, then choose the entry. Right-click the route bar and choose **Save route** to use it again.

## Why V2rayF?

### Keep the entry and try another exit

With the Istanbul–Amsterdam chain active, double-click Frankfurt to try a German exit through the same entry. The route bar shows the new order and tests the full path. The temporary chain stays out of your server list. [See the two-exit test](docs/TESTING.md#one-entry-two-restricted-exits).

<img src="docs/images/quick-switch.png" align="right" width="290" alt="Quick Switch comparing servers in the system tray">

### Switch from the tray

Left-click the tray icon to open **Quick Switch**. Pin up to three countries, compare the responding servers and choose one. The compact panel can stay on screen while you work.

### Find a server

Select one or more country flags to filter the results. Click the **Country** column to sort by country and latency. The globe button groups rows independently. Use **Grid** for cards or **List** for a compact table.

<br clear="right">

<details>
<summary>View the server list grouped by country</summary>

![A three-hop session route above the country-sorted server list in V2rayF](docs/images/country-list.png)

</details>

<details>
<summary><strong>Explore the light theme and Persian interface</strong></summary>

| Grid · Light | Country groups · Persian |
| :---: | :---: |
| [![Grid view in light mode](docs/images/grid-light.png)](docs/images/grid-light.png) | [![Persian interface in dark mode](docs/images/grid-fa.png)](docs/images/grid-fa.png) |

</details>

## Supported protocols

The route editor checks individual profiles against Xray and sing-box. Supported profile types include VLESS, VMess, Trojan, Shadowsocks, SOCKS, HTTP, Hysteria2, WireGuard, MASQUE, TUIC, AnyTLS and Naive. One core must support every hop and its transport settings. See [which profiles work together](docs/PROXY-CHAINS.md#which-profiles-work-together).

## Frequently asked questions

**Can I choose a specific IP or country?**

Choose an exit that provides the address or location you need. A provider can rotate addresses, and a country flag can come from the profile name. Check what the destination actually sees.

**Do I need TUN to use a proxy chain?**

A browser that uses Windows proxy settings can use the chain in **Proxy** mode. Some apps ignore those settings. [Check which mode fits your application](docs/PROXY-CHAINS.md#which-mode-should-i-use).

**What if the exit fails the server list test?**

That row shows an individual measurement. The route bar tests the path through the entry. An exit can work through the entry even when you cannot reach it directly. [Read the route status](docs/PROXY-CHAINS.md#what-the-test-means).

**Does v2rayN also support proxy chains?**

Yes. V2rayF adds a route bar for editing and testing a chain directly above the server list. [Compare the workflows](docs/V2RAYF-VS-V2RAYN.md).

## Testing and feedback

**Want to contribute code?** [Check whether an idea fits, build the Windows client and run a small route test](CONTRIBUTING.md). The test uses fictional routes and needs no proxy engines.

Read the [testing guide](docs/TESTING.md) for installation, multi-user behavior and known limitations. [Browse the source](src/) or [build the app and Setup](src/README.md). The named source ZIP matches the release tag's source tree. Work on `main` can include changes for a future release.

To report a problem, include reproducible steps and the affected Windows and client versions. **Keep subscription links, credentials, addresses and raw logs out of issues.** See the [reporting guidelines](CONTRIBUTING.md). [Report security issues privately](SECURITY.md).

## Project and license

V2rayF is an independent Windows fork of [2dust/v2rayN](https://github.com/2dust/v2rayN), based on version 7.25.6. It uses [Xray](https://github.com/XTLS/Xray-core), [sing-box](https://github.com/SagerNet/sing-box) and [mihomo](https://github.com/MetaCubeX/mihomo) as separate connection engines.

Copyright © 2017–2026 2dust and contributors. Changes © 2026 V2rayF contributors. The application is distributed under the [GNU General Public License v3](LICENSE), without warranty. This product includes GeoLite Data created by [MaxMind](https://www.maxmind.com/). See [component credits and terms](docs/COMPONENTS.md). Country marks use [flag-icons](https://github.com/lipis/flag-icons) under the [MIT license](docs/flag-icons-LICENSE.txt).
