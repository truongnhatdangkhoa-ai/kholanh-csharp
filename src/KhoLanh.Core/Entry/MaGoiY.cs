using System.Text.Json.Nodes;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Modules;
using KhoLanh.Core.TimNhanh;

namespace KhoLanh.Core.Entry;

/// <summary>
/// GỢI Ý MÃ HÀNG khi gõ ở cột "Mã hàng" của Nhập liệu (1.54). Từ 1.89 danh sách gợi ý CHỈ gồm mã đang có tồn (Nhập liệu đưa vào dòng Tồn kho An An
/// <see cref="Gs.Data.AnAn"/>); mã chỉ có trong Danh mục mã hàng (tong-hop / MaDaTao) vẫn dùng để tự điền Tên / Size / Trọng lượng và để biết mã
/// không lạ, nhưng KHÔNG hiện trong danh sách gợi ý (người dùng: tránh nhầm với mã danh mục gần giống). Tìm không dấu, không tính khoảng trắng,
/// mọi từ gõ phải có trong mã / tên / size / đặc tính; gõ đúng 4 chữ số (vd "0050") = đoạn Size của mã 21 ký tự → chỉ mã đúng size đó.
/// </summary>
public static class MaGoiY
{
    /// <summary>Gợi ý 1 mã. <paramref name="Tl"/> = trọng lượng 1 thùng / kiện (kg, dạng "10.8"; rỗng = chưa biết) — 1.62 tự điền cột Trọng lượng.</summary>
    public sealed record Sug(string Ma, string Ten, string Size, string Dt, double Ton, string Nguon, bool TrongDanhMuc, string Tl = "")
    {
        /// <summary>1.442: kg của 1 gói mà bản cũ từng tự điền sai cho mã này (rỗng = không có).</summary>
        public string TlCu { get; internal set; } = "";
        internal string Hay = "";
        /// <summary>Có tồn (từ dòng tồn), không phải mã chỉ có trong danh mục → được hiện trong danh sách gợi ý.</summary>
        public bool CoTon { get; internal set; }
        /// <summary>1.207: nhãn gộp "BTP 50" / "NL 90" / "TGC 30" / "TGS 30" (tiền tố theo Ánh xạ tên hàng + size) — cho gõ nhanh "BTP 30".</summary>
        public string Tag { get; internal set; } = "";
        internal string TagCmp = "";
    }

    /// <summary>Danh mục mã hàng (cột Mã, Ghi chú) đọc thẳng sheet dùng chung.</summary>
    public static List<(string Code, string Note)> ReadCatalog(ISheetSource src)
    {
        try
        {
            return (JsonNode.Parse(src.Read("tong-hop", "MaDaTao")) as JsonArray ?? new JsonArray()).OfType<JsonObject>()
                .Select(o => (Code: Gs.MaKey(o["Mã"]?.ToString()), Note: TongHop.TenHang.Phay(o["Ghi chú"]?.ToString()))).Where(x => x.Code.Length > 0).ToList();
        }
        catch { return new(); }
    }

