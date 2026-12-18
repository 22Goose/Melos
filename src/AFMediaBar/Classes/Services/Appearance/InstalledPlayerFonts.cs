using System.Windows.Markup;
using System.Windows.Media;
using AFMediaBar.Classes.Services.Localization;

namespace AFMediaBar.Classes.Services;

// Keep one stable family name in preferences. Only names returned by the
// system font collection may reach a WPF family list or the Focus CSS stack.
internal static class InstalledPlayerFonts
{
    private static readonly Lazy<Dictionary<string, string>> Families = new(ReadFamilies);

    private static Dictionary<string, string> ReadFamilies()
    {
        var names = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        var simplified = XmlLanguage.GetLanguage("zh-cn");
        var traditional = XmlLanguage.GetLanguage("zh-tw");
        foreach (var family in Fonts.SystemFontFamilies)
        {
            var name = family.Source;
            if (string.IsNullOrWhiteSpace(name) || name.Any(char.IsControl) ||
                name.IndexOfAny([',', '#', '"', '\\', '/', ':', ';', '{', '}']) >= 0) continue;
            var local = family.FamilyNames;
            names[name] = local.TryGetValue(simplified, out var zh) || local.TryGetValue(traditional, out zh)
                ? zh : name;
        }
        return names;
    }

    internal static string Resolve(string? name) =>
        !string.IsNullOrWhiteSpace(name) && Families.Value.ContainsKey(name) ? name : string.Empty;

    internal static IEnumerable<KeyValuePair<string, string>> Choices(LocalizationLanguage language, string defaultLabel)
    {
        yield return new(string.Empty, defaultLabel);
        var english = language == LocalizationLanguage.English;
        foreach (var pair in Families.Value.OrderBy(p => english ? p.Key : p.Value, StringComparer.CurrentCultureIgnoreCase))
            yield return new(pair.Key, english ? pair.Key : pair.Value);
    }
}
