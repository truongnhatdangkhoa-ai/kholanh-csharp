using KhoLanh.Core.GiaCong;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.GiaCong.GiaCongCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.395: module Gia công — tồn nguyên liệu / thành phẩm, tồn theo ngày, định mức theo LSX, chặn xả / xuất vượt tồn, lưu / sửa / xóa phiếu.</summary>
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

    private static GcLine L(string loai, string ngay, string ma, double kien, double net, string vt = "TG2.C.03.2", string lsx = "", string so = "") =>
        new() { Id = NewId(), Loai = loai, Ngay = ngay, Ma = ma, Kien = kien, Net = net, ViTri = vt, Lsx = lsx, So = so };

    private static List<GcLine> Mau() => new()
    {
        L(Nhap, "2026-12-02", "HLSO 26/30", 600, 12000, so: "NNL-2612-001"),
        L(Nhap, "2026-12-04", "HLSO 26/30", 400, 8000, "TG2.C.04.1", so: "NNL-2612-002"),
        L(Xuat, "2026-12-03", "HLSO 26/30", 300, 6000, lsx: "LSX 25-118", so: "XNL-2612-001"),
        L(Xuat, "2026-12-05", "HLSO 26/30", 150, 3000, lsx: "LSX 25-118", so: "XNL-2612-002"),
        L(Xuat, "2026-12-06", "HLSO 26/30", 100, 2000, "TG2.C.04.1", lsx: "LSX 25-121", so: "XNL-2612-003"),
        L(NhapTp, "2026-12-06", "PD 31/40", 300, 3000, "TG1.F.02.3", "LSX 25-118", "NTP-2612-001"),
        L(NhapTp, "2026-12-08", "PD 31/40", 390, 3900, "TG1.F.02.4", "LSX 25-118", "NTP-2612-002"),
        L(XuatKhau, "2026-12-09", "PD 31/40", 300, 3000, "TG1.F.02.3", "LSX 25-118", "XK-2612-001"),
    };

    [Fact]
    public void Ton_nguyen_lieu_va_thanh_pham()
    {
        var ls = Mau();
        var nl = TonNl(ls);
        Assert.Equal(2, nl.Count);
        Assert.Equal(150, nl.Single(t => t.ViTri == "TG2.C.03.2").Kien); Assert.Equal(3000, nl.Single(t => t.ViTri == "TG2.C.03.2").Net);
        Assert.Equal(6000, nl.Single(t => t.ViTri == "TG2.C.04.1").Net);
        var tp = TonTp(ls);
        Assert.Single(tp);   // TG1.F.02.3 đã xuất hết
        Assert.Equal(("LSX 25-118", "TG1.F.02.4", 3900.0), (tp[0].Lsx, tp[0].ViTri, tp[0].Net));
        Assert.Equal(20000 - 6000, TonNl(ls, "2026-12-04").Sum(t => t.Net));   // tồn tại ngày 04/12
    }

    [Fact]
    public void Ton_theo_ngay()
    {
        var r = TonTheoNgay(Mau(), false, "", "2026-12-01", "2026-12-10");
        Assert.Equal(new[] { "2026-12-02", "2026-12-03", "2026-12-04", "2026-12-05", "2026-12-06" }, r.Select(x => x.Ngay));
        Assert.Equal((0.0, 12000.0, 0.0, 12000.0), (r[0].Dau, r[0].Nhap, r[0].Xuat, r[0].Cuoi));
        Assert.Equal(9000, r[^1].Cuoi);
        var all = TonTheoNgay(Mau(), false, "", "2026-12-01", "2026-12-10", caNgayTrong: true);
        Assert.Equal(9, all.Count);   // 02/12 → 10/12 (trước ngày phát sinh đầu không hiện)
        Assert.Equal(9000, all[^1].Cuoi);
        var tp = TonTheoNgay(Mau(), true, "LSX 25-118", "2026-12-07", "2026-12-10");
        Assert.Equal(3000, tp[0].Dau);   // phát sinh trước «từ ngày» cộng vào tồn đầu
        Assert.Equal(3900, tp[^1].Cuoi);
    }

    [Fact]
    public void Dinh_muc_theo_lsx_va_mat_hang()
    {
        var ls = Mau(); ls.Add(L(NhapTp, "2026-12-09", "PTO 26/30", 160, 1700, "TG1.F.03.1", "LSX 25-121", "NTP-2612-003"));
        var chuan = new Dictionary<string, double> { ["LSX 25-118"] = 1.30, ["LSX 25-121"] = 1.18 };
        var r = DinhMuc(ls, chuan);
        var a = r.Single(x => x.Key == "LSX 25-118");
        Assert.Equal(("PD 31/40", 9000.0, 6900.0), (a.Phu, a.NlXa, a.TpLen));
        Assert.Equal(Math.Round(9000.0 / 6900, 4), a.DmThucTe);
        Assert.Equal(Math.Round((1 - 6900.0 / 9000) * 100, 2), a.HhThucTe);
        Assert.Equal(Math.Round((1 - 1 / 1.30) * 100, 2), a.HhChuan);
        Assert.True(a.Chenh > 0);
        var mh = DinhMuc(ls, chuan, theoMatHang: true);
        Assert.Equal(new[] { "PD 31/40", "PTO 26/30" }, mh.Select(x => x.Key));
        Assert.Equal(1.18, mh[1].DmChuan);
        // LSX mới chỉ có xả, chưa lên TP: không có định mức thực tế
        ls.Add(L(Xuat, "2026-12-10", "HLSO 26/30", 10, 200, lsx: "LSX 25-130"));
        Assert.Null(DinhMuc(ls, chuan).Single(x => x.Key == "LSX 25-130").DmThucTe);
    }

    [Fact]
    public void Chan_xa_va_xuat_vuot_ton()
    {
        var ls = Mau();
        Assert.Empty(Check(ls, new[] { L(Xuat, "2026-12-10", "HLSO 26/30", 150, 3000, lsx: "LSX 25-121") }));
        Assert.Single(Check(ls, new[] { L(Xuat, "2026-12-10", "HLSO 26/30", 151, 3020, lsx: "LSX 25-121") }));
        Assert.Contains(Check(ls, new[] { L(Xuat, "2026-12-10", "HLSO 26/30", 10, 200) }), e => e.Contains("LSX"));
        Assert.Single(Check(ls, new[] { L(XuatKhau, "2026-12-10", "PD 31/40", 391, 3910, "TG1.F.02.4", "LSX 25-118") }));
        // sửa phiếu xuất: không tính chính phiếu cũ vào tồn
        var old = ls.Single(l => l.So == "XNL-2612-002");
        Assert.Empty(Check(ls, new[] { L(Xuat, "2026-12-05", "HLSO 26/30", 300, 6000, lsx: "LSX 25-118") }, new[] { old.Id }));
        Assert.Equal(3000, NetOf(new GcTon("", "x", "", "", 150, 3000), 150));
        Assert.Equal(1000, NetOf(new GcTon("", "x", "", "", 150, 3000), 50));
    }

    [Fact]
    public void So_phieu_ke_tiep()
    {
        Assert.Equal("NNL-2612-003", NextSo(Mau(), Nhap, "2026-12-20"));
        Assert.Equal("XK-2701-001", NextSo(Mau(), XuatKhau, "2027-01-02"));
    }

    [Fact]
    public void Luu_sua_xoa_phieu()
    {
        Gc.Load();
        var so = Gc.SavePhieu(new[] { L(Nhap, "2026-12-02", "HLSO 26/30", 100, 2000), L(Nhap, "2026-12-02", "HLSO 31/40", 50, 1000) }.Select(l => { l.Id = ""; return l; }).ToList(), null);
        Assert.Equal("NNL-2612-001", so);
        Assert.Equal(2, Gc.Lines.Count);
        var x = Gc.SavePhieu(new List<GcLine> { new() { Loai = Xuat, Ngay = "2026-12-03", Ma = "HLSO 26/30", ViTri = "TG2.C.03.2", Kien = 40, Net = 800, Lsx = "LSX 25-118" } }, null);
        Assert.Throws<BusinessException>(() => Gc.SavePhieu(new List<GcLine> { new() { Loai = Xuat, Ngay = "2026-12-03", Ma = "HLSO 26/30", ViTri = "TG2.C.03.2", Kien = 61, Net = 1220, Lsx = "LSX 25-118" } }, null));
        // không xóa được phiếu nhập đã xả
        Assert.Throws<BusinessException>(() => Gc.DeletePhieu(Nhap, so));
        // sửa phiếu nhập: đổi số kiện dòng 2 → giữ id, dòng 1 không đổi
        var lines = Gc.Lines.Where(l => l.So == so).Select(l => l.Clone()).ToList(); lines.Single(l => l.Ma == "HLSO 31/40").Kien = 60;
        Gc.SavePhieu(lines, lines.Select(l => l.Id).ToList());
        Assert.Equal(60, Gc.Lines.Single(l => l.Ma == "HLSO 31/40").Kien);
        Assert.Equal(3, Gc.Lines.Count);
        Gc.DeletePhieu(Xuat, x); Gc.DeletePhieu(Nhap, so);
        Assert.Empty(Gc.Lines);
        Gc.SaveChuan(new Dictionary<string, double?> { ["LSX 25-118"] = 1.3 });
        Assert.Equal(1.3, Gc.Chuan["LSX 25-118"]);
        Gc.SaveChuan(new Dictionary<string, double?> { ["LSX 25-118"] = null });
        Assert.Empty(Gc.Chuan);
    }

    // ------------------------------------------------------------------ 1.402: số liệu từ tồn kho An An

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

    [Fact]
    public void Ton_tach_theo_dac_tinh_hop_dong()
    {
        GcLine X(string loai, double k, string hd, string lsx = "") { var l = L(loai, "2026-12-02", "M1", k, k * 10, lsx: lsx); l.Hd = hd; l.Dt = "KS"; l.Ten = "Tôm"; return l; }
        var ls = new List<GcLine> { X(Nhap, 10, "HD1"), X(Nhap, 5, "HD2"), X(Xuat, 4, "HD1", "LSX1") };
        var ton = TonNl(ls);
        Assert.Equal(2, ton.Count);
        Assert.Equal(6, ton.Single(t => t.Hd == "HD1").Kien); Assert.Equal("Tôm", ton[0].Ten); Assert.Equal("KS", ton[0].Dt);
        // xả vượt tồn của đúng hợp đồng → chặn (dù tổng mã còn đủ)
        var errs = Check(ls, new List<GcLine> { X(Xuat, 7, "HD1", "LSX1") });
        Assert.Contains(errs, e => e.Contains("HĐ HD1"));
        Assert.Empty(Check(ls, new List<GcLine> { X(Xuat, 5, "HD2", "LSX1") }));
        // lưu / đọc lại giữ tên / đặc tính / hợp đồng
        var back = FromStore(ToStore(ls[1]));
        Assert.Equal(("Tôm", "KS", "HD2"), (back.Ten, back.Dt, back.Hd));
    }
}
