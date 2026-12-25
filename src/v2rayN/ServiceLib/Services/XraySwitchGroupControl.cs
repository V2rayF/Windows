namespace ServiceLib.Services;

/// <summary>Uses Xray's own loopback API client and verifies the actual native selection.</summary>
public sealed class XraySwitchGroupControl(string corePath, int controllerPort, string balancerTag,
    string initialTag, IReadOnlyDictionary<string, string> members, IReadOnlyCollection<string> requiredTags)
{
    public async Task VerifyMembersAsync(CancellationToken ct)
    {
        var listed = await CallAsync("lso", [], ct);
        var tags = (JsonNode.Parse(listed)?["outbounds"] as JsonArray ?? [])
            .Select(node => node?["tag"]?.GetValue<string>() ?? "").ToList();
        if (tags.Count != tags.Distinct(StringComparer.Ordinal).Count()
            || requiredTags.Any(tag => !tags.Contains(tag, StringComparer.Ordinal)))
            throw new InvalidOperationException("The running Xray core does not contain the required group members.");
        await ReadBalancerAsync(ct);
    }

    public async Task SelectAsync(string profileId, CancellationToken ct)
    {
        if (!members.TryGetValue(profileId, out var tag))
            throw new ArgumentException("The proxy is not a member of this Xray group.");
        await CallAsync("bo", ["-b", balancerTag, tag], ct);
        var state = await ReadBalancerAsync(ct);
        if (state["override"]?["target"]?.GetValue<string>() != tag)
            throw new InvalidOperationException("The Xray core did not select the requested group member.");
    }

    private async Task<JsonObject> ReadBalancerAsync(CancellationToken ct)
    {
        var result = await CallAsync("bi", ["-json", balancerTag], ct);
        var state = JsonNode.Parse(result)?["balancer"] as JsonObject
            ?? throw new InvalidOperationException("Cannot verify the Xray group selector.");
        var selected = (state["principleTarget"]?["tag"] as JsonArray ?? [])
            .Select(node => node?.GetValue<string>()).ToList();
        if (selected.Count != 1 || selected[0] != initialTag)
            throw new InvalidOperationException("The Xray group selector membership has changed.");
        return state;
    }

    private async Task<string> CallAsync(string command, IReadOnlyList<string> args, CancellationToken ct)
    {
        using var process = new Process
        {
            StartInfo = new ProcessStartInfo(corePath)
            {
                UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                RedirectStandardError = true, WorkingDirectory = Path.GetDirectoryName(corePath)!
            }
        };
        foreach (var value in new[] { "api", command, $"--server={Global.Loopback}:{controllerPort}", "-t=2" }.Concat(args))
            process.StartInfo.ArgumentList.Add(value);
        using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
        deadline.CancelAfter(TimeSpan.FromSeconds(3));
        ct.ThrowIfCancellationRequested();
        process.Start();
        var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
        var error = process.StandardError.ReadToEndAsync(deadline.Token);
        try { await process.WaitForExitAsync(deadline.Token); }
        catch { if (!process.HasExited) process.Kill(true); throw; }
        await Task.WhenAll(output, error);
        if (process.ExitCode != 0) throw new IOException("The Xray group control request failed.");
        return output.Result;
    }
}
