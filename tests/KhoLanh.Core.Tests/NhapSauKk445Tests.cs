using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.445 — Thêm hàng nhập sau kiểm kê: tìm theo số lệnh thẳng từ Tồn theo vị trí (không cần file nhập).</summary>
public class NhapSauKk445Tests
{
    private static Pos P(string code, params Item[] it) { var v = Parse(code)!; return new Pos { Kho = v.Kho, Khu = v.Khu, D = v.D, T = v.T, K = v.K, Z = v.Z, Code = v.Code, It = it.ToList() }; }

    private static readonly Pos[] Ton =
    {
        P("TG2.E.08.4.1", new Item { Ma = "VRPDITNEUFF104150JRA1", Lo = "5RO-010208 NSX/14/C1/", Sl = 20, Tl = 9 }),
        P("TG2.F.04.1.1", new Item { Ma = "VRPDITNXXXR001620KAA1", Lo = "5RO-010208 NSX/15/C1/", Sl = 4, Tl = 10 }, new Item { Ma = "VRPDITNXXXR001620KAA1", Lo = "5RO-010208 NSX/16/C1/", Sl = 3, Tl = 10 }),
        P("TG2.F.04.7.1", new Item { Ma = "VLBRIBNJTKR00XXXXKAA1", Lo = "5RO-010211 NSX/1/C1/", Sl = 6, Tl = 10 }),
        P("TG2.Z.01.1.1", new Item { Ma = "X", Lo = "5RO-010300 NKH/1/C1/", Sl = 2 }),
        P("TG2.H.02.7.2", new Item { Ma = "VRHLITMXXXR003140JRA1", Lo = "5RO-009999 NSX/1/C1/", Sl = 9 }),
    };

    [Fact]
    public void TimOf_TachNhieuSo_ChuHoa_BoTrung()
    {
        Assert.Equal(new[] { "5RO-010208", "10211", "5RO-010300" }, NhapSauKk.TimOf(" 5ro-010208, 10211;\n5RO-010300 NSX/1 5RO-010208\tabc "));
        Assert.Empty(NhapSauKk.TimOf("   "));
        Assert.Empty(NhapSauKk.TimOf(null));
    }

    [Fact]
    public void Khop_DuSo_HoacPhanSo()
    {
        Assert.True(NhapSauKk.Khop("5RO-010208", new[] { "5RO-010208" }));
        Assert.True(NhapSauKk.Khop("5RO-010208", new[] { "010208" }));
        Assert.True(NhapSauKk.Khop("5RO-010208", new[] { "10208" }));
        Assert.False(NhapSauKk.Khop("5RO-010208", new[] { "0208" }));   // không khớp một phần
        Assert.False(NhapSauKk.Khop("5RO-010208", new[] { "5RO-010209", "000" }));
    }

    [Fact]
    public void Ghep_KhongCoFile_TimTheoSoLenh_LayHangTonViTri_KhongTichSan()
    {
        var ds = NhapSauKk.Ghep(Ton, new Dictionary<string, NhapSauKk.Phieu>(), new NhapSauKk.DemNgay(), "", new HashSet<string>(), NhapSauKk.TimOf("10208"));
        Assert.Equal(2, ds.Count);                                              // chỉ số lệnh đã gõ, gộp 2 lô cùng mã ở 1 vị trí
        var f = ds.Single(d => d.Code == "TG2.F.04.1.1");
        Assert.Equal(7, f.Sl); Assert.Equal("5RO-010208", f.So);
        Assert.All(ds, d => { Assert.True(d.Tim); Assert.Equal("", d.Ngay); Assert.Equal(NhapSauKk.ThieuNgay, d.State); Assert.False(d.Tick); });
        Assert.Contains("tìm theo số lệnh", f.Why);
    }

    [Fact]
    public void Ghep_KhongTim_NhuCu()
    {
        Assert.Empty(NhapSauKk.Ghep(Ton, new Dictionary<string, NhapSauKk.Phieu>(), new NhapSauKk.DemNgay(), "", new HashSet<string>()));
        Assert.Empty(NhapSauKk.Ghep(Ton, new Dictionary<string, NhapSauKk.Phieu>(), new NhapSauKk.DemNgay(), "", new HashSet<string>(), new List<string>()));
    }

    [Fact]
    public void Ghep_SoLenhCoTrongFile_DungNgayLoaiCuaFile()
    {
        var ph = new Dictionary<string, NhapSauKk.Phieu> { ["5RO-010208"] = new("5RO-010208", "2026-12-09", "Nhập sản xuất") };
        var dem = NhapSauKk.DemNgay.Of(new[] { ("TG2.F.04.1.1", "2026-12-02") });
        var ds = NhapSauKk.Ghep(Ton, ph, dem, "", new HashSet<string>(), NhapSauKk.TimOf("5RO-010208, 5RO-010211"));
        Assert.Equal(3, ds.Count);
        var f = ds.Single(d => d.Code == "TG2.F.04.1.1");
        Assert.False(f.Tim); Assert.Equal("2026-12-09", f.Ngay); Assert.Equal("Nhập sản xuất", f.Loai); Assert.Equal(NhapSauKk.GoiY, f.State);
        Assert.True(ds.Single(d => d.So == "5RO-010211").Tim);
    }

    [Fact]
    public void Them_DongTim_GhiChuSoLenh_KhongNgayNhap_ChongTrung()
    {
        var cols = new[] { "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Tổng Net(kg)", "Ghi chú", "Ngày nhập" };
        var d = NhapSauKk.Ghep(Ton, new Dictionary<string, NhapSauKk.Phieu>(), new NhapSauKk.DemNgay(), "", new HashSet<string>(), NhapSauKk.TimOf("10211")).Single();
        var cells = NhapSauKk.Cells(SoDoChon.Cot.Of(cols), NhapSauKk.NgayNhapCol(cols), d, (_, _) => "").ToDictionary(x => x.C, x => x.V);
        Assert.Equal("nhập sau KK · 5RO-010211", cells[6]);
        Assert.False(cells.ContainsKey(7));                                   // chưa có ngày nhập → để trống
        var added = NhapSauKk.AddedOf(new[] { (cells[0], cells[1], cells[6]) });
        var again = NhapSauKk.Ghep(Ton, new Dictionary<string, NhapSauKk.Phieu>(), new NhapSauKk.DemNgay(), "", added, NhapSauKk.TimOf("10211")).Single();
        Assert.True(again.Added);
    }

    [Fact]
    public void TimThieu_BaoKhongCo_VaChiKhuZ()
    {
        var (khong, chiZ) = NhapSauKk.TimThieu(Ton, NhapSauKk.TimOf("10208 10300 5RO-777777"));
        Assert.Equal(new[] { "5RO-777777" }, khong);
        Assert.Equal(new[] { "10300" }, chiZ);
    }
}
