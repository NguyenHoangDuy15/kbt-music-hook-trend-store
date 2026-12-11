using System.Globalization;
using System.Text.Json;

namespace TrendHub.Infrastructure.Json;

/// <summary>
/// Đọc JSON "chịu lỗi": thử nhiều tên trường (vendor hay đổi tên), không phân biệt hoa/thường,
/// hỗ trợ đường dẫn lồng "music.id", và chấp nhận số được gửi dưới dạng chuỗi ("123").
/// Dùng cho mapper của mọi actor — khi actor đổi tên field chỉ cần thêm 1 tên vào danh sách.
/// </summary>
internal static class JsonRead
{
    public static JsonElement? Find(JsonElement obj, params string[] names)
    {
        foreach (var name in names)
        {
            var cur = obj;
            var ok = true;
            foreach (var part in name.Split('.'))
            {
                if (cur.ValueKind != JsonValueKind.Object || !TryGetCaseInsensitive(cur, part, out cur)) { ok = false; break; }
            }
            if (ok && cur.ValueKind is not (JsonValueKind.Null or JsonValueKind.Undefined)) return cur;
        }
        return null;
    }

    public static string? Str(JsonElement obj, params string[] names) => Find(obj, names) switch
    {
        { ValueKind: JsonValueKind.String } e => NullIfEmpty(e.GetString()),
        { ValueKind: JsonValueKind.Number } e => e.GetRawText(),
        _ => null,
    };

    public static long? Long(JsonElement obj, params string[] names) => Find(obj, names) switch
    {
        { ValueKind: JsonValueKind.Number } e when e.TryGetInt64(out var v) => v,
        { ValueKind: JsonValueKind.Number } e => (long)e.GetDouble(),
        { ValueKind: JsonValueKind.String } e when long.TryParse(e.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var v) => v,
        _ => null,
    };

    public static int? Int(JsonElement obj, params string[] names) => Long(obj, names) is { } v ? (int)v : null;

    public static bool? Bool(JsonElement obj, params string[] names) => Find(obj, names) switch
    {
        { ValueKind: JsonValueKind.True } => true,
        { ValueKind: JsonValueKind.False } => false,
        { ValueKind: JsonValueKind.String } e when bool.TryParse(e.GetString(), out var v) => v,
        { ValueKind: JsonValueKind.Number } e => e.GetDouble() != 0,
        _ => null,
    };

    private static bool TryGetCaseInsensitive(JsonElement obj, string name, out JsonElement value)
    {
        if (obj.TryGetProperty(name, out value)) return true;
        foreach (var p in obj.EnumerateObject())
            if (string.Equals(p.Name, name, StringComparison.OrdinalIgnoreCase)) { value = p.Value; return true; }
        value = default;
        return false;
    }

    private static string? NullIfEmpty(string? s) => string.IsNullOrWhiteSpace(s) ? null : s;
}
