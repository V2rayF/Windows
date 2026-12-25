using Microsoft.Win32;
using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.IO.Compression;
using System.Linq;
using System.Reflection;
using System.Security.Cryptography;
using System.Text;
using System.Security.Principal;
using System.Security.AccessControl;
using System.Runtime.InteropServices;
using System.Runtime.InteropServices.ComTypes;

internal sealed class Installer
{
    internal const string Version = "1.0.0-beta.2";
    internal const string App = "V2rayF.exe", RemoveExe = "Uninstall.exe";
    const string KeyName = @"Software\Microsoft\Windows\CurrentVersion\Uninstall\V2rayF";
    const string Startup = @"Software\Microsoft\Windows\CurrentVersion\Run";
    const string Retained = ".v2rayf-data";
    static readonly StringComparer Same = StringComparer.OrdinalIgnoreCase;
    static readonly string[] Values = { "DisplayName", "Publisher", "DisplayVersion", "InstallLocation", "DisplayIcon",
        "UninstallString", "NoModify", "NoRepair", "EstimatedSize" };
    internal static readonly Assembly Bundle = Assembly.GetExecutingAssembly();
    internal static Stream Resource(string name) => Bundle.GetManifestResourceStream(name) ?? throw new InvalidDataException(name);
    static string Hash(Stream stream)
    {
        using var sha = SHA256.Create();
        return BitConverter.ToString(sha.ComputeHash(stream)).Replace("-", "");
    }
    static string Hash(string file) { using var f = File.OpenRead(file); return Hash(f); }
    static string HashPath(string file) => Hash(new MemoryStream(Encoding.UTF8.GetBytes(Path.GetFullPath(file).ToUpperInvariant())));
    static string UserPath(Environment.SpecialFolder folder) => Environment.GetFolderPath(folder);
    const string MachineKey = KeyName + ".Machine";
    static string Registration(bool machine) => machine ? MachineKey : KeyName;
    static string Lookup(bool machine)
    {
        using var key = (machine ? Registry.LocalMachine : Registry.CurrentUser).OpenSubKey(Registration(machine));
        return key?.GetValue("InstallLocation") as string;
    }
    internal static string Existing => Lookup(false);
    internal static string MachineExisting => Lookup(true);
    internal static string MachinePath => Path.Combine(UserPath(Environment.SpecialFolder.ProgramFiles), "V2rayF");
    static string ServiceImage => Registry.GetValue(@"HKEY_LOCAL_MACHINE\SYSTEM\CurrentControlSet\Services\V2rayFNetwork",
        "ImagePath", "") as string ?? "";
    internal static string ExpectedService => "\"" + Path.Combine(UserPath(Environment.SpecialFolder.ProgramFiles),
        "V2rayF Network", "V2rayF.Network.exe") + "\" serve shared " + HashPath(Path.Combine(MachinePath, App));
    internal static bool SharedService => Same.Equals(ServiceImage, ExpectedService);
    internal static string CommonDesktop => Link(UserPath(Environment.SpecialFolder.CommonDesktopDirectory), true);
    internal static string CommonMenu => Link(UserPath(Environment.SpecialFolder.CommonPrograms), true);
    internal static string DefaultPath => Path.Combine(UserPath(Environment.SpecialFolder.LocalApplicationData), "Programs", "V2rayF");
    static string Link(string folder, bool common = false) => !string.IsNullOrEmpty(folder)
        ? Path.Combine(folder,common ? "V2rayF (All users).lnk" : "V2rayF.lnk") : throw new IOException("Windows shortcut folder is unavailable.");
    internal static string Desktop => Link(UserPath(Environment.SpecialFolder.DesktopDirectory));
    internal static string Menu => Link(UserPath(Environment.SpecialFolder.Programs));
    [ComImport, Guid("00021401-0000-0000-C000-000000000046")]
    class ShellLink {}
    [ComImport, Guid("000214F9-0000-0000-C000-000000000046"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellLinkW
    {
        void GetPath([Out,MarshalAs(UnmanagedType.LPWStr)] StringBuilder path,int count,IntPtr data,uint flags);
        void GetIDList(out IntPtr list);
        void SetIDList(IntPtr list);
        void GetDescription(IntPtr text,int count);
        void SetDescription([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetWorkingDirectory(IntPtr text,int count);
        void SetWorkingDirectory([MarshalAs(UnmanagedType.LPWStr)] string dir);
        void GetArguments(IntPtr text,int count);
        void SetArguments([MarshalAs(UnmanagedType.LPWStr)] string text);
        void GetHotkey(out short key);
        void SetHotkey(short key);
        void GetShowCmd(out int show);
        void SetShowCmd(int show);
        void GetIconLocation(IntPtr file,int count,out int index);
        void SetIconLocation([MarshalAs(UnmanagedType.LPWStr)] string file,int index);
        void SetRelativePath([MarshalAs(UnmanagedType.LPWStr)] string file,uint flags);
        void Resolve(IntPtr window,uint flags);
        void SetPath([MarshalAs(UnmanagedType.LPWStr)] string file);
    }
    internal static bool OwnLink(string link, string app)
    {
        if (!File.Exists(link)) return false;
        CheckPath(link);
        var shortcut = (IShellLinkW)new ShellLink();
        try {
            ((IPersistFile)shortcut).Load(link,0);
            var buffer = new StringBuilder(1024);
            shortcut.GetPath(buffer,buffer.Capacity,IntPtr.Zero,4);
            return Same.Equals(buffer.ToString(),app);
        } finally { Marshal.ReleaseComObject(shortcut); }
    }
    static void MakeLink(string path, string app)
    {
        var shortcut = (IShellLinkW)new ShellLink();
        try {
            shortcut.SetPath(app);
            shortcut.SetDescription("V2rayF");
            shortcut.SetIconLocation(app,0);
            shortcut.SetWorkingDirectory(Path.GetDirectoryName(app));
            ((IPersistFile)shortcut).Save(path,true);
        } finally { Marshal.ReleaseComObject(shortcut); }
        if (!OwnLink(path,app)) throw new IOException("Shortcut verification failed.");
    }

    // Work only with local, ordinary directories. Never follow a junction out of the selected tree.
    internal static string Normalize(string input)
    {
        string raw = input.Trim().TrimEnd('\\');
        if (raw.Length < 4 || raw.Length > 155 || !char.IsLetter(raw[0]) || raw[1] != ':' || raw[2] != '\\'
            || raw.Substring(3).Split('\\').Any(s => s.Length == 0 || s.EndsWith(".") || s.EndsWith(" ")
                || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0)
            || new DriveInfo(raw.Substring(0, 3)).DriveType != DriveType.Fixed)
            throw new IOException("Choose a local folder with a shorter absolute path.");
        var result = Path.GetFullPath(raw);
        CheckPath(result);
        return result;
    }
    static void CheckPath(string path)
    {
        for (string p = path; p != null; p = Path.GetDirectoryName(p))
        {
            try {
                if ((File.GetAttributes(p) & FileAttributes.ReparsePoint) != 0)
                    throw new IOException("Linked locations are unsupported: " + p);
            }
            catch (FileNotFoundException) { }
            catch (DirectoryNotFoundException) { }
        }
    }
    static Dictionary<string,string> ReadManifest()
    {
        var entries = new Dictionary<string,string>(Same);
        using var r = new StreamReader(Resource("Files"));
        while (r.ReadLine() is string line)
        {
            string item = line.Substring(65).Replace('/', '\\');
            var parts = item.Split('\\');
            bool core = parts[0] == "bin" && (parts.Length == 2 || (parts.Length == 3 &&
                new[] { "xray", "sing_box", "mihomo", "srss" }.Contains(parts[1])));
            if ((!core && parts.Length > 1 && (parts.Length != 2 || parts[0] != "licenses"))
                || parts.Any(s => s.Length == 0 || s.EndsWith(".") || s.EndsWith(" ") || s.IndexOfAny(Path.GetInvalidFileNameChars()) >= 0))
                throw new InvalidDataException("Invalid package path.");
            entries.Add(item, line.Substring(0, 64));
        }
        if (!entries.ContainsKey(App) || entries.Keys.Count(IsCore) != 25)
            throw new InvalidDataException("Incomplete offline package.");
        return entries;
    }
    static bool IsCore(string name) => name.StartsWith(@"bin\", StringComparison.Ordinal);
    static readonly string[] Subfolders = { "licenses", "bin", @"bin\xray", @"bin\sing_box", @"bin\mihomo", @"bin\srss" };
    static void CreateTree(string folder)
    {
        foreach (var child in Subfolders) Directory.CreateDirectory(Path.Combine(folder,child));
    }
    static void EmptyTree(string folder)
    {
        foreach (var child in Subfolders.Reverse()) Empty(Path.Combine(folder,child));
    }
    static void WriteVerified(Stream input, string path, string digest)
    {
        using (var output = new FileStream(path, FileMode.CreateNew, FileAccess.Write)) input.CopyTo(output);
        if (Hash(path) != digest) throw new InvalidDataException("Package verification failed: " + Path.GetFileName(path));
    }
    static void Stage(string path, Dictionary<string,string> files, Action<int> progress)
    {
        CreateTree(path);
        using var zip = new ZipArchive(Resource("Portable"), ZipArchiveMode.Read);
        const string prefix = "V2rayF-" + Version + "/";
        int done = 0;
        foreach (var pair in files)
        {
            var entry = zip.GetEntry(prefix + pair.Key.Replace('\\', '/')) ?? throw new InvalidDataException(pair.Key);
            using var input = entry.Open();
            WriteVerified(input, Path.Combine(path, pair.Key), pair.Value);
            progress(10 + 64 * ++done / files.Count);
        }
        using var program = Resource("Remover");
        using var digest = Resource("Remover");
        WriteVerified(program, Path.Combine(path, RemoveExe), Hash(digest));
    }
    static void Empty(string folder)
    {
        if (Directory.Exists(folder) && !Directory.EnumerateFileSystemEntries(folder).Any()) Directory.Delete(folder);
    }
    static void SetRegistration(string root, bool remove, bool machine)
    {
        var hive = machine ? Registry.LocalMachine : Registry.CurrentUser;
        if (remove) {
            hive.DeleteSubKey(Registration(machine), false);
            return;
        }
        object[] data = { machine ? "V2rayF (All users)" : "V2rayF", "V2rayF contributors", Version, root, Path.Combine(root, App),
            "\"" + Path.Combine(root, RemoveExe) + "\"", 1, 1, 350000 };
        using var key = hive.CreateSubKey(Registration(machine));
        for (int i = 0; i < Values.Length; ++i) key.SetValue(Values[i], data[i]);
    }
    static Action RegistryRollback(bool machine)
    {
        var hive = machine ? Registry.LocalMachine : Registry.CurrentUser;
        using var key = hive.OpenSubKey(Registration(machine));
        var previous = key?.GetValueNames().ToDictionary(n => n, n => key.GetValue(n));
        return () => {
            if (previous == null) { hive.DeleteSubKey(Registration(machine), false); return; }
            using var restore = hive.CreateSubKey(Registration(machine));
            foreach (var name in Values) restore.DeleteValue(name, false);
            foreach (var p in previous) restore.SetValue(p.Key, p.Value);
        };
    }
    static void ClearAutoStart(string app)
    {
        using var key = Registry.CurrentUser.OpenSubKey(Startup, true);
        if (key == null) return;
        foreach (string name in key.GetValueNames())
            if (name.StartsWith("v2rayNAutoRun_", StringComparison.Ordinal) && Same.Equals((key.GetValue(name) as string)?.Trim('"'), app))
                key.DeleteValue(name, false);
    }

    // The elevated worker accepts only fixed flags. It never uses a destination,
    // a registry key, a payload or user data supplied by the unelevated wizard.
    internal static void Machine(bool remove, bool desktop, bool service, Action<int> progress)
    {
        using var identity = WindowsIdentity.GetCurrent();
        if (!new WindowsPrincipal(identity).IsInRole(WindowsBuiltInRole.Administrator)) throw new UnauthorizedAccessException();
        using var gate = new System.Threading.Mutex(false, @"Global\V2rayF-Machine-Setup");
        try { if (!gate.WaitOne(0)) throw new IOException("Setup is running in another session."); }
        catch (System.Threading.AbandonedMutexException) { }
        try { Execute(MachinePath, remove, desktop, progress, true, service, ChangeService); }
        finally { gate.ReleaseMutex(); }
    }

    static void CheckProtectedDirectory(string root)
    {
        if (!Directory.Exists(root)) return;
        var acl = Directory.GetAccessControl(root);
        bool Trusted(SecurityIdentifier sid) => sid.IsWellKnown(WellKnownSidType.LocalSystemSid)
            || sid.IsWellKnown(WellKnownSidType.BuiltinAdministratorsSid)
            || sid.Value == "S-1-5-80-956008885-3418522649-1831038044-1853292631-2271478464";
        if (!Trusted((SecurityIdentifier)acl.GetOwner(typeof(SecurityIdentifier)))) throw new UnauthorizedAccessException();
        foreach (FileSystemAccessRule rule in acl.GetAccessRules(true, true, typeof(SecurityIdentifier)))
        {
            var id = (SecurityIdentifier)rule.IdentityReference;
            if (rule.AccessControlType != AccessControlType.Allow || Trusted(id)) continue;
            if (id.IsWellKnown(WellKnownSidType.CreatorOwnerSid) &&
                (rule.PropagationFlags & PropagationFlags.InheritOnly) != 0) continue;
            // Inherit-only entries may retain GENERIC_READ and GENERIC_EXECUTE.
            const FileSystemRights genericReadExecute = (FileSystemRights)unchecked((int)0xA0000000);
            if ((rule.FileSystemRights & ~(FileSystemRights.ReadAndExecute | FileSystemRights.Synchronize | genericReadExecute)) != 0)
                throw new UnauthorizedAccessException();
        }
    }

    static void ChangeService(string temp, bool remove)
    {
        var tool = Path.Combine(temp, "V2rayF.Network.exe");
        try {
            using (var input = Resource("NetworkService"))
            using (var digest = Resource("NetworkService")) WriteVerified(input, tool, Hash(digest));
            using var locked = File.OpenRead(tool);
            using var worker = Process.Start(new ProcessStartInfo(tool,remove ? "machine-remove" : "machine-install") {
                WorkingDirectory = temp, UseShellExecute = false, CreateNoWindow = true
            });
            worker.WaitForExit();
            if (worker.ExitCode != 0) throw new InvalidOperationException("Network service operation failed.");
        }
        finally { if (File.Exists(tool)) File.Delete(tool); }
    }

    internal static void Execute(string input, bool remove, bool desktop, Action<int> progress,
        bool machine = false, bool service = false, Action<string,bool> changeService = null)
    {
        var root = Normalize(input);
        string app = Path.Combine(root, App), marker = Path.Combine(root, Retained);
        var previous = Lookup(machine);
        var menu = machine ? CommonMenu : Menu;
        var desktopFile = machine ? CommonDesktop : Desktop;
        bool change = false;
        if (machine)
        {
            if (!Same.Equals(root, MachinePath) || changeService == null) throw new UnauthorizedAccessException();
            if (service && !remove && ServiceImage.Length > 0 && !SharedService)
                throw new InvalidOperationException("A different network service is installed.");
            change = remove ? SharedService : service && !SharedService;
#if !SETUP_QA
            {
                CheckProtectedDirectory(root);
                foreach (var sub in Subfolders) { CheckPath(Path.Combine(root,sub)); CheckProtectedDirectory(Path.Combine(root,sub)); }
            }
#endif
        }
        else if (service || Same.Equals(root, MachinePath)) throw new UnauthorizedAccessException();
        if ((remove && previous == null) || (previous != null && !Same.Equals(previous,root)))
            throw new IOException("Use the existing installation folder.");
        if (remove)
        {
            if (!(machine && change) && ServiceImage.TrimEnd().EndsWith(" " + HashPath(app), StringComparison.OrdinalIgnoreCase))
                throw new InvalidOperationException("Disable Kill Switch, select Stop, remove the network service in V2rayF settings, then exit.");
        }
        CheckPath(marker);
        var files = ReadManifest();
        bool retained = File.Exists(marker) && new FileInfo(marker).Length == 64 && File.ReadAllText(marker) == HashPath(app);
        if (previous == null && Directory.Exists(root) && Directory.EnumerateFileSystemEntries(root).Any() && !retained)
            throw new IOException("Choose an empty folder. Keep portable copies separate.");
        if (File.Exists(marker) && !retained) throw new IOException("Unexpected installation marker.");
        // A core or rule set updated in the client takes precedence over the factory snapshot.
        // Keep the adjacent runtime DLL with a modified core when uninstalling.
        var keep = new HashSet<string>(Same);
        foreach (string name in files.Keys.Concat(new[]{RemoveExe}))
        {
            string file = Path.Combine(root,name);
            CheckPath(file);
            if (IsCore(name) && File.Exists(file)) {
                if (remove ? Hash(file) != files[name] : !machine) {
                    keep.Add(name);
                    var folder = Path.GetDirectoryName(name);
                    if (remove && (folder == @"bin\sing_box" || folder == @"bin\xray"))
                        keep.UnionWith(files.Keys.Where(n => Path.GetDirectoryName(n) == folder));
                }
                continue;
            }
            if (Directory.Exists(file) || (previous == null && File.Exists(file))) throw new IOException("File conflict: " + name);
            if (File.Exists(file) && name == App) {
                try { using var handle = File.Open(file, FileMode.Open, FileAccess.Read, FileShare.None); }
                catch (IOException) { throw new IOException("Exit V2rayF from the tray before continuing."); }
            }
        }
        foreach (var name in keep) files.Remove(name);
        var owned = files.Keys.Concat(new[]{RemoveExe}).ToList();
        if (remove)
        {
            foreach (var p in files) {
                if (IsCore(p.Key)) continue;
                string file = Path.Combine(root,p.Key);
                if (File.Exists(file) && Hash(file) != p.Value) owned.Remove(p.Key);
            }
            if (File.Exists(Path.Combine(root,RemoveExe)) && Hash(Path.Combine(root,RemoveExe)) != Hash(Bundle.Location))
                throw new IOException("Use the uninstaller that belongs to this version.");
        }
        if (!remove && new DriveInfo(Path.GetPathRoot(root)).AvailableFreeSpace < 400L*1024*1024)
            throw new IOException("At least 400 MiB of free space is required.");
        progress(5);
#if !SETUP_QA
        if (machine && !Directory.Exists(root)) {
            var acl = new DirectorySecurity();
            acl.SetOwner(new SecurityIdentifier(WellKnownSidType.BuiltinAdministratorsSid, null));
            acl.SetAccessRuleProtection(true, false);
            foreach (var role in new[] { WellKnownSidType.LocalSystemSid, WellKnownSidType.BuiltinAdministratorsSid,
                WellKnownSidType.BuiltinUsersSid })
                acl.AddAccessRule(new FileSystemAccessRule(new SecurityIdentifier(role, null),
                    role == WellKnownSidType.BuiltinUsersSid ? FileSystemRights.ReadAndExecute : FileSystemRights.FullControl,
                    InheritanceFlags.ContainerInherit | InheritanceFlags.ObjectInherit, PropagationFlags.None, AccessControlType.Allow));
            Directory.CreateDirectory(root, acl);
            CheckProtectedDirectory(root);
        }
#endif
        Directory.CreateDirectory(root);
        var temp = Path.Combine(root,".setup-" + Guid.NewGuid().ToString("N"));
        var stage = Path.Combine(temp, "new");
        var backup = Path.Combine(temp, "old");
        var undo = new Stack<Action>();
        var discard = new List<string>();
        var completed = false;
        bool rollbackFailed = false;
        try {
            CreateTree(backup);
            if (!remove) {
                Stage(stage, files, progress);
                CreateTree(root);
            }
            int index = 0;
            foreach (var item in owned)
            {
                string file = Path.Combine(root,item), saved = Path.Combine(backup,item);
                if (File.Exists(file)) {
                    File.Move(file,saved);
                    undo.Push(() => File.Move(saved,file));
                }
                if (!remove) {
                    File.Move(Path.Combine(stage,item),file);
                    undo.Push(() => File.Delete(file));
                }
                progress(75 + ++index*18/owned.Count);
            }
            foreach (var link in new[]{menu, desktopFile})
            {
                bool want = !remove && (link == menu || desktop);
                if (!want && !File.Exists(link)) continue;
                if (File.Exists(link) && !OwnLink(link,app)) {
                    if (want) throw new IOException("An unrelated shortcut already exists: " + link);
                    continue;
                }
                if (File.Exists(link)) {
                    string saved = link + "." + Guid.NewGuid().ToString("N") + ".bak";
                    File.Move(link,saved);
                    discard.Add(saved);
                    undo.Push(() => File.Move(saved,link));
                }
                if (want) {
                    CheckPath(link);
                    undo.Push(() => File.Delete(link));
                    MakeLink(link, app);
                }
            }
            undo.Push(RegistryRollback(machine));
            SetRegistration(root,remove,machine);
            if (remove) {
                if (!retained) {
                    File.WriteAllText(marker, HashPath(app), new UTF8Encoding(false));
                    undo.Push(() => File.Delete(marker));
                }
                if (!machine) ClearAutoStart(app);
            } else if (retained) {
                File.Delete(marker);
                undo.Push(() => File.WriteAllText(marker, HashPath(app), new UTF8Encoding(false)));
            }
            // Last step of the transaction. A service failure rolls the shell,
            // registration and installed files back together.
            if (change) { progress(96); changeService(temp, remove); }
            completed = true;
        }
        catch {
            while (undo.Count > 0) {
                try { undo.Pop()(); } catch { rollbackFailed = true; }
            }
            if (rollbackFailed) throw new IOException("Recovery files retained in " + temp);
            throw;
        }
        finally {
            if (!rollbackFailed) {
                foreach (var dir in new[]{stage,backup}) {
                    foreach (string item in owned) {
                        var scratch = Path.Combine(dir,item);
                        if (File.Exists(scratch)) File.Delete(scratch);
                    }
                    EmptyTree(dir);
                    Empty(dir);
                }
                foreach (string old in discard) File.Delete(old);
                Empty(temp);
                if (!completed && previous == null) {
                    EmptyTree(root);
                    Empty(root);
                }
                if (completed && remove) {
                    EmptyTree(root);
                    if (Directory.EnumerateFileSystemEntries(root).All(f => Same.Equals(f,marker))) File.Delete(marker);
                    Empty(root);
                }
            }
        }
        progress(100);
    }
}
