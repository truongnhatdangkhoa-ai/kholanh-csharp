using System.Globalization;
using KhoLanh.Core.Grid;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.SoDo;

/// <summary>
/// 1.380: Nhập kiểm kê › popup «Chọn vị trí trên sơ đồ kho» — lấy vị trí (kèm hàng theo sổ nếu muốn) từ Sơ đồ kho điền vào trang đang nhập.
/// Thay cho nút cũ Sơ đồ kho › Phiếu In vị trí › «Chuyển sang Nhập liệu» (tạo nguyên trang 1 dãy). Hàm thuần, không phụ thuộc giao diện.
/// </summary>
public static class SoDoChon
{
    /// <summary>Chỉ số các cột cần điền, nhận theo TÊN cột (mẫu Kiểm kê mới + mẫu cũ: Tên hàng, Số thùng, Kg). -1 = trang không có cột đó.</summary>
    public sealed record Cot(int Vt, int Ma, int Ten, int Size, int Sl, int Tl, int Lo, int Ghi, int Dt = -1, int Hd = -1, int Ln = -1)
    {
        public static Cot Of(IEnumerable<string> headers)
        {
            var hs = headers.Select(h => GridFilter.Fold(h ?? "").Trim()).ToList();
            int H(params string[] names) => hs.FindIndex(h => names.Contains(h));
            return new Cot(H("vi tri", "vt", "vitri"), H("ma hang"), H("ten hang"), H("size"), H("so luong", "so thung"), H("trong luong", "kg"),
                H("lo", "so lo", "lo batch", "lo hang"), H("ghi chu"), hs.FindIndex(h => h.StartsWith("dac tinh", StringComparison.Ordinal)), H("hop dong", "so hop dong", "inv"), H("loai nhap"));
        }
    }

    /// <summary>Dòng theo sổ của các vị trí đã chọn, sắp Kho › Khu › Dãy › Tầng › Khoang. Ô có nhiều mã → nhiều dòng; ô trống (hoặc không kèm sổ) → 1 dòng chỉ có vị trí.
    /// Mã không có trong sơ đồ vẫn ra 1 dòng chỉ có vị trí.
    /// 1.386: <paramref name="moved"/> = hàng sau «Chuyển vị trí nhanh» (<see cref="Apply"/>) — vị trí có trong đó dùng hàng đã chuyển thay cho sổ.</summary>
    public static List<KkRow> RowsOf(IReadOnlyDictionary<string, Pos> byCode, IEnumerable<string> codes, bool withSo, IReadOnlyDictionary<string, List<Moved>>? moved = null)
    {
        var o = new List<KkRow>();
        foreach (var code in codes.Distinct(StringComparer.Ordinal).OrderBy(c => Key(byCode, c)))
        {
            var p = byCode.GetValueOrDefault(code);
            var its = moved is not null && moved.TryGetValue(code, out var mv) ? mv : p?.It.Select(x => new Moved(x, "")).ToList() ?? new();
            if (!withSo || p is null || its.Count == 0) { o.Add(new KkRow { Code = code, T = p?.T ?? 0, K = p?.K ?? 0, First = true }); continue; }
            for (var j = 0; j < its.Count; j++)
            {
                var x = its[j].It;
                o.Add(new KkRow { Code = p.Code, T = p.T, K = p.K, Known = true, Ma = x.Ma, Ten = x.Ten, Lo = x.Lo, Sl0 = x.Sl, Tl = x.Tl, First = j == 0, From = its[j].From });
            }
        }
        return o;
    }

    // ------------------------------------------------------------------ 1.386: «Chuyển vị trí nhanh» trong popup (giống Sơ đồ kho › Phiếu In vị trí)

    /// <summary>1 hàng trong ô sau khi chuyển: <see cref="From"/> = vị trí gốc ("" = hàng vốn ở ô này).</summary>
    public sealed record Moved(Item It, string From);
    /// <summary>1 đề xuất chuyển: nhóm <see cref="Grp"/> (size) của ô <see cref="From"/> sang ô trống <see cref="To"/> cùng tầng.</summary>
    public sealed record Chuyen(string From, string To, string Grp, List<Item> Items);

    /// <summary>Đề xuất chuyển của 1 dãy — CÙNG quy tắc phiếu In vị trí (<see cref="SoDoService.BuildKk"/> → <see cref="MoveSug"/>):
    /// duyệt tầng › khoang, ô ≥ 2 nhóm → nhóm ngoài nhóm nhiều hàng nhất sang ô trống cùng tầng gần nhất (mỗi ô trống nhận 1 nhóm).</summary>
    public static List<Chuyen> Sugs(IEnumerable<Pos> dayPos, Func<string, string, string> grpOf)
    {
        var all = dayPos.Where(p => !p.Z).ToList(); var taken = new HashSet<string>(); var o = new List<Chuyen>();
        foreach (var p in all.OrderBy(p => p.T).ThenBy(p => p.K))
        {
            if (p.It.Count == 0) continue;
            var sug = MoveSug(p, all, taken, grpOf);
            foreach (var (g, to) in sug)
                o.Add(new Chuyen(p.Code, to, g, p.It.Where(x => (grpOf(x.Ma, x.Ten) is { Length: > 0 } gg ? gg : x.Ma) == g).ToList()));
        }
        return o;
    }

