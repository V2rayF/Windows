using System.IO.Pipes;
using System.Net.NetworkInformation;
using System.Security.AccessControl;
using System.Threading.Tasks;
using Microsoft.Win32.SafeHandles;

namespace V2rayF.Network;

// Watches outlive IPC calls. An unexpected loss of the owner while armed must
// leave an independent WFP session for the next desktop instance to recover.
internal sealed class Protection : IDisposable
{
    private readonly Func<IDisposable> install;
    private IDisposable? block;
    internal bool Blocked => block != null;
    internal bool Armed { get; private set; }

    internal Protection(Func<IDisposable> install) => this.install = install;
    internal void Guard() => block ??= install();
    internal void Commit(bool arm, bool ready)
    {
        if (!Blocked || !ready) throw new InvalidOperationException();
        Armed = arm;
        block!.Dispose();
        block = null;
    }
    internal void Lost()
    {
        if (Armed) Guard();
    }
    public void Dispose()
    {
        block?.Dispose();
        block = null;
        Armed = false;
    }
}

internal sealed class Host : ServiceBase
{
    internal const string Pipe = "V2rayF.Network.1";
    private readonly SecurityIdentifier user;
    private readonly string appKey;
    private readonly object gate = new();
    private readonly Protection protection = new(() => new WindowsSwitchBlock());
    private volatile bool stopping;
    private NamedPipeServerStream? listener;
    private Process? owner;
    private SecurityIdentifier? ownerAccount;
    private bool Shared => user.IsWellKnown(WellKnownSidType.InteractiveSid);
    internal const int Busy = 8;
    private Process[] cores = Array.Empty<Process>();
    private Tunnel? tunnel;
    private Timer? monitor;

    internal Host(SecurityIdentifier user, string appKey)
    {
        this.user = user;
        this.appKey = appKey;
        ServiceName = Setup.Name;
        CanShutdown = true;
        AutoLog = false;
    }

