using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.KiemKe.KiemKeCore;

namespace KhoLanh.Core.KiemTraViTri;

/// <summary>
/// 1.438 (người dùng duyệt mẫu «Kiểm tra vị trí»): so vị trí kiểm kê thực tế với vị trí trên phần mềm kho (Tồn theo vị trí) rồi tự liệt kê
/// từng dòng sai vị trí (mã · lô · vị trí trên phần mềm → vị trí thực tế · số kiện) để người dùng chuyển trên phần mềm kho, không phải tự dò.
/// App KHÔNG chuyển gì; phần không ghép được thành sai vị trí là lệch số lượng, cần đếm lại.
/// <para>1.444: so từng ô, vị trí ghi đủ; một mã · lô chỉ đổi khoang trong cùng tầng mà đúng số kiện (cả phần mềm lẫn thực tế) thì chấp nhận, không liệt kê.</para>
/// <para>Chỉ xét dãy đã đếm (dãy có ít nhất 1 dòng kiểm kê): ô trong dãy đó không có dòng nào = đếm trống. Z (chưa xếp chỗ) của mỗi kho coi là 1 chỗ,
/// chỉ dùng làm nơi phần mềm đang ghi hàng. Mã bỏ qua (Thành phẩm chính — kiểm theo mã, không theo vị trí) do <c>skip</c> quyết định.</para>
/// <para>1.457 (người dùng: «vị trí kiểm kê và vị trí phần mềm chính trùng khớp nhưng app báo lệch vị trí»): hàng phần mềm ghi ở dãy CHƯA ĐẾM không còn được ghép
/// thành «sai vị trí» — không có dòng kiểm kê ở đó thì không biết hàng có nằm đúng chỗ hay không (trước đây ghép bừa với ô thừa ở kho khác, khác cả lô / hợp đồng).
/// Ô thừa không ghép được nằm ở Lệch số lượng, ghi chú các ô phần mềm còn ghi mã đó ở dãy chưa đếm. Kiểm kê không ghi lô thì vẫn ghép theo mã,
/// nhưng hai bên có Hợp đồng khác nhau thì không ghép.</para>
/// </summary>
public static class KiemTraViTriCore
{
    public sealed record Sai(string Ma, string Ten, string Lo, string Tu, string Den, double Kien, string Note);
    public sealed record Lech(string Ma, string Ten, string Lo, string Vt, double PhanMem, double ThucTe, double Chenh, string Note = "");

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
        public string Ma = "", Lo = "", Ten = "", Code = "", Kho = "", Khu = "", Tang = ""; public int D; public bool Z;
        public double Exp, Cnt, Amt, Left; public int NPair;
        /// <summary>1.457: hợp đồng (đã chuẩn hóa) của phần chênh — phần mềm: cuối Tên hàng; kiểm kê: cột Hợp đồng. Rỗng = không biết.</summary>
        public HashSet<string> Hd = new(StringComparer.Ordinal);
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

        // hợp đồng của 1 mã · lô ở 1 ô: phần mềm (cuối Tên hàng «… - Đặc tính - Hợp đồng») / kiểm kê (cột Hợp đồng, không có thì cuối Tên hàng)
        HashSet<string> HdSoft(SoDoCore.Pos p, string ma, string lo) =>
            p.It.Where(it => SoDoCore.KeyMa(it.Ma) == ma && it.Lo.Trim().ToUpperInvariant() == lo).Select(it => HdKey(ViTri.ViTriService.SplitName(it.Ten).Hd)).Where(h => h.Length > 0).ToHashSet(StringComparer.Ordinal);
        HashSet<string> HdCount(VtCell c, string ma, string lo) =>
            c.Lines.Where(l => SoDoCore.KeyMa(l.Ma) == ma && l.Lo.Trim().ToUpperInvariant() == lo).Select(l => HdKey(l.Hd.Length > 0 ? l.Hd : ViTri.ViTriService.SplitName(l.Ten).Hd)).Where(h => h.Length > 0).ToHashSet(StringComparer.Ordinal);

