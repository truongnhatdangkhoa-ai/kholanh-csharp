using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.488: máy chủ mở lại → máy con chỉ tải bảng khác (so mã băm, không tin số phiên bản); cài đặt lặt vặt từ luồng giao diện không chờ khóa ghi.</summary>
public class DongBoNhe488Tests : IDisposable
{
    private const string Db = "ton-kho-an-an";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "klcs-488-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();
    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }
    private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    private string PathOf(string name) => Path.Combine(_root, name, "kho.db");
    private AppServices Open(string name)
    {
        var s = new AppServices(PathOf(name)); s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = 0.05; s.Lan.Start(); _live.Add(s); return s;
    }
    private AppServices Boot(string name, string role, string? code)
    {
        var port = FreePort();
        var a = new AppServices(PathOf(name));
        a.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); a.Auth.Login("admin", "matkhau1");
        a.Settings.Set("lan_addrs", $"127.0.0.1:{port}"); a.Settings.Set("lan_name", name);
        LanService.Configure(a.Settings, a.Session, role, code, port);
        return Open(name);
    }
    private static void Until(Func<bool> ok, string what)
    {
        var end = DateTime.Now.AddSeconds(30);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(20); }
        Assert.Fail("Hết giờ chờ: " + what);
    }
    private static JsonArray Rows(int n, string tag) => new(Enumerable.Range(0, n).Select(i => (JsonNode)new JsonObject { ["ma"] = tag + i, ["x"] = "dữ liệu dòng " + i }).ToArray());
    private static void W(AppServices s, string sheet, JsonArray rows) => s.Lan.Write(Db, new Dictionary<string, JsonArray?> { [sheet] = rows });
    private static string Raw(AppServices s, string sheet) => s.Modules.ReadVersioned(Db, sheet).Json;

    /// <summary>1.524: máy con ghi thẳng → máy chủ lưu đúng từng ký tự như máy con (trước đó là JSON có xuống dòng: cùng dữ liệu, khác mã băm).</summary>
    [Fact]
    public void Ghi_tu_may_con_may_chu_luu_dung_chuoi_524()
    {
        var srv = Boot("chu", LanService.RoleServer, null);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var json = KhoLanh.Core.Modules.ModuleStore.CleanRows(Rows(4, "mới \"<&> "));
        var res = srv.Lan.Handle(new JsonObject { ["k"] = KhoLanh.Core.Services.Secret.Unprotect(srv.Settings.Get("lan_key")), ["op"] = "write", ["m"] = "may-con", ["u"] = "admin", ["db"] = Db, ["opId"] = "op1", ["sheets"] = new JsonObject { ["B"] = JsonNode.Parse(json) } });
        Assert.True(res["ok"]!.GetValue<bool>(), res.ToJsonString());
        Assert.Equal(json, Raw(srv, "B"));
    }

    [Fact]
    public void May_chu_mo_lai_chi_tai_bang_khac()
    {
        var srv = Boot("chu", LanService.RoleServer, null);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        for (var i = 0; i < 6; i++) W(srv, "B" + i, Rows(400, "b" + i + "-"));
        W(srv, "Bo", Rows(1, "bo"));
        var cli = Boot("con", LanService.RoleClient, srv.Lan.ConnectionCode());
        Until(() => cli.Lan.Online && Raw(cli, "Bo") == Raw(srv, "Bo") && Raw(cli, "B5") == Raw(srv, "B5"), "máy con nhận đủ");
        var ep = srv.Lan.Epoch;

        // máy chủ tắt; trong lúc đó dữ liệu của nó đổi: 1 bảng sửa 1 dòng, 1 bảng bị xóa, 1 bảng KHÁC NỘI DUNG mà CÙNG số phiên bản (như phục hồi từ sao lưu)
        srv.Lan.Dispose(); _live.Remove(srv);
        Until(() => !cli.Lan.Online, "máy con thấy mất máy chủ");
        var r1 = Rows(400, "b1-"); r1[7]!["x"] = "DA-SUA";
        srv.Modules.WriteRaw(Db, new Dictionary<string, string?> { ["B1"] = r1.ToJsonString(), ["Bo"] = null }, null, "admin");
        var v2 = srv.Modules.ReadVersioned(Db, "B2").Version;
        srv.Modules.SetExact(Db, "B2", Rows(3, "phục-hồi-").ToJsonString(), v2);

        var srv2 = Open("chu");
        Until(() => srv2.Lan.Serving && srv2.Lan.Epoch > ep, "máy chủ mở lại, nhiệm kỳ mới");
        Until(() => cli.Lan.Online && cli.Settings.Get("lan_sync_epoch") == srv2.Lan.Epoch.ToString(), "máy con nhận xong nhiệm kỳ mới");
        for (var i = 0; i < 6; i++)
        {
            Assert.Equal(Raw(srv2, "B" + i), Raw(cli, "B" + i));
            Assert.Equal(srv2.Modules.ReadVersioned(Db, "B" + i).Version, cli.Modules.ReadVersioned(Db, "B" + i).Version);
        }
        Assert.Contains("DA-SUA", Raw(cli, "B1"));
        Assert.DoesNotContain("Bo", cli.Modules.ListSheets(Db));
        Assert.True(srv2.Lan.GiongServed >= 4, "4 bảng không đổi không gửi lại nội dung, thực tế " + srv2.Lan.GiongServed);
        // ghi tiếp bình thường (số phiên bản khớp)
        W(cli, "B2", Rows(4, "mới-"));
        Until(() => Raw(srv2, "B2") == Raw(cli, "B2"), "ghi từ máy con lên máy chủ");
    }
}

