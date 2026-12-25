using ServiceLib.Handler.Builder;
using v2rayN.Desktop.Common;

namespace v2rayN.Desktop.ViewModels;

public record ProxyViaMember(ProfileItem Profile, ProfileItemModel Status)
{
    public bool IsHeader { get; init; }
    public bool IsPinned { get; init; }
    public bool InGroup { get; init; }
    public string? GroupColor { get; init; }
    public int GroupCount { get; init; }
    public string Name => Profile.Remarks;
    public int Delay => Status.Delay;
    public double Indent => InGroup && !IsHeader ? 16 : 0;
    public string CountText => IsHeader ? InlineGroupStrings.GroupCount(GroupCount) : string.Empty;
    public string DisplayName => $"{Profile.Remarks} · {Profile.ConfigType} · {Profile.Address}:{Profile.Port}";
    public string Endpoint => $"{Profile.Address}:{Profile.Port}";
}

public partial class ProxyViaViewModel : MyReactiveObject, ServiceLib.Base.ICloseable
{
    private readonly List<ProxyViaMember> _members;
    private readonly Dictionary<string, ProxyViaMember> _byId;
    private readonly ServerListSource _source;
    private string _suggestedName = string.Empty;

    public event EventHandler? RequestClose;

    [Reactive] public partial ProxyViaMember? Entry { get; set; }
    // What the table highlights. Group headers can be passed over but never become the entry.
    [Reactive] public partial ProxyViaMember? SelectedRow { get; set; }
    [Reactive] public partial ProxyViaMember Exit { get; set; }
    [Reactive] public partial SubItem? SelectedSub { get; set; }
    [Reactive] public partial string Name { get; set; }
    [Reactive] public partial string Filter { get; set; }
    [Reactive] public partial string EntryCaption { get; set; }
    [Reactive] public partial string ExitCaption { get; set; }
    [Reactive] public partial string Preview { get; set; }
    [Reactive] public partial string ValidationText { get; set; }
    [Reactive] public partial bool CanSave { get; set; }
    [Reactive] public partial bool IsSaving { get; set; }

    public BulkObservableCollection<ProxyViaMember> EntryChoices { get; } = [];
    public BulkObservableCollection<SubItem> SubItems { get; } = [];
    public ReactiveCommand<RxVoid, RxVoid> SwapCmd { get; }
    public ReactiveCommand<RxVoid, RxVoid> SaveCmd { get; }
    public ProfileItem? SavedChain { get; private set; }

    /// <param name="source">Rows in main-list order with the main list's groups and pins. When it is
    /// omitted, <paramref name="statuses"/> are taken as already ordered and without groups.</param>
    public ProxyViaViewModel(ProfileItem exit, IEnumerable<ProfileItem> members,
        IEnumerable<ProfileItemModel>? statuses = null, IEnumerable<SubItem>? groups = null,
        string? selectedGroupId = null, ServerListSource? source = null)
    {
        var ordinary = members.Where(TwoHopProxyChain.IsOrdinaryMember).ToList();
        var models = (source?.Models ?? statuses?.ToList() ?? []).ToList();
        var known = models.Select(model => model.IndexId).ToHashSet();
        // A profile without a result row still has to be listed, after the ordered ones.
        models.AddRange(ordinary.Where(item => !known.Contains(item.IndexId))
            .OrderBy(item => item.Remarks, StringComparer.CurrentCultureIgnoreCase)
            .Select(item => new ProfileItemModel { IndexId = item.IndexId }));
        _source = new ServerListSource(models, source?.Groups ?? [], source?.Pins, null, true);
        var statusMap = models.ToDictionary(item => item.IndexId);
        var membership = _source.Groups.SelectMany(group => group.MemberIds.Select(id => (id, group)))
            .GroupBy(entry => entry.id).ToDictionary(entries => entries.Key, entries => entries.First().group);
        _members = ordinary.Select(item => new ProxyViaMember(item, statusMap[item.IndexId])
        {
            InGroup = membership.ContainsKey(item.IndexId),
            GroupColor = membership.GetValueOrDefault(item.IndexId)?.Color,
            IsPinned = _source.Pins.ContainsKey(ListPinItem.ProfileKey(item.IndexId)),
        }).ToList();
        _byId = _members.ToDictionary(member => member.Profile.IndexId);
        Exit = _byId.GetValueOrDefault(exit.IndexId)
            ?? new ProxyViaMember(exit, new ProfileItemModel { IndexId = exit.IndexId });
        Name = string.Empty;
        Filter = string.Empty;
        EntryCaption = string.Empty;
        ExitCaption = string.Empty;
        Preview = string.Empty;
        ValidationText = string.Empty;
        SubItems.Add(new SubItem { Id = string.Empty, Remarks = ResUI.AllGroupServers });
        foreach (var group in (groups ?? []).Where(group => group.Id.IsNotEmpty()).DistinctBy(group => group.Id))
        {
            SubItems.Add(new SubItem { Id = group.Id, Remarks = group.Remarks });
        }
        SelectedSub = SubItems.FirstOrDefault(group => group.Id == selectedGroupId) ?? SubItems[0];
        RefreshEntryChoices();

        SwapCmd = ReactiveCommand.Create(() =>
        {
            if (Entry == null)
            {
                return;
            }
            var formerExit = Exit;
            Exit = Entry;
            // Keep the new entry visible when swapping proxies from different groups.
            if (SelectedSub?.Id.IsNotEmpty() == true && SelectedSub.Id != formerExit.Profile.Subid)
            {
                SelectedSub = SubItems.FirstOrDefault(group => group.Id == formerExit.Profile.Subid) ?? SubItems[0];
            }
            RefreshEntryChoices();
            Entry = EntryChoices.FirstOrDefault(member => !member.IsHeader && member.Profile.IndexId == formerExit.Profile.IndexId);
        }, this.WhenAnyValue(x => x.Entry, x => x.IsSaving, (entry, saving) => entry != null && !saving));

        SaveCmd = ReactiveCommand.CreateFromTask(SaveAsync,
            this.WhenAnyValue(x => x.CanSave, x => x.IsSaving, (valid, saving) => valid && !saving));

        this.WhenAnyValue(x => x.Entry, x => x.Exit)
            .Subscribe(_ => UpdatePair());
        this.WhenAnyValue(x => x.Entry)
            .Subscribe(entry =>
            {
                if (!ReferenceEquals(SelectedRow, entry)) SelectedRow = entry;
            });
        this.WhenAnyValue(x => x.SelectedRow)
            .Subscribe(OnRowSelected);
        this.WhenAnyValue(x => x.Name)
            .Subscribe(_ => UpdateValidation());
        this.WhenAnyValue(x => x.SelectedSub)
            .Subscribe(_ => RefreshEntryChoices());
        this.WhenAnyValue(x => x.Filter)
            .Skip(1)
            .Subscribe(_ => RefreshEntryChoices());
    }

