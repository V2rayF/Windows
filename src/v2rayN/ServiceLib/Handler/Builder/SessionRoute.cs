namespace ServiceLib.Handler.Builder;

/// <summary>A runtime identity and ordered references only. Never stored as a server.</summary>
public sealed record SessionRoute(string RuntimeId, IReadOnlyList<string> Ids)
{
    public string ExitId => Ids[^1];

    /// <summary>Map each original hop once, preserving order. A collision rejects the entire route.</summary>
    public static string[]? RemapIds(IReadOnlyList<string> ids, IReadOnlyDictionary<string, string> replacements)
    {
        var mapped = new string[ids.Count];
        var seen = new HashSet<string>(ids.Count, StringComparer.Ordinal);
        for (var i = 0; i < ids.Count; i++)
        {
            var id = ids[i];
            var next = replacements.GetValueOrDefault(id, id);
            if (!seen.Add(next)) return null;
            mapped[i] = next;
        }
        return mapped;
    }

    private static string Text(string en, string fa) =>
        System.Globalization.CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? fa : en;

    public static async Task<ProfileItem> ResolveAsync(IReadOnlyList<string> ids, string runtimeId)
    {
        var members = await AppManager.Instance.GetProfileItemsOrderedByIndexIds(ids);
        return Build(ids, members, runtimeId);
    }

    public static ProfileItem Build(IReadOnlyList<string> ids, IReadOnlyList<ProfileItem> members, string runtimeId)
    {
        if (ids.Count == 0 || ids.Any(string.IsNullOrWhiteSpace) || ids.Distinct().Count() != ids.Count)
            throw new InvalidOperationException(Text("Choose a different proxy for each hop.", "برای هر مرحله یک پروکسی متفاوت انتخاب کنید."));
        if (!ids.SequenceEqual(members.Select(p => p.IndexId)))
            throw new InvalidOperationException(Text("A proxy is missing. Replace it or remove it from the route.", "یکی از پروکسی‌ها موجود نیست. آن را جایگزین یا از مسیر حذف کنید."));
        if (members.Count == 1) return members[0];
        if (!members.All(TwoHopProxyChain.IsOrdinaryMember))
            throw new InvalidOperationException(Text("Choose individual proxies for this route.", "برای این مسیر پروکسی‌های تکی انتخاب کنید."));
        for (var i = 1; i < members.Count; ++i)
            if (members[i-1].ConfigType == EConfigType.HTTP && TwoHopProxyChain.RequiresUdpDial(members[i]))
                throw new InvalidOperationException(Text("This hop needs UDP through HTTP.", "این مرحله به عبور UDP از HTTP نیاز دارد.") + " " + members[i].Remarks);

        var compatible = new[] { ECoreType.Xray, ECoreType.sing_box }
            .Where(core => members.All(m => NodeValidator.Validate(m, core).Success)).ToList();
        if (compatible.Count == 0)
            throw new InvalidOperationException(Text("No common core supports every hop.", "هیچ هسته‌ای از همهٔ مراحل این مسیر پشتیبانی نمی‌کند."));
        var node = new ProfileItem
        {
            IndexId = runtimeId, Remarks = string.Join(" → ", members.Select(p => p.Remarks)),
            Subid = string.Empty, IsSub = false, ConfigType = EConfigType.ProxyChain, CoreType = compatible[0]
        };
        node.SetProtocolExtra(new ProtocolExtraItem
        {
            GroupType = nameof(EConfigType.ProxyChain), ChildItems = string.Join(",", ids)
        });
        return node;
    }
}
