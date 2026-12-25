using System.Net;
using System.Net.Sockets;
using System.Web.Script.Serialization;
using ServiceLib.Services;

namespace V2rayF.Network;

// The user process owns the chain, subscriptions, routing and upstream credentials.
// This process only runs a fixed TUN-to-loopback adapter from Program Files.
internal sealed class Tunnel : IDisposable
{
    private readonly WindowsJobService job = new();
    private Process? process;
    private static readonly string FileName = Path.Combine(Setup.Root, "tun.json");
    internal bool Alive => process != null && !process.HasExited;
    internal string Name { get; private set; } = "";

    internal static string AdapterName(string desktop)
    {
        var root = Path.GetDirectoryName(desktop).TrimEnd('\\').ToUpperInvariant();
        return "v2rayN_" + Setup.Hash(Encoding.UTF8.GetBytes(root)).Substring(0, 8) + "_singbox";
    }

    private static string Prefix(string text, int family = 0)
    {
        var parts = text.Split('/');
        if (parts.Length != 2 || parts[0].Contains("%") || !IPAddress.TryParse(parts[0], out var address)
            || !int.TryParse(parts[1], out int length)) throw new InvalidDataException();
        int bits = address.AddressFamily == AddressFamily.InterNetwork ? 32 : 128;
        if (length < 1 || length > bits || (family != 0 && (bits != family || length != bits - 2)))
            throw new InvalidDataException();
        return address + "/" + length;
    }

    private static object Resolver(string address)
    {
        if (IPAddress.TryParse(address, out var ip) && !address.Contains("%") && !IPAddress.IsLoopback(ip))
            return new { tag = "remote", type = "tcp", server = ip.ToString(), detour = "proxy" };
        if (Uri.TryCreate(address, UriKind.Absolute, out var url) && url.Scheme == "https"
            && url.UserInfo == "" && !url.IsLoopback && url.Fragment.Length == 0 && url.Query.Length == 0)
            return new { tag = "remote", type = "https", server = url.IdnHost, server_port = url.Port,
                path = url.AbsolutePath, detour = "proxy" };
        throw new InvalidDataException("A remote IP or HTTPS DNS server is required.");
    }

    internal static string Config(string[] request, string adapter, string[] paths, string? upstream = null)
    {
        if (request.Length != 11 || !int.TryParse(request[1], out int port) || port < 1 || port > 65535 ||
            !int.TryParse(request[6], out int mtu) || mtu < 1280 || mtu > 65535 ||
            request[7] is not ("gvisor" or "system" or "mixed") || request[8] is not ("0" or "1") ||
            paths.Length == 0) throw new InvalidDataException();
        var addresses = new System.Collections.Generic.List<string> { Prefix(request[4], 32) };
        if (request[5] != "") addresses.Add(Prefix(request[5], 128));
        var excluded = request[9].Split(new[] { ',' }, StringSplitOptions.RemoveEmptyEntries);
        if (excluded.Length > 256) throw new InvalidDataException();
        var inbound = new {
            type = "tun", tag = "tun", interface_name = adapter, address = addresses, mtu,
            stack = request[7], auto_route = true, strict_route = request[8] == "1",
            route_exclude_address = excluded.Select(x => Prefix(x)).ToArray()
        };
        var settings = new {
            log = new { disabled = true },
            dns = new { servers = new[] { Resolver(request[10]) } },
            inbounds = new[] { inbound },
            outbounds = new object[] {
                new { type = "socks", tag = "proxy", server = "127.0.0.1", server_port = port, version = "5" },
                new { type = "direct", tag = "direct" }
            },
            route = new {
                auto_detect_interface = upstream == null,
                default_interface = upstream,
                rules = new object[] {
                    new { ip_cidr = addresses.Select(a => a.Split('/')[0] + (a.Contains(":") ? "/128" : "/32")).ToArray(), action = "reject", method = "drop" },
                    new { process_path = paths, outbound = "direct" },
                    new { process_name = new[] { "v2rayf-latency-xray.exe", "v2rayf-latency-singbox.exe" }, outbound = "direct" },
                    new { port = new[] { 53 }, action = "hijack-dns" },
                    new { network = new[] { "icmp" }, action = "reject" },
                    new { ip_cidr = new[] { "224.0.0.0/3", "ff00::/8" }, action = "reject" }
                },
                final = "proxy"
            }
        };
        return new JavaScriptSerializer().Serialize(settings);
    }

    internal void Start(string[] request, string desktop, string[] paths, EventHandler onExit)
    {
        Name = AdapterName(desktop);
        var config = Config(request, Name, paths, WindowsSystemRouting.GetIPv6OnlyInterface(Name));
        File.WriteAllText(FileName, config, new UTF8Encoding(false));
        var info = new ProcessStartInfo(Path.Combine(Setup.Root, "sing-box.exe"), "run -c tun.json")
        {
            UseShellExecute = false, CreateNoWindow = true, WorkingDirectory = Setup.Root
        };
        process = Process.Start(info);
        if (process == null || !job.AddProcess(process.Handle) || process.WaitForExit(200))
            throw new InvalidOperationException("TUN launch failed.");
        process.Exited += onExit;
        process.EnableRaisingEvents = true;
    }

    public void Dispose()
    {
        try
        {
            if (Alive)
            {
                process!.Kill();
                if (!process.WaitForExit(4000)) throw new System.TimeoutException();
            }
        }
        finally
        {
            job.Dispose();
            process?.Dispose();
            process = null;
            File.Delete(FileName);
        }
    }
}
