using KhoLanh.Core.KiemKe;
using KhoLanh.Core.ViTri;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.452 — cột đối chiếu ở bảng chọn dòng xuất Kiểm kê: Đặc tính · Hợp đồng · Lô · Ngày nhập · Loại nhập.</summary>
public class DoiChieuXuat452Tests
{
    private static readonly NgayNhapRo.Map RoMap = new(new Dictionary<string, NgayNhapRo.Info>(StringComparer.Ordinal)
    {
        ["5RO-010210"] = new("2026-12-09", "Nhập chuyển nội bộ"),
    });
    private static readonly DoiChieuXuat.Nguon Ro = new(RoMap, DoiChieuXuat.TonVt.Empty);

    [Fact]
    public void LayTuTrang_VaTheoRo()
    {
        var f = DoiChieuXuat.Maker(new[] { "Vị trí", "Mã hàng", "Đặc tính", "Hợp đồng", "Lô", "Số lượng" }, Ro);
        var c = f(new[] { "TG2.G.11.6.1", "VRH", "IME", "HD 12/2026", "5RO-010210/1", "50" });
        Assert.Equal(new DoiChieuXuat.Cot("IME", "HD 12/2026", "5RO-010210/1", "09/12/2026", "Nhập chuyển nội bộ"), c);
    }

    [Fact]
    public void CotNgayNhapCuaTrang_UuTien_TrongThiTheoRo()
    {
        var f = DoiChieuXuat.Maker(new[] { "Mã hàng", "Lô", "Ngày nhập" }, Ro);
        Assert.Equal("01/12/2026", f(new[] { "A", "5RO-010210", "01/12/2026" }).NgayNhap);
        Assert.Equal("09/12/2026", f(new[] { "A", "5RO-010210", "" }).NgayNhap);
        Assert.Equal("Nhập chuyển nội bộ", f(new[] { "A", "5RO-010210", "01/12/2026" }).LoaiNhap);
    }

    [Fact]
    public void ThieuCot_HoacKhongCoRo_DeTrong()
    {
        var f = DoiChieuXuat.Maker(new[] { "Mã hàng", "Số lượng" }, null);
        Assert.Equal(DoiChieuXuat.Trong, f(new[] { "A", "5" }));
        var g = DoiChieuXuat.Maker(new[] { "Mã hàng", "Lô" }, Ro);
        Assert.Equal("", g(new[] { "A", "LO-KHAC" }).NgayNhap);
        Assert.Equal("", g(new[] { "A" }).Lo);   // dòng ngắn hơn tiêu đề
    }

    [Fact]
    public void TrangThieuHopDong_LayTheoTonViTri()
    {
        var ton = new DoiChieuXuat.TonVt();
        ton.Add("TG1.A.01.1.1", "TPC-VRHLBTNXXXR003140IMA1", "5RO-010210 NSX/1", "Tôm HLSO (10x1kg) - IME - HD25/2026");
        ton.Add("TG1.B.02.1.1", "VRHLBTNXXXR004150IMA1", "", "Tôm HLSO - IMF - HD26/2026");
        var f = DoiChieuXuat.Maker(new[] { "Vị trí", "Mã hàng", "Lô", "Đặc tính" }, new DoiChieuXuat.Nguon(RoMap, ton));
        var a = f(new[] { "TG9.Z", "VRHLBTNXXXR003140IMA1", "5ro-010210 nsx/1", "" });   // khác vị trí, cùng Mã + Lô (mã không TPC-, lô chữ thường)
        Assert.Equal(("IME", "HD25/2026", "09/12/2026"), (a.Dt, a.Hd, a.NgayNhap));
        var b = f(new[] { "TG1.B.02.1.1", "TPC-VRHLBTNXXXR004150IMA1", "", "IMX" });   // không Lô → theo Vị trí + Mã; Đặc tính trang giữ nguyên
        Assert.Equal(("IMX", "HD26/2026"), (b.Dt, b.Hd));
        Assert.Equal(("", ""), (f(new[] { "TG1.A.01.1.1", "MA-KHAC", "", "" }) is var c ? (c.Dt, c.Hd) : default));
    }
}