        var thieu = new List<Part>(); var thua = new List<Part>(); var chuaDem = new List<Part>(); var khos = new SortedSet<string>(StringComparer.Ordinal);
        foreach (var c in vt.Cells.Values)
        {
            if (!covered.Contains(DayKey(c.P.Kho, c.P.Khu, c.P.D)))
            {
                // 1.457: dãy chưa đếm — không biết thực tế, KHÔNG dùng làm nguồn ghép sai vị trí; chỉ để ghi chú cho ô thừa cùng mã
                foreach (var i in c.Items.Where(i => i.Exp > VtTol && !skip(i.Ma)))
                    chuaDem.Add(new Part { Ma = i.Ma, Lo = i.Lo, Code = c.P.Code, Kho = c.P.Kho, Khu = c.P.Khu, D = c.P.D, Exp = i.Exp, Amt = i.Exp, Hd = HdSoft(c.P, i.Ma, i.Lo) });
                continue;
            }
            o.NCells++; khos.Add(c.P.Kho);
            foreach (var i in c.Items)
            {
                if (skip(i.Ma)) continue;
                if (Math.Abs(i.Diff) <= VtTol) { if (i.Exp > VtTol) o.NDung++; continue; }
                var part = new Part { Ma = i.Ma, Lo = i.Lo, Ten = TenOf(i.Ma), Code = c.P.Code, Kho = c.P.Kho, Khu = c.P.Khu, D = c.P.D, Tang = c.P.TangKey, Exp = i.Exp, Cnt = i.Cnt, Amt = Math.Abs(i.Diff) };
                part.Left = part.Amt;
                part.Hd = i.Diff < 0 ? HdSoft(c.P, i.Ma, i.Lo) : HdCount(c, i.Ma, i.Lo);
                (i.Diff < 0 ? thieu : thua).Add(part);
            }
        }
        // Z: mọi ô Z của 1 kho là 1 chỗ «chưa xếp» — phần mềm ghi hàng ở đó, thực tế có thể đã nằm ở ô đã đếm.
        foreach (var g in b.Pos.Where(p => p.Z).SelectMany(p => p.It.Select(it => (p.Kho, Ma: SoDoCore.KeyMa(it.Ma), Lo: it.Lo.Trim().ToUpperInvariant(), Kien: SoDoCore.KienOf(it.Sl, qcOf(it.Ma)))))
                     .GroupBy(x => (x.Kho, x.Ma, x.Lo)))
        {
            if (skip(g.Key.Ma)) continue;
            var amt = R2(g.Sum(x => x.Kien)); if (amt <= VtTol) continue;
            var hd = b.Pos.Where(p => p.Z && p.Kho == g.Key.Kho).SelectMany(p => HdSoft(p, g.Key.Ma, g.Key.Lo)).ToHashSet(StringComparer.Ordinal);
            thieu.Add(new Part { Ma = g.Key.Ma, Lo = g.Key.Lo, Ten = TenOf(g.Key.Ma), Code = ZCode(g.Key.Kho), Kho = g.Key.Kho, Khu = "Z", Z = true, Exp = amt, Amt = amt, Left = amt, Hd = hd });
        }

