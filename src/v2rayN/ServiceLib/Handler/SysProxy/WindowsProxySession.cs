namespace ServiceLib.Handler.SysProxy;

public enum WindowsProxyState { Unknown, Off, Other, Proxy, Pac, AutoDetect }

internal sealed record WindowsProxySettings(int Flags, string Server, string Bypass, string Script)
{
    internal const int Direct = 1, Manual = 2, Automatic = 4, Detect = 8;

    public WindowsProxyState Classify(string expected, string pacPrefix)
    {
        var active = Flags & (Manual | Automatic | Detect);
        if (active == 0) return WindowsProxyState.Off;
        if (active == Detect) return WindowsProxyState.AutoDetect;
        if (active == Manual && expected.Length > 0 && Server.Equals(expected, StringComparison.OrdinalIgnoreCase))
            return WindowsProxyState.Proxy;
        if (active == Automatic && pacPrefix.Length > 0 && Script.StartsWith(pacPrefix, StringComparison.OrdinalIgnoreCase))
            return WindowsProxyState.Pac;
        return WindowsProxyState.Other;
    }
}

// Only the Windows desktop opts in. Keep independent LAN and dial-up snapshots
// in memory. An explicit selection may take over another proxy. A reload may not.
internal sealed class WindowsProxySession(
    Func<string, WindowsProxySettings?> read,
    Func<string, WindowsProxySettings, bool> write,
    Func<IEnumerable<string>> connections)
{
    private sealed record Entry(WindowsProxySettings Before, WindowsProxySettings Applied);
    private readonly Dictionary<string, Entry> _owned = new(StringComparer.OrdinalIgnoreCase);
    private readonly object _gate = new();
    private bool _yielded;

    public bool Yielded { get { lock (_gate) return _yielded; } }

    private WindowsProxySettings? Current(string name)
    {
        var current = read(name);
        if (current != null && _owned.TryGetValue(name, out var entry) && current != entry.Applied)
        {
            _owned.Remove(name);
            if (name.Length == 0) _yielded = true;
        }
        return current;
    }

    public WindowsProxyState Inspect(string server, string pacPrefix)
    {
        lock (_gate)
        {
            var current = Current("");
            return current?.Classify(server, pacPrefix) ?? WindowsProxyState.Unknown;
        }
    }

    public bool Apply(WindowsProxySettings target, string server, string pacPrefix, bool requested)
    {
        lock (_gate)
        {
            var original = Current("");
            if (original == null) return false;
            if (!requested && (_yielded || (!_owned.ContainsKey("") &&
                original.Classify(server, pacPrefix) == WindowsProxyState.Other)))
            {
                _yielded = true;
                return Release(server, pacPrefix, false);
            }
            var names = connections().Prepend("").Distinct(StringComparer.OrdinalIgnoreCase).ToArray();
            var pending = new List<(string Name, WindowsProxySettings Old)>();
            foreach (var name in names)
            {
                var previous = name.Length == 0 ? original : Current(name);
                if (previous == null) return false;
                if (!requested && !_owned.ContainsKey(name) && name.Length > 0 &&
                    previous.Classify(server, pacPrefix) is WindowsProxyState.Other or WindowsProxyState.AutoDetect) continue;
                if (previous != target || !_owned.ContainsKey(name)) pending.Add((name, previous));
            }
            var changed = new Stack<(string Name, WindowsProxySettings Old, Entry? Prior)>();
            try
            {
                foreach (var (name, previous) in pending)
                {
                    if (Current(name) != previous) return false;
                    var before = _owned.TryGetValue(name, out var entry) ? entry.Before
                        : previous.Classify(server, pacPrefix) is WindowsProxyState.Proxy or WindowsProxyState.Pac
                            ? previous with { Flags = WindowsProxySettings.Direct } : previous;
                    if (previous != target && !write(name, target)) return false;
                    changed.Push((name, previous, entry));
                    _owned[name] = new(before, target);
                    if (read(name) != target) return false;
                }
                changed.Clear();
                if (requested) _yielded = false;
                return true;
            }
            finally
            {
                // If a later RAS write failed, undo only this attempt's matching writes.
                while (changed.TryPop(out var item))
                {
                    if (Current(item.Name) != target) continue;
                    if (item.Old != target && !write(item.Name, item.Old)) continue;
                    if (item.Prior != null) _owned[item.Name] = item.Prior;
                    else _owned.Remove(item.Name);
                }
            }
        }
    }

    public bool Release(string server, string pacPrefix, bool explicitOff)
    {
        lock (_gate)
        {
            var ok = true;
            var names = _owned.Keys.ToList();
            if (explicitOff && !_owned.ContainsKey("")) names.Add("");
            foreach (var name in names)
            {
                var current = Current(name);
                if (current == null) { ok = false; continue; }
                WindowsProxySettings restore;
                if (_owned.TryGetValue(name, out var entry)) restore = entry.Before;
                else if (explicitOff && current.Classify(server, pacPrefix) is (WindowsProxyState.Proxy or WindowsProxyState.Pac))
                    restore = current with { Flags = WindowsProxySettings.Direct };
                else continue;
                if (!write(name, restore) || read(name) != restore) { ok = false; continue; }
                _owned.Remove(name);
            }
            return ok;
        }
    }
}
