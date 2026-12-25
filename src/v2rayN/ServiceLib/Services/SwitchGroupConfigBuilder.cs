namespace ServiceLib.Services;

public sealed record SwitchGroupCandidateConfig(string ProfileId, string OutboundTag, int ProbePort, JsonObject Config);

/// <summary>Assembles one persistent core with a stable selector and independent probe paths.</summary>
public static class SwitchGroupConfigBuilder
{
    public static JsonObject Build(JsonObject baseline, IReadOnlyCollection<string> replacedTags,
        IReadOnlyList<SwitchGroupCandidateConfig> candidates, string initialId, int controllerPort, string secret,
        string probeUsername, string probePassword)
    {
        if (candidates.Count == 0 || candidates.Select(c => c.ProfileId).Distinct().Count() != candidates.Count
            || candidates.Select(c => c.ProbePort).Append(controllerPort).Distinct().Count() != candidates.Count + 1
            || candidates.Any(c => c.ProbePort is < 1 or > 65535) || controllerPort is < 1 or > 65535
            || string.IsNullOrEmpty(secret) || string.IsNullOrEmpty(probeUsername) || string.IsNullOrEmpty(probePassword))
        {
            throw new ArgumentException("Invalid switch-group runtime configuration.");
        }
        var initial = candidates.SingleOrDefault(c => c.ProfileId == initialId)
            ?? throw new ArgumentException("The selected proxy is not a group member.");
        var listenerPorts = (baseline["inbounds"] as JsonArray ?? [])
            .Select(n => n?["listen_port"]?.GetValue<int>() ?? 0).Where(port => port > 0).ToHashSet();
        if (candidates.Select(c => c.ProbePort).Append(controllerPort).Any(listenerPorts.Contains))
        {
            throw new ArgumentException("Switch-group ports conflict with an existing application listener.");
        }
        var config = baseline.DeepClone().AsObject();
        var outbounds = config["outbounds"]!.AsArray();
        var endpoints = config["endpoints"] as JsonArray ?? new JsonArray();
        RemoveReplaced(outbounds, replacedTags);
        RemoveReplaced(endpoints, replacedTags);
        config["endpoints"] = endpoints;
        var inbounds = config["inbounds"]!.AsArray();
        var rules = config["route"]!["rules"]!.AsArray();
        var availableTags = outbounds.Concat(endpoints).Select(n => n?["tag"]?.GetValue<string>() ?? "").ToHashSet();

        foreach (var candidate in candidates)
        {
            var candidateNodes = (candidate.Config["outbounds"] as JsonArray ?? [])
                .Concat(candidate.Config["endpoints"] as JsonArray ?? []).ToArray();
            if (!candidateNodes.Any(n => n?["tag"]?.GetValue<string>() == candidate.OutboundTag))
            {
                throw new InvalidOperationException("A group member has no usable outbound.");
            }
            var candidateTags = candidateNodes.Select(n => n?["tag"]?.GetValue<string>() ?? "").ToHashSet();
            if (candidateNodes.Any(n => n?["type"]?.GetValue<string>() is "selector" or "urltest"
                || (n?["detour"]?.GetValue<string>() is { Length: > 0 } detour && !candidateTags.Contains(detour))))
            {
                throw new InvalidOperationException("A candidate path must remain inside its declared proxy chain.");
            }
            foreach (var key in new[] { "outbounds", "endpoints" })
            {
                var target = key == "outbounds" ? outbounds : endpoints;
                foreach (var node in candidate.Config[key] as JsonArray ?? [])
                {
                    var tag = node?["tag"]?.GetValue<string>();
                    if (string.IsNullOrEmpty(tag) || !availableTags.Add(tag))
                    {
                        throw new InvalidOperationException("Duplicate switch-group outbound tag.");
                    }
                    target.Add(node!.DeepClone());
                }
            }
            var inboundTag = candidate.OutboundTag + "-probe";
            inbounds.Add(new JsonObject
            {
                ["type"] = "socks", ["tag"] = inboundTag, ["listen"] = Global.Loopback,
                ["listen_port"] = candidate.ProbePort,
                ["users"] = new JsonArray(new JsonObject { ["username"] = probeUsername, ["password"] = probePassword })
            });
            // This must precede user, TUN and global-mode rules. It cannot recurse through the selector.
            rules.Insert(0, new JsonObject
            {
                ["inbound"] = new JsonArray(JsonValue.Create(inboundTag)), ["action"] = "route",
                ["outbound"] = candidate.OutboundTag
            });
        }
        if (!availableTags.Add(Global.ProxyTag))
        {
            throw new InvalidOperationException("The switch-group selector conflicts with another outbound.");
        }
        outbounds.Insert(0, new JsonObject
        {
            ["type"] = "selector", ["tag"] = Global.ProxyTag,
            ["outbounds"] = new JsonArray(candidates.Select(c => (JsonNode?)JsonValue.Create(c.OutboundTag)).ToArray()),
            ["default"] = initial.OutboundTag, ["interrupt_exist_connections"] = false
        });
        config["experimental"] ??= new JsonObject();
        var clashApi = config["experimental"]!["clash_api"] as JsonObject ?? new JsonObject();
        clashApi["external_controller"] = $"{Global.Loopback}:{controllerPort}";
        clashApi["secret"] = secret;
        config["experimental"]!["clash_api"] = clashApi;
        // Candidate tags contain a fresh runtime ID. Cached choices from another runtime
        // cannot name these members; startup also commits and verifies the initial choice.
        // Preserve the cache's DNS/FakeIP settings and the existing Clash mode.
        if (endpoints.Count == 0) config.Remove("endpoints");
        return config;
    }

    private static void RemoveReplaced(JsonArray nodes, IReadOnlyCollection<string> replacedTags)
    {
        for (var i = nodes.Count - 1; i >= 0; i--)
        {
            if (replacedTags.Contains(nodes[i]?["tag"]?.GetValue<string>() ?? "")) nodes.RemoveAt(i);
        }
    }
}
