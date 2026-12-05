using KhoLanh.Core.Grid;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>Dòng tổng cuối bảng: chọn cột cộng theo tên cột + tổng theo dòng đang hiện / dòng đã tích.</summary>
public class GridTotalsTests
{
    [Theory]
    [InlineData("SL tồn", true)] [InlineData("SL xuất ✎", true)] [InlineData("Net tồn (kg)", true)] [InlineData("Tồn cuối", true)]
    [InlineData("Số thùng", true)] [InlineData("Kg", false)] [InlineData("Kg xuất", true)] [InlineData("Tổng (kg)", true)] [InlineData("Kiện/Bao", true)] [InlineData("Số kiện", true)]
    [InlineData("Trọng Lượng (KG)", true)] [InlineData("Đã xuất", true)] [InlineData("Đã làm phiếu", true)] [InlineData("Tấn", true)]
    [InlineData("T.Lượng", false)] [InlineData("Trọng lượng", false)] [InlineData("Net (kg/đơn vị)", false)] [InlineData("Trọng lượng (kg) (kg/bao)", false)]
    [InlineData("Size", false)] [InlineData("Ngày nhập", false)] [InlineData("Mã hàng", false)] [InlineData("Lô", false)] [InlineData("Vị trí", false)]
    [InlineData("Kiểm kê (kg)", true)] [InlineData("Chênh (kg)", true)] [InlineData("Đơn giá (kg)", false)] [InlineData("Hợp đồng", false)] [InlineData("Đơn giá", false)] [InlineData("Tỷ lệ %", false)] [InlineData("Tên hàng", false)] [InlineData("Ghi chú kho", false)]
    public void Chon_cot_cong_theo_ten(string header, bool sum) => Assert.Equal(sum, GridTotals.DefaultSum(header));

    [Fact]
    public void Cong_theo_dong_dang_hien_va_dong_da_tich()
    {
        var m = new GridModel();
        m.Load(new[] { new GridColumn("a", "Mã hàng", 100), new GridColumn("b", "SL tồn", 60, "number"), new GridColumn("c", "SL xuất", 60, "number") },
            new[] { new[] { "A", "1,200", "" }, new[] { "B", "50", "10" }, new[] { "C", "x", "5" }, new[] { "D", "7.5", "" } });
        bool Sum(int c) => GridTotals.DefaultSum(m.Columns[c].Header);
        var all = GridTotals.Sum(m, new[] { 0, 1, 2, 3 }, Sum);
        Assert.Null(all[0]); Assert.Equal(1257.5, all[1]); Assert.Equal(15, all[2]);
        var shown = GridTotals.Sum(m, new[] { 1, 2 }, Sum);
        Assert.Equal(50, shown[1]);
        var ticked = GridTotals.Sum(m, new[] { 0, 1, 2, 3 }, Sum, r => m.Get(r, 2).Length > 0);
        Assert.Equal(50, ticked[1]); Assert.Equal(15, ticked[2]);
    }

    [Fact]
    public void Nhom_dang_thu_gon_cong_so_cua_dong_tong_nhom()
    {   // 1.92 Báo cáo rã đông: ngày mới mở (▾ + dòng chi tiết), ngày cũ thu chỉ còn dòng ▸ → Tổng vẫn = mọi ngày
        var m = new GridModel();
        m.Load(new[] { new GridColumn("d", "Ngày", 100), new GridColumn("sl", "Số lượng", 60, "number") },
            new[] { new[] { "▾ 25/11/2026", "30" }, new[] { "25/11/2026", "10" }, new[] { "25/11/2026", "20" }, new[] { "▸ 24/11/2026", "7" } });
        var rows = new[] { 0, 1, 2, 3 };
        Assert.Equal(30, GridTotals.Sum(m, rows, c => c == 1)[1]);                                  // dòng ▸ bị bỏ như mọi dòng tổng
        Assert.Equal(37, GridTotals.Sum(m, rows, c => c == 1, keepRow: r => m.Get(r, 0).StartsWith("▸"))[1]);
    }

