using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.KiemKe.KiemKeCore;

namespace KhoLanh.Core.KiemTraViTri;

/// <summary>
/// 1.438 (người dùng duyệt mẫu «Kiểm tra vị trí»): so vị trí kiểm kê thực tế với vị trí trên phần mềm kho (Tồn theo vị trí) rồi tự liệt kê
/// từng dòng sai vị trí (mã · lô · vị trí trên phần mềm → vị trí thực tế · số kiện) để người dùng chuyển trên phần mềm kho, không phải tự dò.
/// App KHÔNG chuyển gì; phần không ghép được thành sai vị trí là lệch số lượng, cần đếm lại.
/// <para>1.439: so theo tầng (Kho.Khu.Dãy.Tầng) — các khoang cùng tầng đổi chỗ qua lại không tính sai, miễn tổng số của tầng khớp.</para>
/// <para>Chỉ xét dãy đã đếm (dãy có ít nhất 1 dòng kiểm kê): ô trong dãy đó không có dòng nào = đếm trống. Z (chưa xếp chỗ) của mỗi kho coi là 1 chỗ,
/// chỉ dùng làm nơi phần mềm đang ghi hàng; ô ở dãy chưa đếm cũng vậy nhưng xếp sau cùng (ghi chú «chưa đếm»). Mã bỏ qua (Thành phẩm chính — kiểm theo mã, không theo vị trí) do <c>skip</c> quyết định.</para>
/// </summary>
public static class KiemTraViTriCore
{
    public sealed record Sai(string Ma, string Ten, string Lo, string Tu, string Den, double Kien, string Note);
    public sealed record Lech(string Ma, string Ten, string Lo, string Vt, double PhanMem, double ThucTe, double Chenh);

    public sealed class Result
    {
        public List<Sai> SaiViTri = new();
        public List<Lech> LechSl = new();
        /// <summary>Số ô / dãy đã so (dãy có dòng kiểm kê), số dòng mã · lô đúng vị trí.</summary>
        public int NCells, NDays, NDung;
        /// <summary>Dòng kiểm kê không so được (không có / sai dạng / không có trên Sơ đồ kho).</summary>
        public List<(Line R, string Why)> Bad = new();
        /// <summary>Các kho có ô đã so (để chọn lọc kho).</summary>
        public List<string> Khos = new();
        public double KienSai => R2(SaiViTri.Sum(x => x.Kien));
    }

    /// <summary>Phần chênh của 1 mã · lô ở 1 chỗ: thiếu (phần mềm có hơn thực tế) hoặc thừa (thực tế có hơn phần mềm).</summary>
    private sealed class Part
    {
        public string Ma = "", Lo = "", Ten = "", Code = "", Kho = "", Khu = "", Tang = "", Where = ""; public int D; public bool Z, ChuaDem;
        public double Exp, Cnt, Amt, Left; public int NPair;
    }

    public static string ZCode(string kho) => kho + ".Z";

    public static Result Run(SoDoCore.Built b, IEnumerable<Line> ex, Func<string, SoDoCore.Qc?> qcOf, Func<string, bool>? skip = null)
    {
        skip ??= _ => false;
        var lines = ex.ToList();
        var vt = CompareVt(b, lines, qcOf);
        var o = new Result { Bad = vt.Bad };
        var covered = vt.Cells.Values.Where(c => c.NCnt > 0).Select(c => DayKey(c.P.Kho, c.P.Khu, c.P.D)).ToHashSet(StringComparer.Ordinal);
        o.NDays = covered.Count;

        var ten = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in b.Pos) foreach (var it in p.It) if (it.Ten.Trim().Length > 0) ten.TryAdd(SoDoCore.KeyMa(it.Ma), it.Ten.Trim());
        foreach (var r in lines) if (r.Ten.Trim().Length > 0) ten.TryAdd(SoDoCore.KeyMa(r.Ma), r.Ten.Trim());
        string TenOf(string ma) => ten.GetValueOrDefault(ma) ?? "";
        // lô hiển thị đúng chữ như file (so sánh dùng chữ hoa)
        var loShow = new Dictionary<string, string>(StringComparer.Ordinal);
        foreach (var p in b.Pos) foreach (var it in p.It) loShow.TryAdd(it.Lo.Trim().ToUpperInvariant(), it.Lo.Trim());
        foreach (var r in lines) loShow.TryAdd(r.Lo.Trim().ToUpperInvariant(), r.Lo.Trim());
        string LoOf(string lo) => loShow.GetValueOrDefault(lo) ?? lo;