    internal static PipeSecurity Access(SecurityIdentifier user)
    {
        var acl = new PipeSecurity();
        acl.SetAccessRuleProtection(true, false);
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.NetworkSid, null),
            PipeAccessRights.FullControl, AccessControlType.Deny));
        acl.AddAccessRule(new PipeAccessRule(new SecurityIdentifier(WellKnownSidType.LocalSystemSid, null),
            PipeAccessRights.FullControl, AccessControlType.Allow));
        acl.AddAccessRule(new PipeAccessRule(user, PipeAccessRights.ReadData | PipeAccessRights.WriteData |
            PipeAccessRights.ReadAttributes | PipeAccessRights.Synchronize, AccessControlType.Allow));
        return acl;
    }

    protected override void OnStart(string[] args)
    {
        listener = new NamedPipeServerStream(Pipe, PipeDirection.InOut, 1, PipeTransmissionMode.Byte,
            PipeOptions.Asynchronous, 8192, 256, Access(user));
        monitor = new Timer(Check, null, 250, 250);
        _ = Task.Run(() => Serve(listener));
    }

    protected override void OnShutdown() => OnStop();
    protected override void OnStop()
    {
        stopping = true;
        monitor?.Dispose();
        listener?.Dispose();
        lock (gate) Reset();
    }

    private async Task Serve(NamedPipeServerStream server)
    {
        while (!stopping)
        {
            try
            {
                await server.WaitForConnectionAsync().ConfigureAwait(false);
                var input = new byte[8194];
                int used = 0;
                using var expiry = new Timer(_ => { try { server.Disconnect(); } catch { } }, null, 3000, Timeout.Infinite);
                while (used < 2 || used < 2 + BitConverter.ToUInt16(input, 0))
                {
                    if (used == input.Length) throw new InvalidDataException();
                    var n = await server.ReadAsync(input, used, input.Length - used).ConfigureAwait(false);
                    if (n == 0) throw new EndOfStreamException();
                    used += n;
                }
                expiry.Change(Timeout.Infinite, Timeout.Infinite);
                if (used != 2 + BitConverter.ToUInt16(input, 0) ||
                    !GetNamedPipeClientProcessId(server.SafePipeHandle, out int pid)) throw new InvalidDataException();
                using var client = Process.GetProcessById(pid);
                if (client.SessionId == 0 || Setup.AppKey(client.MainModule.FileName) != appKey) throw new UnauthorizedAccessException();
                var account = Account(client);
                if ((!Shared && !user.Equals(account)) || client.HasExited) throw new UnauthorizedAccessException();
                var message = Encoding.ASCII.GetString(input, 2, used - 2).Split('|');
                int status;
                lock (gate)
                {
                    if (stopping) return;
                    status = Execute(client, account, message);
                }
                server.WriteByte((byte)status);
                // Don't disconnect until the client has received the response.
                using var ack = new Timer(_ => { try { server.Disconnect(); } catch { } }, null, 2000, Timeout.Infinite);
                await server.ReadAsync(input, 0, 1).ConfigureAwait(false);
            }
            catch (Exception) when (!stopping)
            {
                try { if (server.IsConnected) server.WriteByte(255); } catch { }
            }
            catch (Exception) when (stopping) { return; }
            // End-of-stream marks the managed pipe Broken. Its native instance
            // still needs to be disconnected before accepting the next request.
            finally { try { server.Disconnect(); } catch (InvalidOperationException) { } catch (IOException) { } }
        }
    }

    // Process exit signals take the fast path. The timer also detects an adapter
    // going down while its process is still alive.
    private void OnProcessExit(object? sender, EventArgs e) => ThreadPool.QueueUserWorkItem(Check);

    private void Watch(Process process)
    {
        process.Exited += OnProcessExit;
        process.EnableRaisingEvents = true;
    }

    private void Check(object? ignored)
    {
        lock (gate)
        {
            if (stopping) return;
            try
            {
                if (owner == null) return;
                var lost = owner.HasExited || cores.Any(p => p.HasExited) || (tunnel != null && !tunnel.Alive);
                if (!lost && tunnel != null && !protection.Blocked)
                    lost = !NetworkInterface.GetAllNetworkInterfaces().Any(n => n.Name == tunnel.Name && n.OperationalStatus == OperationalStatus.Up);
                if (!lost) return;
                protection.Lost();
                DropTunnel();
                ClearCores();
                if (owner.HasExited || !protection.Blocked) ReleaseOwner();
            }
            catch { try { protection.Lost(); } catch { /* retry on next tick */ } }
        }
    }

    private void DropTunnel()
    {
        tunnel?.Dispose();
        tunnel = null;
    }

    private void ClearCores()
    {
        foreach (var core in cores) core.Dispose();
        cores = Array.Empty<Process>();
    }

    // Keep ownership of a crash block across a process exit. Only that account
    // can recover it. The system-wide adapter cannot belong to two sessions.
    private void ReleaseOwner()
    {
        owner?.Dispose();
        owner = null;
        if (!protection.Blocked) ownerAccount = null;
    }

    private void Reset()
    {
        DropTunnel();
        ClearCores();
        protection.Dispose();
        ReleaseOwner();
    }

    private void Track(Process client, string first, string second)
    {
        var ids = second == "0" ? new[] { int.Parse(first) } : new[] { int.Parse(first), int.Parse(second) };
        if (cores.Length > 0)
        {
            if (!cores.Select(p => p.Id).SequenceEqual(ids) || cores.Any(p => p.HasExited)) throw new InvalidOperationException();
            return;
        }
        try
        {
            foreach (var id in ids)
            {
                var core = Process.GetProcessById(id);
                cores = cores.Concat(new[] { core }).ToArray();
                Watch(core);
                if (core.SessionId != client.SessionId || core.HasExited || core.Id == client.Id ||
                    !Account(core).Equals(ownerAccount))
                    throw new InvalidOperationException();
            }
        }
        catch { ClearCores(); throw; }
    }

    internal static bool MayControl(SecurityIdentifier? holder, int? livePid, SecurityIdentifier requester, int pid) =>
        (holder == null || holder.Equals(requester)) && (livePid == null || livePid == pid);

    private int Execute(Process client, SecurityIdentifier account, string[] fields)
    {
        if (owner != null && owner.HasExited) Check(null);
        if (!MayControl(ownerAccount, owner?.Id, account, client.Id)) return Busy;
        switch (fields[0])
        {
            case "status" when fields.Length == 1: break;
            case "validate" when fields.Length == 11:
                _ = Tunnel.Config(fields, Tunnel.AdapterName(client.MainModule.FileName), new[] { client.MainModule.FileName });
                break;
            case "reset" when fields.Length == 1: Reset(); break;
            case "block" when fields.Length == 1:
                if (Shared && owner == null && !ActiveSession(client.SessionId)) return Busy;
                ownerAccount = account;
                try { protection.Guard(); }
                catch { if (owner == null && !protection.Blocked) ownerAccount = null; throw; }
                owner?.Dispose();
                owner = Process.GetProcessById(client.Id);
                Watch(owner);
                ClearCores();
                break;
            case "down" when fields.Length == 1 && protection.Blocked:
                DropTunnel();
                ClearCores();
                break;
            case "tun" when fields.Length == 11 && protection.Blocked && owner != null && tunnel == null:
                Track(client, fields[2], fields[3]);
                var paths = cores.Select(p => p.MainModule.FileName).Distinct().ToArray();
                tunnel = new Tunnel();
                try { tunnel.Start(fields, client.MainModule.FileName, paths, OnProcessExit); }
                catch { DropTunnel(); throw; }
                break;
            case "ready" when fields.Length == 5 && protection.Blocked && owner != null:
                if (fields[3] is not ("0" or "1") || fields[4] != (tunnel == null ? "0" : "1"))
                    throw new InvalidOperationException();
                Track(client, fields[1], fields[2]);
                protection.Commit(fields[3] == "1", !owner.HasExited && cores.All(p => !p.HasExited) && (tunnel == null || tunnel.Alive));
                if (Shared && !protection.Armed && tunnel == null)
                {
                    // A plain proxy needs the broker only during the switch.
                    ClearCores();
                    ReleaseOwner();
                }
                break;
            default: throw new InvalidDataException();
        }
        return (protection.Blocked ? 1 : 0) | (tunnel != null && tunnel.Alive ? 2 : 0) | (protection.Armed ? 4 : 0);
    }

    private static SecurityIdentifier Account(Process process)
    {
        if (!OpenProcessToken(process.Handle, 8, out var token)) throw new Win32Exception();
        try { using var identity = new WindowsIdentity(token); return identity.User ?? throw new UnauthorizedAccessException(); }
        finally { CloseHandle(token); }
    }

    private static bool ActiveSession(int session)
    {
        if (!WTSQuerySessionInformation(IntPtr.Zero, session, 8, out var data, out int size)) return false;
        try { return size >= sizeof(int) && Marshal.ReadInt32(data) == 0; } // WTSActive
        finally { WTSFreeMemory(data); }
    }

    [DllImport("wtsapi32.dll", CharSet=CharSet.Unicode)]
    private static extern bool WTSQuerySessionInformation(IntPtr server, int session, int info, out IntPtr data, out int size);
    [DllImport("wtsapi32.dll")]
    private static extern void WTSFreeMemory(IntPtr data);
    [DllImport("advapi32.dll", SetLastError=true)]
    private static extern bool OpenProcessToken(IntPtr process, int access, out IntPtr token);
    [DllImport("kernel32.dll")]
    private static extern bool CloseHandle(IntPtr handle);
    [DllImport("kernel32.dll", SetLastError=true)]
    private static extern bool GetNamedPipeClientProcessId(SafePipeHandle handle, out int id);
}
