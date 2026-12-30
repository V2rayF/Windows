using System.Buffers.Binary;
using System.Net.Http.Headers;
using DnsWire = ServiceLib.Manager.EndpointResolveManager.DnsWire;

namespace ServiceLib.Manager;

// DNS transport for the selected TUN server only. Never let a proxy failure
// cause HttpClient to connect directly or follow a redirect to another resolver.
internal static class TunProxyDns
{
    [SupportedOSPlatform("windows")]
    internal static async Task<Stream> OpenAsync(int port, int mainId, int? preId, string host, int targetPort,
        CancellationToken token)
    {
        var client = new TcpClient(AddressFamily.InterNetwork);
        try
        {
            if (!await WindowsSwitchReadiness.OpenSocksAsync(client, port, mainId, preId, token))
                throw new IOException("SOCKS listener changed.");
            var stream = client.GetStream();
            await ConnectAsync(stream, host, targetPort, token);
            return stream;
        }
        catch
        {
            client.Dispose();
            throw;
        }
    }

    internal static async Task ConnectAsync(Stream stream, string host, int port, CancellationToken token)
    {
        // Send resolver names to SOCKS as names. A local lookup would defeat the proxy.
        byte[] destination;
        if (IPAddress.TryParse(host, out var address))
            destination = [address.AddressFamily == AddressFamily.InterNetwork ? (byte)1 : (byte)4, .. address.GetAddressBytes()];
        else
        {
            var name = Encoding.ASCII.GetBytes(host);
            if (name.Length is 0 or > 255) throw new InvalidDataException();
            destination = [3, (byte)name.Length, .. name];
        }
        byte[] request = [5, 1, 0, .. destination, 0, 0];
        BinaryPrimitives.WriteUInt16BigEndian(request.AsSpan(^2), checked((ushort)port));
        await stream.WriteAsync(request, token);
        var header = new byte[4];
        await stream.ReadExactlyAsync(header, token);
        if (header[0] != 5 || header[1] != 0 || header[2] != 0) throw new IOException("SOCKS connect failed.");
        if (header[3] == 3) await stream.ReadExactlyAsync(header.AsMemory(0, 1), token);
        var length = header[3] switch { 1 => 4, 4 => 16, 3 when header[0] > 0 => header[0], _ => throw new InvalidDataException() };
        await stream.ReadExactlyAsync(new byte[length + 2], token);
    }

    internal static Uri? Resolver(string item)
    {
        if (IPAddress.TryParse(item, out var ip)) item = new UriBuilder("tcp", ip.ToString(), 53).ToString();
        if (!Uri.TryCreate(item, UriKind.Absolute, out var uri) || uri.IsLoopback || uri.UserInfo.Length != 0
            || uri.Fragment.Length != 0 || uri.Port == 0 || uri.HostNameType is not (UriHostNameType.Dns or UriHostNameType.IPv4 or UriHostNameType.IPv6))
            return null;
        if (uri.Scheme is "doh" or "https")
            return new UriBuilder(uri) { Scheme = "https", Port = uri.Port < 0 ? 443 : uri.Port }.Uri;
        // Request plain DNS over TCP for SOCKS CONNECT. Do not downgrade encrypted transports.
        if (uri.Scheme is not ("udp" or "tcp") || uri.PathAndQuery != "/") return null;
        return new UriBuilder(uri) { Scheme = "tcp", Port = uri.Port < 0 ? 53 : uri.Port }.Uri;
    }

    internal static async Task<IPAddress[]> ResolveAsync(string name, Uri resolver,
        Func<string, int, CancellationToken, Task<Stream>> open, CancellationToken token,
        AddressFamily family = AddressFamily.InterNetworkV6)
    {
        var host = new System.Globalization.IdnMapping().GetAscii(name);
        async Task<byte[]> Query(string question, ushort type, CancellationToken ct)
        {
            var query = DnsWire.BuildQuery(question, type);
            byte[] answer;
            if (resolver.Scheme == "https")
            {
                using var handler = new SocketsHttpHandler
                {
                    UseProxy = false, AllowAutoRedirect = false, UseCookies = false,
                    ConnectCallback = (_, cancel) => new ValueTask<Stream>(open(resolver.IdnHost, resolver.Port, cancel))
                };
                using var http = new HttpClient(handler) { MaxResponseContentBufferSize = ushort.MaxValue };
                using var body = new ByteArrayContent(query);
                var mime = new MediaTypeHeaderValue("application/dns-message");
                body.Headers.ContentType = mime;
                http.DefaultRequestHeaders.Accept.Add(new MediaTypeWithQualityHeaderValue(mime.MediaType!));
                using var response = await http.PostAsync(resolver, body, ct);
                response.EnsureSuccessStatusCode();
                if (response.Content.Headers.ContentType?.MediaType != mime.MediaType) throw new InvalidDataException();
                answer = await response.Content.ReadAsByteArrayAsync(ct);
            }
            else
            {
                await using var stream = await open(resolver.IdnHost, resolver.Port, ct);
                var size = new byte[2];
                BinaryPrimitives.WriteUInt16BigEndian(size, checked((ushort)query.Length));
                await stream.WriteAsync(size, ct);
                await stream.WriteAsync(query, ct);
                await stream.ReadExactlyAsync(size, ct);
                answer = new byte[BinaryPrimitives.ReadUInt16BigEndian(size)];
                await stream.ReadExactlyAsync(answer, ct);
            }
            if (answer.Length < query.Length || (answer[2] & 0xFA) != 0x80 || answer[4] != 0 || answer[5] != 1
                || !answer.AsSpan(0, 2).SequenceEqual(query.AsSpan(0, 2))
                || !answer.AsSpan(12, query.Length - 12).SequenceEqual(query.AsSpan(12)))
                throw new InvalidDataException("Unexpected DNS reply.");
            return answer;
        }

        return [.. await DnsWire.ResolveWithCnameAsync(host, family == AddressFamily.InterNetworkV6, Query, token)];
    }
}
