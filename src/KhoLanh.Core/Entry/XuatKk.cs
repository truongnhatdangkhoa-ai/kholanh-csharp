using System.Globalization;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.327: «dòng đã xuất» của trang kiểm kê = có Mã hàng và Số lượng xuất &gt; 0 (nhập tay). Dòng đó bị KHÓA + làm mờ (không sửa / xóa),
/// muốn đổi phải «Hoàn xuất» (xóa Số lượng xuất + Ngày xuất, ghi nhật ký).
/// </summary>
public static class XuatKk
{
    public static int MaCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() == "ma hang") return i;
        return -1;
    }
    public static int NgayCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim().StartsWith("ngay xuat")) return i;
        return -1;
    }
    public static int NhapCol(IReadOnlyList<GridColumn> cols)
    {
        for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() == "ngay nhap") return i;
        return -1;
    }
    public static bool Positive(string? t) =>
        double.TryParse((t ?? "").Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0;

    /// <summary>Dòng có Mã hàng và Số lượng xuất &gt; 0? <paramref name="get"/> = giá trị ô theo chỉ số cột.</summary>
    public static bool IsXuat(IReadOnlyList<GridColumn> cols, Func<int, string> get)
    {
        var x = EntryRules.XuatQtyCol(cols); var m = MaCol(cols);
        return x >= 0 && m >= 0 && get(m).Trim().Length > 0 && Positive(get(x));
    }
    public static bool IsXuat(IReadOnlyList<GridColumn> cols, IReadOnlyList<string> row) => IsXuat(cols, c => c < row.Count ? row[c] ?? "" : "");

    private static double Num(string? t) =>
        double.TryParse((t ?? "").Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : 0;

    /// <summary>1.355: dòng ĐÃ XUẤT HẾT (có Mã hàng, Số lượng xuất &gt; 0, không còn lại) — KHÔNG cộng vào dòng Tổng / «Đã chọn» / tổng bôi đen / Excel
    /// (chỉ tính phần còn tồn). Còn lại = cột «còn lại» nếu có, không thì Số lượng − SL xuất. Chỉ đổi cách tính tổng, không đổi dữ liệu.</summary>
    public static bool Het(IReadOnlyList<GridColumn> cols, Func<int, string> get)
    {
        if (!IsXuat(cols, get)) return false;
        for (var i = 0; i < cols.Count; i++)
            if (GridFilter.Fold(cols[i].Header).Trim() is "so luong con lai" or "con lai") return Num(get(i)) <= 1e-9;
        int sl = -1;
        for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() == "so luong") { sl = i; break; }
        return sl >= 0 && Num(get(sl)) - Num(get(EntryRules.XuatQtyCol(cols))) <= 1e-9;
    }
    public static bool Het(IReadOnlyList<GridColumn> cols, IReadOnlyList<string> row) => Het(cols, c => c < row.Count ? row[c] ?? "" : "");

    /// <summary>Một dòng đã xuất (để làm sheet «Đã xuất» và lưu cùng bản chốt).</summary>
    public sealed record Row(string PageId, string PageName, int RowNo, string Vt, string Ma, string Sl, string NgayXuat, string Created);
}
