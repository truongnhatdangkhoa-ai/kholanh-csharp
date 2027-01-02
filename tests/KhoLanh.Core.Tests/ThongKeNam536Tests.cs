using ClosedXML.Excel;
using KhoLanh.Core.LichXuat;
using KhoLanh.Core.PhieuKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.536 — Thống kê năm: số kg theo phiếu xuất kho đã tạo, không theo tồn ghi trên lịch (người dùng chốt 02/01/2027).</summary>
public class ThongKeNam536Tests
{
    private static readonly DateTime Now = new(2027, 1, 2, 9, 0, 0);
    private static Lich L(string id, string ngay, string lsx, string khach = "UMIOS · EU", string st = "ok", string cont = "") => new() { Id = id, Ngay = ngay, Lsx = lsx, Khach = khach, TrangThai = st, Cont = cont, Kg = 99999 };
    private static Phieu P(string ngay, string lsx, int kien, string khach = "", string pack = "1.0 kg x 10", string cont = "", string loai = "40RF", string ma = "VTOM")
    {
        var p = new Phieu { Id = Guid.NewGuid().ToString("N"), Ngay = ngay, Lsx = lsx, Khach = khach, LoaiCont = loai, SoPhieu = "01." + lsx, Mh = new() { new MatHang { Ten = "TÔM", Ma = ma, DongList = new() { new Dong { Size = "16/20", Packing = pack, Kien = kien == 0 ? "" : kien.ToString() } } } } };
        p.Xe.Cont = cont; return p;
    }
    private static ThongKeNam.Data B(IEnumerable<Lich> l, params Phieu[] p) => ThongKeNam.Build(l, p, 2026, Now);

    [Fact]
    public void Kg_theo_phieu_khong_theo_ton()
    {
        var d = B(new[] { L("a", "2026-11-05", "26.11.001"), L("b", "2026-12-05", "26.12.001"), L("c", "2026-12-06", "26.12.002"), L("d", "2026-12-20", "26.12.003", st: "plan") },
            P("2026-11-05", "26.11.001", 1000), P("2026-12-05", "26.12.001", 500, loai: "Xe"), P("2026-12-20", "26.12.003", 200));
        Assert.Equal(10000, d.Thangs[10].Kg); Assert.Equal(5000, d.Thangs[11].Kg); Assert.Equal(2000, d.Thangs[11].KgPlan); Assert.Equal(15000, d.Kg);
        Assert.Equal((1, 1, 1), (d.Thangs[11].Cont, d.Thangs[11].Xe, d.Thangs[11].ContPlan));
        Assert.Equal("chưa có phiếu xuất kho", Assert.Single(d.Thieu).Thieu); Assert.Equal(2, d.CoKg());
        var k = Assert.Single(d.Khachs); Assert.Equal("UMIOS", k.Ten); Assert.Equal(15000, k.TongKg); Assert.Equal(-50, ThongKeNam.SoThangTruoc(d, 11)); Assert.Null(ThongKeNam.SoThangTruoc(d, 10));
    }

    [Fact]
    public void Moi_phieu_tinh_dung_mot_lan()
    {
        // 1 LSX xuất 2 chuyến cùng ngày + phiếu lệch ngày + phiếu không có lịch
        var d = B(new[] { L("a", "2026-12-05", "26.12.001"), L("b", "2026-12-05", "26.12.001"), L("c", "2026-12-10", "26.12.002") },
            P("2026-12-05", "26.12.001", 100, cont: "AAAA1"), P("2026-12-05", "26.12.001", 200, cont: "BBBB2"), P("2026-12-09", "26.12.002", 300), P("2026-12-15", "26.12.050", 400, "KHÁCH LẺ"));
        Assert.Equal(10000, d.Kg); Assert.Equal(4, d.Done); Assert.Empty(d.Thieu);
        Assert.Equal(4000, d.Khachs.Single(k => k.Ten == "KHÁCH LẺ").TongKg);
        // 1 lịch mà 2 phiếu 2 cont khác nhau → 2 chuyến; cùng số cont → 1 chuyến
        Assert.Equal(2, B(new[] { L("a", "2026-12-05", "26.12.001") }, P("2026-12-05", "26.12.001", 100, cont: "AAAA1"), P("2026-12-05", "26.12.001", 200, cont: "BBBB2")).Done);
        var e = B(new[] { L("a", "2026-12-05", "26.12.001") }, P("2026-12-05", "26.12.001", 100, cont: "AAAA1"), P("2026-12-05", "26.12.001", 200, cont: "AAAA 1")); Assert.Equal((1, 3000.0), (e.Done, e.Kg));
    }

