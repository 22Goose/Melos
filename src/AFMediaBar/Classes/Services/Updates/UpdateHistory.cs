using AFMediaBar.Classes.Services.Localization;
using System.IO;
using System.Runtime.InteropServices;

namespace AFMediaBar.Classes.Services.Updates;

/// <summary>从随应用分发的发行说明读取版本要点。 / Reads release highlights packaged with the app.</summary>
internal static class UpdateHistory
{
    internal static IReadOnlyDictionary<string, IReadOnlyList<string>> Load(LocalizationLanguage language)
    {
        var resource = language == LocalizationLanguage.English ? "Melos.Changelog.en.md" : "Melos.Changelog.zh.md";
        var history = new Dictionary<string, IReadOnlyList<string>>(StringComparer.Ordinal);
        using var stream = typeof(UpdateHistory).Assembly.GetManifestResourceStream(resource);
        if (stream is null)
            return history;

        using var reader = new StreamReader(stream);
        string notes = reader.ReadToEnd();
        if (language == LocalizationLanguage.TraditionalChinese)
            notes = ToTraditional(notes);
        using var lines = new StringReader(notes);
        List<string>? changes = null;
        bool summaryOnly = false;
        while (lines.ReadLine() is { } line)
        {
            if (line.StartsWith("## ", StringComparison.Ordinal))
            {
                changes = null;
                var label = line[3..].Trim();
                if (UpdateVersionPolicy.TryParse(label, out var version))
                {
                    changes = [];
                    history[label] = changes;
                    // 早期日志先写了一句摘要，后面是开发细节。 / Early notes open with a summary before technical details.
                    summaryOnly = version.Major == 1;
                }
                continue;
            }

            if (changes is null || string.IsNullOrWhiteSpace(line))
                continue;
            if (summaryOnly)
            {
                changes.Add(line.Trim());
                changes = null;
            }
            else if (line.StartsWith("- ", StringComparison.Ordinal))
            {
                changes.Add(line[2..].Trim());
            }
        }
        return history;
    }

    private static string ToTraditional(string text)
    {
        // Windows 自带繁简转换，缺失时保留原文。 / Fall back to the source if Windows cannot convert this script.
        const uint TraditionalChinese = 0x04000000;
        var buffer = new char[text.Length];
        int written = LCMapStringEx("zh-CN", TraditionalChinese, text, text.Length, buffer, buffer.Length, 0, 0, 0);
        return written > 0 ? new string(buffer, 0, written) : text;
    }

    [DllImport("kernel32.dll", CharSet = CharSet.Unicode, ExactSpelling = true)]
    private static extern int LCMapStringEx(string locale, uint flags, string source, int sourceLength,
        [Out] char[] destination, int destinationLength, nint versionInformation, nint reserved, nint sortHandle);
}
