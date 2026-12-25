using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using KhoLanh.Core;
using KhoLanh.Core.DuPhong;
using KhoLanh.Core.Lan;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.Tests.DuPhong489Tests;

namespace KhoLanh.Core.Tests;

/// <summary>1.490: máy chủ tắt → máy con tự nhận dữ liệu mới nhất từ database dự phòng; máy chủ bật lại thì nối và gộp như cũ.</summary>
public class DuPhongMayCon490Tests : IDisposable
{
    private const string Db = "vi-tri";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kl-dp490-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();
    private readonly SupabaseGia _g = new();
    private readonly Dictionary<AppServices, DuPhongService> _dp = new();

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private string Cai(string ten, string vai, string? ma)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var path = Path.Combine(_root, ten, "kho.db");
        var s = new AppServices(path);
        s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); s.Auth.Login("admin", "matkhau1");
        s.Settings.Set("lan_addrs", $"127.0.0.1:{port}"); s.Settings.Set("lan_name", ten);
        LanService.Configure(s.Settings, s.Session, vai, ma, port);
        return path;
    }

    private AppServices Mo(string path)
    {
        var s = new AppServices(path);
        s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = 0.05;
        var d = new DuPhongService(() => s.Lan, s.Modules, s.Settings, s.Session, _g);
        d.Noi(s.Lan); _dp[s] = d;
        s.Lan.Start(); _live.Add(s);
        return s;
    }

    private void Tat(AppServices s) { s.Lan.Dispose(); _live.Remove(s); }

    private static void Cho(Func<bool> ok, string viec)
    {
        var end = DateTime.Now.AddSeconds(15);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(30); }
        Assert.Fail("Hết giờ chờ: " + viec);
    }

    private static void Ghi(AppServices s, string sheet, params string[] ma)
    {
        s.Lan.Read(Db, sheet);
        s.Lan.Write(Db, new Dictionary<string, JsonArray?> { [sheet] = new JsonArray(ma.Select(m => (JsonNode)new JsonObject { ["ma"] = m }).ToArray()) });
    }
    private static string Doc(AppServices s, string sheet) => string.Join(",", JsonNode.Parse(s.Modules.ReadVersioned(Db, sheet).Json)!.AsArray().Select(r => r!["ma"]!.ToString()));

    /// <summary>Máy chủ + máy con đã nối, máy con đã nhận địa chỉ database dự phòng.</summary>
    private (AppServices Chu, AppServices Con, string PChu, string PCon) Cap()
    {
        var pc = Cai("chu", LanService.RoleServer, null);
        var chu = Mo(pc); Cho(() => chu.Lan.Serving, "máy chủ lên");
        _dp[chu].Luu(Url, "sb_publishable_abcdefghijklmnop123456", true);
        Ghi(chu, "A", "a1"); Ghi(chu, "B", "b1");
        var pm = Cai("con", LanService.RoleClient, chu.Lan.ConnectionCode());
        var con = Mo(pm);
        Cho(() => con.Lan.Online && Doc(con, "B") == "b1" && _dp[con].ConSan && con.Settings.Get("lan_last_seq") == chu.Modules.CurrentSeq().ToString(), "máy con nhận đủ");
        return (chu, con, pc, pm);
    }

    [Fact]
    public async Task May_con_mo_luc_may_chu_tat_thay_du_lieu_moi_nhat_roi_gop_lai()
    {
        var (chu, con, pc, pm) = Cap();
        Tat(con);
        // máy con đang tắt, máy chủ làm tiếp rồi tắt
        Ghi(chu, "A", "a1", "a2"); Ghi(chu, "C", "c1");
        chu.Lan.Write(Db, new Dictionary<string, JsonArray?> { ["B"] = null });
        await _dp[chu].ChayAsync(); Tat(chu);

        con = Mo(pm);
        Cho(() => con.Lan.DungDuPhong, "máy con dùng bản dự phòng");
        Assert.False(con.Lan.Online);
        Assert.Equal("a1,a2", Doc(con, "A")); Assert.Equal("c1", Doc(con, "C")); Assert.DoesNotContain("B", con.Modules.ListSheets(Db));
        Assert.Equal("Bản dự phòng", con.Lan.SyncState().Label);
        Assert.Contains("bản dự phòng", con.Lan.Short);
        Assert.Equal(chu.Modules.ReadVersioned(Db, "A").Version, con.Modules.ReadVersioned(Db, "A").Version);

        // sửa ban đêm: giữ ở máy con, không ghi lên Supabase, lượt nhận sau không đè
        var truoc = _g.Lenh.Count(x => x == "kl_chep");
        Ghi(con, "A", "a1", "a2", "dem");
        con.Lan.RetryNow(); var hoi = _g.Lenh.Count(x => x == "kl_trang_thai"); Cho(() => _g.Lenh.Count(x => x == "kl_trang_thai") > hoi, "hỏi lại");
        Assert.Equal("a1,a2,dem", Doc(con, "A")); Assert.Equal(truoc, _g.Lenh.Count(x => x == "kl_chep"));

        // sáng: máy chủ bật → phần sửa lên thẳng, không thành trùng sửa
        chu = Mo(pc);
        Cho(() => con.Lan.Online && con.Lan.PendingCount() == 0 && Doc(chu, "A") == "a1,a2,dem", "gộp lại");
        Assert.Equal(0, chu.Lan.ConflictCount());
        Cho(() => con.Lan.OfflineSource.Length == 0, "bỏ nhãn bản dự phòng");
        Ghi(con, "A", "a1"); Assert.Equal("a1", Doc(chu, "A"));   // ghi tiếp bình thường, không báo trùng nhầm
    }

    [Fact]
    public async Task Chi_tai_bang_khac()
    {
        var (chu, con, _, _) = Cap();
        await _dp[chu].ChayAsync();
        Tat(con); Ghi(chu, "A", "a9"); await _dp[chu].ChayAsync(); Tat(chu);
        con = Mo(Path.Combine(_root, "con", "kho.db"));
        Cho(() => con.Lan.DungDuPhong && Doc(con, "A") == "a9", "nhận bản mới");
        var tai = _g.Lenh.Select((x, i) => (x, i)).Where(x => x.x == "kl_tai").Select(x => JsonNode.Parse(_g.Than[x.i])!["p_bang"]!.AsArray().Count).ToList();
        Assert.Equal(new[] { 1 }, tai);
        Assert.Equal("b1", Doc(con, "B"));
    }

    [Fact]
    public async Task Ban_sao_cu_hon_thi_khong_lui()
    {
        var (chu, con, _, _) = Cap();
        await _dp[chu].ChayAsync();
        Ghi(chu, "A", "moi"); Cho(() => Doc(con, "A") == "moi" && con.Settings.Get("lan_last_seq") == chu.Modules.CurrentSeq().ToString(), "máy con nhận");   // máy chủ không kịp chép bản này lên
        Tat(chu); Cho(() => !con.Lan.Online, "mất máy chủ");
        Assert.False(await _dp[con].NhanAsync());
        Assert.Equal("moi", Doc(con, "A")); Assert.False(con.Lan.DungDuPhong);
    }

    [Fact]
    public async Task May_chu_vua_len_nhiem_ky_moi_chua_chep_du_thi_khong_dung()
    {
        var (chu, con, _, _) = Cap();
        await _dp[chu].ChayAsync(); Tat(chu); Cho(() => !con.Lan.Online, "mất máy chủ");
        _g.Ky++;
        Assert.False(await _dp[con].NhanAsync());
        _g.KyXong = _g.Ky;   // chép đủ rồi → nhiệm kỳ mới, dùng được
        Assert.True(await _dp[con].NhanAsync());
        Assert.Equal("a1", Doc(con, "A"));
    }

    [Fact]
    public void Tat_o_may_chu_thi_may_con_bo_dia_chi()
    {
        var (chu, con, _, _) = Cap();
        _dp[chu].Tat();
        Cho(() => { con.Lan.Read(Db, "A"); return !_dp[con].ConSan; }, "máy con bỏ địa chỉ");
    }
}
