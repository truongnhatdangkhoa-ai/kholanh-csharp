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

    private static string Loi(string nguon, DateTime luc, params string[] d) =>
        $"<Event xmlns='http://schemas.microsoft.com/win/2004/08/events/event'><System><Provider Name='{nguon}'/><EventID>1000</EventID><TimeCreated SystemTime='{luc.ToUniversalTime():yyyy-MM-ddTHH:mm:ss.fffffffZ}'/></System><EventData>{string.Concat(d.Select(x => $"<Data>{x}</Data>"))}</EventData></Event>";

    /// <summary>1.493: hỏi Nhật ký sự kiện Windows cho từng lần tắt bất thường, mỗi lần chỉ ghi một dòng.</summary>
    [Fact]
    public void Doi_chieu_nhat_ky_Windows_493()
    {
        PhienLog.Mo(_d, "1.0.0");
        var t = DateTime.Now;
        PhienLog.Mo(_d, "1.0.1", "", _ => false);
        var xml = Loi("Application Error", t, "KhoLanh.exe", "1.0.0.0", "x", "libSkiaSharp.dll", "3.0", "y", "c0000005", "0x12")
            + Loi("Application Error", t, "Khac.exe", "1", "x", "khac.dll", "3.0", "y", "c0000005", "0x12")
            + Loi("Application Error", t.AddDays(-1), "KhoLanh.exe", "1.0.0.0", "x", "cu.dll", "3.0", "y", "c0000005", "0x12");
        Assert.Equal(1, PhienLog.DocWindows(_d, _ => xml));
        Assert.Contains("VĂNG trong libSkiaSharp.dll 3.0, mã c0000005", Log);
        Assert.DoesNotContain("khac.dll", Log); Assert.DoesNotContain("cu.dll", Log);
        Assert.Equal(0, PhienLog.DocWindows(_d, _ => throw new Exception("đã xem rồi, không hỏi lại")));
        PhienLog.Dong("x");
    }

    [Fact]
    public void Windows_khong_ghi_loi_hoac_khong_doc_duoc_493()
    {
        PhienLog.Mo(_d, "1.0.0"); PhienLog.Mo(_d, "1.0.1", "", _ => false);
        Assert.Equal(-1, PhienLog.DocWindows(_d, _ => throw new Exception("không đọc được")));   // không kết luận bừa, lần sau thử lại
        Assert.DoesNotContain("WINDOWS", Log);
        Assert.Equal(1, PhienLog.DocWindows(_d, _ => ""));
        Assert.Contains("bị tắt từ bên ngoài", Log);
        PhienLog.TatBoi(_d, "app đang bận, người dùng chọn đóng để mở lại");
        Assert.Contains("người dùng chọn đóng", PhienLog.Mo(_d, "1.0.1", "", _ => false));
    }
}