/// <summary>Gán biến tĩnh LuongGiaoDien → không chạy song song với test khác.</summary>
[Collection("LuongGiaoDien")]
public class CaiDatKhongCho488Tests
{
    [Fact]
    public void Cai_dat_tu_luong_giao_dien_khong_cho_khoa_ghi()
    {
        var root = Path.Combine(Path.GetTempPath(), "klcs-488b-" + Guid.NewGuid().ToString("N"));
        var path = Path.Combine(root, "kho.db");
        var s = new AppServices(path);
        var ui = Environment.CurrentManagedThreadId; var old = LanService.LuongGiaoDien;
        try
        {
            LanService.LuongGiaoDien = () => Environment.CurrentManagedThreadId == ui;
            using var c = new SqliteConnection($"Data Source={path};Pooling=False"); c.Open();
            string? Dia(string k) { using var q = c.CreateCommand(); q.CommandText = $"SELECT value FROM settings WHERE key='{k}'"; return q.ExecuteScalar() as string; }
            using (var tx = c.BeginTransaction())   // như đồng bộ đang ghi bảng lớn
            {
                var sw = Stopwatch.StartNew();
                for (var i = 0; i < 20; i++) s.Settings.Set("ui_tab:admin", "m" + i);
                Assert.Equal("m19", s.Settings.Get("ui_tab:admin"));
                Assert.InRange(sw.ElapsedMilliseconds, 0, 500);
                tx.Rollback();
            }
            var end = DateTime.Now.AddSeconds(10);
            while (Dia("ui_tab:admin") != "m19" && DateTime.Now < end) Thread.Sleep(20);
            Assert.Equal("m19", Dia("ui_tab:admin"));
            s.Settings.Set("ui_x", "1"); Assert.True(s.Settings.Xa()); Assert.Equal("1", Dia("ui_x"));   // thoát app: ghi nốt ngay
            s.Settings.Set("company_name", "K"); Assert.Equal("K", Dia("company_name"));                  // khóa quan trọng: ghi thẳng như cũ
        }
        finally { LanService.LuongGiaoDien = old; s.Lan.Dispose(); SqliteConnection.ClearAllPools(); try { Directory.Delete(root, true); } catch { } }
    }
}

[CollectionDefinition("LuongGiaoDien", DisableParallelization = true)]
public class LuongGiaoDienCollection;
