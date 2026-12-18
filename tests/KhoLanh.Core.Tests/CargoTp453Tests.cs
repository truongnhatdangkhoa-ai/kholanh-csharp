using ClosedXML.Excel;
using KhoLanh.Core.PhieuKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.453 — Cargo xuất nội địa thành phẩm: lấy từ tồn theo LSX, chia theo date, sửa Tổng xuất khi thiếu hàng, ô gõ tay, Excel 2 sheet.</summary>
public class CargoTp453Tests
{
    private static readonly string[] H = { "Mã hàng", "Tên hàng", "Size", "Hợp đồng", "Khách hàng", "Tồn cuối", "Trọng lượng", "NSX", "ĐVT" };
    private static readonly DateTime Ref = new(2026, 12, 18);

    private static List<CargoTp.Stock> Stock()
    {
        var rows = new List<string[]>
        {
            new[] { "TPC-VRHLPD0031400IQF1", "Tôm PD hấp", "31/40", "26.12.045-02/12", "KH A", "40", "10", "", "Kiện" },
            new[] { "TPC-VRHLPD0031400IQF1", "Tôm PD hấp", "31/40", "26.12.045-05/12", "KH A", "60", "10", "", "Kiện" },
            new[] { "TPC-VRHLPD0031400IQF1", "Tôm PD hấp", "31/40", "26.12.045-09/12", "KH A", "35", "10", "", "Kiện" },
            new[] { "TPC-VRHLPD0041500IQF1", "Tôm PD hấp", "41/50", "26.12.045-02/12", "KH A", "25", "10", "", "Kiện" },
            new[] { "TPC-VRHLPD0041500IQF1", "Tôm PD hấp", "41/50", "26.12.045", "KH A", "15", "10", "07/12/2026", "Kiện" },
            new[] { "TPC-VRHLPD0041500IQF1", "Tôm PD hấp", "41/50", "26.12.045", "KH A", "5", "10", "", "Kiện" },
            new[] { "TPC-VRHLPD0051600IQF1", "Tôm PD hấp", "51/60", "26.12.099-03/12", "KH B", "70", "10", "", "Kiện" },
            new[] { "VRHLTAM0031400IQF1", "Tôm tạm", "31/40", "26.12.045-01/12", "KH A", "12", "5", "", "Kiện" },
            new[] { "VRHLBTN0040000IME1", "HLSO", "BTP40", "", "", "300", "10.8", "", "Kiện" },
        };
        var grp = new[] { "tpc", "tpc", "tpc", "tpc", "tpc", "tpc", "tpc", "tptam", "hlso" };
        return CargoTp.ReadStock(H, rows, grp);
    }

    private static CargoBlock Tp(params string[] src) => new() { Loai = CargoTp.LoaiTp, TpSrc = src.ToList() };

    [Fact]
    public void DocTon_ChiThanhPham_BoTPC()
    {
        var s = Stock();
        Assert.Equal(8, s.Count);
        Assert.Equal("VRHLPD0031400IQF1", s[0].Ma);
        Assert.Equal(10, s[0].Tl);
        Assert.Equal("tptam", s[7].Nhom);
    }

    [Fact]
    public void Date_TuHopDong_RoiNsx_NamTruoc()
    {
        Assert.Equal("2026-12-05", CargoTp.DateOf("26.12.045-05/12", "", Ref));
        Assert.Equal("2026-12-07", CargoTp.DateOf("26.12.045", "07/12/2026", Ref));
        Assert.Equal("2025-12-28", CargoTp.DateOf("26.12.045-28/12", "", new DateTime(2026, 1, 3)));
        Assert.Equal("2025-03-10", CargoTp.DateOf("26.03.001-10/03", "", new DateTime(2026, 1, 3)));
        Assert.Equal("", CargoTp.DateOf("26.12.045", "", Ref));
        Assert.Equal("2026-12-07", CargoTp.ParseDate("46363"));
    }