        var thieu = new List<Part>(); var thua = new List<Part>(); var khos = new SortedSet<string>(StringComparer.Ordinal);
        // 1.439 (người dùng): các khoang cùng tầng (vd J.01.2.1 … J.01.2.4) đổi chỗ qua lại không tính sai vị trí — so theo tầng,
        // mỗi mã · lô cộng số phần mềm / thực tế của mọi ô trong tầng; chỉ phần chênh của cả tầng mới là sai vị trí / lệch số lượng.
        foreach (var tg in vt.Cells.Values.GroupBy(c => c.P.TangKey, StringComparer.Ordinal))
        {
            var p0 = tg.First().P;
            var chuaDem = !covered.Contains(DayKey(p0.Kho, p0.Khu, p0.D));
            if (!chuaDem) { o.NCells += tg.Count(); khos.Add(p0.Kho); }
            foreach (var g in tg.SelectMany(c => c.Items.Select(i => (c.P.Code, I: i))).GroupBy(x => (x.I.Ma, x.I.Lo)))
            {
                var ma = g.Key.Ma; if (skip(ma)) continue;
                double exp = R2(g.Sum(x => x.I.Exp)), cnt = R2(g.Sum(x => x.I.Cnt));
                // chỗ ghi trên bảng: 1 ô thì ghi ô đó, nhiều ô thì ghi tầng
                string At(Func<VtItem, bool> on) { var cs = g.Where(x => on(x.I)).Select(x => x.Code).Distinct().ToList(); return cs.Count == 1 ? cs[0] : p0.TangKey; }
                var part = new Part { Ma = ma, Lo = g.Key.Lo, Ten = TenOf(ma), Kho = p0.Kho, Khu = p0.Khu, D = p0.D, Tang = p0.TangKey };
                part.Where = At(i => i.Exp > VtTol || i.Cnt > VtTol);   // nơi tính tổng phần mềm / thực tế: 1 ô hoặc cả tầng
                if (chuaDem)
                {
                    // dãy chưa đếm: không biết thực tế — chỉ dùng làm nơi phần mềm ghi hàng khi chỗ thừa đã đếm không tìm được nguồn ở dãy đã đếm / Z
                    if (exp <= VtTol) continue;
                    part.Code = At(i => i.Exp > VtTol); part.ChuaDem = true; part.Exp = exp; part.Amt = part.Left = exp;
                    thieu.Add(part); continue;
                }
                var diff = R2(cnt - exp);
                if (Math.Abs(diff) <= VtTol) { if (exp > VtTol) o.NDung++; continue; }
                part.Code = diff < 0 ? At(i => i.Exp > VtTol) : At(i => i.Cnt > i.Exp + VtTol);
                part.Exp = exp; part.Cnt = cnt; part.Amt = part.Left = Math.Abs(diff);
                (diff < 0 ? thieu : thua).Add(part);
            }
        }
        // Z: mọi ô Z của 1 kho là 1 chỗ «chưa xếp» — phần mềm ghi hàng ở đó, thực tế có thể đã nằm ở ô đã đếm.
        foreach (var g in b.Pos.Where(p => p.Z).SelectMany(p => p.It.Select(it => (p.Kho, Ma: SoDoCore.KeyMa(it.Ma), Lo: it.Lo.Trim().ToUpperInvariant(), Kien: SoDoCore.KienOf(it.Sl, qcOf(it.Ma)))))
                     .GroupBy(x => (x.Kho, x.Ma, x.Lo)))
        {
            if (skip(g.Key.Ma)) continue;
            var amt = R2(g.Sum(x => x.Kien)); if (amt <= VtTol) continue;
            thieu.Add(new Part { Ma = g.Key.Ma, Lo = g.Key.Lo, Ten = TenOf(g.Key.Ma), Code = ZCode(g.Key.Kho), Kho = g.Key.Kho, Khu = "Z", Z = true, Exp = amt, Amt = amt, Left = amt });
        }

