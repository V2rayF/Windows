using Microsoft.Win32.SafeHandles;
using System.Globalization;
using System.IO.Pipes;
using System.Security.Principal;

namespace ServiceLib.Common;

public enum ServiceSetupResult { Success, Cancelled, WrongBundle, Failed }
public enum ServicePollResult { Skipped, Available, Busy, Failed }

/// <summary>Local requests to the separately installed Windows TUN and WFP broker.</summary>
public static class WindowsNetworkService
{
    private const string Name = "V2rayFNetwork";
    private const string Resource = "V2rayF.Network.exe";
    private const string Pipe = @"\\.\pipe\V2rayF.Network.1";
    private static readonly SemaphoreSlim Gate = new(1, 1);
    private static int _status;
    private static int _polling;
    private static volatile bool _active;
    private static volatile bool _fault;

    public static bool Active => _active;
    public static bool Blocked => (Volatile.Read(ref _status) & 1) != 0;
    internal static bool Tunnel => !_fault && (Volatile.Read(ref _status) & 2) != 0;
    public static bool Armed => (Volatile.Read(ref _status) & 4) != 0;
    public static bool Busy => Volatile.Read(ref _status) == 8;
    public static bool Unavailable => _fault || Busy;
    public static bool MachineInstall => OperatingSystem.IsWindows() && string.Equals(
        Path.TrimEndingDirectorySeparator(AppContext.BaseDirectory),
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "V2rayF"),
        StringComparison.OrdinalIgnoreCase);
    public static bool SharedService => OperatingSystem.IsWindows() &&
        (Microsoft.Win32.Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\V2rayFNetwork",
            "ImagePath", "") as string)?.Contains("\" serve shared ", StringComparison.OrdinalIgnoreCase) == true;
    public static bool Installed => OperatingSystem.IsWindows() &&
        File.Exists(Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "V2rayF Network", Resource));

    public static bool Initialize()
    {
        if (!Installed) return false;
        try
        {
            SendAsync("status").GetAwaiter().GetResult();
            _active = true;
            return true;
        }
        catch (Exception e)
        {
            Logging.SaveLog(nameof(WindowsNetworkService), e);
            return false;
        }
    }

    [SupportedOSPlatform("windows")]
    public static async Task<ServiceSetupResult> SetupAsync(bool remove)
    {
        if (MachineInstall || SharedService) return ServiceSetupResult.Failed;
        // Keep a read lock on the extracted installer across the UAC prompt.
        // Neither the service nor its child loads desktop DLLs or user config files.
        var temp = Directory.CreateTempSubdirectory("V2rayF-");
        var file = Path.Combine(temp.FullName, Resource);
        try
        {
            using var source = typeof(WindowsNetworkService).Assembly.GetManifestResourceStream(Resource)
                ?? throw new FileNotFoundException(Resource);
            using (var output = new FileStream(file, FileMode.CreateNew, FileAccess.Write, FileShare.None))
                await source.CopyToAsync(output);
            using var locked = File.OpenRead(file);
            source.Position = 0;
            if (!SHA256.HashData(source).SequenceEqual(SHA256.HashData(locked))) throw new InvalidDataException();
            using var user = WindowsIdentity.GetCurrent();
            var info = new ProcessStartInfo(file) { UseShellExecute = true, Verb = "runas", WorkingDirectory = Environment.SystemDirectory };
            info.ArgumentList.Add(remove ? "remove" : "install");
            info.ArgumentList.Add(user.User!.Value);
            info.ArgumentList.Add(Environment.ProcessId.ToString(CultureInfo.InvariantCulture));
            if (!remove) info.ArgumentList.Add(Path.TrimEndingDirectorySeparator(Utils.GetBinPath("", "sing_box")));
            using var process = Process.Start(info) ?? throw new InvalidOperationException();
            await process.WaitForExitAsync();
            if (process.ExitCode == 13) return ServiceSetupResult.WrongBundle;
            if (process.ExitCode != 0) throw new Win32Exception(process.ExitCode);
            if (remove)
            {
                _active = false;
                _fault = false;
                Volatile.Write(ref _status, 0);
            }
            else if (!await Task.Run(Initialize)) return ServiceSetupResult.Failed;
            return ServiceSetupResult.Success;
        }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return ServiceSetupResult.Cancelled; }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(SetupAsync), ex);
            return ServiceSetupResult.Failed;
        }
        finally
        {
            try { File.Delete(file); temp.Delete(); } catch (Exception e) when (e is IOException or UnauthorizedAccessException) { Logging.SaveLog(nameof(SetupAsync), e); }
        }
    }

    public static async Task<ServicePollResult> PollAsync()
    {
        if (!_active || Interlocked.Exchange(ref _polling, 1) != 0) return ServicePollResult.Skipped;
        try
        {
            var reply = await SendAsync("status").ConfigureAwait(false);
            return reply == 8 ? ServicePollResult.Busy : ServicePollResult.Available;
        }
        catch (SwitchProtectionException) { return ServicePollResult.Failed; }
        finally { Volatile.Write(ref _polling, 0); }
    }

    internal static Task BlockAsync() => SendAsync("block");
    internal static Task StopTunnelAsync() => SendAsync("down");
    internal static Task ResetAsync() => SendAsync("reset");
    internal static Task ReadyAsync(int main, int? pre, bool armed, bool tun) =>
        SendAsync(FormattableString.Invariant($"ready|{main}|{pre ?? 0}|{(armed ? 1 : 0)}|{(tun ? 1 : 0)}"));

    internal static string TunnelRequest(Config config, int port, int main, int? pre, bool globalIPv6)
    {
        var tun = config.TunModeItem;
        if (!tun.AutoRoute) throw new InvalidOperationException("V2rayF Service requires TUN Auto Route.");
        var ipv4 = WindowsSystemRouting.GetTunAddress(tun.IPv4Address, true, false);
        var ipv6 = tun.EnableIPv6Address || globalIPv6
            ? WindowsSystemRouting.GetTunAddress(tun.IPv6Address, true, true) : "";
        var mtu = tun.Mtu > 0 ? tun.Mtu : Global.TunMtus.First();
        var stack = string.IsNullOrEmpty(tun.Stack) ? Global.TunStacks.First() : tun.Stack;
        var excluded = string.Join(",", tun.RouteExcludeAddress ?? []);
        var dns = config.SimpleDNSItem?.RemoteDNS?.Split(',').FirstOrDefault()?.Trim();
        if (string.IsNullOrEmpty(dns)) dns = Global.DomainRemoteDNSAddress.First();
        if (new[] { ipv4, ipv6, stack, excluded, dns }.Any(x => x.Contains('|') || x.Any(c => c < 32 || c > 126)))
            throw new InvalidDataException();
        return FormattableString.Invariant($"tun|{port}|{main}|{pre ?? 0}|{ipv4}|{ipv6}|{mtu}|{stack}|{(tun.StrictRoute ? 1 : 0)}|{excluded}|{dns}");
    }

    internal static Task ValidateTunnelAsync(Config config, int port)
    {
        var request = TunnelRequest(config, port, 0, null, Utils.HasGlobalIPv6Address());
        return SendAsync("validate" + request[3..]);
    }

    internal static Task StartTunnelAsync(Config config, int port, int main, int? pre) =>
        SendAsync(TunnelRequest(config, port, main, pre, Utils.HasGlobalIPv6Address()));

    private static async Task<byte> SendAsync(string command)
    {
        if (!OperatingSystem.IsWindows()) throw new PlatformNotSupportedException();
        var connection = new PipeAttempt();
        var started = Stopwatch.GetTimestamp();
        await Gate.WaitAsync().ConfigureAwait(false);
        var wait = Stopwatch.GetElapsedTime(started);
        var stage = "service";
        int reply = -1;
        Exception? failure = null;
        try
        {
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(9));
            var token = timeout.Token;
            var pid = ServicePid();
            stage = "open";
            using var handle = await ConnectAsync(token, connection).ConfigureAwait(false);
            connection.Opened = Stopwatch.GetElapsedTime(started);
            stage = "verify";
            if (!GetNamedPipeServerProcessId(handle, out int actual) || actual != pid)
                throw new UnauthorizedAccessException("Unexpected network service.");
            stage = "write";
            using var pipe = new NamedPipeClientStream(PipeDirection.InOut, true, true, handle);
            var bytes = Encoding.ASCII.GetBytes(command);
            if (bytes.Length > 8192) throw new InvalidDataException();
            var message = new byte[bytes.Length + 2];
            BitConverter.TryWriteBytes(message, (ushort)bytes.Length);
            bytes.CopyTo(message, 2);
            await pipe.WriteAsync(message, token).ConfigureAwait(false);
            connection.Sent = Stopwatch.GetElapsedTime(started);
            var response = new byte[1];
            stage = "read";
            // The broker starts sing-box synchronously on its only pipe. A cold
            // launch took ~22 s on clean Windows. Keep this request and the gate
            // until the reply instead of racing a second request against startup.
            var startingTunnel = command.StartsWith("tun|", StringComparison.Ordinal);
            if (startingTunnel) timeout.CancelAfter(TimeSpan.FromSeconds(45));
            await pipe.ReadExactlyAsync(response, token).ConfigureAwait(false);
            stage = "reply";
            reply = response[0];
            if (response[0] == 8)
            {
                Volatile.Write(ref _status, 8);
                _fault = false;
                if (command == "status") return response[0];
                throw new InvalidOperationException(CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa"
                    ? "کنترل شبکه در اختیار نشست دیگری است. ابتدا اتصال را در همان نشست متوقف کنید."
                    : "Another session controls the network. Stop the connection in that session first.");
            }
            if (response[0] > 7) throw new IOException("V2rayF Network Service rejected the request.");
            // Only ready may release protection after the independent route checks.
            if (startingTunnel && (reply & 3) != 3)
                throw new IOException("V2rayF Network Service did not confirm a protected tunnel.");
            Volatile.Write(ref _status, response[0]);
            _fault = false;
            return response[0];
        }
        catch (Exception error)
        {
            _fault = true;
            failure = error;
            throw new SwitchProtectionException("V2rayF Network Service · " + error.Message, error);
        }
        finally
        {
            var elapsed = Stopwatch.GetElapsedTime(started);
            var utc = DateTime.UtcNow;
            var previousFailures = _statusFailures;
            if (command == "status") _statusFailures = failure == null ? 0 : previousFailures + 1;
            var changed = reply != _lastReply;
            _lastReply = reply;
            bool slowPoll = command == "status" && failure == null && elapsed.TotalMilliseconds >= 500;
            bool reportSlow = slowPoll && (_lastSlow == 0 || Stopwatch.GetElapsedTime(_lastSlow).TotalSeconds >= 30);
            if (reportSlow) _lastSlow = started;
            Gate.Release();

            // A slow log target must never hold the service gate or change the request outcome.
            try
            {
                if (command != "status" || changed || reportSlow ||
                    (failure != null ? previousFailures < 3 || previousFailures % 60 == 59 : previousFailures != 0))
                {
                    LogRequest(command, utc, wait, elapsed, stage, connection, reply, failure, previousFailures);
                }
            }
            catch { /* Diagnostics are best effort. */ }
        }
    }

    // Accessed only under Gate. Ordinary successful status polls stay silent.
    private static int _statusFailures;
    private static int _lastReply = -1;
    private static long _lastSlow;

    private sealed class PipeAttempt
    {
        internal int Count;
        internal int LastError;
        internal TimeSpan? Opened;
        internal TimeSpan? Sent;
    }

    private static void LogRequest(string command, DateTime utc, TimeSpan wait, TimeSpan elapsed,
        string stage, PipeAttempt connection, int reply, Exception? failure, int previousFailures)
    {
        // Never log a request body, endpoint, process arguments or exception message.
        var operation = command switch
        {
            "status" or "block" or "down" or "reset" => command,
            _ when command.StartsWith("tun|", StringComparison.Ordinal) => "tun",
            _ when command.StartsWith("validate|", StringComparison.Ordinal) => "validate",
            _ when command.StartsWith("ready|", StringComparison.Ordinal) => "ready",
            _ => "unknown"
        };
        var cause = failure?.GetBaseException();
        var result = failure != null ? "failed" : reply == 8 ? "busy" : "ok";
        var details = failure == null ? "" : FormattableString.Invariant(
            $" error={failure.GetType().Name} cause={cause!.GetType().Name} hr=0x{cause.HResult:X8} native={(cause as Win32Exception)?.NativeErrorCode ?? 0}");
        var timing = FormattableString.Invariant(
            $"ms={elapsed.TotalMilliseconds:F1} queueMs={wait.TotalMilliseconds:F1} openAtMs={connection.Opened?.TotalMilliseconds ?? -1:F1} sentAtMs={connection.Sent?.TotalMilliseconds ?? -1:F1}");
        Logging.SaveLog(FormattableString.Invariant(
            $"NetworkService utc={utc:O} op={operation} result={result} stage={stage} {timing} attempts={connection.Count} lastOpenError={connection.LastError} reply={reply} priorFailedPolls={previousFailures}{details}"));
    }

    [SupportedOSPlatform("windows")]
    private static async Task<SafePipeHandle> ConnectAsync(CancellationToken token, PipeAttempt connection)
    {
        for (int attempt = 0; ; attempt++)
        {
            connection.Count = attempt + 1;
            // FILE_READ_DATA | FILE_WRITE_DATA | SYNCHRONIZE, anonymous SQOS and overlapped IO.
            // GENERIC_WRITE would also require permission to create new server instances.
            var result = CreateFile(Pipe, 0x100003, 0, 0, 3, 0x40100000, 0);
            if (!result.IsInvalid) return result;
            var reason = Marshal.GetLastWin32Error();
            connection.LastError = reason;
            result.Dispose();
            if (attempt >= 30 || reason is not (2 or 231)) throw new Win32Exception(reason);
            await Task.Delay(25, token).ConfigureAwait(false);
        }
    }

    private static int ServicePid()
    {
        var scm = OpenSCManager(null, null, 1);
        if (scm == 0) throw new Win32Exception();
        var service = OpenService(scm, Name, 4);
        try
        {
            if (service == 0 || !QueryServiceStatusEx(service, 0, out var status, Marshal.SizeOf<ServiceStatus>(), out _))
                throw new Win32Exception();
            if (status.State != 4 || status.ProcessId <= 0) throw new InvalidOperationException("Service stopped.");
            return status.ProcessId;
        }
        finally
        {
            if (service != 0) CloseServiceHandle(service);
            CloseServiceHandle(scm);
        }
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct ServiceStatus
    {
        public int Type, State, Accepted, Error, Specific, Checkpoint, Hint, ProcessId, Flags;
    }
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenSCManager(string? computer, string? database, int access);
    [DllImport("advapi32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern nint OpenService(nint scm, string name, int access);
    [DllImport("advapi32.dll", SetLastError = true)]
    private static extern bool QueryServiceStatusEx(nint service, int level, out ServiceStatus status, int size, out int needed);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(nint handle);
    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, SetLastError = true)]
    private static extern SafePipeHandle CreateFile(string path, int access, int share, nint security, int disposition, int flags, nint template);
    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle handle, out int id);
}
