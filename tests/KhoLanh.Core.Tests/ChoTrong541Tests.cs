using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.541: thẻ «Chỗ trống trong kho» ở Tổng quan.</summary>
public class ChoTrong541Tests
{
    private static StockRow R(string vt, string ma) => new() { Vt = vt, Ma = ma, Sl = 10, Tl = 10 };

    [Fact]
    public void Dem_tang_trong_day_vuot_va_cho_con()
    {
        // TG1.A: 1 dãy × 2 tầng × 4 khoang = 8 chỗ; TG1.B: 1 dãy × 1 tầng × 3 khoang; TG2.C: 2 dãy × 1 tầng × 2 khoang
        var cfg = new Cfg
        {
            ["TG1"] = new() { new() { Khu = "A", D = 1, K = 4, T = 2 }, new() { Khu = "B", D = 1, K = 3, T = 1 } },
            ["TG2"] = new() { new() { Khu = "C", D = 2, K = 2, T = 1 } },
        };
        var rows = new[]
        {
            R("TG1.A.01.1.1", "M1"), R("TG1.A.01.1.2", "M2"),                                   // tầng 1 khu A: 2 / 4
            R("TG1.B.01.1.1", "M1"), R("TG1.B.01.1.1", "M2"), R("TG1.B.01.1.2", "M3"), R("TG1.B.01.1.3", "M4"),   // 4 pallet / 3 khoang → vượt
            R("TG2.C.01.1.1", "M1"), R("TG2.C.01.1.2", "M2"),                                   // dãy 1 đầy, dãy 2 trống
            R("TG1.Z.01.1.1", "M9"),                                                             // chưa nhập vị trí: không tính
        };
        var kq = ChoTrong.Tinh(Build(rows, cfg, _ => null, (_, _) => ""));
        var a = kq.Khu.Single(d => d.Khu == "A");
        Assert.Equal((2, 1, 0, 0, 8, 2, 6), (a.Tang, a.TangTrong, a.TangDay, a.TangVuot, a.SucChua, a.DaDung, a.ChoCon));
        var b = kq.Khu.Single(d => d.Khu == "B");
        Assert.Equal((1, 0, 0, 1, 3, 4, 0), (b.Tang, b.TangTrong, b.TangDay, b.TangVuot, b.SucChua, b.DaDung, b.ChoCon));
        Assert.Equal(133, b.PhanTram);
        var c = kq.Khu.Single(d => d.Khu == "C");
        Assert.Equal((2, 1, 1, 0, 4, 2, 2), (c.Tang, c.TangTrong, c.TangDay, c.TangVuot, c.SucChua, c.DaDung, c.ChoCon));
        Assert.DoesNotContain(kq.Khu, d => d.Khu == "Z");
        var k1 = kq.Kho.Single(d => d.Kho == "TG1");
        Assert.Equal((3, 1, 1, 11, 6, 6), (k1.Tang, k1.TangTrong, k1.TangVuot, k1.SucChua, k1.DaDung, k1.ChoCon));
        Assert.Equal("Kho 1", k1.Ten); Assert.Equal("Kho 1 · khu A", a.Ten);
        Assert.Equal(8, kq.Tong.ChoCon); Assert.Equal(15, kq.Tong.SucChua);
    }

    [Fact]
    public void Nhom_cung_loai_cung_size_la_mot_pallet()
    {
        var cfg = new Cfg { ["TG1"] = new() { new() { Khu = "A", D = 1, K = 2, T = 1 } } };
        var rows = new[] { R("TG1.A.01.1.1", "M1"), R("TG1.A.01.1.1", "M2") };
        var kq = ChoTrong.Tinh(Build(rows, cfg, _ => null, (_, _) => "NL|90"));   // 2 mã cùng nhóm → 1 pallet
        Assert.Equal(1, kq.Tong.ChoCon);
        Assert.Equal(1, kq.Tong.DaDung);
    }

    [Fact]
    public void Chua_co_cau_hinh_thi_khong_hien()
    {
        var kq = ChoTrong.Tinh(new Built());
        Assert.False(kq.Co);
        Assert.Equal(0, kq.Tong.SucChua);
    }
}
