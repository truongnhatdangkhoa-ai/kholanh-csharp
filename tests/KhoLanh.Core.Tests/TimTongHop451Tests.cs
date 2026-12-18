using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.451 — ô «Tìm tổng hợp» của popup F4 › Danh sách vị trí (thay ô Số lệnh) + Ngày nhập theo số RO khi thêm dòng.</summary>
public class TimTongHop451Tests
{
    private static readonly string[] Row = { "TG1.A.01.2.2", "VRHOITNXXXR000170JPA1", "170", "32.EU-H", "5RO-010030 NGO/2/C1/2/GK02", "31/10/2026", "50" };

    [Fact]
    public void Rong_KhongLoc()
    {
        Assert.Empty(TimTongHop.Parse("  , ; "));
        Assert.True(TimTongHop.Match(TimTongHop.Parse(""), Row));
    }

    [Fact]
    public void NhieuTu_PhaiCoDu_OCotBatKy()
    {
        Assert.True(TimTongHop.Match(TimTongHop.Parse("tg1.a 170 eu-h"), Row));
        Assert.True(TimTongHop.Match(TimTongHop.Parse("10030"), Row));            // số lệnh = phần số của Lô
        Assert.True(TimTongHop.Match(TimTongHop.Parse("10/2026"), Row));          // ngày nhập
        Assert.False(TimTongHop.Match(TimTongHop.Parse("TG1.A 115"), Row));       // thiếu 1 từ
    }

    [Fact]
    public void DauPhay_MotTrongCacNhom()
    {
        Assert.True(TimTongHop.Match(TimTongHop.Parse("10208, 10030"), Row));
        Assert.False(TimTongHop.Match(TimTongHop.Parse("10208; 10211"), Row));
        Assert.Equal(2, TimTongHop.Parse("10208 TG1\n10211").Count);
    }

    [Fact]
    public void Rows_DienNgayNhapTheoRo()
    {
        var v = Parse("TG1.A.01.2.2")!;
        var p = new Pos { Kho = v.Kho, Khu = v.Khu, D = v.D, T = v.T, K = v.K, Code = v.Code, It = new() { new Item { Ma = "M", Lo = "5RO-010030 NGO/2", Sl = 5, Tl = 10 } } };
        var lines = SoLenhChon.Lines(new[] { p }, Array.Empty<string>(), Array.Empty<NhapSauKk.Dong>(), false, "", "");
        var cot = SoDoChon.Cot.Of(new[] { "Vị trí", "Mã hàng", "Số lượng", "Ngày nhập" });
        var r = SoLenhChon.Rows(lines, cot, 3, false, (_, _) => "", lo => lo.StartsWith("5RO-010030") ? "31/10/2026" : "");
        Assert.Contains((3, "31/10/2026"), r.Single());
        var r2 = SoLenhChon.Rows(lines, cot, 3, false, (_, _) => "");
        Assert.DoesNotContain(r2.Single(), x => x.C == 3);
    }
}
