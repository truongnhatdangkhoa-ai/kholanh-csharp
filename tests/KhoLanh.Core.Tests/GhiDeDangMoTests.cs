using KhoLanh.Core;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.415: file đang mở ở Excel → nhận ra để báo «đóng file rồi thử lại» (loi.log Phiếu in vị trí).</summary>
public class GhiDeDangMoTests
{
    [Fact]
    public void NhanRaLoiChiaSeVaKhoa()
    {
        Assert.True(GhiDe.FileDangMo(new IOException("x") { HResult = unchecked((int)0x80070020) }));
        Assert.True(GhiDe.FileDangMo(new IOException("x") { HResult = unchecked((int)0x80070021) }));
        Assert.True(GhiDe.FileDangMo(new IOException("The process cannot access the file 'a.xlsx' because it is being used by another process.")));
        Assert.False(GhiDe.FileDangMo(new IOException("Disk full") { HResult = unchecked((int)0x80070070) }));
        Assert.False(GhiDe.FileDangMo(new InvalidOperationException("being used by another process")));
    }

    [Fact]
    public void LoiNhanCoTenFile()
    {
        var t = GhiDe.DangMoText(@"C:\a\Phieu in vi tri.xlsx");
        Assert.Contains("Phieu in vi tri.xlsx", t);
        Assert.Contains("đóng file", t);
    }
}
