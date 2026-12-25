# V2rayF vs v2rayN for proxy chaining

[English overview](../README.md) · [معرفی فارسی](../README.fa.md) · [Two-proxy setup guide](PROXY-CHAINS.md)

**Both clients support proxy chains.** V2rayF is an independent Windows fork of v2rayN. Its main addition is a visual route bar above the server list. You can try different exits through a working entry, check the full route and save a combination you want to use again.

This comparison covers V2rayF **1.0.0-beta.2 r10** and the upstream **v2rayN 7.25.6** desktop workflow. It compares controls and use cases. Performance depends on the network, servers and protocols.

## One working entry, several possible exits

Suppose censorship on your network leaves only Istanbul reachable. You have valid profiles for Amsterdam and Frankfurt, and Istanbul can reach both. You want a Dutch exit for one task and a German exit for another.

| Task | V2rayF on Windows | v2rayN 7.25.6 |
| --- | --- | --- |
| Make a two-hop route | Right-click the Amsterdam exit, choose **Connect via…**, then select Istanbul as the entry. | Use **Add Proxy Chain** to put the profiles in order and save the chain. |
| Keep Istanbul and try Frankfurt | Double-click Frankfurt or choose it in **Quick Switch**. The session keeps the entry. | Edit the saved chain, create another one, or use a common previous proxy for a subscription group. |
| Check which server comes first | Read **Entry** and **Exit** in the bar above the server list. Drag a node to change the order. | Review the ordered members in the Proxy Chain editor or the previous and next proxy settings on the subscription group. |
| Reuse a combination | Choose **Save route** and recall it from **Routes**. Temporary chains stay out of the server list. | Save a Proxy Chain profile or keep the group settings for the subscription. |
| Choose a desktop platform | This beta targets Windows 10 and 11 x64, with English and Persian interfaces. | Upstream publishes clients for Windows, Linux and macOS. |

In either client, the exit must work from the entry. Websites see the public IP used by the exit for traffic that follows the chain. To check a change of country, verify the IP with the application you actually use.

## Which workflow fits?

- **Try V2rayF** if you often have to find a working route, want to keep one server fixed while changing another, or want the result of the full-chain test next to the route. The individual server list keeps its own measurements.
- **Consider v2rayN** if you already manage chains as saved profiles or subscription settings, or need an upstream desktop build for Linux or macOS. You can use those chaining features without switching clients.

V2rayF also includes the advanced Proxy Chain editor. The visual session workflow uses individual profiles that share a compatible Xray or sing-box core. Check [protocol and transport limits](PROXY-CHAINS.md#which-profiles-work-together) before relying on a combination.

## Sources and test scope

| Reference | What it documents |
| --- | --- |
| [v2rayN 7.25.6](https://github.com/2dust/v2rayN/releases/tag/7.25.6) and [upstream README](https://github.com/2dust/v2rayN/blob/7.25.6/README.md) | Release and desktop platforms |
| [Add Proxy Chain](https://github.com/2dust/v2rayN/blob/7.25.6/v2rayN/v2rayN.Desktop/Views/MainWindow.axaml#L48) and [member controls](https://github.com/2dust/v2rayN/blob/7.25.6/v2rayN/v2rayN.Desktop/Views/AddGroupServerWindow.axaml.cs#L43-L74) | Upstream chain editor and ordering |
| [Upstream proxy chain guide](https://github.com/2dust/v2rayN/wiki/Description-of-proxy-chain) and [subscription editor](https://github.com/2dust/v2rayN/blob/7.25.6/v2rayN/v2rayN.Desktop/Views/SubEditWindow.axaml#L227-L255) | Previous and next proxy settings for a group |
| [V2rayF release](https://github.com/V2rayF/Windows/releases/tag/v1.0.0-beta.2-r10), [route bar](../src/v2rayN/v2rayN.Desktop/Views/ProfilesView.Route.cs) and [session selection](../src/v2rayN/ServiceLib/ViewModels/MainWindowViewModel.SessionRoute.cs#L10-L26) | Entry selection, exit changes and saved routes |
| [Beta testing notes](TESTING.md#what-was-checked-in-r9) | Checks by revision and limits of the two-hop tests |

The cities are examples. In a [controlled test of V2rayF r9](TESTING.md#one-entry-two-restricted-exits), the destination saw the selected exit’s address in all four cases. This local test did not compare the two clients’ speed or measure their performance on a censored network.

[Build your first chain](PROXY-CHAINS.md#start-with-the-exit) · [Download V2rayF Beta 2](https://github.com/V2rayF/Windows/releases/tag/v1.0.0-beta.2-r10)
