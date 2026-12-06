using KhoLanh.Core.Entry;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.349: xuất một phần tự tách dòng (đã xuất khóa + còn lại mở ngay dưới), hoàn xuất không tự gộp, tách / gộp tay cho dòng cũ, khoản chờ theo dòng còn lại.</summary>
public class TuTach349Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-tach-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1", Ma2 = "VRHLBTNXXXR002630IME1";
    public TuTach349Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(params (string vt, string ma, string sl, string sx, string nx)[] rows)
    {
        var e = _s.Entry; var p = e.Create("T", e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h); var n = p.Columns.Count;
        return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = r.vt; a[C("Mã hàng")] = r.ma; a[C("Số lượng")] = r.sl; a[C("Số lượng xuất")] = r.sx; a[C("Ngày xuất")] = r.nx; return a; }).ToList());
    }
    private List<string[]> Rows(EntryService.PageInfo p) { var pg = _s.Entry.Pages().Single(x => x.Id == p.Id); return _s.Entry.LoadWithColors(pg); }
    private string Cell(EntryService.PageInfo p, int row, string h) { var pg = _s.Entry.Pages().Single(x => x.Id == p.Id); return Rows(p)[row][pg.Columns.FindIndex(c => c.Header == h)]; }

    [Fact]
    public void Xuat_mot_phan_tach_2_dong_con_lai_ngay_duoi_va_xuat_tiep_khong_tach_them_khi_het_349()
    {
        var e = _s.Entry;
        var p = Page(("TG1.A.01.2.3", Ma1, "50", "", ""), ("TG1.A.01.2.4", Ma2, "30", "", ""));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "04/12/2026");
        var id = e.ChoList().Single().Item.Id;
        Assert.Equal(1, e.XacNhanXuat(new[] { (id, 25.0) }, "04/12/2026").Rows);
        var rows = Rows(p); Assert.Equal(3, rows.Count);
        Assert.Equal("25", Cell(p, 0, "Số lượng")); Assert.Equal("25", Cell(p, 0, "Số lượng xuất")); Assert.Equal("04/12/2026", Cell(p, 0, "Ngày xuất"));
        Assert.Equal("25", Cell(p, 1, "Số lượng")); Assert.Equal("", Cell(p, 1, "Số lượng xuất")); Assert.Equal("TG1.A.01.2.3", Cell(p, 1, "Vị trí"));
        Assert.Contains("tách từ dòng 1", Cell(p, 1, "Ghi chú"));
        Assert.Equal("TG1.A.01.2.4", Cell(p, 2, "Vị trí"));            // dòng sau dịch xuống
        var cho = e.ChoList().Single(); Assert.Equal(25, cho.Item.Sl); Assert.Equal(1, cho.RowNow);   // phần còn chờ nằm ở dòng «còn lại»
        Assert.Equal(25, e.SoList().Sum(s => s.Sl)); Assert.Empty(e.SoLech());
        // xuất hết phần còn lại ngày 05/12: khóa dòng 2, không tách thêm
        Assert.Equal(1, e.XacNhanXuat(new[] { (id, 0.0) }, "05/12/2026").Rows);
        Assert.Equal(3, Rows(p).Count); Assert.Equal("25", Cell(p, 1, "Số lượng xuất")); Assert.Equal("05/12/2026", Cell(p, 1, "Ngày xuất"));
        Assert.Empty(e.SoLech());
    }

    [Fact]
    public void Xuat_du_khong_tach_va_hai_khoan_cho_cung_dong_khong_loi_349()
    {
        var e = _s.Entry;
        var p = Page(("TG1.A.01.2.3", Ma1, "50", "", ""));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "20") }, "04/12/2026"); e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "10") }, "04/12/2026");
        var l = e.ChoList(); Assert.Equal(2, l.Count);
        var r = e.XacNhanXuat(l.Select(x => (x.Item.Id, 0.0)), "05/12/2026");
        Assert.Equal(2, r.Rows); Assert.Equal(2, Rows(p).Count);
        Assert.Equal("30", Cell(p, 0, "Số lượng xuất")); Assert.Equal("30", Cell(p, 0, "Số lượng")); Assert.Equal("20", Cell(p, 1, "Số lượng"));
        Assert.Empty(e.SoLech());
        var q = Page(("TG1.A.01.2.5", Ma2, "10", "", ""));
        e.HaCho(new[] { new EntryService.ChoReq(q.Id, 0, "") }, "04/12/2026");
        e.XacNhanXuat(e.ChoList().Where(c => c.Item.PageId == q.Id).Select(c => (c.Item.Id, 0.0)), "05/12/2026");
        Assert.Single(Rows(q)); Assert.Equal("10", Cell(q, 0, "Số lượng xuất"));   // xuất đủ: không tách
    }

    [Fact]
    public void Hoan_xuat_khong_tu_gop_va_tru_dung_ngay_xuat_cua_dong_349()
    {
        var e = _s.Entry;
        var p = Page(("TG1.A.01.2.3", Ma1, "50", "", ""));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "04/12/2026");
        var id = e.ChoList().Single().Item.Id;
        e.XacNhanXuat(new[] { (id, 25.0) }, "04/12/2026");
        e.XacNhanXuat(new[] { (id, 10.0) }, "05/12/2026");           // dòng 2 (25) tách tiếp: 10 xuất + 15 còn
        var rows = Rows(p); Assert.Equal(3, rows.Count);
        Assert.Equal(("10", "10", "05/12/2026"), (Cell(p, 1, "Số lượng"), Cell(p, 1, "Số lượng xuất"), Cell(p, 1, "Ngày xuất")));
        Assert.Equal(1, e.HoanXuat(new[] { (p.Id, 0) }, "nhập nhầm"));   // hoàn dòng 04/12
        Assert.Equal(3, Rows(p).Count);                                   // không tự gộp
        Assert.Equal("", Cell(p, 0, "Số lượng xuất")); Assert.Equal("25", Cell(p, 0, "Số lượng"));
        var so = e.SoList(); Assert.Equal(10, so.Sum(s => s.Sl)); 
        Assert.Equal(0, so.Where(s => s.Ngay == "04/12/2026").Sum(s => s.Sl)); Assert.Equal(10, so.Where(s => s.Ngay == "05/12/2026").Sum(s => s.Sl));   // trừ đúng ngày 04/12
        Assert.Empty(e.SoLech());
    }

    [Fact]
    public void Tach_tay_dong_cu_con_hang_roi_gop_lai_ve_nhu_cu_349()
    {
        var e = _s.Entry;
        var p = Page(("TG1.A.01.2.3", Ma1, "2120", "960", "05/12/2026"), ("TG1.A.01.2.4", Ma2, "30", "", ""));
        var r = e.TachConLai(new[] { (p.Id, 0), (p.Id, 1) });
        Assert.Equal(1, r.Rows); Assert.Single(r.Skipped);               // dòng 2 chưa xuất
        Assert.Equal(3, Rows(p).Count);
        Assert.Equal(("960", "960", "05/12/2026"), (Cell(p, 0, "Số lượng"), Cell(p, 0, "Số lượng xuất"), Cell(p, 0, "Ngày xuất")));
        Assert.Equal(("1160", ""), (Cell(p, 1, "Số lượng"), Cell(p, 1, "Số lượng xuất")));
        Assert.Equal(0, e.TachConLai(new[] { (p.Id, 0) }).Rows);          // đã xuất hết: không tách tiếp
        var g = e.GopTach(new[] { (p.Id, 1) });
        Assert.Equal(1, g.Rows); Assert.Equal(2, Rows(p).Count);
        Assert.Equal(("2120", "960"), (Cell(p, 0, "Số lượng"), Cell(p, 0, "Số lượng xuất")));
        Assert.Equal(0, e.GopTach(new[] { (p.Id, 1) }).Rows);             // dòng 2 khác mã / không phải «còn lại»
    }
}
