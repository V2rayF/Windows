namespace ServiceLib.Services.CoreConfig;

/// <summary>Lets Windows route test traffic like an ordinary application.</summary>
public static class SpeedtestSystemRouting
{
    public static string Apply(CoreConfigContext context, string content)
    {
        if (!context.IsWindows) return SystemVpnRouting.Apply(context, content);
        var config = JsonNode.Parse(content)!.AsObject();
        if (context.RunCoreType == ECoreType.sing_box)
        {
            config["route"] ??= new JsonObject();
            var route = config["route"]!.AsObject();
            // auto-detection is a loop-prevention policy for a TUN owner. Test
            // processes do not own a TUN and must follow the OS default route.
            route["auto_detect_interface"] = false;
            route.Remove("default_interface");
            route.Remove("default_network_strategy");
            foreach (var key in new[] { "outbounds", "endpoints" })
            {
                foreach (var dialer in (config[key] as JsonArray ?? []).OfType<JsonObject>()) ClearSingboxBinding(dialer);
            }
            foreach (var server in (config["dns"]?["servers"] as JsonArray ?? []).OfType<JsonObject>()) ClearSingboxBinding(server);
        }
        else if (context.RunCoreType == ECoreType.Xray)
        {
            foreach (var outbound in (config["outbounds"] as JsonArray ?? []).OfType<JsonObject>())
            {
                outbound.Remove("sendThrough");
                if (outbound["streamSettings"] is not JsonObject stream) continue;
                (stream["sockopt"] as JsonObject)?.Remove("interface");
                if (stream["xhttpSettings"]?["extra"]?["downloadSettings"] is JsonObject download)
                {
                    (download["sockopt"] as JsonObject)?.Remove("interface");
                }
            }
        }
        return JsonUtils.Serialize(config);
    }

    private static void ClearSingboxBinding(JsonObject dialer)
    {
        dialer.Remove("bind_interface");
        dialer.Remove("inet4_bind_address");
        dialer.Remove("inet6_bind_address");
        dialer.Remove("network_strategy");
    }
}
