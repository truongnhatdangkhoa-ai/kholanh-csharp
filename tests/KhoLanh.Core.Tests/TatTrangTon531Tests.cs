using System.Text.Json.Nodes;
using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.PhoneSync;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.531: cột «Tồn» ở Danh sách trang — tắt trang thì bỏ khỏi Tồn kiểm kê (PC + điện thoại), chỗ khác vẫn tính.</summary>
public class TatTrangTon531Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-ton531-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1", Ma2 = "VRHLBTNXXXR002630IME1";
    public TatTrangTon531Tests()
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
        return e.Save(p, p.Columns, rows.Select(r =>
        {
            var a = new string[p.Columns.Count + 1]; Array.Fill(a, "");
            a[C("Vị trí")] = r.vt; a[C("Mã hàng")] = r.ma; a[C("Trọng lượng")] = "10"; a[C("Số lượng")] = r.sl;
            return a;
        }).ToList());
    }
    private EntryService.PageInfo P(string id) => _s.Entry.Pages().Single(p => p.Id == id);

    [Fact]
    public void Mac_dinh_mo_tat_duoc_giu_khi_luu_trang_va_doi_ten()
    {
        var a = Page("Kho 2 E", ("TG1.H.02.1", Ma1, "48")); var b = Page("Kho 2 F", ("TG1.H.01.2", Ma2, "60"));
        Assert.All(_s.Entry.Pages(), p => Assert.False(p.TonTat));
        var sua = P(a.Id).UpdatedAt;
        Assert.Equal(1, _s.KiemKe.SetTon(new[] { a.Id }, false));
        Assert.Equal(0, _s.KiemKe.SetTon(new[] { a.Id }, false));   // tắt rồi → không ghi lại
        Assert.True(P(a.Id).TonTat); Assert.False(P(b.Id).TonTat); Assert.Equal(sua, P(a.Id).UpdatedAt);
        _s.Entry.Save(a, a.Columns, _s.Entry.LoadWithColors(a).Select(r => (IReadOnlyList<string>)r).ToList());   // «a» đọc từ trước khi tắt
        _s.Entry.Rename(a.Id, "Kho 2 E mới");
        Assert.True(P(a.Id).TonTat);
        _s.KiemKe.SetTon(new[] { a.Id }, true);
        Assert.False(P(a.Id).TonTat);
    }

    [Fact]
    public void Dien_thoai_bo_trang_tat_con_doi_chieu_va_bang_du_lieu_van_tinh()
    {
        var a = Page("Kho 2 E", ("TG1.H.02.1", Ma1, "48")); Page("Kho 2 F", ("TG1.H.01.2", Ma2, "60"));
        _s.KiemKe.SetTon(new[] { a.Id }, false);
        var ps = new PhoneSyncService(_s, new PhoneWebApp(_s.Settings, new FakeWebApp())) { Now = () => DateTime.Now.AddMinutes(1) };
        var meta = new Dictionary<string, JsonNode?>();
        var b = ps.Build("KK", meta).Single();
        Assert.Equal(Ma2, Assert.Single(b.Rows)["Mã hàng"]!.ToString());
        Assert.Equal("1", meta["kkPages"]!.ToString());
        _s.KiemKe.Load();
        Assert.Equal(2, _s.KiemKe.Pages.Count); Assert.Equal(2, _s.KiemKe.Lines.Count);
        Assert.Equal(2, _s.Entry.AggregateByTemplate(KiemKeService.IsKkPage).Single().Rows.Count);
    }

    [Fact]
    public void Trang_gop_dong_theo_cong_tac_trang_nguon()
    {
        var a = Page("Kho 2 E", ("TG1.H.02.1", Ma1, "48")); var b = Page("Kho 2 F", ("TG1.H.01.2", Ma2, "60"));
        var g = _s.Entry.Merge(new[] { P(a.Id), P(b.Id) }, "Gộp E F");
        List<string> Con(params string[] tat) => _s.Entry.AggregateByTemplate(KiemKeService.IsKkPage).Select(x => x.BoTrang(tat.ToHashSet())).SelectMany(x => x.Origin).Select(o => o.PageId).ToList();
        Assert.Equal(new[] { b.Id }, Con(a.Id));          // tắt trang nguồn: không bị tính lại qua trang gộp
        Assert.Equal(new[] { a.Id, b.Id }, Con(g.Id));    // tắt trang gộp: hai trang nguồn vẫn còn
        Assert.Empty(Con(a.Id, b.Id));
    }

    [Fact]
    public void Ky_da_chot_hoac_chi_xem_thi_khong_doi_duoc()
    {
        var a = Page("Kho 2 E", ("TG1.H.02.1", Ma1, "48"));
        _s.Lan.Write(KiemKeService.Db, new Dictionary<string, JsonArray?> { [KiemKeService.SheetChot] = new JsonArray(new JsonObject { ["id"] = "c1", ["kind"] = "chot", ["ver"] = 1, ["at"] = "2026-12-01T00:00:00.000Z" }) });
        Assert.Contains("đã chốt", Assert.Throws<BusinessException>(() => _s.KiemKe.SetTon(new[] { a.Id }, false)).Message);
        Assert.False(P(a.Id).TonTat);
    }
}
