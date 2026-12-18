using KhoLanh.Core.KiemKe;
using KhoLanh.Core.PhieuKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.458: Chọn từ tồn (phiếu xuất nội địa) — mỗi hợp đồng / LSX 1 dòng, hàng thành phẩm lấy Size / Quy cách theo cột của file, có Mặt hàng + Date.</summary>
public class ChonTuTon458Tests
{
    private static CargoCfg Cfg() => CargoCore.NormCfg(CargoCore.DefaultCfg());
    private static KiemKeCore.Stock St(string ma, double ton, string hd, string nhom = "", string size = "", string pack = "", string ten = "", string nsx = "") =>
        new() { Ma = ma, Key = KiemKeCore.NormKey(ma), Ton = ton, Hd = hd, Nhom = nhom, Size = size, Pack = pack, Ten = ten, Nsx = nsx, Tl = 10.8 };
    private const string A = "VRHLBTNXXXR00" + "0040" + "IME1" + "0001";

    [Fact]
    public void Moi_hop_dong_mot_dong_loc_dung_LSX()
    {
        var stock = new[] { St(A, 15, "26.11.098-21/10"), St(A, 30, "26.11.097-06/10"), St(A, 5, "26.11.098-21/10"), St(A, 3, "") };
        var rows = CargoStock.BySize(stock, Cfg(), null, null, new DateTime(2026, 12, 18));
        Assert.Equal(new[] { "", "26.11.097-06/10", "26.11.098-21/10" }, rows.Select(r => r.Hd));
        Assert.Equal(new[] { 3.0, 30, 20 }, rows.Select(r => r.Ton));
        Assert.All(rows, r => Assert.Equal(("BTP40", "0040-6"), (r.Size, r.Sn)));
        Assert.Equal("06/10/2026", rows[1].Date);
        // lọc «26.11.097» chỉ ra đúng LSX đó
        Assert.Single(rows, r => KhoLanh.Core.Grid.GridFilter.MatchText(r.Hd, "26.11.097"));
    }

    [Fact]
    public void Da_co_trong_cont_theo_hop_dong()
    {
        var stock = new[] { St(A, 30, "26.11.097-06/10"), St(A, 20, "26.11.098-21/10") };
        var cfg = Cfg();
        var rows = CargoStock.BySize(stock, cfg, null, null);
        var (ln, ok) = CargoStock.LineFor(rows.Single(r => r.Hd == "26.11.098-21/10"), ksBlock: true);
        Assert.True(ok); Assert.Equal("26.11.098-21/10", ln.Hd);
        ln.Dai["1"] = "12";
        var loose = new CargoLine { Loai = "BTP", Sn = "0040-6", KsTay = "1", Dai = new() { ["1"] = "35" } };   // dòng gõ tay: không rõ hợp đồng
        var rec = new CargoRec { Blocks = new() { new CargoBlock { Loai = "ks", Lines = new() { ln, loose } } } };
        rows = CargoStock.BySize(stock, cfg, rec, null);
        Assert.Equal((30.0, 0.0), (rows[0].Have, rows[0].Left));       // 35 kiện không rõ HĐ: rải 30 vào HĐ đầu …
        Assert.Equal((17.0, 3.0), (rows[1].Have, rows[1].Left));       // … 5 vào HĐ sau, cộng 12 kiện đúng HĐ
    }

    [Fact]
    public void Thanh_pham_lay_size_quy_cach_theo_file_co_mat_hang_date()
    {
        var tp = "VRHLBTNSXNR00" + "0914" + "IME1" + "MKS1";
        var stock = new[]
        {
            St(tp, 72, "26.11.097-06/10", "tpc", "16/20", "10 x 1 kg", "Tôm PD đông lạnh"),
            St(tp, 30, "26.11.097-07/10", "tpc", "16/20", "10 x 1 kg", "Tôm PD đông lạnh"),
            St(tp, 8, "LSX-KHONG-DATE", "tpc", "16/20", "10 x 1 kg", "Tôm PD đông lạnh", "05/12/2026"),
        };
        var rows = CargoStock.BySize(stock, Cfg(), null, null, new DateTime(2026, 12, 18));
        Assert.Equal(3, rows.Count);
        Assert.All(rows, r => Assert.Equal(("16/20", "10 x 1 kg", "Tôm PD đông lạnh", ""), (r.Size, r.Pack, r.Ten, r.Sn)));
        Assert.Equal(new[] { "06/10/2026", "07/10/2026", "05/12/2026" }, rows.Select(r => r.Date));
        var (ln, _) = CargoStock.LineFor(rows[0], ksBlock: true);   // thêm vào mục kháng sinh: vẫn mang Size + Quy cách
        Assert.Equal(("16/20", "10 x 1 kg", "26.11.097-06/10"), (ln.Size, ln.Pack, ln.Hd));
    }
}
