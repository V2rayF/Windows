using System.Text.RegularExpressions;

namespace v2rayN.Desktop.Common;

/// <summary>Use recorded exit information first. Hints in names are only a fallback.</summary>
public static class QuickSwitchCountry
{
    public const string All = "*";
    public const string Unknown = "?";
    public const int ShortcutLimit = 3;

    public static bool IsCountry(string code) => Names.ContainsKey(code);

    private static readonly Dictionary<string, string> Names = CultureInfo.GetCultures(CultureTypes.SpecificCultures)
        .Select(c => Region(c.Name)).OfType<RegionInfo>()
        .Where(r => r.TwoLetterISORegionName.Length == 2)
        .DistinctBy(r => r.TwoLetterISORegionName)
        .ToDictionary(r => r.TwoLetterISORegionName, r => r.EnglishName);

    private static RegionInfo? Region(string name)
    {
        try { return new RegionInfo(name); }
        catch (ArgumentException) { return null; }
    }

    // RegionInfo names vary across Windows releases. Accept provider spellings as well.
    private static readonly Dictionary<string, string> Locations = BuildLocations();
    private static readonly KeyValuePair<string, string>[] NameHints =
        Locations.OrderByDescending(p => p.Key.Length).ToArray();

    private static Dictionary<string, string> BuildLocations()
    {
        var result = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase)
        {
            ["UK"] = "GB", ["United Kingdom"] = "GB",
            ["USA"] = "US", ["United States"] = "US", ["آمریکا"] = "US", ["امریکا"] = "US",
            ["Turkey"] = "TR", ["Turkiye"] = "TR", ["Türkiye"] = "TR", ["ترکیه"] = "TR",
            ["UAE"] = "AE", ["Swiss"] = "CH", ["Hong Kong"] = "HK"
        };
        foreach (var (code, name) in Names)
            result.TryAdd(name, code);
        foreach (var (name, code) in result.Where(p => p.Key.Contains(' ')).ToArray())
            result.TryAdd(name.Replace(" ", ""), code);
        return result;
    }

    private static string? Code(string token)
    {
        var key = token.ToUpperInvariant();
        return IsCountry(key) ? key : Locations.GetValueOrDefault(token);
    }

    public static string Label(string code) => code == "GB" ? "UK" : code;
    public static string Name(string code) => Names.GetValueOrDefault(code, code);

    public static string DisplayName(string code) => code == Unknown
        ? (CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa" ? "نامشخص" : "Unknown")
        : Name(code);

    public static string Detect(string? info, string? remarks)
    {
        var end = info?.IndexOf(')') ?? -1;
        if (info?.StartsWith('(') == true && end > 1)
        {
            var country = info[1..end].Trim();
            var known = Code(country);
            if (known != null) return known;
        }

        if (string.IsNullOrWhiteSpace(remarks)) return Unknown;
        // A flag is two regional indicator symbols, including on Windows fonts without emoji flags.
        var first = -1;
        foreach (var rune in remarks.EnumerateRunes())
        {
            var n = rune.Value - 0x1F1E6;
            if (n is < 0 or > 25) { first = -1; continue; }
            if (first >= 0 && Code(string.Concat((char)('A' + first), (char)('A' + n))) is { } flag)
                return flag;
            first = n;
        }

        var words = Regex.Split(remarks, @"[^\p{L}]+").Where(w => w.Length > 0).ToArray();
        var text = " " + string.Join(" ", words) + " ";
        foreach (var (name, code) in NameHints)
            if (text.Contains(" " + name + " ", StringComparison.OrdinalIgnoreCase)) return code;
        // Avoid treating common transport labels and feed prefixes as country codes.
        foreach (var word in words)
        {
            if (word is "TG" or "WS" or "SS") continue;
            if (word == word.ToUpperInvariant() && Code(word) is { } code) return code;
        }
        if (words.Length > 0 && words[0] is not ("TG" or "WS" or "SS") && Code(words[0]) is { } firstCode)
            return firstCode;
        // Some subscriptions use just a city. An explicit country above always wins.
        if (Regex.IsMatch(text, @" (?:Miami|Phoenix|Los ?Angeles|New ?York|Chicago|Seattle|Dallas|San ?Francisco|Ashburn) ",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "US";
        if (Regex.IsMatch(text, @" (?:Istanbul|İstanbul|Ankara|استانبول) ",
                RegexOptions.IgnoreCase | RegexOptions.CultureInvariant)) return "TR";
        return Unknown;
    }
}
