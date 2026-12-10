using System.Globalization;
using System.Text.Json.Nodes;

namespace KhoLanh.Core.GiaCong;

/// <summary>Một dòng sổ Gia công. Loai: nhap (nhập nguyên liệu) · xuat (xả nguyên liệu ra làm hàng) · nhaptp (lên lại thành phẩm) · xuatkhau.</summary>
public sealed class GcLine
{
    public string Id = "", Loai = "nhap", So = "", Ngay = "", Nguon = "", ChungTu = "", Lsx = "", Ma = "", ViTri = "", Cont = "", GhiChu = "", Nguoi = "", Luc = "";
    /// <summary>1.402: Tên hàng · Đặc tính · Hợp đồng — lấy từ tồn kho An An (Tồn vị trí / Load Data) khi gõ / chọn mã.</summary>
    public string Ten = "", Dt = "", Hd = "";
    public double Kien, Net;
    public GcLine Clone() => (GcLine)MemberwiseClone();
}

/// <summary>Tồn theo (mã · vị trí · đặc tính · hợp đồng) — nguyên liệu; hoặc thêm LSX — thành phẩm. Ten = tên hàng (dòng đầu có chữ).</summary>
public sealed record GcTon(string Lsx, string Ma, string ViTri, string ChungTu, double Kien, double Net, string Ten = "", string Dt = "", string Hd = "");
public sealed record GcNgay(string Ngay, double Dau, double Nhap, double Xuat, double Cuoi);
public sealed record GcPhieu(string Loai, string So, string Ngay, List<GcLine> Lines)
{
    public double Kien => Lines.Sum(l => l.Kien);
    public double Net => Lines.Sum(l => l.Net);
    public string Key => Loai + "\u0001" + So;
}
/// <summary>Định mức của 1 LSX (hoặc 1 mặt hàng): NL đã xả ÷ TP đã lên lại, so với định mức chuẩn.</summary>
public sealed record GcDm(string Key, string Phu, double NlXa, double TpLen, double? DmThucTe, double? DmChuan, double? HhThucTe, double? HhChuan)
{
    public double? Chenh => HhThucTe is { } a && HhChuan is { } b ? a - b : null;
}

/// <summary>
/// LÕI MODULE GIA CÔNG (1.395) — hàm thuần, không đọc / ghi đĩa. 5 bước: Nhập nguyên liệu (nội địa / nhập khẩu) › Xuất = xả nguyên liệu ra làm hàng
/// (ghi LSX) › Nhập TP = lên lại thành phẩm (theo LSX) › Xuất khẩu; Định mức theo LSX = kg NL đã xả ÷ kg TP đã lên lại (chỉ hiện %, không cảnh báo).
/// Mọi phiếu là dòng trong 1 sổ (database "gia-cong", sheet "SoCai"); tồn tính từ sổ.
/// </summary>
public static class GiaCongCore
{
    public const string Db = "gia-cong", SLedger = "SoCai", SNorms = "DinhMuc";
    public const string Nhap = "nhap", Xuat = "xuat", NhapTp = "nhaptp", XuatKhau = "xuatkhau";
    public static readonly string[] Loais = { Nhap, Xuat, NhapTp, XuatKhau };
    public static readonly Dictionary<string, string> LoaiTen = new() { [Nhap] = "Nhập nguyên liệu", [Xuat] = "Xuất (xả nguyên liệu)", [NhapTp] = "Nhập thành phẩm", [XuatKhau] = "Xuất khẩu" };
    public static readonly Dictionary<string, string> Prefix = new() { [Nhap] = "NNL", [Xuat] = "XNL", [NhapTp] = "NTP", [XuatKhau] = "XK" };
    public static readonly string[] Nguons = { "Nhập khẩu", "Nội địa" };
    private const double Eps = 1e-6;
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;

    public static string S(JsonNode? n) => n is null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s.Trim() : n.ToString().Trim();
    public static double Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? d : ParseNum(S(n)) ?? 0;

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

