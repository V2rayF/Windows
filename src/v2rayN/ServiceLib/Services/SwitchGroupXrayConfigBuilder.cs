namespace ServiceLib.Services;

/// <summary>Creates a deterministic Xray balancer, loopback selector and isolated probe paths.</summary>
public static class SwitchGroupXrayConfigBuilder
{
    public static JsonObject Build(JsonObject baseline, IReadOnlyCollection<string> replacedTags,
        IReadOnlyList<SwitchGroupCandidateConfig> candidates, string initialId, int controllerPort,
        string balancerTag, string probeUsername, string probePassword)
    {
        if (candidates.Count == 0 || candidates.Select(candidate => candidate.ProfileId).Distinct().Count() != candidates.Count
            || candidates.Select(candidate => candidate.ProbePort).Append(controllerPort).Distinct().Count() != candidates.Count + 1
            || candidates.Any(candidate => candidate.ProbePort is < 1 or > 65535) || controllerPort is < 1 or > 65535
            || string.IsNullOrEmpty(balancerTag) || string.IsNullOrEmpty(probeUsername) || string.IsNullOrEmpty(probePassword))
            throw new ArgumentException("Invalid Xray switch-group runtime configuration.");
        var initial = candidates.SingleOrDefault(candidate => candidate.ProfileId == initialId)
            ?? throw new ArgumentException("The selected proxy is not a group member.");
        var occupiedPorts = (baseline["inbounds"] as JsonArray ?? [])
            .Select(node => node?["port"]?.GetValue<int>() ?? 0).ToHashSet();
        if (Uri.TryCreate("http://" + baseline["metrics"]?["listen"]?.GetValue<string>(), UriKind.Absolute, out var metrics))
            occupiedPorts.Add(metrics.Port);
        if (candidates.Select(candidate => candidate.ProbePort).Append(controllerPort).Any(occupiedPorts.Contains))
            throw new ArgumentException("Xray switch-group ports overlap an existing listener.");
        var config = baseline.DeepClone().AsObject();
        var outbounds = config["outbounds"]!.AsArray();
        for (var i = outbounds.Count - 1; i >= 0; i--)
            if (replacedTags.Contains(outbounds[i]?["tag"]?.GetValue<string>() ?? "")) outbounds.RemoveAt(i);
        var inbounds = config["inbounds"]!.AsArray();
        config["routing"] ??= new JsonObject();
        if (config["routing"]?["balancers"] is JsonArray { Count: > 0 })
            throw new NotSupportedException("Xray switch groups cannot replace an existing routing balancer.");
        config["routing"]!["rules"] ??= new JsonArray();
        var rules = config["routing"]!["rules"]!.AsArray();
        var tags = outbounds.Select(node => node?["tag"]?.GetValue<string>() ?? "").ToHashSet();
        var loopbackTag = balancerTag + "-ingress";

        foreach (var candidate in candidates)
        {
            var nodes = candidate.Config["outbounds"] as JsonArray ?? [];
            if (!nodes.Any(node => node?["tag"]?.GetValue<string>() == candidate.OutboundTag))
                throw new InvalidOperationException("An Xray group member has no usable outbound.");
            foreach (var node in nodes)
            {
                var tag = node?["tag"]?.GetValue<string>();
                if (string.IsNullOrEmpty(tag) || !tags.Add(tag))
                    throw new InvalidOperationException("Duplicate Xray switch-group outbound tag.");
                if (tag != candidate.OutboundTag && tag.StartsWith(Global.ProxyTag, StringComparison.Ordinal))
                    throw new InvalidOperationException("An Xray candidate helper would duplicate proxy statistics.");
                outbounds.Add(node!.DeepClone());
            }
            var inboundTag = candidate.OutboundTag + "-probe";
            inbounds.Add(new JsonObject
            {
                ["tag"] = inboundTag, ["listen"] = Global.Loopback, ["port"] = candidate.ProbePort,
                ["protocol"] = "socks", ["settings"] = new JsonObject
                {
                    ["auth"] = "password", ["udp"] = false,
                    ["accounts"] = new JsonArray(new JsonObject { ["user"] = probeUsername, ["pass"] = probePassword })
                }
            });
            rules.Insert(0, new JsonObject
            {
                ["type"] = "field", ["inboundTag"] = new JsonArray(JsonValue.Create(inboundTag)),
                ["outboundTag"] = candidate.OutboundTag
            });
        }
        if (!tags.Add(Global.ProxyTag)
            || tags.Any(tag => tag != initial.OutboundTag && tag.StartsWith(initial.OutboundTag, StringComparison.Ordinal)))
            throw new InvalidOperationException("The Xray selector conflicts with another outbound.");

        // Existing proxy routing and the default outbound keep the stable tag. A loopback
        // re-enters only this first rule, preserving direct/block user rules on the initial pass.
        outbounds.Insert(0, new JsonObject
        {
            ["tag"] = Global.ProxyTag, ["protocol"] = "loopback",
            ["settings"] = new JsonObject { ["inboundTag"] = loopbackTag }
        });
        rules.Insert(0, new JsonObject
        {
            ["type"] = "field", ["inboundTag"] = new JsonArray(JsonValue.Create(loopbackTag)),
            ["balancerTag"] = balancerTag
        });
        config["routing"]!["balancers"] = new JsonArray(new JsonObject
        {
            ["tag"] = balancerTag,
            // Xray selectors match prefixes. This unique exact prefix makes startup and any
            // absent override deterministic; application bo overrides can select any member.
            ["selector"] = new JsonArray(JsonValue.Create(initial.OutboundTag)),
            ["strategy"] = new JsonObject { ["type"] = "random" }
        });
        config.Remove("observatory");
        config.Remove("burstObservatory");
        config["api"] = new JsonObject
        {
            ["listen"] = $"{Global.Loopback}:{controllerPort}", ["tag"] = balancerTag + "-api",
            ["services"] = new JsonArray(JsonValue.Create("RoutingService"), JsonValue.Create("HandlerService"))
        };
        return config;
    }
}
