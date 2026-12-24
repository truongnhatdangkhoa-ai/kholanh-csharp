using System.Globalization;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.446 (người dùng duyệt mẫu 17/12/2026, https://claude.ai/artifact/GiLgaCpY1UzwMMz6LG5PNc): bỏ cửa sổ «Thêm hàng nhập sau kiểm kê» + nạp file nhập —
/// tìm theo SỐ LỆNH ngay trong «Chọn vị trí trên sơ đồ (F4)», 2 kiểu chọn: Sơ đồ (ô có số lệnh tô cam) và Danh sách vị trí (bảng như Tồn theo vị trí, tích đầu dòng).
/// Hàng của số lệnh lấy từ Tồn theo vị trí (Lô bắt đầu bằng số lệnh, <see cref="NhapSauKk.Ghep"/>); dòng thêm ghi Ghi chú «nhập sau KK · 5RO-…» (chống thêm trùng).
/// Hàm thuần, không phụ thuộc giao diện.
/// </summary>
public static class SoLenhChon
{
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Dòng hàng của các số lệnh đang tìm (bỏ khu Z), đã đánh dấu đã thêm / nghi trùng. Không tìm → rỗng.</summary>
    public static List<NhapSauKk.Dong> Dongs(IEnumerable<Pos> pos, IReadOnlyList<string> tim, IReadOnlySet<string> added,
        IEnumerable<(string Vt, string Ma, string Ghi, double Con)> kk)
    {
        if (tim.Count == 0) return new();
        var o = NhapSauKk.Ghep(pos, new Dictionary<string, NhapSauKk.Phieu>(), new NhapSauKk.DemNgay(), "", added, tim);
        NhapSauKk.DanhTrung(o, kk);
        return o;
    }

    /// <summary>Vị trí có hàng của số lệnh đang tìm → số dòng CHƯA thêm vào trang (0 = có nhưng đã thêm hết).</summary>
    public static Dictionary<string, int> Codes(IEnumerable<NhapSauKk.Dong> dongs)
    {
        var o = new Dictionary<string, int>(StringComparer.Ordinal);
        foreach (var d in dongs) o[d.Code] = o.GetValueOrDefault(d.Code) + (d.Added ? 0 : 1);
        return o;
    }

    /// <summary>Số ô CHƯA thêm hết của số lệnh đang tìm theo từng dãy của 1 khu (cho nút dãy).</summary>
    public static Dictionary<int, int> DayCounts(IEnumerable<NhapSauKk.Dong> dongs, string kho, string khu) =>
        dongs.Where(d => !d.Added && d.Kho == kho && d.Khu == khu).GroupBy(d => d.D).ToDictionary(g => g.Key, g => g.Select(d => d.Code).Distinct().Count());

    /// <summary>Ô đầu tiên (Kho › Khu › Dãy › Tầng › Khoang) còn hàng chưa thêm của số lệnh đang tìm — để sơ đồ nhảy tới.</summary>
    public static NhapSauKk.Dong? First(IEnumerable<NhapSauKk.Dong> dongs) => dongs.Where(d => !d.Added).FirstOrDefault() ?? dongs.FirstOrDefault();

    /// <summary>Số lệnh khớp ô tìm có trong Tồn theo vị trí (để báo «5RO-010208 có ở N ô»).</summary>
    public static List<string> SoList(IEnumerable<NhapSauKk.Dong> dongs) => dongs.Select(d => d.So).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();

    /// <summary>Số dòng ở khu Z (chưa vào vị trí) của số lệnh đang tìm — không thêm được, chỉ báo.</summary>
    public static int KhuZ(IEnumerable<Pos> pos, IReadOnlyList<string> tim) =>
        tim.Count == 0 ? 0 : pos.Where(p => p.Z).Sum(p => p.It.Count(it => NhapSauKk.SoOf(it.Lo) is { Length: > 0 } so && NhapSauKk.Khop(so, tim)));

    // ------------------------------------------------------------------ kiểu chọn «Danh sách vị trí»

    /// <summary>1 dòng của bảng Danh sách vị trí = 1 dòng của Tồn theo vị trí (vị trí + hàng). <see cref="D"/> = dòng số lệnh đang tìm của nó (null = không thuộc số lệnh tìm).</summary>
    public sealed record Line(Pos P, Item It, string So, NhapSauKk.Dong? D)
    {
        /// <summary>Không tích được: dòng số lệnh đã thêm vào trang. 1.454: dòng khu Z (chưa có vị trí) tích được như dòng thường.</summary>
        public bool Locked => D?.Added ?? false;
    }

    /// <summary>Dòng của bảng Danh sách vị trí. <paramref name="onlyTim"/> + đang tìm → chỉ hàng của số lệnh tìm (mọi kho / khu, kể cả khu Z để biết);
    /// không thì mọi dòng có hàng của <paramref name="kho"/> ("" = tất cả kho, 1.450) (+ <paramref name="khu"/>, "" = tất cả khu kể cả khu Z (1.454), «Z» = khu Z). Sắp Kho › Khu › Dãy › Tầng › Khoang.</summary>
    public static List<Line> Lines(IEnumerable<Pos> pos, IReadOnlyList<string> tim, IEnumerable<NhapSauKk.Dong> dongs, bool onlyTim, string kho, string khu)
    {
        var by = dongs.ToDictionary(d => d.Key, StringComparer.Ordinal);
        var o = new List<Line>();
        foreach (var p in pos.OrderBy(p => p.Z).ThenBy(p => p.Kho, StringComparer.Ordinal).ThenBy(p => p.Khu, StringComparer.Ordinal).ThenBy(p => p.D).ThenBy(p => p.T).ThenBy(p => p.K).ThenBy(p => p.Code, StringComparer.Ordinal))
        {
            foreach (var it in p.It)
            {
                var so = NhapSauKk.SoOf(it.Lo);
                var hit = so.Length > 0 && tim.Count > 0 && NhapSauKk.Khop(so, tim);
                if (onlyTim && tim.Count > 0) { if (!hit) continue; }
                else
                {
                    if ((kho.Length > 0 && p.Kho != kho) || (khu.Length > 0 && p.Khu != khu)) continue;   // 1.454: «Tất cả khu» gồm cả khu Z
                }
                o.Add(new Line(p, it, so, hit && !p.Z ? by.GetValueOrDefault(NhapSauKk.KeyOf(so, p.Code, it.Ma)) : null));
            }
        }
        return o;
    }

    /// <summary>Ô của 1 dòng đã chọn để thêm vào trang. Dòng số lệnh đang tìm (gộp cùng số lệnh + vị trí + mã thành 1) → như «nhập sau KK»
    /// (Ghi chú «nhập sau KK · 5RO-…» nếu <paramref name="ghi"/>); dòng khác → như «Kèm hàng theo sổ» (không ghi lô).</summary>
    /// <remarks>1.451: <paramref name="ngayOf"/> (Lô → «dd/MM/yyyy» theo số RO, "" = chưa biết) điền cột Ngày nhập (<paramref name="ngayCol"/>) cho dòng thường.</remarks>
    public static List<List<(int C, string V)>> Rows(IEnumerable<Line> picked, SoDoChon.Cot cot, int ngayCol, bool ghi, Func<string, string, string> sizeOf, Func<string, string>? ngayOf = null, Func<string, string>? loaiOf = null)
    {
        var o = new List<List<(int, string)>>(); var seen = new HashSet<string>(StringComparer.Ordinal);
        foreach (var l in picked)
        {
            if (l.Locked) continue;
            if (l.D is { } d)
            {
                if (!seen.Add(d.Key)) continue;
                o.Add(DongCells(cot, ngayCol, d, ghi, sizeOf));
                continue;
            }
            var cs = SoDoChon.Cells(cot, new KkRow { Code = l.P.Code, T = l.P.T, K = l.P.K, Known = true, Ma = l.It.Ma, Ten = l.It.Ten, Lo = l.It.Lo, Sl0 = l.It.Sl, Tl = l.It.Tl, First = true }, sizeOf, loaiOf);
            if (ngayCol >= 0 && ngayOf?.Invoke(l.It.Lo) is { Length: > 0 } ng) cs.Add((ngayCol, ng));
            o.Add(cs);
        }
        return o;
    }

    /// <summary>Ô của 1 dòng số lệnh (<see cref="NhapSauKk.Cells"/>); bỏ Ghi chú khi người dùng tắt «Ghi chú nhập sau KK».</summary>
    public static List<(int C, string V)> DongCells(SoDoChon.Cot cot, int ngayCol, NhapSauKk.Dong d, bool ghi, Func<string, string, string> sizeOf)
    {
        var cs = NhapSauKk.Cells(cot, ngayCol, d, sizeOf);
        return ghi ? cs : cs.Where(x => x.C != cot.Ghi).ToList();
    }

    /// <summary>Kiểu chọn Sơ đồ + «Chỉ lấy hàng của số lệnh đang tìm»: các ô đã chọn → dòng số lệnh chưa thêm của ô có số lệnh (theo thứ tự sơ đồ),
    /// và các ô KHÔNG có hàng của số lệnh (thêm như thường).</summary>
    public static (List<NhapSauKk.Dong> Dongs, List<string> Other) SplitTim(IEnumerable<string> picked, IEnumerable<NhapSauKk.Dong> dongs)
    {
        var set = picked.ToHashSet(StringComparer.Ordinal); var all = dongs.ToList();
        var has = all.Select(d => d.Code).ToHashSet(StringComparer.Ordinal);
        return (all.Where(d => set.Contains(d.Code) && !d.Added).ToList(), set.Where(c => !has.Contains(c)).ToList());
    }

    /// <summary>Câu báo kết quả tìm: «5RO-010208 có ở 7 ô (1 ô đã thêm) …».</summary>
    public static string Info(IReadOnlyList<string> tim, IReadOnlyList<NhapSauKk.Dong> dongs, int khuZ)
    {
        if (tim.Count == 0) return "";
        var sos = SoList(dongs);
        if (dongs.Count == 0) return khuZ > 0 ? $"Số lệnh {string.Join(", ", tim)} chỉ có ở khu Z (chưa vào vị trí) — chưa thêm được." : $"Không thấy số lệnh {string.Join(", ", tim)} trong Tồn theo vị trí.";
        var o = (sos.Count <= 3 ? string.Join(", ", sos) : $"{sos.Count} số lệnh") + $" có ở {dongs.Select(d => d.Code).Distinct().Count()} ô";
        var done = dongs.Where(d => d.Added).Select(d => d.Code).Distinct().Count(d => dongs.Where(x => x.Code == d).All(x => x.Added));
        var ds = dongs.GroupBy(d => (d.Kho, d.Khu)).Select(g => $"{g.Key.Kho} · Khu {g.Key.Khu}: " + string.Join(", ", g.GroupBy(d => d.D).OrderBy(x => x.Key).Select(x => $"dãy {Two(x.Key)} ({x.Select(d => d.Code).Distinct().Count()})")));
        o += " — " + string.Join("; ", ds);
        if (done > 0) o += $" · {done} ô đã thêm hết (bỏ qua)";
        var tr = dongs.Count(d => !d.Added && d.Trung.Length > 0); if (tr > 0) o += $" · {tr} dòng nghi trùng hàng đã đếm (không chọn sẵn)";
        if (khuZ > 0) o += $" · {khuZ} dòng còn ở khu Z (chưa có vị trí)";
        var thieu = tim.Where(t => !sos.Any(so => NhapSauKk.Khop(so, new[] { t }))).ToList();
        if (thieu.Count > 0) o += $" · không thấy: {string.Join(", ", thieu)}";
        return o + ".";
    }

    public static string Num(double v) => v.ToString("#,0.##", Inv);
}
