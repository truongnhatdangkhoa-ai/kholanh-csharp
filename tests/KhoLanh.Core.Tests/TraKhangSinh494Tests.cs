using System.Text.Json.Nodes;
using KhoLanh.Core.KhangSinh;
using Xunit;
using static KhoLanh.Core.KhangSinh.KhangSinhCore;
using static KhoLanh.Core.KhangSinh.KhangSinhTraNhanh;

namespace KhoLanh.Core.Tests;

public class TraKhangSinh494Tests
{
    private static Rec R(string lo, string ngay, string dat = "ĐẠT EU, HQ", string note = "", (string mau, string ngay, string dat)? l2 = null, bool chiKiemLai = false)
    {
        var j = new JsonObject { ["date"] = ngay, ["batch"] = lo, ["dat"] = chiKiemLai ? "" : dat, ["kyhieu"] = "", ["note"] = note, ["source"] = chiKiemLai ? "lan2-import" : "", ["inputs"] = new JsonObject() };
        if (l2 is { } l) j["lan2"] = new JsonObject { ["mau"] = l.mau, ["date"] = l.ngay, ["dat"] = l.dat, ["stt"] = 1 };
        return new Rec { Key = $"s:batch:{ngay}:{lo}:x", J = j };
    }
    private static readonly Rec[] Du =
    {
        R("116", "2026-12-20"), R("16", "2026-12-18", l2: ("MKS chờ 2", "2026-12-21", "ĐẠT NHẬT, HQ")), R("16", "2026-11-18"),
        R("5", "2026-12-16", note: "ao 16"), R("18", "2026-12-17", "KHÔNG ĐẠT"), R("9", "2026-12-01", l2: ("L9", "2026-12-03", "ĐẠT EU"), chiKiemLai: true),
    };

    [Fact]
    public void Go_moi_so_lo_chi_do_so_lo_dung_so_xep_truoc()
    {
        var k = Tim(Du, "16");
        Assert.Equal(new[] { "16/2026-12-18", "16/2026-11-18", "116/2026-12-20" }, k.Dong.Select(r => r.Batch + "/" + r.Date));
        Assert.Equal(3, k.Tong);   // lô 5 (ngày 16/12, ghi chú «ao 16») không lẫn vào
    }

    [Theory]
    [InlineData("L16", 2)]
    [InlineData("L16 18/11", 1)]
    [InlineData("mks2", 1)]
    [InlineData("không đạt", 1)]
    [InlineData("ao 16", 1)]
    [InlineData("zzz", 0)]
    public void Hieu_o_tim_nhu_trang_ket_qua_khang_sinh(string q, int n) => Assert.Equal(n, Tim(Du, q).Tong);

    [Theory]
    [InlineData("L16 18.12.2026", 1, "")]
    [InlineData("L16 22.5.2026", 2, "Các ngày khác của «L16»")]
    [InlineData("L77 17/12", 1, "Các lô khác ngày 17/12")]
    [InlineData("L77 22.5.2026", 0, "")]
    [InlineData("L77", 0, "")]
    public void Khong_co_dung_lo_va_ngay_thi_goi_y_497(string q, int n, string goiY)
    {
        var k = Tim(Du, q); Assert.Equal(n, k.Tong);
        if (goiY.Length == 0) Assert.Equal("", k.GoiY); else Assert.Contains(goiY, k.GoiY);
    }

    [Fact]
    public void Trong_thi_moi_nhat_truoc_gioi_han_so_dong_giu_lo_chi_co_kiem_lai()
    {
        var k = Tim(Du, " ", 2);
        Assert.Equal(new[] { "116", "16" }, k.Dong.Select(r => r.Batch)); Assert.Equal(6, k.Tong);
        var r9 = Assert.Single(Tim(Du, "9").Dong); Assert.Equal("", r9.Dat); Assert.NotNull(r9.R.Lan2Latest);
    }

    [Fact]
    public void Nhan_thi_truong_tach_dung_khong_mat_chu()
    {
        Assert.Equal(new[] { ("NHẬT", Loai.Nhat), ("ASC-A,B", Loai.Asc), ("MỸ", Loai.My), ("HQ", Loai.Hq) }, Nhan("ĐẠT NHẬT, ASC-A, B, MỸ, HQ"));
        Assert.Equal(new[] { ("KHÔNG ĐẠT", Loai.KhongDat) }, Nhan("Không đạt"));
        Assert.Equal(new[] { ("TRUNG QUỐC", Loai.Khac), ("EU", Loai.Eu) }, Nhan("ĐẠT TRUNG QUỐC, EU"));
        Assert.Empty(Nhan(""));
        Assert.All(DefaultRules(), r => Assert.DoesNotContain(Nhan(r.Dat), x => x.Loai == Loai.Khac));   // mọi quy định mặc định đều có màu riêng
    }
}
