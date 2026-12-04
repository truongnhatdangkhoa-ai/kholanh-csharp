using KhoLanh.Core.Services;
using Xunit;
using static KhoLanh.Core.Services.SyncStatus;

namespace KhoLanh.Core.Tests;

public class SyncStatus326Tests
{
    private static Input I(bool enabled = true, bool online = true, bool serving = false, bool away = false, bool syncing = false, bool frozen = false, int pend = 0, int conf = 0, DateTime? at = null, string via = "lan")
        => new(enabled, online, serving, away, syncing, frozen, pend, conf, at, via, 2);

    [Fact]
    public void Nam_trang_thai_va_may_don()
    {
        var t = new DateTime(2026, 12, 4, 14, 32, 0);
        Assert.Equal(State.MayDon, Decide(I(enabled: false)).State);
        var ok = Decide(I(at: t));
        Assert.Equal((State.DaDongBo, "Đã đồng bộ 14:32", "ok"), (ok.State, ok.Label, ok.Muc));
        Assert.Equal(State.DangDongBo, Decide(I(syncing: true)).State);
        var cho = Decide(I(pend: 3));
        Assert.Equal((State.ChoGui, "3 chờ gửi"), (cho.State, cho.Label));
        var off = Decide(I(online: false, pend: 2));
        Assert.Equal((State.NgoaiTuyen, "Ngoại tuyến · 2 chờ gửi", "bad"), (off.State, off.Label, off.Muc));
        Assert.Equal("warn", Decide(I(online: false, away: true)).Muc);           // ngoài mạng kho có chủ ý: không đỏ
        Assert.Equal((State.XungDot, "2 xung đột"), (Decide(I(conf: 2)).State, Decide(I(conf: 2)).Label));
    }

    [Fact]
    public void Uu_tien_xung_dot_ngoai_tuyen_cho_gui_dang_dong_bo_da_dong_bo()
    {
        Assert.Equal(State.XungDot, Decide(I(online: false, pend: 1, syncing: true, conf: 1)).State);
        Assert.Equal(State.NgoaiTuyen, Decide(I(online: false, pend: 1, syncing: true)).State);
        Assert.Equal(State.ChoGui, Decide(I(pend: 1, syncing: true)).State);
        Assert.Equal(State.DangDongBo, Decide(I(syncing: true)).State);
        Assert.Equal(State.DaDongBo, Decide(I(serving: true, online: false)).State);   // máy chủ không "ngoại tuyến"
        Assert.Contains("2 máy", Decide(I(serving: true)).Detail);
    }
}
