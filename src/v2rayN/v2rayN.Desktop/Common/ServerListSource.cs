using ServiceLib.Services;

namespace v2rayN.Desktop.Common;

/// <summary>
/// The one place that turns server rows into what the main list shows: the saved sort,
/// the optional measurement sort, local groups and pins. The main list and the Connect via
/// picker both call <see cref="Project"/>, so they cannot drift apart.
/// </summary>
public sealed class ServerListSource
{
    public IReadOnlyList<ProfileItemModel> Models { get; }
    public IReadOnlyList<InlineGroup> Groups { get; }
    public IReadOnlyDictionary<string, long> Pins { get; }

    public ServerListSource(IEnumerable<ProfileItemModel> models, IReadOnlyList<InlineGroup> groups,
        IReadOnlyDictionary<string, long>? pins, string? sortColumn, bool sortAscending)
    {
        Models = InlineGroupPresentation.Sort(models, sortColumn, sortAscending).ToList();
        Groups = groups;
        Pins = pins ?? new Dictionary<string, long>();
    }

    /// <summary>Loads every server the way the main list does when its group is "All".</summary>
    public static async Task<ServerListSource> LoadAsync(Config config, string? sortColumn, bool sortAscending,
        string subId = "", string filter = "")
    {
        var models = await ProfileModelSource.LoadAsync(config, subId, filter);
        var groups = await InlineGroupStore.Instance.LoadAsync();
        var pins = await InlineGroupStore.Instance.LoadPinsAsync();
        return new ServerListSource(models, groups, pins, sortColumn, sortAscending);
    }

    /// <summary>Uses rows that are already live in another list so running tests keep updating them.</summary>
    public ServerListSource WithLiveRows(IEnumerable<ProfileItemModel> live, string? sortColumn, bool sortAscending)
    {
        var rows = live.ToDictionary(row => row.IndexId);
        return new ServerListSource(Models.Select(model => rows.GetValueOrDefault(model.IndexId) ?? model),
            Groups, Pins, sortColumn, sortAscending);
    }

    public InlineGroupPresentation Project(Func<ProfileItemModel, bool>? include = null, bool revealCollapsed = false) =>
        InlineGroupPresentation.Build(include == null ? Models : Models.Where(include), Groups, revealCollapsed, Pins);
}
