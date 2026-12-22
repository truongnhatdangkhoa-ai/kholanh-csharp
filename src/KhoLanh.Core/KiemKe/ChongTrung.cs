using System.Globalization;
using KhoLanh.Core.Entry;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.472 (người dùng chốt 22/12/2026: «kiểm soát mã hàng là chính, vị trí là phụ, tránh nhập trùng») — popup F4 › Danh sách vị trí nhận dòng ĐÃ THÊM
/// trên MỌI trang kiểm kê, không chỉ theo vị trí của trang đang mở như trước:
/// <list type="number">
/// <item>Đã thêm = trùng Mã hàng + số RO + Vị trí (RO lưu ngầm ở <see cref="CellColors.RoKey"/>); dòng chưa lưu RO → Mã hàng + Vị trí. Ghép từng dòng nên 1 vị trí nhiều dòng vẫn còn dòng chưa thêm.</item>
/// <item>Mã đủ = chưa trùng vị trí nhưng số CÒN LẠI của Mã (hoặc Mã + RO) trên các trang đã ≥ tồn → hàng có thể đã chuyển chỗ / nhập ở trang khác.</item>
/// <item>Xuất hết = đúng Mã + Vị trí nhưng dòng trên trang (chưa lưu RO) đã xuất hết → có thể là hàng mới nhập, để người dùng quyết.</item>
/// </list>
/// Chỉ cảnh báo, không chặn (người dùng chọn). Hàm thuần.
/// </summary>
public static class ChongTrung
{
    private const double Eps = 1e-6;
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>1 dòng trên trang kiểm kê. <see cref="Page"/> "" = trang đang mở; <see cref="Sl"/> = Số lượng, <see cref="Con"/> = còn lại (đã trừ xuất).</summary>
    public sealed record Row(string Page, int R, string Vt, string Ma, string Ro, double Sl, double Con)
    {
        public string Noi => (Page.Length > 0 ? Page + " · " : "") + "dòng " + (R + 1);
    }

    public enum Muc { Moi, DaThem, MaDu, XuatHet }
    public sealed record TinhTrang(Muc Muc, string Text);

    /// <summary>Đọc các dòng có Mã hàng của 1 trang. <paramref name="rows"/>: mỗi dòng = các cột + phần tử cuối là ô ẩn màu / RO.
    /// <paramref name="pageIds"/>: trang gộp có trang gốc còn tồn tại → bỏ dòng đó (không tính đôi).</summary>
    public static List<Row> RowsOf(string page, IReadOnlyList<Grid.GridColumn> cols, IEnumerable<string[]> rows, IReadOnlySet<string>? pageIds = null)
    {
        var o = new List<Row>(); var c = KiemKeCore.PageCols(cols.Select(x => x.Header));
        if (!c.TryGetValue("ma", out var ma)) return o;
        int vt = c.GetValueOrDefault("vt", -1), sk = c.GetValueOrDefault("sk", -1), xs = c.GetValueOrDefault("xs", -1), sc = c.GetValueOrDefault("sc", -1);
        var gop = cols.ToList().FindIndex(x => x.Key == EntryService.GopKey);
        var i = -1;
        foreach (var r in rows)
        {
            i++;
            string At(int k) => k >= 0 && k < r.Length ? (r[k] ?? "").Trim() : "";
            var m = KiemKeCore.NormKey(At(ma)); if (m.Length == 0) continue;
            if (gop >= 0 && pageIds is not null && pageIds.Contains(At(gop))) continue;
            var sl = KiemKeCore.Num(At(sk)) is { } n && !double.IsNaN(n) ? n : 0;
            o.Add(new Row(page, i, CodeOf(At(vt)), m, CellColors.RoOf(At(cols.Count), m), sl, NhapSauKk.ConLai(At(sk), At(xs), At(sc))));
        }
        return o;
    }

