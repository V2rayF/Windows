#if V2RAYF_BETA
using System.IO.Compression;
using System.Net.Http;
using System.Security.Cryptography;

namespace v2rayN.Desktop.Common;

// First installation only. The existing per-core updater handles later releases.
internal static class BetaCores
{
    internal const string FileName = "v2rayN-windows-64.zip";
    private const string Url = "https://raw.githubusercontent.com/2dust/v2rayN-core-bin/dba8f9b8c4ab05a679bfea57c65548f4734a0fc3/" + FileName;
    private const string Digest = "67EC1E13DE9AEF377ECE98F2AFB55AA7FDEEE89E5FC262662B2EF00F759DC93F";
    private const int Size = 81987294;
    private const string Prefix = "v2rayN-windows-64/bin/";
    private static readonly string[] Required = ["xray/xray.exe", "xray/wintun.dll", "sing_box/sing-box.exe",
        "sing_box/libcronet.dll", "mihomo/mihomo.exe", "geoip.dat", "geosite.dat", "Country.mmdb"];

    internal static bool Ready(string root) => Required.All(name => File.Exists(Path.Combine(root, "bin", name)));

    // CoreManager seeds a writable account folder asynchronously. Opening the
    // window can win that race on a first sign-in to a shared installation.
    internal static bool NeedsFirstInstall(string workingRoot, string bundleRoot) =>
        !Ready(workingRoot) && !Ready(bundleRoot);

    private static Stream OpenPayload(ZipArchiveEntry entry) =>
        global::V2rayF.Release.RuleOverlay.Open(entry, name =>
            typeof(BetaCores).Assembly.GetManifestResourceStream("V2rayF.OfflineRules." + name)
            ?? throw new InvalidDataException("Offline routing resource missing."));

    internal static async Task InstallAsync(string root, string? local)
    {
        using var client = new HttpClient { Timeout = TimeSpan.FromMinutes(8), MaxResponseContentBufferSize = Size };
        if (local != null && new FileInfo(local).Length != Size) throw new InvalidDataException("Unexpected ZIP size.");
        var bytes = local == null ? await client.GetByteArrayAsync(Url) : await File.ReadAllBytesAsync(local);
        if (bytes.Length != Size || Convert.ToHexString(SHA256.HashData(bytes)) != Digest)
            throw new InvalidDataException("Core ZIP failed SHA-256 verification.");

        using var zip = new ZipArchive(new MemoryStream(bytes, writable: false), ZipArchiveMode.Read);
        var entries = zip.Entries.Where(e => e.FullName.StartsWith(Prefix, StringComparison.Ordinal)
            && e.Name.Length != 0 && e.FullName != Prefix + "EnableLoopback.exe").ToArray();
        if (!Required.All(name => entries.Any(e => e.FullName == Prefix + name))) throw new InvalidDataException("Incomplete ZIP.");
        var pending = new List<(ZipArchiveEntry Entry, string Target)>();
        foreach (var entry in entries)
        {
            var parts = entry.FullName[Prefix.Length..].Split('/');
            if (parts.Any(p => p is "" or "." or ".." || p.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new InvalidDataException("Unexpected ZIP path.");
            var directory = SafeDirectory(root, "bin");
            foreach (var part in parts[..^1]) directory = SafeDirectory(directory, part);
            var target = Path.Combine(directory, parts[^1]);
            if (!File.Exists(target))
            {
                pending.Add((entry, target));
                continue;
            }
            // Resume an interrupted setup without changing any existing core.
            if (File.GetAttributes(target).HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked core file.");
            using var existing = File.OpenRead(target);
            using var source = OpenPayload(entry);
            if (!SHA256.HashData(existing).SequenceEqual(SHA256.HashData(source)))
                throw new IOException($"Existing file differs: {entry.Name}. Use a fresh folder.");
        }
        foreach (var (entry, target) in pending)
        {
            var temp = target + "." + Guid.NewGuid().ToString("N") + ".part";
            try
            {
                using (var source = OpenPayload(entry))
                using (var output = new FileStream(temp, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                    source.CopyTo(output);
                File.Move(temp, target);
            }
            finally { if (File.Exists(temp)) File.Delete(temp); }
        }
        if (!Ready(root)) throw new IOException("Incomplete setup.");
    }

    private static string SafeDirectory(string parent, string name)
    {
        var folder = Directory.CreateDirectory(Path.Combine(parent, name));
        if (folder.Attributes.HasFlag(FileAttributes.ReparsePoint)) throw new IOException("Linked core directory.");
        return folder.FullName;
    }
}
#endif