    public static GcLine FromStore(JsonObject o) => new()
    {
        Id = S(o["id"]), Loai = S(o["loai"]) is { Length: > 0 } l ? l : Nhap, So = S(o["so"]), Ngay = ParseDate(S(o["ngay"])), Nguon = S(o["nguon"]), ChungTu = S(o["chungTu"]),
        Lsx = S(o["lsx"]), Ma = S(o["ma"]), ViTri = S(o["viTri"]), Cont = S(o["cont"]), GhiChu = S(o["ghiChu"]), Nguoi = S(o["nguoi"]), Luc = S(o["luc"]),
        Ten = S(o["ten"]), Dt = S(o["dt"]), Hd = S(o["hd"]),
        Kien = Num(o["kien"]), Net = Num(o["net"]),
    };
    public static JsonObject ToStore(GcLine l) => new()
    {
        ["id"] = l.Id, ["loai"] = l.Loai, ["so"] = l.So, ["ngay"] = l.Ngay, ["nguon"] = l.Nguon, ["chungTu"] = l.ChungTu, ["lsx"] = l.Lsx, ["ma"] = l.Ma,
        ["viTri"] = l.ViTri, ["ten"] = l.Ten, ["dt"] = l.Dt, ["hd"] = l.Hd, ["kien"] = l.Kien, ["net"] = l.Net, ["cont"] = l.Cont, ["ghiChu"] = l.GhiChu, ["nguoi"] = l.Nguoi, ["luc"] = l.Luc,
    };

    // ------------------------------------------------------------------ phiếu

    public static List<GcPhieu> Phieus(IEnumerable<GcLine> lines, string? loai = null) =>
        lines.Where(l => loai is null || l.Loai == loai).GroupBy(l => (l.Loai, l.So))
            .Select(g => new GcPhieu(g.Key.Loai, g.Key.So, g.Min(x => x.Ngay) ?? "", g.ToList()))
            .OrderByDescending(p => p.Ngay, StringComparer.Ordinal).ThenByDescending(p => p.So, StringComparer.Ordinal).ToList();

    /// <summary>Số phiếu kế tiếp: tiền tố-yyMM-nnn (đếm tiếp trong tháng của ngày phiếu).</summary>
    public static string NextSo(IEnumerable<GcLine> lines, string loai, string ngayIso)
    {
        var ym = ngayIso.Length >= 7 ? ngayIso[2..4] + ngayIso[5..7] : DateTime.Today.ToString("yyMM", Ic);
        var pre = Prefix[loai] + "-" + ym + "-";
        var max = lines.Where(l => l.So.StartsWith(pre, StringComparison.Ordinal)).Select(l => int.TryParse(l.So[pre.Length..], out var n) ? n : 0).DefaultIfEmpty(0).Max();
        return pre + (max + 1).ToString("000");
    }

    // ------------------------------------------------------------------ tồn

    /// <summary>Khóa tồn của 1 dòng: (LSX nếu thành phẩm) · mã · vị trí · đặc tính · hợp đồng.</summary>
    public static (string Lsx, string Ma, string ViTri, string Dt, string Hd) TonKey(GcLine l, bool tp) => (tp ? l.Lsx : "", l.Ma, l.ViTri, l.Dt, l.Hd);
    public static bool SameTon(GcLine l, GcTon t, bool tp) => l.Ma == t.Ma && l.ViTri == t.ViTri && l.Dt == t.Dt && l.Hd == t.Hd && (!tp || l.Lsx == t.Lsx);

    /// <summary>Tồn nguyên liệu theo (mã · vị trí · đặc tính · hợp đồng): nhập − xuất (xả). Kiện / net âm vẫn trả về (để thấy lệch).</summary>
    public static List<GcTon> TonNl(IEnumerable<GcLine> lines, string? upTo = null) => Ton(lines, false, upTo);

    /// <summary>Tồn thành phẩm theo (LSX · mã · vị trí · đặc tính · hợp đồng): nhập TP − xuất khẩu.</summary>
    public static List<GcTon> TonTp(IEnumerable<GcLine> lines, string? upTo = null) => Ton(lines, true, upTo);

    private static List<GcTon> Ton(IEnumerable<GcLine> lines, bool tp, string? upTo)
    {
        string inL = tp ? NhapTp : Nhap, outL = tp ? XuatKhau : Xuat;
        var m = new Dictionary<(string, string, string, string, string), (double K, double N, SortedSet<string> Ct, string Ten)>();
        foreach (var l in lines)
        {
            if (upTo is not null && string.CompareOrdinal(l.Ngay, upTo) > 0) continue;
            var sign = l.Loai == inL ? 1 : l.Loai == outL ? -1 : 0; if (sign == 0) continue;
            var k = TonKey(l, tp); var r = m.TryGetValue(k, out var x) ? x : (0, 0, new SortedSet<string>(StringComparer.Ordinal), "");
            if (!tp && sign > 0 && l.ChungTu.Length > 0) r.Ct.Add(l.ChungTu);
            m[k] = (r.K + sign * l.Kien, r.N + sign * l.Net, r.Ct, r.Ten.Length > 0 ? r.Ten : l.Ten);
        }
        return m.Where(kv => Math.Abs(kv.Value.K) > Eps || Math.Abs(kv.Value.N) > Eps)
            .Select(kv => new GcTon(kv.Key.Item1, kv.Key.Item2, kv.Key.Item3, string.Join(", ", kv.Value.Ct), R(kv.Value.K), R(kv.Value.N), kv.Value.Ten, kv.Key.Item4, kv.Key.Item5))
            .OrderBy(t => t.Lsx, StringComparer.Ordinal).ThenBy(t => t.Ma, StringComparer.Ordinal).ThenBy(t => t.ViTri, StringComparer.Ordinal)
            .ThenBy(t => t.Dt, StringComparer.Ordinal).ThenBy(t => t.Hd, StringComparer.Ordinal).ToList();
    }

