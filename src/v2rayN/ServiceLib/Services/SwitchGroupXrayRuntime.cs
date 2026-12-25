namespace ServiceLib.Services;

internal static class SwitchGroupXrayRuntime
{
    internal static async Task<SwitchGroupRuntime> StartAsync(Config config, IReadOnlyList<ProfileItem> members,
        string initialId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (config.TunModeItem.EnableTun) throw new NotSupportedException("Switch groups are unavailable while TUN is enabled.");
        var snapshot = JsonUtils.DeepCopy(config);
        var contexts = new List<(string Id, CoreConfigContext Context)>();
        foreach (var source in members)
        {
            ct.ThrowIfCancellationRequested();
            if (source.ConfigType is EConfigType.Custom or EConfigType.Outbound or EConfigType.PolicyGroup)
                throw new NotSupportedException("This group contains an unsupported custom or policy profile.");
            await RequireSubscriptionHops(source);
            var member = JsonUtils.DeepCopy(source);
            member.CoreType = ECoreType.Xray;
            var built = await CoreConfigContextBuilder.BuildAll(snapshot, member);
            if (!built.Success || built.MainResult.Context.RunCoreType != ECoreType.Xray)
                throw new NotSupportedException("A group member or its declared proxy hops is incompatible with Xray.");
            var context = built.MainResult.Context;
            if (context.FullConfigTemplate is { Enabled: true } || built.PreSocksResult != null)
                throw new NotSupportedException("Switch groups do not support custom configuration templates or pre-cores.");
            if (context.AllProxiesMap.Values.Any(node => node.ConfigType is EConfigType.PolicyGroup or EConfigType.Custom or EConfigType.Outbound))
                throw new NotSupportedException("A group member contains an unsupported nested policy or custom outbound.");
            contexts.Add((source.IndexId, context));
        }
        var runtimeId = "switch-group-xray-" + Guid.NewGuid().ToString("N");
        var balancerTag = runtimeId + "-balancer";
        var initial = contexts.Single(candidate => candidate.Id == initialId).Context;
        initial = initial with { ProtectDomainList = contexts.SelectMany(candidate => candidate.Context.ProtectDomainList).ToHashSet() };
        var baseline = await CoreConfigHandler.GenerateClientConfig(initial, null);
        if (!baseline.Success || baseline.Data is not string baselineText)
            throw new InvalidOperationException("Cannot generate the Xray switch-group configuration.");
        var original = new CoreConfigV2rayService(initial).GenerateSwitchGroupOutbounds(Global.ProxyTag);
        var replacedTags = (original["outbounds"] as JsonArray ?? [])
            .Select(node => node!["tag"]!.GetValue<string>()).ToArray();
        var baselineConfig = JsonNode.Parse(baselineText)!.AsObject();
        var usedPorts = (baselineConfig["inbounds"] as JsonArray ?? [])
            .Select(node => node?["port"]?.GetValue<int>() ?? 0).Where(port => port > 0).ToHashSet();
        if (Uri.TryCreate("http://" + baselineConfig["metrics"]?["listen"]?.GetValue<string>(), UriKind.Absolute, out var metrics))
            usedPorts.Add(metrics.Port);
        var controllerPort = ReservePort(usedPorts);
        var username = "switch-" + Guid.NewGuid().ToString("N");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var candidates = contexts.Select((candidate, i) =>
        {
            // Only each candidate's public exit has the standard statistics prefix. Chain
            // hops and fragment helpers keep their separate namespaces and are not counted twice.
            var tag = $"{Global.ProxyTag}-{runtimeId}-candidate-{i}-exit";
            return new SwitchGroupCandidateConfig(candidate.Id, tag, ReservePort(usedPorts),
                new CoreConfigV2rayService(candidate.Context).GenerateSwitchGroupOutbounds(tag));
        }).ToArray();
        var compiled = SwitchGroupXrayConfigBuilder.Build(baselineConfig, replacedTags,
            candidates, initialId, controllerPort, balancerTag, username, password);
        var runtimeNode = new ProfileItem
        {
            IndexId = runtimeId, ConfigType = EConfigType.PolicyGroup, CoreType = ECoreType.Xray,
            Remarks = "Automatic proxy group", IsSub = false
        };
        var main = initial with { Node = runtimeNode, SwitchGroupConfig = JsonUtils.Serialize(compiled) };
        var coreInfo = CoreInfoManager.Instance.GetCoreInfo(ECoreType.Xray)
            ?? throw new InvalidOperationException("Xray core information is unavailable.");
        var core = CoreInfoManager.Instance.GetCoreExecFile(coreInfo, out _);
        if (string.IsNullOrEmpty(core)) throw new FileNotFoundException("The Xray core is required for this switch group.");
        await PreflightAsync(main, coreInfo, core, ct);
        ct.ThrowIfCancellationRequested();
        if (config.TunModeItem.EnableTun) throw new NotSupportedException("Switch groups are unavailable while TUN is enabled.");
        var tags = candidates.ToDictionary(candidate => candidate.ProfileId, candidate => candidate.OutboundTag);
        var requiredTags = candidates.SelectMany(candidate => candidate.Config["outbounds"]!.AsArray())
            .Select(node => node!["tag"]!.GetValue<string>()).Append(Global.ProxyTag).ToArray();
        var control = new XraySwitchGroupControl(core, controllerPort, balancerTag, tags[initialId], tags, requiredTags);
        var runtime = SwitchGroupRuntime.Create(runtimeId, candidates, username, password, control.SelectAsync);
        try
        {
            if (config.TunModeItem.EnableTun) throw new NotSupportedException("Switch groups are unavailable while TUN is enabled.");
            await CoreManager.Instance.LoadCore(main, null);
            using var ready = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ready.CancelAfter(TimeSpan.FromSeconds(12));
            while (true)
            {
                ready.Token.ThrowIfCancellationRequested();
                if (!CoreManager.Instance.IsRunning || CoreManager.Instance.RunningProfileId != runtimeId)
                    throw new InvalidOperationException("The Xray switch-group runtime is no longer active.");
                try
                {
                    await control.VerifyMembersAsync(ready.Token);
                    await control.SelectAsync(initialId, ready.Token);
                    return runtime;
                }
                catch (IOException) { await Task.Delay(100, ready.Token); }
            }
        }
        catch
        {
            runtime.Dispose();
            if (CoreManager.Instance.RunningProfileId == runtimeId) await CoreManager.Instance.CoreStop();
            throw;
        }
    }

