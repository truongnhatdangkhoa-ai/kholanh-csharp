using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.300 — rà soát trước khi dùng thật: ghép cột theo tên (trang Excel), không đếm đôi trang gộp, số nhanh.</summary>
public class RaSoat300Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-300-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;

    public RaSoat300Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Trang_Excel_gop_va_bang_du_lieu_ghep_cot_theo_ten_khong_theo_ma_cot()
    {
        var e = _s.Entry;
        // 2 file Excel nạp khác thứ tự cột: mã cột c0, c1… trùng nhau nhưng là 2 cột khác nghĩa
        var c1 = new List<GridColumn> { new("c0", "Mã hàng", 120), new("c1", "Số lượng", 90) };
        var c2 = new List<GridColumn> { new("c0", "Số lượng", 90), new("c1", "Mã hàng", 120) };
        EntryService.PageInfo Mk(string n, List<GridColumn> c, params string[][] r) =>
            e.Save(e.Create(n, new EntryService.Template("excel", "Excel", c, false)), c, r.ToList());
        var a = Mk("File 1", c1, new[] { "A1", "5", "" });
        var b = Mk("File 2", c2, new[] { "7", "B1", "" });
        var agg = e.AggregateByTemplate().Single(x => x.TemplateId == "excel");
        int mi = agg.Columns.FindIndex(c => c.Header == "Mã hàng"), si = agg.Columns.FindIndex(c => c.Header == "Số lượng");
        Assert.Equal(2, agg.Rows.Count);
        Assert.Equal(new[] { "A1", "B1" }, agg.Rows.Select(r => r[mi]).ToArray());
        Assert.Equal(new[] { "5", "7" }, agg.Rows.Select(r => r[si]).ToArray());
        var gop = e.Merge(new[] { a, b }, "Gộp");
        var cols = gop.Columns; var rows = e.Load(gop);
        mi = cols.FindIndex(c => c.Header == "Mã hàng"); si = cols.FindIndex(c => c.Header == "Số lượng");
        Assert.Equal(new[] { "A1|5", "B1|7" }, rows.Where(r => r[mi].Length > 0).Select(r => r[mi] + "|" + r[si]).ToArray());
    }

    [Fact]
    public void Doi_chieu_chon_ca_trang_gop_va_trang_goc_khong_dem_doi()
    {
        var cols = new List<string> { "Mã hàng", "Số kiện", "Nguồn gộp" };
        var goc = new KiemKeCore.Page { Id = "g1", Name = "Gốc", Columns = cols.Take(2).ToList(), Rows = { new[] { "M1", "10" } } };
        var gop = new KiemKeCore.Page { Id = "gp", Name = "Gộp", Columns = cols, Gop = 2, Rows = { new[] { "M1", "10", "g1" }, new[] { "M2", "3", "g2" } } };
        var x = KiemKeCore.ExtractRows(new[] { goc, gop });
        Assert.Equal(1, x.TrungGop);
        Assert.Equal(2, x.Rows.Count);   // M1 của trang gốc + M2 (trang gốc g2 không được chọn)
        Assert.Equal(13, x.Rows.Sum(r => r.Kien));
        // chỉ chọn trang gộp → đủ cả 2 dòng
        Assert.Equal(0, KiemKeCore.ExtractRows(new[] { gop }).TrungGop);
    }

    [Theory]
    [InlineData("12")] [InlineData("-3.75")] [InlineData("0")] [InlineData("1234567.125")] [InlineData("007")]
    [InlineData("1,234.5")] [InlineData("1.234,5")] [InlineData("12,5")] [InlineData("abc")] [InlineData("")] [InlineData("12kg")]
    public void So_nhanh_cung_ket_qua_duong_day_du(string v)
    {
        // khoảng trắng đầu buộc đi đường đầy đủ (biểu thức chính quy) → so với đường nhanh
        var fast = JsText.LooseNum(v); var slow = JsText.LooseNum(" " + v);
        Assert.True(double.IsNaN(fast) && double.IsNaN(slow) || fast == slow, $"{v}: {fast} ≠ {slow}");
    }
}
