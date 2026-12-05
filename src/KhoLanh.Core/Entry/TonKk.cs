using System.Globalization;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.342 — tồn kiểm kê THEO NGÀY: Số lượng trên trang − tổng sổ xuất có ngày ≤ ngày chốt. Hàng chờ xử lý (tạm gửi) chưa vào sổ nên vẫn nằm trong tồn.
/// Dòng chưa có gì trong sổ (chưa nạp) tạm dùng «Số lượng xuất» + «Ngày xuất» của trang: ngày sau ngày chốt → chưa trừ.
/// </summary>
public static class TonKk
{
    private static readonly string[] Fmts = { "dd/MM/yyyy", "d/M/yyyy", "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss" };
    public static bool ParseDay(string? s, out DateTime d) => DateTime.TryParseExact((s ?? "").Trim(), Fmts, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);
    private static bool Num(string? t, out double v) => double.TryParse((t ?? "").Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    private static string F(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);
    private static string NV(string? s) => (s ?? "").Replace(" ", "").ToUpperInvariant();
    private static int Col(IReadOnlyList<GridColumn> cols, Func<string, bool> f) { for (var i = 0; i < cols.Count; i++) if (f(GridFilter.Fold(cols[i].Header).Trim())) return i; return -1; }

    public record Result(List<string[]> Rows, int FallbackRows, double Xuat, double ConLai, double Net);

    /// <summary>Tính lại 3 cột «Số lượng xuất» / «Số lượng còn lại» / «Tổng Net(kg) còn lại» (+ «Ngày xuất») của mọi dòng theo ngày <paramref name="day"/> (đến hết ngày đó).</summary>
    public static Result AsOf(IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> rows, IReadOnlyList<(string PageId, int Row)> origin, IReadOnlyList<EntryService.SoItem> so, DateTime day)
    {
        int vt = EntryRules.VtCol(cols), ma = XuatKk.MaCol(cols), x = EntryRules.XuatQtyCol(cols), nx = XuatKk.NgayCol(cols);
        int sc = Col(cols, h => h == "so luong"), cl = Col(cols, h => h == "so luong con lai"), net = Col(cols, h => h.StartsWith("tong net") && h.Contains("con lai")), tl = Col(cols, h => h == "trong luong");
        var end = day.Date;
        var has = new HashSet<(string, string, string)>(); var lastD = new Dictionary<(string, string, string), DateTime>(); var upto = new Dictionary<(string, string, string), double>();
        foreach (var s in so)
        {
            var k = (s.PageId, NV(s.Vt), NV(s.Ma)); has.Add(k);
            if (!ParseDay(s.Ngay, out var d) || d.Date <= end) { upto[k] = upto.GetValueOrDefault(k) + s.Sl; if (s.Sl > 0 && d != default && (!lastD.TryGetValue(k, out var ld) || d.Date > ld)) lastD[k] = d.Date; }
        }
        var res = new List<string[]>(); var fb = 0; double tx = 0, tc = 0, tn = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var r = (string[])rows[i].Clone(); res.Add(r);
            if (sc < 0 || ma < 0 || vt < 0 || r[ma].Trim().Length == 0) continue;
            Num(r[sc], out var have); double take;
            var pid = i < origin.Count ? origin[i].PageId : "";
            var k = (pid, NV(r[vt]), NV(r[ma]));
            if (has.Contains(k))
            {
                var left = Math.Max(0, upto.GetValueOrDefault(k)); take = Math.Min(have, left); upto[k] = left - take;
                if (take > 1e-9 && nx >= 0 && lastD.TryGetValue(k, out var ld2)) r[nx] = ld2.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
            }
            else
            {
                var q = x >= 0 && Num(r[x], out var xv) ? xv : 0;
                take = q > 0 && (nx < 0 || !ParseDay(r[nx], out var nd) || nd.Date <= end) ? Math.Min(q, have) : 0;
                if (q > 0) fb++;
            }
            if (x >= 0) r[x] = take > 1e-9 ? F(take) : "";
            if (nx >= 0 && take <= 1e-9) r[nx] = "";
            var rest = have - take;
            if (cl >= 0) r[cl] = F(rest);
            var w = tl >= 0 && Num(r[tl], out var tv) ? tv : 0;
            if (net >= 0) r[net] = (rest * w).ToString("0.##", CultureInfo.InvariantCulture);
            tx += take; tc += rest; tn += rest * w;
        }
        return new Result(res, fb, tx, tc, tn);
    }
}
