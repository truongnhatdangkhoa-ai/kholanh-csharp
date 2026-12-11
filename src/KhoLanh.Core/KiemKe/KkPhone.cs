using System.Globalization;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.404 — bảng «Kiểm kê» cho điện thoại (CHỈ XEM, người dùng duyệt mẫu 11/12/2026): đúng số của tab «Tồn kiểm kê» trên PC
/// (Số lượng trên trang − sổ xuất đến hết ngày đẩy, <see cref="TonKk.AsOf"/>), gộp mọi loại mẫu kiểm kê của đợt thành 1 bảng phẳng cột cố định.
/// Đợt = như tab Xuất kiểm kê mở lần đầu: kỳ đã chốt → bản chốt mới nhất, chưa chốt → đợt đang kiểm kê.
/// </summary>
public static class KkPhone
{
    public static readonly string[] Columns =
    {
        "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "SL xuất", "Ngày xuất", "Còn lại", "Net còn lại",
        "Hợp đồng", "Lô", "Đặc tính", "Ghi chú", "Trang kiểm kê", "Ngày kiểm", "Lần xuất",
    };
    /// <summary>Cột số (ghi lên Sheet dạng số).</summary>
    public static readonly HashSet<string> NumCols = new() { "Trọng lượng", "Số lượng", "SL xuất", "Còn lại", "Net còn lại" };

    public sealed record PageRef(string Name, string Ngay);

    private static int Col(IReadOnlyList<GridColumn> cols, Func<string, bool> f) { for (var i = 0; i < cols.Count; i++) if (f(GridFilter.Fold(cols[i].Header).Trim())) return i; return -1; }
    private static bool Num(string? t, out double v) => double.TryParse((t ?? "").Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    private static string F(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string NV(string? s) => (s ?? "").Replace(" ", "").ToUpperInvariant();

    /// <summary>Dòng của bảng điện thoại (thứ tự cột = <see cref="Columns"/>). Bỏ dòng không có mã hàng.</summary>
    public static List<string[]> Build(IEnumerable<EntryService.Aggregated> agg, IReadOnlyDictionary<string, PageRef> pages, IReadOnlyList<EntryService.SoItem> so, DateTime day)
    {
        var end = day.Date;
        var lan = new Dictionary<(string, string, string), List<(DateTime D, string Ngay, double Sl)>>();
        foreach (var s in so)
        {
            if (TonKk.ParseDay(s.Ngay, out var d) && d.Date > end) continue;
            var k = (s.PageId, NV(s.Vt), NV(s.Ma));
            if (!lan.TryGetValue(k, out var l)) lan[k] = l = new();
            l.Add((d, d == default ? s.Ngay : d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture), s.Sl));
        }
        var outp = new List<string[]>();
        foreach (var a in agg)
        {
            var cols = a.Columns;
            var res = TonKk.AsOf(cols, a.Rows, a.Origin, so, end);
            var al = KiemKeCore.PageCols(cols.Select(c => c.Header));
            int vt = EntryRules.VtCol(cols), ma = XuatKk.MaCol(cols), x = EntryRules.XuatQtyCol(cols), nx = XuatKk.NgayCol(cols);
            int sz = Col(cols, h => h == "size"), tl = Col(cols, h => h == "trong luong"), sl = Col(cols, h => h == "so luong");
            int cl = Col(cols, h => h == "so luong con lai"), net = Col(cols, h => h.StartsWith("tong net") && h.Contains("con lai"));
            if (sl < 0 && al.TryGetValue("sk", out var sk)) sl = sk;
            if (tl < 0 && al.TryGetValue("tl", out var tk)) tl = tk;
            int A(string f) => al.TryGetValue(f, out var i) ? i : -1;
            int hd = A("hd"), lo = A("lo"), dt = A("dt"), gc = A("gc");
            for (var i = 0; i < res.Rows.Count; i++)
            {
                var r = res.Rows[i];
                string G(int c) => c >= 0 && c < r.Length ? (r[c] ?? "").Trim() : "";
                if (G(ma).Length == 0) continue;
                var pid = i < a.Origin.Count ? a.Origin[i].PageId : "";
                var pg = pages.GetValueOrDefault(pid);
                Num(G(sl), out var have); Num(G(x), out var take); Num(G(tl), out var w);
                var rest = cl >= 0 && Num(G(cl), out var cv) ? cv : have - take;
                var netS = net >= 0 && G(net).Length > 0 ? G(net) : (rest * w).ToString("0.##", CultureInfo.InvariantCulture);
                var lx = lan.GetValueOrDefault((pid, NV(G(vt)), NV(G(ma))));
                var lanS = lx is null ? "" : string.Join("; ", lx.OrderBy(t => t.D).Select(t => t.Ngay + " " + (t.Sl > 0 ? "−" : "+") + F(Math.Abs(t.Sl))));
                outp.Add(new[]
                {
                    G(vt), G(ma), G(sz), G(tl), G(sl), take > 1e-9 ? F(take) : "", G(nx), F(rest), netS,
                    G(hd), G(lo), G(dt), G(gc), pg?.Name ?? "", pg?.Ngay ?? "", lanS,
                });
            }
        }
        return outp;
    }

    /// <summary>yyyy-MM-dd → dd/MM/yyyy (rỗng giữ rỗng).</summary>
    public static string NgayVn(string iso) =>
        DateTime.TryParseExact(iso, "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) : iso;
}
