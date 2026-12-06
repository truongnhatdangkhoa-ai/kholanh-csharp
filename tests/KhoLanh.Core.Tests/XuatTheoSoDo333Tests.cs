using KhoLanh.Core.SoDo;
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

    [Fact]
    public void Phieu_vi_tri_so_luong_con_lai_du_vi_tri_trong_dung_mau_334()
    {
        var cols = new GridColumn[] { new("vt", "Vị trí"), new("ma", "Mã hàng"), new("tl", "Trọng lượng"), new("sk", "Số lượng", 80, "number"), new("xs", "Số lượng xuất", 80, "number"), new("sc", "Số lượng còn lại", 80, "number") };
        var rows = new List<string[]> { new[] { "TG1.A.01.1.1", "MA1", "1.8", "50", "10", "40" }, new[] { "TG1.A.01.1.1", "MA2", "8", "20", "20", "0" }, new[] { "TG1.A.01.1.3", "MA3", "", "5", "", "" } };
        var pages = XuatPhieuViTri.Build(cols, rows, Diagram(1, 4), new(false, false, true), (m, t) => (m + "X", "8 kg"));
        var p = Assert.Single(pages);
        Assert.Equal("Day 01", p.Name);
        Assert.Equal(5, p.Lines.Count);   // 2 dòng vị trí 1 + vị trí 2 trống + vị trí 3 + vị trí 4 trống
        Assert.Equal(40, p.Lines[0].Sl); Assert.Equal(0, p.Lines[1].Sl); Assert.True(p.Lines[1].HasSl);
        Assert.True(p.Lines[2].Empty); Assert.Equal("TG1.A.01.1.2", p.Lines[2].Code);
        Assert.Equal(5, p.Lines[3].Sl); Assert.Equal("MA3X", p.Lines[3].Ma);
        var f = Path.Combine(Path.GetTempPath(), "pvt334_" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            XuatPhieuViTri.Write(f, pages);
            using var wb = new ClosedXML.Excel.XLWorkbook(f);
            var ws = wb.Worksheet("Day 01");
            Assert.StartsWith("PHIẾU IN VỊ TRÍ", ws.Cell(1, 1).GetString());
            Assert.Equal("Kiểm kê", ws.Cell(3, 6).GetString());
            Assert.Equal(40, ws.Cell(4, 4).GetDouble()); Assert.Equal(40, ws.Cell(4, 5).GetDouble());
        }
        finally { try { File.Delete(f); } catch { } }
    }

    [Fact]
    public void To_nen_nhat_xen_ke_theo_tang_ca_o_trong_348()
    {
        Assert.False(SoDoCore.TangShade("TG2.G.06.3.1")); Assert.True(SoDoCore.TangShade("TG2.G.06.4.1")); Assert.True(SoDoCore.TangShade("TG2.G.06.2.4")); Assert.False(SoDoCore.TangShade("abc"));
        var cols = new GridColumn[] { new("vt", "Vị trí"), new("ma", "Mã hàng"), new("sk", "Số lượng", 80, "number") };
        var rows = new List<string[]> { new[] { "TG1.A.01.2.1", "MA1", "5" }, new[] { "TG1.A.01.2.1", "MA2", "6" }, new[] { "TG1.A.01.3.1", "MA3", "7" } };
        var pages = XuatPhieuViTri.Build(cols, rows, Diagram(1, 4), new(false, false, false));
        var f = Path.Combine(Path.GetTempPath(), "pvt348_" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            XuatPhieuViTri.Write(f, pages);
            using var wb = new ClosedXML.Excel.XLWorkbook(f); var ws = wb.Worksheet(1);
            var shaded = Enumerable.Range(4, pages[0].Lines.Count).Select(r => (code: ws.Cell(r, 1).GetString(), on: ws.Cell(r, 3).Style.Fill.BackgroundColor.Color.ToArgb() == System.Drawing.ColorTranslator.FromHtml(SoDoCore.TangShadeHex).ToArgb() && ws.Cell(r, 3).Style.Fill.PatternType == ClosedXML.Excel.XLFillPatternValues.Solid)).ToList();
            Assert.All(shaded, t => Assert.Equal(SoDoCore.TangShade(t.code), t.on));
            Assert.Contains(shaded, t => t.on); Assert.Contains(shaded, t => !t.on);
        }
        finally { try { File.Delete(f); } catch { } }
    }

    [Fact]
    public void Dong_chi_co_vi_tri_khong_ma_khong_so_luong_la_vi_tri_trong_khong_ghi_0_336()
    {
        var cols = new GridColumn[] { new("vt", "Vị trí"), new("ma", "Mã hàng"), new("tl", "Trọng lượng"), new("sk", "Số lượng", 80, "number") };
        var rows = new List<string[]> { new[] { "TG1.A.01.1.1", "", "", "" }, new[] { "TG1.A.01.1.2", "", "", "0" } };
        var p = Assert.Single(XuatPhieuViTri.Build(cols, rows, Diagram(1, 2), new(false, false, true)));
        Assert.All(p.Lines, l => { Assert.True(l.Empty); Assert.False(l.HasSl); });
    }
}