    /// <summary>Gộp tồn (mỗi mã 1 gợi ý: cộng tồn, tên / size / đặc tính đầu tiên có chữ, các nguồn) + mã danh mục chưa có tồn.</summary>
    public static List<Sug> Build(IEnumerable<GsRow> stock, IEnumerable<(string Code, string Note)> catalog, Dictionary<int, Dictionary<string, string>>? seg = null)
    {
        var cat = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var (c, n) in catalog) { var k = Gs.MaKey(c); if (k.Length > 0 && !cat.ContainsKey(k)) cat[k] = n; }
        var res = new List<Sug>();
        foreach (var g in stock.Where(r => Gs.MaKey(r.Ma).Length > 0).GroupBy(r => Gs.MaKey(r.Ma)))
        {
            string First(Func<GsRow, string> f) => g.Select(f).FirstOrDefault(x => !string.IsNullOrWhiteSpace(x))?.Trim() ?? "";
            var ten = TongHop.TenHang.Phay(First(r => r.Ten)); if (ten.Length == 0 && cat.TryGetValue(g.Key, out var note)) ten = note;
            // trọng lượng 1 thùng = kg / số thùng của từng dòng tồn, lấy giá trị gặp nhiều nhất
            var tl = g.Where(r => r.Ton is > 0 && r.Kg is > 0).Select(r => Math.Round(r.Kg!.Value / r.Ton!.Value, 3))
                .GroupBy(x => x).OrderByDescending(x => x.Count()).ThenBy(x => x.Key).Select(x => x.Key).FirstOrDefault();
            var size = First(r => r.Size);
            // đặc tính còn tồn của mã (nhiều đặc tính → 3 cái đầu + số còn lại)
            var dts = g.Select(r => (r.Dt ?? "").Trim()).Where(x => x.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
            var dt = dts.Count <= 3 ? string.Join(", ", dts) : string.Join(", ", dts.Take(3)) + $" +{dts.Count - 3}";
            res.Add(new Sug(g.Key, ten, size.Length > 0 ? size : SegSize(seg, g.Key), dt, g.Sum(r => r.Ton ?? 0),
                string.Join(", ", g.Select(r => Gs.SrcName(r.Src)).Distinct()), cat.ContainsKey(g.Key), tl > 0 ? KhoLanh.Core.Entry.CongThuc.Num(tl) : SegTl(seg, g.Key)) { CoTon = true, Tag = First(r => r.Tag), TlCu = SegTlCu(seg, g.Key) });
        }
        var have = res.Select(r => r.Ma).ToHashSet();
        res.AddRange(cat.Where(kv => !have.Contains(kv.Key)).Select(kv => new Sug(kv.Key, kv.Value, SegSize(seg, kv.Key), "", 0, "Danh mục mã hàng", true, SegTl(seg, kv.Key)) { TlCu = SegTlCu(seg, kv.Key) }));
        foreach (var s in res) { s.Hay = Gs.Cmp(Gs.Norm(s.Ma + " " + s.Ten + " " + s.Size + " " + s.Dt)); s.TagCmp = Gs.Cmp(Gs.Norm(s.Tag)); }
        return res;
    }

