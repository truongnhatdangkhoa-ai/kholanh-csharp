using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.446 — tìm số lệnh trong «Chọn vị trí trên sơ đồ (F4)» + kiểu chọn Danh sách vị trí.</summary>
public class SoLenhChon446Tests
{
    private static Pos P(string code, params Item[] it) { var v = Parse(code)!; return new Pos { Kho = v.Kho, Khu = v.Khu, D = v.D, T = v.T, K = v.K, Z = v.Z, Code = v.Code, It = it.ToList() }; }

    private static readonly Pos[] Ton =
    {
        P("TG2.E.08.4.1", new Item { Ma = "VRPDITNEUFF104150JRA1", Ten = "Cá basa - IQF - HD1", Lo = "5RO-010208 NSX/14/C1/", Sl = 20, Tl = 9 }),
        P("TG2.F.04.1.1", new Item { Ma = "VRPDITNXXXR001620KAA1", Lo = "5RO-010208 NSX/15/C1/", Sl = 4, Tl = 10 }, new Item { Ma = "VRPDITNXXXR001620KAA1", Lo = "5RO-010208 NSX/16/C1/", Sl = 3, Tl = 10 },
            new Item { Ma = "CU", Lo = "5RO-009000 NSX/1/C1/", Sl = 5, Tl = 10 }),
        P("TG2.F.04.7.1", new Item { Ma = "VLBRIBNJTKR00XXXXKAA1", Lo = "5RO-010211 NSX/1/C1/", Sl = 6, Tl = 10 }),
        P("TG2.F.05.2.1", new Item { Ma = "KHAC", Lo = "5RO-009999 NSX/1/C1/", Sl = 9, Tl = 10 }),
        P("TG2.Z.01.1.1", new Item { Ma = "X", Lo = "5RO-010208 NKH/1/C1/", Sl = 2 }),
    };
    private static readonly HashSet<string> None = new();
    private static readonly (string, string, string, double)[] NoKk = Array.Empty<(string, string, string, double)>();

    [Fact]
    public void Dongs_KhongTim_Rong()
    {
        Assert.Empty(SoLenhChon.Dongs(Ton, new List<string>(), None, NoKk));
    }

    [Fact]
    public void Dongs_Codes_DayCounts_First()
    {
        var tim = NhapSauKk.TimOf("10208");
        var added = new HashSet<string> { NhapSauKk.KeyOf("5RO-010208", "TG2.E.08.4.1", "VRPDITNEUFF104150JRA1") };
        var ds = SoLenhChon.Dongs(Ton, tim, added, NoKk);
        Assert.Equal(2, ds.Count);                                             // bỏ khu Z
        var codes = SoLenhChon.Codes(ds);
        Assert.Equal(0, codes["TG2.E.08.4.1"]);                                // có nhưng đã thêm hết
        Assert.Equal(1, codes["TG2.F.04.1.1"]);
        Assert.Equal(new Dictionary<int, int> { [4] = 1 }, SoLenhChon.DayCounts(ds, "TG2", "F"));
        Assert.Empty(SoLenhChon.DayCounts(ds, "TG2", "E"));                   // dãy chỉ còn ô đã thêm → không đếm
        Assert.Equal("TG2.F.04.1.1", SoLenhChon.First(ds)!.Code);              // ô đầu còn hàng chưa thêm
        Assert.Equal(1, SoLenhChon.KhuZ(Ton, tim));
    }

    [Fact]
    public void Info_BaoSoO_DaThem_KhuZ_KhongThay()
    {
        var tim = NhapSauKk.TimOf("10208, 10777");
        var added = new HashSet<string> { NhapSauKk.KeyOf("5RO-010208", "TG2.E.08.4.1", "VRPDITNEUFF104150JRA1") };
        var ds = SoLenhChon.Dongs(Ton, tim, added, NoKk);
        var s = SoLenhChon.Info(tim, ds, SoLenhChon.KhuZ(Ton, tim));
        Assert.StartsWith("5RO-010208 có ở 2 ô", s);
        Assert.Contains("Khu F: dãy 04 (1)", s);
        Assert.Contains("1 ô đã thêm hết", s);
        Assert.Contains("1 dòng còn ở khu Z", s);
        Assert.Contains("không thấy: 10777", s);
        Assert.Contains("chỉ có ở khu Z", SoLenhChon.Info(NhapSauKk.TimOf("5RO-010208"), new List<NhapSauKk.Dong>(), 1));
        Assert.Equal("", SoLenhChon.Info(new List<string>(), ds, 0));
    }

    [Fact]
    public void SplitTim_ONhieuMa_ChiLayHangSoLenh()
    {
        var ds = SoLenhChon.Dongs(Ton, NhapSauKk.TimOf("10208"), None, NoKk);
        var (dongs, other) = SoLenhChon.SplitTim(new[] { "TG2.F.04.1.1", "TG2.F.05.2.1" }, ds);
        var d = Assert.Single(dongs);                                          // ô F.04.1.1 có cả hàng cũ «CU» → chỉ lấy số lệnh
        Assert.Equal(7, d.Sl);
        Assert.Equal(new[] { "TG2.F.05.2.1" }, other);                         // ô không có số lệnh → thêm như thường
    }

