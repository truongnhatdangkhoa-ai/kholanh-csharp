using KhoLanh.Core.PhieuKho;
using Xunit;

namespace KhoLanh.Core.Tests;

public class ThuTuSoPhieu533Tests
{
    [Fact]
    public void Xep_theo_so_phieu_khong_theo_ngay_hay_luc_tao()
    {
        var ds = new[] { ("34.12 XKAA 34", "2026-12-31"), ("35.12 XKAA 35", "2026-12-31"), ("9.12 XKAA 09", "2026-12-30"), ("10.12 XKTP 01", "2026-12-08"), ("100.12 XKAA 99", "2026-12-01"), ("", "2026-12-02"), ("40.11 XKAA 40", "2026-12-01") };
        Assert.Equal(new[] { "", "100.12 XKAA 99", "35.12 XKAA 35", "34.12 XKAA 34", "10.12 XKTP 01", "9.12 XKAA 09", "40.11 XKAA 40" },
            ds.OrderByDescending(x => PhieuKhoCore.ThuTuSo(x.Item1, x.Item2)).Select(x => x.Item1));
    }

    [Fact]
    public void So_thang_12_trong_thang_1_la_thang_truoc()
    {
        Assert.True(PhieuKhoCore.ThuTuSo("36.12 XKAA 36", "2027-01-02") < PhieuKhoCore.ThuTuSo("01.01 XKAA 01", "2027-01-02"));
        Assert.True(PhieuKhoCore.ThuTuSo("01.01 XKAA 01", "2026-12-31") > PhieuKhoCore.ThuTuSo("36.12 XKAA 36", "2026-12-31"));
        Assert.True(PhieuKhoCore.ThuTuSo("02.12-XGK 30", "2026-12-05") > PhieuKhoCore.ThuTuSo("01.12-XGK 29", "2026-12-20"));
    }
}
