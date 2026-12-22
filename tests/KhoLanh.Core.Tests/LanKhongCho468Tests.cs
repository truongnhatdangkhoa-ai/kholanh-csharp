using System.Diagnostics;
using System.Net;
using System.Net.Sockets;
using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Modules;
using KhoLanh.Core.TroLy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.468 — máy yếu: đồng bộ LAN chậm KHÔNG được làm giao diện đứng; dữ liệu vẫn đúng, ghi trên bản cũ vẫn bị chặn.</summary>
public class LanKhongCho468Tests : IDisposable
{
    private const string Db = "ton-kho-an-an";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "klcs-468-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }
    private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    private AppServices Boot(string name, string role, string? code, double speed)
    {
        var path = Path.Combine(_root, name, "kho.db"); var port = FreePort();
        var a = new AppServices(path);
        a.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); a.Auth.Login("admin", "matkhau1");
        a.Settings.Set("lan_addrs", $"127.0.0.1:{port}"); a.Settings.Set("lan_name", name);
        LanService.Configure(a.Settings, a.Session, role, code, port);
        var s = new AppServices(path); s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = speed; s.Lan.Start(); _live.Add(s); return s;
    }
    private static void Until(Func<bool> ok, string what, int seconds = 20)
    {
        var end = DateTime.Now.AddSeconds(seconds);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(20); }
        Assert.Fail("Hết giờ chờ: " + what);
    }
    private static JsonArray Rows(params string[] n) => new(n.Select(x => (JsonNode)new JsonObject { ["ma"] = x }).ToArray());
    private static string Names(string json) => string.Join(",", JsonNode.Parse(json)!.AsArray().Select(r => r!["ma"]!.ToString()));
    private static void W(AppServices s, string sheet, params string[] n) => s.Lan.Write(Db, new Dictionary<string, JsonArray?> { [sheet] = Rows(n) });

    /// <summary>Máy chủ + máy con đã nhận bảng A = a1; máy con chỉ nhận nền 15 giây / lần.</summary>
    private (AppServices srv, AppServices cli) Pair()
    {
        var srv = Boot("chu", LanService.RoleServer, null, 0.05);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        W(srv, "A", "a1");
        var cli = Boot("con", LanService.RoleClient, srv.Lan.ConnectionCode(), 1.0);
        Until(() => cli.Lan.Online && cli.Lan.PullsApplied > 0, "máy con nối");
        return (srv, cli);
    }
    private static void Tre(AppServices cli, Func<int> ms) =>
        cli.Lan.TestBeforeCall = async r => { if (r["op"]?.ToString() == "changes" && ms() is > 0 and var d) await Task.Delay(d); };

    [Fact]
    public void Tai_trang_khong_cho_dong_bo_cham_va_bao_khi_co_du_lieu_moi()
    {
        var (srv, cli) = Pair();
        cli.Lan.ChoToiDaMs = 300;
        var lag = 3000; Tre(cli, () => lag);
        W(srv, "A", "a2");
        var bao = new List<string>(); cli.Lan.DuLieuMoi += d => { lock (bao) bao.AddRange(d); };
        using (LanService.DocNhanh())
        {
            var sw = Stopwatch.StartNew();
            Assert.Equal("a1", Names(cli.Lan.Read(Db, "A")));
            Assert.InRange(sw.ElapsedMilliseconds, 0, 1500);
            sw.Restart();
            for (var i = 0; i < 20; i++) cli.Lan.Read(Db, "A");   // đang đồng bộ: các lần đọc sau không chờ lại
            cli.Lan.List(Db);
            Assert.InRange(sw.ElapsedMilliseconds, 0, 1000);
        }
        Until(() => { lock (bao) return bao.Contains(Db); }, "báo dữ liệu mới");
        lag = 0;
        Assert.Equal("a2", Names(cli.Lan.Read(Db, "A")));
    }

    [Fact]
    public void Luong_khac_van_cho_dung_ban_moi_nhat()
    {
        var (srv, cli) = Pair();
        Tre(cli, () => 2500);   // lâu hơn FreshWindow (2 giây): người đang chờ vẫn nhận kết quả, không gọi máy chủ thêm cho từng bảng
        W(srv, "A", "a2");
        Assert.Equal("a2", Names(cli.Lan.Read(Db, "A")));
    }

    [Fact]
    public void Ghi_tren_ban_cu_van_bi_chan_khong_de_du_lieu_may_khac()
    {
        var (srv, cli) = Pair();
        cli.Lan.ChoToiDaMs = 100; Tre(cli, () => 2500);
        W(srv, "A", "a2");
        using (LanService.DocNhanh()) Assert.Equal("a1", Names(cli.Lan.Read(Db, "A")));
        var sw = Stopwatch.StartNew();
        Assert.Throws<SheetConflictException>(() => W(cli, "A", "a1", "con"));
        Assert.True(sw.ElapsedMilliseconds < 2000, "lưu không được chờ lượt đồng bộ đang tải");
        Assert.Equal("a2", Names(srv.Lan.Read(Db, "A")));
        // sau khi bị báo trùng: tải trang lấy đúng bản mới nhất (không lại bản cũ → lặp mãi)
        using (LanService.DocNhanh()) Assert.Equal("a2", Names(cli.Lan.Read(Db, "A")));
        W(cli, "A", "a2", "con");
        Assert.Equal("a2,con", Names(srv.Lan.Read(Db, "A")));
    }

    [Theory]
    [InlineData(false)]
    [InlineData(true)]
    public void May_chu_doi_nhiem_ky_doc_ban_cu_roi_ghi_kiem_theo_noi_dung(bool mayChuDoi)
    {
        var (srv, cli) = Pair();
        cli.Settings.Set("lan_sync_epoch", "-1");   // như lúc máy chủ vừa khởi động lại: phải tải đủ
        cli.Lan.ChoToiDaMs = 100; Tre(cli, () => 1000);
        if (mayChuDoi) W(srv, "A", "a2");
        using (LanService.DocNhanh()) Assert.Equal("a1", Names(cli.Lan.Read(Db, "A")));
        if (mayChuDoi) { Assert.Throws<SheetConflictException>(() => W(cli, "A", "con")); Assert.Equal("a2", Names(srv.Lan.Read(Db, "A"))); }
        else { W(cli, "A", "con"); Assert.Equal("con", Names(srv.Lan.Read(Db, "A"))); }
    }

    [Fact]
    public void Ap_nhieu_bang_theo_goi_giu_bang_vua_luu()
    {
        var (srv, cli) = Pair();
        for (var i = 0; i < 130; i++) W(srv, "S" + i, "v" + i);
        W(srv, "A", "a2");
        cli.Lan.Read(Db, "A");
        cli.Lan.TestAfterPullResponse = () => { cli.Lan.TestAfterPullResponse = null; W(cli, "S7", "cua-con"); return Task.CompletedTask; };
        W(srv, "S129", "moi");
        Thread.Sleep(2200);
        Assert.Equal("moi", Names(cli.Lan.Read(Db, "S129")));
        Assert.Equal("cua-con", Names(cli.Modules.ReadSheetJson(Db, "S7")));
        for (var i = 0; i < 129; i++) if (i != 7) Assert.Equal("v" + i, Names(cli.Modules.ReadSheetJson(Db, "S" + i)));
        Assert.Equal(srv.Modules.CurrentSeq(), cli.Modules.CurrentSeq());
    }

    [Fact]
    public void Dang_xuat_file_thi_dong_bo_nen_hoan_lai()
    {
        var srv = Boot("chu", LanService.RoleServer, null, 0.05);
        Until(() => srv.Lan.Serving, "máy chủ lên");
        var cli = Boot("con", LanService.RoleClient, srv.Lan.ConnectionCode(), 0.05);   // nhận nền ~0,75 giây / lần, nhường tối đa 6 giây
        Until(() => cli.Lan.Online && cli.Lan.PullsApplied > 0, "máy con nối");
        using (cli.Lan.Nhuong())
        {
            Thread.Sleep(300);
            W(srv, "A", "a1");
            Thread.Sleep(2500);
            Assert.Equal("[]", cli.Modules.ReadSheetJson(Db, "A"));
            Assert.Equal("a1", Names(cli.Lan.Read(Db, "A")));   // việc xuất cần số liệu thì vẫn đọc được bản mới
            W(srv, "A", "a2");
        }
        Until(() => Names(cli.Modules.ReadSheetJson(Db, "A")) == "a2", "xuất xong thì đồng bộ tiếp");
    }

    [Fact]
    public void Cham_log_ghi_rieng_mang_va_ghi_dia()
    {
        var d = new LanService.DoDongBo { Mang = 12300, Dia = 4100, Bang = 5, Ghi = 3, Chu = 2_000_000, TaiDu = true };
        d.Lon("tong-hop/X", 1_500_000);
        Assert.Equal("LAN · tải đủ · mạng 12.3 s · ghép 0.0 s · ghi đĩa 4.1 s · 5 bảng (ghi 3) 2.0 MB · lớn: tong-hop/X 1.5", d.ToString());
        var g = Perf.Summary(new[] { new Perf.Entry(DateTime.Now, "Đồng bộ LAN", "nhận thay đổi" + Perf.TimingMark + d, 16400, 5, "m", "v") }).Single();
        Assert.Equal("nhận thay đổi", g.Detail);
    }
}