    /// <summary>Dòng của mọi trang kiểm kê KHÁC trang đang mở (trang đang mở đọc từ bảng trên màn hình vì có thể chưa lưu).</summary>
    public static List<Row> OtherPages(EntryService entry, string? openId)
    {
        var pages = entry.Pages().Where(KiemKeService.IsKkPage).ToList();
        var ids = pages.Select(p => p.Id).ToHashSet();
        return pages.Where(p => p.Id != openId).SelectMany(p => RowsOf(p.Name, p.Columns, entry.LoadWithColors(p), ids)).ToList();
    }

    private static string CodeOf(string vt) => Parse(vt)?.Code ?? vt.ToUpperInvariant();

    public sealed class KetQua
    {
        private readonly Dictionary<Item, TinhTrang> _by = new(ReferenceEqualityComparer.Instance);
        private readonly Dictionary<string, double> _ton = new(), _co = new(), _tonRo = new(), _coRo = new();
        private static readonly TinhTrang Moi = new(Muc.Moi, "");
        public TinhTrang Of(Item it) => _by.GetValueOrDefault(it, Moi);

        /// <param name="ton">MỌI dòng Tồn theo vị trí (không lọc) — cần đủ để cộng tổng tồn theo mã.</param>
        internal KetQua(IReadOnlyList<SoLenhChon.Line> ton, IReadOnlyList<Row> rows)
        {
            static void Add(Dictionary<string, double> d, string k, double v) => d[k] = d.GetValueOrDefault(k) + v;
            var ls = ton.Select(l => (L: l, Ma: KiemKeCore.NormKey(l.It.Ma))).Where(x => x.Ma.Length > 0).ToList();
            foreach (var (l, ma) in ls) { Add(_ton, ma, l.It.Sl); if (l.So.Length > 0) Add(_tonRo, ma + "|" + l.So, l.It.Sl); }
            foreach (var r in rows) { Add(_co, r.Ma, r.Con); if (r.Ro.Length > 0) Add(_coRo, r.Ma + "|" + r.Ro, r.Con); }

            // 1) đúng Mã + RO + Vị trí
            var byRo = rows.Where(r => r.Ro.Length > 0).ToLookup(r => $"{r.Vt}|{r.Ma}|{r.Ro}");
            foreach (var g in ls.Where(x => x.L.So.Length > 0).GroupBy(x => $"{x.L.P.Code}|{x.Ma}|{x.L.So}")) Ghep(g.Select(x => x.L), byRo[g.Key]);
            // 2) dòng trên trang chưa lưu RO → Mã + Vị trí (còn hàng)
            var noRo = rows.Where(r => r.Ro.Length == 0 && r.Vt.Length > 0).ToLookup(r => $"{r.Vt}|{r.Ma}");
            foreach (var g in ls.Where(x => !_by.ContainsKey(x.L.It)).GroupBy(x => $"{x.L.P.Code}|{x.Ma}")) Ghep(g.Select(x => x.L), noRo[g.Key].Where(r => r.Con > 0 || r.Sl <= 0));
            // 3) còn lại: mã đủ số / dòng cũ đã xuất hết / chỉ báo đã có bao nhiêu
            foreach (var (l, ma) in ls)
            {
                if (_by.ContainsKey(l.It)) continue;
                var kr = ma + "|" + l.So; double t = _ton[ma], c = _co.GetValueOrDefault(ma), tr = _tonRo.GetValueOrDefault(kr), cr = _coRo.GetValueOrDefault(kr);
                if (cr > 0 && cr >= tr - Eps) _by[l.It] = new(Muc.MaDu, $"⚠ RO đã đủ {Num(cr)}/{Num(tr)}");
                else if (c > 0 && c >= t - Eps) _by[l.It] = new(Muc.MaDu, $"⚠ mã đã đủ {Num(c)}/{Num(t)}");
                else if (noRo[$"{l.P.Code}|{ma}"].FirstOrDefault() is { } x) _by[l.It] = new(Muc.XuatHet, $"⚠ đã xuất hết ở {x.Noi}");
                else if (cr > 0) _by[l.It] = new(Muc.Moi, $"RO đã thêm {Num(cr)}/{Num(tr)}");
                else if (c > 0) _by[l.It] = new(Muc.Moi, $"mã đã có {Num(c)}/{Num(t)}");
            }
        }

