using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.342: sổ lịch sử xuất kiểm kê — xác nhận xuất ghi sổ, nạp số xuất cũ, hoàn xuất triệt tiêu, tồn theo ngày.</summary>
public class SoXuat342Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-so-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1", Ma2 = "VRHLBTNXXXR002630IME1";
    public SoXuat342Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(params (string vt, string ma, string sl)[] rows)
    {
        var e = _s.Entry; var p = e.Create("T", e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count;
        return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = r.vt; a[C("Mã hàng")] = r.ma; a[C("Số lượng")] = r.sl; return a; }).ToList());
    }
    private (string Xuat, string ConLai) Ton(string day)
    {
        var a = _s.Entry.AggregateByTemplate(KiemKeService.IsKkPage).Single();
        var r = TonKk.AsOf(a.Columns, a.Rows, a.Origin, _s.Entry.SoList(), DateTime.ParseExact(day, "dd/MM/yyyy", null));
        var x = EntryRules.XuatQtyCol(a.Columns); var c = a.Columns.FindIndex(z => z.Header == "Số lượng còn lại");
        // 1.349: xuất một phần tách dòng → cộng mọi dòng cùng mã (Ma1)
        var m = EntryRules.XuatQtyCol(a.Columns) >= 0 ? XuatKk.MaCol(a.Columns) : 0; var mine = r.Rows.Where(z => z[m] == Ma1).ToList();
        double S(int col) => mine.Sum(z => double.TryParse(z[col], out var v) ? v : 0);
        return (S(x) > 0 ? S(x).ToString("0.##") : "", S(c).ToString("0.##"));
    }

    [Fact]
    public void Xac_nhan_xuat_ghi_so_nap_so_xuat_cu_truoc_va_ton_theo_ngay_342()
    {
        var e = _s.Entry; var p = Page(("TG1.A.01.1.1", Ma1, "50"), ("TG1.A.01.1.2", Ma2, "6"));
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "20") }, "02/12/2026");           // số xuất CŨ — chưa có trong sổ
        Assert.Empty(e.SoList());
        Assert.Equal(("20", "30"), Ton("03/12/2026"));                                         // chưa nạp: tạm tính theo Ngày xuất trên trang
        Assert.Equal(("", "50"), Ton("01/12/2026"));
        Assert.Single(e.SoLech());
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 1, "10") }, "03/12/2026");   // 1.349: xuất 20 đã tách → phần còn lại là dòng 2
        e.XacNhanXuat(new[] { (e.ChoList().Single().Item.Id, 0.0) }, "04/12/2026");
        var so = e.SoList().OrderBy(x => x.Ngay).ToList();
        Assert.Equal(2, so.Count);
        Assert.Equal((20.0, "02/12/2026", EntryService.NguonNapCu), (so[0].Sl, so[0].Ngay, so[0].Nguon));   // nạp số cũ TRƯỚC khi ngày bị ghi đè
        Assert.Equal((10.0, "04/12/2026", EntryService.NguonXacNhan), (so[1].Sl, so[1].Ngay, so[1].Nguon));
        Assert.Empty(e.SoLech());
        Assert.Equal(("", "50"), Ton("01/12/2026"));
        Assert.Equal(("20", "30"), Ton("03/12/2026"));                                         // xuất ngày 04 chưa trừ
        Assert.Equal(("30", "20"), Ton("04/12/2026"));
    }

    [Fact]
    public void Hoan_xuat_triet_tieu_lan_xuat_goc_o_moi_ngay_va_doi_chieu_sua_tay_342()
    {
        var e = _s.Entry; var p = Page(("TG1.A.01.1.1", Ma1, "50"));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "") }, "03/12/2026");
        var id = e.ChoList().Single().Item.Id;
        e.XacNhanXuat(new[] { (id, 20.0) }, "03/12/2026"); e.XacNhanXuat(new[] { (id, 0.0) }, "05/12/2026");
        Assert.Equal(("20", "30"), Ton("04/12/2026")); Assert.Equal(("50", "0"), Ton("05/12/2026"));
        e.HoanXuat(new[] { (p.Id, 0), (p.Id, 1) }, "nhập nhầm");   // 1.349: lần xuất 20 đã tách → hoàn cả 2 dòng đã xuất
        Assert.Equal(0, e.SoList().Sum(x => x.Sl));
        Assert.Contains(e.SoList(), x => x.Nguon == EntryService.NguonHoan && x.Sl < 0);
        Assert.Equal(("", "50"), Ton("05/12/2026")); Assert.Equal(("", "50"), Ton("03/12/2026"));
        Assert.Empty(e.SoLech());
        // sửa tay cột «Số lượng xuất» ngoài sổ → đối chiếu thấy lệch, đồng bộ ghi điều chỉnh
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "7") }, "06/12/2026");
        var l = e.SoLech(); Assert.Single(l); Assert.Equal((7.0, 0.0), (l[0].Xuat, l[0].So));
        Assert.Equal(1, e.SoDongBo()); Assert.Empty(e.SoLech()); Assert.Equal(0, e.SoDongBo());
        Assert.Equal(("7", "43"), Ton("06/12/2026")); Assert.Equal(("", "50"), Ton("05/12/2026"));
    }
}

