using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.355: dòng đã xuất hết không cộng vào Tổng (chỉ phần còn tồn).</summary>
public class TongConTon355Tests
{
    private static readonly List<GridColumn> Cols = new() { new("v", "Vị trí", 100), new("m", "Mã hàng", 100), new("s", "Số lượng", 80, "number"), new("x", "Số lượng xuất", 80, "number"), new("c", "Số lượng còn lại", 80, "number") };
    private static string[] R(string ma, string sl, string x, string cl) => new[] { "A", ma, sl, x, cl };

    [Fact]
    public void Het_chi_dung_cho_dong_xuat_het_va_Tong_chi_cong_phan_con_ton()
    {
        var rows = new List<string[]> { R("M1", "768", "768", "0"), R("M2", "100", "", "100"), R("M3", "50", "20", "30"), R("", "5", "5", "0") };
        Assert.True(XuatKk.Het(Cols, rows[0]));
        Assert.False(XuatKk.Het(Cols, rows[1]));
        Assert.False(XuatKk.Het(Cols, rows[2]));   // xuất một phần, còn hàng
        Assert.False(XuatKk.Het(Cols, rows[3]));   // không có mã hàng
        var m = new GridModel(); m.Load(Cols.Select(c => c.Clone()).ToList(), rows);
        var sum = GridTotals.Sum(m, Enumerable.Range(0, rows.Count).ToList(), c => c == 2, r => !XuatKk.Het(m.Columns, k => m.Get(r, k)));
        Assert.Equal(155, sum[2]);   // 100 + 50 + 5, bỏ 768
    }

    [Fact]
    public void Het_khong_co_cot_con_lai_thi_tinh_so_luong_tru_xuat()
    {
        var cols = Cols.Take(4).ToList();
        Assert.True(XuatKk.Het(cols, new[] { "A", "M1", "10", "10" }));
        Assert.False(XuatKk.Het(cols, new[] { "A", "M1", "10", "4" }));
    }
}
