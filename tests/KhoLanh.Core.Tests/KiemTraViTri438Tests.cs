using KhoLanh.Core.KiemKe;
using KhoLanh.Core.KiemTraViTri;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.438 (người dùng duyệt mẫu «Kiểm tra vị trí»): app tự liệt kê dòng sai vị trí (phần mềm → thực tế) để chuyển trên phần mềm kho.</summary>
public class KiemTraViTri438Tests
{
    private static Built Map(params (string Vt, string Ma, string Lo, double Sl)[] stock)
    {
        var cfg = new Cfg
        {
            ["TG1"] = new List<KhuCfg> { new() { Khu = "A", D = 4, K = 4, T = 2 }, new() { Khu = "B", D = 2, K = 4, T = 2 } },
            ["TG2"] = new List<KhuCfg> { new() { Khu = "E", D = 2, K = 4, T = 2 } },
        };
        return Build(stock.Select(s => new StockRow { Vt = s.Vt, Ma = s.Ma, Lo = s.Lo, Sl = s.Sl, Ten = "Tên " + s.Ma, Tl = 10 }), cfg, _ => null, (_, _) => "");
    }
    private static List<KiemKeCore.Line> Count(params string[][] rows)
    {
        var page = new KiemKeCore.Page
        {
            Id = "p1", Name = "Kiểm kê 15-12-2026", Columns = new() { "Vị trí", "Mã hàng", "Lô", "Trọng lượng", "Số lượng" },
            Rows = rows.Select(r => r.Concat(Enumerable.Repeat("", 5 - r.Length)).ToArray()).ToList(),
        };
        return KiemKeCore.ExtractRows(new[] { page }).Rows;
    }
    private static KiemTraViTriCore.Result Run(Built b, List<KiemKeCore.Line> l, Func<string, bool>? skip = null) => KiemTraViTriCore.Run(b, l, _ => null, skip);

