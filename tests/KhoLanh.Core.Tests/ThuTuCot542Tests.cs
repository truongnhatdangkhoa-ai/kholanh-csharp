using KhoLanh.Core.Entry;
using Xunit;

namespace KhoLanh.Core.Tests;

public class ThuTuCot542Tests
{
    private static readonly string[] Trang = { "Vị trí", "Mã hàng", "Tên hàng", "Số lượng", "Ghi chú" };

    [Fact]
    public void Chua_luu_thi_giu_nguyen()
    {
        var o = ThuTuCot.ThuTu(Trang, new List<string>());
        Assert.True(ThuTuCot.GiuNguyen(o));
        Assert.True(ThuTuCot.GiuNguyen(ThuTuCot.ThuTu(Trang, ThuTuCot.Doc("hỏng"))));
    }

    [Fact]
    public void Xep_theo_thu_tu_da_luu_khong_phan_biet_hoa_thuong_va_khoang_trang()
    {
        var luu = ThuTuCot.Doc(ThuTuCot.Ghi(new[] { "mã hàng", "SỐ  LƯỢNG", "Vị trí", "Tên hàng", "Ghi chú" }));
        var o = ThuTuCot.ThuTu(Trang, luu);
        Assert.Equal(new[] { 1, 3, 0, 2, 4 }, o);
    }

    [Fact]
    public void Cot_moi_dung_sau_cot_dung_truoc_no_trong_trang()
    {
        // tài khoản lưu khi trang chưa có «Tên hàng»; trang giờ có thêm cột đó sau «Mã hàng»
        var o = ThuTuCot.ThuTu(Trang, new List<string> { "Số lượng", "Mã hàng", "Vị trí", "Ghi chú" });
        Assert.Equal(new[] { "Số lượng", "Mã hàng", "Tên hàng", "Vị trí", "Ghi chú" }, o.Select(i => Trang[i]));
        var o2 = ThuTuCot.ThuTu(new[] { "STT", "Vị trí", "Mã hàng" }, new List<string> { "Mã hàng", "Vị trí" });
        Assert.Equal(new[] { "STT", "Mã hàng", "Vị trí" }, o2.Select(i => new[] { "STT", "Vị trí", "Mã hàng" }[i]));
    }

    [Fact]
    public void Xep_roi_tra_ve_dung_dong_goc_giu_cot_an_o_cuoi()
    {
        var o = ThuTuCot.ThuTu(Trang, new List<string> { "Ghi chú", "Số lượng" });
        var dong = new[] { "A1", "MH1", "Tôm", "5", "gc", "b.c1:1" };   // ô cuối = cột ẩn màu ô
        var hien = ThuTuCot.Xep(dong, o);
        Assert.Equal("b.c1:1", hien[^1]);
        Assert.Equal(dong, ThuTuCot.Tra(hien, o));
        var ngan = ThuTuCot.Xep(new[] { "A1" }, o);   // dòng ngắn hơn số cột
        Assert.Equal(new[] { "A1", "", "", "", "" }, ThuTuCot.Tra(ngan, o));
    }

    [Fact]
    public void Khoa_theo_module_va_mau()
    {
        Assert.Equal("bocuc.cot:m6:kiem-ke", ThuTuCot.Khoa("m6", "kiem-ke"));
        Assert.Equal("bocuc.cot:m6:trang", ThuTuCot.Khoa("m6", ""));
        Assert.Equal("bocuc.dong:m6", ThuTuCot.KhoaCaoDong("m6"));
    }

    [Fact]
    public void Cao_dong_doc_ghi_trong_gioi_han()
    {
        Assert.Equal(40, ThuTuCot.DocCao(ThuTuCot.GhiCao(40.4)));
        Assert.Null(ThuTuCot.DocCao(ThuTuCot.GhiCao(double.NaN)));
        Assert.Null(ThuTuCot.DocCao("500"));
        Assert.Null(ThuTuCot.DocCao("abc"));
    }

    [Fact]
    public void Dinh_dang_o_chi_doi_muc_da_chon()
    {
        var cu = CellColors.SetStyle(CellColors.Set("", new[] { "c1", "c2" }, "y"), new[] { "c1" }, CellColors.Italic, true);
        var moi = new DinhDangChon(Dam: true, Chu: "#C00000").ApDung(cu, new[] { "c1", "c2" });
        Assert.Equal(1 | 2, CellColors.StyleFlags(moi, "c1"));   // nghiêng cũ giữ nguyên, thêm đậm
        Assert.Equal(1, CellColors.StyleFlags(moi, "c2"));
        Assert.Equal(CellColors.Hex("y"), CellColors.Codes(moi).TryGetValue("c2", out var n) ? CellColors.Hex(n) : null);   // nền giữ nguyên
        Assert.Equal("#C00000", CellColors.FgHex(moi, "c2"));
        var bo = new DinhDangChon(Nghieng: false, Nen: "").ApDung(moi, new[] { "c1" });
        Assert.Equal(1, CellColors.StyleFlags(bo, "c1"));
        Assert.False(CellColors.Codes(bo).ContainsKey("c1"));
        Assert.True(new DinhDangChon().TrongKhong);
        Assert.Equal(cu, new DinhDangChon().ApDung(cu, new[] { "c1" }));
    }
}
