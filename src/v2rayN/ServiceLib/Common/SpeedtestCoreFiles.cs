namespace ServiceLib.Common;

/// <summary>Gives test processes their own identity without changing the main core.</summary>
internal static class SpeedtestCoreFiles
{
    private const string XrayName = "v2rayf-latency-xray.exe";
    private const string SingboxName = "v2rayf-latency-singbox.exe";
    private static readonly SemaphoreSlim Gate = new(1, 1);

    /// <summary>
    /// Process names of the test copies. Only this application's own TUN config lists them as
    /// direct, so tests skip that TUN; any other VPN or system route still applies to them.
    /// </summary>
    internal static List<string> TunExemptProcessNames()
        => OperatingSystem.IsWindows() ? [XrayName, SingboxName] : [];

    internal static async Task<string> Prepare(string source, ECoreType coreType)
    {
        if (coreType is not (ECoreType.Xray or ECoreType.sing_box))
        {
            throw new NotSupportedException("Unsupported speed-test core.");
        }
        await Gate.WaitAsync();
        try
        {
            var name = coreType == ECoreType.Xray ? XrayName : SingboxName;
            var files = new List<(string Source, string Name, string Hash)> { (source, name, await Hash(source)) };
            foreach (var companion in Directory.EnumerateFiles(Path.GetDirectoryName(source)!, "*.dll").Order(StringComparer.OrdinalIgnoreCase))
            {
                files.Add((companion, Path.GetFileName(companion), await Hash(companion)));
            }
            var bundle = string.Join("\n", files.Select(f => f.Name + ":" + f.Hash));
            var hash = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(bundle)));
            var directory = Path.Combine(Utils.GetBinPath(""), "speedtest", hash, coreType.ToString());
            Directory.CreateDirectory(directory);
            foreach (var file in files)
            {
                var target = Path.Combine(directory, file.Name);
                if (File.Exists(target))
                {
                    if (await Hash(target) != file.Hash) throw new IOException("The cached test core does not match its source.");
                    continue;
                }
                var temporary = target + "." + Guid.NewGuid().ToString("N") + ".tmp";
                try
                {
                    File.Copy(file.Source, temporary);
                    if (await Hash(temporary) != file.Hash) throw new IOException("The test core changed while it was copied.");
                    File.Move(temporary, target);
                }
                finally
                {
                    if (File.Exists(temporary)) File.Delete(temporary);
                }
            }
            return Path.Combine(directory, name);
        }
        finally
        {
            Gate.Release();
        }
    }

    private static async Task<string> Hash(string path)
    {
        await using var stream = File.OpenRead(path);
        return Convert.ToHexString(await SHA256.HashDataAsync(stream));
    }
}
