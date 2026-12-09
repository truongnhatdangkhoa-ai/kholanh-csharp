using System.Text.Json.Nodes;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Modules;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.389 — Thêm hàng nhập sau kiểm kê: đọc file nhập (Kho 07 / Kho 08), ghép Tồn theo vị trí theo số lệnh, gợi ý theo khu, chống trùng.</summary>
public class NhapSauKk389Tests
{
    // «Báo cáo - Kho - 08-Nhập xuất trong ngày»: tiêu đề dòng 3, có dòng nhóm «Sum:» và dòng tổng, 2 cột số lệnh
    private static readonly List<string[]> Kho08 = new()
    {
        new[] { "Báo cáo - Kho - 08-Nhập xuất trong ngày" },
        Array.Empty<string>(),
        new[] { "Loại chứng từ", "Mã hàng", "Trạng thái", "Tên hàng", "Số lượng", "Ngày chứng từ", "Trọng lượng", "Net", "Tình trạng", "Số  lệnh ", "Ca", "Người tạo", "Số lệnh" },
        new[] { "Nhập gởi kho ", "", "", "", "Sum: 1,650", "", "", "Sum: 17820" },
        new[] { "Nhập gởi kho", "TPC-A", "Hoàn thành", "Tôm A", "1650", "05/12/2026", "10.8", "17820", "Tạm", "5RO-010186", "1", "X", "5RO-010186" },
        new[] { "Nhập sản xuất", "TPC-B", "Hoàn thành", "Tôm B", "24", "07/12/2026", "9", "216", "Chính", "5RO-010201", "1", "X", "5RO-010201" },
        new[] { "Nhập sản xuất", "TPC-C", "Hoàn thành", "Tôm C", "22", "07/12/2026", "9", "198", "Chính", "", "1", "X", "5RO-010201" },
        new[] { "Nhập kiểm hàng", "TPC-D", "Hoàn thành", "Tôm D", "2", "08/12/2026", "4.8", "9.6", "Chính", "5RO-010205", "1", "X", "5RO-010205" },
        new[] { "", "", "", "", "=SUBTOTAL(9,E5:E126)" },
    };
    // «Báo cáo - Kho - 07-Nhập xuất chi tiết»: ngày dạng yyyy-MM-dd
    private static readonly List<string[]> Kho07 = new()
    {
        new[] { "Báo cáo - Kho - 07-Nhập xuất chi tiết" },
        Array.Empty<string>(),
        new[] { "Đối tác", "Ngày chứng từ", "Ca", "Số lệnh", "Mã hàng", "Số lượng tồn", "Vị trí", "Loại chứng từ" },
        new[] { "TPC", "2026-12-08", "1", "5RO-010203", "TPC-B", "2", "TG2.Z.01.1.1", "Nhập sản xuất" },
        new[] { "TPC", "2026-12-08", "1", "5RO-010202", "TPC-A", "1650", "TG2.Z.01.1.1", "Nhập gởi kho" },
    };

    [Fact]
    public void Doc_Kho08_LaySoLenhNgayLoai_BoDongNhom()
    {
        var k = NhapSauKk.Doc(Kho08, 2026);
        Assert.Equal(4, k.Dong);
        Assert.Equal(new[] { "5RO-010186", "5RO-010201", "5RO-010205" }, k.Phieus.Select(p => p.So));
        Assert.Equal("2026-12-07", k.Phieus[1].Ngay);
        Assert.Equal("Nhập sản xuất", k.Phieus[1].Loai);
        Assert.Equal("Nhập gởi kho", k.Phieus[0].Loai);   // bỏ khoảng trắng thừa
        Assert.Equal(2, k.BoQua);                        // dòng «Sum:» + dòng tổng
    }

    [Fact]
    public void Doc_Kho07_NgayIso()
    {
        var k = NhapSauKk.Doc(Kho07, 2026);
        Assert.Equal(2, k.Phieus.Count);
        Assert.All(k.Phieus, p => Assert.Equal("2026-12-08", p.Ngay));
    }

    [Fact]
    public void Doc_KhongCoTieuDe_BaoLoi()
    {
        var k = NhapSauKk.Doc(new List<string[]> { new[] { "Mã", "SL" }, new[] { "A", "1" } }, 2026);
        Assert.Empty(k.Phieus); Assert.NotEmpty(k.Notes);
    }

    [Theory]
    [InlineData("5RO-010201 NSX/14/C1/", "5RO-010201")]
    [InlineData(" 5ro-010203 NGO/1/C1", "5RO-010203")]
    [InlineData("L2604", "")]
    [InlineData("", "")]
    public void SoOf(string lo, string so) => Assert.Equal(so, NhapSauKk.SoOf(lo));

