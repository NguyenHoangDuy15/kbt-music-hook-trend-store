using TrendHub.Domain;

namespace TrendHub.Application.Ingestion;

/// <summary>Đọc danh sách seed người dùng dán vào (POST /api/seeds/import). Hàm thuần → test dễ.</summary>
public static class SeedCsv
{
    public sealed record SeedRow(SeedKind Kind, string Value, SeedSource Source, int? Rank);

    /// <summary>
    /// Chấp nhận 2 dạng:
    ///   1) CSV đủ cột:  kind,value,source,rank   (dòng tiêu đề "kind,..." được bỏ qua)
    ///   2) Danh sách:   mỗi dòng 1 giá trị — "#christmas" → Hashtag, "morning routine" → Keyword,
    ///      hạng = thứ tự dòng (dán thẳng danh sách chép từ Creative Center).
    /// </summary>
    public static (List<SeedRow> Rows, List<string> Errors) Parse(string text)
    {
        var rows = new List<SeedRow>();
        var errors = new List<string>();
        var seen = new HashSet<(SeedKind, string)>();
        // Bỏ dòng trống và dòng ghi chú "//"; Trim() cũng bỏ "\r" của file Windows
        var lines = text.Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith("//")).ToList();

        for (var i = 0; i < lines.Count; i++)
        {
            var line = lines[i];
            if (i == 0 && line.StartsWith("kind,", StringComparison.OrdinalIgnoreCase)) continue;   // dòng tiêu đề
            var cols = line.Split(',').Select(c => c.Trim()).ToArray();

            SeedRow row;
            // Dạng 1: cột đầu là tên loại seed hợp lệ (hashtag/keyword/sound) → đọc theo cột
            if (cols.Length >= 2 && Enum.TryParse<SeedKind>(cols[0], true, out var kind))
            {
                var source = cols.Length >= 3 && Enum.TryParse<SeedSource>(cols[2], true, out var src) ? src : SeedSource.Manual;
                int? rank = cols.Length >= 4 && int.TryParse(cols[3], out var rk) ? rk : null;
                row = new SeedRow(kind, cols[1], source, rank);
            }
            // Dạng 2: 1 giá trị/dòng; '#' ở đầu → Hashtag; hạng = số dòng hợp lệ đã đọc + 1
            else if (cols.Length == 1)
                row = new SeedRow(line.StartsWith('#') ? SeedKind.Hashtag : SeedKind.Keyword, line, SeedSource.Manual, rows.Count + 1);
            else { errors.Add($"Dòng {i + 1}: không hiểu \"{line}\""); continue; }

            // Chuẩn hóa để "#Christmas" và "christmas" là CÙNG 1 seed (unique index kind+value trong DB)
            var value = row.Kind == SeedKind.Hashtag ? BrandedContent.NormalizeTag(row.Value) : row.Value.Trim().ToLowerInvariant();
            if (row.Kind == SeedKind.Sound) { errors.Add($"Dòng {i + 1}: seed Sound được tạo tự động từ nhạc hot"); continue; }
            if (value.Length is 0 or > 100) { errors.Add($"Dòng {i + 1}: giá trị rỗng hoặc quá dài"); continue; }
            if (!seen.Add((row.Kind, value))) continue;   // trùng trong cùng danh sách → bỏ, không báo lỗi
            rows.Add(row with { Value = value });
        }
        return (rows, errors);
    }
}