        /// <summary>Ghép dòng tồn với dòng trên trang (cùng khóa): đúng số trước; tổng đã nhập đủ → coi như đã thêm hết (nhập gộp);
        /// không đủ → mỗi dòng trên trang nhận 1 dòng tồn gần số nhất (số đếm có thể đã sửa).</summary>
        private void Ghep(IEnumerable<SoLenhChon.Line> lines, IEnumerable<Row> rows)
        {
            var rs = rows.ToList(); if (rs.Count == 0) return;
            var ls = lines.ToList();
            void Da(SoLenhChon.Line l, Row r) => _by[l.It] = new(Muc.DaThem, r.Noi);
            foreach (var l in ls.ToList())
            {
                var i = rs.FindIndex(r => Math.Abs(r.Sl - l.It.Sl) < Eps); if (i < 0) continue;
                Da(l, rs[i]); rs.RemoveAt(i); ls.Remove(l);
            }
            if (ls.Count == 0 || rs.Count == 0) return;
            if (rs.Sum(r => r.Sl) >= ls.Sum(l => l.It.Sl) - Eps) { foreach (var l in ls) Da(l, rs[0]); return; }
            foreach (var r in rs)
            {
                if (ls.Count == 0) break;
                var l = ls.MinBy(x => Math.Abs(x.It.Sl - r.Sl))!; Da(l, r); ls.Remove(l);
            }
        }

        /// <summary>Kiểm tra trước khi thêm: các dòng đáng ngờ + câu giải thích (theo mã). Rỗng = thêm bình thường.</summary>
        public (HashSet<Item> Nghi, List<string> Loi) KiemThem(IReadOnlyCollection<SoLenhChon.Line> chon)
        {
            var nghi = new HashSet<Item>(ReferenceEqualityComparer.Instance); var loi = new List<string>();
            foreach (var g in chon.GroupBy(l => KiemKeCore.NormKey(l.It.Ma)).Where(g => g.Key.Length > 0))
            {
                var le = new List<string>();
                foreach (var l in g)
                {
                    var t = Of(l.It); if (t.Muc == Muc.Moi) continue;
                    nghi.Add(l.It);
                    if (t.Muc != Muc.MaDu) le.Add($"{l.P.Code} " + (t.Muc == Muc.DaThem ? "đã thêm ở " + t.Text : t.Text.TrimStart('⚠', ' ')));
                }
                bool Vuot(double co, double them, double ton) => co > 0 && co + them > ton + Eps;
                double c = _co.GetValueOrDefault(g.Key), s = g.Sum(l => l.It.Sl), tn = _ton.GetValueOrDefault(g.Key);
                if (Vuot(c, s, tn)) { foreach (var l in g) nghi.Add(l.It); le.Add($"đã có {Num(c)} + thêm {Num(s)} = {Num(c + s)}, tồn chỉ {Num(tn)}"); }
                else foreach (var h in g.Where(l => l.So.Length > 0).GroupBy(l => l.So))
                {
                    var k = g.Key + "|" + h.Key; double cr = _coRo.GetValueOrDefault(k), sr = h.Sum(l => l.It.Sl), tr = _tonRo.GetValueOrDefault(k);
                    if (!Vuot(cr, sr, tr)) continue;
                    foreach (var l in h) nghi.Add(l.It);
                    le.Add($"{h.Key}: đã có {Num(cr)} + thêm {Num(sr)} = {Num(cr + sr)}, tồn chỉ {Num(tr)}");
                }
                if (le.Count > 0) loi.Add(g.First().It.Ma + ": " + string.Join("; ", le.Take(3)) + (le.Count > 3 ? $"; và {le.Count - 3} dòng khác" : ""));
            }
            return (nghi, loi);
        }

        private static string Num(double v) => v.ToString("#,0.##", Inv);
    }

    public static KetQua Tinh(IReadOnlyList<SoLenhChon.Line> ton, IReadOnlyList<Row> rows) => new(ton, rows);
}
