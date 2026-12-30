# Testing V2rayF 1.0.2

Testing covered Windows 11 x64. Windows 10 has not been verified. Download [V2rayF 1.0.2](https://github.com/V2rayF/Windows/releases/tag/v1.0.2) and `SHA256SUMS.txt`. The builds are unsigned. Stop if the checksum differs or your security software reports a problem.

## Choose an edition

Run `Get-FileHash -Algorithm SHA256 .\V2rayF-1.0.2-offline-setup-windows-x64.exe` in the download folder and compare the result with the matching line in `SHA256SUMS.txt`. For Portable, substitute the ZIP filename.

| Edition | How to start |
| --- | --- |
| Setup for your account | Keep the default selection. The app installs under `%LOCALAPPDATA%\Programs\V2rayF`. |
| Setup for all users | Select **Install for all users**. The app installs under Program Files. Leave the optional network service selected to test shared TUN access. |
| Portable | Extract the whole ZIP into a new writable folder and run `V2rayF.exe`. Keep the DLLs and `bin` folder together. |

Both downloads include the .NET 10 runtime, Xray, sing-box, Mihomo and routing data. Setup and the optional service also use Windows .NET Framework 4.8. No core download is needed on first launch.

Use an isolated test PC, record the initial Windows proxy and DNS settings and close other proxy clients before testing. A fresh data folder should contain no subscriptions or server profiles. Import a trusted test profile.

## Check for client updates

Open **Help → Check for V2rayF updates**. V2rayF also checks the public GitHub release list about ten seconds after launch and every six hours while running. Checks require a Windows system proxy. If one is unavailable, the client skips the request. Versions 1.0.1, 1.0.0 and Beta 2 r10 can find 1.0.2. Stable builds ignore previews.

On the current release, dismiss the result with **Done**. When the **Update** button appears, select it to see the new version and open its GitHub page. Download your edition and verify its checksum. Back up your profiles, stop the connection and exit from the tray before upgrading. For an all-users installation, exit in every session. Run Setup with the same installation scope or extract Portable to a fresh folder. Keep your previous data until you verify the upgrade.

## Check the active TUN connection

Select **TUN**. The top-left dot and the TUN control turn green when the local connection is active. The dot stays neutral while connecting. Check an app that uses the tunnel to verify internet access. You can select **TUN** again to reconnect. Server and chain latency checks stay in the server list.

If the previous mode stays selected after a DNS error, keep using the working connection or retry when DNS is available.

### How V2rayF finds your server

With automatic and strict routing, a server name may need DNS to start a tunnel that will itself carry DNS. On a network with one clear IPv4-only or IPv6-only uplink, the Windows service edition can find the first Xray server before changing routes. For an ordered chain, the client looks up only the first hop. Later server names stay with their preceding hops.

When a local proxy is running, V2rayF first asks your Remote DNS servers through that proxy. The proxy follows its own routing rules and may need to resolve its server to connect. If the old exit stops responding, the client can reuse a recent address for the same first hop. A fresh answer takes priority. With no usable answer, the service edition asks Windows. The network resolver can see the server name during local lookup. If neither path works, the switch can stop before disconnecting the current proxy.

During a continuous TUN session, up to eight first-hop answers stay in memory for reuse for up to five minutes. Reuse requires the same adapter, local addresses, gateway, address family and DNS settings. Reconnecting with a remembered address does not extend its lifetime. Stopping or leaving TUN clears the list. The profile, TLS name and saved DNS settings stay intact. The standalone adapter keeps its previous single-server IPv6 behavior. Dual-stack networks, custom DNS templates, explicit host mappings, unsupported groups and existing IP addresses keep their previous behavior.

Try the same server in Proxy and TUN. For a chain, change only its exit and check an app through the new route. Then check a different first hop.

Switching to **Proxy** can let applications that ignore Windows proxy settings connect directly. **Stop** allows direct connections, including after a Kill Switch block.

## Check a two-hop chain

Follow the [two-hop walkthrough](../README.md#try-a-two-hop-chain) and [verify the exit IP](PROXY-CHAINS.md#verify-the-route-and-the-public-ip). Retest the chain, then stop one test endpoint. Confirm that new requests fail instead of silently taking a different route. Restore the endpoint and test again. Check DNS, IPv4 and IPv6 separately on your isolated test network.

## Test the shared network service

An ordinary app update keeps an installed service. The service selects the uplink independently on IPv6-only networks. If you already have a service and encounter this issue, check with the administrator who installed it before removing or replacing it. The service affects all accounts. Stop connections and exit the app in every session first.

1. On a PC without an existing V2rayF service, run the all-users installation with the service selected. Expect one administrator prompt for the app and service together.
2. Leave **Always run as administrator** off. Launch the installed client in one account and activate TUN. Check for unexpected prompts.
3. Use **Switch user** to enter a second account. Keep the first account signed in. Open the installed client and check that its profiles are separate.
4. Try to take control of TUN from the second account. Expect a busy message. Verify that the first connection keeps working.
5. Select **Stop** in the owning account. The second account can now activate TUN without a new administrator prompt. Repeat in the other direction.

TUN and network blocks affect the whole PC. Only one session controls them at a time. If a crash leaves traffic blocked, reopen the installed app under the owning account and reconnect or select **Stop**.

## Check the experience

| Test | Expected result |
| --- | --- |
| Add a trusted test profile | The server appears in List and Grid. |
| Filter by country and change the sort | Filtering and grouping remain independent. |
| Pin a country in Quick Switch | The shortcut remains available after restarting. |
| Switch between light and dark themes | Controls and status labels remain readable. |
| Change the language to Persian | Labels align correctly and addresses remain readable. |
| Test a session route | The hop order matches the route you selected. |
| Select Proxy, then Off | The prior Windows configuration returns if it has not been changed externally. |
| Test TUN on an isolated PC | Verify routing and DNS separately. Record any unexpected traffic. |
| Stop, then Exit from the tray | The client closes. Check that the old system settings are restored. |

## What was checked in 1.0.2

Automated tests cover IPv4 and IPv6 route selection, resolver fallback, first-hop reuse and expiry, chain order, changed selections and configuration generation. The desktop checks cover the green connection dot and pending mode in English and Persian. Isolated Xray tests exchanged data through a single server and a two-hop chain on loopback, including VMess over WebSocket. A separate local TLS test could not verify the test certificate because a security product presented a different one. Keep certificate checks enabled. These results do not establish live TUN connectivity on your network.

## What was checked in 1.0.1

Testing covered several 1.0.1 builds. We repeated the server lookup checks on the packaged fix with an empty Windows DNS cache. The Windows 11 x64 test machine used a private virtual switch with no internet uplink. We installed 1.0.0 for all users and upgraded it with the 1.0.1 installer. The existing network service remained at 1.0.0. After removing the idle test service, another run of Setup installed the 1.0.1 service.

We sent IPv4 and IPv6 traffic through the Windows TUN adapter and verified Windows DNS answers at a local test server. The 1.0.1 desktop worked with both service versions in the IPv6-only test. We also tested an IPv4-only uplink and an elevated Portable client without a service. With Portable, adding an IPv4 route cleared the previous test result. Traffic and DNS still worked after the route was withdrawn. An earlier build kept the existing proxy and its process when the required custom DNS address had no route.

When the server refused requests, the manual test showed **Unconfirmed** and TUN stayed selected. After recovery the next test passed. These checks used synthetic servers and DNS responses. Internet providers, third-party licensing services and Windows 10 were outside this test.

The Windows installer passed 308 isolated checks and 65 offscreen window checks. A separate set of 26 checks used synthetic data and simulated registration to test upgrade from 1.0.0, rollback, open files and removal. With simulated release listings, the packaged 1.0.0 client offered 1.0.1 with either Windows download. Neither stable client offered a draft or preview.

Setup embeds the same 91-file Portable ZIP. All 25 engine and routing files matched the previous release. Rebuilding the 499-file source ZIP reproduced the checked managed code and resources. The application executable differed at the byte level.

## What was checked in 1.0.0

The installer passed 308 isolated checks and 65 offscreen window checks. Another 26 checks covered upgrading from r10, keeping user data, handling open files, rolling back an interrupted replacement and uninstalling. These used temporary folders, simulated registration and synthetic data. The preceding Windows 11 candidate was also tested with a real standard-user elevation prompt and tray Exit.

Checks using the packaged clients and simulated release metadata confirmed that r10 offers 1.0.0 with either Windows download, while 1.0.0 ignores its own release and newer previews. The source rebuild matched the checked managed code and resources. Build metadata can change the executable hash.

## What was checked in r10

The source ZIP contains 495 files that match the repository's `src` directory. Rebuilding the archive reproduced the checked code and resources. The packaged executable can differ in build metadata. Setup embeds the same 91-file Portable ZIP. All 25 engine and routing files matched the previous release.

Tests covered manual checks against GitHub, a simulated newer release, English and Persian controls, update failures and dismissal. The installer harness passed 308 isolated checks and 65 offscreen window checks. These checks simulate registry and service operations.

## What was checked in r9

The automated suite passed 2,349 application checks, 308 isolated installer checks and 65 offscreen window checks. The installer harness simulates registry and service operations. Rebuilding the named source archive reproduced the checked code and resources. The packaged executable can differ in build metadata.

The source ZIP has 492 files and matches the repository's src directory. All 25 bin files passed the release hashes. Xray loaded the new GeoSite data in configuration test mode. All 15 SRS files were decompiled with the bundled sing-box. A separate rebuild of the ad category reproduced the exact bytes of both changed routing files. See [sources and coverage](COMPONENTS.md#what-changed-in-r9).

### One entry, two restricted exits

Can a working proxy reach an exit that rejects a direct connection? We tested this case on Windows using the r9 route generator and the two bundled engines. All listeners and requests stayed on the same PC.

1. Create a SOCKS5 entry, two SOCKS5 exits and a destination that reports the address of its immediate peer. Give the entry and each exit distinct loopback source addresses.
2. Configure both exits to accept requests only from the entry. Request the destination through each exit without the entry. Both requests must be refused and the destination must receive nothing.
3. Build two routes with the same entry and different exits. For each engine, use the generated outbound pairs in an isolated configuration with a local HTTP listener and no direct fallback. Substitute the fixture ports.
4. Send a request through each route. Check the order recorded by the two proxies and the peer address reported by the destination.

| Route | Xray 26.11.9 | sing-box 1.14.3 |
| --- | --- | --- |
| Entry → Exit A | Exit A observed | Exit A observed |
| Entry → Exit B | Exit B observed | Exit B observed |

Both direct controls were refused. All four two-hop requests reached the destination through the expected entry and exit. The fixture changed the active configuration between runs. This checks the generated SOCKS routes and the source address seen at the destination. It does not test the UI, public IP geolocation, TUN or a live filtering network.

## Earlier network tests

The r8 two-hop test used V2rayF-generated SOCKS outbounds with dedicated local listeners and no direct fallback. Both packaged Xray and sing-box reached HTTPS and IPv4 destinations via the Windows system proxy, resolved A and AAAA records over HTTPS, stopped forwarding new requests when the exit refused them and recovered when it returned. A separate local two-hop test reached an IPv6 listener. The external IPv6 control also failed through the Windows proxy. These checks do not establish DNS leak protection, TUN coverage or public IPv6 reachability.

## Known limits

- Version 1.0.0 includes YamlDotNet 18.1.2 to address [GHSA-r5w3-c3gf-w53h](https://github.com/advisories/GHSA-r5w3-c3gf-w53h). Use trusted profiles. If a YAML merge fails, check for duplicate keys in the inherited and local settings.

- Windows 11 testing with r9 showed intermittent delays around a second user's first sign-in and concurrent browser launches. Testing continues. Stop the active connection before switching users on a shared computer.
- Footer notifications can remain for three minutes. When reporting a message, include what you clicked and whether the connection still worked.
- The client keeps proxy restore points in memory. Check Windows settings manually after a crash.
- Country labels inferred from profile names can be inaccurate. Download speed tests consume bandwidth.
- The client checks GitHub for new versions. Download and installation are manual. Connection engines and routing data have separate update controls.
- Never share a used application folder. The all-users edition stores per-account data under `%LOCALAPPDATA%\V2rayF\Machine`. Uninstalling the app preserves this data.

Return to the [project overview](../README.md) or read the [reporting guidelines](../CONTRIBUTING.md).
