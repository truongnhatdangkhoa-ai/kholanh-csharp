using System.Text.Json.Nodes;
using KhoLanh.Core.LichXuat;
using KhoLanh.Core.PhieuKho;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.525 — List sản xuất không theo tồn mới; List trống tạo từ lịch xuất (LSX 27.01.083) có tồn mà phiếu không có số (người dùng báo 31/12/2026).</summary>
public class ListTheoTon525Tests : IDisposable
{
    private static readonly DateTime Now = new(2026, 12, 31, 9, 0, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-lt-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private LichXuatService Lx => _s.LichXuat;
    private PhieuKhoService Pk { get { _s.PhieuKho.Load(); return _s.PhieuKho; } }

    public ListTheoTon525Tests()
    {
        Directory.CreateDirectory(_dir); _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1"); Lx.Now = () => Now; Lx.Auto = true;
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private void Ton(params (string Hd, string Size, double Q)[] rows)
    {
        var heads = new[] { "Mã hàng", "Tên hàng", "Size", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng", "Tình trạng", "Khách hàng", "Thị trường" };
        _s.Modules.WriteSheets("ton-kho-an-an", new Dictionary<string, JsonArray?>
        {
            ["LoadDataMeta"] = new JsonArray(new JsonObject { ["data"] = "__JSON__" + new JsonObject { ["headers"] = new JsonArray(heads.Select(h => (JsonNode)JsonValue.Create(h)!).ToArray()), ["napId"] = Guid.NewGuid().ToString("N") }.ToJsonString() }),
            ["LoadData"] = new JsonArray(rows.Select(r => (JsonNode)new JsonObject(new[] { "VTOMSABCDKHMB1162010QC", "Tôm sú PTO (1kg x 10)", r.Size, "", r.Hd, "Kiện", "", "10", "Thành phẩm", "CGC", "Nhật" }
                .Select((v, i) => KeyValuePair.Create("c" + i, (JsonNode?)(i == 6 ? JsonValue.Create(r.Q) : JsonValue.Create(v)))))).ToArray()),
        });
    }
    private static double Kien(Phieu p) => p.Mh.SelectMany(m => m.DongList).Sum(d => double.TryParse(d.Kien, out var k) ? k : 0);
    private static double Tong(PhieuKhoService.ListRec r) => r.Data.Rows.Sum(x => x.Qty.Values.Sum());

    /// <summary>Lịch tạo lúc tồn chưa có 27.01.083 → List trống + phiếu trống, đúng như máy người dùng.</summary>
    private (string Lich, string Phieu) ListTrong(string lsx = "27.01.083")
    {
        Ton(("LSX 26.12.001-01/12", "16/20", 7));
        var l = Lx.Add(new LichXuatService.Input { Ngay = "2026-12-31", Lsx = lsx });
        var p = Lx.CreatePhieu(new[] { l.Id }).Phieu;
        Assert.Empty(Pk.FindList("27.01.083")!.Data.Rows); if (lsx == "27.01.083") Assert.Equal(0, Kien(p));
        return (l.Id, p.Id);
    }

    [Fact]
    public void Quet_tay_dien_list_trong_va_phieu_trong()
    {
        var (_, pid) = ListTrong();
        Ton(("LSX 27.01.083-20/12", "16/20", 2000), ("LSX 27.01.083-21/12", "21/30", 493));
        Assert.Contains("27.01.083", Lx.ScanStockLists().Message);
        var l = Pk.FindList("27.01.083")!; Assert.Equal(2493, Tong(l)); Assert.Equal("(tồn kho)", l.File); Assert.NotNull(PhieuKhoService.TagOf(l.Data));
        var p = Pk.List.Single(x => x.Id == pid); Assert.Equal(2493, Kien(p)); Assert.Equal("CGC", p.Khach); Assert.Contains("27.01.083", p.Lsx);
    }

    [Fact]
    public void Xoa_phieu_tao_lai_cung_co_so()
    {
        var (lich, pid) = ListTrong();
        Ton(("LSX 27.01.083-20/12", "16/20", 2493));
        _s.PhieuKho.Load(); _s.PhieuKho.Delete(pid);
        Assert.Equal(2493, Kien(Lx.CreatePhieu(new[] { lich }).Phieu));
    }

    [Fact]
    public void Ton_moi_tu_cap_nhat_mot_lan_khong_dung_list_cua_khach_va_list_da_xoa()
    {
        ListTrong(); Lx.TheoTonMoi();
        var kh = new ListData { Ok = true, Lsx = "26.12.050", Sizes = { new() { Size = "16/20" } } }; kh.Rows.Add(new() { Date = "01.12.2026", Iso = "2026-12-01", Qty = { ["16/20"] = 100 } });
        _s.PhieuKho.Load(); _s.PhieuKho.SaveListData(kh, "khach.pdf");
        Ton(("LSX 27.01.083-20/12", "16/20", 2493), ("LSX 26.12.001-01/12", "16/20", 5), ("LSX 26.12.050-01/12", "16/20", 40), ("LSX 26.12.060-01/12", "16/20", 9));
        Lx.Load();   // chỉ mở Tổng quan / Lịch xuất
        Assert.Equal(2493, Tong(Pk.FindList("27.01.083")!)); Assert.Equal(5, Tong(Pk.FindList("26.12.001")!)); Assert.Equal(9, Tong(Pk.FindList("26.12.060")!));
        Assert.Equal(100, Tong(Pk.FindList("26.12.050")!));
        Assert.Null(Lx.TheoTonMoi());   // tồn chưa đổi → không làm lại
        _s.PhieuKho.DeleteList("26.12.060"); Lx.TheoTonMoi();
        Assert.Null(Pk.FindList("26.12.060"));
    }

    [Fact]
    public void Phieu_da_co_hang_giu_nguyen_phieu_ghep_them_lsx_vua_co_hang()
    {
        var (_, pid) = ListTrong("26.12.001 + 27.01.083");
        // phiếu ghép: 26.12.001 có 7 kiện từ đầu, 27.01.083 chưa có
        var p0 = Pk.List.Single(x => x.Id == pid);
        Assert.Equal(7, Kien(p0)); Assert.Contains("27.01.083", p0.Lsx);
        Ton(("LSX 27.01.083-20/12", "16/20", 100), ("LSX 26.12.001-01/12", "16/20", 3));
        Lx.TheoTonMoi();
        var p = Pk.List.Single(x => x.Id == pid); Assert.Equal(107, Kien(p)); Assert.Equal(p0.Lsx, p.Lsx);
        Ton(("LSX 27.01.083-20/12", "16/20", 50));
        Lx.TheoTonMoi(); Assert.Equal(107, Kien(Pk.List.Single(x => x.Id == pid)));
    }

    [Fact]
    public void Dang_mo_phieu_trong_luu_lai_khong_mat_phan_may_dien()
    {
        var (_, pid) = ListTrong(); var pk = Pk; var mo = PhieuKhoCore.Clone(pk.List.Single(x => x.Id == pid));
        Ton(("LSX 27.01.083-20/12", "16/20", 2493)); Lx.TheoTonMoi();
        mo.Xe.Seal = "S1"; pk.Save(mo);
        var p = Pk.List.Single(x => x.Id == pid); Assert.Equal(2493, Kien(p)); Assert.Equal("S1", p.Xe.Seal); Assert.Equal("CGC", p.Khach);
    }
}
