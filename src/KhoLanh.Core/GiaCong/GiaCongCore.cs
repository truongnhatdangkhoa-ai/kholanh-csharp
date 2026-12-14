using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.TimNhanh;

namespace KhoLanh.Core.GiaCong;

/// <summary>
/// 1 dòng trong danh sách theo dõi của Gia công (1.403): Loai = nl (nguyên liệu gia công) · tp (thành phẩm lên lại).
/// Chỉ lưu KHÓA dòng tồn An An (mã · đặc tính · hợp đồng) + tên / size để hiện khi tồn đã hết. Số tồn luôn đọc từ Tồn kho An An hiện tại.
/// Thành phẩm thêm: Lsx (mặc định = Hợp đồng), Tinh (có tính vào định mức), Kien / Kg = số tồn lúc gắn (TP sẽ xuất khẩu làm tồn giảm nên phải chụp lại).
/// </summary>
public sealed class GcItem
{
    public string Id = "", Loai = GiaCongCore.Nl, Ma = "", Dt = "", Hd = "", Ten = "", Size = "", Lsx = "", Nguoi = "", Luc = "";
    public bool Tinh = true;
    public double Kien, Kg;
    public string Key => GiaCongCore.KeyOf(Ma, Dt, Hd);
    public GcItem Clone() => (GcItem)MemberwiseClone();
}

/// <summary>1 lần xuất nguyên liệu (1 dòng nhật ký): ngày · LSX · dòng nguyên liệu · kiện / kg.</summary>
public sealed class GcXuat
{
    public string Id = "", Ngay = "", Lsx = "", Ma = "", Dt = "", Hd = "", Ten = "", Size = "", Nguoi = "", Luc = "";
    public double Kien, Kg;
    public string Key => GiaCongCore.KeyOf(Ma, Dt, Hd);
}

/// <summary>Tồn An An hiện tại của 1 khóa (cộng mọi vị trí). Tl = kg / kiện (0 = chưa biết).</summary>
public sealed record GcLive(string Ma, string Ten, string Size, string Dt, string Hd, string Vt, double Kien, double Kg)
{
    public double Tl => Kien > 0 && Kg > 0 ? Math.Round(Kg / Kien, 4) : 0;
    public string Key => GiaCongCore.KeyOf(Ma, Dt, Hd);
}

/// <summary>Định mức 1 LSX: NL đã xuất ÷ TP lên lại (đã tích). Chỉ để theo dõi, không cảnh báo.</summary>
public sealed record GcDm(string Lsx, string NgayTu, string NgayDen, int LanXuat, double NlKg, double TpKg)
{
    public double? DinhMuc => TpKg > 1e-6 && NlKg > 1e-6 ? Math.Round(NlKg / TpKg, 4) : null;
    public double? ThuHoi => TpKg > 1e-6 && NlKg > 1e-6 ? Math.Round(TpKg / NlKg * 100, 2) : null;
    public double? HaoHut => TpKg > 1e-6 && NlKg > 1e-6 ? Math.Round((1 - TpKg / NlKg) * 100, 2) : null;
}

/// <summary>
/// LÕI MODULE GIA CÔNG RÚT GỌN (1.403, theo mẫu người dùng duyệt 10/12/2026) — hàm thuần. Gia công là SỔ THEO DÕI riêng trên Tồn kho An An:
/// danh sách nguyên liệu / thành phẩm người dùng chọn từ tồn An An (không giữ tồn riêng, không trừ tồn An An) · nhật ký xuất nguyên liệu (ngày, LSX, kiện, kg) ·
/// định mức theo LSX = kg NL đã xuất ÷ kg TP lên lại (chỉ hiện %). Database "gia-cong": DanhSach + XuatNL (SoCai / DinhMuc của bản 1.395–1.402 giữ nguyên, không dùng).
/// </summary>
public static class GiaCongCore
{
    public const string Db = "gia-cong", SList = "DanhSach", SXuat = "XuatNL";
    /// <summary>1.423: database của Gia công 3 tab Nhập · Xuất · Tồn (trang kiểu Kiểm kê + sổ xuất, cùng lõi <see cref="Entry.EntryService"/>). «gia-cong» (1.403) giữ nguyên, không hiện.</summary>
    public const string DbNxt = "gia-cong-nxt";
    public const string Nl = "nl", Tp = "tp";
    private const double Eps = 1e-6;
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