    [Fact]
    public void LayTheoLsx_ChiaTheoDate_TongMacDinhBangTon()
    {
        var b = Tp("26.12.045");
        var r = CargoTp.Pull(b, Stock(), Ref);
        Assert.Equal(2, r.Items);   // 51/60 thuộc LSX khác, TP tạm thuộc mục khác
        Assert.Equal(1, r.Undated);
        var it = CargoTp.Items(b);
        Assert.Equal(135, it.Single(i => i.Size == "31/40").Want);
        Assert.Equal(45, it.Single(i => i.Size == "41/50").Kien);
        Assert.Equal(new[] { "2026-12-02", "2026-12-05", "2026-12-09" }, b.TpLines.Where(l => l.Size == "31/40").Select(l => l.Date));
        Assert.Equal(180, CargoTp.Kien(b));
    }

    [Fact]
    public void SuaTong_BotDateMoiNhatTruoc_HoacCuNhat()
    {
        var b = Tp("26.12.045"); CargoTp.Pull(b, Stock(), Ref);
        var k = b.TpLines.First(l => l.Size == "31/40").Key;
        CargoTp.SetWant(b, k, 120);
        Assert.Equal(new double[] { 40, 60, 20 }, b.TpLines.Where(l => l.Key == k).Select(l => l.Kien));
        b.TpBotCu = true; CargoTp.Alloc(b);
        Assert.Equal(new double[] { 25, 60, 35 }, b.TpLines.Where(l => l.Key == k).Select(l => l.Kien));
        CargoTp.SetWant(b, k, 150);   // gõ lớn hơn tồn → thiếu
        var it = CargoTp.Items(b).Single(i => i.Key == k);
        Assert.Equal(135, it.Kien); Assert.Equal(15, it.Thieu);
    }

    [Fact]
    public void ChuaRoDate_LaySauCung()
    {
        var b = Tp("26.12.045"); CargoTp.Pull(b, Stock(), Ref);
        var k = b.TpLines.First(l => l.Size == "41/50").Key;
        CargoTp.SetWant(b, k, 30);
        var g = b.TpLines.Where(l => l.Key == k).ToList();
        Assert.Equal("", g[^1].Date);
        Assert.Equal(0, g[^1].Kien);
        Assert.Equal(30, g.Sum(l => l.Kien));
    }

    [Fact]
    public void OGoTay_GiuKhiChiaLai_VaKhiLayLaiTheoTon()
    {
        var b = Tp("26.12.045"); CargoTp.Pull(b, Stock(), Ref);
        var g = b.TpLines.Where(l => l.Size == "31/40").ToList();
        CargoTp.SetWant(b, g[0].Key, 100);
        CargoTp.SetCell(b, g[2], 30);   // date 09/12 gõ tay 30 → còn 70 chia từ date cũ
        Assert.Equal(new double[] { 40, 30, 30 }, g.Select(l => l.Kien));
        Assert.True(g[2].Tay);
        CargoTp.Pull(b, Stock(), Ref);
        var g2 = b.TpLines.Where(l => l.Size == "31/40").ToList();
        Assert.Equal(100, b.TpWant[g2[0].Key]);
        Assert.Equal(30, g2[2].Kien); Assert.True(g2[2].Tay);
        CargoTp.SetCell(b, g2[2], null);
        Assert.Equal(new double[] { 40, 60, 0 }, g2.Select(l => l.Kien));
        CargoTp.SetWant(b, g2[0].Key, 10);   // tổng nhỏ hơn ô tay → bỏ tay, chia lại
        Assert.Equal(10, g2.Sum(l => l.Kien));
    }

    [Fact]
    public void DateGoTay_ChoDongChuaRo_GiuKhiLayLai()
    {
        var b = Tp("26.12.045"); CargoTp.Pull(b, Stock(), Ref);
        var u = b.TpLines.Single(l => l.Iso.Length == 0);
        u.IsoTay = "2026-12-10";
        CargoTp.Pull(b, Stock(), Ref);
        Assert.Equal("2026-12-10", b.TpLines.Single(l => l.Iso.Length == 0).Date);
    }

