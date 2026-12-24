using KhoLanh.Core.TroLy;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.487: logs/phien.log phân biệt đóng bình thường / treo rồi bị đóng / văng vì lỗi.</summary>
public class PhienLog487Tests : IDisposable
{
    private readonly string _d = Path.Combine(Path.GetTempPath(), "klcs-487-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { PhienLog.Dong("dọn"); try { Directory.Delete(_d, true); } catch { } }
    private string Log => File.ReadAllText(Path.Combine(_d, "logs", PhienLog.FileName));

    [Fact]
    public void Biet_lan_truoc_dong_the_nao()
    {
        Assert.Null(PhienLog.Mo(_d, "1.0.0"));
        PhienLog.Dong("bình thường"); PhienLog.Dong("lần hai không ghi");
        Assert.Null(PhienLog.Mo(_d, "1.0.0"));
        Assert.DoesNotContain("lần hai", Log);

        PhienLog.Nhip(23, "Đồng bộ LAN");          // đang đứng 23 giây thì bị đóng (không gọi Dong)
        var t = PhienLog.Mo(_d, "1.0.1", "", _ => false);
        Assert.Contains("ĐỨNG 23 giây", t); Assert.Contains("Đồng bộ LAN", t);

        PhienLog.LoiVang(new InvalidOperationException("hỏng"));
        Assert.Contains("văng vì lỗi phần mềm: InvalidOperationException: hỏng", PhienLog.Mo(_d, "1.0.1", "", _ => false));

        PhienLog.Nhip(0, "");
        Assert.Contains("đang bình thường", PhienLog.Mo(_d, "1.0.1", "", _ => false));
        Assert.Null(PhienLog.Mo(_d, "1.0.1", "", _ => true));   // app kia còn chạy: không phải tắt bất thường
        Assert.Equal(3, Log.Split("TẮT BẤT THƯỜNG").Length - 1);
    }
}