    [Fact]
    public void Sai_vi_tri_cung_so_kien_ra_mot_dong_tu_phan_mem_sang_thuc_te()
    {
        // phần mềm: MA1 48 kiện ở A.01.1.1; thực tế: A.01.1.1 trống, MA1 48 kiện ở A.02.1.1; MA2 đúng chỗ
        var b = Map(("TG1.A.01.1.1", "MA1", "L1", 48), ("TG1.A.01.1.2", "MA2", "L2", 10));
        var r = Run(b, Count(new[] { "TG1.A.02.1.1", "MA1", "L1", "", "48" }, new[] { "TG1.A.01.1.2", "MA2", "L2", "", "10" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("MA1", "L1", "TG1.A.01.1.1", "TG1.A.02.1.1", 48.0, ""), (s.Ma, s.Lo, s.Tu, s.Den, s.Kien, s.Note));
        Assert.Equal("Tên MA1", s.Ten);
        Assert.Empty(r.LechSl);
        Assert.Equal(1, r.NDung);                       // MA2
        Assert.Equal(2, r.NDays);                       // dãy A.01, A.02 đã đếm
        Assert.Equal(new[] { "TG1" }, r.Khos);
    }

    [Fact]
    public void Phan_mem_con_o_Z_thi_goi_y_tu_Z()
    {
        var b = Map(("TG2.Z.01.1.1", "MA1", "L1", 61), ("TG2.Z.02.1.1", "MA9", "L9", 5));
        var r = Run(b, Count(new[] { "TG2.E.01.2.3", "MA1", "L1", "", "61" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("TG2.Z", "TG2.E.01.2.3", 61.0, "Phần mềm còn ở Z"), (s.Tu, s.Den, s.Kien, s.Note));
        Assert.Empty(r.LechSl);                          // Z không đếm → MA9 ở Z không phải lệch
    }

    [Fact]
    public void Mot_o_phan_mem_tach_ra_hai_o_thuc_te()
    {
        var b = Map(("TG1.A.03.1.3", "MA1", "Lô a1", 52));
        var r = Run(b, Count(new[] { "TG1.A.03.2.4", "MA1", "lô A1", "", "30" }, new[] { "TG1.A.04.1.1", "MA1", "Lô a1", "", "22" }));
        Assert.Equal(new[] { ("TG1.A.03.2.4", 30.0), ("TG1.A.04.1.1", 22.0) }, r.SaiViTri.Select(x => (x.Den, x.Kien)));
        Assert.All(r.SaiViTri, x => Assert.Equal("TG1.A.03.1.3", x.Tu));
        Assert.All(r.SaiViTri, x => Assert.Equal("Lô a1", x.Lo));                   // lô so không phân biệt hoa thường, hiện đúng chữ như phần mềm
        Assert.All(r.SaiViTri, x => Assert.Contains("Mã này ở 2 ô thực tế", x.Note));
        Assert.Empty(r.LechSl);
    }

    [Fact]
    public void Phan_khong_ghep_duoc_la_lech_so_luong()
    {
        // phần mềm 24 ở A.01.1.1, thực tế 18 ở A.02.1.1 → chuyển 18, còn 6 kiện thiếu ở A.01.1.1 cần đếm lại; MA3 thừa không có chỗ nào thiếu
        var b = Map(("TG1.A.01.1.1", "MA1", "L1", 24), ("TG1.A.01.2.1", "MA2", "L2", 35));
        var r = Run(b, Count(new[] { "TG1.A.02.1.1", "MA1", "L1", "", "18" }, new[] { "TG1.A.01.2.1", "MA2", "L2", "", "30" }, new[] { "TG1.A.02.2.2", "MA3", "L3", "", "16" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("TG1.A.01.1.1", "TG1.A.02.1.1", 18.0), (s.Tu, s.Den, s.Kien));
        Assert.Contains("Phần mềm ghi 24 kiện ở TG1.A.01.1.1, đếm thấy 0", s.Note);
        Assert.Equal(new[] { ("TG1.A.01.1.1", "MA1", 24.0, 0.0, -6.0), ("TG1.A.01.2.1", "MA2", 35.0, 30.0, -5.0), ("TG1.A.02.2.2", "MA3", 0.0, 16.0, 16.0) },
            r.LechSl.Select(x => (x.Vt, x.Ma, x.PhanMem, x.ThucTe, x.Chenh)));
    }

    [Fact]
    public void Khac_lo_khong_ghep_khong_ghi_lo_thi_ghep_theo_ma()
    {
        var b = Map(("TG1.A.01.1.1", "MA1", "L1", 10), ("TG1.B.01.1.1", "MA2", "L2", 7));
        var r = Run(b, Count(new[] { "TG1.A.02.1.1", "MA1", "LX", "", "10" }, new[] { "TG1.B.02.1.1", "MA2", "", "", "7" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("MA2", "L2", "TG1.B.01.1.1", "TG1.B.02.1.1"), (s.Ma, s.Lo, s.Tu, s.Den));
        Assert.Contains("Kiểm kê không ghi lô", s.Note);
        Assert.Contains("Dãy TG1.B.01 chưa đếm", s.Note);                 // phần mềm ghi ở dãy chưa đếm → vẫn gợi ý, có ghi chú
        // MA1 khác lô: không ghép; A.01 chưa đếm nên không tính lệch, chỉ ô thừa ở A.02
        Assert.Equal(new[] { ("TG1.A.02.1.1", 10.0) }, r.LechSl.Select(x => (x.Vt, x.Chenh)));
    }

    [Fact]
    public void Day_chua_dem_bo_qua_va_ghep_cho_gan_truoc()
    {
        // MA1 phần mềm ở A.01.1.1 (10) và A.04.2.1 (10, dãy 4 chưa đếm) và B.01.1.1 (10); thực tế 10 ở A.01.2.2
        var b = Map(("TG1.A.01.1.1", "MA1", "L1", 10), ("TG1.A.04.2.1", "MA1", "L1", 10), ("TG1.B.01.1.1", "MA1", "L1", 10));
        var r = Run(b, Count(new[] { "TG1.A.01.2.2", "MA1", "L1", "", "10" }, new[] { "TG1.B.01.1.1", "MA1", "L1", "", "10" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("TG1.A.01.1.1", "TG1.A.01.2.2"), (s.Tu, s.Den));   // cùng dãy, không lấy dãy 4 chưa đếm
        Assert.Empty(r.LechSl);
        Assert.Equal(2, r.NDays);
    }

    [Fact]
    public void Ma_bo_qua_va_loc_kho_tim()
    {
        var b = Map(("TG1.A.01.1.1", "TPC1", "L1", 5), ("TG2.E.01.1.1", "MA1", "L1", 8));
        var r = Run(b, Count(new[] { "TG1.A.02.1.1", "TPC1", "L1", "", "5" }, new[] { "TG2.E.02.1.1", "MA1", "L1", "", "8" }, new[] { "TG2.E.01.2.1", "MA7", "L7", "", "0" }), ma => ma == "TPC1");
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal("MA1", s.Ma);
        Assert.True(KiemTraViTriCore.Pass(s, "TG2", "ma1"));
        Assert.True(KiemTraViTriCore.Pass(s, "", "E.02"));
        Assert.False(KiemTraViTriCore.Pass(s, "TG1", ""));
        Assert.False(KiemTraViTriCore.Pass(s, "", "khong-co"));
    }

    [Fact]
    public void Chuyen_mot_phan_ghi_chu_so_kien_con_dung_cho()
    {
        var b = Map(("TG1.A.01.1.1", "MA1", "L1", 34));
        var r = Run(b, Count(new[] { "TG1.A.01.1.1", "MA1", "L1", "", "30" }, new[] { "TG1.A.02.1.1", "MA1", "L1", "", "4" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("TG1.A.01.1.1", "TG1.A.02.1.1", 4.0), (s.Tu, s.Den, s.Kien));
        Assert.Equal("Phần mềm ghi 34 kiện ở TG1.A.01.1.1, 30 kiện vẫn đúng chỗ", s.Note);
        Assert.Empty(r.LechSl);
    }

    [Fact]
    public void Khoang_cung_tang_doi_cho_khong_tinh_sai_vi_tri()
    {
        // 1.439: A.01.2.1 … A.01.2.4 đổi chỗ qua lại được, miễn tổng của tầng khớp
        var b = Map(("TG1.A.01.2.1", "MA1", "L1", 10), ("TG1.A.01.2.2", "MA2", "L2", 20));
        var r = Run(b, Count(new[] { "TG1.A.01.2.3", "MA1", "L1", "", "10" }, new[] { "TG1.A.01.2.1", "MA2", "L2", "", "20" }));
        Assert.Empty(r.SaiViTri);
        Assert.Empty(r.LechSl);
        Assert.Equal(2, r.NDung);
    }

    [Fact]
    public void Khoang_cung_tang_lech_so_luong_van_la_sai_vi_tri()
    {
        // 1.441: đổi khoang mà không đúng số kiện → vẫn liệt kê, vị trí ghi đủ ô
        var b = Map(("TG1.A.01.2.1", "MA1", "L1", 10));
        var r = Run(b, Count(new[] { "TG1.A.01.2.4", "MA1", "L1", "", "8" }));
        var s = Assert.Single(r.SaiViTri);
        Assert.Equal(("TG1.A.01.2.1", "TG1.A.01.2.4", 8.0), (s.Tu, s.Den, s.Kien));
        var l = Assert.Single(r.LechSl);
        Assert.Equal(("TG1.A.01.2.1", 10.0, 0.0, -2.0), (l.Vt, l.PhanMem, l.ThucTe, l.Chenh));
    }

    [Fact]
    public void Khoang_cung_tang_dung_so_chap_nhan_phan_khac_tang_ghi_du_o()
    {
        var b = Map(("TG1.A.01.2.1", "MA1", "L1", 10), ("TG1.A.01.2.2", "MA1", "L1", 5));
        var r = Run(b, Count(new[] { "TG1.A.01.2.3", "MA1", "L1", "", "10" }, new[] { "TG1.A.02.1.1", "MA1", "L1", "", "5" }));
        var s = Assert.Single(r.SaiViTri);                                   // 10 kiện .2.1 → .2.3 cùng tầng, đúng số → bỏ
        Assert.Equal(("TG1.A.01.2.2", "TG1.A.02.1.1", 5.0), (s.Tu, s.Den, s.Kien));
        Assert.DoesNotContain(r.SaiViTri, x => x.Tu.Split('.').Length < 5 || x.Den.Split('.').Length < 5);
        Assert.Empty(r.LechSl);
    }
}
