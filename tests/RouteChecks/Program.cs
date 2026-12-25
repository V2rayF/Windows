using v2rayN.Desktop.Common;

// Exercise the client's bookmark store without constructing the app or opening a profile.
var file = Path.Combine(Path.GetTempPath(), $"route-check-{Guid.NewGuid():N}.json");
try
{
    var bookmarks = new RouteBookmarks(file);
    string[] first = ["Elm", "West"];
    string[] second = ["Pine", "Relay", "East"];
    string[] third = ["Ash", "East"];
    CheckRoutes(bookmarks.Read());
    if (File.Exists(file)) throw new Exception("Reading an empty store created a file.");
    bookmarks.Toggle(first);
    bookmarks.Toggle(second);
    bookmarks.Toggle(third);

    var stored = File.ReadAllBytes(file);
    CheckRoutes(bookmarks.Read(), first, second, third);
    // An unknown ID or a replacement that collapses a route must leave the store alone.
    bookmarks.Remap(new Dictionary<string, string> { ["Missing"] = "New" });
    bookmarks.Remap(new Dictionary<string, string> { ["Relay"] = "East" });
    if (!stored.SequenceEqual(File.ReadAllBytes(file)))
        throw new Exception("A read, no-op or rejected collision changed the file.");

    // Change one bookmark while rejecting a collision in another. Apply each ID once.
    bookmarks.Remap(new Dictionary<string, string>
    {
        ["Elm"] = "West", ["West"] = "Elm", ["Relay"] = "East"
    });
    string[] swapped = ["West", "Elm"];
    CheckRoutes(bookmarks.Read(), swapped, second, third);
    bookmarks.Toggle(second);
    CheckRoutes(new RouteBookmarks(file).Read(), swapped, third);
    Console.WriteLine("PASS: saved routes, hop order, remapping and exact removal");
}
finally
{
    File.Delete(file);
    File.Delete(file + ".tmp");
}

static void CheckRoutes(List<string[]> actual, params string[][] expected)
{
    if (actual.Count != expected.Length)
        throw new Exception($"Expected {expected.Length} saved routes, got {actual.Count}.");
    for (var i = 0; i < expected.Length; i++)
        if (!actual[i].SequenceEqual(expected[i]))
            throw new Exception($"Unexpected route or hop order at row {i + 1}.");
}
