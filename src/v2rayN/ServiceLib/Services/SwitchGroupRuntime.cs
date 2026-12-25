using System.Net.Http.Headers;

namespace ServiceLib.Services;

/// <summary>
/// Owns the control/probe handles for a temporary main-core runtime. Child selection never
/// reloads the core. Disposal releases handles; the connection coordinator owns core lifetime.
/// </summary>
public sealed class SwitchGroupRuntime : ISwitchGroupProbes, IDisposable
{
    public const int ThroughputByteLimit = 4 * 1024 * 1024;
    public static readonly TimeSpan ThroughputTimeLimit = TimeSpan.FromSeconds(4);
    private readonly HttpClient? _control;
    private readonly Func<string, CancellationToken, Task>? _selectOverride;
    private readonly IDisposable? _controlResource;
    private readonly Dictionary<string, (string Tag, HttpClient Client)> _members;
    private readonly SemaphoreSlim _throughputGate = new(1, 1);
    private readonly SemaphoreSlim _selectionGate = new(1, 1);
    private bool _disposed;

    public string RuntimeProfileId { get; }

    private SwitchGroupRuntime(string runtimeId, int controlPort, string secret,
        IReadOnlyList<SwitchGroupCandidateConfig> candidates, string username, string password)
    {
        RuntimeProfileId = runtimeId;
        _control = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        {
            BaseAddress = new Uri($"http://{Global.Loopback}:{controlPort}/"), Timeout = TimeSpan.FromSeconds(3)
        };
        _control.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", secret);
        _members = CreateMembers(candidates, username, password);
    }

    internal static SwitchGroupRuntime Create(string runtimeId, IReadOnlyList<SwitchGroupCandidateConfig> candidates,
        string username, string password, Func<string, CancellationToken, Task> select, IDisposable? controlResource = null)
        => new(runtimeId, candidates, username, password, select, controlResource);

    private SwitchGroupRuntime(string runtimeId, IReadOnlyList<SwitchGroupCandidateConfig> candidates,
        string username, string password, Func<string, CancellationToken, Task> select, IDisposable? controlResource)
    {
        RuntimeProfileId = runtimeId;
        _members = CreateMembers(candidates, username, password);
        _selectOverride = select;
        _controlResource = controlResource;
    }

    private static Dictionary<string, (string Tag, HttpClient Client)> CreateMembers(
        IReadOnlyList<SwitchGroupCandidateConfig> candidates, string username, string password)
        => candidates.ToDictionary(c => c.ProfileId, c =>
        {
            var proxy = new WebProxy($"socks5://{Global.Loopback}:{c.ProbePort}")
            {
                Credentials = new NetworkCredential(username, password), BypassProxyOnLocal = false
            };
            var client = new HttpClient(new HttpClientHandler
            {
                Proxy = proxy, UseProxy = true, AllowAutoRedirect = false,
                AutomaticDecompression = DecompressionMethods.None
            }) { Timeout = Timeout.InfiniteTimeSpan };
            return (c.OutboundTag, client);
        });