        var pairs = new List<(Part From, Part To, double Kien, bool Exact)>();
        foreach (var ma in thua.Select(x => x.Ma).Distinct().OrderBy(x => x, StringComparer.Ordinal))
        {
            var to = thua.Where(x => x.Ma == ma).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
            var from = thieu.Where(x => x.Ma == ma).ToList();
            if (from.Count == 0) continue;
            void Pair(Part f, Part t, double k, bool exact = false) { k = R2(k); if (k <= VtTol) return; f.Left = R2(f.Left - k); t.Left = R2(t.Left - k); f.NPair++; t.NPair++; pairs.Add((f, t, k, exact)); }
            // 1) cặp bằng đúng số kiện ở dãy đã đếm / Z (đúng lô trước, gần trước)
            foreach (var t in to)
            {
                var f = from.Where(f => f.Left > VtTol && Lo(f, t) >= 0 && Math.Abs(f.Left - t.Left) <= VtTol)
                    .OrderBy(f => Lo(f, t)).ThenBy(f => Near(f, t)).ThenBy(f => f.Code, StringComparer.Ordinal).FirstOrDefault();
                if (f is not null) Pair(f, t, t.Left, exact: Math.Abs(f.Amt - t.Amt) <= VtTol);
            }
            // 2) còn lại: chỗ thừa lớn trước, lấy từ chỗ thiếu đúng lô → gần nhất → nhiều nhất
            foreach (var t in to.Where(t => t.Left > VtTol).OrderByDescending(t => t.Left).ThenBy(t => t.Code, StringComparer.Ordinal))
                foreach (var f in from.Where(f => f.Left > VtTol && Lo(f, t) >= 0).OrderBy(f => Lo(f, t)).ThenBy(f => Near(f, t)).ThenByDescending(f => f.Left).ThenBy(f => f.Code, StringComparer.Ordinal).ToList())
                {
                    if (t.Left <= VtTol) break;
                    Pair(f, t, Math.Min(f.Left, t.Left));
                }
        }

        foreach (var (f, t, k, exact) in pairs)
        {
            // 1.444 (người dùng): chỉ khác khoang trong cùng tầng (vd J.01.2.1 ↔ J.01.2.3) và đúng số kiện → chấp nhận, không tính sai vị trí
            if (exact && SameTang(f, t)) { o.NDung++; continue; }
            var notes = new List<string>();
            if (f.Z) notes.Add("Phần mềm còn ở Z");
            if (f.NPair > 1) notes.Add($"Mã này ở {f.NPair} ô thực tế");
            if (!f.Z && f.Left > VtTol) notes.Add($"Phần mềm ghi {Num(f.Exp)} kiện ở {f.Code}, đếm thấy {Num(f.Cnt)}");
            else if (!f.Z && f.Cnt > VtTol) notes.Add($"Phần mềm ghi {Num(f.Exp)} kiện ở {f.Code}, {Num(f.Cnt)} kiện vẫn đúng chỗ");
            if (t.NPair > 1) notes.Add($"Ô thực tế gom từ {t.NPair} chỗ trên phần mềm");
            if (t.Left > VtTol) notes.Add($"Đếm thấy {Num(t.Cnt)} kiện ở {t.Code}, phần mềm ghi {Num(t.Exp)}");
            var lo = f.Lo.Length > 0 ? f.Lo : t.Lo;
            if (f.Lo.Length == 0 || t.Lo.Length == 0) if (f.Lo != t.Lo) notes.Add("Kiểm kê không ghi lô — ghép theo mã");
            o.SaiViTri.Add(new Sai(f.Ma, f.Ten.Length > 0 ? f.Ten : t.Ten, LoOf(lo), f.Code, t.Code, k, string.Join(" · ", notes)));
        }
        o.SaiViTri = o.SaiViTri.OrderBy(x => x.Tu, StringComparer.Ordinal).ThenBy(x => x.Ma, StringComparer.Ordinal).ThenBy(x => x.Den, StringComparer.Ordinal).ToList();

