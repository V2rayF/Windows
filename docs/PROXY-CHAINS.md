# How to chain two proxies on Windows with V2rayF

[English overview](../README.md) · [راهنمای فارسی](../README.fa.md) · [Compare with v2rayN](V2RAYF-VS-V2RAYN.md)

You want a Dutch IP address, but your network filters connections to your Amsterdam proxy. Your Istanbul proxy still works. If Istanbul can reach Amsterdam, you can connect through Istanbul and keep Amsterdam as the exit.

**Your PC → Istanbul (entry) → Amsterdam (exit) → Website**

The **entry** is the server your computer connects to first. The **exit** makes the connection to the website. For requests sent through both, the site sees the exit's public IP. This gives you more choices of exit country when censorship limits which servers you can contact directly.

[See how we checked two restricted exits through one entry](TESTING.md#one-entry-two-restricted-exits) using local test servers.

You need two distinct, trusted server profiles. The exit must still be online, accept your credentials and be reachable from the entry. Chaining cannot bring an offline server back online or assign an address the exit provider does not offer.

## Start with the exit

1. [Install V2rayF or extract Portable](TESTING.md#choose-an-edition). Import each server link with **Ctrl+V** in the main window, or use profiles from a trusted subscription.
2. In the server list, **right-click Amsterdam** and select **Connect via…**. This tells V2rayF which server you want as the exit. It does not require a successful direct connection to Amsterdam.
3. **Click Istanbul** to supply the entry. V2rayF checks the configuration and applies the route. An accepted edit reloads the core, which may interrupt existing connections. Press **Esc** to cancel a selection before committing it.
4. Read the bar from the computer icon to the globe. Check that Istanbul is labeled **Entry** and Amsterdam **Exit**. Reversing them would require your PC to reach Amsterdam first.

![V2rayF route bar with Istanbul as entry, Amsterdam as exit and a separate end-to-end result above the server list](images/V2rayF-Chain-List-Dark.png)

*Illustrative data. The row times are individual samples. The result on the right belongs to the whole route.*

If the exit is already active, hover over the line **between the computer and the exit**. Click **+** and select the entry. You can also drag a server row or card onto that line. Once the chain has two servers, the **+** between them adds an intermediate hop.

## Verify the route and the public IP

1. Set **Routing** to **Global** for this check. For a browser that honors Windows proxy settings, use **Proxy** mode. Changing the mode can affect other applications on the PC.
2. Check the result at the right of the route bar. Click the time or **Retry** to run the test again.
3. In the application you plan to use, open a trusted public IP check or a destination you control. Compare the observed address with your exit provider's information. If location matters, check how the service you use identifies that address.
4. To try a different country, keep Istanbul and double-click another compatible server, such as Frankfurt. Verify that only the exit changed. Repeat the IP check.

Some providers rotate or share public IPs. A server's connection address can differ from its public outbound address. A country flag may come from the server name. If a service requires a particular IP, use an exit that provides it and verify the actual address.

## What the test means

| What you see | How to interpret it |
| --- | --- |
| **Core running** | The local proxy process started. Check the route and the application separately. |
| **Connected** and a time | The configured test URL answered through the active route. The time is the best successful HTTP sample of two. |
| **Test failed** | The request failed. Check whether the entry works, whether it can reach the exit and whether the test destination responds. Then click **Retry**. |
| **Direct** | The selected routing sends the test around the chain. Choose **Global** to test the chain. |
| **Unverified** | V2rayF cannot determine that the current rules send the test through every hop. Review routing and the test URL. |
| The exit row times out but the route connects | This is possible when the exit is reachable only through the entry. Verify the IP in the application you care about. |

The server list's **Test latency** action measures individual servers. Adding their times does not predict the chain result. The route test uses the local SOCKS listener, so it can succeed even when a particular application ignores the Windows proxy.

### Which mode should I use?

| Control | Effect |
| --- | --- |
| **Proxy** | Applies V2rayF to Windows proxy settings. Check that your app follows them. |
| **TUN** | Starts a virtual tunnel. Check traffic, DNS and IPv6 separately on your system. One Windows session controls TUN at a time. |
| **Off** | Releases V2rayF's Windows proxy setting and exits TUN. Local listeners can remain active. |
| **Stop** | Shuts down the local core. |

**Global** and **Direct** are routing choices inside the client. A successful request to one test URL cannot establish that all applications, DNS requests or IPv6 traffic follow the same route. See [test coverage and limits](TESTING.md#earlier-network-tests) for the checks performed on earlier releases.

## Change or save a route

| Goal | Action |
| --- | --- |
| Keep the working entry | Double-click a different exit in the server list, or use **Quick Switch** from the tray. |
| Replace one server | Click its node and choose another server, or drag a row onto that node. |
| Reorder the route | Drag a node onto a line to move it, or onto another node to swap them. |
| Undo a change | Right-click the route bar and choose **Undo route change** when available. |
| Remove the entry | **Keep exit only** removes the preceding hops. Use it only when the exit is reachable on its own. |
| Save for later | Right-click the route bar and choose **Save route**. Open **… → Routes**, select the saved route and choose **Connect** to recall it. |

A session chain stays out of the server list. It survives **Stop** and **Start** during the same app session. After restarting V2rayF, recall the saved route manually. A bookmark references the original profiles. If a subscription replaces a required server, select its replacement and save the revised route.

## Which profiles work together?

The visual editor requires a different individual profile for each hop. V2rayF checks the whole route against Xray and sing-box and needs one compatible core for all hops. Mihomo is bundled for other configurations.

| Profile types checked by the visual editor | Candidate cores |
| --- | --- |
| VLESS, VMess, Trojan, Shadowsocks, SOCKS, HTTP, Hysteria2, WireGuard, MASQUE | Xray or sing-box |
| TUIC, AnyTLS, Naive | sing-box |

The protocol name is only the first check. Transport settings, credentials and the actual network path also matter. For example, an HTTP entry cannot carry the UDP connection required by a Hysteria2 exit. The editor rejects that pairing. A TUIC hop requires sing-box, so the other hop must also work with sing-box.

If **Connect via…** is unavailable, select one individual server. Groups and custom outbounds use the advanced configuration workflow. If a change fails, read the active route again before sending traffic.

For the implementation, see [route validation](../src/v2rayN/ServiceLib/Handler/Builder/SessionRoute.cs), [supported profile types](../src/v2rayN/ServiceLib/Global.cs#L368-L397), [transport checks](../src/v2rayN/ServiceLib/Handler/Builder/TwoHopProxyChain.cs), [route controls](../src/v2rayN/v2rayN.Desktop/Views/ProfilesView.Route.cs) and [health checks](../src/v2rayN/ServiceLib/ViewModels/ChainHealth.cs).

[Back to V2rayF](../README.md) · [Report a problem without sharing server details](../CONTRIBUTING.md)