        var pairs = new List<(Part From, Part To, double Kien)>();
        foreach (var ma in thua.Select(x => x.Ma).Distinct().OrderBy(x => x, StringComparer.Ordinal))
        {
            var to = thua.Where(x => x.Ma == ma).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
            var from = thieu.Where(x => x.Ma == ma).ToList();
            if (from.Count == 0) continue;
            void Pair(Part f, Part t, double k) { k = R2(k); if (k <= VtTol) return; f.Left = R2(f.Left - k); t.Left = R2(t.Left - k); f.NPair++; t.NPair++; pairs.Add((f, t, k)); }
            // 1) cặp bằng đúng số kiện ở dãy đã đếm / Z (đúng lô trước, gần trước)
            foreach (var t in to)
            {
                var f = from.Where(f => !f.ChuaDem && f.Left > VtTol && Lo(f, t) >= 0 && Math.Abs(f.Left - t.Left) <= VtTol)
                    .OrderBy(f => Lo(f, t)).ThenBy(f => Near(f, t)).ThenBy(f => f.Code, StringComparer.Ordinal).FirstOrDefault();
                if (f is not null) Pair(f, t, t.Left);
            }
            // 2) còn lại: chỗ thừa lớn trước, lấy từ chỗ thiếu đúng lô → gần nhất → nhiều nhất
            foreach (var t in to.Where(t => t.Left > VtTol).OrderByDescending(t => t.Left).ThenBy(t => t.Code, StringComparer.Ordinal))
                foreach (var f in from.Where(f => f.Left > VtTol && Lo(f, t) >= 0).OrderBy(f => Lo(f, t)).ThenBy(f => Near(f, t)).ThenByDescending(f => f.Left).ThenBy(f => f.Code, StringComparer.Ordinal).ToList())
                {
                    if (t.Left <= VtTol) break;
                    Pair(f, t, Math.Min(f.Left, t.Left));
                }
        }

        foreach (var (f, t, k) in pairs)
        {
            if (!f.Z && !f.ChuaDem && f.Tang == t.Tang) { o.NDung++; continue; }   // cùng tầng (chỉ khác ghi lô) — không phải sai vị trí
            var notes = new List<string>();
            if (f.Z) notes.Add("Phần mềm còn ở Z");
            if (f.NPair > 1) notes.Add($"Mã này ở {f.NPair} ô thực tế");
            if (f.ChuaDem) notes.Add($"Dãy {DayKey(f.Kho, f.Khu, f.D)} chưa đếm — xem lại ô trên phần mềm");
            if (!f.Z && !f.ChuaDem && f.Left > VtTol) notes.Add($"Phần mềm ghi {Num(f.Exp)} kiện ở {Noi(f)}, đếm thấy {Num(f.Cnt)}");
            else if (!f.Z && !f.ChuaDem && f.Cnt > VtTol) notes.Add($"Phần mềm ghi {Num(f.Exp)} kiện ở {Noi(f)}, {Num(f.Cnt)} kiện vẫn đúng chỗ");
            if (t.NPair > 1) notes.Add($"Ô thực tế gom từ {t.NPair} chỗ trên phần mềm");
            if (t.Left > VtTol) notes.Add($"Đếm thấy {Num(t.Cnt)} kiện ở {Noi(t)}, phần mềm ghi {Num(t.Exp)}");
            var lo = f.Lo.Length > 0 ? f.Lo : t.Lo;
            if (f.Lo.Length == 0 || t.Lo.Length == 0) if (f.Lo != t.Lo) notes.Add("Kiểm kê không ghi lô — ghép theo mã");
            o.SaiViTri.Add(new Sai(f.Ma, f.Ten.Length > 0 ? f.Ten : t.Ten, LoOf(lo), f.Code, t.Code, k, string.Join(" · ", notes)));
        }
        o.SaiViTri = o.SaiViTri.OrderBy(x => x.Tu, StringComparer.Ordinal).ThenBy(x => x.Ma, StringComparer.Ordinal).ThenBy(x => x.Den, StringComparer.Ordinal).ToList();

