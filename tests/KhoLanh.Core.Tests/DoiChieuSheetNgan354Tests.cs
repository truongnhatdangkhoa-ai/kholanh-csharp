using KhoLanh.Core.DoiChieu;
using Xunit;
using static KhoLanh.Core.DoiChieu.DcxEngine;

namespace KhoLanh.Core.Tests;

/// <summary>Log người dùng 06/12: chọn file ở Đối chiếu bị «Index was out of range» ở HeaderList khi sheet trống / ngắn hơn dòng tiêu đề đã nhớ.</summary>
public class DoiChieuSheetNgan354Tests
{
    private static List<object?[]> Ngan() => new() { new object?[] { "a", "b" } };

    [Theory]
    [InlineData(-1)]
    [InlineData(-5)]
    [InlineData(0)]
    [InlineData(7)]
    public void Sheet_trong_hoac_ngan_khong_nem_loi_chi_so(int hdr)
    {
        foreach (var aoa in new[] { new List<object?[]>(), Ngan() })
        {
            var r = ParseSheet(aoa, new ParseOptions { HeaderRow = hdr });
            Assert.False(r.Ok);
            Assert.NotNull(r.Need);
        }
        Assert.Empty(HeaderList(new(), hdr)); _ = HeaderList(Ngan(), hdr);
        Assert.Contains("không có dữ liệu", ParseSheet(new(), new ParseOptions { HeaderRow = -1 }).Need!.Reason);
    }
}

public class LoiMangNen354Tests
{
    [Fact]
    public void Chi_loi_mang_thi_bo_qua_con_loi_khac_van_ghi()
    {
        var sock = new System.Net.Sockets.SocketException(11001);
        Assert.True(KhoLanh.Core.TroLy.TroLyService.IsNetworkOnly(new AggregateException(sock)));
        Assert.True(KhoLanh.Core.TroLy.TroLyService.IsNetworkOnly(new AggregateException(new System.Net.Http.HttpRequestException("x", sock))));
        Assert.False(KhoLanh.Core.TroLy.TroLyService.IsNetworkOnly(new AggregateException(sock, new InvalidOperationException())));
        Assert.False(KhoLanh.Core.TroLy.TroLyService.IsNetworkOnly(new NullReferenceException()));
    }
}