    [Theory]
    [InlineData("2026-12-07", "2026-12-06", "2026-12-08", NhapSauKk.GoiY)]
    [InlineData("2026-12-05", "2026-12-06", "2026-12-08", NhapSauKk.Truoc)]
    [InlineData("2026-12-06", "2026-12-06", "2026-12-08", NhapSauKk.Cung)]
    [InlineData("2026-12-07", "", "2026-12-08", NhapSauKk.ChuaKk)]
    [InlineData("2026-12-09", "2026-12-06", "2026-12-08", NhapSauKk.SauChot)]
    [InlineData("2026-12-09", "2026-12-06", "", NhapSauKk.GoiY)]
    [InlineData("", "2026-12-06", "", NhapSauKk.ThieuNgay)]
    public void StateOf(string ngay, string khu, string chot, string want) => Assert.Equal(want, NhapSauKk.StateOf(ngay, khu, chot));

    [Fact]
    public void KhuDates_NgayCuoiCuaKhu_BoKhuZ()
    {
        var d = NhapSauKk.KhuDates(new[] { ("TG2.E.01.1.1", "2026-12-05"), ("TG2.E.03.2.1", "2026-12-06"), ("TG1.A.01.1.1", "2026-12-07"), ("TG2.Z.01.1.1", "2026-12-08"), ("lạ", "2026-12-08") });
        Assert.Equal(2, d.Count);
        Assert.Equal("2026-12-06", d["TG2.E"]);
    }

    private static Pos P(string code, params Item[] it) { var v = Parse(code)!; return new Pos { Kho = v.Kho, Khu = v.Khu, D = v.D, T = v.T, K = v.K, Z = v.Z, Code = v.Code, It = it.ToList() }; }

    [Fact]
    public void Ghep_TheoSoLenh_BoKhuZ_GopCungMa_DanhDauDaThem()
    {
        var pos = new[]
        {
            P("TG2.E.01.1.1", new Item { Ma = "TPC-B", Ten = "Tôm B - IQF - XXX", Lo = "5RO-010201 NSX/14/C1/", Sl = 10, Tl = 9 }, new Item { Ma = "TPC-B", Lo = "5RO-010201 NSX/15/C1/", Sl = 14, Tl = 9 },
                new Item { Ma = "TPC-X", Lo = "5RO-009000 NSX/1/C1/", Sl = 5 }),
            P("TG1.A.03.1.1", new Item { Ma = "TPC-C", Lo = "5RO-010201 NSX/16/C1/", Sl = 22 }),
            P("TG2.Z.01.1.1", new Item { Ma = "TPC-D", Lo = "5RO-010205 NKH/1/C1/", Sl = 2 }),
            P("TG2.E.02.1.1", new Item { Ma = "TPC-A", Lo = "5RO-010186 NGK/1/C1/", Sl = 50 }),
        };
        var ph = NhapSauKk.Doc(Kho08, 2026).Phieus.ToDictionary(p => p.So);
        var khu = new Dictionary<string, string> { ["TG2.E"] = "2026-12-06" };
        var added = NhapSauKk.AddedOf(new[] { ("TG2.E.02.1.1", "TPC-A", "nhập sau KK · 5RO-010186 · Nhập gởi kho") });
        var ds = NhapSauKk.Ghep(pos, ph, khu, "2026-12-08", added);
        Assert.Equal(3, ds.Count);                                    // bỏ khu Z, bỏ lô không thuộc phiếu đã nạp
        var b = ds.Single(d => d.Ma == "TPC-B");
        Assert.Equal(24, b.Sl); Assert.Equal(NhapSauKk.GoiY, b.State); Assert.True(b.Tick);   // 2 lô cùng số lệnh + mã → 1 dòng
        Assert.Equal(NhapSauKk.ChuaKk, ds.Single(d => d.Ma == "TPC-C").State);
        var a = ds.Single(d => d.Ma == "TPC-A");
        Assert.Equal(NhapSauKk.Truoc, a.State); Assert.True(a.Added); Assert.False(a.Tick);
    }

    [Fact]
    public void Cells_DienNgayNhap_GhiChuDeChongTrung()
    {
        var cols = new[] { "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Tổng Net(kg)", "Ghi chú", "Ngày nhập", "Lô", "Đặc tính", "Số lượng xuất", "Ngày xuất" };
        var cot = SoDoChon.Cot.Of(cols);
        var d = new NhapSauKk.Dong { Code = "TG2.E.01.1.1", Ma = "TPC-B", Ten = "Tôm B - IQF - XXX", So = "5RO-010201", Ngay = "2026-12-07", Loai = "Nhập sản xuất", Sl = 24, Tl = 9 };
        var cells = NhapSauKk.Cells(cot, NhapSauKk.NgayNhapCol(cols), d, (_, _) => "31/40").ToDictionary(x => x.C, x => x.V);
        Assert.Equal("TG2.E.01.1.1", cells[0]); Assert.Equal("TPC-B", cells[1]); Assert.Equal("31/40", cells[2]);
        Assert.Equal("24", cells[4]); Assert.Equal("07/12/2026", cells[7]); Assert.Equal("IQF", cells[9]);
        Assert.False(cells.ContainsKey(11));                         // không đụng Ngày xuất
        var back = NhapSauKk.AddedOf(new[] { (cells[0], cells[1], cells[6]) });
        Assert.Contains(d.Key, back);
    }

