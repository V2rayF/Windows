namespace ServiceLib.Common;

/// <summary>
/// A process-scoped WFP session. Install both address families atomically before
/// removing a working route. Never change a user's firewall profiles or rules.
/// </summary>
#if !NETWORK_SERVICE
[SupportedOSPlatform("windows")]
#endif
internal sealed class WindowsSwitchBlock : IDisposable
{
    private const string Name = "V2rayF connection switch";
    private const uint DynamicSession = 1, RpcAuthWinnt = 10;
    private const uint Block = 0x1001, UInt32Type = 3, MatchFlagsNoneSet = 8;
    private const uint Loopback = 1, Reauthorize = 4;
    private static readonly Guid Flags = new("632ce23b-5167-435c-86d7-e903684aa80c");
    private static readonly Guid PacketV4 = new("1e5c9fae-8a84-4135-a331-950b54229ecd");
    private static readonly Guid PacketV6 = new("a3b3ab6b-3564-488c-9117-f34e82142763");
    private static readonly Guid ConnectV4 = new("c38d57d1-05a7-4c33-904f-7fbceee60e82");
    private static readonly Guid ConnectV6 = new("4a72393b-319f-44bc-84c3-ba54dcb3b6b4");
    private nint _engine;

    public WindowsSwitchBlock()
    {
        var session = new Session { Name = Name, Flags = DynamicSession, TransactionTimeout = 3000 };
        Check(FwpmEngineOpen0(null, RpcAuthWinnt, 0, ref session, out _engine));
        try
        {
            Check(FwpmTransactionBegin0(_engine, 0));
            AddFilters(_engine);
            Check(FwpmTransactionCommit0(_engine));
        }
        catch
        {
            // Closing a dynamic session aborts any unfinished transaction.
            Dispose();
            throw;
        }
    }

    internal static void AddFilters(nint engine)
    {
        var subLayer = new SubLayer { Key = Guid.NewGuid(), Name = Name, Weight = ushort.MaxValue };
        Check(FwpmSubLayerAdd0(engine, ref subLayer, 0));
        // Block packets on existing sockets too. Deny new connects at ALE so a
        // SYN initiated in the gap cannot simply retransmit after the switch.
        // Leave reauthorization of established connections to the packet filters.
        AddBlock(engine, subLayer.Key, PacketV4, Loopback);
        AddBlock(engine, subLayer.Key, PacketV6, Loopback);
        AddBlock(engine, subLayer.Key, ConnectV4, Loopback | Reauthorize);
        AddBlock(engine, subLayer.Key, ConnectV6, Loopback | Reauthorize);
    }

    private static void AddBlock(nint engine, Guid subLayer, Guid layer, uint except)
    {
        var condition = new Condition
        {
            Field = Flags, Match = MatchFlagsNoneSet, Value = new() { Type = UInt32Type, Data = except }
        };
        var memory = Marshal.AllocHGlobal(Marshal.SizeOf<Condition>());
        try
        {
            Marshal.StructureToPtr(condition, memory, false);
            var filter = new Filter
            {
                Name = Name, Layer = layer, SubLayer = subLayer,
                ConditionCount = 1, Conditions = memory, Action = Block
            };
            Check(FwpmFilterAdd0(engine, ref filter, 0, out _));
        }
        finally { Marshal.FreeHGlobal(memory); }
    }

    public void Dispose()
    {
        if (_engine == 0) return;
        Check(FwpmEngineClose0(_engine));
        _engine = 0;
    }

    private static void Check(uint error,
#if !NETWORK_SERVICE
        [System.Runtime.CompilerServices.CallerArgumentExpression(nameof(error))]
#endif
        string? call = null)
    {
        if (error != 0) throw new Win32Exception(unchecked((int)error), $"{call?.Split('(')[0]} (0x{error:X8})");
    }

    // fwpmtypes.h / fwptypes.h. Pointer members in the value unions are pointer-sized.
    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Session
    {
        public Guid Key;
        public string Name;
        public nint Description;
        public uint Flags, TransactionTimeout, ProcessId;
        public nint Sid, User;
        public int KernelMode;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Blob { public uint Size; public nint Data; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct SubLayer
    {
        public Guid Key;
        public string Name;
        public nint Description;
        public uint Flags;
        public nint Provider;
        public Blob ProviderData;
        public ushort Weight;
    }

    [StructLayout(LayoutKind.Sequential)]
    private struct Value { public uint Type; public nuint Data; }

    [StructLayout(LayoutKind.Sequential)]
    private struct Condition { public Guid Field; public uint Match; public Value Value; }

    [StructLayout(LayoutKind.Sequential, CharSet = CharSet.Unicode)]
    private struct Filter
    {
        public Guid Key;
        public string Name;
        public nint Description;
        public uint Flags;
        public nint Provider;
        public Blob ProviderData;
        public Guid Layer, SubLayer;
        public Value Weight;
        public uint ConditionCount;
        public nint Conditions;
        public uint Action;
        public Guid ActionKey;
        public ulong ContextLow, ContextHigh;
        public nint Reserved;
        public ulong Id;
        public Value EffectiveWeight;
    }

    [DllImport("fwpuclnt.dll", ExactSpelling = true, CharSet = CharSet.Unicode)]
    private static extern uint FwpmEngineOpen0(string? server, uint auth, nint identity, ref Session session, out nint engine);
    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmTransactionBegin0(nint engine, uint flags);
    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmSubLayerAdd0(nint engine, ref SubLayer subLayer, nint security);
    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmFilterAdd0(nint engine, ref Filter filter, nint security, out ulong id);
    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmTransactionCommit0(nint engine);
    [DllImport("fwpuclnt.dll", ExactSpelling = true)]
    private static extern uint FwpmEngineClose0(nint engine);
}
