using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.TimNhanh;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>
/// 1.442: Trọng lượng tự điền ở Nhập kiểm kê cho mã chưa có tồn = kg/gói (đoạn 9) × số gói/thùng (đoạn 10) — trước đây chỉ lấy kg/gói (1.8)
/// nên Net thấp 5–7 lần; số Trọng lượng sửa tay được giữ khi đổi mã; ô còn số sai bản cũ được sửa khi mở trang.
/// </summary>
public class TrongLuongTuDien442Tests
{
    private static readonly Dictionary<int, Dictionary<string, string>> Seg = new()
    {
        [8] = new() { ["0010"] = "10", ["6LXX"] = "6LXX", ["0100"] = "100" },
        [9] = new() { ["IM"] = "1.8 kg/gói", ["JP"] = "8.0 kg/gói", ["KT"] = "10 kg/thùng", ["G1"] = "24 oz/gói", ["CM"] = "1,8 kg/gói" },
        [10] = new() { ["E1"] = "6 gói/thùng", ["F1"] = "7 gói/thùng", ["D1"] = "5 gói /thùng", ["A1"] = "1 gói/thùng", ["T2"] = "12túi/ctn", ["X1"] = "đóng rời" },
    };

    [Theory]
    [InlineData("VRHLBTNXXXR006LXXIME1", "10.8")]
    [InlineData("VRHLBTNXXXR006LXXIMF1", "12.6")]
    [InlineData("VRHLBTNXXXR006LXXIMD1", "9")]
    [InlineData("VRHOITNXXXR000100JPA1", "8")]
    [InlineData("VRHLBTNXXXR006LXXIMT2", "21.6")]   // 12túi/ctn
    [InlineData("VRHLBTNXXXR006LXXCMF1", "12.6")]  // 1,8 kg (dấu phẩy thập phân)
    [InlineData("VRHLBTNXXXR006LXXKTX1", "10")]    // đoạn 9 đã là kg/thùng
    [InlineData("VRHLBTNXXXR006LXXIMX1", "")]      // không đọc được số gói/thùng → để trống, không điền 1.8
    [InlineData("VRHLBTNXXXR006LXXG1E1", "")]      // không phải kg
    public void Ma_chua_co_ton_doan_9_nhan_doan_10(string ma, string tl)
    {
        var all = MaGoiY.Build(Array.Empty<GsRow>(), new[] { (ma, "Tôm") }, Seg);
        Assert.Equal(tl, MaGoiY.Lookup(all)[ma].Tl);
    }

    [Fact]
    public void Ma_co_ton_van_lay_trong_luong_ton_an_an()
    {
        var stock = new[] { new GsRow { Src = "M01", Ma = "VRHLBTNXXXR000010IMF1", Ton = 8, Kg = 100.8 } };
        var all = MaGoiY.Build(stock, Array.Empty<(string, string)>(), Seg);
        Assert.Equal("12.6", MaGoiY.Lookup(all)["VRHLBTNXXXR000010IMF1"].Tl);
        // có tồn nhưng không có Trọng lượng → đoán theo mã (đã nhân số gói)
        var all2 = MaGoiY.Build(new[] { new GsRow { Src = "M01", Ma = "VRHLBTNXXXR006LXXIME1", Ton = 3 } }, Array.Empty<(string, string)>(), Seg);
        Assert.Equal("10.8", MaGoiY.Lookup(all2)["VRHLBTNXXXR006LXXIME1"].Tl);
        Assert.Equal("1.8", MaGoiY.Lookup(all2)["VRHLBTNXXXR006LXXIME1"].TlCu);
    }

    private static List<GridColumn> KiemKe() => EntryService.BuiltIn.First(t => t.Id == "kiem-ke").Columns.Select(c => c.Clone()).ToList();

    private static readonly Dictionary<string, EntryRules.Info> Cat = new()
    {
        ["MA1"] = new("Tôm 1", "10", "10.8", "1.8"), ["MA2"] = new("Tôm 2", "10", "12.6", "1.8"), ["MA3"] = new("Tôm 3", "100", "8"),
    };
    private static EntryRules.Info? Look(string m) => Cat.GetValueOrDefault(m.Trim().ToUpperInvariant());

    private static (GridModel M, int Ma, int Tl, int Sl, int Net) Model()
    {
        var cols = KiemKe();
        var m = new GridModel();
        m.Load(cols, Array.Empty<string[]>());
        foreach (var c in m.Columns) c.ReadOnly = c.Formula.Length > 0;
        m.Derive = ch => EntryRules.Derive(m.Columns, m.Get, ch, Look, new DateTime(2026, 12, 17));
        int I(string h) => cols.FindIndex(c => c.Header == h);
        return (m, I("Mã hàng"), I("Trọng lượng"), I("Số lượng"), I("Tổng Net(kg)"));
    }

    [Fact]
    public void Doi_ma_giu_trong_luong_sua_tay_thay_trong_luong_tu_dien()
    {
        var (m, ma, tl, sl, net) = Model();
        m.Set(0, ma, "MA1"); m.Set(0, sl, "5");
        Assert.Equal(("10.8", "54"), (m.Get(0, tl), m.Get(0, net)));
        m.Set(0, ma, "MA2");                                   // giá trị tự điền → đổi theo mã mới
        Assert.Equal(("12.6", "63"), (m.Get(0, tl), m.Get(0, net)));
        m.Set(0, tl, "11");                                    // sửa tay
        Assert.Equal("55", m.Get(0, net));
        m.Set(0, ma, "MA3");                                   // đổi mã → GIỮ số sửa tay
        Assert.Equal(("11", "55"), (m.Get(0, tl), m.Get(0, net)));
        m.Set(1, ma, "MA3"); m.Set(1, tl, ""); m.Set(1, ma, "MA1");   // ô trống → tự điền
        Assert.Equal("10.8", m.Get(1, tl));
        m.Set(2, ma, "MA2"); m.Set(2, tl, "1.80"); m.Set(2, ma, "ma2 ");  // số sai bản cũ (kg 1 gói) → coi là tự điền, được thay
        Assert.Equal("12.6", m.Get(2, tl));
    }

    [Fact]
    public void Mo_trang_sua_o_con_so_sai_ban_cu()
    {
        var (m, ma, tl, sl, net) = Model();
        m.Derive = null;
        m.SetCells(new[] { (0, ma, "MA1"), (0, tl, "1.8"), (0, sl, "10"), (0, net, "18"),
                           (1, ma, "MA2"), (1, tl, "1.80"),
                           (2, ma, "MA1"), (2, tl, "11"), (2, sl, "2"), (2, net, "22"),
                           (3, ma, "MA3"), (3, tl, "1.8") }, force: true);
        var cols = m.Columns.ToList();
        var cells = EntryRules.SuaTlCu(cols, m.Get, m.RowCount, Look);
        m.SetCells(cells, force: true);
        Assert.Equal(("10.8", "108"), (m.Get(0, tl), m.Get(0, net)));
        Assert.Equal("12.6", m.Get(1, tl));
        Assert.Equal(("11", "22"), (m.Get(2, tl), m.Get(2, net)));   // sửa tay giữ
        Assert.Equal("1.8", m.Get(3, tl));                           // mã không có số sai bản cũ → không đụng
    }
}
