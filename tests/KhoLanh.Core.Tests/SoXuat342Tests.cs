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
