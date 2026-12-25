namespace ServiceLib.Models.Dto;

/// <summary>A local list group, independent of subscriptions and proxy policy profiles.</summary>
public sealed class InlineGroup
{
    public string Id { get; set; } = string.Empty;
    public string Name { get; set; } = string.Empty;
    public string? Color { get; set; }
    public bool IsCollapsed { get; set; }
    public List<string> MemberIds { get; set; } = [];
}