    [Fact]
    public void Lines_LocTheoKhoKhu_HoacChiSoLenh()
    {
        var tim = NhapSauKk.TimOf("10208");
        var added = new HashSet<string> { NhapSauKk.KeyOf("5RO-010208", "TG2.E.08.4.1", "VRPDITNEUFF104150JRA1") };
        var ds = SoLenhChon.Dongs(Ton, tim, added, NoKk);
        var only = SoLenhChon.Lines(Ton, tim, ds, onlyTim: true, "TG2", "F");
        Assert.Equal(4, only.Count);                                           // E (đã thêm) + 2 lô F.04.1.1 + khu Z, bỏ hàng «CU»
        Assert.True(only.Single(l => l.P.Code == "TG2.E.08.4.1").Locked);
        Assert.False(only.Single(l => l.P.Z).Locked);                         // 1.452: khu Z tích được
        Assert.All(only.Where(l => l.P.Code == "TG2.F.04.1.1"), l => { Assert.False(l.Locked); Assert.NotNull(l.D); });
        var khuF = SoLenhChon.Lines(Ton, tim, ds, onlyTim: false, "TG2", "F");
        Assert.Equal(5, khuF.Count);                                           // mọi hàng khu F
        Assert.Null(khuF.Single(l => l.It.Ma == "CU").D);
        Assert.Equal(7, SoLenhChon.Lines(Ton, tim, ds, false, "TG2", "").Count);   // 1.452: tất cả khu GỒM khu Z
        Assert.Single(SoLenhChon.Lines(Ton, tim, ds, false, "TG2", "Z"));
    }

    [Fact]
    public void Lines_TatCaKho_450()
    {
        var ton = Ton.Append(P("TG1.F.01.1.1", new Item { Ma = "K1", Lo = "5RO-000001 NSX/1/C1/", Sl = 1 })).Append(P("TG1.A.01.1.1", new Item { Ma = "K1A", Lo = "5RO-000002 NSX/1/C1/", Sl = 1 })).ToArray();
        var ds = new List<NhapSauKk.Dong>(); var no = new List<string>();
        Assert.Equal(7, SoLenhChon.Lines(ton, no, ds, false, "TG2", "").Count);
        var all = SoLenhChon.Lines(ton, no, ds, false, "", "");
        Assert.Equal(9, all.Count);                                            // mọi kho, gồm khu Z (1.452)
        Assert.True(all[^1].P.Z);                                              // khu Z ở cuối
        Assert.Empty(SoLenhChon.Lines(ton, no, ds, false, "TG1", "Z"));        // khu Z theo kho
        Assert.Equal("TG1.A.01.1.1", all[0].P.Code);                           // sắp Kho › Khu
        Assert.Equal(6, SoLenhChon.Lines(ton, no, ds, false, "", "F").Count);  // khu F của mọi kho
        Assert.Single(SoLenhChon.Lines(ton, no, ds, false, "", "Z"));
    }

    [Fact]
    public void Rows_GopLoCungSoLenh_GhiChu_VaDongThuong()
    {
        var tim = NhapSauKk.TimOf("10208");
        var ds = SoLenhChon.Dongs(Ton, tim, None, NoKk);
        var lines = SoLenhChon.Lines(Ton, tim, ds, false, "TG2", "F").Where(l => l.P.Code == "TG2.F.04.1.1").ToList();
        Assert.Equal(3, lines.Count);
        var cot = SoDoChon.Cot.Of(new[] { "Vị trí", "Mã hàng", "Số lượng", "Ghi chú" });
        var rows = SoLenhChon.Rows(lines, cot, -1, ghi: true, (_, _) => "");
        Assert.Equal(2, rows.Count);                                           // 2 lô cùng số lệnh + mã → 1 dòng; hàng «CU» → 1 dòng
        Assert.Contains((cot.Sl, "7"), rows[0]);
        Assert.Contains(rows[0], x => x.C == cot.Ghi && x.V.Contains("nhập sau KK") && x.V.Contains("5RO-010208"));
        Assert.Contains((cot.Ma, "CU"), rows[1]);
        Assert.DoesNotContain(rows[1], x => x.C == cot.Ghi);
        var noGhi = SoLenhChon.Rows(lines, cot, -1, ghi: false, (_, _) => "");
        Assert.DoesNotContain(noGhi[0], x => x.C == cot.Ghi);
    }

    [Fact]
    public void Rows_BoDongKhoa()
    {
        var tim = NhapSauKk.TimOf("10208");
        var ds = SoLenhChon.Dongs(Ton, tim, None, NoKk);
        var z = SoLenhChon.Lines(Ton, tim, ds, true, "", "").Where(l => l.P.Z).ToList();
        Assert.Single(z);
        Assert.Single(SoLenhChon.Rows(z, SoDoChon.Cot.Of(new[] { "Vị trí" }), -1, true, (_, _) => ""));   // 1.452: khu Z thêm được
        var added = new HashSet<string> { NhapSauKk.KeyOf("5RO-010208", "TG2.E.08.4.1", "VRPDITNEUFF104150JRA1") };
        var e = SoLenhChon.Lines(Ton, tim, SoLenhChon.Dongs(Ton, tim, added, NoKk), true, "", "").Where(l => l.P.Code == "TG2.E.08.4.1").ToList();
        Assert.Empty(SoLenhChon.Rows(e, SoDoChon.Cot.Of(new[] { "Vị trí" }), -1, true, (_, _) => ""));    // dòng số lệnh đã thêm vẫn khóa
    }
}