        foreach (var p in thieu.Where(p => !p.Z && !p.ChuaDem && p.Left > VtTol)) o.LechSl.Add(new Lech(p.Ma, p.Ten, LoOf(p.Lo), p.Where, p.Exp, p.Cnt, R2(-p.Left)));
        foreach (var p in thua.Where(p => p.Left > VtTol)) o.LechSl.Add(new Lech(p.Ma, p.Ten, LoOf(p.Lo), p.Where, p.Exp, p.Cnt, R2(p.Left)));
        o.LechSl = o.LechSl.OrderBy(x => x.Vt, StringComparer.Ordinal).ThenBy(x => x.Ma, StringComparer.Ordinal).ThenBy(x => x.Lo, StringComparer.Ordinal).ToList();
        o.Khos = khos.ToList();
        return o;
    }

    /// <summary>Lô ghép được: 0 = cùng lô, 1 = một bên không ghi lô, −1 = khác lô (không ghép).</summary>
    private static int Lo(Part f, Part t) => f.Lo == t.Lo ? 0 : f.Lo.Length == 0 || t.Lo.Length == 0 ? 1 : -1;

    /// <summary>Độ gần giữa chỗ phần mềm ghi và chỗ thực tế: cùng tầng → cùng dãy → cùng khu → Z cùng kho → cùng kho → Z kho khác → khác kho; dãy chưa đếm xếp sau cùng.</summary>
    private static int Near(Part f, Part t) => (f.ChuaDem ? 10 : 0) + (
        !f.Z && f.Tang == t.Tang ? 0 : !f.Z && f.Kho == t.Kho && f.Khu == t.Khu && f.D == t.D ? 1 : !f.Z && f.Kho == t.Kho && f.Khu == t.Khu ? 2
        : f.Z && f.Kho == t.Kho ? 3 : f.Kho == t.Kho ? 4 : f.Z ? 5 : 6);

    private static string Noi(Part p) => p.Where == p.Tang ? "tầng " + p.Where : p.Where;
    private static string Num(double n) => n.ToString("#,0.##");

    /// <summary>Dòng hợp lọc: kho ("" = tất cả) + chữ tìm (mã, tên, lô, vị trí).</summary>
    public static bool Pass(Sai x, string kho, string q) =>
        (kho.Length == 0 || x.Tu.StartsWith(kho + ".", StringComparison.Ordinal) || x.Den.StartsWith(kho + ".", StringComparison.Ordinal))
        && (q.Length == 0 || Has(q, x.Ma, x.Ten, x.Lo, x.Tu, x.Den));
    public static bool Pass(Lech x, string kho, string q) =>
        (kho.Length == 0 || x.Vt.StartsWith(kho + ".", StringComparison.Ordinal)) && (q.Length == 0 || Has(q, x.Ma, x.Ten, x.Lo, x.Vt));
    private static bool Has(string q, params string[] s) => s.Any(v => v.Contains(q, StringComparison.CurrentCultureIgnoreCase));
}