    public static string S(JsonNode? n) => n is null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : n.ToString().Trim();
    public static double Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : ParseNum(S(n)) ?? 0;
    public static bool Bool(JsonNode? n, bool def) => n is JsonValue v && v.TryGetValue<bool>(out var b) ? b : S(n) switch { "" => def, "0" or "false" => false, _ => true };

    /// <summary>Số gõ tay (dùng chung cách đọc số của NXT Bột/Sốt).</summary>
    public static double? ParseNum(string? s0) => SoKho.SoKhoCore.ParseNum(s0) is { } d && double.IsFinite(d) ? d : null;

    /// <summary>Ngày → yyyy-MM-dd (nhận dd/MM/yyyy, d/M/yyyy, yyyy-MM-dd).</summary>
    public static string ParseDate(string? s0)
    {
        var s = (s0 ?? "").Trim(); if (s.Length == 0) return "";
        if (DateTime.TryParseExact(s, new[] { "yyyy-MM-dd", "d/M/yyyy", "dd/MM/yyyy", "d/M/yy", "d-M-yyyy", "d.M.yyyy" }, Ic, DateTimeStyles.None, out var d)) return d.ToString("yyyy-MM-dd", Ic);
        return s.Length >= 10 && DateTime.TryParse(s[..10], Ic, DateTimeStyles.None, out d) ? d.ToString("yyyy-MM-dd", Ic) : "";
    }
    public static string Dmy(string iso) { var p = (iso ?? "").Split('-'); return p.Length == 3 ? $"{p[2]}/{p[1]}/{p[0]}" : iso ?? ""; }
    public static string Pct(double? v) => v is { } x ? x.ToString("0.0", Ic) + "%" : "";

    private static long _seq;
    public static string NewId() => "gc" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("x") + (Interlocked.Increment(ref _seq) % 4096).ToString("x3") + Guid.NewGuid().ToString("N")[..4];

    /// <summary>Khóa dòng tồn: mã (gọn như Tìm nhanh) · đặc tính · hợp đồng — không phân biệt hoa thường / khoảng trắng thừa. Không theo vị trí (hàng đổi chỗ vẫn khớp).</summary>
    public static string KeyOf(string? ma, string? dt, string? hd) => Gs.MaKey(ma) + "\u0001" + Low(dt) + "\u0001" + Low(hd);
    private static string Low(string? s) => System.Text.RegularExpressions.Regex.Replace((s ?? "").Trim(), @"\s+", " ").ToLowerInvariant();

    // ------------------------------------------------------------------ lưu trữ

    public static GcItem ItemFrom(JsonObject o) => new()
    {
        Id = S(o["id"]), Loai = S(o["loai"]) == Tp ? Tp : Nl, Ma = S(o["ma"]), Dt = S(o["dt"]), Hd = S(o["hd"]), Ten = S(o["ten"]), Size = S(o["size"]),
        Lsx = S(o["lsx"]), Tinh = Bool(o["tinh"], true), Kien = Num(o["kien"]), Kg = Num(o["kg"]), Nguoi = S(o["nguoi"]), Luc = S(o["luc"]),
    };
    public static JsonObject ToStore(GcItem i) => new()
    {
        ["id"] = i.Id, ["loai"] = i.Loai, ["ma"] = i.Ma, ["dt"] = i.Dt, ["hd"] = i.Hd, ["ten"] = i.Ten, ["size"] = i.Size,
        ["lsx"] = i.Lsx, ["tinh"] = i.Tinh, ["kien"] = i.Kien, ["kg"] = i.Kg, ["nguoi"] = i.Nguoi, ["luc"] = i.Luc,
    };
    public static GcXuat XuatFrom(JsonObject o) => new()
    {
        Id = S(o["id"]), Ngay = ParseDate(S(o["ngay"])), Lsx = S(o["lsx"]), Ma = S(o["ma"]), Dt = S(o["dt"]), Hd = S(o["hd"]), Ten = S(o["ten"]), Size = S(o["size"]),
        Kien = Num(o["kien"]), Kg = Num(o["kg"]), Nguoi = S(o["nguoi"]), Luc = S(o["luc"]),
    };
    public static JsonObject ToStore(GcXuat x) => new()
    {
        ["id"] = x.Id, ["ngay"] = x.Ngay, ["lsx"] = x.Lsx, ["ma"] = x.Ma, ["dt"] = x.Dt, ["hd"] = x.Hd, ["ten"] = x.Ten, ["size"] = x.Size,
        ["kien"] = x.Kien, ["kg"] = x.Kg, ["nguoi"] = x.Nguoi, ["luc"] = x.Luc,
    };

