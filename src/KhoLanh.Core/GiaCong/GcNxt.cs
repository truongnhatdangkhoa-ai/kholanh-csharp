using System.Globalization;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core.GiaCong;

/// <summary>1 dòng trang Gia công (1.423) đã đọc theo tên cột. Loai = <see cref="GiaCongCore.Nl"/> / <see cref="GiaCongCore.Tp"/>; Row = dòng (từ 0) trong trang.</summary>
public sealed record GcRow(string PageId, string PageName, int Row, string Loai, string Vt, string Ma, string Size, double Tl, double Sl, double Xuat, double ConLai,
    string NgayNhap, string NgayXuat, string Lsx, string Hd, string Lo, string Dt, string Ghi, string LoaiNhap = "")
{
    public bool DaXuat => Xuat > 1e-9;
    public bool Het => DaXuat && ConLai <= 1e-9;
    public double Kg => Math.Round(Sl * Tl, 4);
    public double KgXuat => Math.Round(Xuat * Tl, 4);
    public double KgConLai => Math.Round(ConLai * Tl, 4);
    /// <summary>LSX tính định mức: thành phẩm chưa ghi LSX thì lấy Hợp đồng (như 1.403).</summary>
    public string LsxDm => Lsx.Trim().Length > 0 ? Lsx.Trim() : Loai == GiaCongCore.Tp ? Hd.Trim() : "";
}

/// <summary>
/// LÕI GIA CÔNG 3 TAB (1.423, người dùng duyệt 13/12/2026): trang kiểu Kiểm kê (mẫu <see cref="EntryService.GiaCongTpl"/>) ở database «gia-cong-nxt».
/// Nhập = các trang; Xuất = ghi Số lượng xuất / Ngày xuất / LSX vào dòng + sổ xuất; Tồn theo ngày = Số lượng (dòng nhập đến ngày đó) − sổ xuất đến ngày đó;
/// Định mức theo LSX = kg nguyên liệu đã xuất ÷ kg thành phẩm nhập (chỉ theo dõi). Hàm thuần.
/// </summary>
public static class GcNxt
{
    private static readonly CultureInfo Ic = CultureInfo.InvariantCulture;
    public const string LoaiNl = "Nguyên liệu", LoaiTp = "Thành phẩm";

    /// <summary>Ô «Loại»: «Thành phẩm», «TP», «thanh pham»… → tp; còn lại (kể cả trống) → nguyên liệu.</summary>
    public static string LoaiOf(string? s)
    {
        var f = GridFilter.Fold(s ?? "").Trim().Replace(" ", "");
        return f.StartsWith("tp") || f.StartsWith("thanhpham") || f.StartsWith("thanh") ? GiaCongCore.Tp : GiaCongCore.Nl;
    }
    public static string LoaiText(string loai) => loai == GiaCongCore.Tp ? LoaiTp : LoaiNl;

    private static double N(string? t) => GiaCongCore.ParseNum(t) ?? 0;
    private static int Col(IReadOnlyList<GridColumn> cols, params string[] names)
    {
        for (var i = 0; i < cols.Count; i++) { var h = GridFilter.Fold(cols[i].Header).Trim(); if (names.Contains(h)) return i; }
        return -1;
    }
    public static bool ParseDay(string? s, out DateTime d) => TonKk.ParseDay(s, out d);

    /// <summary>Đọc các dòng có Mã hàng của một trang theo tên cột (trang thiếu cột nào thì ô đó trống / 0).</summary>
    public static List<GcRow> Rows(string pageId, string pageName, IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> data)
    {
        int lo = Col(cols, "loai"), vt = Col(cols, "vi tri"), ma = Col(cols, "ma hang"), sz = Col(cols, "size"), tl = Col(cols, "trong luong"), sl = Col(cols, "so luong"),
            x = Col(cols, "so luong xuat", "sl xuat"), cl = Col(cols, "so luong con lai", "sl con lai"), nn = Col(cols, "ngay nhap"), nx = XuatKk.NgayCol(cols),
            lsx = Col(cols, "lsx"), hd = Col(cols, "inv", "hop dong"), lot = Col(cols, "lo", "so lo"), dt = Col(cols, "dac tinh"), gc = Col(cols, "ghi chu"), ln = Col(cols, "loai nhap");
        var res = new List<GcRow>();
        if (ma < 0) return res;
        for (var i = 0; i < data.Count; i++)
        {
            var r = data[i];
            string G(int c) => c >= 0 && c < r.Length ? (r[c] ?? "").Trim() : "";
            if (G(ma).Length == 0) continue;
            double s = N(G(sl)), xq = N(G(x));
            var con = cl >= 0 && G(cl).Length > 0 ? N(G(cl)) : s - xq;
            res.Add(new GcRow(pageId, pageName, i, LoaiOf(G(lo)), G(vt), G(ma), G(sz), N(G(tl)), s, xq, con, G(nn), G(nx), G(lsx), G(hd), G(lot), G(dt), G(gc), G(ln)));
        }
        return res;
    }

