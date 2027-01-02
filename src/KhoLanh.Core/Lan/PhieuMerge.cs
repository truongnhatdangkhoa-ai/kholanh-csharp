using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KhoLanh.Core.TonKho;

namespace KhoLanh.Core.Lan;

/// <summary>
/// 1.510 — gộp cặp «bảng tồn + bảng phiếu xuất» khi hai máy cùng sửa lúc không nối được với nhau.
/// Bảng phiếu của Tồn vị trí / Tồn kho An An / Vị Trí Bột là MỘT ô JSON {slips, seq}: <see cref="SheetMerge"/> chỉ thấy «một dòng bị hai bên sửa» → trùng sửa,
/// Quản trị chọn một bên thì mất phiếu của bên kia dù tồn đã trừ cả hai. Nay:
///  - Phiếu gộp theo mã phiếu; hai phiếu khác nhau trùng số thì phiếu máy con lấy số kế tiếp; cùng phiếu điện thoại (phoneId) chỉ giữ một.
///  - Tồn: bỏ phần trừ của các phiếu máy con ra khỏi bản máy con, gộp phần còn lại theo dòng, rồi trừ đúng các phiếu mà máy chủ chưa có
///    → hai phiếu trừ cùng một dòng thì trừ cả hai, một phiếu điện thoại hai máy cùng nhận thì trừ một lần.
/// Không chắc (hai bên sửa cùng một phiếu, tồn đã nạp lại, dòng không còn) → trùng sửa như trước. PHẢI gộp bảng tồn TRƯỚC bảng phiếu.
/// </summary>
public static class PhieuMerge
{
    /// <summary>Ba bản của bảng phiếu đi cùng bảng tồn + ô thông tin file tồn đang có ở nơi gộp.</summary>
    public sealed record Kem(string? Goc, string? May, string? Chu, string? Meta);
    public sealed record Cap(string Db, string Ton, string Phieu, string Meta);

    private static readonly Cap[] Caps =
    {
        new("ton-vi-tri-an-an", "ViTri", "ViTriPhieuDienThoai", "ViTriMeta"),
        new("ton-kho-an-an", "LoadData", "PhieuXuat", "LoadDataMeta"),
        new("ton-kho-an-an", "ViTriBot", "ViTriBotPhieuDienThoai", "ViTriBotMeta"),
    };
    public static Cap? CuaTon(string db, string sheet) => Caps.FirstOrDefault(c => c.Db == db && c.Ton == sheet);
    public static Cap? CuaPhieu(string db, string sheet) => Caps.FirstOrDefault(c => c.Db == db && c.Phieu == sheet);

    public static SheetMerge.Result Gop(string db, string sheet, string? goc, string? may, string? chu, Kem? kem)
    {
        if (CuaPhieu(db, sheet) is not null) return GopPhieu(goc, may, chu) ?? SheetMerge.ThreeWay(goc, may, chu);
        if (kem is not null && CuaTon(db, sheet) is { } cap && goc is not null && may is not null && chu is not null) return GopTon(cap, goc, may, chu, kem);
        return SheetMerge.ThreeWay(goc, may, chu);
    }

    /// <summary>1.538: bảng phiếu sau khi gộp đúng như <see cref="Gop"/> đã tính vào bảng tồn (null = không theo phiếu).</summary>
    public static string? PhieuSauGop(Kem kem) =>
        GopPhieu(kem.Goc, kem.May, kem.Chu) is { Clean: true } r ? r.Merged : null;

    /// <summary>Phần sửa của máy con có làm đổi tồn không (bảng tồn chờ Quản trị chọn thì bảng phiếu cũng phải chờ).</summary>
    public static bool CoTru(string db, string sheet, string? goc, string? may) =>
        CuaPhieu(db, sheet) is { } cap && Doc(goc) is { } g && Doc(may) is { } m && Tru(cap, g, m).Count > 0;

    // ---------------------------------------------------------------- phiếu

    private static string S(JsonNode? n) => n?.ToString() ?? "";
    private static double N(JsonNode? n) => n is null ? 0 : n is JsonValue v && v.TryGetValue<double>(out var d) ? d
        : double.TryParse(n.ToString(), NumberStyles.Float, CultureInfo.InvariantCulture, out var x) ? x : 0;
    private static bool Giong(JsonNode? a, JsonNode? b) => JsonNode.DeepEquals(a, b);