    // ------------------------------------------------------------------ tồn An An hiện tại

    /// <summary>Gom nguồn tồn An An (Tồn vị trí + Load Data, xem <see cref="GcNguon"/>) theo khóa mã · đặc tính · hợp đồng: cộng kiện / kg mọi vị trí, vị trí nối bằng «, ».
    /// Dòng chỉ có ở Danh mục mã hàng (không tồn) bị bỏ.</summary>
    public static Dictionary<string, GcLive> Live(IEnumerable<GcSrc> src)
    {
        var o = new Dictionary<string, GcLive>(StringComparer.Ordinal);
        foreach (var g in src.Where(s => s.CoTon).GroupBy(s => KeyOf(s.Ma, s.Dt, s.Hd)))
        {
            string First(Func<GcSrc, string> f) => g.Select(f).FirstOrDefault(x => x.Length > 0) ?? "";
            var vts = g.Select(s => s.Vt).Where(v => v.Length > 0).Distinct(StringComparer.OrdinalIgnoreCase).OrderBy(v => v, StringComparer.Ordinal).ToList();
            o[g.Key] = new GcLive(g.First().Ma, First(s => s.Ten), First(s => s.Size), g.First().Dt, g.First().Hd, string.Join(", ", vts),
                R(g.Sum(s => s.Ton)), R(g.Sum(s => s.Kg)));
        }
        return o;
    }

    /// <summary>Dòng theo dõi mới từ 1 dòng tồn An An. Thành phẩm: LSX = Hợp đồng, kiện / kg = tồn lúc gắn.</summary>
    public static GcItem ItemOf(GcLive l, string loai) => new()
    {
        Loai = loai, Ma = l.Ma, Dt = l.Dt, Hd = l.Hd, Ten = l.Ten, Size = l.Size, Lsx = loai == Tp ? l.Hd : "", Tinh = true,
        Kien = loai == Tp ? l.Kien : 0, Kg = loai == Tp ? l.Kg : 0,
    };

    /// <summary>Bỏ dòng trùng khóa (với danh sách cùng loại đã có và trong chính đợt thêm).</summary>
    public static List<GcItem> NewOnly(IEnumerable<GcItem> have, IEnumerable<GcItem> add)
    {
        var seen = have.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        return add.Where(i => seen.Add(i.Key)).ToList();
    }

    /// <summary>
    /// Dán danh sách từ Excel: mỗi dòng «mã» hoặc «mã [tab] hợp đồng» (thêm cột thứ 3 = đặc tính nếu cần). Mã khớp ĐÚNG (gọn như Tìm nhanh) với tồn An An;
    /// có hợp đồng / đặc tính thì chỉ lấy dòng khớp. Mã không thấy → trả riêng, không đoán. Dòng tiêu đề «Mã hàng» bị bỏ.
    /// </summary>
    public static (List<GcLive> Found, List<string> Missing) ParsePaste(string? text, IReadOnlyDictionary<string, GcLive> live)
    {
        var found = new List<GcLive>(); var miss = new List<string>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        var byMa = live.Values.GroupBy(l => Gs.MaKey(l.Ma)).ToDictionary(g => g.Key, g => g.ToList(), StringComparer.Ordinal);
        foreach (var raw in (text ?? "").Replace("\r", "").Split('\n'))
        {
            var cells = raw.Split('\t').Select(c => c.Trim()).ToArray();
            var ma = cells.Length > 0 ? cells[0] : ""; if (ma.Length == 0) continue;
            if (Gs.Norm(ma).StartsWith("ma", StringComparison.Ordinal) && Gs.Norm(ma).Contains("hang", StringComparison.Ordinal)) continue;
            string hd = cells.Length > 1 ? Low(cells[1]) : "", dt = cells.Length > 2 ? Low(cells[2]) : "";
            var hits = (byMa.GetValueOrDefault(Gs.MaKey(ma)) ?? new()).Where(l => (hd.Length == 0 || Low(l.Hd) == hd) && (dt.Length == 0 || Low(l.Dt) == dt)).ToList();
            if (hits.Count == 0) { miss.Add(cells.Length > 1 && cells[1].Length > 0 ? ma + " · " + cells[1] : ma); continue; }
            foreach (var h in hits) if (seen.Add(h.Key)) found.Add(h);
        }
        return (found, miss);
    }

