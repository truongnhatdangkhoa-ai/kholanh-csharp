using ClosedXML.Excel;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// 1.430 — phần dùng chung cho các bộ nạp file còn «đoán im lặng» (Nhập Excel trang Kiểm kê, Chứng từ, Xuất kiểm, Chấm công, Tổng hợp):
/// <list type="bullet">
/// <item>ô GỘP (merge) của Excel chỉ có giá trị ở ô đầu → các ô còn lại của vùng gộp nhận cùng giá trị (<see cref="Gop"/>), như «bỏ gộp + điền» của Excel —
/// trước đây dòng dưới của ô gộp dọc bị trống (vd Vị trí gộp cho 3 dòng hàng);</item>
/// <item>tìm DÒNG TIÊU ĐỀ trong 30 dòng đầu (<see cref="DongTieuDe"/>) thay vì lấy dòng đầu tiên có chữ (file có dòng tên báo cáo / ngày in phía trên);</item>
/// <item>khớp cột theo tên chuẩn + tên đồng nghĩa + tên gọi khác người dùng đã chọn (<see cref="CotNap"/>) — <see cref="Khop"/>.</item>
/// </list>
/// </summary>
public static class NapLuoi
{
    /// <summary>Số dòng đầu được xét khi tìm dòng tiêu đề.</summary>
    public const int SoDongXet = 30;
    /// <summary>Vùng gộp lớn hơn số ô này thì bỏ (khung trang trí cả trang, không phải dữ liệu).</summary>
    public const int GopToiDa = 5000;

    /// <summary>
    /// Bảng tra ô gộp: (dòng, cột) của mọi ô KHÔNG phải ô đầu trong vùng gộp → ô đầu của vùng. Gọi 1 lần cho mỗi sheet rồi dùng <see cref="O"/>.
    /// </summary>
    public static Dictionary<(int R, int C), IXLCell> Gop(IXLWorksheet ws)
    {
        var map = new Dictionary<(int, int), IXLCell>();
        IEnumerable<IXLRange> ranges;
        try { ranges = ws.MergedRanges.ToList(); } catch { return map; }
        foreach (var rg in ranges)
        {
            int r1 = rg.FirstRow().RowNumber(), r2 = rg.LastRow().RowNumber(), c1 = rg.FirstColumn().ColumnNumber(), c2 = rg.LastColumn().ColumnNumber();
            if ((long)(r2 - r1 + 1) * (c2 - c1 + 1) > GopToiDa) continue;
            var top = ws.Cell(r1, c1);
            for (var r = r1; r <= r2; r++)
                for (var c = c1; c <= c2; c++)
                    if (r != r1 || c != c1) map[(r, c)] = top;
        }
        return map;
    }

    /// <summary>Ô để đọc giá trị tại (r, c): ô đầu của vùng gộp nếu (r, c) nằm trong vùng gộp, không thì chính ô đó.</summary>
    public static IXLCell O(IXLWorksheet ws, Dictionary<(int R, int C), IXLCell> gop, int r, int c) =>
        gop.TryGetValue((r, c), out var top) ? top : ws.Cell(r, c);

    private static string K(string? s) => MauFile.Key(s);
    private static bool LaSo(string s) =>
        double.TryParse(s.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out _);

    /// <summary>
    /// Dòng tiêu đề (chỉ số trong <paramref name="grid"/>). Có <paramref name="defs"/>: dòng khớp được NHIỀU cột nhất (tên chuẩn / đồng nghĩa / đã nhớ),
    /// cần ≥ <paramref name="toiThieu"/> cột. Không có / không dòng nào đủ: dòng có nhiều ô CHỮ (không phải số) nhất trong 30 dòng đầu
    /// (dòng tên báo cáo phía trên thường chỉ 1–2 ô), bằng nhau lấy dòng trên. Bảng trống → -1.
    /// </summary>
    public static int DongTieuDe(IReadOnlyList<string[]> grid, IReadOnlyList<MauFile.Cot>? defs = null,
        IReadOnlyDictionary<string, List<string>>? alias = null, int toiThieu = 1)
    {
        var n = Math.Min(SoDongXet, grid.Count);
        if (defs is { Count: > 0 })
        {
            int best = -1, bestScore = 0;
            for (var r = 0; r < n; r++)
            {
                var s = Khop(grid[r], defs, alias).Count;
                if (s > bestScore) { bestScore = s; best = r; }
            }
            if (best >= 0 && bestScore >= toiThieu) return best;
        }
        int row = -1, most = 0;
        for (var r = 0; r < n; r++)
        {
            var t = grid[r].Count(x => !string.IsNullOrWhiteSpace(x) && !LaSo(x.Trim()));
            if (t > most) { most = t; row = r; }
        }
        if (row >= 0) return row;
        for (var r = 0; r < grid.Count; r++) if (grid[r].Any(x => !string.IsNullOrWhiteSpace(x))) return r;
        return -1;
    }

    /// <summary>
    /// Khớp cột: tên chuẩn (<see cref="MauFile.Cot.Label"/>) → chỉ số cột trong <paramref name="headers"/>. Thứ tự: đúng tên chuẩn, rồi tên đồng nghĩa
    /// theo thứ tự khai báo, rồi tên gọi khác đã nhớ. Mỗi cột của file chỉ dùng cho 1 tên chuẩn. Tiêu đề 2 dòng trong 1 ô → so dòng đầu.
    /// </summary>
    public static Dictionary<string, int> Khop(IReadOnlyList<string> headers, IReadOnlyList<MauFile.Cot> defs, IReadOnlyDictionary<string, List<string>>? alias = null)
    {
        var keys = headers.Select(h => K(First(h))).ToList();
        var res = new Dictionary<string, int>();
        var used = new HashSet<int>();
        int Find(string name) { var k = K(name); if (k.Length == 0) return -1; for (var i = 0; i < keys.Count; i++) if (!used.Contains(i) && keys[i] == k) return i; return -1; }
        // vòng 1: đúng tên chuẩn (để «Số lượng» không bị cột khác lấy mất qua tên đồng nghĩa)
        foreach (var d in defs) { var i = Find(d.Label); if (i >= 0) { res[d.Label] = i; used.Add(i); } }
        // vòng 2: tên gọi khác người dùng đã chọn (chắc chắn hơn tên đồng nghĩa có sẵn)
        if (alias is { Count: > 0 })
            foreach (var d in defs)
            {
                if (res.ContainsKey(d.Label) || !alias.TryGetValue(K(d.Label), out var names)) continue;
                foreach (var nm in names) { var i = Find(nm); if (i >= 0) { res[d.Label] = i; used.Add(i); break; } }
            }
        // vòng 3: tên đồng nghĩa có sẵn
        foreach (var d in defs)
        {
            if (res.ContainsKey(d.Label)) continue;
            foreach (var a in d.Alias) { var i = Find(a); if (i >= 0) { res[d.Label] = i; used.Add(i); break; } }
        }
        return res;
    }

    private static string First(string? s) { s ??= ""; var i = s.IndexOfAny(new[] { '\r', '\n' }); return (i >= 0 ? s[..i] : s).Trim(); }
}
