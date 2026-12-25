using System.Net;
using System.Net.Http;
using System.Reflection;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.RegularExpressions;

namespace v2rayN.Desktop.Common;

// The Windows channel uses tags such as v1.0.0-beta.2-r9. SemVer alone would
// compare "2-r10" and "2-r9" as strings. A final version outranks its betas.
internal sealed record ClientRelease(string Tag, Version Version, int? Beta, int Revision)
    : IComparable<ClientRelease>
{
    public Uri Page => new($"https://github.com/V2rayF/Windows/releases/tag/{Tag}");
    public string Label => Tag[1..];

    private static readonly Regex TagPattern = new(
        @"\Av(?<version>[0-9]+\.[0-9]+\.[0-9]+)(?:-beta\.(?<beta>[0-9]+))?(?:-r(?<revision>[0-9]+))?\z",
        RegexOptions.CultureInvariant);

    public static ClientRelease? Parse(string? tag)
    {
        if (tag is null or { Length: > 64 }) return null;
        var match = TagPattern.Match(tag);
        if (!match.Success || !Version.TryParse(match.Groups["version"].Value, out var version)) return null;
        var beta = 0;
        var revision = 0;
        if (match.Groups["beta"].Success && !int.TryParse(match.Groups["beta"].Value, out beta)) return null;
        if (match.Groups["revision"].Success && !int.TryParse(match.Groups["revision"].Value, out revision)) return null;
        return new(tag, version, match.Groups["beta"].Success ? beta : null, revision);
    }

    public int CompareTo(ClientRelease? other)
    {
        if (other == null) return 1;
        var result = Version.CompareTo(other.Version);
        if (result == 0) result = other.Beta.HasValue.CompareTo(Beta.HasValue);
        if (result == 0) result = Nullable.Compare(Beta, other.Beta);
        return result != 0 ? result : Revision.CompareTo(other.Revision);
    }
}

internal enum ReleaseStatus { Available, Current, NoRelease, ProxyRequired, RateLimited, Failed }

internal sealed record ReleaseResult(ReleaseStatus Status, ClientRelease? Release = null);

internal static class ClientReleaseCheck
{
    private static readonly Uri Releases = new("https://api.github.com/repos/V2rayF/Windows/releases?per_page=100");
    internal static readonly ClientRelease? Baseline = ClientRelease.Parse(typeof(ClientReleaseCheck).Assembly
        .GetCustomAttributes<AssemblyMetadataAttribute>().FirstOrDefault(a => a.Key == "V2rayFReleaseTag")?.Value);
    internal static bool IsSupported => OperatingSystem.IsWindows() &&
        RuntimeInformation.ProcessArchitecture == Architecture.X64 && Baseline != null;

    // Resolve again for each check. Proxy mode may have changed since startup.
    // Pin the resolved endpoint for this request, with no direct fallback.
    internal static IWebProxy? SystemProxyFor(Uri destination)
    {
        var system = WebRequest.GetSystemWebProxy();
        if (system.IsBypassed(destination)) return null;
        var endpoint = system.GetProxy(destination);
        return endpoint == null || endpoint == destination ? null : new WebProxy(endpoint);
    }

    internal static async Task<ReleaseResult> CheckAsync(CancellationToken cancellation)
    {
        try
        {
            if (!IsSupported) return new(ReleaseStatus.Failed);
            var proxy = SystemProxyFor(Releases);
            if (proxy == null) return new(ReleaseStatus.ProxyRequired);
            using var client = new HttpClient(new HttpClientHandler
            {
                UseProxy = true, Proxy = proxy, AllowAutoRedirect = false, UseCookies = false,
                AutomaticDecompression = DecompressionMethods.GZip | DecompressionMethods.Deflate
            })
            {
                Timeout = TimeSpan.FromSeconds(15),
                MaxResponseContentBufferSize = 4 * 1024 * 1024
            };
            client.DefaultRequestHeaders.UserAgent.ParseAdd("V2rayF-Windows");
            client.DefaultRequestHeaders.Accept.ParseAdd("application/vnd.github+json");
            using var response = await client.GetAsync(Releases, cancellation).ConfigureAwait(false);
            if (response.StatusCode == HttpStatusCode.TooManyRequests ||
                (response.StatusCode == HttpStatusCode.Forbidden &&
                 (response.Headers.RetryAfter != null || response.Headers.TryGetValues("X-RateLimit-Remaining", out var left) && left.Contains("0"))))
                return new(ReleaseStatus.RateLimited);
            if (response.StatusCode != HttpStatusCode.OK) return new(ReleaseStatus.Failed);
            var payload = await response.Content.ReadAsByteArrayAsync(cancellation).ConfigureAwait(false);
            return Evaluate(payload, Baseline);
        }
        catch (OperationCanceledException) when (cancellation.IsCancellationRequested) { throw; }
        catch (Exception ex) when (ex is HttpRequestException or OperationCanceledException or IOException or
                                   JsonException or InvalidOperationException or WebException or ArgumentException or
                                   System.ComponentModel.Win32Exception or NotSupportedException)
        {
            return new(ReleaseStatus.Failed);
        }
    }

    internal static ReleaseResult Evaluate(byte[] payload, ClientRelease current)
    {
        using var document = JsonDocument.Parse(payload);
        if (document.RootElement.ValueKind != JsonValueKind.Array) return new(ReleaseStatus.Failed);
        ClientRelease? newest = null;
        foreach (var item in document.RootElement.EnumerateArray())
        {
            if (item.ValueKind != JsonValueKind.Object ||
                !item.TryGetProperty("draft", out var draft) || draft.ValueKind != JsonValueKind.False ||
                !item.TryGetProperty("tag_name", out var tag) || tag.ValueKind != JsonValueKind.String ||
                !item.TryGetProperty("prerelease", out var preview) ||
                !item.TryGetProperty("assets", out var assets) || assets.ValueKind != JsonValueKind.Array) continue;

            var release = ClientRelease.Parse(tag.GetString());
            if (release == null || (current.Beta == null && release.Beta != null) ||
                preview.ValueKind != (release.Beta.HasValue ? JsonValueKind.True : JsonValueKind.False) ||
                !assets.EnumerateArray().Any(IsWindowsBuild)) continue;

            if (release.CompareTo(newest) > 0) newest = release;
        }
        if (newest == null) return new(ReleaseStatus.NoRelease);
        return newest.CompareTo(current) > 0 ? new(ReleaseStatus.Available, newest) : new(ReleaseStatus.Current, newest);
    }

    private static bool IsWindowsBuild(JsonElement asset)
    {
        if (asset.ValueKind != JsonValueKind.Object || !asset.TryGetProperty("state", out var state) ||
            state.ValueKind != JsonValueKind.String || !state.ValueEquals("uploaded") ||
            !asset.TryGetProperty("name", out var file) || file.ValueKind != JsonValueKind.String) return false;
        var name = file.GetString();
        return name.StartsWith("V2rayF-", StringComparison.OrdinalIgnoreCase) &&
            (name.EndsWith("-setup-windows-x64.exe", StringComparison.OrdinalIgnoreCase) ||
             name.EndsWith("-portable-windows-x64.zip", StringComparison.OrdinalIgnoreCase));
    }
}
