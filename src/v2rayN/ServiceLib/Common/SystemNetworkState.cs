namespace ServiceLib.Common;

/// <summary>Invalidates measurements when the system's network path changes.</summary>
public static class SystemNetworkState
{
    private static long _version;
    private static nint _notification;
    private static readonly RouteCallback Callback = (_, _, _) => NotifyChanged();
    public static long Version => Volatile.Read(ref _version);
    public static event Action? Changed;

    static SystemNetworkState()
    {
        NetworkChange.NetworkAddressChanged += (_, _) => NotifyChanged();
        NetworkChange.NetworkAvailabilityChanged += (_, _) => NotifyChanged();
        if (!OperatingSystem.IsWindows()) return;
        try
        {
            var error = NotifyRouteChange2(0, Callback, 0, false, out _notification);
            if (error != 0) Logging.SaveLog(nameof(SystemNetworkState), new Win32Exception((int)error));
            AppDomain.CurrentDomain.ProcessExit += (_, _) =>
            {
                if (_notification != 0) CancelMibChangeNotify2(_notification);
            };
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(SystemNetworkState), ex);
        }
    }

    internal static void NotifyChanged()
    {
        Interlocked.Increment(ref _version);
        if (Changed is { } changed)
        {
            foreach (Action handler in changed.GetInvocationList())
            {
                try { handler(); }
                catch (Exception ex) { Logging.SaveLog(nameof(SystemNetworkState), ex); }
            }
        }
        try { AppEvents.NetworkRouteChanged.Publish(Version); }
        catch (Exception ex) { Logging.SaveLog(nameof(SystemNetworkState), ex); }
    }

    private delegate void RouteCallback(nint context, nint row, int notificationType);
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint NotifyRouteChange2(ushort family, RouteCallback callback, nint context,
        [MarshalAs(UnmanagedType.U1)] bool initialNotification, out nint handle);
    [DllImport("iphlpapi.dll", ExactSpelling = true)]
    private static extern uint CancelMibChangeNotify2(nint handle);
}
