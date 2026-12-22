using Xunit;
using ClosedXML.Excel;
using KhoLanh.Core.Julian;

namespace KhoLanh.Core.Tests;

public class Julian463Tests
{
    [Theory]
    [InlineData("1", 2026, "01/01/2026")]
    [InlineData("060", 2026, "01/03/2026")]
    [InlineData("060", 2028, "29/02/2028")]
    [InlineData("365", 2026, "31/12/2026")]
    [InlineData("366", 2028, "31/12/2028")]
    [InlineData("26138", 2020, "18/05/2026")]
    [InlineData("2026138", 2020, "18/05/2026")]
    [InlineData("18/5", 2026, "18/05/2026")]
    [InlineData("18.5.26", 2020, "18/05/2026")]
    [InlineData(" 18-05-2026 ", 2020, "18/05/2026")]
    [InlineData("29/2", 2028, "29/02/2028")]
    public void Doi_dung(string t, int nam, string ngay)
    {
        var (d, loi) = JulianCore.Tra(t, nam);
        Assert.Equal("", loi); Assert.Equal(ngay, JulianCore.Ngay(d!.Value));
    }

    [Theory]
    [InlineData("0", 2026)] [InlineData("366", 2026)] [InlineData("367", 2028)] [InlineData("29/2", 2026)] [InlineData("31/4", 2026)]
    [InlineData("5/13", 2026)] [InlineData("6138", 2026)] [InlineData("abc", 2026)] [InlineData("0000001", 2026)] [InlineData("99999999999", 2026)]
    public void Sai_thi_bao_loi(string t, int nam)
    {
        var (d, loi) = JulianCore.Tra(t, nam);
        Assert.Null(d); Assert.NotEqual("", loi);
    }

    [Fact]
    public void Trong_khong_loi() => Assert.Equal((null, ""), JulianCore.Tra("  ", 2026));

    [Fact]
    public void Danh_sach_du_ngay()
    {
        Assert.Equal(365, JulianCore.List(2026).Count()); Assert.Equal(366, JulianCore.List(2028).Count()); Assert.Equal(365, JulianCore.List(2100).Count());
        Assert.Equal("356", JulianCore.So(new DateTime(2026, 12, 22))); Assert.Equal("Thứ ba", JulianCore.Thu(new DateTime(2026, 12, 22)));
    }

    [Fact]
    public void Xuat_excel()
    {
        var p = Path.Combine(Path.GetTempPath(), "julian-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            JulianCore.Export(p, 2028);
            using var wb = new XLWorkbook(p);
            var a = wb.Worksheet(1); var b = wb.Worksheet(2);
            Assert.Equal("060", a.Cell(31, 3).GetFormattedString()); Assert.Equal("366", a.Cell(33, 13).GetFormattedString());
            Assert.True(a.Cell(32, 3).IsEmpty());   // 30/2 không có
            Assert.Equal(367, b.LastRowUsed()!.RowNumber()); Assert.Equal(new DateTime(2028, 2, 29), b.Cell(61, 2).GetDateTime());
        }
        finally { File.Delete(p); }
    }
}
