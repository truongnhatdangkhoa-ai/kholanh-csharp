using KhoLanh.Core.DoiChieu;
using Xunit;
using static KhoLanh.Core.DoiChieu.DcxEngine;

namespace KhoLanh.Core.Tests;

/// <summary>1.374: nạp file gốc đối chiếu theo từng ngày × từng loại — loại vắng trong file không bị đụng tới.</summary>
public class NapGoc374Tests
{
    private static Row R(string ngay, string ma, double sl) => new() { Ngay = ngay, Ma = ma, Sl = sl, Net = sl * 10 };
    private static Dictionary<string, Cur> Cur(params (string ngay, string ma, double sl)[] a) => a.ToDictionary(x => x.ngay + "|" + x.ma, x => new Cur { Sl = x.sl, Net = x.sl * 10 });

    [Fact]
    public void File_chi_co_Xuat_thay_thung_khong_xoa_Xuat_xa_cung_ngay()
    {
        var cur1 = Cur(("2026-12-02", "A", 5));
        var cur2 = Cur(("2026-12-02", "X1", 40), ("2026-12-02", "X2", 13));
        var plan = PlanGoc(new() { R("2026-12-02", "A", 8), R("2026-12-02", "B", 3) }, new(), cur1, cur2);
        var d = Assert.Single(plan.Days);
        Assert.Equal("khac", d.Thay.State);
        Assert.Equal("vang", d.RaDong.State);                 // Xuất xả: file không có → giữ nguyên
        Assert.Empty(d.RaDong.AddOps); Assert.Empty(d.RaDong.ReplaceOps); Assert.Empty(d.RaDong.MissOps);
        Assert.All(d.Thay.ReplaceOps, o => Assert.Equal(1, o.Slot));
        Assert.Equal(2, d.Thay.ReplaceOps.Count);             // A +3 và B +3 (thêm)
    }

    [Fact]
    public void Ma_thua_chi_vao_MissOps_va_ngay_chua_co_loai_nay_la_moi()
    {
        var cur1 = Cur(("2026-12-02", "A", 5), ("2026-12-02", "Z", 9));
        var plan = PlanGoc(new() { R("2026-12-02", "A", 5) }, new() { R("2026-12-02", "X", 7) }, cur1, new());
        var d = plan.Days[0];
        Assert.Equal("khac", d.Thay.State); Assert.Empty(d.Thay.ReplaceOps); Assert.Equal(1, d.Thay.NMiss);
        Assert.Equal(0, d.Thay.MissOps[0].Target);            // chỉ xóa khi người dùng cho phép
        Assert.Equal("moi", d.RaDong.State); Assert.Single(d.RaDong.AddOps);
        Assert.Equal(1, plan.NMoi); Assert.Equal(1, plan.NKhac);
    }

    [Fact]
    public void Giam_so_luong_chi_tru_trong_dung_loai()
    {
        var cur1 = Cur(("2026-12-03", "A", 10)); var cur2 = Cur(("2026-12-03", "A", 10));
        var plan = PlanGoc(new() { R("2026-12-03", "A", 4) }, new(), cur1, cur2);
        var op = Assert.Single(plan.Days[0].Thay.ReplaceOps);
        Assert.Equal("setsl", op.Type); Assert.Equal(1, op.Slot); Assert.Equal(4, op.Target);
        Assert.Equal("vang", plan.Days[0].RaDong.State);
    }
}
