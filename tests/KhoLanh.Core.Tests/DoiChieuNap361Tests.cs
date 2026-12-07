using System.IO.Compression;
using System.Text;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.TonKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.361: đọc workbook của Đối chiếu hàng ngày (DcxXlsx, bộ đọc XML riêng) phải ra CÙNG số liệu như bộ đọc chung (ClosedXML)
/// trên file thật đã ẩn danh, và chịu được các biến thể file thật hay gặp.</summary>
public class DoiChieuNap361Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-dc361-" + Guid.NewGuid().ToString("N"));
    public DoiChieuNap361Tests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }
    private static string F(string n) => Path.Combine(AppContext.BaseDirectory, "Data", "files", n);

    private static string Cell(object? o) => o switch { null => "", double d => d.ToString("0.######", System.Globalization.CultureInfo.InvariantCulture), _ => o.ToString()!.Trim() };

    [Theory]
    [InlineData("ke-toan.xlsx")]
    [InlineData("ton-an-an.xlsx")]
    [InlineData("ton-vi-tri.xlsx")]
    public void Doc_file_that_ra_cung_so_lieu_voi_bo_doc_chung(string name)
    {
        var a = DcxXlsx.ReadWorkbook(File.ReadAllBytes(F(name)));
        var b = XuatKiem.ReadBook(F(name));
        Assert.Equal(b.Keys.OrderBy(x => x), a.Names.OrderBy(x => x));
        foreach (var sh in a.Names)
        {
            var ra = a.Aoa[sh]; var rb = b[sh];
            for (var r = 0; r < Math.Min(ra.Count, rb.Count); r++)
                for (var c = 0; c < Math.Min(ra[r].Length, rb[r].Length); c++)
                    if (ra[r][c] is double && rb[r][c] is double) Assert.Equal((double)rb[r][c]!, (double)ra[r][c]!, 6);
                    else if (ra[r][c] is string && rb[r][c] is string) Assert.Equal(Cell(rb[r][c]), Cell(ra[r][c]));
        }
        Assert.Contains(a.Aoa.Values, v => v.Count > 3);
    }

    private string Rewrite(string name, Func<string, byte[], byte[]> edit, Func<string, string>? rename = null)
    {
        var dst = Path.Combine(_dir, Guid.NewGuid().ToString("N") + ".xlsx");
        using (var zin = ZipFile.OpenRead(F(name))) using (var fs = File.Create(dst)) using (var zout = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var e in zin.Entries)
            {
                using var rs = e.Open(); using var ms = new MemoryStream(); rs.CopyTo(ms);
                var o = zout.CreateEntry(rename is null ? e.FullName : rename(e.FullName)); using var os = o.Open(); os.Write(edit(e.FullName, ms.ToArray()));
            }
        return dst;
    }

    [Fact]
    public void Chiu_duoc_ten_muc_zip_dung_dau_gach_nguoc_va_Target_co_cham_cham()
    {
        var want = DcxXlsx.ReadWorkbook(File.ReadAllBytes(F("ton-an-an.xlsx")));
        var p = Rewrite("ton-an-an.xlsx",
            (n, b) => n == "xl/_rels/workbook.xml.rels" ? Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("Target=\"worksheets/", "Target=\"../xl/worksheets/")) : b,
            n => n.Replace('/', '\\'));
        var got = DcxXlsx.ReadWorkbook(File.ReadAllBytes(p));
        Assert.Equal(want.Names, got.Names);
        Assert.Equal(want.Aoa[want.Names[0]].Count, got.Aoa[got.Names[0]].Count);
    }

    [Fact]
    public void Doc_o_so_co_thuoc_tinh_va_the_sheet_khong_tu_dong()
    {
        var want = DcxXlsx.ReadWorkbook(File.ReadAllBytes(F("ke-toan.xlsx")));
        var p = Rewrite("ke-toan.xlsx", (n, b) =>
        {
            if (n == "xl/workbook.xml") return Encoding.UTF8.GetBytes(System.Text.RegularExpressions.Regex.Replace(Encoding.UTF8.GetString(b), @"(<sheet\b[^>]*?)/>", "$1></sheet>"));
            if (n.StartsWith("xl/worksheets/sheet")) return Encoding.UTF8.GetBytes(Encoding.UTF8.GetString(b).Replace("<v>", "<v xml:space=\"preserve\">"));
            return b;
        });
        var got = DcxXlsx.ReadWorkbook(File.ReadAllBytes(p));
        Assert.Equal(want.Names, got.Names);
        foreach (var sh in want.Names) Assert.Equal(want.Aoa[sh].Count, got.Aoa[sh].Count);
    }
}
