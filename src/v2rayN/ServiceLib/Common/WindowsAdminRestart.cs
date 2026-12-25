using Microsoft.Win32.SafeHandles;
using System.IO.Pipes;
using System.Security.AccessControl;
using System.Security.Principal;

namespace ServiceLib.Common;

// Only the Avalonia Windows entry point opts in. Route IDs belong to the running
// session and must not go into the command line or the saved proxy list.
public sealed record DesktopRestart(bool EnableTun, bool Protect, bool LocalData, string[]? Route, string? GroupMember);

[SupportedOSPlatform("windows")]
public static class WindowsAdminRestart
{
    public const string Argument = "--v2rayf-restart=";
    private const byte Ready = 1, Proceed = 2;

    public static bool UseProxyOnStartup(Config config, bool elevated, bool requestedTun)
    {
        if (elevated && requestedTun) config.TunModeItem.EnableTun = true;
        if (elevated || !config.TunModeItem.EnableTun) return false;

        // A previous TUN session must not cause another prompt on normal launch.
        config.TunModeItem.EnableTun = false;
        config.SystemProxyItem.SysProxyType = ESysProxyType.ForcedChange;
        return true;
    }

    internal static ProcessStartInfo StartInfo(Guid key) => new()
    {
        FileName = Utils.GetExePath(),
        WorkingDirectory = AppContext.BaseDirectory,
        UseShellExecute = true,
        Verb = "runas",
        Arguments = Argument + key.ToString("N")
    };

    private static string PipeName(Guid key) => $"V2rayF-{key:N}";

    internal static NamedPipeServerStream CreateServer(Guid key)
    {
        using var identity = WindowsIdentity.GetCurrent();
        var security = new PipeSecurity();
        security.SetAccessRuleProtection(true, false);
        security.AddAccessRule(new PipeAccessRule(identity.User!, PipeAccessRights.FullControl, AccessControlType.Allow));
        return NamedPipeServerStreamAcl.Create(PipeName(key), PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous | PipeOptions.FirstPipeInstance, 0, 0, security);
    }

    public static async Task<bool> LaunchAsync(DesktopRestart request, Func<bool> cancelled)
    {
        var key = Guid.NewGuid();
        using var pipe = CreateServer(key);
        if (cancelled()) return false;
        Process? child;
        try { child = Process.Start(StartInfo(key)); }
        catch (Win32Exception ex) when (ex.NativeErrorCode == 1223) { return false; }
        using (child)
        {
            if (child == null) throw new InvalidOperationException("Elevation failed.");
            using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
            await SendAsync(pipe, child.Id, request, cancelled, timeout.Token);
            return true;
        }
    }

    internal static async Task SendAsync(NamedPipeServerStream pipe, int childId, DesktopRestart request,
        Func<bool> cancelled, CancellationToken token)
    {
        await pipe.WaitForConnectionAsync(token);
        if (!GetNamedPipeClientProcessId(pipe.SafePipeHandle, out var peer) || peer != childId)
            throw new InvalidOperationException("Unexpected restart client.");
        var payload = JsonSerializer.SerializeToUtf8Bytes(request);
        await pipe.WriteAsync(BitConverter.GetBytes(payload.Length), token);
        await pipe.WriteAsync(payload, token);
        await ExpectAsync(pipe, Ready, token);
        if (cancelled()) throw new OperationCanceledException();
        await pipe.WriteAsync(new byte[] { Proceed }, token);
    }

    public static DesktopRestart? Receive(string argument)
    {
        if (!Utils.IsAdministrator() || !Guid.TryParseExact(argument[Argument.Length..], "N", out var key)) return null;
        using var timeout = new CancellationTokenSource(TimeSpan.FromSeconds(20));
        using var server = ReceiveAsync(key, CoreManager.Instance.ProtectElevatedRestart, timeout.Token)
            .GetAwaiter().GetResult();
        // Keep the new WFP session alive through proxy restoration and core teardown.
        // Never start a second database writer, tray icon or listener beside the old one.
        return server.Parent.WaitForExit(60000) ? server.Request : null;
    }

    internal sealed record Transfer(Process Parent, DesktopRestart Request) : IDisposable
    {
        public void Dispose() => Parent.Dispose();
    }

    internal static async Task<Transfer> ReceiveAsync(Guid key, Action protect, CancellationToken token)
    {
        using var pipe = new NamedPipeClientStream(".", PipeName(key), PipeDirection.InOut,
            PipeOptions.Asynchronous, TokenImpersonationLevel.Anonymous);
        await pipe.ConnectAsync(token);
        if (!GetNamedPipeServerProcessId(pipe.SafePipeHandle, out var id))
            throw new Win32Exception(Marshal.GetLastWin32Error());
        var parent = Process.GetProcessById(id);
        try
        {
            using var self = Process.GetCurrentProcess();
            if (parent.SessionId != self.SessionId ||
                !string.Equals(parent.MainModule?.FileName, Utils.GetExePath(), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Unexpected restart owner.");
            var header = new byte[sizeof(int)];
            await pipe.ReadExactlyAsync(header, token);
            int length = BitConverter.ToInt32(header);
            if (length is < 1 or > 65536) throw new InvalidDataException();
            var payload = new byte[length];
            await pipe.ReadExactlyAsync(payload, token);
            var request = JsonSerializer.Deserialize<DesktopRestart>(payload) ?? throw new InvalidDataException();
            if (request.Protect) protect();
            await pipe.WriteAsync(new byte[] { Ready }, token);
            await ExpectAsync(pipe, Proceed, token);
            return new Transfer(parent, request);
        }
        catch
        {
            parent.Dispose();
            throw;
        }
    }

    private static async Task ExpectAsync(Stream pipe, byte expected, CancellationToken token)
    {
        var signal = new byte[1];
        await pipe.ReadExactlyAsync(signal, token);
        if (signal[0] != expected) throw new InvalidDataException();
    }

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle pipe, out int id);

    [DllImport("kernel32.dll", SetLastError = true)]
    private static extern bool GetNamedPipeServerProcessId(SafePipeHandle pipe, out int id);
}
