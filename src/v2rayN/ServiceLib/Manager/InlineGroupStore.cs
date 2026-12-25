namespace ServiceLib.Manager;

/// <summary>
/// Stores local list groups. Missing member IDs are deliberately retained so a subscription
/// refresh cannot silently attach a different server or erase the user's grouping choice.
/// </summary>
public sealed class InlineGroupStore
{
    private static readonly Lazy<InlineGroupStore> _instance = new(() => new());
    private readonly SemaphoreSlim _gate = new(1, 1);
    private readonly Lazy<bool> _tables = new(() =>
    {
        SQLiteHelper.Instance.CreateTable<InlineGroupItem>();
        SQLiteHelper.Instance.CreateTable<InlineGroupMemberItem>();
        SQLiteHelper.Instance.CreateTable<ListPinItem>();
        return true;
    });

    public static InlineGroupStore Instance => _instance.Value;

    public event Action? Changed;
    public event Action<IReadOnlyDictionary<string, string>>? ProfilesRemapped;

    /// <summary>Raised synchronously before existing profile IDs are removed or replaced.</summary>
    public event Action<IReadOnlyCollection<string>>? ProfilesChanging;

    public void Initialize() => _ = _tables.Value;

    public async Task<Dictionary<string, long>> LoadPinsAsync()
    {
        Initialize();
        var pins = await SQLiteHelper.Instance.TableAsync<ListPinItem>().ToListAsync().ConfigureAwait(false);
        return pins.ToDictionary(pin => pin.Target, pin => pin.PinOrder);
    }

    public Task SetPinnedAsync(string id, bool isGroup, bool pinned)
    {
        Initialize();
        var target = isGroup ? ListPinItem.GroupKey(id) : ListPinItem.ProfileKey(id);
        return SQLiteHelper.Instance.RunInTransactionAsync(connection =>
        {
            var existing = connection.Table<ListPinItem>().FirstOrDefault(pin => pin.Target == target);
            if (!pinned)
            {
                if (existing != null) connection.Delete(existing);
                return;
            }
            if (existing != null) return;
            if (isGroup ? connection.Find<InlineGroupItem>(id) != null : connection.Find<ProfileItem>(id) != null)
                connection.Insert(new ListPinItem { Target = target });
        });
    }