    private static int ReservePort(HashSet<int> used)
    {
        for (var i = 0; i < 100; i++)
        {
            var listener = new TcpListener(IPAddress.Loopback, 0);
            listener.Start();
            var port = ((IPEndPoint)listener.LocalEndpoint).Port;
            listener.Stop();
            if (used.Add(port)) return port;
        }
        throw new IOException("Cannot allocate Xray switch-group loopback ports.");
    }

    private static async Task RequireSubscriptionHops(ProfileItem member)
    {
        if (string.IsNullOrEmpty(member.Subid)) return;
        var subscription = await AppManager.Instance.GetSubItem(member.Subid);
        if (subscription == null) return;
        foreach (var remark in new[] { subscription.PrevProfile, subscription.NextProfile })
            if (!string.IsNullOrEmpty(remark) && await AppManager.Instance.GetProfileItemViaRemarks(remark) == null)
                throw new InvalidOperationException("A required subscription proxy hop is missing.");
    }

    private static async Task PreflightAsync(CoreConfigContext context, CoreInfo coreInfo, string core, CancellationToken ct)
    {
        var path = Utils.GetBinConfigPath("switch-xray-preflight-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var generated = await CoreConfigHandler.GenerateClientConfig(context, path);
            if (!generated.Success) throw new InvalidOperationException("Cannot generate the Xray switch-group configuration.");
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(core)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, WorkingDirectory = Utils.GetBinConfigPath()
                }
            };
            // Use the same asset and certificate directories as the actual Xray launch.
            foreach (var (key, value) in coreInfo.Environment)
                process.StartInfo.Environment[key] = value;
            foreach (var value in new[] { "run", "-test", "-c", path }) process.StartInfo.ArgumentList.Add(value);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var error = process.StandardError.ReadToEndAsync(deadline.Token);
            try { await process.WaitForExitAsync(deadline.Token); }
            catch { if (!process.HasExited) process.Kill(true); throw; }
            var messages = await Task.WhenAll(output, error);
            if (process.ExitCode != 0)
                throw new NotSupportedException(DescribeRejection(process.ExitCode, string.Join("\n", messages)));
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    private static string DescribeRejection(int exitCode, string diagnostic)
    {
        // Xray can echo credentials and endpoint details. Surface only recognized failure categories.
        foreach (var asset in new[] { "geoip.dat", "geosite.dat" })
        {
            if (diagnostic.Contains($"failed to open {asset}", StringComparison.OrdinalIgnoreCase))
                return $"Xray could not open {asset} in its asset directory (exit {exitCode}).";
        }
        if (diagnostic.Contains("failed to build routing", StringComparison.OrdinalIgnoreCase))
            return $"Xray rejected a routing rule in this group (exit {exitCode}).";
        if (diagnostic.Contains("failed to build outbound", StringComparison.OrdinalIgnoreCase))
            return $"Xray rejected a proxy outbound in this group (exit {exitCode}).";
        return $"Xray rejected the switch-group configuration (exit {exitCode}).";
    }
}
