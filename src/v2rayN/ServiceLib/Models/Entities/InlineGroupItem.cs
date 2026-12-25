namespace ServiceLib.Models.Entities;

public sealed class InlineGroupItem
{
    [PrimaryKey]
    public string Id { get; set; } = string.Empty;

    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
    public bool IsCollapsed { get; set; }
    public int Sort { get; set; }
}

public sealed class InlineGroupMemberItem
{
    // One row per profile makes membership exclusive without changing its subscription.
    [PrimaryKey]
    public string IndexId { get; set; } = string.Empty;

    [Indexed]
    public string GroupId { get; set; } = string.Empty;
}

public sealed class ListPinItem
{
    [PrimaryKey, AutoIncrement]
    public long PinOrder { get; set; }

    [Unique]
    public string Target { get; set; } = string.Empty;

    public static string ProfileKey(string id) => "profile:" + id;
    public static string GroupKey(string id) => "group:" + id;
}