    public async Task<List<InlineGroup>> LoadAsync()
    {
        Initialize();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            var groups = await SQLiteHelper.Instance.TableAsync<InlineGroupItem>()
                .OrderBy(item => item.Sort).ThenBy(item => item.Id).ToListAsync().ConfigureAwait(false);
            var members = await SQLiteHelper.Instance.TableAsync<InlineGroupMemberItem>().ToListAsync().ConfigureAwait(false);
            return groups.Select(group => new InlineGroup
            {
                Id = group.Id,
                Name = group.Name,
                Color = group.Color,
                IsCollapsed = group.IsCollapsed,
                MemberIds = members.Where(member => member.GroupId == group.Id).Select(member => member.IndexId).ToList()
            }).ToList();
        }
        finally
        {
            _gate.Release();
        }
    }

    public async Task<InlineGroup> CreateAsync(IEnumerable<string> memberIds)
    {
        var ids = NormalizeIds(memberIds);
        var group = new InlineGroup { Id = Guid.NewGuid().ToString("N") };
        Initialize();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await SQLiteHelper.Instance.RunInTransactionAsync(connection =>
            {
                var sort = connection.Table<InlineGroupItem>().OrderByDescending(item => item.Sort).FirstOrDefault()?.Sort ?? 0;
                connection.Insert(new InlineGroupItem { Id = group.Id, Sort = sort + 1 });
                var existingIds = ids.Where(id => connection.Find<ProfileItem>(id) != null).ToList();
                NotifyProfilesChanging(existingIds);
                foreach (var id in existingIds)
                {
                    connection.InsertOrReplace(new InlineGroupMemberItem { IndexId = id, GroupId = group.Id });
                    group.MemberIds.Add(id);
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            NotifyChanged();
        }
        return group;
    }

    /// <summary>Updates only metadata; callers cannot overwrite membership with an old UI snapshot.</summary>
    public async Task<bool> UpdateAsync(InlineGroup group)
    {
        ArgumentNullException.ThrowIfNull(group);
        Initialize();
        var changed = false;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await SQLiteHelper.Instance.RunInTransactionAsync(connection =>
            {
                var stored = connection.Find<InlineGroupItem>(group.Id);
                if (stored == null) return;
                stored.Name = group.Name?.Trim() ?? string.Empty;
                stored.Color = NormalizeColor(group.Color);
                stored.IsCollapsed = group.IsCollapsed;
                changed = connection.Update(stored) > 0;
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
        if (changed) NotifyChanged();
        return changed;
    }

    /// <summary>Moves profiles into one group, or removes membership when groupId is null.</summary>
    public async Task<bool> MoveMembersAsync(string? groupId, IEnumerable<string> memberIds)
    {
        var ids = NormalizeIds(memberIds);
        Initialize();
        var changed = false;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await SQLiteHelper.Instance.RunInTransactionAsync(connection =>
            {
                if (groupId != null && connection.Find<InlineGroupItem>(groupId) == null) return;
                foreach (var id in ids)
                {
                    var previous = connection.Find<InlineGroupMemberItem>(id);
                    if (previous != null && previous.GroupId != groupId) NotifyProfilesChanging([id]);
                    if (groupId == null)
                    {
                        if (previous != null) changed |= connection.Delete(previous) > 0;
                    }
                    else if (previous?.GroupId != groupId && connection.Find<ProfileItem>(id) != null)
                    {
                        changed |= connection.InsertOrReplace(new InlineGroupMemberItem { IndexId = id, GroupId = groupId }) > 0;
                    }
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            NotifyChanged();
        }
        return changed;
    }

    public async Task<bool> DissolveAsync(string groupId)
    {
        Initialize();
        var changed = false;
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await SQLiteHelper.Instance.RunInTransactionAsync(connection =>
            {
                var group = connection.Find<InlineGroupItem>(groupId);
                if (group == null) return;
                NotifyProfilesChanging(connection.Table<InlineGroupMemberItem>()
                    .Where(member => member.GroupId == groupId).ToList().Select(member => member.IndexId));
                connection.Execute("DELETE FROM InlineGroupMemberItem WHERE GroupId = ?", groupId);
                connection.Execute("DELETE FROM ListPinItem WHERE Target = ?", ListPinItem.GroupKey(groupId));
                changed = connection.Delete(group) > 0;
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
            NotifyChanged();
        }
        return changed;
    }

    /// <summary>Applies only proven one-to-one connection-identity replacements.</summary>
    internal async Task RemapMembersAsync(IReadOnlyDictionary<string, string> replacements)
    {
        Initialize();
        var unique = replacements.Where(pair => pair.Key != pair.Value)
            .GroupBy(pair => pair.Value, StringComparer.Ordinal)
            .Where(group => group.Count() == 1).Select(group => group.Single()).ToList();
        await _gate.WaitAsync().ConfigureAwait(false);
        try
        {
            await SQLiteHelper.Instance.RunInTransactionAsync(connection =>
            {
                foreach (var pair in unique)
                {
                    if (connection.Find<ProfileItem>(pair.Value) == null) continue;
                    connection.Execute("UPDATE OR IGNORE ListPinItem SET Target = ? WHERE Target = ?",
                        ListPinItem.ProfileKey(pair.Value), ListPinItem.ProfileKey(pair.Key));
                    var member = connection.Find<InlineGroupMemberItem>(pair.Key);
                    if (member == null || connection.Find<InlineGroupMemberItem>(pair.Value) != null) continue;
                    connection.Delete(member);
                    member.IndexId = pair.Value;
                    connection.Insert(member);
                }
            }).ConfigureAwait(false);
        }
        finally
        {
            _gate.Release();
        }
        if (unique.Count > 0 && ProfilesRemapped is { } remap)
        {
            var map = unique.ToDictionary(p => p.Key, p => p.Value);
            foreach (Action<IReadOnlyDictionary<string, string>> subscriber in remap.GetInvocationList())
            {
                try { subscriber(map); }
                catch (Exception ex) { Logging.SaveLog(nameof(ProfilesRemapped), ex); }
            }
        }
    }

    internal void NotifyProfilesChanging(IEnumerable<string> profileIds)
    {
        var ids = NormalizeIds(profileIds);
        var subscribers = ProfilesChanging;
        if (ids.Count == 0 || subscribers == null) return;
        // Failure to invalidate an active session must prevent destructive profile mutation.
        subscribers(ids);
    }

    internal void NotifyChanged()
    {
        var subscribers = Changed;
        if (subscribers == null) return;
        foreach (Action subscriber in subscribers.GetInvocationList())
        {
            try { subscriber(); }
            catch (Exception exception) { Logging.SaveLog(nameof(InlineGroupStore), exception); }
        }
    }

    private static List<string> NormalizeIds(IEnumerable<string> ids) => ids
        .Where(id => !string.IsNullOrWhiteSpace(id)).Distinct(StringComparer.Ordinal).ToList();

    private static string? NormalizeColor(string? color)
    {
        if (string.IsNullOrWhiteSpace(color)) return null;
        var value = color.Trim();
        return Regex.IsMatch(value, "^#[0-9a-fA-F]{6}$", RegexOptions.CultureInvariant) ? value.ToUpperInvariant() : null;
    }
}