    [Fact]
    public void Cot_so_kieu_Viet_da_dinh_dang()
    {
        var m = new GridModel();
        m.Load(new[] { new GridColumn("a", "Kiểm kê (kiện)", 80), new GridColumn("b", "Kiểm kê (kg)", 90), new GridColumn("c", "Chênh (kiện)", 70), new GridColumn("d", "SL tồn", 70) },
            new[] { new[] { "3.891", "35.019,00", "-24", "10.8" }, new[] { "462", "4.158,00", "+18", "1263.6" }, new[] { "4.182", "45.165,60", "+10", "5" } });
        var r = GridTotals.Sum(m, new[] { 0, 1, 2 }, _ => true);
        Assert.Equal(8535, r[0]); Assert.Equal(84342.6, r[1]!.Value, 6); Assert.Equal(4, r[2]); Assert.Equal(1279.4, r[3]!.Value, 6);
    }

    [Fact]
    public void Bo_qua_dong_tong_co_san_trong_bang()
    {
        var m = new GridModel();
        m.Load(new[] { new GridColumn("a", "Tên hàng", 100), new GridColumn("b", "Số lượng", 60, "number") },
            new[] { new[] { "Tôm HLSO", "10" }, new[] { "Tôm Gia Công", "5" }, new[] { "TỔNG CỘNG", "15" }, new[] { "Tổng ngày 21/11/2026", "15" }, new[] { "▾ 20/11/2026", "7" }, new[] { "Tổng hợp HLSO", "2" } });
        var r = GridTotals.Sum(m, Enumerable.Range(0, 6).ToList(), _ => true);
        Assert.Equal(17, r[1]);      // "Tổng hợp HLSO" là tên hàng, không phải dòng tổng
    }
}

public class NumFmtZero137Tests
{
    [Fact]
    public void So_am_rat_nho_khong_hien_thanh_am_khong()
    {
        Assert.Equal("0.00", NumFmt.Kg(-0.001));
        Assert.Equal("0", NumFmt.Count(-0.001));
        Assert.Equal("0", NumFmt.Num(-0.0001));
        Assert.Equal("-0.01", NumFmt.Kg(-0.006));
    }
}

public class ViFormat137Tests
{
    [Fact]
    public void So_thap_phan_3_chu_so_khong_bi_hieu_thanh_hang_nghin()
    {
        Assert.False(GridTotals.IsViFormat(new[] { "0.750", "0.125" }));
        Assert.False(GridTotals.IsViFormat(new[] { "12345.678" }));
        Assert.True(GridTotals.IsViFormat(new[] { "3.891", "12.345" }));
    }
}

public class GridFill247Tests
{
    [Fact]
    public void Keo_vi_tri_xuong_tang_so_cuoi_nhu_Excel()
    {
        Assert.Equal("E.01.1.2", KhoLanh.Core.Grid.GridFill.Next(new[] { "E.01.1.1" }, 0, true));
        Assert.Equal("E.01.1.4", KhoLanh.Core.Grid.GridFill.Next(new[] { "E.01.1.1" }, 2, true));
        Assert.Equal("TG2.E.01.10", KhoLanh.Core.Grid.GridFill.Next(new[] { "TG2.E.01.09" }, 0, true));
        Assert.Equal("A.05", KhoLanh.Core.Grid.GridFill.Next(new[] { "A.01", "A.03" }, 0, true));     // bước 2
        Assert.Equal("Kho A", KhoLanh.Core.Grid.GridFill.Next(new[] { "Kho A" }, 3, true));          // không có số cuối → chép
        Assert.Equal("IMA1", KhoLanh.Core.Grid.GridFill.Next(new[] { "IMA1" }, 1, false));           // cột không tăng dần → chép
        Assert.Equal("y", KhoLanh.Core.Grid.GridFill.Next(new[] { "x", "y" }, 1, false));
    }
}

public class GridFill285Tests
{
    private static string N(string[] src, int k, bool series = false, bool back = false) => KhoLanh.Core.Grid.GridFill.Next(src, k, series, back);