    /// <summary>
    /// TỒN THEO NGÀY: bỏ dòng có Ngày nhập SAU <paramref name="day"/>; Số lượng xuất / còn lại tính theo sổ xuất đến hết ngày đó (<see cref="TonKk.AsOf"/>,
    /// dòng chưa có trong sổ thì dùng Số lượng xuất + Ngày xuất trên trang).
    /// </summary>
    public static List<GcRow> TonAsOf(IEnumerable<(string Id, string Name, IReadOnlyList<GridColumn> Cols, List<string[]> Data)> pages, IReadOnlyList<EntryService.SoItem> so, DateTime day)
    {
        var res = new List<GcRow>();
        foreach (var p in pages)
        {
            var mine = so.Where(s => s.PageId == p.Id).ToList();
            var asOf = TonKk.AsOf(p.Cols, p.Data, p.Data.Select((_, i) => (p.Id, i)).ToList(), mine, day).Rows;
            // 1.475: 1 vị trí xuất nhiều lần (tách dòng) → sổ chỉ cho ngày xuất CUỐI; dòng trên trang có ghi đúng SL + ngày của lần đó thì giữ ngày trên trang
            var goc = Rows(p.Id, p.Name, p.Cols, p.Data).ToDictionary(r => r.Row);
            foreach (var r in Rows(p.Id, p.Name, p.Cols, asOf))
            {
                if (ParseDay(r.NgayNhap, out var dn) && dn.Date > day.Date) continue;
                res.Add(r.DaXuat && goc.TryGetValue(r.Row, out var g) && Math.Abs(g.Xuat - r.Xuat) < 1e-9 && ParseDay(g.NgayXuat, out var dx) && dx.Date <= day.Date ? r with { NgayXuat = g.NgayXuat } : r);
            }
        }
        return res;
    }

    /// <summary>Tồn gộp theo Loại · Mã hàng · Size · LSX · Hợp đồng (chỉ dòng còn lại &gt; 0).</summary>
    public sealed record TonMa(string Loai, string Ma, string Size, string Lsx, string Hd, double Sl, double Kg, int Dong);
    public static List<TonMa> GopTheoMa(IEnumerable<GcRow> rows) =>
        rows.Where(r => r.ConLai > 1e-9).GroupBy(r => (r.Loai, Ma: r.Ma.ToUpperInvariant(), r.Size, Lsx: r.Lsx.ToUpperInvariant(), Hd: r.Hd.ToUpperInvariant()))
            .Select(g => new TonMa(g.Key.Loai, g.First().Ma, g.Key.Size, g.First().Lsx, g.First().Hd, Math.Round(g.Sum(r => r.ConLai), 4), Math.Round(g.Sum(r => r.KgConLai), 4), g.Count()))
            .OrderBy(t => t.Loai, StringComparer.Ordinal).ThenBy(t => t.Ma, StringComparer.Ordinal).ThenBy(t => t.Lsx, StringComparer.Ordinal).ToList();

    /// <summary>
    /// 1.478 (người dùng 23/12/2026): LSX ghi kèm date sản phẩm «26.12.097-03/12» → LSX gốc «26.12.097» (chỉ dùng khi so / gộp, chữ đã nhập giữ nguyên); chữ «LSX» ghi trước mã cũng bỏ.
    /// Mã không đúng dạng nn.nn.nnn + ngày/tháng thì giữ nguyên, không đoán.
    /// </summary>
    public static string LsxGoc(string? lsx) => LsxTach(lsx).Goc;
    /// <summary>1.481: tách «26.12.097-03/12» → («26.12.097», «03/12»); không có date → Date trống.</summary>
    public static (string Goc, string Date) LsxTach(string? lsx)
    {
        var t = (lsx ?? "").Trim();
        var m = System.Text.RegularExpressions.Regex.Match(t, @"^(?:LSX\s*[:\-]?\s*)?(\d{2}\.\d{1,2}\.\d{2,3}[A-Za-z]{0,2})(?:\s*[-–—\s]\s*(\d{1,2}\s*[/.]\s*\d{1,2}(?!\d).*))?$", System.Text.RegularExpressions.RegexOptions.IgnoreCase);
        return m.Success ? (m.Groups[1].Value, m.Groups[2].Value.Trim()) : (t, "");
    }

