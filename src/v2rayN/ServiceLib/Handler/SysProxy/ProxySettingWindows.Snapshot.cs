namespace ServiceLib.Handler.SysProxy;

public static partial class ProxySettingWindows
{
    // Keep disabled values as well as enabled flags. A user can have a saved
    // manual address and an active automatic script on the same connection.
    internal static WindowsProxySettings? ReadConnection(string name)
        => Transfer(name, null, true) ?? Transfer(name, null, false);

    internal static bool WriteConnection(string name, WindowsProxySettings settings)
        => Transfer(name, settings, false) != null;

    private static WindowsProxySettings? Transfer(string name, WindowsProxySettings? value, bool ui)
    {
        var options = new InternetConnectionOption[4];
        options[0].m_Option = ui ? PerConnOption.INTERNET_PER_CONN_FLAGS_UI : PerConnOption.INTERNET_PER_CONN_FLAGS;
        options[1].m_Option = PerConnOption.INTERNET_PER_CONN_PROXY_SERVER;
        options[2].m_Option = PerConnOption.INTERNET_PER_CONN_PROXY_BYPASS;
        options[3].m_Option = PerConnOption.INTERNET_PER_CONN_AUTOCONFIG_URL;
        var pin = GCHandle.Alloc(options, GCHandleType.Pinned);
        var list = new InternetPerConnOptionList();
        try
        {
            list.dwSize = Marshal.SizeOf<InternetPerConnOptionList>();
            list.szConnection = name.Length == 0 ? 0 : Marshal.StringToHGlobalUni(name);
            list.dwOptionCount = options.Length;
            list.options = pin.AddrOfPinnedObject();
            var size = list.dwSize;
            const InternetOption option = InternetOption.INTERNET_OPTION_PER_CONNECTION_OPTION;
            if (value == null)
            {
                if (!InternetQueryOptionW(0, option, ref list, ref size)) return null;
                string Text(int index) => Marshal.PtrToStringUni(options[index].m_Value.m_StringPtr) ?? "";
                return new(options[0].m_Value.m_Int, Text(1), Text(2), Text(3));
            }

            options[0].m_Value.m_Int = value.Flags;
            options[1].m_Value.m_StringPtr = Marshal.StringToHGlobalUni(value.Server);
            options[2].m_Value.m_StringPtr = Marshal.StringToHGlobalUni(value.Bypass);
            options[3].m_Value.m_StringPtr = Marshal.StringToHGlobalUni(value.Script);
            if (!InternetSetOptionW(0, option, ref list, size)) return null;
            NativeMethods.InternetSetOption(0, InternetOption.INTERNET_OPTION_SETTINGS_CHANGED, 0, 0);
            NativeMethods.InternetSetOption(0, InternetOption.INTERNET_OPTION_REFRESH, 0, 0);
            return value;
        }
        finally
        {
            pin.Free();
            Marshal.FreeHGlobal(list.szConnection);
            for (int i = 1; i < options.Length; i++)
            {
                var pointer = options[i].m_Value.m_StringPtr;
                if (pointer == 0) continue;
                if (value == null) NativeMethods.GlobalFree(pointer);
                else Marshal.FreeHGlobal(pointer);
            }
        }
    }

    [DllImport("wininet.dll", ExactSpelling = true)]
    private static extern bool InternetQueryOptionW(nint handle, InternetOption option, ref InternetPerConnOptionList list, ref int length);

    [DllImport("wininet.dll", ExactSpelling = true)]
    private static extern bool InternetSetOptionW(nint handle, InternetOption option, ref InternetPerConnOptionList list, int length);
}
