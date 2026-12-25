namespace v2rayN.Desktop.Common;

/// <summary>Desktop-only inline grouping vocabulary.</summary>
public static class InlineGroupStrings
{
    private static bool Persian => CultureInfo.CurrentUICulture.TwoLetterISOLanguageName == "fa";
    public static string Country => Persian ? "کشور" : "Country";
    public static string GroupByCountry => Persian ? "گروه‌بندی بر اساس کشور" : "Group by country";
    public static string SortByCountry => Persian
        ? "مرتب‌سازی بر اساس کشور و سپس کمترین تأخیر"
        : "Sort by country, then by lowest latency";
    public static string FilterByCountry => Persian ? "فیلتر بر اساس کشور" : "Filter by country";
    public static string HideCountryFilter => Persian ? "مخفی کردن نوار فیلتر کشور" : "Hide country filters";
    public static string ShowCountryFilter => Persian ? "نمایش نوار فیلتر کشور" : "Show country filters";
    public static string All => Persian ? "همه" : "All";
    public static string AllCountries => Persian ? "همهٔ کشورها" : "All countries";
    public static string FilteredGroupCount(int shown, int total) => Persian
        ? $"{ShellStrings.FormatNumber(shown)} از {ShellStrings.FormatNumber(total)} پروکسی"
        : $"{shown} of {total} proxies";
    public static string AllCountriesHint => Persian
        ? "برای همهٔ کشورها، Ctrl+A و سپس کلیک، یا Alt همراه کلیک"
        : "Use Ctrl+A then click, or Alt+click, for all countries";
    public static string GroupSelection => Persian ? "گروه کردن انتخاب‌ها" : "Group selection";
    public static string Group => Persian ? "گروه" : "Group";
    public static string Pins => Persian ? "پین‌ها" : "Pins";
    public static string PinProxy => Persian ? "پین کردن پروکسی" : "Pin proxy";
    public static string UnpinProxy => Persian ? "برداشتن پین پروکسی" : "Unpin proxy";
    public static string PinGroup => Persian ? "پین کردن گروه" : "Pin group";
    public static string UnpinGroup => Persian ? "برداشتن پین گروه" : "Unpin group";
    public static string Manage => Persian ? "مدیریت گروه‌ها…" : "Manage groups…";
    public static string RemoveUnavailable => Persian ? "حذف اعضای ناموجود از گروه" : "Remove unavailable members";
    public static string Unavailable(int count) => Persian ? $"{count} عضو ناموجود" : $"{count} unavailable members";
    public static string AddToGroup => Persian ? "افزودن به گروه" : "Add to group";
    public static string Rename => Persian ? "تغییر نام گروه…" : "Rename group…";
    public static string GroupName => Persian ? "نام گروه" : "Group name";
    public static string Color => Persian ? "رنگ گروه" : "Group color";
    public static string Remove => Persian ? "خارج کردن از گروه" : "Remove from group";
    public static string Dissolve => Persian ? "باز کردن گروه" : "Ungroup";
    public static string Connect => Persian ? "اتصال به گروه" : "Connect to group";
    public static string GroupConnection => Persian ? "اتصال گروهی" : "Group connection";
    public static string ConnectedToGroup(string name) => Persian ? $"متصل به گروه {name}" : $"Connected to group {name}";
    public static string Settings => Persian ? "تنظیمات سوییچ خودکار…" : "Auto-switch settings…";
    public static string Unnamed => Persian ? "گروه بدون نام" : "Unnamed group";
    public static string Expand => Persian ? "باز کردن گروه" : "Expand group";
    public static string Collapse => Persian ? "جمع کردن گروه" : "Collapse group";
    public static string HiddenActive => Persian ? "فعال: {0}" : "Active: {0}";
    public static string AddMembers => Persian ? "افزودن پروکسی…" : "Add proxies…";
    public static string Save => Persian ? "ذخیره" : "Save";
    public static string Cancel => Persian ? "انصراف" : "Cancel";
    public static string EmptyNameHint => Persian ? "نام اختیاری است" : "Name is optional";
    public static string GroupCount(int number) => Persian ? $"{number} پروکسی" : number == 1 ? "1 proxy" : $"{number} proxies";
    private static readonly (string? Hex, string English, string Farsi)[] Palette =
    [
        (null, "No color", "بدون رنگ"),
        ("#E28186", "Red", "قرمز"),
        ("#E69B72", "Orange", "نارنجی"),
        ("#E9B56E", "Amber", "کهربایی"),
        ("#DCCA70", "Gold", "طلایی"),
        ("#B6BD75", "Olive", "زیتونی"),
        ("#80BB84", "Green", "سبز"),
        ("#84D0AE", "Mint", "نعنایی"),
        ("#6CBEB8", "Teal", "فیروزه‌ای"),
        ("#76C6E3", "Sky blue", "آبی آسمانی"),
        ("#6FA8FF", "Blue", "آبی"),
        ("#9297E8", "Indigo", "نیلی"),
        ("#B58AF5", "Purple", "بنفش"),
        ("#DD8BA6", "Pink", "صورتی"),
        ("#9CAFC3", "Slate", "خاکستری مایل به آبی")
    ];

    internal static IEnumerable<(string? Hex, string Name)> ColorChoices =>
        Palette.Select(color => (color.Hex, Persian ? color.Farsi : color.English));
}
