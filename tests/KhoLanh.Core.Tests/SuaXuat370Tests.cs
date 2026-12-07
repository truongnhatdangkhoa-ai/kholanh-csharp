using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.370: sửa SL xuất / Ngày xuất ở tab Đã xuất — kiểm xung đột, sổ xuất điều chỉnh, tồn theo ngày, hoàn xuất sau khi sửa.</summary>
public class SuaXuat370Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-sua-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1";
    public SuaXuat370Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(string sl)
    {
        var e = _s.Entry; var p = e.Create("T", e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count; var a = new string[n + 1]; Array.Fill(a, "");
        a[C("Vị trí")] = "TG1.A.01.1.1"; a[C("Mã hàng")] = Ma1; a[C("Số lượng")] = sl;
        return e.Save(p, p.Columns, new List<string[]> { a });
    }
    private double Xuat(string day)
    {
        var a = _s.Entry.AggregateByTemplate(KiemKeService.IsKkPage).Single();
        var r = TonKk.AsOf(a.Columns, a.Rows, a.Origin, _s.Entry.SoList(), DateTime.ParseExact(day, "dd/MM/yyyy", null));
        var x = EntryRules.XuatQtyCol(a.Columns);
        return r.Rows.Sum(z => double.TryParse(z[x], out var v) ? v : 0);
    }
    private (string Sl, string Ngay) Row(EntryService.PageInfo p, int i)
    {
        var q = _s.Entry.Pages(false).Single(z => z.Id == p.Id); var r = _s.Entry.LoadForRead(q)[i];
        return (r[EntryRules.XuatQtyCol(q.Columns)], r[XuatKk.NgayCol(q.Columns)]);
    }

    [Fact]
    public void Sua_so_luong_va_ngay_xuat_ghi_so_dieu_chinh_ton_theo_ngay_dung_370()
    {
        var e = _s.Entry; var p = Page("50");
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "20") }, "02/12/2026");   // dòng 0 = 20 đã xuất, dòng 1 = 30 còn lại
        Assert.Equal(20, Xuat("03/12/2026"));
        var r = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "20", "02/12/2026", "15", "03/12/2026") }, "gõ nhầm");
        Assert.Equal(1, r.Rows); Assert.Empty(r.Conflicts);
        Assert.Equal(("15", "03/12/2026"), Row(p, 0));
        Assert.Empty(e.SoLech());                                                         // sổ khớp trang
        Assert.Equal(0, Xuat("02/12/2026"));                                              // ngày 02 không còn xuất
        Assert.Equal(15, Xuat("03/12/2026"));
        // hoàn xuất sau khi sửa vẫn triệt tiêu đúng
        e.HoanXuat(new[] { (p.Id, 0) }, "thử");
        Assert.Empty(e.SoLech());
        Assert.Equal(0, Xuat("07/12/2026"));
    }

    [Fact]
    public void Xung_dot_gia_tri_cu_vuot_so_luong_ngay_tuong_lai_thieu_ly_do_370()
    {
        var e = _s.Entry; var p = Page("50");
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "20") }, "02/12/2026");
        Assert.Throws<BusinessException>(() => e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "20", "02/12/2026", "10", "02/12/2026") }, " "));
        var old = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "18", "02/12/2026", "10", "02/12/2026") }, "x");      // giá trị cũ không còn đúng
        Assert.Equal(0, old.Rows); Assert.Single(old.Conflicts);
        var over = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "20", "02/12/2026", "21", "02/12/2026") }, "x");    // vượt Số lượng của dòng (20)
        Assert.Equal(0, over.Rows); Assert.Single(over.Conflicts);
        var fut = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "20", "02/12/2026", "20", DateTime.Today.AddDays(2).ToString("dd/MM/yyyy")) }, "x");
        Assert.Equal(0, fut.Rows); Assert.Single(fut.Conflicts);
        var zero = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "20", "02/12/2026", "0", "02/12/2026") }, "x");
        Assert.Equal(0, zero.Rows); Assert.Single(zero.Conflicts);
        Assert.Equal(("20", "02/12/2026"), Row(p, 0));                                   // không có gì bị ghi
        // dòng 1 chưa xuất → không sửa được
        var no = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 1, "", "", "5", "02/12/2026") }, "x");
        Assert.Equal(0, no.Rows); Assert.Single(no.Conflicts);
    }

    [Fact]
    public void Khong_nang_so_xuat_vuot_phan_dang_cho_xu_ly_370()
    {
        var e = _s.Entry; var p = Page("50");
        e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "20") }, "02/12/2026");
        // dòng 0 đã xuất 20 / 20 → không còn chỗ chờ; nới sức chứa bằng cách giảm rồi hạ chờ phần trống cùng dòng
        Assert.Equal(1, e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "20", "02/12/2026", "10", "02/12/2026") }, "giảm").Rows);
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "8") }, "03/12/2026");           // chờ 8 trên dòng 0 (còn 20 − 10 = 10)
        var r = e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "10", "02/12/2026", "13", "02/12/2026") }, "tăng");   // 13 + 8 > 20
        Assert.Equal(0, r.Rows); Assert.Single(r.Conflicts);
        Assert.Equal(1, e.SuaXuat(new[] { new EntryService.XuatEdit(p.Id, 0, "10", "02/12/2026", "12", "02/12/2026") }, "tăng").Rows);   // 12 + 8 = 20
        Assert.Empty(e.SoLech());
    }
}
