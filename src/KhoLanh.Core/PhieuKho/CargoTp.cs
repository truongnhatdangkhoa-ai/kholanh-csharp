using System.Globalization;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.LichXuat;

namespace KhoLanh.Core.PhieuKho;

/// <summary>1.453: 1 dòng Cargo thành phẩm = 1 (mã hàng · size) × 1 date, chụp lại từ Tồn kho An An lúc lấy hàng.</summary>
public sealed class TpLine
{
    /// <summary>Khóa mặt hàng: mã hàng chuẩn hóa + size (cùng size khác mã → khác dòng).</summary>
    public string Key { get; set; } = "";
    public string Ma { get; set; } = "";
    public string Ten { get; set; } = "";
    public string Size { get; set; } = "";
    public string Pack { get; set; } = "";
    public string Hd { get; set; } = "";
    /// <summary>Kg / kiện (cột Trọng lượng của tồn); null = không có.</summary>
    public double? Net { get; set; }
    /// <summary>Date theo tồn (yyyy-MM-dd), "" = chưa rõ date.</summary>
    public string Iso { get; set; } = "";
    /// <summary>Date người dùng gõ cho dòng chưa rõ date.</summary>
    public string IsoTay { get; set; } = "";
    /// <summary>Tồn của date này lúc lấy hàng.</summary>
    public double Ton { get; set; }
    public double Kien { get; set; }
    /// <summary>Số kiện gõ tay → giữ nguyên khi chia lại.</summary>
    public bool Tay { get; set; }
    [JsonExtensionData] public Dictionary<string, JsonElement>? Extra { get; set; }
    [JsonIgnore] public string Date => CargoTp.IsoOf(this);
}

/// <summary>
/// 1.453: LÕI «Cargo xuất nội địa thành phẩm» — mục hàng Thành phẩm (phân loại Thành Phẩm Chính) / Thành phẩm tạm (Thành Phẩm Tạm) lấy tự động từ Tồn kho An An
/// theo LSX / hợp đồng (và mã chọn tay), chia theo DATE = ngày sản xuất ghi trong cột Hợp đồng («26.12.045-05/12», như List sản xuất xuất khẩu), thiếu thì cột NSX / Ngày SX.
/// Tổng xuất từng mặt hàng mặc định = tồn; sửa tổng → chia lại: lấy date cũ trước (bớt ở date mới nhất), hoặc ngược lại (<see cref="CargoBlock.TpBotCu"/>).
/// Ô số kiện gõ tay được giữ. Không phụ thuộc giao diện.
/// </summary>
public static class CargoTp
{
    public const string LoaiTp = "tp", LoaiTpTam = "tptam";
    public static bool IsTp(CargoBlock b) => b.Loai is LoaiTp or LoaiTpTam;
    /// <summary>Phân loại Tồn kho An An của mục.</summary>
    public static string NhomOf(CargoBlock b) => b.Loai == LoaiTpTam ? "tptam" : "tpc";
    public static string KindLabel(string loai) => loai switch { LoaiTp => "Thành phẩm", LoaiTpTam => "TP tạm", "khac" => "Khác", _ => "BTP" };

    // ------------------------------------------------------------------ tồn kho

    /// <summary>1 dòng tồn An An dùng cho thành phẩm.</summary>
    public sealed class Stock
    {
        public string Nhom = "", Ma = "", Ten = "", Size = "", Hd = "", Khach = "", Pack = "", Nsx = "", Dvt = "";
        public double Ton; public double? Tl;
        public string Key => KeyOf(Ma, Size);
    }