    private void OnRowSelected(ProxyViaMember? row)
    {
        if (row is not { IsHeader: true })
        {
            if (!ReferenceEquals(Entry, row)) Entry = row;
            return;
        }
        // Arrow keys step onto a header: move on to the next proxy in that direction.
        // Anything else (a click) returns to the current entry.
        var from = Entry == null ? -1 : EntryChoices.IndexOf(Entry);
        var at = EntryChoices.IndexOf(row);
        var target = Entry;
        if (from >= 0 && Math.Abs(at - from) == 1)
        {
            var step = at > from ? 1 : -1;
            for (var i = at + step; i >= 0 && i < EntryChoices.Count; i += step)
            {
                if (!EntryChoices[i].IsHeader) { target = EntryChoices[i]; break; }
            }
        }
        SelectedRow = target;
    }

    private void RefreshEntryChoices()
    {
        var selectedId = Entry?.Profile.IndexId;
        var groupId = SelectedSub?.Id;
        var filter = Filter?.Trim() ?? string.Empty;
        var included = _members.Where(member => member.Profile.IndexId != Exit.Profile.IndexId
            && (groupId.IsNullOrEmpty() || member.Profile.Subid == groupId)
            && (filter.Length == 0
                || member.Name.Contains(filter, StringComparison.CurrentCultureIgnoreCase)
                || member.Endpoint.Contains(filter, StringComparison.OrdinalIgnoreCase)))
            .Select(member => member.Profile.IndexId).ToHashSet();
        // The same projection as the main list: saved sort, then groups and pins. Every member is
        // revealed, because a collapsed group in the main list must not hide a proxy here.
        var presentation = _source.Project(model => included.Contains(model.IndexId), revealCollapsed: true);
        var rows = new List<ProxyViaMember>();
        foreach (var row in presentation.Rows)
        {
            if (row is InlineGroupHeader header)
            {
                rows.Add(new ProxyViaMember(new ProfileItem { IndexId = header.IndexId, Remarks = header.Remarks }, header)
                {
                    IsHeader = true,
                    InGroup = true,
                    IsPinned = _source.Pins.ContainsKey(header.IndexId),
                    GroupColor = header.Group.Color,
                    GroupCount = presentation.Details.Count(pair => pair.Value.Id == header.Group.Id),
                });
            }
            else if (_byId.TryGetValue(row.IndexId, out var member))
            {
                rows.Add(member);
            }
        }
        EntryChoices.ReplaceRange(rows);
        Entry = EntryChoices.FirstOrDefault(member => !member.IsHeader && member.Profile.IndexId == selectedId);
        UpdateValidation();
    }
    private void UpdatePair()
    {
        var suggested = Entry == null ? string.Empty : $"{Entry.Profile.Remarks} + {Exit.Profile.Remarks}";
        if (string.IsNullOrWhiteSpace(Name) || Name == _suggestedName)
        {
            Name = suggested;
        }
        _suggestedName = suggested;
        EntryCaption = Entry == null ? string.Empty : $"{ShellStrings.RouteEntry} · {Entry.Profile.ConfigType}";
        ExitCaption = $"{ShellStrings.RouteExit} · {Exit.Profile.ConfigType}";
        Preview = FormatPreview(ShellStrings.ThisDevice, Entry?.Profile.Remarks ?? ShellStrings.ChooseEntry,
            Exit.Profile.Remarks, ShellStrings.Internet);
        UpdateValidation();
    }