    private sealed class Mem : ISheetSource
    {
        public readonly Dictionary<string, string> D = new();
        public string Read(string db, string sheet) => D.GetValueOrDefault(db + "/" + sheet, "[]");
        public List<string> List(string db) => D.Keys.Where(k => k.StartsWith(db + "/")).Select(k => k[(db.Length + 1)..]).ToList();
        public void Write(string db, IDictionary<string, JsonArray?> sheets) { foreach (var (k, v) in sheets) D[db + "/" + k] = v?.ToJsonString() ?? "[]"; }
    }

    [Fact]
    public void Merge_CongDon_KhongTrung()
    {
        var m = new Mem();
        var a = NhapSauKk.Merge(m, NhapSauKk.Doc(Kho08, 2026).Phieus, "f1.xlsx", "u");
        Assert.Equal((3, 0), a);
        var b = NhapSauKk.Merge(m, NhapSauKk.Doc(Kho07, 2026).Phieus, "f2.xlsx", "u");
        Assert.Equal((2, 0), b);
        var k = NhapSauKk.Load(m);
        Assert.Equal(5, k.Phieus.Count); Assert.Equal("2026-12-05", k.TuNgay); Assert.Equal("2026-12-08", k.DenNgay);
        Assert.Equal(new[] { "f1.xlsx", "f2.xlsx" }, k.Files);
        Assert.Equal((0, 0), NhapSauKk.Merge(m, NhapSauKk.Doc(Kho07, 2026).Phieus, "f2.xlsx", "u"));   // nạp lại → không thêm
        NhapSauKk.Clear(m); Assert.Empty(NhapSauKk.Load(m).Phieus);
    }

    [Theory]
    [InlineData("05/12/2026", "2026-12-07", "2026-12-05")]
    [InlineData("05/12", "2026-12-07", "2026-12-05")]
    [InlineData("", "2026-12-07", "")]
    [InlineData("abc", "2026-12-07", "")]
    public void NgayIso_DocNgayNhapCuaDong(string raw, string near, string want) => Assert.Equal(want, NhapSauKk.NgayIso(raw, near));

    [Fact]
    public void DanhTrung_CungMaCungTang_ChoLechKhoang_BoHangDaXuat()
    {
        NhapSauKk.Dong D(string code, string ma, double sl) { var p = KhoLanh.Core.SoDo.SoDoCore.Parse(code)!; return new NhapSauKk.Dong { Code = code, Kho = p.Kho, Khu = p.Khu, D = p.D, T = p.T, K = p.K, Ma = ma, Sl = sl, So = "5RO-1", State = NhapSauKk.GoiY }; }
        var a = D("TG2.E.09.3.1", "MA1", 50);   // cùng tầng 3, đã đếm ở khoang 4 → nghi trùng
        var b = D("TG2.E.09.2.1", "MA1", 50);   // tầng khác → không
        var c = D("TG2.E.09.3.2", "MA2", 50);   // mã khác → không
        var e = D("TG2.E.09.4.1", "MA1", 50);   // tầng 4: hàng đã xuất hết → không
        var kk = new[]
        {
            ("TG2.E.09.3.4", "MA1", "", 48.0),
            ("TG2.E.09.4.2", "MA1", "", 0.0),
            ("TG2.E.09.3.3", "MA2", "nhập sau KK · 5RO-9", 10.0), // dòng do popup thêm → bỏ
        };
        NhapSauKk.DanhTrung(new[] { a, b, c, e }, kk);
        Assert.Contains("tầng 3", a.Trung); Assert.Equal(48, a.TrungSl); Assert.False(a.Tick);
        Assert.Equal("", b.Trung); Assert.True(b.Tick);
        Assert.Equal("", c.Trung); Assert.Equal("", e.Trung);
        NhapSauKk.DanhTrung(new[] { a }, kk, maxKhoang: 1);   // chỉ cho lệch 1 khoang: khoang 1 ↔ 4 không tính
        Assert.Equal("", a.Trung);
    }

    [Theory]
    [InlineData("60", "20", "", 40)]
    [InlineData("60", "60", "", 0)]
    [InlineData("60", "", "", 60)]
    [InlineData("60", "20", "35", 35)]
    [InlineData("", "", "", 0)]
    public void ConLai_SoLuongTruXuat(string sl, string xs, string sc, double want) => Assert.Equal(want, NhapSauKk.ConLai(sl, xs, sc));
}
