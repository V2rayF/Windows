namespace v2rayN.Desktop.Common;

public readonly record struct RouteTarget(int Index, bool Replace)
{
    public string[] Apply(IReadOnlyList<string> route, string id, int source = -1)
    {
        var result = route.ToList();
        var index = Index;
        if (source >= 0)
        {
            if (Replace)
            {
                (result[source], result[index]) = (result[index], result[source]);
                return result.ToArray();
            }
            result.RemoveAt(source);
            if (source < index) index--;
        }
        if (Replace) result[index] = id;
        else result.Insert(index, id);
        if (result.Distinct().Count() != result.Count)
            throw new InvalidOperationException(ShellStrings.ChainSameMember);
        return result.ToArray();
    }
}

// An explicit bookmark contains references only. It does not change the startup selection.
public sealed class RouteBookmarks(string path)
{
    public List<string[]> Read() => !File.Exists(path) ? [] :
        (System.Text.Json.JsonSerializer.Deserialize<List<string[]>>(File.ReadAllText(path)) ?? [])
        .Where(row => row is { Length: > 1 } && !row.Any(string.IsNullOrWhiteSpace) &&
            row.Distinct().Count() == row.Length).ToList();

    public void Toggle(string[] ids)
    {
        var saved = Read();
        var existing = saved.FindIndex(row => row.SequenceEqual(ids));
        if (existing >= 0) saved.RemoveAt(existing);
        else saved.Add(ids.ToArray());
        Write(saved);
    }

    public void Remap(IReadOnlyDictionary<string, string> replacements)
    {
        var saved = Read();
        var changed = false;
        for (var i = 0; i < saved.Count; i++)
        {
            var ids = saved[i].Select(id => replacements.GetValueOrDefault(id, id)).ToArray();
            if (ids.SequenceEqual(saved[i]) || ids.Distinct().Count() != ids.Length) continue;
            saved[i] = ids;
            changed = true;
        }
        if (changed) Write(saved);
    }

    private void Write(List<string[]> saved)
    {
        var staging = path + ".tmp";
        File.WriteAllText(staging, System.Text.Json.JsonSerializer.Serialize(saved));
        File.Move(staging, path, true);
    }
}
