using System.Text.Json.Serialization;

namespace v2rayN.Desktop.Common;

internal sealed class CompactColumnLayout
{
    public int Version { get; set; } = 2;
    public bool FlexibleName { get; set; } = true;
    public List<ColumnItem> Columns { get; set; } = [];
}

[JsonSourceGenerationOptions(WriteIndented = true)]
[JsonSerializable(typeof(CompactColumnLayout))]
internal partial class CompactShellJsonContext : JsonSerializerContext
{
}
