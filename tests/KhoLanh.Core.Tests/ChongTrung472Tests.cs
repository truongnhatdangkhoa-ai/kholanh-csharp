using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;
using Muc = KhoLanh.Core.KiemKe.ChongTrung.Muc;
using Row = KhoLanh.Core.KiemKe.ChongTrung.Row;

namespace KhoLanh.Core.Tests;

/// <summary>1.472 — popup F4 nhận dòng đã thêm theo mã hàng + RO trên mọi trang, cảnh báo khi vượt tồn.</summary>
public class ChongTrung472Tests
{
    private const string A = "TG1.A.01.1.1", B = "TG1.A.01.2.1", C = "TG1.A.01.3.1", R1 = "5RO-010001", R2 = "5RO-010002";
    private static SoLenhChon.Line L(string vt, string ma, string ro, double sl)
    {
        var v = Parse(vt)!; var it = new Item { Ma = ma, Lo = ro.Length > 0 ? ro + " NSX/1/C1/" : "", Sl = sl };
        return new(new Pos { Kho = v.Kho, Khu = v.Khu, D = v.D, T = v.T, K = v.K, Z = v.Z, Code = v.Code, It = { it } }, it, NhapSauKk.SoOf(it.Lo), null);
    }
    private static Row P(string vt, string ma, string ro, double sl, double? con = null, string page = "") => new(page, 0, vt, ma, ro, sl, con ?? sl);
    private static Muc[] M(SoLenhChon.Line[] ton, params Row[] rows) { var k = ChongTrung.Tinh(ton, rows); return ton.Select(l => k.Of(l.It).Muc).ToArray(); }

    [Fact] public void CungRo_KhacViTri_VanConHien_VaBaoDaThem()
    {
        var ton = new[] { L(A, "M", R1, 50), L(B, "M", R1, 50) };
        var k = ChongTrung.Tinh(ton, new[] { P(A, "M", R1, 50) });
        Assert.Equal(Muc.DaThem, k.Of(ton[0].It).Muc);
        Assert.Equal((Muc.Moi, "RO đã thêm 50/100"), (k.Of(ton[1].It).Muc, k.Of(ton[1].It).Text));
    }

    [Fact] public void MotViTriNhieuDong_ChiAnDongDaThem()
    {
        Assert.Equal(new[] { Muc.DaThem, Muc.Moi, Muc.Moi }, M(new[] { L(A, "M", R1, 50), L(A, "M", R2, 30), L(A, "N", R1, 20) }, P(A, "M", R1, 50)));
        // khu Z: nhiều hàng chung 1 mã vị trí
        Assert.Equal(new[] { Muc.DaThem, Muc.Moi }, M(new[] { L("TG1.Z.01.1.1", "M", R1, 5), L("TG1.Z.01.1.1", "N", R2, 6) }, P("TG1.Z.01.1.1", "M", R1, 5)));
        // 2 lô cùng RO cùng vị trí, mới thêm 1 → còn 1; nhập gộp đủ tổng → hết
        Assert.Equal(new[] { Muc.Moi, Muc.DaThem }, M(new[] { L(A, "M", R1, 4), L(A, "M", R1, 3) }, P(A, "M", R1, 3)));
        Assert.Equal(new[] { Muc.DaThem, Muc.DaThem }, M(new[] { L(A, "M", R1, 4), L(A, "M", R1, 3) }, P(A, "M", R1, 7)));
    }

    [Fact] public void TrangKhac_VaDoiViTri_VanNhanRa()
    {
        var ton = new[] { L(B, "M", R1, 100) };
        Assert.Equal(new[] { Muc.DaThem }, M(ton, P(B, "M", R1, 100, page: "Trang 2")));
        Assert.Equal(new[] { Muc.MaDu }, M(ton, P(A, "M", R1, 100)));            // đã chuyển A → B
        Assert.Equal(new[] { Muc.MaDu }, M(ton, P("", "M", "", 100)));       // sửa / xóa ô Vị trí, chưa có RO
    }

