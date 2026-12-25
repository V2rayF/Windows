global using System;
global using System.ComponentModel;
global using System.Diagnostics;
global using System.IO;
global using System.Linq;
global using System.Runtime.InteropServices;
global using System.Security.Principal;
global using System.ServiceProcess;
global using System.Text;
global using System.Threading;
global using ServiceLib.Common;
using System.Security.AccessControl;
using System.Security.Cryptography;

[assembly: System.Reflection.AssemblyTitle("V2rayF Network Service")]
[assembly: System.Reflection.AssemblyVersion("1.0.1.0")]
[assembly: System.Runtime.CompilerServices.InternalsVisibleTo("NetworkChecks")]

namespace V2rayF.Network;

internal static class Setup
{
    internal const string Name = "V2rayFNetwork";
    internal static readonly string Root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "V2rayF Network");
    private static readonly string Exe = Path.Combine(Root, "V2rayF.Network.exe");
    internal static readonly string SharedApp = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.ProgramFiles), "V2rayF", "V2rayF.exe");
    internal const string Shared = "shared";
    private static string ImagePath => Microsoft.Win32.Registry.GetValue(
        @"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\" + Name, "ImagePath", "") as string ?? "";
    internal static string SharedImage => "\"" + Exe + "\" serve " + Shared + " " + AppKey(SharedApp);
    private static readonly string[,] Bundle = {
        { "sing-box.exe", "5C19BB3F8C12D4E85B3D47FE63123A7624B314B58DD7A8E32F51004F1C4D2FAF" },
        { "libcronet.dll", "3217C6260FBCA5F16072E0B79735742F40109A63BB0FF88FD6B96DD6B54A2928" }
    };

    internal static string Hash(byte[] bytes)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(bytes)).Replace("-", "");
    }

    internal static string AppKey(string file) => Hash(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant()));

    private static int Main(string[] args)
    {
        try
        {
            using var account = WindowsIdentity.GetCurrent();
            if (args.Length == 3 && args[0] == "serve" && account.IsSystem)
            {
                if (args[1] == Shared && args[2] != AppKey(SharedApp)) return 5;
                var principal = args[1] == Shared ? new SecurityIdentifier(WellKnownSidType.InteractiveSid, null)
                    : new SecurityIdentifier(args[1]);
                ServiceBase.Run(new Host(principal, args[2]));
                return 0;
            }
            if (!new WindowsPrincipal(account).IsInRole(WindowsBuiltInRole.Administrator)) return 5;
            // Only the elevated machine installer uses these modes. No caller-supplied
            // account, installation path or core path crosses this boundary.
            if (args.Length == 1 && args[0] == "machine-install")
            {
                if (!File.Exists(SharedApp) || ImagePath.Length != 0) return 5;
                Install(Shared, AppKey(SharedApp), Path.Combine(Path.GetDirectoryName(SharedApp), @"bin\sing_box"));
                return 0;
            }
            if (args.Length == 1 && args[0] == "machine-remove")
            {
                if (!string.Equals(ImagePath, SharedImage, StringComparison.OrdinalIgnoreCase)) return 5;
                Remove();
                return 0;
            }
            if (args.Length < 3 || account.User.Value != args[1]) return 5;
            using var desktop = Process.GetProcessById(int.Parse(args[2]));
            if (desktop.SessionId != Process.GetCurrentProcess().SessionId) return 5;
            var app = desktop.MainModule.FileName;
            if (AppKey(app) == AppKey(SharedApp)) return 5;
            if (args.Length == 4 && args[0] == "install") Install(args[1], AppKey(app), args[3]);
            else if (args.Length == 3 && args[0] == "remove" && string.Equals(ImagePath,
                "\"" + Exe + "\" serve " + args[1] + " " + AppKey(app), StringComparison.OrdinalIgnoreCase)) Remove();
            else return 87;
            return 0;
        }
        catch (InvalidDataException) { return 13; }
        catch (Win32Exception error) { return error.NativeErrorCode == 0 ? 1 : error.NativeErrorCode; }
        catch { return 1; }
    }

    // Only the two exact files from the reviewed core bundle can cross this boundary.
    // Copy bytes from the same buffer that was verified. No executable paths from IPC.
    internal static byte[] Verified(string directory, int index)
    {
        if (directory.StartsWith(@"\\") || !Path.IsPathRooted(directory) || directory[1] != ':')
            throw new InvalidDataException();
        using var input = File.OpenRead(Path.Combine(directory, Bundle[index,0]));
        if (input.Length <= 0 || input.Length > 128 * 1024 * 1024) throw new InvalidDataException();
        var bytes = new byte[(int)input.Length];
        int offset = 0;
        while (offset < bytes.Length)
        {
            int read = input.Read(bytes, offset, bytes.Length - offset);
            if (read == 0) throw new InvalidDataException();
            offset += read;
        }
        if (Hash(bytes) != Bundle[index,1]) throw new InvalidDataException();
        return bytes;
    }

    private static void Install(string sid, string key, string source)
    {
        if (Directory.Exists(Root)) throw new IOException("Service directory exists.");
        var exe = Verified(source, 0);
        var dll = Verified(source, 1);
        var acl = new DirectorySecurity();
        acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
        acl.SetAccessRuleProtection(true, false);
        foreach (var role in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid,
            WellKnownSidType.BuiltinUsersSid })
            acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(role, null),
                role == WellKnownSidType.BuiltinUsersSid ? FileSystemRights.ReadAndExecute : FileSystemRights.FullControl,
                InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
        var scm = OpenSCManager(null, null, 3);
        if (scm == IntPtr.Zero) throw new Win32Exception();
        IntPtr service = IntPtr.Zero;
        bool created = false;
        using var gate = new Mutex(false, @"Global\V2rayF.Setup.Network");
        try
        {
            if (!gate.WaitOne(0)) throw new IOException();
            if (Directory.Exists(Root)) throw new IOException();
            Directory.CreateDirectory(Root, acl);
            CheckRoot();
            created = true;
            File.Copy(Process.GetCurrentProcess().MainModule.FileName, Exe, false);
            File.WriteAllBytes(Path.Combine(Root, Bundle[0,0]), exe);
            File.WriteAllBytes(Path.Combine(Root, Bundle[1,0]), dll);
            var image = "\"" + Exe + "\" serve " + sid + " " + key;
            service = CreateService(scm, Name, "V2rayF Network Service", 0x10014, 16, 2, 1, image,
                null, IntPtr.Zero, null, null, null);
            if (service == IntPtr.Zero) throw new Win32Exception();
            using var controller = new ServiceController(Name);
            controller.Start();
            controller.WaitForStatus(ServiceControllerStatus.Running, TimeSpan.FromSeconds(15));
        }
        catch
        {
            if (service != IntPtr.Zero) DeleteService(service);
            if (created) CleanFiles();
            throw;
        }
        finally
        {
            if (service != IntPtr.Zero) CloseServiceHandle(service);
            CloseServiceHandle(scm);
        }
    }

    private static void CheckRoot()
    {
        if ((File.GetAttributes(Root) & FileAttributes.ReparsePoint) != 0) throw new IOException();
        var acl = Directory.GetAccessControl(Root);
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            var id = (SecurityIdentifier)rule.IdentityReference;
            if (rule.AccessControlType == AccessControlType.Allow &&
                !id.IsWellKnown(WellKnownSidType.LocalSystemSid) && !id.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
                && (rule.FileSystemRights & ~FileSystemRights.ReadAndExecute & ~FileSystemRights.Synchronize) != 0)
                throw new UnauthorizedAccessException();
        }
    }

    private static void Remove()
    {
        CheckRoot();
        using var controller = new ServiceController(Name);
        if (controller.Status != ServiceControllerStatus.Stopped)
        {
            controller.Stop();
            controller.WaitForStatus(ServiceControllerStatus.Stopped, TimeSpan.FromSeconds(15));
        }
        var scm = OpenSCManager(null, null, 1);
        if (scm == IntPtr.Zero) throw new Win32Exception();
        var handle = OpenService(scm, Name, 0x10000);
        try { if (handle == IntPtr.Zero || !DeleteService(handle)) throw new Win32Exception(); }
        finally { if (handle != IntPtr.Zero) CloseServiceHandle(handle); CloseServiceHandle(scm); }
        CleanFiles();
    }

    private static void CleanFiles()
    {
        foreach (var file in new[] { "sing-box.exe", "libcronet.dll", "V2rayF.Network.exe", "tun.json" })
        {
            // SCM can report Stopped before Windows releases the executable image.
            for (int attempt = 0; ; attempt++)
            {
                try { File.Delete(Path.Combine(Root, file)); break; }
                catch (Exception ex) when (attempt < 30 && (ex is IOException || ex is UnauthorizedAccessException))
                { Thread.Sleep(100); }
            }
        }
        if (!Directory.EnumerateFileSystemEntries(Root).Any()) Directory.Delete(Root);
    }

    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern IntPtr OpenSCManager(string? computer, string? database, int access);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern IntPtr CreateService(IntPtr scm, string name, string display, int access, int type,
        int start, int error, string image, string? group, IntPtr tag, string? dependencies, string? user, string? password);
    [DllImport("advapi32.dll", CharSet=CharSet.Unicode, SetLastError=true)]
    private static extern IntPtr OpenService(IntPtr scm, string name, int access);
    [DllImport("advapi32.dll", SetLastError=true)]
    private static extern bool DeleteService(IntPtr service);
    [DllImport("advapi32.dll")]
    private static extern bool CloseServiceHandle(IntPtr handle);
}
