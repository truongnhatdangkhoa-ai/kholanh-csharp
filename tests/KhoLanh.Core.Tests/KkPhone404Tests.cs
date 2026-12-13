using System.Text.Json.Nodes;
using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.PhoneSync;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.404: bảng «Kiểm kê» đẩy lên điện thoại (chỉ xem) = Tồn kiểm kê của đợt, đến hết ngày đẩy.</summary>
public class KkPhone404Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-kk404-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1", Ma2 = "VRHLBTNXXXR002630IME1";
    public KkPhone404Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(string name, params (string vt, string ma, string tl, string sl, string hd)[] rows)
    {
        var e = _s.Entry; var p = e.Create(name, e.Templates().First(x => x.Id == "kiem-ke"));
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count;
        return e.Save(p, p.Columns, rows.Select(r =>
        {
            var a = new string[n + 1]; Array.Fill(a, "");
            a[C("Vị trí")] = r.vt; a[C("Mã hàng")] = r.ma; a[C("Trọng lượng")] = r.tl; a[C("Số lượng")] = r.sl;
            var h = p.Columns.FindIndex(c => KiemKeCore.Hk(c.Header) == "hopdong"); if (h >= 0) a[h] = r.hd;
            return a;
        }).ToList());
    }

    [Fact]
    public void Bang_kiem_ke_dien_thoai_tru_so_xuat_va_co_cot_co_dinh_404()
    {
        var e = _s.Entry;
        var p = Page("Kho 1 dãy H 02-12-2026", ("TG1.H.02.1", Ma1, "18", "48", "23.MKS"), ("TG1.H.01.2", Ma2, "10", "60", ""), ("", "", "", "", ""));
        e.HaCho(new[] { new EntryService.ChoReq(p.Id, 0, "12") }, "05/12/2026");
        e.XacNhanXuat(new[] { (e.ChoList().Single().Item.Id, 0.0) }, "05/12/2026");

        var ps = new PhoneSyncService(_s, new KhoLanh.Core.Services.PhoneWebApp(_s.Settings, new FakeWebApp())) { Now = () => DateTime.Now.AddMinutes(1) };   // trang kiểm kê tạo lúc chạy test → "bây giờ" phải sau giờ tạo (trước: cố định 11/12 9:00 → hỏng khi chạy sau giờ đó)
        Assert.Contains("KK", PhoneSyncService.SyncTables);
        Assert.True(ps.CanTable("KK"));
        var meta = new Dictionary<string, JsonNode?>();
        var b = ps.Build("KK", meta).Single();
        Assert.Equal(PhoneSyncService.Tab.Kk, b.Tab);
        Assert.Equal(KkPhone.Columns, b.Columns);
        Assert.Equal(3, b.Rows.Count);   // dòng trống bỏ; xuất 12 / 48 tự tách dòng (1.349)
        string V(int r, string c) => b.Rows[r][c]?.ToString() ?? "";
        var x = b.Rows.FindIndex(r => r["Mã hàng"]!.ToString() == Ma1 && r["SL xuất"]!.ToString() != "");
        var h = b.Rows.FindIndex(r => r["Mã hàng"]!.ToString() == Ma1 && r["SL xuất"]!.ToString() == "");
        Assert.Equal(("12", "0", "0", "05/12/2026", "05/12/2026 −12"), (V(x, "SL xuất"), V(x, "Còn lại"), V(x, "Net còn lại"), V(x, "Ngày xuất"), V(x, "Lần xuất")));
        Assert.Equal("TG1.H.02.1", V(h, "Vị trí"));
        Assert.Equal(("36", "36", "648"), (V(h, "Số lượng"), V(h, "Còn lại"), V(h, "Net còn lại")));
        Assert.Equal("Kho 1 dãy H 02-12-2026", V(h, "Trang kiểm kê"));
        Assert.Equal("02/12/2026", V(h, "Ngày kiểm"));
        var o = b.Rows.FindIndex(r => r["Mã hàng"]!.ToString() == Ma2);
        Assert.Equal("60", V(o, "Còn lại")); Assert.Equal("", V(o, "SL xuất")); Assert.Equal("", V(o, "Lần xuất"));
        Assert.Equal(3, (int)meta["kkRows"]!); Assert.StartsWith("Đang kiểm kê từ", meta["kkDot"]!.ToString());
    }

    [Fact]
    public void Ghi_trang_kiem_ke_danh_dau_bang_KK_va_may_cu_tu_them_KK_404()
    {
        Assert.Contains("KK", PhoneSyncService.TablesOfWrite(EntryService.NhapLieuDb, new[] { "x" }));
        Assert.Contains("KK", PhoneSyncService.TablesOfWrite(KiemKeService.Db, new[] { "x" }));
        var ps = new PhoneSyncService(_s, new KhoLanh.Core.Services.PhoneWebApp(_s.Settings, new FakeWebApp()));
        _s.Settings.Set(PhoneSyncService.KeyPick, "M01VT,LX");
        Assert.Contains("KK", ps.Pick);
        var p = ps.Pick; p.Remove("KK"); ps.Pick = p;
        Assert.DoesNotContain("KK", ps.Pick);   // bỏ tick thì giữ
        Assert.Contains(PhoneAccounts.Kho, k => k.Key == "KK");
    }
}
