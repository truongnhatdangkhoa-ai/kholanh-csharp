using KhoLanh.Core.TroLy;
using Xunit;

namespace KhoLanh.Core.Tests;

public class Cham351Tests
{
    [Fact]
    public void Thoi_gian_tung_giai_doan_khong_tach_nhom_va_hien_o_lan_cham_nhat_351()
    {
        var t = DateTime.Now;
        var list = new List<Perf.Entry>
        {
            new(t, "Đẩy lên điện thoại", "M01, M02 · định kỳ" + Perf.TimingMark + "bỏ qua 0 bảng, M01 3.0s", 190_000, 0, "M", "1.349"),
            new(t, "Đẩy lên điện thoại", "M01, M02 · định kỳ" + Perf.TimingMark + "bỏ qua 2 bảng, M01 bỏ qua", 3_000, 0, "M", "1.349"),
        };
        var g = Assert.Single(Perf.Summary(list));
        Assert.Equal(2, g.Count);
        Assert.Equal("M01, M02 · định kỳ", g.Detail);
        Assert.Contains("M01 3.0s", g.Worst);
        var f = Assert.Single(TroLyChecks.CheckSlow(list));
        Assert.Contains("lần chậm nhất mất ở: bỏ qua 0 bảng", f.Detail);
    }
}
