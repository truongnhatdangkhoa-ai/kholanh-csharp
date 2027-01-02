using KhoLanh.Core.ChungTu;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.540: «Thiết lập trang» khi in chứng từ — chỉnh tay lề / tỷ lệ, lưu theo máy.</summary>
public class ThietLapTrang540Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-tlt-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;

    public ThietLapTrang540Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static ChungTuService.Group Phieu(string so, int n, int tenLen)
    {
        var g = new ChungTuService.Group { SoPhieu = so, DateLine = "Ngày chứng từ : 01/12/2026" };
        for (var i = 0; i < n; i++) g.Items.Add(new ChungTuService.Row { MaHang = "VRHLBTNECR003140" + i.ToString("00000"), TenHang = string.Concat(Enumerable.Repeat("Tôm sú, IQF, Túi, Không hóa chất, EU, Culinar, 10%, 31/40 (9 kg x 1 gói) ", 3))[..tenLen], SoLuong = 10, TrongLuong = 10, Net = 100 });
        return g;
    }

    [Fact]
    public void Mac_dinh_va_gioi_han()
    {
        Assert.Equal(ThietLapTrang.MacDinh, ThietLapTrang.Parse(null));
        Assert.Equal(ThietLapTrang.MacDinh, ThietLapTrang.Parse("không phải json"));
        var t = new ThietLapTrang(true, 1, 40, 200, true, false).Chuan();
        Assert.Equal(ThietLapTrang.LeMin, t.LeTren);
        Assert.Equal(ThietLapTrang.LeMax, t.LeTrai);
        Assert.Equal(ThietLapTrang.TyLeMax, t.TyLe);
        var p = ThietLapTrang.Parse("{\"tay\":true,\"leTren\":2,\"tyLe\":50}");
        Assert.True(p.Tay); Assert.Equal(3, p.LeTren); Assert.Equal(12, p.LeTrai); Assert.Equal(80, p.TyLe);
    }

    [Fact]
    public void Luu_doc_lai_theo_may()
    {
        var t = new ThietLapTrang(true, 8.5, 6, 95, true, true);
        ThietLapTrang.Save(_s.Settings, t);
        Assert.Equal(t, ThietLapTrang.Load(_s.Settings));
        Assert.Equal(t, ThietLapTrang.Parse(t.ToJson()));
    }

    [Fact]
    public void Trang_in_nhan_thiet_lap_tay()
    {
        var list = new List<ChungTuService.Group> { Phieu("A", 10, 40) };
        var auto = _s.ChungTu.PrintHtml("tbb", list, 1);
        Assert.Contains("var TAY=null;", auto);
        var tay = _s.ChungTu.PrintHtml("tbb", list, 1, new ThietLapTrang(true, 8.5, 6, 95, true, false));
        Assert.Contains("var TAY={pt:8.5,pl:6,sign:1,k:0.95};", tay);
        Assert.Contains(System.Text.Json.JsonSerializer.Serialize("Chỉnh tay: lề trên / dưới").Trim('"'), tay);
        Assert.DoesNotContain("__TAY__", tay); Assert.DoesNotContain("__MOTA__", tay);
    }

    [Fact]
    public void Uoc_tinh_so_to_theo_thiet_lap()
    {
        var g = Phieu("A", 23, 60);
        Assert.Equal(2, g.EstPagesBase());
        // chỉnh tay đúng mẫu chuẩn → không tự thu gọn, giữ 2 tờ
        var chuan = ThietLapTrang.MacDinh with { Tay = true };
        Assert.Equal(2, g.EstPages(chuan));
        Assert.False(g.CompactedWith(chuan));
        Assert.True(g.CompactedWith(null));
        // lề nhỏ + tỷ lệ 90% → 1 tờ
        Assert.Equal(1, g.EstPages(new ThietLapTrang(true, 5, 6, 90, true, true)));
        // tỷ lệ lớn hơn không bao giờ ít tờ hơn
        Assert.True(g.EstPages(new ThietLapTrang(true, 12, 12, 110, false, false)) >= 2);
    }

    [Fact]
    public void Pdf_theo_thiet_lap_tay()
    {
        if (HtmlPdf.FindBrowser() is null) return;   // máy chạy test không có Edge / Chrome → bỏ qua
        _s.ChungTu.Load();
        var g = Phieu("A", 23, 60);
        int Pages(string pdf) => System.Text.RegularExpressions.Regex.Matches(System.Text.Encoding.Latin1.GetString(File.ReadAllBytes(pdf)), @"/Type\s*/Page[^s]").Count;
        var p1 = Path.Combine(_dir, "ra", "chuan.pdf");
        _s.ChungTu.WritePdf("tbb", new[] { g }, 1, p1, Path.Combine(_dir, "in"), ThietLapTrang.MacDinh with { Tay = true });
        Assert.Equal(2, Pages(p1));   // chỉnh tay = không tự thu gọn
        var p2 = Path.Combine(_dir, "ra", "gon.pdf");
        _s.ChungTu.WritePdf("tbb", new[] { g }, 1, p2, Path.Combine(_dir, "in"), new ThietLapTrang(true, 5, 6, 90, true, true));
        Assert.Equal(1, Pages(p2));
    }
}
