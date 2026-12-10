using KhoLanh.Core.TimNhanh;

namespace KhoLanh.Core.GiaCong;

/// <summary>1 dòng tồn kho An An dùng cho Gia công: mã · vị trí · đặc tính · hợp đồng (tồn cộng theo khóa đó). Ton = số kiện / thùng, Kg = net.</summary>
public sealed record GcSrc(string Ma, string Ten, string Size, string Dt, string Hd, string Vt, double Ton, double Kg, string Nguon)
{
    /// <summary>Kg / kiện (0 = chưa biết).</summary>
    public double Tl => Ton > 0 && Kg > 0 ? Math.Round(Kg / Ton, 4) : 0;
    /// <summary>Có tồn thật (khác mã chỉ có ở Danh mục mã hàng).</summary>
    public bool CoTon => Ton > 0;
    internal string Hay = "";
}

/// <summary>
/// NGUỒN SỐ LIỆU CỦA GIA CÔNG (1.402, người dùng: «Gia công chỉ theo dõi riêng phần gia công, không phải module độc lập» — mã hàng, vị trí,
/// đặc tính, hợp đồng lấy từ tồn kho An An). Gom các dòng Tồn vị trí (M01VT, có vị trí) + Tồn kho An An (M01, mã chưa có ở vị trí) thành danh sách
/// theo (mã · vị trí · đặc tính · hợp đồng); mã chỉ có ở Danh mục mã hàng đứng sau (cho mã thành phẩm chưa lên tồn).
/// Gợi ý chỉ khớp ĐÚNG chuỗi gõ (bỏ dấu, bỏ khoảng trắng; mọi từ gõ phải có trong mã / tên / size / đặc tính / hợp đồng / vị trí) — không «gần giống».
/// </summary>
public static class GcNguon
{
    public static List<GcSrc> Build(IEnumerable<GsRow> rows, IEnumerable<(string Code, string Note)>? catalog = null)
    {
        var o = new List<GcSrc>();
        foreach (var g in rows.Where(r => r.Src is "M01VT" or "M01" && Gs.MaKey(r.Ma).Length > 0)
                     .GroupBy(r => (Ma: Gs.MaKey(r.Ma), Vt: r.Vt.Trim(), Dt: r.Dt.Trim(), Hd: r.Hd.Trim())))
        {
            string First(Func<GsRow, string> f) => g.Select(f).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? "";
            o.Add(new GcSrc(g.Key.Ma, First(r => r.Ten), First(r => r.Size), g.Key.Dt, g.Key.Hd, g.Key.Vt, Math.Round(g.Sum(r => r.Ton ?? 0), 4), Math.Round(g.Sum(r => r.Kg ?? 0), 4),
                Gs.SrcName(g.First().Src)));
        }
        var have = o.Select(x => x.Ma).ToHashSet(StringComparer.Ordinal);
        foreach (var (c, n) in catalog ?? Array.Empty<(string, string)>())
        {
            var k = Gs.MaKey(c); if (k.Length == 0 || !have.Add(k)) continue;
            o.Add(new GcSrc(k, n.Trim(), "", "", "", "", 0, 0, "Danh mục mã hàng"));
        }
        foreach (var s in o) s.Hay = Gs.Cmp(Gs.Norm(string.Join(" ", s.Ma, s.Ten, s.Size, s.Dt, s.Hd, s.Vt)));
        return o.OrderBy(x => x.Ma, StringComparer.Ordinal).ThenBy(x => x.Vt, StringComparer.Ordinal).ToList();
    }

    /// <summary>Gợi ý khi gõ: ưu tiên dòng còn tồn; không dòng tồn nào khớp mới lấy Danh mục mã hàng. Mã bắt đầu bằng chữ gõ lên trước.</summary>
    public static List<GcSrc> Search(IReadOnlyList<GcSrc> all, string? text, int lim = 12)
    {
        var words = Gs.Norm(text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Gs.Cmp).Where(w => w.Length > 0).ToList();
        if (words.Sum(w => w.Length) < 2) return new();
        var head = Gs.Norm(Gs.MaKey(text));
        List<GcSrc> In(bool ton) => all.Where(s => s.CoTon == ton && words.All(w => s.Hay.Contains(w, StringComparison.Ordinal)))
            .OrderByDescending(s => Gs.Norm(s.Ma).StartsWith(head, StringComparison.Ordinal)).ThenBy(s => s.Ma, StringComparer.Ordinal).ThenBy(s => s.Vt, StringComparer.Ordinal)
            .Take(lim).ToList();
        var r = In(true);
        return r.Count > 0 ? r : In(false);
    }

    /// <summary>Tra theo mã (đúng mã, không phân biệt hoa thường / khoảng trắng): mọi dòng của mã đó.</summary>
    public static Dictionary<string, List<GcSrc>> Index(IEnumerable<GcSrc> all) =>
        all.GroupBy(s => s.Ma, StringComparer.Ordinal).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);

    /// <summary>
    /// Tự điền khi gõ / dán mã (không chọn gợi ý): Tên hàng luôn lấy; Đặc tính / Hợp đồng / Vị trí chỉ lấy khi mã đó có đúng 1 giá trị
    /// (nhiều vị trí / hợp đồng → để trống cho người dùng chọn gợi ý, tránh điền nhầm).
    /// </summary>
    public static (string Ten, string Dt, string Hd, string Vt) Fill(IReadOnlyDictionary<string, List<GcSrc>> idx, string? ma)
    {
        if (!idx.TryGetValue(Gs.MaKey(ma), out var ls) || ls.Count == 0) return ("", "", "", "");
        var ton = ls.Where(x => x.CoTon).ToList(); if (ton.Count == 0) ton = ls;
        string One(Func<GcSrc, string> f) { var v = ton.Select(f).Distinct(StringComparer.Ordinal).ToList(); return v.Count == 1 ? v[0] : ""; }
        return (ls.Select(x => x.Ten).FirstOrDefault(x => x.Length > 0) ?? "", One(x => x.Dt), One(x => x.Hd), One(x => x.Vt));
    }

    /// <summary>Kg / kiện của mã (ưu tiên đúng vị trí; mã có 1 trọng lượng duy nhất cũng được). 0 = không biết.</summary>
    public static double TlOf(IReadOnlyDictionary<string, List<GcSrc>> idx, string? ma, string? vt)
    {
        if (!idx.TryGetValue(Gs.MaKey(ma), out var ls)) return 0;
        var v = (vt ?? "").Trim();
        var at = ls.Where(x => x.Tl > 0 && v.Length > 0 && string.Equals(x.Vt, v, StringComparison.OrdinalIgnoreCase)).Select(x => x.Tl).Distinct().ToList();
        if (at.Count == 1) return at[0];
        var all = ls.Where(x => x.Tl > 0).Select(x => x.Tl).Distinct().ToList();
        return all.Count == 1 ? all[0] : 0;
    }

    /// <summary>Mã có trong tồn kho An An / Danh mục mã hàng không (để tô vàng mã lạ).</summary>
    public static bool Known(IReadOnlyDictionary<string, List<GcSrc>> idx, string? ma) => idx.ContainsKey(Gs.MaKey(ma));
}