    [Fact] public void DongCuChuaCoRo_TheoMaVaViTri_XuatHetThiCanhBao()
    {
        var ton = new[] { L(A, "M", R1, 50), L(B, "M", R2, 50) };
        Assert.Equal(new[] { Muc.DaThem, Muc.Moi }, M(ton, P(A, "M", "", 48)));  // số đếm khác sổ
        Assert.Equal(new[] { Muc.XuatHet, Muc.Moi }, M(ton, P(A, "M", "", 40, 0)));
        Assert.Equal(new[] { Muc.Moi, Muc.Moi }, M(ton, P(A, "M", "5RO-000009", 40, 0)));   // RO cũ đã xuất hết, RO mới vào đúng chỗ → hàng mới
        Assert.Equal(new[] { Muc.DaThem, Muc.Moi }, M(ton, P(A, "M", R1, 50, 0)));          // đúng RO đó, đã xuất → vẫn là đã thêm
    }

    [Fact] public void KiemThem_VuotTon_MoiCanhBao()
    {
        var ton = new[] { L(A, "M", R1, 50), L(B, "M", R1, 50), L(C, "N", R2, 10) };
        Assert.Empty(ChongTrung.Tinh(ton, Array.Empty<Row>()).KiemThem(ton).Nghi);
        Assert.Empty(ChongTrung.Tinh(ton, new[] { P(A, "M", R1, 50) }).KiemThem(new[] { ton[1], ton[2] }).Nghi);
        // hàng ở A đã nhập 50 tại C cũ: thêm cả A + B → 150 > 100
        var (nghi, loi) = ChongTrung.Tinh(ton, new[] { P(C, "M", R1, 50) }).KiemThem(ton);
        Assert.Equal(2, nghi.Count); Assert.DoesNotContain(ton[2].It, nghi);
        Assert.Contains("đã có 50 + thêm 100 = 150, tồn chỉ 100", Assert.Single(loi));
        // cộng theo RO dù tổng mã chưa vượt
        var t2 = new[] { L(A, "M", R1, 50), L(B, "M", R2, 500) };
        Assert.Single(ChongTrung.Tinh(t2, new[] { P(C, "M", R1, 20) }).KiemThem(new[] { t2[0] }).Nghi);
        Assert.Single(ChongTrung.Tinh(t2, new[] { P(A, "M", R1, 50) }).KiemThem(new[] { t2[0] }).Loi);   // chọn lại dòng đã thêm
    }

    [Fact] public void Ro_LuuNgam_GiuMau_VaHetHieuLucKhiDoiMa()
    {
        var s = CellColors.SetRo("c1:y,t.c2:#FF0000", R1, "TPC-M1");
        Assert.Equal(R1, CellColors.RoOf(s, "m1")); Assert.Equal("", CellColors.RoOf(s, "M2"));
        Assert.Equal(2, CellColors.Parse(s).Count());
        s = CellColors.Clean(CellColors.Set(s, new[] { "c1" }, ""), new[] { new GridColumn("c2", "x") });
        Assert.Equal(R1, CellColors.RoOf(s, "M1"));
        Assert.Equal("t.c2:#FF0000", CellColors.SetRo(s, "", ""));
    }

    [Fact] public void RowsOf_DocCot_VaBoDongTrangGopConTrangGoc()
    {
        var cols = new List<GridColumn> { new("c0", "Vị trí"), new("c1", "Mã hàng"), new("c2", "Số lượng"), new("c3", "Số lượng xuất"), new("c4", "Số lượng còn lại"), new(EntryService.GopKey, "Nguồn gộp", 0) };
        var rows = new[] { new[] { "tg1.a.1.1.1", "M", "50", "20", "30", "goc", CellColors.SetRo("", R1, "M") }, new[] { A, "", "", "", "", "", "" }, new[] { B, "N", "5", "", "", "daxoa", "" } };
        var o = ChongTrung.RowsOf("T", cols, rows);
        Assert.Equal(new Row("T", 0, A, "M", R1, 50, 30), o[0]); Assert.Equal(2, o.Count);
        Assert.Equal("N", Assert.Single(ChongTrung.RowsOf("T", cols, rows, new HashSet<string> { "goc" })).Ma);
    }
}
