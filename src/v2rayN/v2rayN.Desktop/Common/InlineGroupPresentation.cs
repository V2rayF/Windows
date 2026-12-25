using System.ComponentModel;

namespace v2rayN.Desktop.Common;

/// <summary>Projects sorted real profiles into inline blocks with independent group headers.</summary>
public sealed class InlineGroupPresentation
{
    public List<ProfileItemModel> Rows { get; } = [];
    public Dictionary<string, InlineGroup> Details { get; } = [];

    public static IEnumerable<ProfileItemModel> Sort(IEnumerable<ProfileItemModel> profiles, string? column, bool ascending)
    {
        // Other columns already carry the shared sort order, including raw-byte traffic
        // sorting. Only measurements need to be reapplied after a background test round.
        if (column == "DelayVal")
        {
            var measured = profiles.OrderBy(profile => profile.Delay <= 0);
            return ascending ? measured.ThenBy(profile => profile.Delay > 0 ? profile.Delay : 0)
                : measured.ThenByDescending(profile => profile.Delay > 0 ? profile.Delay : 0);
        }
        if (column == "SpeedVal")
        {
            static decimal Speed(ProfileItemModel profile) =>
                decimal.TryParse(profile.SpeedVal, NumberStyles.Float, CultureInfo.CurrentCulture, out var value)
                || decimal.TryParse(profile.SpeedVal, NumberStyles.Float, CultureInfo.InvariantCulture, out value) ? value : 0;
            var measured = profiles.Select(profile => (Profile: profile, Speed: Speed(profile)))
                .OrderBy(entry => entry.Speed <= 0);
            return (ascending ? measured.ThenBy(entry => entry.Speed > 0 ? entry.Speed : 0)
                : measured.ThenByDescending(entry => entry.Speed > 0 ? entry.Speed : 0)).Select(entry => entry.Profile);
        }
        return profiles;
    }

    internal static IEnumerable<IGrouping<string, ProfileItemModel>> Countries(IEnumerable<ProfileItemModel> models) =>
        models.GroupBy(p => QuickSwitchCountry.Detect(p.IpInfo, p.Remarks));

    internal static IEnumerable<IGrouping<string, ProfileItemModel>> OrderCountries(
        IEnumerable<IGrouping<string, ProfileItemModel>> countries, bool descending)
    {
        var knownFirst = countries.OrderBy(g => g.Key == QuickSwitchCountry.Unknown);
        return descending
            ? knownFirst.ThenByDescending(g => QuickSwitchCountry.Name(g.Key), StringComparer.OrdinalIgnoreCase)
            : knownFirst.ThenBy(g => QuickSwitchCountry.Name(g.Key), StringComparer.OrdinalIgnoreCase);
    }

    public static InlineGroupPresentation ByCountry(ServerListSource source, IReadOnlySet<string> collapsed) =>
        ByCountry(source, collapsed, OrderCountries(Countries(source.Models), descending: false));

    internal static InlineGroupPresentation ByCountry(ServerListSource source, IReadOnlySet<string> collapsed,
        IEnumerable<IGrouping<string, ProfileItemModel>> countries)
    {
        var result = new InlineGroupPresentation();
        foreach (var country in countries)
        {
            // Stable ordering keeps the selected column sort within each country.
            var members = country.OrderBy(p => source.Pins.GetValueOrDefault(ListPinItem.ProfileKey(p.IndexId), long.MaxValue)).ToList();
            var header = new CountryHeader(country.Key, members.Select(p => p.IndexId).ToArray(), collapsed.Contains(country.Key));
            result.Rows.Add(header);
            if (!header.IsCollapsed) result.Rows.AddRange(members);
        }
        return result;
    }

    public static InlineGroupPresentation Build(IEnumerable<ProfileItemModel> profiles,
        IReadOnlyList<InlineGroup> groups, bool revealMatches,
        IReadOnlyDictionary<string, long>? pins = null)
    {
        var result = new InlineGroupPresentation();
        var membership = groups.SelectMany(group => group.MemberIds.Select(id => (id, group)))
            .GroupBy(entry => entry.id).ToDictionary(entries => entries.Key, entries => entries.First().group);
        long Rank(string key) => pins?.GetValueOrDefault(key, long.MaxValue) ?? long.MaxValue;
        var blocks = profiles.Select((profile, index) => (profile, index))
            .GroupBy(entry => membership.TryGetValue(entry.profile.IndexId, out var group)
                ? ListPinItem.GroupKey(group.Id) : ListPinItem.ProfileKey(entry.profile.IndexId))
            .Select(block => (block.Key, Members: block.OrderBy(entry => Rank(ListPinItem.ProfileKey(entry.profile.IndexId))).ToList()))
            .OrderBy(block => Rank(block.Key)).ThenBy(block => block.Members[0].index);
        foreach (var block in blocks)
        {
            var first = block.Members[0].profile;
            if (!membership.TryGetValue(first.IndexId, out var group))
            {
                result.Rows.Add(first);
                continue;
            }
            var header = new InlineGroupHeader(group, first, group.IsCollapsed && !revealMatches);
            result.Rows.Add(header);
            if (header.IsCollapsed) continue;
            foreach (var (member, _) in block.Members)
            {
                result.Rows.Add(member);
                result.Details[member.IndexId] = group;
            }
        }
        return result;
    }
}

// Presentation rows must never become selected profiles, route members or saved proxies.
public abstract class ServerSectionHeader(IReadOnlyList<string> memberIds, bool collapsed) : ProfileItemModel
{
    public IReadOnlyList<string> MemberIds { get; } = memberIds;
    public bool IsCollapsed { get; } = collapsed;
}

public sealed class CountryHeader : ServerSectionHeader
{
    public string Code { get; }

    public CountryHeader(string code, IReadOnlyList<string> memberIds, bool collapsed) : base(memberIds, collapsed)
    {
        Code = code;
        IndexId = "country:" + code;
        Remarks = QuickSwitchCountry.DisplayName(code);
    }
}

public sealed class InlineGroupHeader : ServerSectionHeader
{
    public InlineGroup Group { get; }

    public InlineGroupHeader(InlineGroup group, ProfileItemModel first, bool collapsed) : base(group.MemberIds, collapsed)
    {
        Group = group;
        IndexId = ListPinItem.GroupKey(group.Id);
        Remarks = string.IsNullOrWhiteSpace(group.Name) ? first.Remarks : group.Name;
        if (collapsed) FollowRepresentative(first);
    }

    /// <summary>
    /// A collapsed group row shows the test results of its representative (the first member),
    /// and keeps following them while tests run. The subscription only holds the header weakly,
    /// so rows dropped by a rebuild are collected and the handler removes itself.
    /// </summary>
    private void FollowRepresentative(ProfileItemModel first)
    {
        CopyResults(first);
        var weak = new WeakReference<InlineGroupHeader>(this);
        PropertyChangedEventHandler? handler = null;
        handler = (_, e) =>
        {
            if (!weak.TryGetTarget(out var header))
            {
                first.PropertyChanged -= handler;
                return;
            }
            if (e.PropertyName is nameof(Delay) or nameof(DelayVal) or nameof(SpeedVal) or nameof(IpInfo) or null)
                header.CopyResults(first);
        };
        first.PropertyChanged += handler;
    }

    private void CopyResults(ProfileItemModel source)
    {
        Delay = source.Delay;
        DelayVal = source.DelayVal;
        Speed = source.Speed;
        SpeedVal = source.SpeedVal;
        IpInfo = source.IpInfo;
    }
}