/// <summary>1.349: Đối chiếu kiểm kê lấy số CÒN LẠI theo Tồn kiểm kê (sổ xuất đến hôm nay).</summary>
public class DoiChieuTonKk349Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-dc349-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public DoiChieuTonKk349Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Doi_chieu_theo_ton_kiem_ke_hoan_xuat_va_xuat_ngay_sau_khong_tru_349()
    {
        var e = _s.Entry; var p = e.Create("T", e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count;
        string[] Row(string vt, string ma, string sl) { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = vt; a[C("Mã hàng")] = ma; a[C("Số lượng")] = sl; return a; }
        p = e.Save(p, p.Columns, new List<string[]> { Row("TG1.A.01.1.1", "VRHLBTNXECR003140IME1", "50"), Row("TG1.A.01.1.2", "VRHLBTNXXXR002630IME1", "40") });
        var hqua = DateTime.Today.AddDays(-1).ToString("dd/MM/yyyy"); var mai = DateTime.Today.AddDays(1).ToString("dd/MM/yyyy");
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "20"), new EntryService.XuatItem(p.Id, 1, "15") }, hqua);
        e.SoDongBo();
        var kk = _s.KiemKe; kk.Load(); kk.SetChosen(new[] { p.Id }, false);
        Assert.Equal(30 + 25, kk.Lines.Sum(l => l.Kien));
        e.HoanXuat(new[] { (p.Id, 0) }, "nhập nhầm");                                          // dòng 1: hoàn → tồn đủ 50
        kk.Load();
        Assert.Equal(50 + 25, kk.Lines.Sum(l => l.Kien));
        var s0 = e.SoList().Sum(x => x.Sl);
        // xuất ghi ngày MAI (sổ) → hôm nay chưa trừ
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "10") }, mai); e.SoDongBo();
        kk.Load();
        Assert.Equal(50 + 25, kk.Lines.Sum(l => l.Kien));
    }

    [Fact]
    public void Luon_lay_tat_ca_trang_va_doi_chieu_theo_ngay_ton_chon_350()
    {
        var e = _s.Entry; var p = e.Create("T", e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count;
        string[] Row(string vt, string ma, string sl) { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = vt; a[C("Mã hàng")] = ma; a[C("Số lượng")] = sl; return a; }
        p = e.Save(p, p.Columns, new List<string[]> { Row("TG1.A.01.1.1", "VRHLBTNXECR003140IME1", "50") });
        var hqua = DateTime.Today.AddDays(-1); var mai = DateTime.Today.AddDays(1);
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "20") }, mai.ToString("dd/MM/yyyy")); e.SoDongBo();
        var kk = _s.KiemKe; kk.Load();                              // không chọn trang → vẫn lấy tất cả
        Assert.Equal(50, kk.Lines.Sum(l => l.Kien));
        kk.SetTonNgay(mai); Assert.Equal(30, kk.Lines.Sum(l => l.Kien));
        kk.SetTonNgay(hqua); Assert.Equal(50, kk.Lines.Sum(l => l.Kien));
        kk.SetTonNgay(null); Assert.Equal(DateTime.Today, kk.TonNgay); Assert.Equal(50, kk.Lines.Sum(l => l.Kien));
        kk.SetTonNgay(mai); kk.Load(); Assert.Equal(30, kk.Lines.Sum(l => l.Kien));   // đổi ngày giữ qua lần tải lại
    }
}
