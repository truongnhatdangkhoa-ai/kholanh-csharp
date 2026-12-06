using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.339: Chờ xử lý (hàng tạm gửi) — hạ chờ không đổi số liệu, xác nhận xuất một phần cộng dồn, trả về kệ chia vị trí, hủy chờ, bỏ cảnh báo trùng.</summary>
public class ChoXuLy339Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-cho-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1", Ma2 = "VRHLBTNXXXR002630IME1";
    public ChoXuLy339Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(string name, params (string vt, string ma, string sl)[] rows)
    {
        var e = _s.Entry; var p = e.Create(name, e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count;
        return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = r.vt; a[C("Mã hàng")] = r.ma; a[C("Số lượng")] = r.sl; return a; }).ToList());
    }
    private string Cell(EntryService.PageInfo p, int row, string h) { var pg = _s.Entry.Pages().Single(x => x.Id == p.Id); return _s.Entry.LoadWithColors(pg)[row][pg.Columns.FindIndex(c => c.Header == h)]; }

    [Fact]
    public void Ha_cho_khong_doi_so_lieu_xac_nhan_mot_phan_cong_don_va_het_thi_roi_cho_339()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "50"), ("TG1.A.01.1.2", Ma2, "6"), ("TG1.A.01.1.3", "", "4"));
        var r = e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, ""), new EntryService.ChoReq(p.Id, 1, "9"), new EntryService.ChoReq(p.Id, 2, "") }, "05/12/2026");
        Assert.Equal(1, r.Rows); Assert.Equal(2, r.Skipped.Count);          // 9 > 6; dòng 3 không mã
        Assert.Equal("", Cell(p, 0, "Số lượng xuất")); Assert.Equal("50", Cell(p, 0, "Số lượng"));   // chưa trừ
        var l = e.ChoList(); Assert.Single(l); Assert.Equal(50, l[0].Item.Sl); Assert.True(l[0].Valid);
        Assert.Equal(0, e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "05/12/2026").Rows);   // hết phần chưa chờ
        var id = l[0].Item.Id;
        var x1 = e.XacNhanXuat(new[] { (id, 20.0) }, "06/12/2026");
        Assert.Equal(1, x1.Rows);
        Assert.Equal(("20", "06/12/2026", "0"), (Cell(p, 0, "Số lượng xuất"), Cell(p, 0, "Ngày xuất"), Cell(p, 0, "Số lượng còn lại")));   // 1.349: dòng 1 = phần đã xuất, dòng 2 = còn lại
        Assert.Equal(("30", ""), (Cell(p, 1, "Số lượng"), Cell(p, 1, "Số lượng xuất")));
        Assert.Equal(30, e.ChoList().Single().Item.Sl);                      // 30 còn chờ
        var x2 = e.XacNhanXuat(new[] { (id, 40.0) }, "07/12/2026");         // vượt số chờ
        Assert.Equal(0, x2.Rows); Assert.Single(x2.Skipped);
        Assert.Equal(1, e.XacNhanXuat(new[] { (id, 0.0) }, "07/12/2026").Rows);   // hết
        Assert.Equal("30", Cell(p, 1, "Số lượng xuất")); Assert.Empty(e.ChoList());
        Assert.Contains(_s.Audit.Recent(50), a => a.Action.Contains("xác nhận xuất"));
    }

    [Fact]
    public void Xac_nhan_xuat_dung_ngay_da_chon_luc_chon_dong_xuat_353()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "10"), ("TG1.A.01.1.2", Ma2, "6"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "08/12/2026");
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 1, "") }, "09/12/2026");
        var ids = e.ChoList().OrderBy(c => c.Item.Vt).Select(c => (c.Item.Id, c.Item.Sl)).ToList();
        Assert.Equal(2, e.XacNhanXuatTheoNgayChon(ids).Rows);
        Assert.Equal("08/12/2026", Cell(p, 0, "Ngày xuất")); Assert.Equal("09/12/2026", Cell(p, 1, "Ngày xuất"));
    }

    [Fact]
    public void Sua_so_luong_cho_truoc_khi_xac_nhan_354()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "50"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "05/12/2026");
        var id = e.ChoList().Single().Item.Id;
        Assert.Equal(30, e.SetChoSl(id, 30));
        Assert.Equal(30, e.ChoList().Single().Item.Sl);
        Assert.Equal("50", Cell(p, 0, "Số lượng"));            // kệ không đổi, phần chênh ở nguyên kệ cũ
        Assert.Throws<BusinessException>(() => e.SetChoSl(id, 0));
        Assert.Throws<BusinessException>(() => e.SetChoSl(id, 51));
        Assert.Equal(50, e.SetChoSl(id, 50));
        e.SetChoSl(id, 20);
        Assert.Equal(1, e.XacNhanXuatTheoNgayChon(new[] { (id, 20d) }).Rows);
        Assert.Equal("20", Cell(p, 0, "Số lượng xuất"));
    }

    [Fact]
    public void Id_khoan_cho_trung_nhau_duoc_tu_sua_va_sua_dung_dong_358()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "50"), ("TG1.A.01.1.2", Ma2, "6"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, ""), new EntryService.ChoReq(p.Id, 1, "") }, "05/12/2026");
        Assert.Equal(2, e.ChoList().Select(x => x.Item.Id).Distinct().Count());   // tạo mới không trùng
        // dữ liệu cũ: 2 khoản trùng Id (tạo cùng giây)
        var arr = new System.Text.Json.Nodes.JsonArray();
        foreach (var c in e.ChoRaw()) arr.Add(new System.Text.Json.Nodes.JsonObject { ["id"] = "c261206155020523", ["page"] = c.PageId, ["row"] = c.Row.ToString(), ["vt"] = c.Vt, ["ma"] = c.Ma, ["sl"] = c.Sl.ToString(), ["ngay"] = c.NgayHa, ["by"] = c.By, ["ghi"] = "" });
        _s.Lan.Write("nhap-lieu", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { [EntryService.ChoSheet] = arr });
        var l = e.ChoList();
        Assert.Equal(2, l.Select(x => x.Item.Id).Distinct().Count());
        var second = l.Single(x => x.Item.Row == 1).Item.Id;
        e.SetChoGhi(second, "chỉ dòng 2");
        var l2 = e.ChoList();
        Assert.Equal("chỉ dòng 2", l2.Single(x => x.Item.Row == 1).Item.Ghi);
        Assert.Equal("", l2.Single(x => x.Item.Row == 0).Item.Ghi);
        Assert.Equal(1, e.XacNhanXuatTheoNgayChon(new[] { (second, 6d) }).Rows);   // không ném lỗi trùng khóa
    }

    [Fact]
    public void Sua_ngay_xuat_khoan_cho_truoc_khi_xac_nhan_356()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "50"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "05/12/2026");
        var id = e.ChoList().Single().Item.Id;
        Assert.Equal("03/12/2026", e.SetChoNgay(id, " 3/12/2026 "));
        Assert.Equal("03/12/2026", e.ChoList().Single().Item.NgayHa);
        Assert.Throws<BusinessException>(() => e.SetChoNgay(id, "abc"));
        Assert.Throws<BusinessException>(() => e.SetChoNgay(id, DateTime.Today.AddDays(2).ToString("dd/MM/yyyy")));
        Assert.Equal("03/12/2026", e.ChoList().Single().Item.NgayHa);
        Assert.Equal(1, e.XacNhanXuatTheoNgayChon(new[] { (id, 50d) }).Rows);
        Assert.Equal("03/12/2026", Cell(p, 0, "Ngày xuất"));
    }

    [Fact]
    public void Ghi_chu_khoan_cho_luu_rieng_khong_doi_so_lieu_va_xuat_excel_340()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "50"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "05/12/2026");
        var id = e.ChoList().Single().Item.Id;
        e.SetChoGhi(id, "  gửi kho Long An  ");
        var l = e.ChoList(); Assert.Equal("gửi kho Long An", l.Single().Item.Ghi);
        Assert.Equal("50", Cell(p, 0, "Số lượng")); Assert.Equal("", Cell(p, 0, "Số lượng xuất"));
        var f = Path.Combine(_dir, "cho.xlsx"); e.ExportCho(f, l, new DateTime(2026, 12, 5));
        using var wb = new ClosedXML.Excel.XLWorkbook(f); var ws = wb.Worksheet("Cho_Xu_Ly");
        Assert.Equal("Mã hàng", ws.Cell(2, 1).GetString()); Assert.Equal(Ma1, ws.Cell(3, 1).GetString());
        Assert.Equal(50, ws.Cell(3, 3).GetDouble()); Assert.Equal("gửi kho Long An", ws.Cell(3, 7).GetString());
        Assert.Equal(50, ws.Cell(4, 3).GetDouble());
    }

    [Fact]
    public void Tra_ve_ke_chia_nhieu_vi_tri_them_dong_moi_tru_dong_cu_va_hy_cho_339()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "80"), ("TG1.A.01.1.2", Ma2, "6"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, ""), new EntryService.ChoReq(p.Id, 1, "") }, "05/12/2026");
        var id = e.ChoList().First(c => c.Item.Ma == Ma1).Item.Id;
        Assert.Throws<BusinessException>(() => e.TraVeKe(id, new[] { new EntryService.DichTra("TG1.B.02.1.1", 90) }, "06/12/2026"));
        var n = e.TraVeKe(id, new[] { new EntryService.DichTra("TG1.B.02.1.1", 30), new EntryService.DichTra("TG1.B.02.2.1", 40) }, "06/12/2026");
        Assert.Equal(2, n);
        Assert.Equal("10", Cell(p, 0, "Số lượng"));                          // 80 − 70
        Assert.Equal(("TG1.B.02.1.1", Ma1, "30"), (Cell(p, 2, "Vị trí"), Cell(p, 2, "Mã hàng"), Cell(p, 2, "Số lượng")));
        Assert.Equal(("TG1.B.02.2.1", "40"), (Cell(p, 3, "Vị trí"), Cell(p, 3, "Số lượng")));
        Assert.Contains("Trả về kệ từ TG1.A.01.1.1", Cell(p, 2, "Ghi chú"));
        Assert.Equal(10, e.ChoList().First(c => c.Item.Ma == Ma1).Item.Sl);   // phần chưa phân bổ ở lại
        // trả đúng vị trí cũ: chỉ bớt số chờ, không thêm dòng
        Assert.Equal(0, e.TraVeKe(id, new[] { new EntryService.DichTra("tg1.a.01.1.1", 10) }, "06/12/2026"));
        Assert.DoesNotContain(e.ChoList(), c => c.Item.Ma == Ma1);
        Assert.Equal(4, e.LoadWithColors(e.Pages().Single(x => x.Id == p.Id)).Count);
        Assert.Equal(1, e.HuyCho(e.ChoList().Select(c => c.Item.Id))); Assert.Empty(e.ChoList());
    }

    [Fact]
    public void Dong_cho_khong_tinh_trung_vi_tri_va_ghi_so_cho_o_bang_du_lieu_339()
    {
        var e = _s.Entry;
        var a = Page("A", ("TG1.A.01.1.1", Ma1, "50"));
        var b = Page("B", ("TG1.A.01.1.1", Ma2, "6"));
        Assert.Equal(1, e.AggregateByTemplate(KiemKeService.IsKkPage).Single().DupPositions);
        e.HaCho(new[] { new EntryService.ChoReq(a.Id, 0, "") }, "05/12/2026");
        var ag = e.AggregateByTemplate(KiemKeService.IsKkPage).Single();
        Assert.Equal(0, ag.DupPositions);
        Assert.Equal(new[] { 50.0, 0.0 }.OrderBy(x => x), ag.Cho.OrderBy(x => x));
    }

    [Fact]
    public void So_do_kho_bo_phan_hang_cho_khoi_so_dem_kiem_ke_339()
    {
        var e = _s.Entry;
        var p = Page("T", ("TG1.A.01.1.1", Ma1, "50"), ("TG1.A.01.1.2", Ma2, "6"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "20") }, "05/12/2026");
        var pg = e.Pages().Single(x => x.Id == p.Id);
        var rows = EntryService.ChoApply(pg.Columns, e.LoadWithColors(pg), e.ChoRaw());
        int sl = pg.Columns.FindIndex(c => c.Header == "Số lượng");
        Assert.Equal(2, rows.Count); Assert.Equal("30", rows[0][sl]);          // 50 − 20 chờ
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "05/12/2026");  // chờ nốt 30
        Assert.Single(EntryService.ChoApply(pg.Columns, e.LoadWithColors(pg), e.ChoRaw()));
    }
}
