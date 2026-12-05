using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.333 — xuất tách Kho / Khu / Dãy đủ vị trí theo sơ đồ + gộp size / mã + cột Kiểm lần 2.</summary>
public class XuatTheoSoDo333Tests
{
    private static readonly GridColumn[] Cols = { new("vt", "Vị trí"), new("ma", "Mã hàng"), new("size", "Size"), new("tl", "Trọng lượng"), new("sl", "Số lượng", 80, "number"), new("lo", "Lô") };
    private static string[] Diagram(int d, int khoang) => Enumerable.Range(1, khoang).Select(k => $"TG1.A.{d:00}.1.{k}").ToArray();

    [Fact]
    public void Vi_tri_trong_van_co_dong_va_du_khoang_theo_so_do()
    {
        var rows = new List<string[]> { new[] { "TG1.A.01.1.1", "MA1", "31/40", "1", "10", "L1" }, new[] { "TG1.A.01.1.3", "MA2", "41/50", "1", "5", "L2" } };
        var s = XuatTheoSoDo.Build(Cols, rows, 2, Diagram(1, 4).Concat(Diagram(2, 3)), new(false, false, false));
        Assert.Equal(2, s.Count);
        var d1 = s.Single(x => x.Name.EndsWith("Day 01"));
        Assert.Equal(4, d1.Rows.Count);
        Assert.Equal("MA1", d1.Rows[0][1]); Assert.Equal("", d1.Rows[1][1]); Assert.Equal("TG1.A.01.1.2", d1.Rows[1][0]); Assert.Equal("MA2", d1.Rows[2][1]);
        Assert.Equal(3, s.Single(x => x.Name.EndsWith("Day 02")).Rows.Count);
    }

    [Fact]
    public void Gop_size_cong_so_luong_va_them_cot_kiem_lan_2_vi_tri_sai_dang_o_sheet_rieng()
    {
        var rows = new List<string[]> { new[] { "TG1.A.01.1.1", "MA1", "31/40", "1", "10", "L1" }, new[] { "TG1.A.01.1.1", "MA1", "31/40", "1", "5", "L2" }, new[] { "abc", "MA3", "", "", "1", "" } };
        var s = XuatTheoSoDo.Build(Cols, rows, 2, Diagram(1, 4), new(true, false, true));
        var d1 = s.Single(x => x.Name.EndsWith("Day 01"));
        Assert.Equal(4, d1.Rows.Count); Assert.Equal("15", d1.Rows[0][4]); Assert.Equal("L1 · L2", d1.Rows[0][5]);
        Assert.Equal(8, d1.Columns.Count); Assert.Equal("Kiểm lần 2", d1.Columns[6].Header);
        Assert.Single(s.Single(x => x.Name == XuatTheoSoDo.Khac).Rows);
    }

    [Fact]
    public void Loc_theo_khu_chi_xuat_dung_khu_da_chon_334()
    {
        var all = new[] { "TG1.A.01.1.1", "TG1.A.01.1.2", "TG1.B.01.1.1", "TG2.A.01.1.1", "TG2.F.01.1.1", "TG2.F.02.1.1" };
        var f = XuatTheoSoDo.FilterCodes(all, "", "F", "");
        Assert.Equal(2, f.Count);
        var s = XuatTheoSoDo.Build(Cols, new List<string[]>(), 1, f, new(false, false, false));
        Assert.Single(s); Assert.Contains("Khu F", s[0].Name);
        Assert.Equal(6, XuatTheoSoDo.FilterCodes(all, "", "", "").Count);
        Assert.Single(XuatTheoSoDo.FilterCodes(all, "", "F", "02"));
    }
}