    [Fact]
    public void Ngay_tang_theo_ngay_va_theo_thang()
    {
        Assert.Equal("03/12/2026", N(new[] { "02/12/2026" }, 0));
        Assert.Equal("05/12/2026", N(new[] { "02/12/2026" }, 2));
        Assert.Equal("01/12/2026", N(new[] { "02/12/2026" }, 0, back: true));
        Assert.Equal("04/12/2026", N(new[] { "02/12/2026", "03/12/2026" }, 0));
        Assert.Equal("10/12/2026", N(new[] { "02/12/2026", "06/12/2026" }, 0));      // bước 4 ngày
        Assert.Equal("15/03/2027", N(new[] { "15/01/2027", "15/02/2027" }, 0));      // bước 1 tháng
        Assert.Equal("22.05.2026", N(new[] { "21.05.2026" }, 0));                    // giữ kiểu dd.MM.yyyy
    }

    [Fact]
    public void So_cach_deu_keo_tiep_so_don_thi_chep()
    {
        Assert.Equal("6", N(new[] { "2", "4" }, 0)); Assert.Equal("8", N(new[] { "2", "4" }, 1));
        Assert.Equal("10", N(new[] { "1", "4", "7" }, 0));
        Assert.Equal("1.5", N(new[] { "0.5", "1.0" }, 0));
        Assert.Equal("5", N(new[] { "5" }, 3));              // 1 số = chép như Excel
        Assert.Equal("b", N(new[] { "a", "b" }, 1));         // không phải chuỗi → chép lặp
    }

    [Fact]
    public void Chu_va_so_co_dau_cach_tang_dan_ma_hang_khong_tang()
    {
        Assert.Equal("Tuần 2", N(new[] { "Tuần 1" }, 0));
        Assert.Equal("Lô 05", N(new[] { "Lô 03" }, 1));
        Assert.Equal("Tuần 2", N(new[] { "Tuần 3" }, 0, back: true));
        Assert.Equal("IMA1", N(new[] { "IMA1" }, 1));        // mã hàng: không tăng (1.247)
    }
}

public class CellColors285Tests
{
    [Fact]
    public void Bang_mau_nhu_Excel_va_mau_tu_chon()
    {
        Assert.Equal(10, KhoLanh.Core.Entry.CellColors.ThemeColors.Length);
        Assert.Equal(10, KhoLanh.Core.Entry.CellColors.StandardColors.Length);
        Assert.Equal(new[] { "#DAE3F3", "#B4C7E7", "#8FAADC", "#2F5597", "#203864" }, KhoLanh.Core.Entry.CellColors.Shades("#4472C4"));   // đúng bảng Excel (Xanh dương)
        Assert.Equal(new[] { "#F2F2F2", "#D9D9D9", "#BFBFBF", "#A6A6A6", "#808080" }, KhoLanh.Core.Entry.CellColors.Shades("#FFFFFF"));
        Assert.Equal("#FF8800", KhoLanh.Core.Entry.CellColors.NormHex("ff8800"));
        Assert.Equal("#FFAA00", KhoLanh.Core.Entry.CellColors.NormHex("#fa0"));
        Assert.Null(KhoLanh.Core.Entry.CellColors.NormHex("xyz"));
        var bg = KhoLanh.Core.Entry.CellColors.Set("", new[] { "c1", "c2" }, "#FF8800");
        Assert.Equal("c1:#FF8800,c2:#FF8800", bg);
        Assert.Contains(("c1", "#FF8800"), KhoLanh.Core.Entry.CellColors.Parse(bg));
        Assert.Contains(("c1", "#FFEB9C"), KhoLanh.Core.Entry.CellColors.Parse("c1:y"));   // mã chữ cũ vẫn đọc được
    }

    [Fact]
    public void Cot_Con_lai_cua_Ton_kiem_ke_duoc_cong_346()
    {
        Assert.True(GridTotals.DefaultSum("Còn lại"));
        Assert.True(GridTotals.DefaultSum("Net còn lại (kg)"));
        Assert.False(GridTotals.DefaultSum("Trọng lượng"));
    }
}