    /// <summary>
    /// ĐỊNH MỨC THEO LSX (gộp theo <see cref="LsxGoc"/>): nguyên liệu = dòng Loại nguyên liệu đã xuất, LSX = LSX ghi lúc xuất, kg = Số lượng xuất × Trọng lượng;
    /// thành phẩm = dòng Loại thành phẩm, LSX (trống thì Hợp đồng), kg = Số lượng × Trọng lượng. Ngày từ / đến = Ngày xuất nguyên liệu. Chỉ LSX có nguyên liệu hoặc thành phẩm.
    /// </summary>
    public static List<GcDm> DinhMuc(IEnumerable<GcRow> rows)
    {
        var all = rows.ToList();
        var keys = all.Where(r => r.LsxDm.Length > 0 && (r.Loai == GiaCongCore.Tp || r.DaXuat)).Select(r => LsxGoc(r.LsxDm).ToUpperInvariant()).Distinct().ToList();
        var res = new List<GcDm>();
        foreach (var k in keys)
        {
            var nl = all.Where(r => r.Loai == GiaCongCore.Nl && r.DaXuat && LsxGoc(r.LsxDm).ToUpperInvariant() == k).ToList();
            var tp = all.Where(r => r.Loai == GiaCongCore.Tp && LsxGoc(r.LsxDm).ToUpperInvariant() == k).ToList();
            var days = nl.Select(r => ParseDay(r.NgayXuat, out var d) ? d : (DateTime?)null).Where(d => d is not null).Select(d => d!.Value).OrderBy(d => d).ToList();
            var name = LsxGoc(nl.Concat(tp).First().LsxDm);
            res.Add(new GcDm(name, days.Count > 0 ? days[0].ToString("yyyy-MM-dd", Ic) : "", days.Count > 0 ? days[^1].ToString("yyyy-MM-dd", Ic) : "",
                nl.Count, Math.Round(nl.Sum(r => r.KgXuat), 4), Math.Round(tp.Sum(r => r.Kg), 4)));
        }
        return res.OrderByDescending(d => d.NgayDen, StringComparer.Ordinal).ThenBy(d => d.Lsx, StringComparer.Ordinal).ToList();
    }

    /// <summary>
    /// Dòng trang mới từ Tồn kho An An (nút «Lấy từ Tồn kho An An…»): mỗi dòng nguồn (mã · vị trí · đặc tính · hợp đồng) thành 1 dòng theo cột <paramref name="cols"/>:
    /// Loại · Vị trí (nhiều vị trí → Ghi chú) · Mã hàng · Size · Trọng lượng (kg / kiện) · Số lượng (kiện) · Hợp đồng · Đặc tính · Ngày nhập; thành phẩm: LSX = Hợp đồng. Dòng không còn tồn bỏ qua.
    /// 1.486: <paramref name="loaiNhap"/> = cách lấy Loại nhập của dòng nguồn (theo Tồn vị trí).
    /// </summary>
    public static List<string[]> RowsFromSrc(IEnumerable<GcLive> src, string loai, IReadOnlyList<GridColumn> cols, DateTime today, Func<GcLive, string>? loaiNhap = null)
    {
        int lo = Col(cols, "loai"), vt = Col(cols, "vi tri"), ma = Col(cols, "ma hang"), sz = Col(cols, "size"), tl = Col(cols, "trong luong"), sl = Col(cols, "so luong"),
            nn = Col(cols, "ngay nhap"), lsx = Col(cols, "lsx"), hd = Col(cols, "inv", "hop dong"), dt = Col(cols, "dac tinh"), gc = Col(cols, "ghi chu"), ln = Col(cols, "loai nhap");
        var res = new List<string[]>();
        foreach (var s in src)
        {
            if (s.Kien <= 1e-9) continue;
            var r = new string[cols.Count]; Array.Fill(r, "");
            void Set(int c, string v) { if (c >= 0 && cols[c].Formula.Length == 0) r[c] = v; }
            // nhiều vị trí An An (hàng rải nhiều ô) → để trống Vị trí, ghi danh sách vào Ghi chú (tránh báo «vị trí lạ»)
            var many = s.Vt.Contains(',');
            Set(lo, LoaiText(loai)); Set(vt, many ? "" : s.Vt.Trim()); Set(ma, s.Ma); if (many) Set(gc, "Vị trí An An: " + s.Vt.Trim()); Set(sz, s.Size); Set(tl, s.Tl > 0 ? F(s.Tl) : ""); Set(sl, F(s.Kien));
            Set(hd, s.Hd); Set(dt, s.Dt); Set(nn, today.ToString("dd/MM/yyyy", Ic));
            if (loaiNhap is not null) Set(ln, loaiNhap(s));
            if (loai == GiaCongCore.Tp) Set(lsx, s.Hd);
            res.Add(r);
        }
        return res;
    }
    /// <summary>«Theo LSX đã xuất»: dòng tồn An An có Hợp đồng trùng 1 LSX đã ghi khi xuất nguyên liệu ở trang Gia công.</summary>
    public static List<GcLive> GoiYTp(IReadOnlyDictionary<string, GcLive> live, IEnumerable<GcRow> rows)
    {
        var lsx = rows.Where(r => r.Loai == GiaCongCore.Nl && r.DaXuat && r.Lsx.Trim().Length > 0).Select(r => LsxGoc(r.Lsx).ToLowerInvariant()).ToHashSet(StringComparer.Ordinal);
        return live.Values.Where(l => lsx.Contains(LsxGoc(l.Hd).ToLowerInvariant())).OrderBy(l => l.Hd, StringComparer.Ordinal).ThenBy(l => l.Ma, StringComparer.Ordinal).ToList();
    }
    public static string F(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString(Ic) : v.ToString("0.####", Ic);
}
