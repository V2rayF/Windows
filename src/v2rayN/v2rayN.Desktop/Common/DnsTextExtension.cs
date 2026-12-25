using System.Resources;

namespace v2rayN.Desktop.Common;

public sealed class DnsTextExtension(string key) : MarkupExtension
{
    private static readonly ResourceManager PageText = new("v2rayN.Desktop.Resources.DnsText", typeof(DnsTextExtension).Assembly);

    public override object ProvideValue(IServiceProvider serviceProvider)
    {
        var culture = CultureInfo.CurrentUICulture;
        // Keep existing translations when this desktop page has no translation for the language.
        for (var candidate = culture; !candidate.Equals(CultureInfo.InvariantCulture); candidate = candidate.Parent)
        {
            if (PageText.GetResourceSet(candidate, true, false)?.GetString(key) is { } translated)
                return translated;
        }

        if (!culture.Equals(CultureInfo.InvariantCulture) && culture.TwoLetterISOLanguageName != "en"
            && ResUI.ResourceManager.GetString(key, culture) is { } existing)
            return existing;

        return PageText.GetString(key, CultureInfo.InvariantCulture) ?? throw new InvalidOperationException($"Missing DNS setting text: {key}");
    }
}
