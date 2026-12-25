using YamlDotNet.RepresentationModel;

namespace ServiceLib.Services.CoreConfig;

/// <summary>Applies system VPN precedence after custom outbounds and templates are merged.</summary>
public static class SystemVpnRouting
{
    public static string Apply(CoreConfigContext context, string content)
    {
        var vpnInterface = context.SystemVpnInterface;
        if (!context.IsWindows || vpnInterface.IsNullOrEmpty()
            || context.RunCoreType is not (ECoreType.Xray or ECoreType.sing_box or ECoreType.mihomo))
        {
            return content;
        }

        if (context.RunCoreType == ECoreType.mihomo)
        {
            return ApplyMihomo(content, vpnInterface);
        }

        var config = JsonNode.Parse(content)!.AsObject();
        if (context.RunCoreType == ECoreType.sing_box)
        {
            config["route"] ??= new JsonObject();
            config["route"]!["auto_detect_interface"] = false;
            config["route"]!["default_interface"] = vpnInterface;
            config["route"]!.AsObject().Remove("default_network_strategy");
            foreach (var key in new[] { "outbounds", "endpoints" })
            {
                foreach (var outbound in (config[key] as JsonArray ?? []).OfType<JsonObject>())
                {
                    ApplySingboxDialer(outbound, vpnInterface);
                }
            }
            foreach (var server in (config["dns"]?["servers"] as JsonArray ?? []).OfType<JsonObject>())
            {
                ApplySingboxDialer(server, vpnInterface);
            }
        }
        else
        {
            foreach (var outbound in (config["outbounds"] as JsonArray ?? []).OfType<JsonObject>())
            {
                ApplyXrayOutbound(outbound, vpnInterface);
            }
            // Xray's TUN auto setting otherwise pins even its local-mode DNS requests
            // to a physical NIC. Use the existing VPN as the upstream interface.
            foreach (var inbound in (config["inbounds"] as JsonArray ?? []).OfType<JsonObject>()
                         .Where(i => i["protocol"]?.ToString() == "tun"))
            {
                inbound["settings"] ??= new JsonObject();
                inbound["settings"]!["autoOutboundsInterface"] = vpnInterface;
            }
        }
        return JsonUtils.Serialize(config);
    }

    private static void ApplySingboxDialer(JsonObject dialer, string vpnInterface)
    {
        dialer.Remove("bind_interface");
        dialer.Remove("inet4_bind_address");
        dialer.Remove("inet6_bind_address");
        dialer.Remove("network_strategy");
        var type = dialer["type"]?.ToString();
        if (type is "block" or "dns" or "selector" or "urltest" or "hosts" or "fakeip" or "local" or "dhcp"
            || !string.IsNullOrEmpty(dialer["detour"]?.ToString())
            || IsLoopback(dialer["server"]?.ToString()))
        {
            return;
        }
        dialer["bind_interface"] = vpnInterface;
    }

    private static void ApplyXrayOutbound(JsonObject outbound, string vpnInterface)
    {
        outbound.Remove("sendThrough");
        var protocol = outbound["protocol"]?.ToString();
        if (protocol is "blackhole" or "dns" or "loopback")
        {
            return;
        }

        var settings = outbound["settings"];
        var address = settings?["address"]?.ToString()
                      ?? (settings?["servers"] as JsonArray)?.FirstOrDefault()?["address"]?.ToString()
                      ?? (settings?["vnext"] as JsonArray)?.FirstOrDefault()?["address"]?.ToString()
                      ?? (settings?["peers"] as JsonArray)?.FirstOrDefault()?["endpoint"]?.ToString();
        outbound["streamSettings"] ??= new JsonObject();
        var stream = outbound["streamSettings"]!.AsObject();
        ApplyXrayDialer(stream, vpnInterface, address);
        if (stream["xhttpSettings"]?["extra"]?["downloadSettings"] is JsonObject download)
        {
            ApplyXrayDialer(download, vpnInterface, download["address"]?.ToString() ?? address);
        }
    }

    private static void ApplyXrayDialer(JsonObject stream, string vpnInterface, string? address)
    {
        stream["sockopt"] ??= new JsonObject();
        var sockopt = stream["sockopt"]!.AsObject();
        sockopt.Remove("interface");
        if (string.IsNullOrEmpty(sockopt["dialerProxy"]?.ToString()) && !IsLoopback(address))
        {
            sockopt["interface"] = vpnInterface;
        }
    }

    private static bool IsLoopback(string? address)
    {
        if (string.IsNullOrEmpty(address))
        {
            return false;
        }
        if (Uri.TryCreate($"tcp://{address}", UriKind.Absolute, out var endpoint))
        {
            address = endpoint.Host.Trim('[', ']');
        }
        return address.Equals("localhost", StringComparison.OrdinalIgnoreCase)
               || IPAddress.TryParse(address, out var ip) && IPAddress.IsLoopback(ip);
    }

    private static string ApplyMihomo(string content, string vpnInterface)
    {
        var config = YamlUtils.FromYaml(content)
                     ?? throw new InvalidOperationException("Invalid mihomo configuration.");
        config.Children[new YamlScalarNode("interface-name")] = new YamlScalarNode(vpnInterface);
        if (config.Children.TryGetValue(new YamlScalarNode("tun"), out var tunNode) && tunNode is YamlMappingNode tun)
        {
            tun.Children[new YamlScalarNode("auto-detect-interface")] = new YamlScalarNode("false");
        }
        if (config.Children.TryGetValue(new YamlScalarNode("proxies"), out var proxies) && proxies is YamlSequenceNode sequence)
        {
            foreach (var proxy in sequence.Children.OfType<YamlMappingNode>())
            {
                proxy.Children.Remove(new YamlScalarNode("interface-name"));
                if (!proxy.Children.TryGetValue(new YamlScalarNode("server"), out var server) || !IsLoopback(server.ToString()))
                {
                    proxy.Children[new YamlScalarNode("interface-name")] = new YamlScalarNode(vpnInterface);
                }
            }
        }
        return YamlUtils.ToYaml(config);
    }
}