    /// <summary>Tồn theo từng ngày (kg net) của nguyên liệu (tp = false) hoặc thành phẩm. key = mã NL (nguyên liệu) / LSX (thành phẩm), rỗng = tất cả.</summary>
    public static List<GcNgay> TonTheoNgay(IEnumerable<GcLine> lines, bool tp, string key, string from, string to, bool caNgayTrong = false)
    {
        string inL = tp ? NhapTp : Nhap, outL = tp ? XuatKhau : Xuat;
        var ev = lines.Where(l => (l.Loai == inL || l.Loai == outL) && l.Ngay.Length == 10 && (key.Length == 0 || (tp ? l.Lsx : l.Ma) == key)).ToList();
        var o = new List<GcNgay>(); if (ev.Count == 0) return o;
        double ton = 0;
        foreach (var l in ev.Where(l => string.CompareOrdinal(l.Ngay, from) < 0)) ton += l.Loai == inL ? l.Net : -l.Net;
        var by = ev.Where(l => string.CompareOrdinal(l.Ngay, from) >= 0 && string.CompareOrdinal(l.Ngay, to) <= 0).GroupBy(l => l.Ngay)
            .ToDictionary(g => g.Key, g => (N: g.Where(x => x.Loai == inL).Sum(x => x.Net), X: g.Where(x => x.Loai == outL).Sum(x => x.Net)));
        if (!DateTime.TryParseExact(from, "yyyy-MM-dd", Ic, DateTimeStyles.None, out var d)) d = DateTime.ParseExact(ev.Min(l => l.Ngay)!, "yyyy-MM-dd", Ic);
        var first = ev.Min(l => l.Ngay)!; if (string.CompareOrdinal(first, d.ToString("yyyy-MM-dd", Ic)) > 0) d = DateTime.ParseExact(first, "yyyy-MM-dd", Ic);
        var end = DateTime.ParseExact(to, "yyyy-MM-dd", Ic);
        for (var n = 0; d <= end && n < 3700; d = d.AddDays(1), n++)
        {
            var k = d.ToString("yyyy-MM-dd", Ic); var r = by.GetValueOrDefault(k); var dau = ton; ton = R(ton + r.N - r.X);
            if (caNgayTrong || Math.Abs(r.N) > Eps || Math.Abs(r.X) > Eps) o.Add(new GcNgay(k, R(dau), R(r.N), R(r.X), ton));
        }
        return o;
    }

    // ------------------------------------------------------------------ định mức