    /// <summary>Hàng từng ô của dãy sau khi áp các đề xuất chuyển (ô không đổi vẫn có mặt, giữ thứ tự hàng theo sổ).</summary>
    public static Dictionary<string, List<Moved>> Apply(IEnumerable<Pos> dayPos, IEnumerable<Chuyen> moves)
    {
        var o = new Dictionary<string, List<Moved>>(StringComparer.Ordinal);
        foreach (var p in dayPos) o[p.Code] = p.It.Select(x => new Moved(x, "")).ToList();
        foreach (var m in moves)
        {
            if (!o.TryGetValue(m.From, out var src)) continue;
            src.RemoveAll(x => x.From.Length == 0 && m.Items.Contains(x.It));
            if (!o.TryGetValue(m.To, out var dst)) o[m.To] = dst = new();
            dst.AddRange(m.Items.Select(x => new Moved(x, m.From)));
        }
        return o;
    }
    private static string Key(IReadOnlyDictionary<string, Pos> byCode, string code) =>
        byCode.GetValueOrDefault(code) is { } p ? $"{p.Kho}|{p.Khu}|{p.D:000}|{p.T}|{p.K}" : "~" + code;

    /// <summary>Giá trị từng ô của 1 dòng (cột → giá trị). <paramref name="sizeOf"/>(mã, tên) → size. Không kèm hàng (Known = false) thì chỉ có vị trí.
    /// 1.383 (người dùng chốt): chữ «lô» của Tồn theo vị trí (VD «5RO-010138 NSX/14/C1/…») BỎ HẲN — không điền cột Lô / Đặc tính / Ghi chú.
    /// Cột Đặc tính = đặc tính thật của hàng theo Tồn theo vị trí (phần «Đặc tính» trong tên «… - Đặc tính - Hợp đồng», như cột Đặc tính ở module đó).
    /// 1.486: <paramref name="loaiOf"/> (Lô → loại nhập theo số RO) điền cột Loại nhập của trang Gia công.</summary>
    public static List<(int C, string V)> Cells(Cot c, KkRow r, Func<string, string, string> sizeOf, Func<string, string>? loaiOf = null)
    {
        var o = new List<(int, string)>();
        void Put(int col, string v) { if (col >= 0) o.Add((col, v)); }
        Put(c.Vt, r.Code);
        if (!r.Known) return o;
        Put(c.Ma, r.Ma); Put(c.Ten, r.Ten); Put(c.Size, sizeOf(r.Ma, r.Ten));
        Put(c.Sl, r.Sl0.ToString("R", CultureInfo.InvariantCulture));
        if (r.Tl != 0) Put(c.Tl, r.Tl.ToString("R", CultureInfo.InvariantCulture));
        if (DacTinh(r.Ten) is { Length: > 0 } dt) Put(c.Dt, dt);
        if (HopDong(r.Ten) is { Length: > 0 } hd) Put(c.Hd, hd);   // 1.475: trang có cột Hợp đồng (Gia công)
        if (loaiOf is not null) Put(c.Ln, loaiOf(r.Lo));   // không biết loại → ghi trống, tránh giữ loại của hàng cũ trên dòng
        if (r.From.Length > 0) Put(c.Ghi, "chuyển từ " + r.From);   // 1.386: như dòng đã chuyển trên Phiếu In vị trí
        return o;
    }

    /// <summary>Đặc tính của hàng theo Tồn theo vị trí (tên «… - Đặc tính - Hợp đồng»; không có → "").</summary>
    public static string DacTinh(string? ten) => KhoLanh.Core.ViTri.ViTriService.SplitName(ten).Dt;

    /// <summary>1.475: Hợp đồng của hàng theo Tồn theo vị trí (phần cuối của tên «… - Đặc tính - Hợp đồng»; không có → "").</summary>
    public static string HopDong(string? ten) => KhoLanh.Core.ViTri.ViTriService.SplitName(ten).Hd;

