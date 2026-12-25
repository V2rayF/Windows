namespace ServiceLib.Services;

/// <summary>Transient authenticated control discovery, scoped to the actual loaded core.</summary>
internal static class SwitchGroupClashControl
{
    internal sealed class Endpoint(string runtimeId, int port, string secret)
    {
        internal string RuntimeId { get; } = runtimeId;
        internal int Port { get; } = port;
        internal string Secret { get; } = secret;
    }

    private static Endpoint? _endpoint;
    internal static Endpoint? Current
    {
        get
        {
            var endpoint = Volatile.Read(ref _endpoint);
            return endpoint != null && CoreManager.Instance.IsRunning
                && CoreManager.Instance.RunningProfileId == endpoint.RuntimeId ? endpoint : null;
        }
    }

    internal static void Register(string runtimeId, int port, string secret)
        => Volatile.Write(ref _endpoint, new Endpoint(runtimeId, port, secret));

    internal static void Unregister(string runtimeId)
    {
        var endpoint = Volatile.Read(ref _endpoint);
        if (endpoint?.RuntimeId == runtimeId) Interlocked.CompareExchange(ref _endpoint, null, endpoint);
    }

    internal static async Task<string?> ReadCurrentModeAsync(CancellationToken ct)
    {
        if (!CoreManager.Instance.IsRunning || !AppManager.Instance.IsRunningCore(ECoreType.sing_box)) return null;
        var endpoint = Current;
        using var client = new HttpClient(new HttpClientHandler { UseProxy = false, AllowAutoRedirect = false })
        { Timeout = TimeSpan.FromSeconds(1) };
        using var request = new HttpRequestMessage(HttpMethod.Get,
            $"http://{Global.Loopback}:{endpoint?.Port ?? AppManager.Instance.StatePort2}/configs");
        if (endpoint != null) request.Headers.Authorization = new("Bearer", endpoint.Secret);
        try
        {
            using var response = await client.SendAsync(request, ct);
            if (!response.IsSuccessStatusCode) return null;
            return JsonNode.Parse(await response.Content.ReadAsStringAsync(ct))?["mode"]?.GetValue<string>();
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { return null; }
        catch (HttpRequestException) { return null; }
        catch (JsonException) { return null; }
    }
}
