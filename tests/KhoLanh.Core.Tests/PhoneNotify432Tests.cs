using KhoLanh.Core.LichXuat;
using KhoLanh.Core.PhoneSync;
using KhoLanh.Core.TroLy;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.432 (ĐT 3.3): thông báo điện thoại chỉ PC biết — thư «Thông tin xe» và Trợ lý lỗi đỏ.</summary>
public class PhoneNotify432Tests
{
    private static readonly DateTime Now = new(2026, 12, 15, 10, 0, 0);

    [Fact]
    public void Thu_xe_va_Tro_ly_loi_do_thanh_thong_bao()
    {
        var mail = new[]
        {
            new LichXuatEmail.Row { Id = "m1", HanhDong = "xe", Lsx = "LSX2412-07", NhanLuc = Now.AddHours(-1), GhiChu = "Xe 51C-482.19" },
            new LichXuatEmail.Row { Id = "m2", HanhDong = "xe", Lsx = "", GoiY = "LSX2412-11", NhanLuc = Now.AddHours(-2) },
            new LichXuatEmail.Row { Id = "m3", HanhDong = "xe", Lsx = "LSX1", NhanLuc = Now.AddDays(-5) },              // quá 3 ngày
            new LichXuatEmail.Row { Id = "m4", HanhDong = "doi", Lsx = "LSX2", NhanLuc = Now },                         // không phải thư xe
            new LichXuatEmail.Row { Id = "m5", HanhDong = "xe", Lsx = "LSX3", NhanLuc = Now, TrangThai = "Đã duyệt" },
        };
        var troly = new Dictionary<string, TroLyQueue.Item>
        {
            ["a"] = new() { Sev = "do", St = "moi", Title = "Tồn âm ở Tồn vị trí", Mod = "Tồn vị trí", FirstAt = Now.AddHours(-3), LastSeenAt = Now },
            ["b"] = new() { Sev = "vang", St = "moi", Title = "Cảnh báo vàng", FirstAt = Now, LastSeenAt = Now },                 // không đỏ
            ["c"] = new() { Sev = "do", St = "boQua", Title = "Đã bỏ qua", FirstAt = Now, LastSeenAt = Now },                    // bỏ qua
            ["d"] = new() { Sev = "do", St = "moi", Title = "Cũ", FirstAt = Now.AddDays(-9), LastSeenAt = Now.AddDays(-5) },     // không còn thấy
        };
        var o = PhoneNotify.Build(mail, troly, Now);
        Assert.Equal(new[] { "xe|m2", "xe|m1", "xe|m5", "troly|a|2026121507" }, o.Select(x => x["khoa"]!.GetValue<string>()));
        Assert.Equal("Thư «Thông tin xe»: LSX2412-07", o[1]["tieuDe"]!.GetValue<string>());
        Assert.StartsWith("Chờ duyệt", o[1]["noiDung"]!.GetValue<string>());
        Assert.Contains("chưa rõ LSX (gợi ý LSX2412-11)", o[0]["tieuDe"]!.GetValue<string>());
        Assert.StartsWith("Chờ duyệt gán lịch", o[0]["noiDung"]!.GetValue<string>());
        Assert.StartsWith("Đã duyệt", o[2]["noiDung"]!.GetValue<string>());
        Assert.Equal("Trợ lý: Tồn âm ở Tồn vị trí", o[3]["tieuDe"]!.GetValue<string>());

        // chỉ gửi khóa chưa gửi; nhớ khóa
        var (send, rem) = PhoneNotify.Pending(o, "xe|m2\nxe|m1");
        Assert.Equal(2, send.Count);
        var (again, _) = PhoneNotify.Pending(o, rem);
        Assert.Empty(again);

        // tái phát → khóa mới (báo lại)
        troly["a"].St = "taiPhat"; troly["a"].History.Add(new TroLyQueue.Hist { St = "taiPhat", At = Now });
        Assert.Contains(PhoneNotify.Build(mail, troly, Now), x => x["khoa"]!.GetValue<string>() == "troly|a|2026121510" && x["tieuDe"]!.GetValue<string>().StartsWith("Trợ lý (tái phát)"));
    }
}
