using KhoLanh.Core.GiaCong;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.GiaCong.GiaCongCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.403: Gia công rút gọn — danh sách NL / TP chọn từ Tồn kho An An (số tồn đọc sống), dán mã, nhật ký xuất, định mức theo LSX.</summary>
public class GiaCongTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-gc-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private GiaCongService Gc => _s.GiaCong;
    public GiaCongTests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "QT", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
        Gc.Now = () => new DateTime(2026, 12, 10, 9, 0, 0);
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static KhoLanh.Core.TimNhanh.GsRow G(string src, string ma, string vt, string dt, string hd, double ton, double? kg, string ten = "Tôm HLSO") =>
        new() { Src = src, Ma = ma, Vt = vt, Dt = dt, Hd = hd, Ton = ton, Kg = kg, Ten = ten };

    [Fact]
    public void Nguon_ton_an_an_goi_y_va_tu_dien()
    {
        var src = GcNguon.Build(new[]
        {
            G("M01VT", "1HLSO2630A", "TG2.C.03.2", "Không KS", "HD 01", 100, 1000),
            G("M01VT", "1HLSO2630A", "TG2.C.03.2", "Không KS", "HD 01", 50, 500),   // cùng khóa → cộng
            G("M01VT", "1HLSO2630A", "TG2.C.04.1", "Không KS", "HD 02", 20, 300),
            G("M01", "2PD3140B", "", "MKS", "HD 09", 30, 300, "Tôm PD"),
            G("M02", "9GUI", "", "", "", 5, 50),                                   // kho gửi: không lấy
        }, new[] { ("3TPMOI", "Thành phẩm mới"), ("2PD3140B", "trùng") });
        Assert.Equal(4, src.Count);
        var a = src.First(x => x.Vt == "TG2.C.03.2");
        Assert.Equal(150, a.Ton); Assert.Equal(1500, a.Kg); Assert.Equal(10, a.Tl);
        Assert.DoesNotContain(src, x => x.Ma == "9GUI");

        // gợi ý: khớp đúng chuỗi gõ (bỏ dấu, bỏ khoảng trắng), không gần giống
        Assert.Equal(2, GcNguon.Search(src, "hlso 2630").Count);
        Assert.Single(GcNguon.Search(src, "hd 02"));
        Assert.Empty(GcNguon.Search(src, "HLSO2631"));
        Assert.Equal("Tôm PD", GcNguon.Search(src, "tom pd").Single().Ten);
        // không dòng tồn nào khớp → Danh mục mã hàng
        Assert.Equal("3TPMOI", GcNguon.Search(src, "3tpm").Single().Ma);

        var idx = GcNguon.Index(src);
        // mã 2 vị trí / 2 hợp đồng → chỉ điền tên + đặc tính (duy nhất); vị trí / hợp đồng để trống cho chọn gợi ý
        Assert.Equal(("Tôm HLSO", "Không KS", "", ""), GcNguon.Fill(idx, "1hlso2630a"));
        Assert.Equal(("Tôm PD", "MKS", "HD 09", ""), GcNguon.Fill(idx, "2PD3140B"));
        Assert.Equal(10, GcNguon.TlOf(idx, "1HLSO2630A", "tg2.c.03.2"));
        Assert.Equal(0, GcNguon.TlOf(idx, "1HLSO2630A", ""));                 // 2 trọng lượng (10 / 15) mà không rõ vị trí → không đoán
        Assert.True(GcNguon.Known(idx, "3TPMOI")); Assert.False(GcNguon.Known(idx, "XYZ"));
    }

    private static Dictionary<string, GcLive> LiveMau() => Live(GcNguon.Build(new[]
    {
        G("M01VT", "1100235", "A1-03", "Block 2kg", "GC-118", 50, 1000, "Tôm thẻ NL"),
        G("M01VT", "1100235", "A1-04", "Block 2kg", "GC-118", 25, 500, "Tôm thẻ NL"),     // khác vị trí, cùng khóa → cộng
        G("M01VT", "1100235", "A1-05", "Block 2kg", "GC-124", 10, 200, "Tôm thẻ NL"),     // khác hợp đồng → dòng riêng
        G("M01", "1100410", "", "Block", "GC-121", 30, 540, "Tôm sú NL"),
        G("M01VT", "2200871", "D1-01", "IQF", "2612-07", 64, 640, "Tôm PD IQF"),
        G("M01VT", "2200872", "D1-02", "IQF", "2612-07", 26, 260, "Tôm PD IQF"),
        G("M01VT", "2200915", "D2-05", "PTO", "2612-09", 28, 280, "Tôm sú PTO"),
    }));

    [Fact]
    public void Ton_an_an_gom_theo_ma_dac_tinh_hop_dong()
    {
        var live = LiveMau();
        Assert.Equal(6, live.Count);
        var a = live[KeyOf("1100235", "block 2kg", " GC-118 ")];          // khóa không phân biệt hoa thường / khoảng trắng
        Assert.Equal(75, a.Kien); Assert.Equal(1500, a.Kg); Assert.Equal(20, a.Tl); Assert.Equal("A1-03, A1-04", a.Vt);
        Assert.Equal(20, KgOf(a, 1)); Assert.Equal(1500, KgOf(a, 75)); Assert.Equal(0, KgOf(null, 5));
        var tp = ItemOf(live[KeyOf("2200871", "IQF", "2612-07")], Tp);
        Assert.Equal(("2612-07", 64.0, 640.0, true), (tp.Lsx, tp.Kien, tp.Kg, tp.Tinh));
        Assert.Equal(0, ItemOf(a, Nl).Kg);
    }

    [Fact]
    public void Dan_danh_sach_ma_khong_doan()
    {
        var live = LiveMau();
        var (f, miss) = ParsePaste("Mã hàng\tHợp đồng\n1100235\tGC-118\n1100410\n1100999\n1100235\tGC-999\n1100235\tgc-118\n", live);
        Assert.Equal(new[] { "1100235|GC-118", "1100410|GC-121" }, f.Select(x => x.Ma + "|" + x.Hd));
        Assert.Equal(new[] { "1100999", "1100235 · GC-999" }, miss);
        // không ghi hợp đồng → lấy mọi hợp đồng của mã
        Assert.Equal(2, ParsePaste("1100235", live).Found.Count);
    }

    [Fact]
    public void Danh_sach_nhat_ky_va_dinh_muc_theo_lsx()
    {
        var live = LiveMau();
        Gc.Load();
        Assert.Equal(2, Gc.AddItems(new[] { ItemOf(live[KeyOf("1100235", "Block 2kg", "GC-118")], Nl), ItemOf(live[KeyOf("1100410", "Block", "GC-121")], Nl) }));
        Assert.Equal(0, Gc.AddItems(new[] { ItemOf(live[KeyOf("1100235", "Block 2kg", "GC-118")], Nl) }));   // trùng → bỏ
        Assert.Equal(2, Gc.NlItems.Count());

        GcXuat X(string ngay, string lsx, string ma, string dt, string hd, double k) { var l = live[KeyOf(ma, dt, hd)]; return new GcXuat { Ngay = ngay, Lsx = lsx, Ma = l.Ma, Dt = l.Dt, Hd = l.Hd, Ten = l.Ten, Kien = k, Kg = KgOf(l, k) }; }
        Assert.Throws<BusinessException>(() => Gc.GhiXuat(new List<GcXuat> { X("2026-12-05", "", "1100235", "Block 2kg", "GC-118", 30) }));   // thiếu LSX
        Gc.GhiXuat(new List<GcXuat> { X("2026-12-05", "2612-07", "1100235", "Block 2kg", "GC-118", 30) });
        Gc.Now = () => new DateTime(2026, 12, 8, 9, 0, 0);
        Gc.GhiXuat(new List<GcXuat> { X("2026-12-08", "2612-07", "1100235", "Block 2kg", "GC-118", 35) });
        Gc.GhiXuat(new List<GcXuat> { X("2026-12-09", "2612-09", "1100410", "Block", "GC-121", 22) });
        Assert.Equal(3, Gc.Xuats.Count);
        Assert.Equal((65.0, 1300.0), DaXuat(Gc.Xuats)[KeyOf("1100235", "Block 2kg", "GC-118")]);

        // đề xuất thành phẩm theo Hợp đồng = LSX đã xuất
        var goiY = GoiYTp(live, Gc.Xuats, Gc.Items);
        Assert.Equal(new[] { "2200871", "2200872", "2200915" }, goiY.Select(x => x.Ma));
        Gc.AddItems(goiY.Select(x => ItemOf(x, Tp)));
        Assert.Empty(GoiYTp(live, Gc.Xuats, Gc.Items));

        var dm = DinhMuc(Gc.Xuats, Gc.Items);
        var a = dm.Single(d => d.Lsx == "2612-07");
        Assert.Equal((1300.0, 900.0, 2), (a.NlKg, a.TpKg, a.LanXuat));
        Assert.Equal(1.4444, a.DinhMuc); Assert.Equal(30.77, a.HaoHut); Assert.Equal(69.23, a.ThuHoi);
        Assert.Equal(("2026-12-05", "2026-12-08"), (a.NgayTu, a.NgayDen));
        var b = dm.Single(d => d.Lsx == "2612-09");
        Assert.Equal(396, b.NlKg); Assert.Equal(280, b.TpKg);

        // bỏ tích 1 dòng TP → không tính; đổi LSX dòng TP
        var t72 = Gc.TpItems.Single(i => i.Ma == "2200872");
        Gc.UpdateTp(new Dictionary<string, (string?, bool?, double?, double?)> { [t72.Id] = (null, false, null, null) }, "Bỏ tính");
        Assert.Equal(640, DinhMuc(Gc.Xuats, Gc.Items).Single(d => d.Lsx == "2612-07").TpKg);
        Gc.UpdateTp(new Dictionary<string, (string?, bool?, double?, double?)> { [t72.Id] = ("LSX-MOI", true, 20, 200) }, "Đổi LSX");
        var moi = DinhMuc(Gc.Xuats, Gc.Items).Single(d => d.Lsx == "LSX-MOI");
        Assert.Equal((0.0, 200.0, (double?)null), (moi.NlKg, moi.TpKg, moi.DinhMuc));   // chưa xuất NL → không có định mức

        // xóa nhật ký / bỏ dòng; đọc lại từ đĩa giữ nguyên
        Gc.XoaXuat(new[] { Gc.Xuats.First(x => x.Lsx == "2612-09").Id });
        Gc.RemoveItems(new[] { Gc.NlItems.First(i => i.Ma == "1100410").Id });
        Gc.Load();
        Assert.Equal(2, Gc.Xuats.Count); Assert.Single(Gc.NlItems); Assert.Equal(3, Gc.TpItems.Count());
        Assert.False(Gc.TpItems.Single(i => i.Ma == "2200871").Tinh is false);
        Assert.Equal("LSX-MOI", Gc.TpItems.Single(i => i.Ma == "2200872").Lsx);
    }
}
