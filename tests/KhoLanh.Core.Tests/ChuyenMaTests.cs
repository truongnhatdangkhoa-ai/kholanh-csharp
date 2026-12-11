using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.410: mã chuyển nhóm nhớ bền (Mã hàng + Đặc tính + Hợp đồng / Số lô) — áp cho mọi lần nạp file sau.</summary>
public class ChuyenMaTests
{
    private static readonly string[] H = { "Tình trạng", "Mã hàng", "Đặc tính", "Hợp đồng", "Khách hàng", "Tồn cuối" };
    private static AnAnData Data(params string[][] rows) { var d = new AnAnData { Headers = H.ToList(), Rows = rows.ToList() }; d.Invalidate(); return d; }
    private static string[] R(string tt, string ma, string dt, string hd, string kh = "") => new[] { tt, ma, dt, hd, kh, "1" };
    private static MaChuyen M(string ma, string dt, string hd, string g) => new() { Ma = ma, DacTinh = dt, Khoa3 = hd, Target = g };

    [Fact]
    public void AnAn_ma_chuyen_ap_cho_file_moi_khac_thu_tu_dong()
    {
        var list = new List<MaChuyen> { M("ARHL0001", "IQF", "HD1", "tomnk") };
        // file 1
        var d = Data(R("Tạm", "ARHL0001", "IQF", "HD1"), R("Tạm", "ARHL0001", "IQF", "HD2"), R("Thành phẩm", "ARHL0009", "", ""));
        d.ChuyenMa = list; d.Invalidate();
        Assert.Equal(new[] { 0 }, d.BaseRows("tomnk"));
        Assert.DoesNotContain(1, d.BaseRows("tomnk"));   // khác hợp đồng → không chuyển
        // file 2: thứ tự dòng khác, khóa viết khác hoa thường / thừa khoảng trắng
        var d2 = Data(R("Thành phẩm", "ARHL0009", "", ""), R("Tạm", "arhl0001 ", "iqf", " HD1"));
        d2.ChuyenMa = list; d2.Invalidate();
        Assert.Equal(new[] { 1 }, d2.BaseRows("tomnk"));
        Assert.All(AnAnData.FilterOrder.Where(g => g != "tomnk"), g => Assert.DoesNotContain(1, d2.BaseRows(g)));
        // quy tắc «Đưa vào» không lấy được dòng đã chuyển mã
        d2.SetRules(new() { new QuyTac { Id = "q", Target = "tomgc", Conds = { new() { ColLabel = "Mã hàng", Op = "startswith", Value = "ARHL" }, new() { ColLabel = "Tình trạng", Op = "notempty" }, new() { ColLabel = "Khách hàng", Op = "empty" } } } });
        Assert.Contains(1, d2.BaseRows("tomnk"));
        // phân loại dùng chung (Sơ đồ / Kiểm kê / Phiếu kho)
        var sheet = AnAnStore.JsonCell(ChuyenMa.ToJson(list));
        var pl = PhanLoaiM1.Classify(d2.Headers, d2.Rows, PhanLoaiM1.MovedOf(d2.Headers, d2.Rows, null, sheet));
        Assert.Equal("tomnk", pl.Primary[1]);
    }

    [Fact]
    public void Luu_doc_lai_va_upsert_theo_khoa()
    {
        var a = ChuyenMa.Upsert(new[] { M("A", "x", "1", "bm") }, new[] { M("a ", "X", "1", "tomnk"), M("B", "", "", "bm") });
        Assert.Equal(2, a.Count);
        Assert.Equal("tomnk", a[0].Target);
        var back = ChuyenMa.FromSheet(AnAnStore.JsonCell(ChuyenMa.ToJson(a)));
        Assert.Equal(a.Select(x => x.Key + x.Target), back.Select(x => x.Key + x.Target));
    }

    [Fact]
    public void Gui_ma_chuyen_theo_ma_dac_tinh_so_lo()
    {
        var d = new GuiData
        {
            Rows = new()
            {
                new GuiRow { MaHang = "M1", DacTinh = "IQF", SoLo = "L1", Size = "40" },          // HLSO mặc định
                new GuiRow { MaHang = "M1", DacTinh = "IQF", SoLo = "L2", Size = "40" },          // khác lô → giữ
                new GuiRow { MaHang = "M2", DacTinh = "", SoLo = "TGC-1", Size = "40" },          // Gia Công mặc định
            },
        };
        d.ChuyenMa = new() { M("M1", "IQF", "L1", "ad"), M("M2", "", "TGC-1", "5") };
        Assert.Contains(d.Rows[0], d.GroupRows("ad"));
        Assert.DoesNotContain(d.Rows[0], d.GroupRows("5"));
        Assert.Contains(d.Rows[1], d.GroupRows("5"));
        Assert.Contains(d.Rows[2], d.GroupRows("5"));
        Assert.DoesNotContain(d.Rows[2], d.GroupRows("3"));
        Assert.Contains(d.FunnelOf("ad").Steps, s => s.Kind == "manual");
    }
}
