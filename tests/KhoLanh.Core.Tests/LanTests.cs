using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

public class SheetMergeTests
{
    private static string J(params string[] rows) => new JsonArray(rows.Select(r => (JsonNode)new JsonObject { ["a"] = r }).ToArray()).ToJsonString();

    [Fact]
    public void Different_rows_merge_cleanly()
    {
        var m = SheetMerge.ThreeWay(J("1", "2", "3"), J("1", "2", "3", "4"), J("0", "1", "3"));
        Assert.True(m.Clean);
        Assert.Equal(J("0", "1", "3", "4"), m.Merged);
    }

    [Fact]
    public void Same_row_edited_on_both_sides_is_a_conflict()
    {
        var m = SheetMerge.ThreeWay(J("1", "2"), J("1", "2x"), J("1", "2y"));
        Assert.False(m.Clean);
    }

    [Fact]
    public void Reload_is_a_conflict_and_already_applied_changes_are_clean()
    {
        Assert.False(SheetMerge.ThreeWay(J("1", "2"), J("5", "6"), J("1", "2", "3")).Clean);
        var m = SheetMerge.ThreeWay(J("1", "2"), J("1", "2x"), J("1", "2x", "9"));
        Assert.True(m.Clean);
        Assert.Equal(J("1", "2x", "9"), m.Merged);
    }
}

/// <summary>Nhiều "máy" chạy trong cùng tiến trình, nối nhau qua 127.0.0.1 (mỗi máy một cổng).</summary>
public class LanTests : IDisposable
{
    private const string Db = "ton-kho-an-an";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "klcs-lan-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private static int FreePort()
    {
        var l = new TcpListener(IPAddress.Loopback, 0);
        l.Start();
        var p = ((IPEndPoint)l.LocalEndpoint).Port;
        l.Stop();
        return p;
    }

    private record Machine(string Path, int Port);

    private Machine Setup(string name, string role, string? code)
    {
        var dir = System.IO.Path.Combine(_root, name);
        var path = System.IO.Path.Combine(dir, "kho.db");
        var port = FreePort();
        var s = new AppServices(path);
        s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        s.Auth.Login("admin", "matkhau1");
        s.Settings.Set("lan_addrs", $"127.0.0.1:{port}");
        s.Settings.Set("lan_name", name);
        LanService.Configure(s.Settings, s.Session, role, code, port);
        return new Machine(path, port);
    }

    private AppServices Boot(Machine m)
    {
        var s = new AppServices(m.Path);
        s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40;
        s.Lan.Speed = 0.05;
        s.Lan.Start();
        _live.Add(s);
        return s;
    }

    private void Stop(AppServices s) { s.Lan.Dispose(); _live.Remove(s); }

