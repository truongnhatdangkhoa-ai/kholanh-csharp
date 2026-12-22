using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.472 — số RO lưu ngầm còn nguyên qua Lưu / đọc lại / gộp / tách trang; dòng trống chỉ còn RO thì bỏ.</summary>
public sealed class ChongTrungLuu472Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kl-ct472-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public ChongTrungLuu472Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(string name, params (string Vt, string Ma, string Sl, string An)[] rows)
    {
        var e = _s.Entry; var p = e.Create(name, e.Templates().First(x => x.Id == "kiem-ke")); var n = p.Columns.Count;
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = r.Vt; a[C("Mã hàng")] = r.Ma; a[C("Số lượng")] = r.Sl; a[n] = r.An; return a; }).ToList());
    }

    [Fact]
    public void Ro_Con_Qua_Luu_Gop_Tach()
    {
        var e = _s.Entry; var ro = CellColors.SetRo("c1:y", "5RO-010001", "M1");
        var a = Page("A", ("TG1.A.01.1.1", "M1", "50", ro), ("", "", "", ro.Replace("c1:y", "").Trim(',')));
        var b = Page("B", ("TG1.A.01.2.1", "M2", "5", ""));
        Assert.Equal(1, a.Rows);                                   // dòng trống chỉ còn RO → không tính
        var x = Assert.Single(ChongTrung.OtherPages(e, b.Id));
        Assert.Equal(("A", "5RO-010001", 50d, 50d), (x.Page, x.Ro, x.Sl, x.Con));
        var g = e.Merge(new[] { a, b }, "Gộp");
        Assert.Contains("c1:y", e.LoadWithColors(g)[0][^1]);
        Assert.Equal("5RO-010001", ChongTrung.RowsOf("", g.Columns, e.LoadWithColors(g))[0].Ro);
        Assert.Equal(2, ChongTrung.OtherPages(e, null).Count);     // trang gộp + trang gốc → không tính đôi
        var t = e.Split(g);
        Assert.Equal("5RO-010001", ChongTrung.RowsOf("", t[0].Columns, e.LoadWithColors(t[0]))[0].Ro);
    }
}