    public static async Task<SwitchGroupRuntime> StartAsync(Config config, IReadOnlyList<ProfileItem> members,
        string initialId, CancellationToken ct)
    {
        ct.ThrowIfCancellationRequested();
        if (!Utils.IsWindows()) throw new NotSupportedException("Switch groups currently require Windows.");
        if (config.TunModeItem.EnableTun) throw new NotSupportedException("Switch groups are unavailable while TUN is enabled.");
        if (members.Count == 0 || members.Select(m => m.IndexId).Distinct().Count() != members.Count
            || members.Any(m => string.IsNullOrEmpty(m.IndexId)) || members.All(m => m.IndexId != initialId))
        {
            throw new ArgumentException("Invalid switch-group members.");
        }
        var snapshot = JsonUtils.DeepCopy(config);
        // Preserve the members' existing Xray defaults (TLS fingerprint, mux and
        // fragmentation included) when the whole group already uses that core.
        if (members.All(member => AppManager.Instance.GetCoreType(member, member.ConfigType) == ECoreType.Xray)
            || members.Any(RequiresXray))
        {
            return await SwitchGroupXrayRuntime.StartAsync(config, members, initialId, ct);
        }
        var contexts = new List<(string Id, CoreConfigContext Context)>();
        foreach (var source in members)
        {
            ct.ThrowIfCancellationRequested();
            await RequireSubscriptionHops(source);
            var member = JsonUtils.DeepCopy(source);
            member.CoreType = ECoreType.sing_box;
            if (member.ConfigType is EConfigType.Custom or EConfigType.Outbound or EConfigType.PolicyGroup)
            {
                throw new NotSupportedException("This group contains an unsupported custom or policy profile.");
            }
            var built = await CoreConfigContextBuilder.BuildAll(snapshot, member);
            if (!built.Success)
            {
                return await SwitchGroupXrayRuntime.StartAsync(config, members, initialId, ct);
            }
            var context = built.MainResult.Context;
            if (context.FullConfigTemplate is { Enabled: true } || built.PreSocksResult != null)
            {
                throw new NotSupportedException("Switch groups do not support custom configuration templates or pre-cores.");
            }
            if (context.AllProxiesMap.Values.Any(n => n.ConfigType is EConfigType.PolicyGroup or EConfigType.Custom or EConfigType.Outbound))
            {
                throw new NotSupportedException("A group member contains an unsupported nested policy or custom outbound.");
            }
            if (context.AllProxiesMap.Values.Any(RequiresXray))
            {
                return await SwitchGroupXrayRuntime.StartAsync(config, members, initialId, ct);
            }
            contexts.Add((source.IndexId, context));
        }
        var runtimeId = "switch-group-" + Guid.NewGuid().ToString("N");
        var initial = contexts.Single(c => c.Id == initialId).Context;
        initial = initial with { ProtectDomainList = contexts.SelectMany(c => c.Context.ProtectDomainList).ToHashSet() };
        var baseResult = await CoreConfigHandler.GenerateClientConfig(initial, null);
        if (!baseResult.Success || baseResult.Data is not string baselineText)
        {
            throw new InvalidOperationException("Cannot generate the switch-group configuration.");
        }
        var original = new CoreConfigSingboxService(initial).GenerateSwitchGroupOutbounds(Global.ProxyTag);
        var replacedTags = (original["outbounds"] as JsonArray ?? []).Concat(original["endpoints"] as JsonArray ?? [])
            .Select(n => n!["tag"]!.GetValue<string>()).ToArray();
        var baseline = JsonNode.Parse(baselineText)!.AsObject();
        var usedPorts = (baseline["inbounds"] as JsonArray ?? [])
            .Select(n => n?["listen_port"]?.GetValue<int>() ?? 0).Where(port => port > 0).ToHashSet();
        var oldController = baseline["experimental"]?["clash_api"]?["external_controller"]?.GetValue<string>();
        if (!string.IsNullOrEmpty(oldController) && Uri.TryCreate("http://" + oldController, UriKind.Absolute, out var oldControlUri))
        {
            usedPorts.Add(oldControlUri.Port);
        }
        var controllerPort = ReservePort(usedPorts);
        var secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(32));
        var username = "switch-" + Guid.NewGuid().ToString("N");
        var password = Convert.ToHexString(RandomNumberGenerator.GetBytes(24));
        var candidates = contexts.Select((c, i) =>
        {
            var tag = runtimeId + "-" + i;
            return new SwitchGroupCandidateConfig(c.Id, tag, ReservePort(usedPorts),
                new CoreConfigSingboxService(c.Context).GenerateSwitchGroupOutbounds(tag));
        }).ToArray();
        var compiled = SwitchGroupConfigBuilder.Build(baseline, replacedTags, candidates,
            initialId, controllerPort, secret, username, password);
        var previousMode = await SwitchGroupClashControl.ReadCurrentModeAsync(ct);
        if (!string.IsNullOrEmpty(previousMode)) compiled["experimental"]!["clash_api"]!["default_mode"] = previousMode;
        var runtimeNode = new ProfileItem
        {
            IndexId = runtimeId, ConfigType = EConfigType.PolicyGroup, CoreType = ECoreType.sing_box,
            Remarks = "Automatic proxy group", IsSub = false
        };
        var main = initial with { Node = runtimeNode, SwitchGroupConfig = JsonUtils.Serialize(compiled) };
        // Check with the installed native core before touching the currently running connection.
        await PreflightAsync(main, ct);
        ct.ThrowIfCancellationRequested();
        if (config.TunModeItem.EnableTun) throw new NotSupportedException("Switch groups are unavailable while TUN is enabled.");
        var runtime = new SwitchGroupRuntime(runtimeId, controllerPort, secret, candidates, username, password);
        try
        {
            await CoreManager.Instance.LoadCore(main, null);
            using var ready = CancellationTokenSource.CreateLinkedTokenSource(ct);
            ready.CancelAfter(TimeSpan.FromSeconds(12));
            while (true)
            {
                ready.Token.ThrowIfCancellationRequested();
                runtime.EnsureCurrent();
                try
                {
                    await runtime.SelectAsync(initialId, ready.Token);
                    SwitchGroupClashControl.Register(runtimeId, controllerPort, secret);
                    return runtime;
                }
                catch (HttpRequestException)
                {
                    await Task.Delay(100, ready.Token);
                }
                catch (TaskCanceledException) when (!ready.IsCancellationRequested)
                {
                    await Task.Delay(100, ready.Token);
                }
            }
        }
        catch
        {
            runtime.Dispose();
            // A failed group startup must not leave an unidentified proxy runtime in use.
            if (CoreManager.Instance.RunningProfileId == runtimeId) await CoreManager.Instance.CoreStop();
            throw;
        }
    }

    public async Task<int> ProbeAsync(string id, string url, CancellationToken ct)
    {
        EnsureCurrent();
        var client = Member(id).Client;
        using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
        timeout.CancelAfter(TimeSpan.FromSeconds(8));
        try
        {
            using var request = Request(url);
            var watch = Stopwatch.StartNew();
            using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
            EnsureCurrent();
            return response.IsSuccessStatusCode ? (int)Math.Max(1, watch.ElapsedMilliseconds) : -1;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return -1; }
        catch (HttpRequestException) { return -1; }
        catch (IOException) { return -1; }
    }

    public async Task<double> MeasureMbpsAsync(string id, string url, CancellationToken ct)
    {
        await _throughputGate.WaitAsync(ct);
        try
        {
            EnsureCurrent();
            var client = Member(id).Client;
            using var timeout = CancellationTokenSource.CreateLinkedTokenSource(ct);
            timeout.CancelAfter(ThroughputTimeLimit);
            var watch = Stopwatch.StartNew();
            long bytes = 0;
            try
            {
                using var request = Request(url);
                request.Headers.Range = new RangeHeaderValue(0, ThroughputByteLimit - 1);
                using var response = await client.SendAsync(request, HttpCompletionOption.ResponseHeadersRead, timeout.Token);
                if (!response.IsSuccessStatusCode) return 0;
                await using var stream = await response.Content.ReadAsStreamAsync(timeout.Token);
                var buffer = new byte[32 * 1024];
                while (bytes < ThroughputByteLimit)
                {
                    var read = await stream.ReadAsync(buffer.AsMemory(0, (int)Math.Min(buffer.Length, ThroughputByteLimit - bytes)), timeout.Token);
                    if (read == 0) break;
                    bytes += read;
                }
            }
            catch (OperationCanceledException) when (!ct.IsCancellationRequested) { }
            catch (HttpRequestException) { return 0; }
            catch (IOException) { return 0; }
            EnsureCurrent();
            return bytes < 32 * 1024 ? 0 : bytes * 8d / Math.Max(watch.Elapsed.TotalSeconds, .001) / 1_000_000d;
        }
        finally { _throughputGate.Release(); }
    }

    public async Task SelectAsync(string id, CancellationToken ct)
    {
        await _selectionGate.WaitAsync(ct);
        try
        {
            EnsureCurrent();
            var tag = Member(id).Tag;
            ct.ThrowIfCancellationRequested();
            // Selection is a commit: after dispatch, establish its actual result even if a
            // network-epoch token is cancelled. The coordinator must see the committed member.
            using var commit = new CancellationTokenSource(TimeSpan.FromSeconds(6));
            if (_selectOverride != null)
            {
                await _selectOverride(id, commit.Token);
                EnsureCurrent();
                return;
            }
            using var request = new HttpRequestMessage(HttpMethod.Put, "proxies/" + Uri.EscapeDataString(Global.ProxyTag))
            {
                Content = new StringContent(JsonSerializer.Serialize(new { name = tag }), Encoding.UTF8, "application/json")
            };
            using var response = await _control!.SendAsync(request, commit.Token);
            response.EnsureSuccessStatusCode();
            await VerifySelectedAsync(id, commit.Token);
            EnsureCurrent();
        }
        finally { _selectionGate.Release(); }
    }

    private async Task VerifySelectedAsync(string id, CancellationToken ct)
    {
        using var response = await _control!.GetAsync("proxies/" + Uri.EscapeDataString(Global.ProxyTag), ct);
        response.EnsureSuccessStatusCode();
        var selected = JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["now"]?.GetValue<string>();
        if (selected != Member(id).Tag) throw new InvalidOperationException("The runtime did not select the requested group member.");
    }

    private (string Tag, HttpClient Client) Member(string id) => _members.TryGetValue(id, out var member)
        ? member : throw new ArgumentException("The proxy is not a member of this runtime.");

    private void EnsureCurrent()
    {
        ObjectDisposedException.ThrowIf(_disposed, this);
        if (!CoreManager.Instance.IsRunning || CoreManager.Instance.RunningProfileId != RuntimeProfileId)
        {
            throw new InvalidOperationException("The switch-group runtime is no longer active.");
        }
    }

    private static HttpRequestMessage Request(string url)
    {
        if (!Uri.TryCreate(url, UriKind.Absolute, out var uri) || uri.Scheme is not ("http" or "https"))
        {
            throw new ArgumentException("A valid HTTP or HTTPS test URL is required.");
        }
        var request = new HttpRequestMessage(HttpMethod.Get, uri);
        request.Headers.ConnectionClose = true;
        request.Headers.CacheControl = new CacheControlHeaderValue { NoCache = true, NoStore = true };
        return request;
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
        throw new IOException("Cannot allocate switch-group loopback ports.");
    }

    private static async Task RequireSubscriptionHops(ProfileItem member)
    {
        if (string.IsNullOrEmpty(member.Subid)) return;
        var subscription = await AppManager.Instance.GetSubItem(member.Subid);
        if (subscription == null) return;
        foreach (var remark in new[] { subscription.PrevProfile, subscription.NextProfile })
        {
            if (!string.IsNullOrEmpty(remark) && await AppManager.Instance.GetProfileItemViaRemarks(remark) == null)
            {
                throw new InvalidOperationException("A required subscription proxy hop is missing.");
            }
        }
    }

    private static bool RequiresXray(ProfileItem member)
    {
        var protocol = member.GetProtocolExtra();
        var transport = member.GetTransportExtra();
        return member.GetNetwork() is nameof(ETransport.xhttp) or nameof(ETransport.kcp)
            || !string.IsNullOrEmpty(member.Finalmask) || !string.IsNullOrEmpty(member.CertSha)
            || !string.IsNullOrEmpty(member.VerifyPeerCertByName) || !string.IsNullOrEmpty(member.Mldsa65Verify)
            || !string.IsNullOrEmpty(member.SpiderX)
            || (!string.IsNullOrEmpty(protocol.VlessEncryption) && protocol.VlessEncryption != Global.None)
            || protocol.Flow == "xtls-rprx-vision-udp443"
            || !string.IsNullOrEmpty(transport.GrpcAuthority)
            || (!string.IsNullOrEmpty(transport.GrpcMode) && transport.GrpcMode != "gun");
    }

    private static async Task PreflightAsync(CoreConfigContext context, CancellationToken ct)
    {
        var core = CoreInfoManager.Instance.GetCoreExecFile(CoreInfoManager.Instance.GetCoreInfo(ECoreType.sing_box), out _);
        if (string.IsNullOrEmpty(core)) throw new FileNotFoundException("The sing-box core is required for switch groups.");
        var path = Utils.GetBinConfigPath("switch-preflight-" + Guid.NewGuid().ToString("N") + ".json");
        try
        {
            var generated = await CoreConfigHandler.GenerateClientConfig(context, path);
            if (!generated.Success) throw new InvalidOperationException("Cannot generate the switch-group configuration.");
            using var process = new Process
            {
                StartInfo = new ProcessStartInfo(core)
                {
                    UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true,
                    RedirectStandardError = true, WorkingDirectory = Utils.GetBinConfigPath()
                }
            };
            process.StartInfo.ArgumentList.Add("check");
            process.StartInfo.ArgumentList.Add("-c");
            process.StartInfo.ArgumentList.Add(path);
            using var deadline = CancellationTokenSource.CreateLinkedTokenSource(ct);
            deadline.CancelAfter(TimeSpan.FromSeconds(15));
            process.Start();
            var output = process.StandardOutput.ReadToEndAsync(deadline.Token);
            var error = process.StandardError.ReadToEndAsync(deadline.Token);
            try { await process.WaitForExitAsync(deadline.Token); }
            catch { if (!process.HasExited) process.Kill(true); throw; }
            await Task.WhenAll(output, error);
            if (process.ExitCode != 0) throw new NotSupportedException("The native core rejected this switch-group configuration.");
        }
        finally { if (File.Exists(path)) File.Delete(path); }
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        SwitchGroupClashControl.Unregister(RuntimeProfileId);
        _control?.Dispose();
        _controlResource?.Dispose();
        foreach (var member in _members.Values) member.Client.Dispose();
        // Semaphores may still be released by a cancelled request during coordinator shutdown.
    }
}
