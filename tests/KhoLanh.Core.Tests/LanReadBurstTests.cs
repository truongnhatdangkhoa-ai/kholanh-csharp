using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;
using KhoLanh.Core.ViTri;
using Microsoft.Data.Sqlite;
using Xunit;
using Xunit.Abstractions;

namespace KhoLanh.Core.Tests;

/// <summary>
/// 1.393 — máy con «online» (đường hầm Internet, mỗi lượt gọi máy chủ ~100–300 ms): mở popup «Thêm hàng nhập sau kiểm kê (F6)» đọc ~13 bảng + mỗi trang kiểm kê 1 bảng,
/// trước đây mỗi bảng = 1 lượt gọi máy chủ. Nay đọc dồn dập dùng 1 lượt «changes» rồi đọc bản trên máy (đã khớp máy chủ).
/// </summary>
public class LanReadBurstTests : IDisposable
{
    private readonly ITestOutputHelper _out;
    private readonly string _root = Path.Combine(Path.GetTempPath(), "klcs-burst-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();
    public LanReadBurstTests(ITestOutputHelper o) => _out = o;

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    private record Machine(string Path, int Port);
    private Machine Setup(string name, string role, string? code)
    {
        var path = Path.Combine(_root, name, "kho.db"); var port = FreePort();
        var s = new AppServices(path);
        s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); s.Auth.Login("admin", "matkhau1");
        s.Settings.Set("lan_addrs", $"127.0.0.1:{port}"); s.Settings.Set("lan_name", name);
        LanService.Configure(s.Settings, s.Session, role, code, port);
        return new Machine(path, port);
    }
    private AppServices Boot(Machine m, double speed)
    {
        var s = new AppServices(m.Path); s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = speed; s.Lan.Start(); _live.Add(s); return s;
    }
    private static void Until(Func<bool> ok, string what, int seconds = 20)
    {
        var end = DateTime.Now.AddSeconds(seconds);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(30); }
        Assert.Fail("Hết giờ chờ: " + what);
    }

    private (AppServices srv, AppServices cli) Pair(double cliSpeed)
    {
        var srv = Boot(Setup("chu", LanService.RoleServer, null), 0.05);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var cli = Boot(Setup("con", LanService.RoleClient, srv.Lan.ConnectionCode()), cliSpeed);
        Until(() => cli.Lan.Online, "máy con nối máy chủ");
        return (srv, cli);
    }

    private static void Seed(AppServices srv, int stockRows, int pages)
    {
        var rnd = new Random(7);
        var arr = new JsonArray(Enumerable.Range(0, stockRows).Select(i => (JsonNode)new JsonObject
        {
            ["Mã hàng"] = $"VRPDITNXXXR{i % 900:D6}KAA1", ["Tên hàng"] = "Tôm thẻ PD - Semi - HĐ" + i % 17, ["Lô (Batch)"] = $"5RO-0{10100 + i % 120} NSX/14/C1/{i}",
            ["Vị trí"] = $"TG{1 + i % 2}.{(char)('A' + i % 8)}.{1 + i % 12:D2}.{1 + i % 4}.{1 + i % 3}", ["SL Tồn"] = rnd.Next(1, 200), ["T.Lượng"] = 10,
        }).ToArray());
        srv.Lan.Write(ViTriService.Db, new Dictionary<string, JsonArray?> { [ViTriService.SheetRows] = arr });
        var tpl = EntryService.BuiltIn.First(t => t.Id == "kiem-ke");
        for (var p = 0; p < pages; p++)
        {
            var pg = srv.Entry.Create($"Kho 2 khu {(char)('A' + p % 8)} 0{1 + p % 8}-12-2026 #{p}", tpl);
            srv.Entry.Save(pg, pg.Columns, Enumerable.Range(0, 60).Select(r => (IReadOnlyList<string>)new[] { $"TG2.{(char)('A' + p % 8)}.{1 + r % 12:D2}.1.1", $"VRPDITNXXXR{r:D6}KAA1", "", "10", "5", "", "", "", "", "" }).ToList());
        }
    }

    /// <summary>Đúng phần tải dữ liệu của popup F6 (EntryView.OpenNhapSau).</summary>
    private static void LoadPopup(AppServices s)
    {
        var x = new SoDoService(() => s.Lan, s.Session, s.Audit, s.Entry); x.ReloadForRead();
        NhapSauKk.KkRows(s.Entry); NhapSauKk.Load(s.Lan); NhapSauKk.ChotOf(s.Lan);
    }

    [Fact]
    public void Mo_popup_F6_qua_Internet_dung_it_luot_goi_may_chu()
    {
        var (srv, cli) = Pair(1.0);   // máy con nhận thay đổi 15 giây / lần như máy thật
        Seed(srv, 8766, 38);
        Until(() => cli.Entry.Pages().Count(KiemKeService.IsKkPage) == 38, "máy con nhận đủ trang", 60);
        var calls = new List<string>(); var lag = 0;
        cli.Lan.TestBeforeCall = async req => { lock (calls) calls.Add(req["op"]?.ToString() ?? "?"); if (lag > 0) await Task.Delay(lag); };
        LoadPopup(cli);   // lần đầu (làm nóng)
        Thread.Sleep(3000);
        lock (calls) calls.Clear(); lag = 150;
        var sw = Stopwatch.StartNew(); LoadPopup(cli); sw.Stop();
        List<string> got; lock (calls) got = calls.Where(c => c is "read" or "changes" or "list").ToList();
        _out.WriteLine($"Mở popup F6 (trễ 150 ms / lượt): {sw.ElapsedMilliseconds} ms, {got.Count} lượt gọi ({string.Join(",", got.GroupBy(x => x).Select(g => g.Key + "×" + g.Count()))})");
        Assert.True(got.Count <= 2, $"Mở popup F6 gọi máy chủ {got.Count} lần (trước 1.393: 52 lần).");
        Assert.True(cli.Lan.FreshReads >= 40);
    }

    private static string Names(string json) => string.Join(",", JsonNode.Parse(json)!.AsArray().Select(r => r!["ma"]!.ToString()));
    private static JsonArray Rows(params string[] names) => new(names.Select(n => (JsonNode)new JsonObject { ["ma"] = n }).ToArray());

    [Fact]
    public void Doc_ban_tren_may_van_thay_du_lieu_moi_cua_may_khac_va_cua_chinh_minh()
    {
        var (srv, cli) = Pair(1.0);
        srv.Lan.Write("ton-kho-an-an", new Dictionary<string, JsonArray?> { ["A"] = Rows("a1"), ["B"] = Rows("b1") });
        Until(() => Names(cli.Lan.Read("ton-kho-an-an", "A")) == "a1", "máy con thấy A");
        // máy khác ghi → hết hạn «vừa khớp» (3 giây) là đọc thấy, không chờ lượt nhận thay đổi nền (15 giây)
        srv.Lan.Write("ton-kho-an-an", new Dictionary<string, JsonArray?> { ["A"] = Rows("a2") });
        Thread.Sleep(3300);
        Assert.Equal("a2", Names(cli.Lan.Read("ton-kho-an-an", "A")));
        // chính máy con ghi → đọc lại thấy ngay; ghi kiểm phiên bản như cũ
        cli.Lan.Write("ton-kho-an-an", new Dictionary<string, JsonArray?> { ["B"] = Rows("b2") });
        Assert.Equal("b2", Names(cli.Lan.Read("ton-kho-an-an", "B")));
        Until(() => Names(srv.Lan.Read("ton-kho-an-an", "B")) == "b2", "máy chủ nhận B");
    }
}