    /// <summary>Đoạn của mã 21 ký tự đã khai báo tên ở Mã hóa sản phẩm (đoạn 8 = Size, đoạn 9 = Trọng lượng).</summary>
    private static string SegName(Dictionary<int, Dictionary<string, string>>? seg, string ma, int n)
    {
        if (seg is null || !seg.TryGetValue(n, out var map)) return "";
        var parts = Gs.SegDefs.FirstOrDefault(d => d.Seg == n);
        var m = Gs.MaKey(ma);
        if (m.Length != 21 || parts.Len == 0) return "";
        return map.TryGetValue(m.Substring(parts.Start, parts.Len), out var name) ? name.Trim() : "";
    }
    private static string SegSize(Dictionary<int, Dictionary<string, string>>? seg, string ma) => SegName(seg, ma, 8);
    private static readonly System.Text.RegularExpressions.Regex ReKg = new(@"(\d+(?:[.,]\d+)?)\s*kg\s*(?:/\s*(\p{L}+))?", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static readonly System.Text.RegularExpressions.Regex ReGoiThung = new(@"(\d+)\s*\p{L}*\s*/\s*(?:th[uù]ng|ctn|carton|kiện|kien)", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
    private static bool LaThung(string dv) => GridFilter.Fold(dv).Trim() is "thung" or "ctn" or "carton" or "kien";

    /// <summary>Kg của 1 gói theo đoạn 9 ("1.8 kg/gói" → 1.8; rỗng = không đọc được) và đoạn 9 đã là kg/thùng chưa ("10 kg/thùng").</summary>
    private static (double Kg, bool Thung) SegKg(Dictionary<int, Dictionary<string, string>>? seg, string ma)
    {
        var m = ReKg.Match(SegName(seg, ma, 9));
        if (!m.Success || !EntryService.TryNumber(m.Groups[1].Value.Replace(',', '.'), out var d) || !(d > 0)) return (0, false);
        return (d, m.Groups[2].Success && LaThung(m.Groups[2].Value));
    }
    /// <summary>Số gói / thùng theo đoạn 10 ("6 gói/thùng", "12túi/ctn", "5 gói /thùng" → 6 / 12 / 5; 0 = không đọc được).</summary>
    private static int SegGoiThung(Dictionary<int, Dictionary<string, string>>? seg, string ma)
    {
        var m = ReGoiThung.Match(SegName(seg, ma, 10));
        return m.Success && int.TryParse(m.Groups[1].Value, out var n) && n > 0 ? n : 0;
    }
    /// <summary>
    /// Trọng lượng 1 THÙNG đoán theo mã (mã chưa có tồn / tồn không có Trọng lượng): kg/gói (đoạn 9) × số gói/thùng (đoạn 10),
    /// vd IM «1.8 kg/gói» + E1 «6 gói/thùng» → 10.8. 1.442: trước đây chỉ lấy kg/gói (1.8) → Net thấp 5–7 lần.
    /// Đoạn 10 không đọc được số gói → để trống (không điền kg của 1 gói). Đoạn 9 ghi sẵn kg/thùng → dùng luôn.
    /// </summary>
    internal static string SegTl(Dictionary<int, Dictionary<string, string>>? seg, string ma)
    {
        var (kg, thung) = SegKg(seg, ma);
        if (kg <= 0) return "";
        if (thung) return KhoLanh.Core.Entry.CongThuc.Num(kg);
        var n = SegGoiThung(seg, ma);
        return n > 0 ? KhoLanh.Core.Entry.CongThuc.Num(Math.Round(kg * n, 4)) : "";
    }
    /// <summary>1.442: giá trị sai các bản trước tự điền (kg của 1 gói) — ô đang đúng số này coi là ô tự điền (được thay), không phải số sửa tay.</summary>
    internal static string SegTlCu(Dictionary<int, Dictionary<string, string>>? seg, string ma)
    {
        var (kg, thung) = SegKg(seg, ma);
        return kg > 0 && !thung && SegGoiThung(seg, ma) > 1 ? KhoLanh.Core.Entry.CongThuc.Num(kg) : "";
    }

    /// <summary>Bảng tra mã → thông tin tự điền (Tên hàng / Size / Trọng lượng) cho Nhập liệu.</summary>
    public static Dictionary<string, EntryRules.Info> Lookup(IEnumerable<Sug> all)
    {
        var d = new Dictionary<string, EntryRules.Info>(StringComparer.Ordinal);
        foreach (var s in all) d.TryAdd(s.Ma, new EntryRules.Info(s.Ten, s.Size, s.Tl, s.TlCu));
        return d;
    }

    /// <summary>Đoạn Size (ký tự 14–17) của mã ≥ 21 ký tự, vd VRHLITNXXXR000050JRA1 → "0050".</summary>
    public static string SizeSeg(string ma) { var m = Gs.MaKey(ma); return m.Length >= 21 ? m.Substring(13, 4) : ""; }

    /// <summary>Tìm gợi ý cho chữ đang gõ (≥ 2 ký tự) — chỉ mã có tồn (<see cref="Sug.CoTon"/>).</summary>
    /// <summary>
    /// 1.207: gõ nhanh "BTP 30" / "TGS 30" / "NL 90" / "BTP" (+ thêm chữ lọc tiếp, vd "BTP 30 MKS"): chữ đầu là tiền tố nhóm có trong nhãn "BTP 50"…
    /// của danh sách → tìm theo nhãn (đầu nhãn khớp; dấu cách cuối = đúng nhãn), từ còn lại lọc theo mã / tên / đặc tính. Không phải kiểu này → null (tìm như cũ).
    /// </summary>
    private static (string Tag, bool Exact, List<string> Con)? TagQuery(IEnumerable<Sug> all, string? text)
    {
        var raw = text ?? "";
        var qs = Gs.Norm(raw).Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Gs.Cmp).Where(w => w.Length > 0).ToList();
        if (qs.Count == 0) return null;
        var m = System.Text.RegularExpressions.Regex.Match(qs[0], @"^([a-z]+)(.*)$");
        if (!m.Success || m.Groups[1].Value.Length < 2) return null;
        var pre = m.Groups[1].Value;
        if (!all.Any(s => s.TagCmp.StartsWith(pre, StringComparison.Ordinal) && System.Text.RegularExpressions.Regex.IsMatch(s.TagCmp, "^" + pre + @"(\d|$)"))) return null;
        var tag = pre; var rest = qs.Skip(1).ToList();
        if (m.Groups[2].Value.Length > 0) { if (!char.IsDigit(m.Groups[2].Value[0])) return null; tag = qs[0]; }
        else if (rest.Count > 0 && char.IsDigit(rest[0][0])) { tag += rest[0]; rest = rest.Skip(1).ToList(); }
        var exact = raw.EndsWith(' ') && tag.Length > pre.Length && rest.Count == 0;
        return (tag, exact, rest);
    }
    private static bool TagHit(Sug s, (string Tag, bool Exact, List<string> Con) q) =>
        s.TagCmp.Length > 0 && (q.Exact ? s.TagCmp == q.Tag : s.TagCmp.StartsWith(q.Tag, StringComparison.Ordinal)) && q.Con.All(w => s.Hay.Contains(w, StringComparison.Ordinal));

    public static List<Sug> Search(IReadOnlyList<Sug> all, string text, int lim = 8)
    {
        // 1.308: ưu tiên mã CÒN TỒN ở Tồn kho An An; không có mã tồn nào khớp thì mới lấy từ Danh mục mã hàng (trước đây mã chỉ có ở danh mục không bao giờ được gợi ý,
        // và gõ kiểu "TGS0030" bị nhánh nhãn "TGS 30" nuốt → trả rỗng cả khi mã có tồn).
        var r = SearchIn(all, text, lim, true);
        return r.Count > 0 ? r : SearchIn(all, text, lim, false);
    }

    private static List<Sug> SearchIn(IReadOnlyList<Sug> all, string text, int lim, bool tonOnly)
    {
        bool Ok(Sug s) => s.CoTon == tonOnly;
        if (TagQuery(all, text) is { } tq && all.Any(s => Ok(s) && TagHit(s, tq)))
            return all.Where(s => Ok(s) && TagHit(s, tq)).OrderByDescending(s => s.Ton > 0).ThenBy(s => s.TagCmp, StringComparer.Ordinal).ThenBy(s => s.Ma, StringComparer.Ordinal).Take(Math.Max(lim, 12)).ToList();
        var words = Gs.Norm(text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Gs.Cmp).Where(w => w.Length > 0).ToList();
        if (words.Sum(w => w.Length) < 2) return new();
        var head = Gs.Norm(Gs.MaKey(text));
        var hits = all.Where(s => Ok(s) && words.All(w => s.Hay.Contains(w, StringComparison.Ordinal))).ToList();
        // gõ đúng 4 chữ số = đoạn Size của mã: có mã đúng size thì chỉ giữ chúng (không kèm 005060, 000500… chỉ chứa chuỗi số đó)
        if (System.Text.RegularExpressions.Regex.IsMatch(head, @"^\d{4}$") && hits.Where(s => SizeSeg(s.Ma) == head).ToList() is { Count: > 0 } exact) hits = exact;
        return hits
            .OrderByDescending(s => Gs.Norm(s.Ma).StartsWith(head, StringComparison.Ordinal))
            .ThenByDescending(s => s.Ton > 0).ThenBy(s => s.Ma, StringComparer.Ordinal).Take(lim).ToList();
    }

    /// <summary>1.187: 1 gợi ý có khớp chữ đang gõ không (cùng luật <see cref="Search"/>: mã còn tồn, mọi từ có trong mã / tên / size / đặc tính) — cho ô tự gợi ý lọc theo từng mục.</summary>
    public static bool Match(Sug s, string? text)
    {
        if (!s.CoTon) return false;
        var words = Gs.Norm(text ?? "").Split(' ', StringSplitOptions.RemoveEmptyEntries).Select(Gs.Cmp).Where(w => w.Length > 0).ToList();
        if (words.Sum(w => w.Length) < 2) return false;
        var head = Gs.Norm(Gs.MaKey(text));
        if (System.Text.RegularExpressions.Regex.IsMatch(head, @"^\d{4}$")) return SizeSeg(s.Ma) == head || s.Hay.Contains(head, StringComparison.Ordinal) && SizeSeg(s.Ma).Length == 0;
        return words.All(w => s.Hay.Contains(w, StringComparison.Ordinal));
    }

    /// <summary>Mã có trong tồn hoặc danh mục không (mã gõ tay lạ → tô vàng nhạt).</summary>
    public static HashSet<string> Known(IEnumerable<Sug> all) => all.Select(s => s.Ma).ToHashSet(StringComparer.Ordinal);
}
