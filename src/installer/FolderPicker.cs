using System;
using System.IO;
using System.Runtime.InteropServices;

// Use Explorer's current folder picker with its normal address bar and keyboard navigation.
internal static class FolderPicker
{
    [ComImport, Guid("DC1C5A9C-E88A-4DDE-A5A1-60F82A20AEF7")]
    class FileOpenDialog { }
    [ComImport, Guid("42F85136-DB7E-439C-85F1-E4075D135FC8"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IFileDialog
    {
        [PreserveSig] int Show(IntPtr owner);
        void SetFileTypes(uint count,IntPtr specs);
        void SetFileTypeIndex(uint index);
        void GetFileTypeIndex(out uint index);
        void Advise(IntPtr callback,out uint cookie);
        void Unadvise(uint cookie);
        void SetOptions(uint flags);
        void GetOptions(out uint flags);
        void SetDefaultFolder(IShellItem item);
        void SetFolder(IShellItem item);
        void GetFolder(out IShellItem item);
        void GetCurrentSelection(out IShellItem item);
        void SetFileName([MarshalAs(UnmanagedType.LPWStr)]string name);
        void GetFileName([MarshalAs(UnmanagedType.LPWStr)]out string name);
        void SetTitle([MarshalAs(UnmanagedType.LPWStr)]string title);
        void SetOkButtonLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
        void SetFileNameLabel([MarshalAs(UnmanagedType.LPWStr)]string label);
        void GetResult(out IShellItem item);
    }
    [ComImport, Guid("43826D1E-E718-42EE-BC55-A1E261C37BFE"), InterfaceType(ComInterfaceType.InterfaceIsIUnknown)]
    interface IShellItem
    {
        void BindToHandler(IntPtr context,ref Guid bhid,ref Guid iid,out IntPtr value);
        void GetParent(out IShellItem parent);
        void GetDisplayName(uint kind,[MarshalAs(UnmanagedType.LPWStr)]out string name);
    }
    [DllImport("shell32.dll",CharSet=CharSet.Unicode,ExactSpelling=true)]
    static extern int SHCreateItemFromParsingName(string path,IntPtr context,ref Guid id,out IShellItem item);

    internal static string Select(IntPtr owner,string title,string confirm)
    {
        const uint pickFolders=0x20, filesOnly=0x40, noChangeDirectory=8, mustExist=0x800, noHistory=0x2000000;
        var dialog=(IFileDialog)new FileOpenDialog();
        try {
            dialog.GetOptions(out var flags);
            dialog.SetOptions(flags|pickFolders|filesOnly|noChangeDirectory|mustExist|noHistory);
            dialog.SetTitle(title);
            dialog.SetOkButtonLabel(confirm);
            var id=typeof(IShellItem).GUID;
            var start=Path.GetDirectoryName(Installer.DefaultPath);
            if (Directory.Exists(start) && SHCreateItemFromParsingName(start,IntPtr.Zero,ref id,out var item)==0) {
                try { dialog.SetDefaultFolder(item); } finally { Marshal.ReleaseComObject(item); }
            }
            int result=dialog.Show(owner);
            if (result==unchecked((int)0x800704C7)) return null;
            Marshal.ThrowExceptionForHR(result);
            dialog.GetResult(out var folder);
            try {
                folder.GetDisplayName(0x80058000,out var path);
                var place=new DirectoryInfo(path);
                return place.Name.Equals("V2rayF",StringComparison.OrdinalIgnoreCase) ? place.FullName : Path.Combine(place.FullName,"V2rayF");
            } finally { Marshal.ReleaseComObject(folder); }
        } finally { Marshal.ReleaseComObject(dialog); }
    }
}
