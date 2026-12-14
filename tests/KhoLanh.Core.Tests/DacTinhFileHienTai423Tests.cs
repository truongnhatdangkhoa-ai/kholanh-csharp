using KhoLanh.Core.TonKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.423: tab Đặc Tính (An An) chỉ lấy đặc tính trong file hiện tại, không lấy từ Thành phẩm chính / Thành phẩm tạm.</summary>
public class DacTinhFileHienTai423Tests
{
    private static AnAnData Data()
    {
        var d = new AnAnData
        {
            Headers = new() { "Mã hàng", "Tên hàng", "Tình trạng", "Khách hàng", "Mạ băng", "Đặc tính", "Hợp đồng", "Tồn cuối" },
            Rows = new()
            {
                new[] { "1RHL000000000000000AA", "Tôm HLSO", "Tạm", "", "", "EU", "HD1", "10" },          // Tôm HLSO → lấy
                new[] { "1RHL000000000000000BB", "Tôm HLSO", "Tạm", "", "", "EU", "HD1", "5" },
                new[] { "1RHO000000000000000CC", "Tôm NL", "T", "", "", "NHAT", "HD2", "3" },             // Tôm NL → lấy
                new[] { "1XYZ000000000000000DD", "Thành phẩm", "Thành phẩm", "", "", "KD-TPC", "HD3", "7" },  // Thành phẩm chính → bỏ
                new[] { "1XYZ000000000000000EE", "Khác", "Khác", "", "", "KD-TAM", "HD4", "2" },          // Thành phẩm tạm → bỏ
            },
        };
        d.Invalidate();
        return d;
    }

    [Fact]
    public void Chi_lay_tom_khong_lay_thanh_pham_chinh_va_tam()
    {
        var d = Data();
        Assert.NotEmpty(d.BaseRows("tpc")); Assert.NotEmpty(d.BaseRows("tptam"));
        var rows = d.DacTinhBreakdown(out var changed);
        Assert.True(changed);
        Assert.Equal(new[] { "EU", "NHAT" }, rows.Select(r => r.Label).ToArray());
        Assert.Equal(2, rows[0].Count);
        Assert.All(rows, r => Assert.True(r.Present));
    }

    [Fact]
    public void Dac_tinh_cu_khong_con_trong_file_bi_an_nhung_van_giu_nhom()
    {
        var d = Data();
        d.AssignGroup(new[] { "CU-DA-GOP" }, AnAnData.HlsoColumns[0]);   // đặc tính cũ đã gộp, file hiện tại không có
        d.AssignGroup(new[] { "EU" }, AnAnData.HlsoColumns[1]);
        var rows = d.DacTinhBreakdown(out _);
        Assert.DoesNotContain(rows, r => r.Label == "CU-DA-GOP");
        Assert.False(d.DtInFile(AnAnData.LabelKey("CU-DA-GOP")));
        Assert.True(d.DtInFile(AnAnData.LabelKey("EU")));
        Assert.Equal(AnAnData.HlsoColumns[0], d.GroupOf("CU-DA-GOP"));   // dữ liệu gộp không mất
        Assert.Contains(AnAnData.LabelKey("CU-DA-GOP"), d.DtKeys);
    }
}