    /// <summary>Ô JSON {slips:[…]}; bảng trống = chưa có phiếu; không đúng dạng → null.</summary>
    private static JsonObject? Doc(string? json)
    {
        if (json is null) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonArray a) return null;
            if (a.Count == 0) return new JsonObject { ["slips"] = new JsonArray() };
            if (a.Count != 1 || a[0] is not JsonObject r || r.Count != 1 || S(r["data"]) is not { } s || !s.StartsWith(AnAnStore.JsonTag, StringComparison.Ordinal)) return null;
            return JsonNode.Parse(s[AnAnStore.JsonTag.Length..]) is JsonObject o && o["slips"] is JsonArray l && l.All(x => x is JsonObject) ? o : null;
        }
        catch (System.Text.Json.JsonException) { return null; }
    }
    private static List<JsonObject> Ds(JsonObject o) => ((JsonArray)o["slips"]!).Cast<JsonObject>().ToList();
    private static Dictionary<string, JsonObject>? TheoMa(JsonObject o)
    {
        var d = new Dictionary<string, JsonObject>(StringComparer.Ordinal);
        foreach (var s in Ds(o)) if (S(s["id"]) is not { Length: > 0 } id || !d.TryAdd(id, s)) return null;
        return d;
    }

    private static SheetMerge.Result? GopPhieu(string? goc, string? may, string? chu)
    {
        if (Doc(goc) is not { } g || Doc(may) is not { } m || Doc(chu) is not { } t) return null;
        if (Giong(m, t) || Giong(m, g)) return new(true, chu, "máy con không đổi gì thêm");
        if (Giong(t, g)) return new(true, may, "máy chủ không đổi gì");
        var (o, note) = GopPhieu(g, m, t);
        return o is null ? new(false, null, note) : new(true, Giong(o, t) ? chu : AnAnStore.JsonCell(o).ToJsonString(), note);
    }

    private static (JsonObject? Ket, string Note) GopPhieu(JsonObject g, JsonObject m, JsonObject t)
    {
        if (TheoMa(g) is not { } dg || TheoMa(m) is not { } dm || TheoMa(t) is not { } dt) return (null, "phiếu thiếu mã hoặc trùng mã trong cùng một máy");
        var them = new List<JsonObject>(); var thay = new Dictionary<string, JsonObject?>(); var doiSo = 0;
        // phiếu có từ trước: chỉ một bên được đổi / xóa
        foreach (var (id, s) in dg)
        {
            var cm = dm.GetValueOrDefault(id); var ct = dt.GetValueOrDefault(id);
            if (Giong(cm, s) || Giong(cm, ct)) continue;
            if (!Giong(ct, s)) return (null, $"hai bên cùng sửa phiếu {id}");
            thay[id] = cm;
        }
        // phiếu mới của máy con
        var soDt = dt.Values.Select(x => S(x["phoneId"])).Where(x => x.Length > 0).ToHashSet();
        var dung = new HashSet<string>(dg.Keys.Concat(dm.Keys).Concat(dt.Keys), StringComparer.Ordinal);
        var seq = Math.Max(N(m["seq"]), N(t["seq"]));
        foreach (var s in Ds(m))
        {
            var id = S(s["id"]);
            if (dg.ContainsKey(id)) continue;
            if (S(s["phoneId"]) is { Length: > 0 } ph && soDt.Contains(ph)) continue;   // máy chủ đã nhận đúng phiếu điện thoại này
            var ban = (JsonObject)s.DeepClone();
            if (dt.TryGetValue(id, out var c))
            {
                if (Giong(c, s)) continue;
                var moi = SoKe(id, dung); ban["id"] = moi; doiSo++;
                if (Regex.Match(moi, @"^(?:PX|VT|VTB)-(\d+)$") is { Success: true } k) seq = Math.Max(seq, double.Parse(k.Groups[1].Value, CultureInfo.InvariantCulture) + 1);
            }
            them.Add(ban);
        }
        var ds = new JsonArray(them.Select(x => (JsonNode)x).ToArray());
        foreach (var s in Ds(t))
            if (!thay.TryGetValue(S(s["id"]), out var x)) ds.Add(s.DeepClone());
            else if (x is not null) ds.Add(x.DeepClone());
        var o = (JsonObject)t.DeepClone();
        foreach (var k in m.Select(x => x.Key).Union(g.Select(x => x.Key)).Where(k => k is not ("slips" or "seq")).ToList())
        {
            if (Giong(m[k], g[k]) || Giong(m[k], t[k])) continue;
            if (!Giong(t[k], g[k])) return (null, $"hai bên cùng sửa «{k}»");
            if (m.ContainsKey(k)) o[k] = m[k]?.DeepClone(); else o.Remove(k);
        }
        o["slips"] = ds;
        if (m["seq"] is not null || t["seq"] is not null) o["seq"] = seq == Math.Floor(seq) ? JsonValue.Create((long)seq) : JsonValue.Create(seq);
        return (o, $"gộp theo phiếu: thêm {them.Count}, sửa / xóa {thay.Count}" + (doiSo > 0 ? $", đổi số {doiSo} phiếu trùng số" : ""));
    }

    /// <summary>Số phiếu kế tiếp chưa dùng: tăng phần số ở cuối, giữ độ dài (PX-0005 → PX-0006).</summary>
    private static string SoKe(string id, HashSet<string> dung)
    {
        var k = Regex.Match(id, @"\d{1,15}$"); var dau = id[..^k.Length];
        for (var n = k.Success ? long.Parse(k.Value, CultureInfo.InvariantCulture) + 1 : 2; ; n++)
        {
            var moi = (k.Success ? dau : id + "-") + n.ToString(CultureInfo.InvariantCulture).PadLeft(k.Length, '0');
            if (dung.Add(moi)) return moi;
        }
    }

    // ---------------------------------------------------------------- tồn

    /// <summary>Khóa dòng → số đổi của tồn khi danh sách phiếu đi từ <paramref name="tu"/> sang <paramref name="den"/>.</summary>
    private static Dictionary<string, double> Tru(Cap cap, JsonObject tu, JsonObject den, List<JsonObject>? phieuDoi = null)
    {
        var o = new Dictionary<string, double>(StringComparer.Ordinal);
        void Cong(JsonObject s, int dau)
        {
            if (!(s["deducted"] is JsonValue v && v.TryGetValue<bool>(out var b) && b)) return;
            if (cap.Ton == "LoadData" && S(s["kind"]) == "nhap") dau = -dau;   // phiếu nhập kho gửi: cộng vào tồn
            foreach (var l in (s["lines"] as JsonArray ?? new()).OfType<JsonObject>())
            {
                if (l["fileDa"] is JsonValue f && f.TryGetValue<bool>(out var da) && da) continue;   // file tồn đã trừ sẵn
                var k = S(l[cap.Ton == "LoadData" ? "i" : "key"]);
                if (k.Length > 0) o[k] = o.GetValueOrDefault(k) - dau * N(l["qty"]);
            }
        }
        var a = Ds(tu); var c = Ds(den);
        var da = a.GroupBy(s => S(s["id"])).ToDictionary(x => x.Key, x => x.First()); var dc = c.GroupBy(s => S(s["id"])).ToDictionary(x => x.Key, x => x.First());
        foreach (var s in a) if (!Giong(dc.GetValueOrDefault(S(s["id"])), s)) { Cong(s, -1); phieuDoi?.Add(s); }
        foreach (var s in c) if (!Giong(da.GetValueOrDefault(S(s["id"])), s)) { Cong(s, +1); phieuDoi?.Add(s); }
        foreach (var k in o.Where(x => Math.Abs(x.Value) < 1e-9).Select(x => x.Key).ToList()) o.Remove(k);
        return o;
    }

    private static List<string> Khoa(Cap cap, List<JsonObject> rows) => cap.Ton switch
    {
        "LoadData" => rows.Select((_, i) => i.ToString(CultureInfo.InvariantCulture)).ToList(),
        "ViTriBot" => SoKho.VtbService.KeysOfStored(rows),
        _ => PhoneSync.PhoneSyncService.VtKeys(rows),
    };
    private static List<JsonObject>? Dong(string json) => JsonNode.Parse(json) is JsonArray a && a.All(x => x is JsonObject) ? a.Cast<JsonObject>().ToList() : null;
    private static string Json(List<JsonObject> rows) => new JsonArray(rows.Select(r => (JsonNode)r.DeepClone()).ToArray()).ToJsonString();
    private static double Tron(double v) => Math.Round(v, 6, MidpointRounding.AwayFromZero);

    private static SheetMerge.Result GopTon(Cap cap, string goc, string may, string chu, Kem kem)
    {
        SheetMerge.Result Thoi(string note) => new(false, null, note);
        if (Doc(kem.Goc) is not { } pg || Doc(kem.May) is not { } pm || Doc(kem.Chu) is not { } pt) return SheetMerge.ThreeWay(goc, may, chu);
        var truMay = Tru(cap, pg, pm);
        if (truMay.Count == 0) return SheetMerge.ThreeWay(goc, may, chu);
        var (ket, note) = GopPhieu(pg, pm, pt);
        if (ket is null) return Thoi(note);
        var doi = new List<JsonObject>(); var truThem = Tru(cap, pt, ket, doi);

        var meta = MoMeta(kem.Meta);
        var cot = cap.Ton switch { "LoadData" => CotTon(meta), "ViTriBot" => "SL", _ => "SL Tồn" };
        if (cot is null || Dong(goc) is not { } g || Dong(may) is not { } m) return Thoi("không đọc được bảng tồn");
        if (truThem.Count > 0 && doi.Any(s => KhacDot(cap, s, meta))) return Thoi("tồn trên máy chủ đã nạp lại sau khi máy con lập phiếu");

        // bản máy con khi chưa tính phiếu
        var kg = Chi(Khoa(cap, g)); var km = Chi(Khoa(cap, m));
        foreach (var (k, v) in truMay)
        {
            if (!km.TryGetValue(k, out var i)) { if (kg.ContainsKey(k)) return Thoi("dòng tồn của phiếu không còn trên máy con"); continue; }
            var x = Tron(N(m[i][cot]) - v);
            m[i][cot] = kg.TryGetValue(k, out var ig) && Math.Abs(N(g[ig][cot]) - x) < 1e-6 ? g[ig][cot]?.DeepClone() : JsonValue.Create(x);
        }
        var r = SheetMerge.ThreeWay(goc, Json(m), chu);
        if (!r.Clean || r.Merged is null || Dong(r.Merged) is not { } kq) return r.Clean ? Thoi("bảng tồn đã bị xóa") : r;
        if (truThem.Count == 0) return r with { Note = "máy chủ đã trừ sẵn các phiếu này" };

        var lk = Khoa(cap, kq); var kk = Chi(lk); var lg = Khoa(cap, g);
        foreach (var (k, v) in truThem)
        {
            if (!kk.TryGetValue(k, out var i)) { if (km.ContainsKey(k)) return Thoi("dòng tồn của phiếu không còn trên máy chủ"); continue; }
            // khóa tính theo thứ tự dòng: dòng phải đúng là dòng lúc lập phiếu
            if (cap.Ton == "LoadData" ? kq.Count != g.Count || !CungDong(kq[i], g[i], cot) : kg.ContainsKey(k) && SoTrung(lk, k) != SoTrung(lg, k)) return Thoi("thứ tự dòng tồn đã đổi");
            kq[i][cot] = JsonValue.Create(Tron(N(kq[i][cot]) + v));
        }
        return new(true, Json(kq), $"trừ thêm theo phiếu: {truThem.Count} dòng tồn");
    }

    private static Dictionary<string, int> Chi(List<string> khoa)
    {
        var d = new Dictionary<string, int>(StringComparer.Ordinal);
        for (var i = 0; i < khoa.Count; i++) if (khoa[i].Length > 0) d.TryAdd(khoa[i], i);
        return d;
    }
    private static int SoTrung(List<string> khoa, string k) { var dau = k[..(k.LastIndexOf('#') + 1)]; return khoa.Count(x => x.StartsWith(dau, StringComparison.Ordinal)); }
    private static bool CungDong(JsonObject a, JsonObject b, string bo) => a.Count == b.Count && a.All(p => p.Key == bo || Giong(p.Value, b[p.Key]));

    private static JsonObject? MoMeta(string? json)
    {
        try { return json is not null && JsonNode.Parse(json) is JsonArray { Count: > 0 } a && S(a[0]?["data"]) is { } s && s.StartsWith(AnAnStore.JsonTag, StringComparison.Ordinal) ? JsonNode.Parse(s[AnAnStore.JsonTag.Length..]) as JsonObject : null; }
        catch (System.Text.Json.JsonException) { return null; }
    }
    private static string? CotTon(JsonObject? meta)
    {
        var i = (meta?["headers"] as JsonArray)?.Select(S).ToList().FindIndex(h => JsText.Fuzzy(h) == JsText.Fuzzy("Tồn cuối")) ?? -1;
        return i < 0 ? null : "c" + i;
    }
    /// <summary>Phiếu thuộc đợt nạp tồn khác với tồn đang có (Tồn kho An An không ghi đợt trên phiếu — đã có kiểm dòng).</summary>
    private static bool KhacDot(Cap cap, JsonObject s, JsonObject? meta)
    {
        if (cap.Ton == "LoadData" || meta is null) return false;
        bool Lech(string f, JsonNode? dot) => s[f] is { } l && dot is not null && Math.Abs(N(l) - N(dot)) > 0.5;
        if (cap.Ton == "ViTri") return Lech("loadAt", meta["importedAt"]);
        var dong = (s["lines"] as JsonArray ?? new()).Select(l => S(l?["key"]).StartsWith("X:", StringComparison.Ordinal)).ToList();
        return (dong.Contains(false) && Lech("loadAt", meta["importedAt"])) || (dong.Contains(true) && Lech("loadAtX", meta["excel"]?["importedAt"]));
    }
}
