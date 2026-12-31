using ClosedXML.Excel;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.DoiChieu.DcxEngine;

namespace KhoLanh.Core.Tests;

/// <summary>1.509: Đối chiếu hàng ngày › Liên kết file có mục Xuất kiểm — app ghi thẳng vào file Excel như 2 file Kho.</summary>
public class LienKetXuatKiem509Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-xk509-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string MA = "SPA00000000000000000A", MB = "SPB00000000000000000B", MC = "SPC00000000000000000C", MD = "SPD00000000000000000D";

    public LienKetXuatKiem509Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
        _s.DoiChieu.Load();
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static XuatKiem.Group G(int day, string ma, double sl, double tl, string hd = "26.10.044") =>
        new() { Ngay = $"2026-12-{day:00}", Ma = ma, Ten = "Tôm " + ma[..3], Sl = sl, Tlg = tl, Net = sl * tl, Size = "31/40", Hopdong = hd, NDong = 1 };
    private static XuatKiem.Result R(params XuatKiem.Group[] g) => new() { Ok = true, Groups = g.ToList(), NRows = g.Length, NKiem = g.Length };
    private string RutGon(string name, params XuatKiem.Group[] g) { var p = Path.Combine(_dir, name); XuatKiem.Export(R(g), p); return p; }
    private static List<(string, int)> All(DoiChieuService.Goc g) => g.Plan.Days.Where(d => d.Kiem.Actionable).Select(d => (d.Ngay, 3)).ToList();

    /// <summary>File kiểu 2 file Kho: có dòng tổng từng ngày.</summary>
    private string KhoFile(string name, params (int day, string ma, double sl, double tl)[] rows)
    {
        var path = Path.Combine(_dir, name); using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Sheet");
        var heads = new[] { "Ngày", "Mã hàng", "Tên hàng", "Số lượng", "Trọng lượng", "Net" }; for (var i = 0; i < 6; i++) ws.Cell(1, i + 1).Value = heads[i];
        var r = 2;
        foreach (var d in rows.GroupBy(x => x.day))
        {
            var f = r;
            foreach (var x in d) { ws.Cell(r, 1).Value = new DateTime(2026, 12, x.day); ws.Cell(r, 2).Value = x.ma; ws.Cell(r, 3).Value = "Tôm"; ws.Cell(r, 4).Value = x.sl; ws.Cell(r, 5).Value = x.tl; ws.Cell(r, 6).Value = x.sl * x.tl; r++; }
            ws.Cell(r, 1).Value = new DateTime(2026, 12, d.Key); ws.Cell(r, 4).FormulaA1 = $"SUM(D{f}:D{r - 1})"; ws.Cell(r, 6).FormulaA1 = $"SUM(F{f}:F{r - 1})"; r++;
        }
        wb.SaveAs(path, new SaveOptions { EvaluateFormulasBeforeSaving = true }); return path;
    }

    [Fact]
    public void Lien_ket_file_rut_gon_ghi_ngay_moi_dau_giua_cuoi_dong_Tong_van_dung_va_hoan_tac()
    {
        var dc = _s.DoiChieu; var p = RutGon("XK.T12.xlsx", G(5, MA, 10, 2), G(9, MB, 4, 3));
        dc.LinkFile("kho3", p);
        Assert.Empty(dc.Needs); Assert.True(dc.IsLinked(dc.P3), dc.P3.LinkErr);
        Assert.Empty(dc.P3.Kho!.Res.Errors); Assert.Empty(dc.P3.Kho.Res.NoCode); Assert.Equal(2, dc.P3.Kho.Res.Rows.Count);

        var g = dc.PlanKiem(R(G(3, MC, 1, 5), G(5, MA, 12, 2), G(5, MD, 6, 1), G(7, MC, 2, 5), G(9, MB, 4, 3), G(20, MD, 3, 1, "ISHI")), "goc.xlsx");
        Assert.Equal(new[] { "moi", "khac", "moi", "giong", "moi" }, g.Plan.Days.Select(d => d.Kiem.State));
        dc.ApplyGoc(g, All(g), false);

        void Check(string path, params (int day, string ma, double sl)[] want)
        {
            using var wb = new XLWorkbook(new MemoryStream(File.ReadAllBytes(path))); var ws = wb.Worksheet(1); wb.RecalculateAllFormulas();
            var n = want.Length;
            for (var i = 0; i < n; i++)
            {
                Assert.Equal(new DateTime(2026, 12, want[i].day), ws.Cell(i + 2, 1).GetDateTime());
                Assert.Equal(want[i].ma, ws.Cell(i + 2, 2).GetString()); Assert.Equal(want[i].sl, ws.Cell(i + 2, 5).GetDouble());
            }
            Assert.Equal("Tổng", ws.Cell(n + 2, 1).GetString());                      // chỉ 1 dòng Tổng cuối, không chèn dòng tổng ngày
            Assert.Equal(want.Sum(x => x.sl), ws.Cell(n + 2, 5).GetDouble());           // vùng cộng ôm cả dòng mới ở đầu / cuối
            Assert.Equal(Enumerable.Range(2, n).Sum(r => ws.Cell(r, 6).GetDouble()), ws.Cell(n + 2, 6).GetDouble(), 6);
            Assert.Equal($"A1:H{n + 1}", ws.AutoFilter.Range.RangeAddress.ToString());
        }
        Check(p, (3, MC, 1), (5, MA, 12), (5, MD, 6), (7, MC, 2), (9, MB, 4), (20, MD, 3));
        using (var wb = new XLWorkbook(new MemoryStream(File.ReadAllBytes(p)))) { var ws = wb.Worksheet(1); Assert.Equal("31/40", ws.Cell(7, 7).GetString()); Assert.Equal("ISHI", ws.Cell(7, 8).GetString()); }
        Assert.All(dc.PlanKiem(R(G(3, MC, 1, 5), G(5, MA, 12, 2), G(5, MD, 6, 1)), "goc.xlsx").Plan.Days, d => Assert.Equal("giong", d.Kiem.State));   // nạp lại không ghi trùng
        Assert.Contains(Directory.GetFiles(dc.BackupDir), f => Path.GetFileName(f).StartsWith("kho3_"));
        dc.UndoLog(dc.St.Log[^1].Id);
        Check(p, (5, MA, 10), (9, MB, 4));
    }

    [Fact]
    public void File_co_dong_tong_ngay_thi_them_ngay_moi_kem_dong_tong()
    {
        var dc = _s.DoiChieu; dc.LinkFile("kho3", KhoFile("XK.xlsx", (5, MA, 10, 2)));
        var g = dc.PlanKiem(R(G(6, MB, 4, 3)), "goc.xlsx"); dc.ApplyGoc(g, All(g), false);
        Assert.Contains(dc.P3.Kho!.Res.Totals, t => t.Ngay == "2026-12-06" && t.Sl == 4 && t.Net == 12);
    }

    [Fact]
    public void Cot_ten_la_da_chon_tay_van_ghi_dung_cot()
    {
        var p = Path.Combine(_dir, "la.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("S"); var h = new[] { "Ngày", "Mã hàng", "Kiểm ra", "Net", "Hợp đồng" }; for (var i = 0; i < 5; i++) ws.Cell(1, i + 1).Value = h[i];
            ws.Cell(2, 1).Value = new DateTime(2026, 12, 5); ws.Cell(2, 2).Value = MA; ws.Cell(2, 3).Value = 10; ws.Cell(2, 4).Value = 20; wb.SaveAs(p);
        }
        var dc = _s.DoiChieu; dc.LinkFile("kho3", p);
        var need = Assert.Single(dc.Needs); dc.AnswerNeed(need, new() { ["sl"] = 2 }, null);
        Assert.True(dc.IsLinked(dc.P3));
        var g = dc.PlanKiem(R(G(6, MB, 4, 3, "HD1")), "goc.xlsx"); dc.ApplyGoc(g, All(g), false);
        using var w2 = new XLWorkbook(new MemoryStream(File.ReadAllBytes(p))); var s = w2.Worksheet(1);
        Assert.Equal((MB, 4d, 12d, "HD1"), (s.Cell(3, 2).GetString(), s.Cell(3, 3).GetDouble(), s.Cell(3, 4).GetDouble(), s.Cell(3, 5).GetString()));
    }

    [Fact]
    public void Ma_da_chuyen_sang_file_Kho_khong_ghi_lai_va_sai_thang_thi_chan()
    {
        var dc = _s.DoiChieu;
        dc.LinkFile("kho1", KhoFile("tt.xlsx", (5, MD, 1, 1))); dc.LinkFile("kho3", RutGon("XK.xlsx", G(5, MA, 10, 2)));
        dc.ChuyenXuatKiem(1, new[] { G(6, MB, 4, 3) });
        var g = dc.PlanKiem(R(G(6, MB, 4, 3), G(6, MC, 2, 3)), "goc.xlsx");
        Assert.Equal((1, 1), (g.DaChuyen, g.NKiem)); Assert.Equal(MC, Assert.Single(g.Plan.Days.Single().Kiem.AddOps).Ma);
        Assert.Throws<BusinessException>(() => dc.PlanKiem(R(G(6, MB, 4, 3)), "goc.xlsx"));
        var t11 = G(6, MC, 1, 1); t11.Ngay = "2026-11-06";
        Assert.Contains("Nạp nhầm file", Assert.Throws<BusinessException>(() => dc.PlanKiem(R(t11), "goc.xlsx")).Message);
        dc.Unlink("kho3"); Assert.Throws<BusinessException>(() => dc.PlanKiem(R(G(6, MC, 2, 3)), "goc.xlsx"));
    }

    [Fact]
    public void Nap_file_goc_chung_ghi_ca_ba_file_chua_lien_ket_Xuat_kiem_thi_nhu_cu()
    {
        var dc = _s.DoiChieu; dc.LinkFile("kho1", KhoFile("tt.xlsx", (5, MA, 1, 1))); dc.LinkFile("kho2", KhoFile("rd.xlsx", (5, MB, 1, 1)));
        var p = Path.Combine(_dir, "goc.xlsx");
        using (var wb = new XLWorkbook())
        {
            var ws = wb.AddWorksheet("S"); var h = new[] { "Ngày chứng từ", "Mã hàng", "Tên hàng", "Số lượng", "Net", "Loại chứng từ", "Hợp đồng" }; for (var i = 0; i < h.Length; i++) ws.Cell(1, i + 1).Value = h[i];
            var r = 2;
            foreach (var (ma, sl, loai) in new[] { (MA, 2d, "Xuất thay bao bì"), (MB, 3d, "Xuất xả"), (MC, 4d, "Xuất kiểm hàng"), (MC, 5d, "Xuất kiểm hàng") })
            { ws.Cell(r, 1).Value = new DateTime(2026, 12, 6); ws.Cell(r, 2).Value = ma; ws.Cell(r, 3).Value = "Tôm"; ws.Cell(r, 4).Value = sl; ws.Cell(r, 5).Value = sl * 2; ws.Cell(r, 6).Value = loai; ws.Cell(r, 7).Value = "26.1.1-05/09"; r++; }
            wb.SaveAs(p);
        }
        var g0 = dc.ReadGoc(p); Assert.False(g0.CoKiem); Assert.Equal(2, g0.Plan.NMoi);
        dc.LinkFile("kho3", RutGon("XK.xlsx", G(5, MA, 10, 2)));
        var g = dc.ReadGoc(p); Assert.True(g.CoKiem); Assert.Equal("", g.KiemLoi); Assert.Equal(3, g.Plan.NMoi);
        dc.ApplyGoc(g, new[] { ("2026-12-06", 1), ("2026-12-06", 2), ("2026-12-06", 3) }, false);
        Assert.Equal(9, dc.Movable(dc.P3, "2026-12-06", MC)); Assert.Equal(2, dc.Movable(dc.P1, "2026-12-06", MA)); Assert.Equal(3, dc.Movable(dc.P2, "2026-12-06", MB));
        Assert.DoesNotContain(dc.Pairs, x => x.Id == 3);     // không đối chiếu Xưởng
    }

    [Fact]
    public void Doi_ten_hang_ghi_vao_file_du_so_luong_giong_va_hoan_tac_521()
    {
        var dc = _s.DoiChieu; var p = RutGon("XK.xlsx", G(5, MA, 10, 2), G(6, MA, 3, 2), G(9, MB, 4, 3)); dc.LinkFile("kho3", p);
        string[] Ten() { using var wb = new XLWorkbook(new MemoryStream(File.ReadAllBytes(p))); var ws = wb.Worksheet(1); return new[] { 2, 3, 4 }.Select(r => ws.Cell(r, 3).GetString()).ToArray(); }
        var cu = Ten();
        (string, string)? Moi(string ngay, string ma) => ma == MA && ngay != "2026-12-06" ? ("Tôm TCT vỏ (An An), 19", "DS") : null;
        Assert.Equal("giong", dc.PlanKiem(R(G(5, MA, 10, 2)), "goc.xlsx").Plan.Days.Single().Kiem.State);   // so số lượng thì không có gì để ghi
        var doi = dc.TenKhacKiem(Moi); var x = Assert.Single(doi); Assert.Equal((cu[0], "Tôm TCT vỏ (An An), 19"), (x.Cu, x.Moi)); Assert.Equal(cu, Ten());
        dc.GhiTenKiem(doi);
        Assert.Equal(new[] { "Tôm TCT vỏ (An An), 19", cu[1], cu[2] }, Ten());
        Assert.Empty(dc.TenKhacKiem(Moi)); Assert.Equal(17, dc.P3.Kho!.Res.Rows.Sum(r => r.Sl));
        dc.UndoLog(dc.St.Log[^1].Id); Assert.Equal(cu, Ten());
        dc.Unlink("kho3"); Assert.Throws<BusinessException>(() => dc.TenKhacKiem(Moi));
    }

    [Fact]
    public void Xem_danh_sach_file_da_lien_ket_528()
    {
        var dc = _s.DoiChieu; Assert.Null(dc.KiemDaGhi());
        dc.LinkFile("kho3", RutGon("XK.xlsx", G(5, MA, 10, 2), G(9, MB, 4, 3, "ISHI")));
        var r = dc.KiemDaGhi()!;
        Assert.Equal(new[] { ("2026-12-05", MA, 10d, 20d, "31/40", "26.10.044"), ("2026-12-09", MB, 4d, 12d, "31/40", "ISHI") }, r.Groups.Select(g => (g.Ngay, g.Ma, g.Sl, g.Net, g.Size, g.Hopdong)));
        Assert.Equal((14d, 32d, 2d), (r.TotSl, r.TotNet, r.Groups[0].Tlg)); Assert.Empty(r.Warn);
        dc.Unlink("kho3"); Assert.Null(dc.KiemDaGhi());
    }
}