    /// <summary>1.475: Hợp đồng để điền cho dòng ĐÃ CÓ trên trang: hàng cùng Vị trí + Mã hàng (+ Đặc tính nếu dòng có ghi) trong Tồn theo vị trí.
    /// Không thấy, hoặc có từ 2 hợp đồng khác nhau → "" (không đoán).</summary>
    public static string HopDongCua(IReadOnlyDictionary<string, Pos> byCode, string? vt, string? ma, string? dt)
    {
        static string K(string? s) => (s ?? "").Replace(" ", "").Trim().ToUpperInvariant();
        static string KMa(string? s) => K(KhoLanh.Core.ViTri.ViTriService.ShortCode((s ?? "").Trim()));
        if (Parse((vt ?? "").Trim()) is not { } p || byCode.GetValueOrDefault(p.Code) is not { } pos || KMa(ma).Length == 0) return "";
        var its = pos.It.Where(x => KMa(x.Ma) == KMa(ma) && (K(dt).Length == 0 || K(DacTinh(x.Ten)) == K(dt))).Select(x => HopDong(x.Ten)).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return its.Count == 1 ? its[0] : "";
    }

    /// <summary>1.486: Loại nhập để điền cho dòng ĐÃ CÓ trên trang: hàng cùng Vị trí + Mã hàng (+ Đặc tính, Hợp đồng nếu dòng có ghi) trong Tồn theo vị trí,
    /// tra <paramref name="loaiOf"/> theo Lô. Nhiều vị trí thì cách nhau dấu phẩy. Không thấy, có dòng chưa biết loại, hoặc có từ 2 loại khác nhau → "" (không đoán).</summary>
    public static string LoaiNhapCua(IReadOnlyDictionary<string, Pos> byCode, Func<string, string> loaiOf, string? vt, string? ma, string? dt, string? hd)
    {
        static string K(string? s) => (s ?? "").Replace(" ", "").Trim().ToUpperInvariant();
        static string KMa(string? s) => K(KhoLanh.Core.ViTri.ViTriService.ShortCode((s ?? "").Trim()));
        if (KMa(ma).Length == 0) return "";
        var loai = (vt ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
            .Select(v => Parse(v) is { } p ? byCode.GetValueOrDefault(p.Code) : null).OfType<Pos>().SelectMany(p => p.It)
            .Where(x => KMa(x.Ma) == KMa(ma) && (K(dt).Length == 0 || K(DacTinh(x.Ten)) == K(dt)) && (K(hd).Length == 0 || K(HopDong(x.Ten)) == K(hd)))
            .Select(x => loaiOf(x.Lo).Trim()).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        return loai.Count == 1 ? loai[0] : "";
    }

    /// <summary>Vị trí (mã chuẩn) đang có trên trang → các dòng (0-based) chứa nó.</summary>
    public static Dictionary<string, List<int>> OnPage(int rowCount, Func<int, string> vtOf)
    {
        var o = new Dictionary<string, List<int>>(StringComparer.Ordinal);
        for (var r = 0; r < rowCount; r++)
        {
            var t = (vtOf(r) ?? "").Trim(); if (t.Length == 0) continue;
            var code = Parse(t)?.Code ?? t.ToUpperInvariant();
            if (!o.TryGetValue(code, out var l)) o[code] = l = new();
            l.Add(r);
        }
        return o;
    }

    /// <summary>Dòng trống đầu tiên từ <paramref name="from"/> trở đi (hết bảng → dòng mới ngay sau dòng cuối).</summary>
    public static int NextEmpty(int rowCount, Func<int, bool> isEmpty, int from)
    {
        for (var r = Math.Max(0, from); r < rowCount; r++) if (isEmpty(r)) return r;
        return Math.Max(from, rowCount);
    }

    /// <summary>Chế độ «Chọn nhiều → thêm dòng»: bỏ vị trí đã có trên trang, phần còn lại thành dòng mới.</summary>
    public static (List<string> Add, List<string> Skip) SplitPicked(IEnumerable<string> picked, IReadOnlyDictionary<string, List<int>> onPage)
    {
        var add = new List<string>(); var skip = new List<string>();
        foreach (var c in picked.Distinct(StringComparer.Ordinal)) (onPage.ContainsKey(c) ? skip : add).Add(c);
        return (add, skip);
    }

    /// <summary>Chữ ngắn trong ô popup: «trống», size của nhóm duy nhất, hoặc «n mã».</summary>
    public static string CellLabel(Pos p, Func<string, string, string> sizeOf) => CellLabel(p.It, sizeOf);
    public static string CellLabel(IReadOnlyList<Item> it, Func<string, string, string> sizeOf)
    {
        if (it.Count == 0) return "trống";
        var sz = it.Select(x => sizeOf(x.Ma, x.Ten)).Where(s => s.Length > 0).Distinct().ToList();
        if (it.Count == 1) return sz.Count == 1 ? sz[0] : "1 mã";
        return sz.Count == 1 ? $"{sz[0]} ×{it.Count}" : $"{it.Count} mã";
    }
}
