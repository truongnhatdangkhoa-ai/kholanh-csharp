using KhoLanh.Core.KiemKe;
using KhoLanh.Core.KiemTraViTri;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.457 (người dùng báo «Kiểm tra vị trí hoạt động sai toàn bộ»): cả danh sách Sai vị trí là một mã, lô ở các dãy TG1 không có dòng kiểm kê,
/// bị ghép theo mã với ô thừa ở TG2 (lô khác, hợp đồng khác). Từ nay không ghép hàng ở dãy chưa đếm, và khác hợp đồng thì không ghép.</summary>
public class KiemTraViTri457Tests
{
    private static Built Map(params (string Vt, string Ma, string Lo, double Sl, string Ten)[] stock)
    {
        var cfg = new Cfg
        {
            ["TG1"] = new List<KhuCfg> { new() { Khu = "A", D = 4, K = 4, T = 7 }, new() { Khu = "B", D = 4, K = 4, T = 7 } },
            ["TG2"] = new List<KhuCfg> { new() { Khu = "F", D = 10, K = 4, T = 7 } },
        };
        return Build(stock.Select(s => new StockRow { Vt = s.Vt, Ma = s.Ma, Lo = s.Lo, Sl = s.Sl, Ten = s.Ten, Tl = 10 }), cfg, _ => null, (_, _) => "");
    }
    private static List<KiemKeCore.Line> Count(params string[][] rows)
    {
        var page = new KiemKeCore.Page
        {
            Id = "p1", Name = "Kiểm kê 15-12-2026", Columns = new() { "Vị trí", "Mã hàng", "Hợp đồng", "Lô", "Trọng lượng", "Số lượng" },
            Rows = rows.Select(r => r.Concat(Enumerable.Repeat("", 6 - r.Length)).ToArray()).ToList(),
        };
        return KiemKeCore.ExtractRows(new[] { page }).Rows;
    }
    private static KiemTraViTriCore.Result Run(Built b, List<KiemKeCore.Line> l) => KiemTraViTriCore.Run(b, l, _ => null, null);

    private const string Ma = "VRHL001";
    private const string TenA = "Cá - 23.MKS - F37AQ086(TP034)";
    private const string TenB = "Cá - 23.MKS - BRCMP006(TP029)";

    [Fact]
    public void Hang_o_day_chua_dem_khong_ghep_voi_o_thua_kho_khac()
    {
        // phần mềm: lô A ở TG1.B.02 (dãy không có dòng kiểm kê nào); TG2.F.09 phần mềm 60, đếm 120 (không ghi lô)
        var b = Map(("TG1.B.02.4.1", Ma, "5RO-010031", 60, TenA), ("TG1.B.02.4.2", Ma, "5RO-010031", 60, TenA), ("TG2.F.09.7.2", Ma, "5RO-009997", 60, TenB));
        var r = Run(b, Count(new[] { "TG2.F.09.7.2", Ma, "", "", "", "120" }));
        Assert.Empty(r.SaiViTri);
        var l = Assert.Single(r.LechSl);
        Assert.Equal(("TG2.F.09.7.2", 60.0), (l.Vt, l.Chenh));                      // 60 khớp lô ở ô, 60 dư không ghi lô
        Assert.Equal("Phần mềm còn ghi mã này ở dãy chưa đếm: TG1.B.02.4.1, TG1.B.02.4.2", l.Note);
        Assert.Equal(1, r.NDays);
    }

    [Fact]
    public void Khac_hop_dong_khong_ghep_cung_hop_dong_thi_ghep()
    {
        // cả hai dãy đã đếm; kiểm kê không ghi lô nhưng ghi Hợp đồng
        var b = Map(("TG2.F.03.1.1", Ma, "5RO-010031", 30, TenA), ("TG2.F.03.2.1", "MA2", "L2", 5, "Tôm - x - H1"));
        var khac = Run(b, Count(new[] { "TG2.F.04.1.1", Ma, "BRCMP006", "", "", "30" }, new[] { "TG2.F.03.2.1", "MA2", "", "L2", "", "5" }));
        Assert.Empty(khac.SaiViTri);
        Assert.Equal(new[] { ("TG2.F.03.1.1", -30.0), ("TG2.F.04.1.1", 30.0) }, khac.LechSl.Select(x => (x.Vt, x.Chenh)));

        var cung = Run(b, Count(new[] { "TG2.F.04.1.1", Ma, "F37AQ086 (TP034)", "", "", "30" }, new[] { "TG2.F.03.2.1", "MA2", "", "L2", "", "5" }));
        var s = Assert.Single(cung.SaiViTri);
        Assert.Equal(("TG2.F.03.1.1", "TG2.F.04.1.1", 30.0), (s.Tu, s.Den, s.Kien));
        Assert.Empty(cung.LechSl);
    }

    [Theory]
    [InlineData("F37AQ086(TP034)", "F37AQ086")]
    [InlineData(" brcmp006 (TP029) ", "BRCMP006")]
    [InlineData("(TP029)", "(TP029)")]
    [InlineData("", "")]
    public void HdKey_bo_phan_trong_ngoac(string hd, string key) => Assert.Equal(key, KiemTraViTriCore.HdKey(hd));
}