    /// <summary>Đề xuất thành phẩm: dòng tồn An An có Hợp đồng trùng 1 LSX đã xuất nguyên liệu, chưa có trong danh sách NL / TP.</summary>
    public static List<GcLive> GoiYTp(IReadOnlyDictionary<string, GcLive> live, IEnumerable<GcXuat> xuat, IEnumerable<GcItem> items)
    {
        var lsx = xuat.Select(x => Low(x.Lsx)).Where(x => x.Length > 0).ToHashSet(StringComparer.Ordinal);
        var have = items.Select(i => i.Key).ToHashSet(StringComparer.Ordinal);
        return live.Values.Where(l => lsx.Contains(Low(l.Hd)) && !have.Contains(l.Key))
            .OrderBy(l => l.Hd, StringComparer.Ordinal).ThenBy(l => l.Ma, StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ xuất

    /// <summary>Kg của k kiện: theo kg / kiện của tồn An An; xuất hết = đúng kg tồn.</summary>
    public static double KgOf(GcLive? l, double kien) => l is null || l.Kien <= Eps ? 0 : Math.Abs(kien - l.Kien) < Eps ? l.Kg : R(l.Tl * kien);

    /// <summary>Kg đã xuất (nhật ký) theo khóa dòng nguyên liệu.</summary>
    public static Dictionary<string, (double Kien, double Kg)> DaXuat(IEnumerable<GcXuat> xuat) =>
        xuat.GroupBy(x => x.Key).ToDictionary(g => g.Key, g => (R(g.Sum(x => x.Kien)), R(g.Sum(x => x.Kg))), StringComparer.Ordinal);

    /// <summary>Lỗi chặn ghi xuất: thiếu ngày / LSX, số âm, dòng không có kiện. Không chặn vượt tồn (Gia công chỉ theo dõi), chỉ báo ở giao diện.</summary>
    public static List<string> Check(IList<GcXuat> draft)
    {
        var e = new List<string>();
        if (draft.Count == 0) { e.Add("Chưa gõ số kiện xuất ở dòng nào."); return e; }
        if (draft.Any(x => x.Ngay.Length != 10)) e.Add("Ngày xuất không hợp lệ.");
        if (draft.Any(x => x.Lsx.Trim().Length == 0)) e.Add("Chưa ghi LSX (xuất nguyên liệu làm hàng cho LSX nào).");
        foreach (var x in draft) if (x.Kien <= Eps || x.Kg < -Eps) e.Add($"{x.Ma}: số kiện / kg không hợp lệ.");
        return e;
    }

    // ------------------------------------------------------------------ định mức

    /// <summary>Định mức theo LSX: NL = kg đã xuất ghi LSX đó; TP = kg các dòng thành phẩm có LSX đó và đang tích «tính». LSX so không phân biệt hoa thường.</summary>
    public static List<GcDm> DinhMuc(IEnumerable<GcXuat> xuat, IEnumerable<GcItem> items)
    {
        var xs = xuat.Where(x => x.Lsx.Trim().Length > 0).ToList();
        var tps = items.Where(i => i.Loai == Tp && i.Lsx.Trim().Length > 0).ToList();
        var name = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var x in xs) name.TryAdd(Low(x.Lsx), x.Lsx.Trim());
        foreach (var t in tps) name.TryAdd(Low(t.Lsx), t.Lsx.Trim());
        return name.Select(kv =>
        {
            var g = xs.Where(x => Low(x.Lsx) == kv.Key).ToList(); var ds = g.Select(x => x.Ngay).Where(d => d.Length > 0).OrderBy(d => d, StringComparer.Ordinal).ToList();
            var tp = tps.Where(t => t.Tinh && Low(t.Lsx) == kv.Key).Sum(t => t.Kg);
            return new GcDm(kv.Value, ds.FirstOrDefault() ?? "", ds.LastOrDefault() ?? "", g.Select(x => (x.Ngay, x.Luc)).Distinct().Count(), R(g.Sum(x => x.Kg)), R(tp));
        }).OrderByDescending(d => d.NgayDen, StringComparer.Ordinal).ThenBy(d => d.Lsx, StringComparer.Ordinal).ToList();
    }

    public static bool SameLsx(string? a, string? b) => Low(a) == Low(b);

    private static double R(double v) => Math.Round(v, 4);
}