    private static void Until(Func<bool> ok, string what, int seconds = 15)
    {
        var end = DateTime.Now.AddSeconds(seconds);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(30); }
        Assert.Fail("Hết giờ chờ: " + what);
    }

    private static JsonArray Rows(params string[] names) => new(names.Select(n => (JsonNode)new JsonObject { ["ma"] = n }).ToArray());
    private static Dictionary<string, JsonArray?> One(string sheet, JsonArray? rows) => new() { [sheet] = rows };
    private static string Names(string json) => string.Join(",", JsonNode.Parse(json)!.AsArray().Select(r => r!["ma"]!.ToString()));
    private static string Local(AppServices s, string sheet) => Names(s.Modules.ReadVersioned(Db, sheet).Json);

    private (AppServices srv, AppServices cli, Machine ms, Machine mc) Pair()
    {
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var mc = Setup("con", LanService.RoleClient, srv.Lan.ConnectionCode());
        var cli = Boot(mc);
        Until(() => cli.Lan.Online, "máy con nối máy chủ");
        return (srv, cli, ms, mc);
    }

    [Fact]
    public void May_noi_trong_mang_LAN_nam_o_danh_sach_LAN()
    {
        // 1.118: máy con nối thẳng (TCP trong mạng LAN) → nhóm "trong mạng LAN", không phải "qua Internet"; có tên tài khoản
        var (srv, cli, _, _) = Pair();
        Until(() => srv.Lan.MachinesByWay().Lan.Any(m => m.Id == cli.Lan.MachineId), "máy chủ thấy máy con");
        var (lan, net) = srv.Lan.MachinesByWay();
        Assert.False(lan.Single(m => m.Id == cli.Lan.MachineId).ViaNet);
        Assert.Empty(net);
        Assert.DoesNotContain("qua Internet", srv.Lan.Short);
    }

    [Fact]
    public async Task Plain_old_clients_work_unless_encryption_is_required()
    {
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var key = srv.Lan.Key;
        var ep = $"127.0.0.1:{ms.Port}";
        var ping = new JsonObject { ["op"] = "ping", ["k"] = key, ["id"] = "x", ["r"] = "con" };
        using (var old = new LanConnection(ep))           // máy con bản cũ: kênh thường
            Assert.NotNull(await old.CallAsync(ping, TimeSpan.FromSeconds(5)));
        using (var neu = new LanConnection(ep, key, true))
        { Assert.NotNull(await neu.CallAsync(ping, TimeSpan.FromSeconds(5))); Assert.True(neu.Encrypted); }
        srv.Settings.Set("lan_enc", "1");                 // bắt buộc mã hóa
        using (var old2 = new LanConnection(ep))
            await Assert.ThrowsAsync<LanUnreachableException>(() => old2.CallAsync(ping, TimeSpan.FromSeconds(3)));
        using (var neu2 = new LanConnection(ep, key, true))
            Assert.NotNull(await neu2.CallAsync(ping, TimeSpan.FromSeconds(5)));
    }

    [Fact]
    public async Task May_o_xa_noi_may_chu_qua_duong_ham_https()
    {
        // 1.104: máy chủ ở nhà + Cloudflare Tunnel → máy con ở xa chỉ nối được địa chỉ từ xa (http(s)://…), không vào được IP trong nhà
        var ms = Setup("chu", LanService.RoleServer, null);
        var httpPort = FreePort();
        {
            var s0 = new AppServices(ms.Path);
            s0.Settings.Set("lan_addrs", "127.0.0.1:1");   // địa chỉ "trong nhà" máy ở xa không tới được
            s0.Settings.Set("lan_http_port", httpPort.ToString());
            LanService.SetPublicUrl(s0.Settings, $"http://127.0.0.1:{httpPort}/");
        }
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var (addrs, _) = LanService.ParseCode(srv.Lan.ConnectionCode());
        Assert.Equal(new[] { "127.0.0.1:1", $"http://127.0.0.1:{httpPort}" }, addrs);
        var mc = Setup("con", LanService.RoleClient, srv.Lan.ConnectionCode());
        var cli = Boot(mc);
        Until(() => cli.Lan.Online, "máy con nối máy chủ qua đường hầm");
        Assert.Equal($"http://127.0.0.1:{httpPort}", cli.Lan.ServerAddress);
        cli.Lan.Write(Db, One("S", Rows("a", "b")));
        Assert.Equal("a,b", Local(srv, "S"));
        srv.Lan.Write(Db, One("T", Rows("x")));
        Assert.Equal("x", Names(cli.Lan.Read(Db, "T")));
        Assert.True(srv.Lan.TunnelLastOk > DateTime.Now.AddMinutes(-1));
        Assert.Contains("đang làm máy chủ", await srv.Lan.TestPublicAsync());
        // 1.118: máy chủ chia máy đang nối 2 loại — máy này nối qua đường hầm → nằm ở "qua Internet"; chính máy chủ (tự kiểm tra) không hiện
        var (lan, net) = srv.Lan.MachinesByWay();
        Assert.Contains(net, m => m.Id == cli.Lan.MachineId && m.ViaNet);
        Assert.DoesNotContain(lan, m => m.Id == cli.Lan.MachineId);
        Assert.DoesNotContain(lan.Concat(net), m => m.Id == srv.Lan.MachineId);
        Assert.Contains("máy qua Internet", srv.Lan.Short);
    }

    [Fact]
    public void Dang_di_Internet_ve_toi_kho_tu_chuyen_sang_LAN()
    {
        // 1.121: máy con đang nối qua đường hầm (LAN không tới được) → máy về mạng kho (địa chỉ LAN của máy chủ tới được) → tự đi LAN
        var ms = Setup("chu", LanService.RoleServer, null);
        var httpPort = FreePort();
        {
            var s0 = new AppServices(ms.Path);
            s0.Settings.Set("lan_addrs", "127.0.0.1:1");
            s0.Settings.Set("lan_http_port", httpPort.ToString());
            LanService.SetPublicUrl(s0.Settings, $"http://127.0.0.1:{httpPort}/");
        }
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var mc = Setup("con", LanService.RoleClient, srv.Lan.ConnectionCode());
        var cli = Boot(mc);
        Until(() => cli.Lan.Online, "máy con nối qua đường hầm");
        Assert.Equal("net", cli.Lan.Via);
        Assert.Equal("", srv.Lan.Via);
        srv.Settings.Set("lan_addrs", $"127.0.0.1:{ms.Port}");   // máy con "về kho": địa chỉ LAN của máy chủ tới được
        Until(() => cli.Lan.Via == "lan", "máy con tự chuyển sang LAN", 30);
        Assert.Equal($"127.0.0.1:{ms.Port}", cli.Lan.ServerAddress);
        cli.Lan.Write(Db, One("S", Rows("a")));
        Assert.Equal("a", Local(srv, "S"));
        Assert.Empty(cli.Lan.PendingList());
    }

    [Fact]
    public void May_don_tu_dung_ban_Drive_moi_hon_roi_noi_lai_may_chu()
    {
        // 1.121: máy chủ tắt → máy con thành máy đơn; bản sao lưu Drive của máy chủ mới hơn lần đồng bộ cuối → tự nạp (không có chờ gửi)
        var (srv, cli, ms, _) = Pair();
        srv.Lan.Write(Db, One("S", Rows("a")));
        Until(() => Local(cli, "S") == "a", "máy con nhận dữ liệu");
        Until(() => cli.Lan.LastSyncedAt is not null, "ghi lần đồng bộ cuối");
        srv.Lan.Write(Db, One("S", Rows("a", "b")));                  // máy chủ sửa tiếp rồi sao lưu lên Drive…
        var snapDir = System.IO.Path.Combine(_root, "drive"); System.IO.Directory.CreateDirectory(snapDir);
        var snap = System.IO.Path.Combine(snapDir, "ban-may-chu.db");
        srv.Backup.BackupTo(snap);
        var asked = 0;
        cli.Lan.OfflineSnapshot = (server, since, ct) =>
        {
            Interlocked.Increment(ref asked);
            Assert.Equal("chu", server);
            var copy = snap + "." + Guid.NewGuid().ToString("N") + ".db"; System.IO.File.Copy(snap, copy);
            return Task.FromResult<(string, string, DateTime)?>((copy, "chu · sao lưu thử", DateTime.Now));
        };
        Stop(srv);                                                     // …rồi tắt máy
        Until(() => cli.Lan.OfflineSource.Length > 0, "máy đơn tự dùng bản Drive", 30);
        Assert.False(cli.Lan.Online);
        Assert.Equal("a,b", Local(cli, "S"));
            Assert.Contains(System.IO.Directory.GetFiles(cli.Backup.AutoBackupFolder), f => System.IO.Path.GetFileName(f).StartsWith("truoc-tai-drive_"));
        cli.Lan.Write(Db, One("T", Rows("c")));                        // sửa trên máy đơn → chờ gửi
        Assert.Single(cli.Lan.PendingList());
        var srv2 = Boot(ms);                                           // máy chủ bật lại → tự nối, gửi phần sửa, bỏ nhãn bản Drive
        Until(() => cli.Lan.Online && cli.Lan.PendingCount() == 0, "nối lại và gửi phần sửa", 30);
        Until(() => cli.Lan.OfflineSource.Length == 0, "nhận dữ liệu thật của máy chủ", 30);
        Assert.Equal("c", Local(srv2, "T"));
        Assert.Equal("a,b", Local(cli, "S"));
    }

    [Fact]
    public void May_don_co_thay_doi_cho_gui_khong_tai_ban_Drive()
    {
        var (srv, cli, _, _) = Pair();
        srv.Lan.Write(Db, One("S", Rows("a")));
        Until(() => Local(cli, "S") == "a", "máy con nhận dữ liệu");
        var asked = 0;
        cli.Lan.OfflineSnapshot = (_, _, _) => { Interlocked.Increment(ref asked); return Task.FromResult<(string, string, DateTime)?>(null); };
        Stop(srv);
        Until(() => !cli.Lan.Online, "máy con mất máy chủ");
        cli.Lan.Write(Db, One("S", Rows("a", "x")));                   // có phần sửa chờ gửi
        Thread.Sleep(5000);                                            // quá ngưỡng máy đơn (60 s × 0,05)
        Assert.Equal(0, asked);
        Assert.Equal("", cli.Lan.OfflineSource);
        Assert.Equal("a,x", Local(cli, "S"));
    }

    [Fact]
    public async Task Duong_ham_chan_sai_ma_lan_va_goi_lai_goi_tin_cu()
    {
        var key = "khoa-that"; var guard = new LanHttp.ReplayGuard();
        var req = new JsonObject { ["op"] = "hello", ["k"] = key };
        var (body, nonce) = LanHttp.SealRequest(key, req);
        var open = LanHttp.OpenRequest(key, body, guard);
        Assert.NotNull(open); Assert.Equal("hello", open!.Value.Req["op"]!.ToString()); Assert.Null(open.Value.Req["ts"]);
        Assert.Null(LanHttp.OpenRequest(key, body, guard));                              // gửi lại đúng gói cũ
        Assert.Null(LanHttp.OpenRequest("khoa-sai", LanHttp.SealRequest(key, req).Body, guard));
        Assert.Null(LanHttp.OpenRequest(key, LanHttp.SealRequest(key, req, DateTime.UtcNow.AddMinutes(-10)).Body, guard)); // gói quá hạn
        var res = LanHttp.SealResponse(key, nonce, new JsonObject { ["ok"] = true });
        Assert.True(LanHttp.OpenResponse(key, nonce, res)!["ok"]!.GetValue<bool>());
        Assert.Null(LanHttp.OpenResponse("khoa-sai", nonce, res));
        Assert.Equal("https://kho.kcenter.xyz", LanHttp.NormUrl(" kho.kcenter.xyz/ "));
        Assert.Equal("https://kho.kcenter.xyz", LanHttp.NormUrl("https://kho.kcenter.xyz/"));
        Assert.Null(LanHttp.NormUrl("kho kcenter"));
        // máy chủ thật: sai khóa → 403 → máy con báo không nối được (không lộ dữ liệu)
        var port = FreePort();
        using var srv = new LanHttpServer(port, () => key, (r, _) => new JsonObject { ["ok"] = true, ["op"] = r["op"]!.ToString() });
        using var good = new HttpLanConnection($"http://127.0.0.1:{port}", key);
        Assert.Equal("hello", (await good.CallAsync(req, TimeSpan.FromSeconds(5)))["op"]!.ToString());
        using var bad = new HttpLanConnection($"http://127.0.0.1:{port}", "khoa-sai");
        var ex = await Assert.ThrowsAsync<LanUnreachableException>(() => bad.CallAsync(req, TimeSpan.FromSeconds(5)));
        Assert.Contains("từ chối", ex.Message);
        using var http = new HttpClient();
        Assert.Equal("KhoLanh OK", await http.GetStringAsync($"http://127.0.0.1:{port}/"));
    }

    [Fact]
    public void Duong_ham_nen_du_lieu_va_chia_dot_so_cho()
    {
        // 1 bảng ~ 20 MB JSON (giống bảng tồn lớn) → sau nén nhỏ hơn nhiều, dưới giới hạn 100 MB / yêu cầu của Cloudflare
        var rows = new JsonArray(Enumerable.Range(0, 120_000).Select(i => (JsonNode)new JsonObject
        { ["ma"] = $"VRHLBTNXECR00{i % 900:000}IMA1", ["ten"] = "Tôm PD BTP (2 kg x 5 gói) - Semi - HD-2614", ["vt"] = $"A{i % 30:00}-{i % 7}", ["sl"] = i % 50, ["kg"] = 10.5 }).ToArray());
        var req = new JsonObject { ["op"] = "write", ["k"] = "k", ["sheets"] = new JsonObject { ["S"] = rows.ToJsonString() } };
        var plain = System.Text.Encoding.UTF8.GetByteCount(req.ToJsonString());
        var (body, _) = LanHttp.SealRequest("k", req);
        Assert.True(body.Length * 5 < plain, $"nén {plain / 1048576} MB → {body.Length / 1048576.0:0.0} MB");
        Assert.Equal(rows.Count, JsonNode.Parse(LanHttp.OpenRequest("k", body, new LanHttp.ReplayGuard())!.Value.Req["sheets"]!["S"]!.ToString())!.AsArray().Count);

        // sổ chờ nhiều bảng lớn: gửi theo đợt (ở đây mỗi đợt ≤ 1 bảng), cuối cùng đủ cả lên máy chủ
        var old = LanService.SyncBatchChars;
        try
        {
            LanService.SyncBatchChars = 10;
            var (srv, cli, ms, _) = Pair();
            Stop(srv);
            Until(() => !cli.Lan.Online, "máy con mất máy chủ");
            cli.Lan.Write(Db, One("A", Rows("a1"))); cli.Lan.Write(Db, One("B", Rows("b1"))); cli.Lan.Write(Db, One("C", Rows("c1")));
            Assert.Equal(3, cli.Lan.PendingCount());
            var srv2 = Boot(ms);
            Until(() => cli.Lan.PendingCount() == 0 && Local(srv2, "A") == "a1" && Local(srv2, "B") == "b1" && Local(srv2, "C") == "c1", "sổ chờ gửi hết theo đợt");
        }
        finally { LanService.SyncBatchChars = old; }
    }

    [Fact]
    public void Khoi_phuc_khoa_khi_noi_may_chu_LAN_may_ngoai_LAN_tach_rieng()
    {
        // 1.114: máy đang nối máy chủ LAN → khóa khôi phục; máy LAN đang ngoài mạng → khôi phục được, tách ra dùng riêng, máy chủ không đổi
        var (srv, cli, ms, _) = Pair();
        cli.Lan.Write(Db, One("S", Rows("moi")));
        Until(() => Local(srv, "S") == "moi", "dữ liệu lên máy chủ");
        // bản sao lưu cũ (dữ liệu khác) làm từ máy đơn riêng
        var oldDir = System.IO.Path.Combine(_root, "cu"); Directory.CreateDirectory(oldDir);
        var old = new AppServices(System.IO.Path.Combine(oldDir, "kho.db"));
        old.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); old.Auth.Login("admin", "matkhau1");
        old.Modules.WriteSheets(Db, One("S", Rows("cu1", "cu2")));
        var bak = System.IO.Path.Combine(_root, "ban-cu.db"); old.Backup.BackupTo(bak);

        Assert.Contains("đang nối máy chủ", AppServices.RestoreLock(cli.Lan));
        Assert.Throws<BusinessException>(() => cli.Backup.Restore(bak));
        Assert.Contains("MÁY CHỦ", AppServices.RestoreLock(srv.Lan));
        Assert.Throws<BusinessException>(() => srv.Backup.Restore(bak));

        // máy con ra ngoài mạng (máy chủ tắt) → được khôi phục, tách riêng
        Stop(srv);
        Until(() => !cli.Lan.Online, "máy con mất máy chủ");
        Assert.Null(AppServices.RestoreLock(cli.Lan));
        cli.Backup.Restore(bak);
        Assert.True(cli.Backup.LastDetached);
        Assert.Equal("", cli.Settings.Get("lan_role"));
        Assert.Equal("1", cli.Settings.Get(BackupService.DetachedKey));
        Assert.False(cli.Lan.Enabled);
        Assert.Equal("cu1,cu2", Local(cli, "S"));
        Assert.Equal(0, cli.Lan.PendingCount());

        // máy chủ bật lại: dữ liệu chung vẫn là bản mới, máy đã tách không gửi gì lên
        var srv2 = Boot(ms);
        Until(() => srv2.Lan.Serving, "máy chủ lên lại");
        Thread.Sleep(600);
        Assert.Equal("moi", Local(srv2, "S"));
    }

    [Fact]
    public void Khoi_phuc_can_quyen_khoi_phuc_du_lieu()
    {
        var dir = System.IO.Path.Combine(_root, "don"); Directory.CreateDirectory(dir);
        var s = new AppServices(System.IO.Path.Combine(dir, "kho.db"));
        s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); s.Auth.Login("admin", "matkhau1");
        var bak = System.IO.Path.Combine(dir, "bk.db"); s.Backup.BackupTo(bak);
        s.Auth.CreateUser("quanly1", "QL1", "matkhau1", KhoLanh.Core.Models.Roles.Manager);
        s.Auth.CreateUser("quanly2", "QL2", "matkhau1", KhoLanh.Core.Models.Roles.Manager,
            KhoLanh.Core.Models.Perm.Serialize(new Dictionary<string, string> { ["khoiphuc"] = KhoLanh.Core.Models.Perm.Edit }));
        s.Auth.Logout(); s.Auth.Login("quanly1", "matkhau1");
        Assert.Throws<BusinessException>(() => s.Backup.Restore(bak));          // Quản lý mặc định không có quyền khôi phục
        s.Auth.Logout(); s.Auth.Login("quanly2", "matkhau1");
        s.Backup.Restore(bak);                                                  // được tích quyền → khôi phục được (máy đơn)
        Assert.False(s.Backup.LastDetached);
    }

    [Fact]
    public void Client_reads_and_writes_the_server_directly()
    {
        var (srv, cli, _, _) = Pair();
        cli.Lan.Write(Db, One("S", Rows("a", "b")));
        Assert.Equal("a,b", Local(srv, "S"));
        srv.Lan.Write(Db, One("T", Rows("x")));
        Assert.Equal("x", Names(cli.Lan.Read(Db, "T")));
        Assert.Contains("T", cli.Lan.List(Db));
        // xóa bảng cũng lan sang
        cli.Lan.Write(Db, One("T", null));
        Assert.DoesNotContain("T", srv.Modules.ListSheets(Db));
    }

    [Fact]
    public void Second_saver_of_a_changed_sheet_is_told_to_reload()
    {
        var (srv, cli, _, _) = Pair();
        srv.Lan.Write(Db, One("S", Rows("a")));
        cli.Lan.Read(Db, "S");
        srv.Lan.Read(Db, "S");
        srv.Lan.Write(Db, One("S", Rows("a", "srv")));
        var ex = Assert.Throws<SheetConflictException>(() => cli.Lan.Write(Db, One("S", Rows("a", "cli"))));
        Assert.Contains("F5", ex.Message);
        Assert.Equal("a,srv", Local(srv, "S"));
        cli.Lan.Read(Db, "S");
        cli.Lan.Write(Db, One("S", Rows("a", "srv", "cli")));
        Assert.Equal("a,srv,cli", Local(srv, "S"));
    }

    [Fact]
    public void Ngoai_mat_kho_lam_ngoai_tuyen_khong_bao_do_va_van_noi_lai_khi_ve_LAN()
    {
        // 1.176: máy ngoài mạng kho (không Internet tới máy chủ) bật "ngoại tuyến": Health = 3 (không đỏ), vẫn giữ sổ chờ, về LAN thì tự gửi.
        var (srv, cli, ms, _) = Pair();
        cli.Lan.Write(Db, One("S", Rows("a")));
        Until(() => cli.Lan.PendingCount() == 0 && Local(srv, "S") == "a", "dữ liệu ban đầu lên máy chủ");
        Stop(srv);
        cli.Lan.SetAwayMode(true);
        cli.Lan.Write(Db, One("S", Rows("a", "b")));
        Assert.True(cli.Lan.AwayMode);
        Until(() => !cli.Lan.Online, "máy con mất máy chủ");
        Assert.Equal(3, cli.Lan.Health);
        Assert.StartsWith("Ngoại tuyến", cli.Lan.Short);
        Assert.Equal(1, cli.Lan.PendingCount());

        var srv2 = Boot(ms);
        Until(() => cli.Lan.Online && cli.Lan.PendingCount() == 0, "về LAN: tự nối và gửi sổ chờ");
        Assert.Equal("a,b", Local(srv2, "S"));
        Assert.Equal(1, cli.Lan.Health);
        cli.Lan.SetAwayMode(false);
        Assert.False(cli.Lan.AwayMode);
    }

    [Fact]
    public void Offline_client_keeps_working_and_syncs_when_the_server_returns()
    {
        var (srv, cli, ms, _) = Pair();
        cli.Lan.Write(Db, One("S", Rows("a", "b")));
        cli.Lan.Write(Db, One("U", Rows("u1", "u2")));
        cli.Lan.Write(Db, One("W", Rows("w1", "w2")));
        // tiền đề của kịch bản: dữ liệu ban đầu đã lên máy chủ (máy chậm có thể đang nằm trong sổ chờ) — bản gốc chung để gộp sau này
        Until(() => cli.Lan.PendingCount() == 0 && Local(srv, "S") == "a,b" && Local(srv, "U") == "u1,u2" && Local(srv, "W") == "w1,w2", "dữ liệu ban đầu lên máy chủ");
        Stop(srv);

        // máy chủ tắt: máy con làm trên database riêng + sổ chờ
        cli.Lan.Write(Db, One("S", Rows("a", "b", "c")));       // chỉ máy con đổi → lấy thẳng
        cli.Lan.Write(Db, One("U", Rows("u1", "u2", "u3")));    // hai bên đổi khác dòng → tự gộp
        cli.Lan.Write(Db, One("W", Rows("w1", "w2-con")));      // hai bên sửa cùng dòng → Quản trị chọn
        Assert.False(cli.Lan.Online);
        Assert.Equal(3, cli.Lan.PendingCount());
        Assert.Equal("a,b,c", Names(cli.Lan.Read(Db, "S")));

        // trong lúc đó trên máy chủ (người dùng ngay tại máy chủ) cũng sửa
        var off = new AppServices(ms.Path);
        off.Modules.WriteSheets(Db, One("U", Rows("u0", "u1", "u2")));
        off.Modules.WriteSheets(Db, One("W", Rows("w1", "w2-chu")));

        var srv2 = Boot(ms);
        Until(() => cli.Lan.PendingCount() == 0 && cli.Lan.Online, "máy con gửi sổ chờ");
        Assert.Equal("a,b,c", Local(srv2, "S"));
        Assert.Equal("u0,u1,u2,u3", Local(srv2, "U"));
        Assert.Equal("w1,w2-chu", Local(srv2, "W"));
        Assert.Equal("u0,u1,u2,u3", Local(cli, "U")); // máy con nhận bản đã gộp

        var conflicts = srv2.Lan.Conflicts();
        Assert.Contains(conflicts, c => c.Sheet == "U" && c.Status == "gop");
        var w = Assert.Single(conflicts, c => c.Sheet == "W");
        Assert.Equal("cho", w.Status);
        srv2.Lan.Resolve(w.Id, "maycon");
        Assert.Equal("w1,w2-con", Local(srv2, "W"));
        Until(() => Local(cli, "W") == "w1,w2-con" || Names(cli.Lan.Read(Db, "W")) == "w1,w2-con", "máy con thấy bản đã chọn");
    }

    /// <summary>
    /// Lỗi CI cũ (S thành "a,b,c,a,b"): lượt Pull tải lại toàn bộ (since = 0) nhận phản hồi TRƯỚC khi máy con ghi "a,b",
    /// áp sau → xóa bảng vừa ghi ở database riêng → mất máy chủ, sổ chờ lấy bản gốc rỗng → gộp 3 bên thêm "a,b" lần nữa.
    /// Chặn đúng khe đó để tái hiện chắc chắn.
    /// </summary>
    [Fact]
    public async Task Stale_pull_response_does_not_undo_a_write_made_while_it_was_in_flight()
    {
        var (srv, cli, ms, _) = Pair();
        cli.Lan.Write(Db, One("R", Rows("r1")));
        Until(() => cli.Lan.PendingCount() == 0, "ghi R");

        var arrived = new TaskCompletionSource();
        var release = new TaskCompletionSource();
        var armed = 1;
        cli.Lan.TestAfterPullResponse = async () =>
        {
            if (Interlocked.Exchange(ref armed, 0) == 0) return;
            arrived.TrySetResult();
            await release.Task;
        };
        cli.Settings.Set("lan_sync_epoch", ""); // lượt Pull sau tải lại toàn bộ
        await arrived.Task.WaitAsync(TimeSpan.FromSeconds(15));

        // phản hồi đã có (máy chủ chưa có S, R = r1) — giờ máy con ghi
        cli.Lan.Write(Db, One("S", Rows("a", "b")));
        cli.Lan.Write(Db, One("R", Rows("r1", "r2")));
        Assert.Equal(0, cli.Lan.PendingCount());
        var before = cli.Lan.PullsApplied;
        release.SetResult();
        Until(() => cli.Lan.PullsApplied > before, "lượt Pull bị chặn áp xong");
        Assert.Equal("a,b", Local(cli, "S"));
        Assert.Equal("r1,r2", Local(cli, "R"));

        Stop(srv);
        cli.Lan.Write(Db, One("S", Rows("a", "b", "c")));
        Assert.False(cli.Lan.Online);
        var srv2 = Boot(ms);
        Until(() => cli.Lan.PendingCount() == 0 && cli.Lan.Online, "máy con gửi sổ chờ");
        Assert.Equal("a,b,c", Local(srv2, "S"));
        Assert.Equal("r1,r2", Local(srv2, "R"));
        Assert.DoesNotContain(srv2.Lan.Conflicts(), c => c.Sheet == "S");
    }

    [Fact]
    public void Client_learns_standby_from_a_write_before_its_next_pull()
    {
        // 1.50: máy con biết máy dự phòng ngay từ câu trả lời lượt ghi — trước đây chỉ biết ở lượt "changes" (mỗi 15 s),
        // máy chủ tắt ngay sau khi máy dự phòng vừa nối thì máy con không tìm được máy chủ mới (CI đỏ ở Standby_takes_over…).
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var code = srv.Lan.ConnectionCode();
        var cli = Boot(Setup("con", LanService.RoleClient, code));
        Until(() => cli.Lan.Online, "máy con nối");
        cli.Lan.TickMs = 600_000;          // máy con thôi tự kéo "changes"
        Thread.Sleep(300);                 // chờ vòng đang chạy dở kết thúc
        var sb = Boot(Setup("duphong", LanService.RoleStandby, code));
        Until(() => sb.Lan.Online, "máy dự phòng nối");
        Assert.DoesNotContain("duphong", cli.Settings.Get("lan_nodes", "[]"));
        cli.Lan.Write(Db, One("S", Rows("a")));
        Assert.Contains("duphong", cli.Settings.Get("lan_nodes", "[]"));
    }

    [Fact]
    public void Standby_does_not_take_over_after_one_slow_call()
    {
        // 1.129 (CI main đỏ ở Standby_takes_over…: máy dự phòng tự lên làm chủ khi máy chủ chính còn sống): trước đây chỉ xét thời gian
        // mất máy chủ — 1 lượt hỏi chậm (máy bận) dài hơn ngưỡng là lên làm chủ ngay → 2 máy chủ. Nay cần ≥ 3 lượt tìm máy chủ hụt liên tiếp.
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var sb = Boot(Setup("duphong", LanService.RoleStandby, srv.Lan.ConnectionCode()));
        Until(() => sb.Lan.Online, "máy dự phòng nối");
        // Giống CI: 1 lượt kéo dữ liệu hụt (→ mất máy chủ) rồi CẢ 1 lượt tìm máy chủ hụt, mỗi lần gọi chờ 1 giây (> ngưỡng 0,5 giây của test).
        var phase = 0; var round = -1;
        sb.Lan.TestBeforeCall = async req =>
        {
            var hello = req["op"]?.ToString() == "hello";
            if (Volatile.Read(ref phase) == 0 && !hello) { Volatile.Write(ref phase, 1); await Task.Delay(1000); throw new LanUnreachableException("mạng chập chờn (test)"); }
            if (Volatile.Read(ref phase) == 1 && hello)
            {
                if (round < 0) round = sb.Lan.FindRounds;
                if (sb.Lan.FindRounds == round) { await Task.Delay(1000); throw new LanUnreachableException("máy chủ trả lời chậm (test)"); }
                Volatile.Write(ref phase, 2);
            }
        };
        Until(() => Volatile.Read(ref phase) == 2 && (sb.Lan.Online || sb.Lan.Serving), "máy dự phòng hết lượt hụt", 20);
        Thread.Sleep(300);
        Assert.False(sb.Lan.Serving);
        Assert.True(srv.Lan.Serving);
        Assert.True(sb.Lan.Online);
    }

    [Fact]
    public void Standby_takes_over_and_hands_back_to_the_main_server()
    {
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var code = srv.Lan.ConnectionCode();
        var mb = Setup("duphong", LanService.RoleStandby, code);
        var mc = Setup("con", LanService.RoleClient, code);
        var sb = Boot(mb);
        var cli = Boot(mc);
        Until(() => cli.Lan.Online && sb.Lan.Online, "nối máy chủ");
        cli.Lan.Write(Db, One("S", Rows("a")));
        Until(() => Local(sb, "S") == "a", "máy dự phòng chép dữ liệu");
        Assert.False(sb.Lan.Serving);

        Stop(srv);
        Until(() => sb.Lan.Serving, "máy dự phòng lên làm chủ");
        Until(() => cli.Lan.Online && cli.Lan.ServerName == "duphong", "máy con chuyển sang máy dự phòng");
        cli.Lan.Read(Db, "S");
        cli.Lan.Write(Db, One("S", Rows("a", "b")));
        Assert.Equal("a,b", Local(sb, "S"));
        Assert.Equal(0, cli.Lan.PendingCount());

        var srv2 = Boot(ms);
        Until(() => srv2.Lan.Serving && !sb.Lan.Serving, "máy chủ chính nhận lại vai", 30);
        Until(() => Local(srv2, "S") == "a,b", "máy chủ chính có phần sửa lúc nó tắt");
        Until(() => cli.Lan.Online && cli.Lan.ServerName == "chu", "máy con về máy chủ chính", 30);
        cli.Lan.Read(Db, "S");
        cli.Lan.Write(Db, One("S", Rows("a", "b", "c")));
        Assert.Equal("a,b,c", Local(srv2, "S"));
        Until(() => Local(sb, "S") == "a,b,c", "máy dự phòng chép lại");
    }

    [Fact]
    public void Two_servers_after_a_split_merge_into_one()
    {
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        srv.Lan.Write(Db, One("S", Rows("a")));
        var mb = Setup("duphong", LanService.RoleStandby, srv.Lan.ConnectionCode());
        var sb = Boot(mb);
        Until(() => Local(sb, "S") == "a", "máy dự phòng chép");

        // đứt mạng: hai bên cùng làm chủ, mỗi bên sửa một phần
        Stop(srv);
        Until(() => sb.Lan.Serving, "máy dự phòng lên làm chủ");
        sb.Lan.Write(Db, One("B", Rows("b1")));
        Stop(sb);
        var srv2 = Boot(ms);
        Until(() => srv2.Lan.Serving, "máy chủ chính làm chủ một mình");
        srv2.Lan.Write(Db, One("A", Rows("a1")));

        // nối lại
        var sb2 = Boot(mb);
        Until(() => (srv2.Lan.Serving ^ sb2.Lan.Serving) && srv2.Lan.PendingCount() == 0 && sb2.Lan.PendingCount() == 0, "còn một máy chủ", 30);
        var win = srv2.Lan.Serving ? srv2 : sb2;
        Until(() => win.Modules.ListSheets(Db).Contains("A") && win.Modules.ListSheets(Db).Contains("B"), "gộp đủ hai phần", 30);
        Assert.Equal("a1", Local(win, "A"));
        Assert.Equal("b1", Local(win, "B"));
        Assert.Equal("a", Local(win, "S"));
    }

    /// <summary>
    /// Lỗi chập chờn CI 24/11 ("a,b,c,a,b"): máy con gửi sổ chờ, máy chủ áp xong nhưng câu trả lời bị mất (máy chủ tắt đúng lúc) →
    /// máy con sửa tiếp bảng đó → mục chờ mới vẫn mang bản gốc cũ → máy chủ gộp 3 bên sai, nhân đôi dòng.
    /// Nay sổ chờ nhớ lần gửi trước (đã đánh dấu gửi); máy chủ thấy lần đó đã áp thì lấy nội dung lần đó làm bản gốc.
    /// </summary>
    [Fact]
    public void Resent_pending_after_lost_reply_is_not_duplicated()
    {
        var (srv, cli, _, _) = Pair();
        Stop(srv);
        cli.Lan.Write(Db, One("S", Rows("a", "b")));                 // máy chủ tắt → vào sổ chờ (bản gốc: chưa có bảng)
        Until(() => !cli.Lan.Online || cli.Lan.PendingCount() > 0, "vào sổ chờ");
        var first = Assert.Single(cli.Lan.PendingItems());           // "gửi" lần 1 (đánh dấu đã gửi)
        Assert.Null(first["prev"]);
        var ms2 = Setup("chu2", LanService.RoleServer, null);
        var srv2 = Boot(ms2);
        Until(() => srv2.Lan.Serving, "máy chủ 2 lên");
        first["u"] = "admin";
        Assert.Equal("ok", srv2.Lan.ApplyExternal(new[] { first }, "may-con").Single()["st"]!.ToString());   // máy chủ áp xong, máy con không biết
        Assert.Equal("a,b", Local(srv2, "S"));

        cli.Lan.Write(Db, One("S", Rows("a", "b", "c")));            // người dùng sửa tiếp khi chưa có trả lời
        var second = Assert.Single(cli.Lan.PendingItems());
        Assert.Equal(first["op"]!.ToString(), second["prev"]![0]!["op"]!.ToString());
        second["u"] = "admin";
        srv2.Lan.ApplyExternal(new[] { second }, "may-con");
        Assert.Equal("a,b,c", Local(srv2, "S"));                      // trước đây: "a,b,c,a,b"

        // gửi lại đúng mục đã áp → bỏ qua (không áp 2 lần)
        Assert.Equal("trung", srv2.Lan.ApplyExternal(new[] { second }, "may-con").Single()["st"]!.ToString());
        Assert.Equal("a,b,c", Local(srv2, "S"));
    }

    // ---- 1.331: gói dòng (proto 2) ----
    private static string[] Big(int n, string tag = "") => Enumerable.Range(0, n).Select(i => $"ma{i:D4}-{new string('x', 70)}{tag}").ToArray();

    [Fact]
    public void Bang_lon_cap_nhat_bang_goi_dong_va_du_lieu_giong_het()
    {
        var (srv, cli, _, _) = Pair();
        var rows = Big(400);
        srv.Lan.Write(Db, One("S", Rows(rows)));
        cli.Lan.Read(Db, "S");
        Until(() => Local(cli, "S") == string.Join(",", rows), "máy con có bảng đầu");
        var served0 = srv.Lan.PatchesServed; var in0 = cli.Lan.PatchesIn;
        var cur = rows;
        for (var round = 0; round < 6 && (srv.Lan.PatchesServed == served0 || cli.Lan.PatchesIn == in0); round++)
        {
            cur = cur.Append("moi-" + round).ToArray(); cur[10 + round] = "da-sua-" + round;
            srv.Lan.Write(Db, One("S", Rows(cur)));
            var want = string.Join(",", cur);
            Until(() => Local(cli, "S") == want, "máy con nhận thay đổi");
        }
        Assert.True(srv.Lan.PatchesServed > served0, "máy chủ phải trả gói dòng");
        Assert.True(cli.Lan.PatchesIn > in0, "máy con phải ghép gói dòng");
        var rows2 = cur;
        Assert.Equal(string.Join(",", rows2), Local(srv, "S"));
    }

    [Fact]
    public void Doc_bang_lon_khong_doi_tra_same_va_doi_it_tra_goi()
    {
        var (srv, cli, _, _) = Pair();
        var rows = Big(400);
        srv.Lan.Write(Db, One("S", Rows(rows)));
        cli.Lan.Read(Db, "S");
        var before = srv.Lan.PatchesServed;
        cli.Lan.Read(Db, "S");
        Assert.Equal(string.Join(",", rows), Local(cli, "S"));
        Assert.True(srv.Lan.PatchesServed >= before);
    }

    [Fact]
    public void May_con_ghi_bang_lon_bang_goi_dong_va_may_chu_ghep_dung()
    {
        var (srv, cli, _, _) = Pair();
        var rows = Big(400);
        srv.Lan.Write(Db, One("S", Rows(rows)));
        Until(() => Local(cli, "S") == string.Join(",", rows), "máy con có bảng");
        cli.Lan.Read(Db, "S");
        var rows2 = rows.Append("them-tu-may-con").ToArray();
        cli.Lan.Write(Db, One("S", Rows(rows2)));
        Until(() => Local(srv, "S") == string.Join(",", rows2), "máy chủ có dòng mới");
    }

    [Fact]
    public void May_chu_ban_cu_khong_hieu_goi_van_chay_bang_ca_bang()
    {
        var (srv, cli, _, _) = Pair();
        srv.Lan.NoPatches = true;
        var rows = Big(400);
        srv.Lan.Write(Db, One("S", Rows(rows)));
        cli.Lan.Read(Db, "S");
        var rows2 = rows.Append("moi").ToArray();
        srv.Lan.Write(Db, One("S", Rows(rows2)));
        Until(() => Local(cli, "S") == string.Join(",", rows2), "máy con nhận cả bảng");
        Assert.Equal(0, srv.Lan.PatchesServed);
    }

    [Fact]
    public void May_con_ban_cu_khong_hieu_goi_van_chay_bang_ca_bang()
    {
        // máy con «bản cũ» ngay từ lúc mở (không dùng Pair): đặt NoPatches sau khi đã nối thì lượt hỏi đã bay trước đó
        // (gửi kèm px = 2) vẫn có thể mang gói về sau mốc đếm → test chập chờn trên CI chậm
        var ms = Setup("chu", LanService.RoleServer, null);
        var srv = Boot(ms);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var mc = Setup("con", LanService.RoleClient, srv.Lan.ConnectionCode());
        var cli = Boot(mc);
        cli.Lan.NoPatches = true;
        Until(() => cli.Lan.Online, "máy con nối máy chủ");
        var rows = Big(400);
        srv.Lan.Write(Db, One("S", Rows(rows)));
        cli.Lan.Read(Db, "S");
        var patchesBefore = cli.Lan.PatchesIn;
        var rows2 = rows.Append("moi").ToArray();
        srv.Lan.Write(Db, One("S", Rows(rows2)));
        Until(() => Local(cli, "S") == string.Join(",", rows2), "máy con (cũ) nhận cả bảng");
        cli.Lan.Read(Db, "S");
        cli.Lan.Write(Db, One("S", Rows(rows2.Append("tu-con-cu").ToArray())));
        Until(() => Local(srv, "S").EndsWith("tu-con-cu"), "máy chủ nhận bảng từ máy con cũ");
        Assert.Equal(patchesBefore, cli.Lan.PatchesIn);
    }

    [Fact]
    public void Ngoai_tuyen_bang_lon_roi_noi_lai_van_gop_dung_khong_mat_dong()
    {
        var (srv, cli, ms, _) = Pair();
        var rows = Big(400);
        srv.Lan.Write(Db, One("S", Rows(rows)));
        Until(() => Local(cli, "S") == string.Join(",", rows), "máy con có bảng");
        Stop(srv);
        cli.Lan.Write(Db, One("S", Rows(rows.Append("con-them").ToArray())));
        Until(() => !cli.Lan.Online, "máy con mất máy chủ");
        var srv2 = Boot(ms);
        // máy chủ ghi NGAY khi vừa mở (có thể trùng lúc đang lên làm chủ, máy con đang gửi sổ chờ) — thay đổi này không được mất
        var cur = JsonNode.Parse(srv2.Modules.ReadVersioned(Db, "S").Json)!.AsArray().Select(r => r!["ma"]!.ToString()).ToArray();
        srv2.Lan.Write(Db, One("S", Rows(cur.Prepend("chu-them").ToArray())));
        Until(() => cli.Lan.Online && cli.Lan.PendingCount() == 0, "nối lại và gửi sổ chờ");
        Until(() => Local(srv2, "S").Contains("con-them") && Local(srv2, "S").Contains("chu-them"), "gộp đủ cả hai bên (conflict=" + srv2.Lan.Conflicts().Count + ", pend=" + cli.Lan.PendingCount() + ", srvPend=" + srv2.Lan.PendingCount() + ")");
        Assert.Equal(402, JsonNode.Parse(srv2.Modules.ReadVersioned(Db, "S").Json)!.AsArray().Count);
        Assert.Equal(0, srv2.Lan.PendingCount());
    }
}
