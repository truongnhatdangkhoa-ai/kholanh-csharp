using Xunit;
using ClosedXML.Excel;
using KhoLanh.Core;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core.Tests;

/// <summary>1.420 — Xuất Excel: cột số lượng kiện / gói («Tồn cuối» cạnh «Trọng lượng», Số gói…) hiện số nguyên #,##0; kg giữ số lẻ.</summary>
public class SoNguyen420Tests
{
    [Fact]
    public void Tom_giam_sat_ton_cuoi_so_nguyen_dong_tong_tren_tieu_de()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Tôm Giám Sát");
        // dòng 1 = SUBTOTAL đặt TRÊN dòng tiêu đề (như file người dùng gửi)
        ws.Cell(1, 1).Value = "Tổng (2 dòng)"; ws.Cell(1, 2).FormulaA1 = "SUBTOTAL(109,B3:B4)"; ws.Cell(1, 4).FormulaA1 = "SUBTOTAL(109,D3:D4)";
        string[] h = { "Mã hàng", "Tồn cuối", "Trọng lượng", "Tổng KL (kg)", "Tồn đầu", "Nhập", "Xuất", "Size" };
        for (var c = 0; c < h.Length; c++) ws.Cell(2, c + 1).Value = h[c];
        ws.Cell(3, 1).Value = "TGS1"; ws.Cell(3, 2).Value = 54.0; ws.Cell(3, 3).Value = 7.2; ws.Cell(3, 4).Value = 388.8; ws.Cell(3, 5).Value = 50.0; ws.Cell(3, 6).Value = 10.0; ws.Cell(3, 7).Value = 6.0; ws.Cell(3, 8).Value = 16.0;
        ws.Cell(4, 1).Value = "TGS2"; ws.Cell(4, 2).Value = 1.0; ws.Cell(4, 3).Value = 9.0; ws.Cell(4, 4).Value = 9.0; ws.Cell(4, 5).Value = 1.0; ws.Cell(4, 6).Value = 0.0; ws.Cell(4, 7).Value = 0.0; ws.Cell(4, 8).Value = 20.0;
        ws.Range(1, 2, 4, 8).Style.NumberFormat.Format = "#,##0.00";
        XlsxSoNguyen.Apply(wb);
        foreach (var r in new[] { 1, 3, 4 }) Assert.Equal("#,##0", ws.Cell(r, 2).Style.NumberFormat.Format);   // Tồn cuối + tổng
        foreach (var c in new[] { 5, 6, 7 }) Assert.Equal("#,##0", ws.Cell(3, c).Style.NumberFormat.Format);   // Tồn đầu / Nhập / Xuất
        Assert.Equal("#,##0.00", ws.Cell(3, 3).Style.NumberFormat.Format);   // Trọng lượng
        Assert.Equal("#,##0.00", ws.Cell(1, 4).Style.NumberFormat.Format);   // Tổng KL (kg) — dòng tổng
        Assert.Equal("#,##0.00", ws.Cell(3, 4).Style.NumberFormat.Format);
        Assert.Equal("#,##0.00", ws.Cell(3, 8).Style.NumberFormat.Format);   // Size: không đụng
        Assert.Equal(54.0, ws.Cell(3, 2).GetDouble());                        // giá trị giữ nguyên
        Assert.Equal("SUBTOTAL(109,B3:B4)", ws.Cell(1, 2).FormulaA1);        // công thức giữ nguyên
    }

    [Fact]
    public void Ton_khong_co_cot_trong_luong_thi_khong_doan()
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("NXT");
        string[] h = { "Mã", "Tồn đầu", "Nhập", "Xuất", "Tồn cuối", "Số gói", "Net còn lại" };
        for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
        for (var c = 2; c <= h.Length; c++) { ws.Cell(2, c).Value = 12.5; ws.Cell(2, c).Style.NumberFormat.Format = "#,##0.00"; }
        ws.Cell(2, 1).Value = "BOT";
        XlsxSoNguyen.Apply(wb);
        for (var c = 2; c <= 5; c++) Assert.Equal("#,##0.00", ws.Cell(2, c).Style.NumberFormat.Format);   // kg (NXT Bột) — giữ
        Assert.Equal("#,##0", ws.Cell(2, 6).Style.NumberFormat.Format);                                    // Số gói
        Assert.Equal("#,##0.00", ws.Cell(2, 7).Style.NumberFormat.Format);                                 // Net
    }

    [Fact]
    public void Loai_cot_theo_ca_dong_tieu_de()
    {
        var k = NumFmt.ClassesOf(new string?[] { "Vị trí", "Mã hàng", "Trọng lượng", "Số lượng", "SL xuất", "Ngày xuất", "Còn lại", "Net còn lại", "Tồn cuối (NET)" });
        Assert.Equal(new[] { NumFmt.Cls.None, NumFmt.Cls.None, NumFmt.Cls.Kg, NumFmt.Cls.Count, NumFmt.Cls.Count, NumFmt.Cls.None, NumFmt.Cls.Count, NumFmt.Cls.Kg, NumFmt.Cls.Kg }, k);
        Assert.Equal(NumFmt.Cls.Count, NumFmt.ClassOf("Số gói"));
        Assert.Equal(NumFmt.Cls.None, NumFmt.ClassOf("Gợi ý"));
        Assert.Equal(NumFmt.Cls.None, NumFmt.ClassesOf(new string?[] { "Tồn cuối kỳ", "Chênh lệch" })[0]);
    }
}