        foreach (var p in thieu.Where(p => !p.Z && p.Left > VtTol)) o.LechSl.Add(new Lech(p.Ma, p.Ten, LoOf(p.Lo), p.Code, p.Exp, p.Cnt, R2(-p.Left)));
        foreach (var p in thua.Where(p => p.Left > VtTol))
        {
            // 1.457: phần mềm còn ghi mã này (cùng lô / hợp đồng được) ở dãy chưa đếm → ghi chú để người dùng xem, không tự cho là sai vị trí
            var cd = chuaDem.Where(x => x.Ma == p.Ma && Lo(x, p) >= 0).OrderBy(x => x.Code, StringComparer.Ordinal).ToList();
            var note = cd.Count == 0 ? ""
                : $"Phần mềm còn ghi mã này ở dãy chưa đếm: {string.Join(", ", cd.Take(3).Select(x => x.Code))}{(cd.Count > 3 ? $" … ({cd.Count} ô)" : "")}";
            o.LechSl.Add(new Lech(p.Ma, p.Ten, LoOf(p.Lo), p.Code, p.Exp, p.Cnt, R2(p.Left), note));
        }
        o.LechSl = o.LechSl.OrderBy(x => x.Vt, StringComparer.Ordinal).ThenBy(x => x.Ma, StringComparer.Ordinal).ThenBy(x => x.Lo, StringComparer.Ordinal).ToList();
        o.Khos = khos.ToList();
        return o;
    }

    /// <summary>Lô ghép được: 0 = cùng lô, 1 = một bên không ghi lô, −1 = khác lô hoặc (1.457) hai bên đều biết hợp đồng mà khác nhau (không ghép).</summary>
    private static int Lo(Part f, Part t)
    {
        if (f.Hd.Count > 0 && t.Hd.Count > 0 && !f.Hd.Overlaps(t.Hd)) return -1;
        return f.Lo == t.Lo ? 0 : f.Lo.Length == 0 || t.Lo.Length == 0 ? 1 : -1;
    }

    /// <summary>1.457: hợp đồng để so — chữ hoa, bỏ khoảng trắng, bỏ phần «(…)» cuối (VD «F37AQ086(TP034)» → «F37AQ086»).</summary>
    public static string HdKey(string? hd)
    {
        var s = System.Text.RegularExpressions.Regex.Replace((hd ?? "").ToUpperInvariant(), @"\s+", "");
        var i = s.IndexOf('('); if (i > 0) s = s[..i];
        return s;
    }

    /// <summary>Độ gần giữa chỗ phần mềm ghi và chỗ thực tế: cùng tầng → cùng dãy → cùng khu → Z cùng kho → cùng kho → Z kho khác → khác kho.</summary>
    private static int Near(Part f, Part t) =>
        !f.Z && f.Tang == t.Tang ? 0 : !f.Z && f.Kho == t.Kho && f.Khu == t.Khu && f.D == t.D ? 1 : !f.Z && f.Kho == t.Kho && f.Khu == t.Khu ? 2
        : f.Z && f.Kho == t.Kho ? 3 : f.Kho == t.Kho ? 4 : f.Z ? 5 : 6;

    /// <summary>Cùng kho · khu · dãy · tầng, chỉ khác khoang (Z không tính).</summary>
    private static bool SameTang(Part f, Part t) => !f.Z && !t.Z && f.Tang == t.Tang;
    private static string Num(double n) => n.ToString("#,0.##");

    /// <summary>Dòng hợp lọc: kho ("" = tất cả) + chữ tìm (mã, tên, lô, vị trí).</summary>
    public static bool Pass(Sai x, string kho, string q) =>
        (kho.Length == 0 || x.Tu.StartsWith(kho + ".", StringComparison.Ordinal) || x.Den.StartsWith(kho + ".", StringComparison.Ordinal))
        && (q.Length == 0 || Has(q, x.Ma, x.Ten, x.Lo, x.Tu, x.Den));
    public static bool Pass(Lech x, string kho, string q) =>
        (kho.Length == 0 || x.Vt.StartsWith(kho + ".", StringComparison.Ordinal)) && (q.Length == 0 || Has(q, x.Ma, x.Ten, x.Lo, x.Vt, x.Note));
    private static bool Has(string q, params string[] s) => s.Any(v => v.Contains(q, StringComparison.CurrentCultureIgnoreCase));
}