    [Fact]
    public void ChonMaTay_VaMucTpTam()
    {
        var s = Stock();
        var b = new CargoBlock { Loai = CargoTp.LoaiTp, TpMa = new() { s.First(x => x.Size == "51/60").Key } };
        CargoTp.Pull(b, s, Ref);
        Assert.Equal(70, CargoTp.Kien(b));
        var t = new CargoBlock { Loai = CargoTp.LoaiTpTam, TpSrc = new() { "LSX 26.12.045" } };
        CargoTp.Pull(t, s, Ref);
        Assert.Equal(12, CargoTp.Kien(t));
        Assert.Equal("2026-12-01", t.TpLines[0].Date);
    }

    [Fact]
    public void ContHonHop_PhieuHaiPhan_Excel2Sheet()
    {
        var s = Stock();
        var c = new CargoRec { Ngay = "2026-12-18", SoPhieu = "01.12 XND 01", Kho = "An An", Blocks = new() { Tp("26.12.045"), new CargoBlock { Loai = CargoTp.LoaiTpTam, TpSrc = new() { "26.12.045" } } } };
        foreach (var b in c.Blocks) CargoTp.Pull(b, s, Ref);
        var khac = new CargoBlock { Loai = "khac", Ten = "TÔM VỤN", Lines = new() { new CargoLine { Size = "Vụn", Pack = "10.0 kg x 1", Dai = new() { ["1"] = "8" } } } };
        c.Blocks.Add(khac);
        var d = CargoTp.Build(CargoCore.NormCfg(CargoCore.DefaultCfg()), c, null);
        Assert.Empty(d.Problems);
        Assert.Equal(180 + 12 + 8, d.Kien);
        Assert.Equal(1800 + 60 + 80, d.Kg);
        Assert.Contains(d.Warnings, w => w.Contains("chưa rõ date"));
        Assert.Equal(new[] { "I", "II" }, d.Phieu.Select(p => p.Phan).Distinct());
        Assert.Contains(d.Phieu, p => p.Ten.Contains("(TP tạm)"));
        Assert.Equal(200, CargoTp.RecKien(c));
        var prof = CargoCore.Profiles.Single(p => p.Tp);
        var bytes = CargoTpXlsx.Build(c, d, prof);
        using var wb = new XLWorkbook(new MemoryStream(bytes));
        Assert.Equal(new[] { "Cargo", "Phiếu xuất kho" }, wb.Worksheets.Select(w => w.Name));
        var ws = wb.Worksheet("Cargo");
        Assert.Contains(ws.CellsUsed(), x => x.GetString() == "DATE 01/12/2026");
        Assert.Contains(ws.CellsUsed(), x => x.GetString() == "TOTAL");
        Assert.Contains(wb.Worksheet("Phiếu xuất kho").CellsUsed(), x => x.GetString() == "BÁN THÀNH PHẨM");
    }

    [Fact]
    public void LuuJson_GiuDuLieuThanhPham()
    {
        var b = Tp("26.12.045"); CargoTp.Pull(b, Stock(), Ref); b.TpBotCu = true;
        var c = new CargoRec { Blocks = new() { b } };
        var back = CargoCore.FromJson(CargoCore.ToJson(c))!;
        var bb = back.Blocks[0];
        Assert.Equal(b.TpLines.Count, bb.TpLines.Count);
        Assert.True(bb.TpBotCu);
        Assert.Equal(b.TpWant.Count, bb.TpWant.Count);
        Assert.Equal(CargoTp.Kien(b), CargoTp.Kien(bb));
    }

    [Fact]
    public void SoPhieu_XND()
    {
        var prof = CargoCore.Profiles.Single(p => p.Tp);
        Assert.Equal("01.12 XND 01", CargoCore.NextSo(Array.Empty<CargoRec>(), "2026-12-18", "", prof.Code));
    }
}