    private static string Hk(string h) => Regex.Replace(KhoLanh.Core.ChungTu.ChungTuService.StripAccents(h ?? "").ToLowerInvariant(), "[^a-z0-9]", "");
    public static string KeyOf(string ma, string size) => KiemKeCore.NormKey(ma) + "|" + Regex.Replace((size ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");

    /// <summary>Dòng Load Data (headers + rows + phân loại từng dòng) → dòng tồn thành phẩm (chỉ Thành Phẩm Chính / Tạm).</summary>
    public static List<Stock> ReadStock(IReadOnlyList<string> headers, IEnumerable<string[]> rows, IReadOnlyList<string>? groups)
    {
        var H = headers.Select(Hk).ToList();
        int At(params string[] ks) { foreach (var k in ks) { var i = H.IndexOf(k); if (i >= 0) return i; } return -1; }
        int ma = At("mahang"), ten = At("tenhang"), size = At("size"), hd = At("hopdong"), kh = At("khachhang"), ton = At("toncuoi"), tl = At("trongluong"),
            pk = At("quycach", "packing", "quycachdonggoi", "donggoi"), nsx = At("nsx", "ngaysx", "ngaysanxuat"), dvt = At("dvt", "donvitinh");
        var o = new List<Stock>(); if (ma < 0 || groups is null) return o;
        string G(string[] r, int i) => i >= 0 && i < r.Length ? (r[i] ?? "").Trim() : "";
        var idx = -1;
        foreach (var r in rows)
        {
            idx++;
            var g = idx < groups.Count ? groups[idx] : ""; if (g is not ("tpc" or "tptam")) continue;
            var m = G(r, ma); if (m.Length == 0) continue;
            var sz = G(r, size); if (sz.Length == 0) sz = CargoCore.SizeLabel(KiemKeCore.NormKey(m));
            o.Add(new Stock
            {
                Nhom = g, Ma = Regex.Replace(m, "^TPC-", "", RegexOptions.IgnoreCase).Trim(), Ten = G(r, ten), Size = sz, Hd = G(r, hd), Khach = G(r, kh), Pack = G(r, pk), Nsx = G(r, nsx), Dvt = G(r, dvt),
                Ton = Num(G(r, ton)), Tl = Num(G(r, tl)) is var w && w > 0 ? w : null,
            });
        }
        return o;
    }

    private static double Num(string? v) => double.TryParse((v ?? "").Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : 0;
    private static string Loose(string s) => Regex.Replace((s ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");

    /// <summary>Dòng tồn thuộc 1 LSX / hợp đồng gõ: mã LSX trong Hợp đồng («26.12.045-05/12» → 26.12.045) trùng, hoặc Hợp đồng chứa chuỗi gõ.</summary>
    public static bool MatchSrc(string hd, string src)
    {
        var s = Regex.Replace(src ?? "", @"^\s*(LSX|HĐ|HD)\s*[:\-]?\s*", "", RegexOptions.IgnoreCase).Trim(); if (s.Length == 0) return false;
        if (LichXuatService.HdParse(hd) is { } h && TroLy.TroLyChuY.LsxCmp(h.Lsx) == TroLy.TroLyChuY.LsxCmp(s)) return true;
        var a = Loose(hd); var b = Loose(s);
        return b.Length >= 3 && a.Contains(b, StringComparison.Ordinal);
    }

    /// <summary>Date (yyyy-MM-dd) của dòng tồn: ngày dd/mm trong Hợp đồng (năm theo ngày tham chiếu: quá 31 ngày sau ngày tham chiếu → năm trước), không có thì cột NSX.</summary>
    public static string DateOf(string hd, string nsx, DateTime refDt)
    {
        if (LichXuatService.HdParse(hd) is { } h)
        {
            int dd = int.Parse(h.Ddmm[..2]), mm = int.Parse(h.Ddmm[2..4]);
            if (mm is >= 1 and <= 12 && dd >= 1)
            {
                var y = refDt.Year;
                if (dd <= DateTime.DaysInMonth(y, mm) && (new DateTime(y, mm, dd) - refDt.Date).TotalDays > 31) y--;
                if (dd <= DateTime.DaysInMonth(y, mm)) return $"{y}-{mm:00}-{dd:00}";
            }
        }
        return ParseDate(nsx);
    }

    /// <summary>Ngày gõ / trong file: dd/mm/yyyy · dd.mm.yy · yyyy-mm-dd · số ngày Excel. Sai → "".</summary>
    public static string ParseDate(string? s)
    {
        var t = (s ?? "").Trim(); if (t.Length == 0) return "";
        var iso = CargoCore.IsoDate(t.Length >= 10 && t[4] == '-' ? t[..10] : t);
        if (iso.Length > 0) return Valid(iso) ? iso : "";
        if (Regex.IsMatch(t, @"^\d{5}(\.\d+)?$") && double.TryParse(t, NumberStyles.Float, CultureInfo.InvariantCulture, out var oa) && oa is > 20000 and < 80000)
            return DateTime.FromOADate(oa).ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);
        var m = Regex.Match(t, @"^(\d{1,2})\s*[./\-]\s*(\d{1,2})\s*[./\-]\s*(\d{4}|\d{2})");
        if (m.Success) { var x = CargoCore.IsoDate(m.Value); return Valid(x) ? x : ""; }
        return "";
        static bool Valid(string iso) => DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out _);
    }

    public static string Dmy(string iso) => iso.Length == 10 ? $"{iso[8..10]}.{iso[5..7]}.{iso[..4]}" : "";
    public static string IsoOf(TpLine l) => l.IsoTay.Length > 0 ? l.IsoTay : l.Iso;

    // ------------------------------------------------------------------ lấy hàng + chia

    /// <summary>Dòng tồn của mục: đúng phân loại, còn tồn &gt; 0, thuộc 1 LSX / hợp đồng của mục hoặc là mã chọn tay.</summary>
    public static List<Stock> RowsFor(CargoBlock b, IEnumerable<Stock> stock)
    {
        var nh = NhomOf(b); var ma = b.TpMa.Select(x => x.ToUpperInvariant()).ToHashSet();
        return stock.Where(s => s.Nhom == nh && s.Ton > 0 && (b.TpSrc.Any(src => MatchSrc(s.Hd, src)) || ma.Contains(s.Key))).ToList();
    }

    public sealed record PullResult(int Lines, int Items, int Undated, int Removed, List<string> Notes);

    /// <summary>
    /// Lấy (lại) hàng từ tồn: dựng dòng mặt hàng × date từ tồn hiện tại. Giữ: Tổng xuất đã sửa, số kiện gõ tay (cùng mặt hàng + date), date gõ tay của dòng chưa rõ date.
    /// Mặt hàng mới → Tổng xuất = tồn. Rồi chia lại (<see cref="Alloc"/>).
    /// </summary>
    public static PullResult Pull(CargoBlock b, IEnumerable<Stock> stock, DateTime refDt)
    {
        var notes = new List<string>();
        var rows = RowsFor(b, stock);
        var old = b.TpLines.ToList();
        var oldKeys = old.Select(l => l.Key).ToHashSet();
        var map = new Dictionary<string, TpLine>(); var order = new List<string>();
        var dvt = new HashSet<string>();
        foreach (var s in rows)
        {
            if (s.Dvt.Length > 0) dvt.Add(s.Dvt);
            var iso = DateOf(s.Hd, s.Nsx, refDt); var k = s.Key + "#" + iso;
            if (!map.TryGetValue(k, out var l))
            {
                l = new TpLine { Key = s.Key, Ma = s.Ma, Ten = s.Ten, Size = s.Size, Pack = s.Pack, Hd = s.Hd, Net = s.Tl, Iso = iso };
                map[k] = l; order.Add(k);
            }
            l.Ton += s.Ton; l.Net ??= s.Tl; if (l.Pack.Length == 0) l.Pack = s.Pack; if (l.Ten.Length == 0) l.Ten = s.Ten;
            if (!l.Hd.Split(" · ").Contains(s.Hd) && s.Hd.Length > 0) l.Hd = l.Hd.Length == 0 ? s.Hd : l.Hd + " · " + s.Hd;
        }
        var fresh = order.Select(k => map[k]).ToList();
        foreach (var l in fresh)
        {
            l.Ton = Math.Round(l.Ton, 6);
            var o = old.FirstOrDefault(x => x.Key == l.Key && x.Iso == l.Iso);
            if (o is null) continue;
            if (o.Tay) { l.Tay = true; l.Kien = o.Kien; }
            if (l.Iso.Length == 0) l.IsoTay = o.IsoTay;
            l.Extra = o.Extra;
        }
        // dòng gõ tay mà tồn không còn → giữ lại (tồn 0) để người dùng thấy, không tự mất số
        foreach (var o in old.Where(o => o.Tay && o.Kien > 0 && fresh.Any(l => l.Key == o.Key) && !fresh.Any(l => l.Key == o.Key && l.Iso == o.Iso)).ToList())
        {
            o.Ton = 0; fresh.Add(o); notes.Add($"{o.Size} date {(o.Date.Length > 0 ? Dmy(o.Date) : "chưa rõ")}: tồn không còn nhưng có {o.Kien:#,0} kiện gõ tay — giữ lại, kiểm tra.");
        }
        var removed = oldKeys.Count(k => !fresh.Any(l => l.Key == k));
        b.TpLines = Sort(fresh);
        var keys = b.TpLines.Select(l => l.Key).Distinct().ToList();
        foreach (var k in keys) if (!b.TpWant.ContainsKey(k)) b.TpWant[k] = b.TpLines.Where(l => l.Key == k).Sum(l => l.Ton);
        foreach (var k in b.TpWant.Keys.Where(k => !keys.Contains(k)).ToList()) b.TpWant.Remove(k);
        if (dvt.Count > 0 && !dvt.All(x => Regex.IsMatch(x, "ki[eệ]n", RegexOptions.IgnoreCase))) notes.Add($"ĐVT tồn kho là «{string.Join(", ", dvt)}» (không phải kiện) — kiểm tra đơn vị.");
        Alloc(b);
        var und = b.TpLines.Count(l => l.Date.Length == 0);
        if (und > 0) notes.Add($"{und} dòng chưa rõ date (Hợp đồng / NSX không ghi ngày) — gõ date ở cột Date.");
        return new PullResult(b.TpLines.Count, keys.Count, und, removed, notes);
    }

    /// <summary>Sắp: size tự nhiên → mã → date (chưa rõ date cuối).</summary>
    public static List<TpLine> Sort(IEnumerable<TpLine> lines) => lines
        .OrderBy(l => l.Size, Comparer<string>.Create(PhieuKhoCore.NaturalCmp)).ThenBy(l => l.Key, StringComparer.Ordinal)
        .ThenBy(l => l.Date.Length == 0 ? 1 : 0).ThenBy(l => l.Date, StringComparer.Ordinal).ToList();

    /// <summary>
    /// Chia Tổng xuất của từng mặt hàng vào các date: ô gõ tay giữ nguyên; phần còn lại lấy lần lượt date CŨ trước (nên khi bớt, date mới nhất bị bớt trước),
    /// <see cref="CargoBlock.TpBotCu"/> = true thì ngược lại. Không vượt tồn từng date; chưa rõ date lấy sau cùng.
    /// </summary>
    public static void Alloc(CargoBlock b)
    {
        foreach (var g in b.TpLines.GroupBy(l => l.Key))
        {
            var want = Math.Max(0, Math.Floor(b.TpWant.GetValueOrDefault(g.Key, g.Sum(l => l.Ton))));
            var manual = g.Where(l => l.Tay).Sum(l => l.Kien);
            if (manual > want) { want = manual; b.TpWant[g.Key] = want; }
            var left = want - manual;
            var auto = g.Where(l => !l.Tay).ToList();
            var dated = auto.Where(l => l.Date.Length > 0).OrderBy(l => l.Date, StringComparer.Ordinal).ToList();
            if (b.TpBotCu) dated.Reverse();
            foreach (var l in dated.Concat(auto.Where(l => l.Date.Length == 0)))
            {
                var q = Math.Min(Math.Floor(Math.Max(0, l.Ton)), left); l.Kien = q; left -= q;
            }
        }
    }

    public sealed record Item(string Key, string Size, string Ma, string Ten, string Pack, double? Net, double Ton, double Want, double Kien, int Dates)
    {
        public double Thieu => Math.Max(0, Want - Kien);
        public double Bot => Math.Max(0, Ton - Want);
    }

    /// <summary>Bảng «Tổng theo size» của mục.</summary>
    public static List<Item> Items(CargoBlock b) => b.TpLines.GroupBy(l => l.Key).Select(g =>
    {
        var f = g.First();
        return new Item(g.Key, f.Size, f.Ma, f.Ten, f.Pack, g.Select(l => l.Net).FirstOrDefault(n => n is > 0), Math.Round(g.Sum(l => l.Ton), 6), b.TpWant.GetValueOrDefault(g.Key, g.Sum(l => l.Ton)),
            g.Sum(l => l.Kien), g.Count(l => l.Kien > 0));
    }).ToList();

    /// <summary>Sửa Tổng xuất của mặt hàng: ô gõ tay giữ nguyên, trừ khi tổng mới nhỏ hơn phần gõ tay (khi đó bỏ gõ tay, chia lại hết).</summary>
    public static void SetWant(CargoBlock b, string key, double want)
    {
        var w = Math.Max(0, Math.Floor(want)); b.TpWant[key] = w;
        var g = b.TpLines.Where(l => l.Key == key).ToList();
        if (g.Where(l => l.Tay).Sum(l => l.Kien) > w) foreach (var l in g) l.Tay = false;
        Alloc(b);
    }

    /// <summary>Gõ số kiện 1 ô date: null / trống = bỏ gõ tay (chia lại tự động). Tổng xuất của mặt hàng giữ nguyên (lớn hơn thì nâng lên).</summary>
    public static void SetCell(CargoBlock b, TpLine l, double? kien)
    {
        if (kien is null) l.Tay = false; else { l.Tay = true; l.Kien = Math.Max(0, Math.Floor(kien.Value)); }
        Alloc(b);
    }

    public static double Kien(CargoBlock b) => b.TpLines.Sum(l => l.Kien);
    public static double Kg(TpLine l) => CargoCore.R6(l.Kien * (l.Net ?? 0));

    /// <summary>Tổng kiện cả cont (mục kháng sinh / khác theo dãy + mục thành phẩm).</summary>
    public static double RecKien(CargoRec c) => c.Blocks.Sum(b => IsTp(b) ? Kien(b) : b.Lines.Sum(CargoCore.LineTotal));

    // ------------------------------------------------------------------ phiếu + cargo theo date (cả mục BTP)

    /// <summary>1 dòng Cargo theo date (thành phẩm / TP tạm / BTP).</summary>
    public sealed class DateRow { public string Iso = "", Loai = "", Ten = "", Size = "", Pack = "", Ma = "", Market = ""; public double Kien, Kg; public int Bi; }
    public sealed class PhieuRow { public string Phan = "", Ten = "", Size = "", Pack = "", Market = "", Dates = ""; public double Kien, Kg; public int Hang; }
    public sealed class Data
    {
        public List<DateRow> Dates = new(); public List<PhieuRow> Phieu = new();
        public double Kien, Kg; public List<string> Problems = new(), Warnings = new();
        public Dictionary<string, double> KienLoai = new(), KgLoai = new();
    }

    private static string BlockTen(CargoBlock b, string fallback) => b.Ten.Trim().Length > 0 ? CargoCore.PhieuTitle(b) : fallback;

    /// <summary>Gộp cả cont: dòng Cargo theo date + dòng phiếu (phần I thành phẩm, phần II BTP theo thị trường). Lỗi mục BTP (chưa có KQ kháng sinh…) chặn xuất.</summary>
    public static Data Build(CargoCfg cfg, CargoRec c, CargoCore.KsIndex? ks)
    {
        var d = new Data(); var pmap = new Dictionary<string, PhieuRow>();
        void Add(string phan, string ten, string size, string pack, string market, string iso, double kien, double kg, int hang = 0)
        {
            var k = (phan + "|" + ten + "|" + size + "|" + pack + "|" + market).ToUpperInvariant();
            if (!pmap.TryGetValue(k, out var r)) { r = new PhieuRow { Phan = phan, Ten = ten, Size = size, Pack = pack, Market = market, Hang = hang }; pmap[k] = r; d.Phieu.Add(r); }
            var dm = iso.Length == 10 ? $"{iso[8..10]}/{iso[5..7]}" : "chưa rõ date";
            if (!r.Dates.Split(", ").Contains(dm)) r.Dates = r.Dates.Length == 0 ? dm : r.Dates + ", " + dm;
            r.Kien += kien; r.Kg = CargoCore.R6(r.Kg + kg);
        }
        for (var bi = 0; bi < c.Blocks.Count; bi++)
        {
            var b = c.Blocks[bi];
            if (IsTp(b))
            {
                var loai = KindLabel(b.Loai);
                foreach (var l in b.TpLines.Where(l => l.Kien > 0))
                {
                    var kg = Kg(l); var ten = b.Ten.Trim().Length > 0 ? CargoCore.PhieuTitle(b) : l.Ten;
                    d.Dates.Add(new DateRow { Iso = l.Date, Loai = loai, Ten = ten, Size = l.Size, Pack = l.Pack, Ma = l.Ma, Kien = l.Kien, Kg = kg, Bi = bi });
                    Add("I", ten + (b.Loai == LoaiTpTam ? " (TP tạm)" : ""), l.Size, l.Pack, "", l.Date, l.Kien, kg, b.Loai == LoaiTpTam ? 1 : 0);
                    if (l.Date.Length == 0) d.Warnings.Add($"Mục {bi + 1}: {l.Size} có {l.Kien:#,0} kiện chưa rõ date.");
                    if (l.Net is not > 0) d.Warnings.Add($"Mục {bi + 1}: {l.Size} ({l.Ma}) không có Trọng lượng trong tồn — Kg = 0.");
                }
                foreach (var it in Items(b).Where(i => i.Thieu > 0)) d.Warnings.Add($"Mục {bi + 1}: {it.Size} thiếu {it.Thieu:#,0} kiện so với Tổng xuất {it.Want:#,0} (tồn {it.Ton:#,0}).");
                continue;
            }
            for (var li = 0; li < b.Lines.Count; li++)
            {
                var r = CargoCore.ResolveLine(cfg, b, b.Lines[li], ks); if (r.Kien <= 0) continue;
                foreach (var e in r.Errors) d.Problems.Add($"Mục {bi + 1} dòng {li + 1}: {e}");
                var lo = CargoCore.ParseLo(r.LoText); var iso = lo.Ok ? lo.Date : "";
                var kg = CargoCore.R6(r.Kien * (CargoCore.KgPerCarton(r.Pack) ?? 0)); var ten = BlockTen(b, r.Other ? "Hàng khác" : "Bán thành phẩm");
                d.Dates.Add(new DateRow { Iso = iso, Loai = r.Other ? "Khác" : "BTP", Ten = ten, Size = r.Size, Pack = r.Pack, Ma = r.Ma, Market = r.Market, Kien = r.Kien, Kg = kg, Bi = bi });
                Add("II", ten, r.Size, r.Pack, r.Other ? "" : r.Market, iso, r.Kien, kg);
            }
        }
        d.Dates = d.Dates.OrderBy(r => r.Iso.Length == 0 ? 1 : 0).ThenBy(r => r.Iso, StringComparer.Ordinal).ThenBy(r => LoaiOrder(r.Loai))
            .ThenBy(r => r.Size, Comparer<string>.Create(PhieuKhoCore.NaturalCmp)).ToList();
        d.Phieu = d.Phieu.OrderBy(r => r.Phan, StringComparer.Ordinal).ThenBy(r => r.Hang).ThenBy(r => r.Ten, StringComparer.Ordinal).ThenBy(r => r.Size, Comparer<string>.Create(PhieuKhoCore.NaturalCmp)).ThenBy(r => r.Market, StringComparer.Ordinal).ToList();
        foreach (var r in d.Dates) { d.KienLoai[r.Loai] = d.KienLoai.GetValueOrDefault(r.Loai) + r.Kien; d.KgLoai[r.Loai] = CargoCore.R6(d.KgLoai.GetValueOrDefault(r.Loai) + r.Kg); }
        d.Kien = d.Dates.Sum(r => r.Kien); d.Kg = CargoCore.R6(d.Dates.Sum(r => r.Kg));
        d.Problems = d.Problems.Distinct().ToList(); d.Warnings = d.Warnings.Distinct().ToList();
        return d;
    }
    public static int LoaiOrder(string loai) => loai switch { "Thành phẩm" => 0, "TP tạm" => 1, "BTP" => 2, _ => 3 };
    public static int DateCount(Data d) => d.Dates.Where(r => r.Kien > 0).Select(r => r.Iso).Distinct().Count();
}
