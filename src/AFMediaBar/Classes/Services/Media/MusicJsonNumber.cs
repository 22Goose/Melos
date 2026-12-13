using System.Globalization;
using System.Text.Json;

namespace AFMediaBar.Classes.Services;

/// <summary>音乐服务有时将整数作为字符串返回。 / Read integer fields returned as numbers or decimal strings by music services.</summary>
internal static class MusicJsonNumber
{
    internal static int? ReadInt(JsonElement item, string key)
    {
        var number = ReadLong(item, key);
        return number is >= int.MinValue and <= int.MaxValue ? (int)number : null;
    }

    internal static long? ReadLong(JsonElement item, string key) =>
        item.ValueKind == JsonValueKind.Object && item.TryGetProperty(key, out var value) ? ReadLong(value) : null;

    internal static long? ReadLong(JsonElement value) => value.ValueKind switch
    {
        JsonValueKind.Number when value.TryGetInt64(out var number) => number,
        JsonValueKind.String when long.TryParse(value.GetString(), NumberStyles.Integer,
            CultureInfo.InvariantCulture, out var parsed) => parsed,
        _ => null
    };
}