    [Fact]
    public void Cont_ghep_chia_kg_theo_khach_cua_tung_LSX()
    {
        var p = P("2026-12-05", "26.12.001 + 26.12.002", 100); p.Mh[0].Lsx = "26.12.001"; p.Mh.Add(new MatHang { Ten = "TÔM", Ma = "VTOM", Lsx = "26.12.002", DongList = new() { new Dong { Packing = "10kg", Kien = "300" } } });
        var d = B(new[] { L("a", "2026-12-05", "26.12.001", "AAA", cont: "g1"), L("b", "2026-12-05", "26.12.002", "BBB", cont: "g1") }, p);
        Assert.Equal(1, d.Done); Assert.Equal(new[] { ("BBB", 3000.0), ("AAA", 1000.0) }, d.Khachs.Select(k => (k.Ten, k.TongKg)));
        Assert.Equal(1, B(new[] { L("a", "2026-12-05", "26.12.001") }, P("2026-12-05", "26.12.001", 100, ma: "PTOM")).Thangs[11].Tp);   // mã P… trên phiếu = Thuận Phước
        // 2 phiếu riêng cho 2 LSX chung cont → vẫn 1 chuyến
        d = B(new[] { L("a", "2026-12-05", "26.12.001", "AAA", cont: "g1"), L("b", "2026-12-05", "26.12.002", "BBB", cont: "g1") }, P("2026-12-05", "26.12.001", 100), P("2026-12-05", "26.12.002", 300));
        Assert.Equal((1, 4000.0), (d.Done, d.Kg));
    }

    [Fact]
    public void Phieu_trong_hoac_thieu_quy_cach_thi_bao()
    {
        var d = B(new[] { L("a", "2026-12-05", "26.12.001"), L("b", "2026-12-06", "26.12.002") }, P("2026-12-05", "26.12.001", 0), P("2026-12-06", "26.12.002", 100, pack: ""));
        Assert.Equal(0, d.Kg); Assert.Equal(2, d.Thieu.Count); Assert.All(d.Thieu, c => Assert.StartsWith("phiếu", c.Thieu)); Assert.Equal(2, d.Khachs[0].Cont[11]);
    }

    [Fact]
    public void Xuat_excel_dung_so()
    {
        var d = B(new[] { L("a", "2026-12-05", "26.12.001"), L("b", "2026-12-06", "26.12.002") }, P("2026-12-05", "26.12.001", 1000));
        var f = Path.Combine(Path.GetTempPath(), Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            ThongKeNam.Export(d, f); using var wb = new XLWorkbook(f);
            Assert.Equal(new[] { "Theo tháng", "Khách hàng", "Từng chuyến" }, wb.Worksheets.Select(w => w.Name));
            var ws = wb.Worksheet(1); Assert.Equal("12/2026", ws.Cell(16, 1).GetString()); Assert.Equal(10.0, ws.Cell(16, 2).GetDouble()); Assert.Equal(10.0, ws.Cell(17, 2).GetDouble()); Assert.Equal(10.0, ws.Cell(17, 6).GetDouble());
            Assert.Equal(10000.0, wb.Worksheet(3).Cell(5, 8).GetDouble()); Assert.Equal("chưa có phiếu xuất kho", wb.Worksheet(3).Cell(6, 9).GetString());
        }
        finally { File.Delete(f); }
    }
}
