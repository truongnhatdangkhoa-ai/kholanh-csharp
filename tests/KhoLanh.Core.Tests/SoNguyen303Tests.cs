using Xunit;
using ClosedXML.Excel;
using KhoLanh.Core;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core.Tests;

public class SoNguyen303Tests
{
    [Fact]
    public void Excel_cot_so_luong_so_nguyen_trong_luong_giu_so_le_303()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("A");
        ws.Cell(1, 1).Value = "PHIẾU XUẤT : 04/12/2026";
        string[] h = { "Mã hàng", "SL xuất", "Số kiện", "Trọng lượng", "Net (kg)" };
        for (var c = 0; c < h.Length; c++) ws.Cell(2, c + 1).Value = h[c];
        ws.Cell(3, 1).Value = "VNTO"; ws.Cell(3, 2).Value = 1152.0; ws.Cell(3, 3).Value = 48.0; ws.Cell(3, 4).Value = 0.32; ws.Cell(3, 5).Value = 368.64;
        ws.Range(3, 2, 3, 5).Style.NumberFormat.Format = "#,##0.00";
        ws.Cell(4, 1).Value = "Tổng"; ws.Cell(4, 2).FormulaA1 = "SUM(B3:B3)"; ws.Cell(4, 3).Value = 48.0; ws.Cell(4, 3).Style.NumberFormat.Format = "#,##0.##";
        // bảng thứ 2 cùng sheet: cột B lại là Trọng lượng
        ws.Cell(6, 1).Value = "Mã"; ws.Cell(6, 2).Value = "Trọng lượng";
        ws.Cell(7, 1).Value = "X"; ws.Cell(7, 2).Value = 2.5; ws.Cell(7, 2).Style.NumberFormat.Format = "#,##0.00";
        XlsxSoNguyen.Apply(wb);
        Assert.Equal("#,##0", ws.Cell(3, 2).Style.NumberFormat.Format);
        Assert.Equal("#,##0", ws.Cell(3, 3).Style.NumberFormat.Format);
        Assert.Equal("#,##0.00", ws.Cell(3, 4).Style.NumberFormat.Format);
        Assert.Equal("#,##0.00", ws.Cell(3, 5).Style.NumberFormat.Format);
        Assert.Equal("#,##0", ws.Cell(4, 2).Style.NumberFormat.Format);
        Assert.Equal("#,##0", ws.Cell(4, 3).Style.NumberFormat.Format);
        Assert.Equal("#,##0.00", ws.Cell(7, 2).Style.NumberFormat.Format);
        Assert.Equal(1152.0, ws.Cell(3, 2).GetDouble());   // giá trị không đổi
    }

    [Fact]
    public void Bang_trong_app_so_luong_hien_so_nguyen_303()
    {
        Assert.Equal("1,152", NumFmt.Show("1152.00", NumFmt.Cls.Count, false));
        Assert.Equal("48", NumFmt.Count(48));
        Assert.Equal("0.32", NumFmt.Show("0.32", NumFmt.Cls.Kg, false));
    }
}
