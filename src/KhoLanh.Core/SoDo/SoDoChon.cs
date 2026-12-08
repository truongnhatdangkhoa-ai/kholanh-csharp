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
    public sealed record Cot(int Vt, int Ma, int Ten, int Size, int Sl, int Tl, int Lo, int Ghi, int Dt = -1)
    {
        public static Cot Of(IEnumerable<string> headers)
        {
            var hs = headers.Select(h => GridFilter.Fold(h ?? "").Trim()).ToList();
            int H(params string[] names) => hs.FindIndex(h => names.Contains(h));
            return new Cot(H("vi tri", "vt", "vitri"), H("ma hang"), H("ten hang"), H("size"), H("so luong", "so thung"), H("trong luong", "kg"),
                H("lo", "so lo", "lo batch", "lo hang"), H("ghi chu"), hs.FindIndex(h => h.StartsWith("dac tinh", StringComparison.Ordinal)));
        }
    }

    /// <summary>Dòng theo sổ của các vị trí đã chọn, sắp Kho › Khu › Dãy › Tầng › Khoang. Ô có nhiều mã → nhiều dòng; ô trống (hoặc không kèm sổ) → 1 dòng chỉ có vị trí.
    /// Mã không có trong sơ đồ vẫn ra 1 dòng chỉ có vị trí.</summary>
    public static List<KkRow> RowsOf(IReadOnlyDictionary<string, Pos> byCode, IEnumerable<string> codes, bool withSo)
    {
        var o = new List<KkRow>();
        foreach (var code in codes.Distinct(StringComparer.Ordinal).OrderBy(c => Key(byCode, c)))
        {
            var p = byCode.GetValueOrDefault(code);
            if (!withSo || p is null || p.It.Count == 0) { o.Add(new KkRow { Code = code, T = p?.T ?? 0, K = p?.K ?? 0, First = true }); continue; }
            for (var j = 0; j < p.It.Count; j++)
            {
                var x = p.It[j];
                o.Add(new KkRow { Code = p.Code, T = p.T, K = p.K, Known = true, Ma = x.Ma, Ten = x.Ten, Lo = x.Lo, Sl0 = x.Sl, Tl = x.Tl, First = j == 0 });
            }
        }
        return o;
    }
    private static string Key(IReadOnlyDictionary<string, Pos> byCode, string code) =>
        byCode.GetValueOrDefault(code) is { } p ? $"{p.Kho}|{p.Khu}|{p.D:000}|{p.T}|{p.K}" : "~" + code;

    /// <summary>Giá trị từng ô của 1 dòng (cột → giá trị). <paramref name="sizeOf"/>(mã, tên) → size. Không kèm hàng (Known = false) thì chỉ có vị trí.
    /// 1.383 (người dùng chốt): chữ «lô» của Tồn theo vị trí (VD «5RO-010138 NSX/14/C1/…») BỎ HẲN — không điền cột Lô / Đặc tính / Ghi chú.
    /// Cột Đặc tính = đặc tính thật của hàng theo Tồn theo vị trí (phần «Đặc tính» trong tên «… - Đặc tính - Hợp đồng», như cột Đặc tính ở module đó).</summary>
    public static List<(int C, string V)> Cells(Cot c, KkRow r, Func<string, string, string> sizeOf)
    {
        var o = new List<(int, string)>();
        void Put(int col, string v) { if (col >= 0) o.Add((col, v)); }
        Put(c.Vt, r.Code);
        if (!r.Known) return o;
        Put(c.Ma, r.Ma); Put(c.Ten, r.Ten); Put(c.Size, sizeOf(r.Ma, r.Ten));
        Put(c.Sl, r.Sl0.ToString("R", CultureInfo.InvariantCulture));
        if (r.Tl != 0) Put(c.Tl, r.Tl.ToString("R", CultureInfo.InvariantCulture));
        if (DacTinh(r.Ten) is { Length: > 0 } dt) Put(c.Dt, dt);
        return o;
    }

    /// <summary>Đặc tính của hàng theo Tồn theo vị trí (tên «… - Đặc tính - Hợp đồng»; không có → "").</summary>
    public static string DacTinh(string? ten) => KhoLanh.Core.ViTri.ViTriService.SplitName(ten).Dt;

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
    public static string CellLabel(Pos p, Func<string, string, string> sizeOf)
    {
        if (p.It.Count == 0) return "trống";
        var sz = p.It.Select(x => sizeOf(x.Ma, x.Ten)).Where(s => s.Length > 0).Distinct().ToList();
        if (p.It.Count == 1) return sz.Count == 1 ? sz[0] : "1 mã";
        return sz.Count == 1 ? $"{sz[0]} ×{p.It.Count}" : $"{p.It.Count} mã";
    }
}