    private static string FormatPreview(params string[] labels)
    {
        if (!CultureInfo.CurrentUICulture.TextInfo.IsRightToLeft && !labels.Any(ContainsRtlText))
        {
            return string.Join(" → ", labels);
        }

        // Keep the route physically left-to-right while each server name retains its own text direction.
        // These isolates affect presentation only; the stored chain name and profile IDs stay unchanged.
        return "\u2066" + string.Join(" → ", labels.Select(label => "\u2068" + label + "\u2069")) + "\u2069";
    }

    private static bool ContainsRtlText(string text)
    {
        return text.EnumerateRunes().Any(rune => rune.Value is >= 0x0590 and <= 0x08FF
            or >= 0xFB1D and <= 0xFDFF or >= 0xFE70 and <= 0xFEFF
            or >= 0x10800 and <= 0x10FFF or >= 0x1E800 and <= 0x1EEFF
            or 0x200F or 0x202B or 0x202E or 0x2067);
    }

    private void UpdateValidation()
    {
        var validation = TwoHopProxyChain.Validate(Entry?.Profile, Exit.Profile);
        CanSave = validation.Success && !string.IsNullOrWhiteSpace(Name);
        // The name field lives in the collapsed Advanced section, so say why Save is disabled.
        ValidationText = validation.Success && string.IsNullOrWhiteSpace(Name)
            ? ShellStrings.ChainNameRequired
            : Entry == null && EntryChoices.Count == 0
                ? Filter.IsNotEmpty() && _members.Any(member => member.Profile.IndexId != Exit.Profile.IndexId)
                    ? ShellStrings.NoMatches
                    : _members.Any(member => member.Profile.IndexId != Exit.Profile.IndexId)
                        ? ShellStrings.ChainNoEntriesInGroup : ShellStrings.ChainNeedsTwo
                : DescribeValidation(validation);
    }

    private static string DescribeValidation(TwoHopProxyChainValidation validation)
    {
        var message = validation.Error switch
        {
            TwoHopProxyChainError.None => string.Format(ShellStrings.ChainCore, validation.CoreType),
            TwoHopProxyChainError.MissingMember => ShellStrings.ChooseEntry,
            TwoHopProxyChainError.SameMember => ShellStrings.ChainSameMember,
            TwoHopProxyChainError.UnsupportedMember => ShellStrings.ChainOrdinaryOnly,
            TwoHopProxyChainError.UdpThroughHttp => ShellStrings.ChainUdpThroughHttp,
            _ => ShellStrings.ChainNoCompatibleCore,
        };
        var details = validation.Success ? validation.Warnings : validation.Details;
        return details.Count == 0 ? message : $"{message}{Environment.NewLine}{string.Join(Environment.NewLine, details)}";
    }

    private async Task SaveAsync()
    {
        if (Entry == null || IsSaving)
        {
            return;
        }
        IsSaving = true;
        try
        {
            // Re-read both members: subscriptions or edits may have changed them while this dialog was open.
            var entry = await AppManager.Instance.GetProfileItem(Entry.Profile.IndexId);
            var exit = await AppManager.Instance.GetProfileItem(Exit.Profile.IndexId);
            var validation = TwoHopProxyChain.Validate(entry, exit);
            if (!validation.Success || string.IsNullOrWhiteSpace(Name))
            {
                CanSave = false;
                ValidationText = validation.Error == TwoHopProxyChainError.MissingMember
                    ? ShellStrings.ChainMembersChanged : DescribeValidation(validation);
                return;
            }

            var chain = TwoHopProxyChain.Create(entry!, exit!, Name);
            chain.IndexId = Utils.GetGuid(false);
            var preflight = await CoreConfigContextBuilder.BuildAll(AppManager.Instance.Config, chain);
            if (!preflight.Success)
            {
                ValidationText = string.Join(Environment.NewLine, preflight.CombinedValidatorResult.Errors);
                return;
            }
            var generation = await CoreConfigHandler.GenerateClientConfig(preflight.MainResult.Context, null);
            if (!generation.Success)
            {
                ValidationText = generation.Msg ?? ResUI.FailedGenDefaultConfiguration;
                return;
            }
            if (preflight.PreSocksResult is { } preSocks)
            {
                var preGeneration = await CoreConfigHandler.GenerateClientConfig(preSocks.Context, null);
                if (!preGeneration.Success)
                {
                    ValidationText = preGeneration.Msg ?? ResUI.FailedGenDefaultConfiguration;
                    return;
                }
            }
            if (await ConfigHandler.AddServerCommon(AppManager.Instance.Config, chain) != 0)
            {
                ValidationText = ResUI.OperationFailed;
                return;
            }
            SavedChain = chain;
            RequestClose?.Invoke(this, EventArgs.Empty);
        }
        catch (Exception ex)
        {
            Logging.SaveLog(nameof(ProxyViaViewModel), ex);
            ValidationText = ResUI.OperationFailed;
        }
        finally
        {
            IsSaving = false;
        }
    }
}
