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
    public static bool Positive(string? t) =>
        double.TryParse((t ?? "").Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && d > 0;

    /// <summary>Dòng có Mã hàng và Số lượng xuất &gt; 0? <paramref name="get"/> = giá trị ô theo chỉ số cột.</summary>
    public static bool IsXuat(IReadOnlyList<GridColumn> cols, Func<int, string> get)
    {
        var x = EntryRules.XuatQtyCol(cols); var m = MaCol(cols);
        return x >= 0 && m >= 0 && get(m).Trim().Length > 0 && Positive(get(x));
    }
    public static bool IsXuat(IReadOnlyList<GridColumn> cols, IReadOnlyList<string> row) => IsXuat(cols, c => c < row.Count ? row[c] ?? "" : "");

    /// <summary>Một dòng đã xuất (để làm sheet «Đã xuất» và lưu cùng bản chốt).</summary>
    public sealed record Row(string PageId, string PageName, int RowNo, string Vt, string Ma, string Sl, string NgayXuat, string Created);
}