    /// <summary>Định mức theo LSX (theoMatHang = false) hoặc theo mặt hàng thành phẩm. chuan: LSX → định mức chuẩn (kg NL / kg TP).
    /// Thực tế = NL đã xả ÷ TP đã lên lại; hao hụt = 1 − TP ÷ NL. Theo mặt hàng: chuẩn = bình quân theo kg TP của các LSX.</summary>
    public static List<GcDm> DinhMuc(IEnumerable<GcLine> lines, IReadOnlyDictionary<string, double> chuan, bool theoMatHang = false, string from = "", string to = "9999-12-31")
    {
        var ls = lines.Where(l => l.Lsx.Length > 0 && (l.Loai == Xuat || l.Loai == NhapTp) && string.CompareOrdinal(l.Ngay, from) >= 0 && string.CompareOrdinal(l.Ngay, to) <= 0).ToList();
        var maOf = ls.Where(l => l.Loai == NhapTp && l.Ma.Length > 0).GroupBy(l => l.Lsx).ToDictionary(g => g.Key, g => g.First().Ma);
        string KeyOf(GcLine l) => theoMatHang ? maOf.GetValueOrDefault(l.Lsx, "(chưa lên TP)") : l.Lsx;
        var o = new List<GcDm>();
        foreach (var g in ls.GroupBy(KeyOf))
        {
            var xa = R(g.Where(l => l.Loai == Xuat).Sum(l => l.Net)); var tps = g.Where(l => l.Loai == NhapTp).ToList(); var tp = R(tps.Sum(l => l.Net));
            double? dmt = tp > Eps ? xa / tp : null;
            double? dmc = null;
            if (theoMatHang) { var w = tps.Where(l => chuan.ContainsKey(l.Lsx)).ToList(); if (w.Sum(l => l.Net) > Eps) dmc = w.Sum(l => l.Net * chuan[l.Lsx]) / w.Sum(l => l.Net); }
            else if (chuan.TryGetValue(g.Key, out var c) && c > 0) dmc = c;
            var phu = theoMatHang ? string.Join(", ", g.Select(l => l.Lsx).Distinct().OrderBy(x => x, StringComparer.Ordinal)) : maOf.GetValueOrDefault(g.Key, "");
            o.Add(new GcDm(g.Key, phu, xa, tp, dmt is { } a ? Math.Round(a, 4) : null, dmc is { } b ? Math.Round(b, 4) : null,
                xa > Eps && tp > Eps ? Math.Round((1 - tp / xa) * 100, 2) : null, dmc is { } cc && cc > 0 ? Math.Round((1 - 1 / cc) * 100, 2) : null));
        }
        return o.OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
    }

    // ------------------------------------------------------------------ kiểm tra phiếu

    /// <summary>Lỗi chặn lưu: thiếu mã / số kiện, xuất (xả / xuất khẩu) vượt tồn của đúng mã + vị trí (+ LSX). replacing = dòng cũ của phiếu đang sửa.</summary>
    public static List<string> Check(IList<GcLine> all, IList<GcLine> draft, IEnumerable<string>? replacing = null)
    {
        var errs = new List<string>(); var rep = replacing?.ToHashSet() ?? new HashSet<string>();
        if (draft.Count == 0) { errs.Add("Phiếu chưa có dòng nào."); return errs; }
        var loai = draft[0].Loai;
        for (var i = 0; i < draft.Count; i++)
        {
            var l = draft[i];
            if (l.Ma.Length == 0) errs.Add($"Dòng {i + 1}: thiếu mã hàng.");
            if (l.Kien <= Eps && l.Net <= Eps) errs.Add($"Dòng {i + 1}: thiếu số kiện / net.");
            if (l.Kien < -Eps || l.Net < -Eps) errs.Add($"Dòng {i + 1}: số âm.");
            if ((loai is Xuat or NhapTp) && l.Lsx.Length == 0) errs.Add($"Dòng {i + 1}: thiếu LSX.");
            if (l.Ngay.Length != 10) errs.Add($"Dòng {i + 1}: ngày không hợp lệ.");
        }
        if (loai is Xuat or XuatKhau)
        {
            var baseLines = all.Where(l => !rep.Contains(l.Id)).ToList();
            var ton = loai == Xuat ? TonNl(baseLines) : TonTp(baseLines);
            var tp = loai == XuatKhau;
            foreach (var g in draft.GroupBy(l => TonKey(l, tp)))
            {
                var t = ton.FirstOrDefault(x => SameTon(g.First(), x, tp));
                var k = g.Sum(l => l.Kien); var n = g.Sum(l => l.Net);
                if (t is null || k > t.Kien + Eps || n > t.Net + 0.01)
                {
                    var extra = string.Join(" · ", new[] { g.Key.ViTri.Length > 0 ? g.Key.ViTri : "không vị trí", g.Key.Dt, g.Key.Hd.Length > 0 ? "HĐ " + g.Key.Hd : "" }.Where(x => x.Length > 0));
                    errs.Add($"{(tp ? g.Key.Lsx + " · " : "")}{g.Key.Ma} ({extra}): {(tp ? "xuất" : "xả")} {k:#,0.##} kiện / {n:#,0.##} kg, tồn chỉ {t?.Kien ?? 0:#,0.##} kiện / {t?.Net ?? 0:#,0.##} kg.");
                }
            }
        }
        return errs;
    }

    /// <summary>Net của k kiện lấy từ 1 dòng tồn (theo net bình quân / kiện của dòng tồn; lấy hết = đúng net còn lại).</summary>
    public static double NetOf(GcTon t, double kien) => t.Kien <= Eps ? 0 : Math.Abs(kien - t.Kien) < Eps ? t.Net : R(t.Net / t.Kien * kien);

    private static double R(double v) => Math.Round(v, 4);
}
