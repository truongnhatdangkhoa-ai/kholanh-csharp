using KhoLanh.Core.KiemKe;
using KhoLanh.Core.PhieuKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.455: cửa sổ Chọn từ tồn (phiếu xuất nội địa) có cột Hợp đồng — lấy từ cột Hợp đồng của Tồn kho An An, nhóm vẫn gộp theo Size + Đặc tính + Quy cách.</summary>
public class ChonTuTonHopDong455Tests
{
    private static CargoCfg Cfg() => CargoCore.NormCfg(CargoCore.DefaultCfg());
    private static KiemKeCore.Stock St(string ma, double ton, string hd) => new() { Ma = ma, Key = KiemKeCore.NormKey(ma), Ton = ton, Hd = hd, Tl = 10.8 };

    [Fact]
    public void Cot_hop_dong_lay_tu_ton_kho_An_An()
    {
        var a = "VRHLBTNXXXR00" + "0040" + "IME1" + "0001";
        var c = "VRHLBTNXXXR00" + "0040" + "IME1" + "0002";
        var d = "VRHOBTNXXXR00" + "0130" + "JPA1" + "0001";
        var stock = new[] { St(a, 15, "HD-02/26"), St(a, 30, " HD-01/26 "), St(a, 5, "hd-02/26"), St(c, 7, "HD-09/26"), St(d, 12, ""), St(a, 3, "") };
        var rows = CargoStock.BySize(stock, Cfg(), null, null);
        Assert.Equal(3, rows.Count);                       // vẫn gộp theo size + đặc tính, không tách hợp đồng
        var g = rows.Single(r => r.Size == "BTP40" && r.KsStt == 1);
        Assert.Equal(53.0, g.Ton);
        Assert.Equal("HD-01/26 (30) · HD-02/26 (20) · không HĐ (3)", g.Hd);   // nhiều HĐ: kèm số kiện, nhiều trước; cùng HĐ khác hoa / thường gộp
        Assert.Equal("HD-09/26", rows.Single(r => r.KsStt == 2).Hd);           // 1 hợp đồng: chỉ số hợp đồng
        Assert.Equal("", rows.Single(r => r.Loai == "NL").Hd);                 // tồn không có hợp đồng → trống
    }

    [Fact]
    public void Chu_hop_dong()
    {
        Assert.Equal("", CargoStock.HdText(null));
        Assert.Equal("", CargoStock.HdText(new[] { ("", 4.0), ("", 2.0) }));
        Assert.Equal("A", CargoStock.HdText(new[] { ("A", 4.0) }));
        Assert.Equal("B (1.250,5) · A (4)", CargoStock.HdText(new[] { ("A", 4.0), ("B", 1250.5) }));
    }
}
