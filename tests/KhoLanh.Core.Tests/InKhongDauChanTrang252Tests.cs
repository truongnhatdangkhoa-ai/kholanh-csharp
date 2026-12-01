using ClosedXML.Excel;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.252: mọi trang in HTML đặt lề @page = 0 → Edge / Chrome không còn chỗ in đầu / chân trang (ngày giờ, tiêu đề, file:///, số trang); lề giấy là padding lặp mỗi trang.</summary>
public class InKhongDauChanTrang252Tests
{
    [Fact]
    public void Trang_in_Excel_va_phieu_NXT_khong_de_le_cho_dau_chan_trang_trinh_duyet()
    {
        var dir = Path.Combine(Path.GetTempPath(), "klcs-in-" + Guid.NewGuid().ToString("N"));
        Directory.CreateDirectory(dir);
        try
        {
            var x = Path.Combine(dir, "a.xlsx");
            using (var wb = new XLWorkbook()) { var ws = wb.AddWorksheet("Phiếu"); for (var r = 1; r <= 120; r++) { ws.Cell(r, 1).Value = "Vị trí " + r; ws.Cell(r, 2).Value = r; } wb.SaveAs(x); }
            var page = File.ReadAllText(XlsxHtml.WritePage(x, "Phiếu in vị trí", dir));
            var nxt = SoKhoService.PhieuHtml(new List<SkLine> { new() { MaHang = "BOT-1", SoLuong = 2 } }, "PX01", "khoa");
            foreach (var html in new[] { page, nxt })
            {
                Assert.Matches(@"@page\{size:A4 (portrait|landscape);margin:0\}", html);
                Assert.Contains("box-decoration-break:clone", html);
            }
            if (Environment.GetEnvironmentVariable("KL_DUMP_IN") is { Length: > 0 } d)
            { Directory.CreateDirectory(d); File.WriteAllText(Path.Combine(d, "excel.html"), page); File.WriteAllText(Path.Combine(d, "nxt.html"), nxt); }
        }
        finally { try { Directory.Delete(dir, true); } catch { } }
    }
}
