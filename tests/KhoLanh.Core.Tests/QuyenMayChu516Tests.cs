using System.Net;
using System.Net.Sockets;
using System.Reflection;
using KhoLanh.Core;
using KhoLanh.Core.Lan;
using KhoLanh.Core.LichXuat;
using KhoLanh.Core.Models;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.516: máy chủ kiểm quyền theo database — database nào chưa khai mục quyền thì chỉ Quản trị ghi được
/// (Quản lý ở máy con thêm lịch xuất bị từ chối dù được quyền Sửa).</summary>
public class QuyenMayChu516Tests : IDisposable
{
    private readonly string _root = Path.Combine(Path.GetTempPath(), "klcs-qmc516-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private static User U(string role, params (string Key, string Level)[] p) => new()
    { Username = "u", Role = role, IsActive = true, Permissions = p.Length == 0 ? null! : Perm.Serialize(p.ToDictionary(x => x.Key, x => x.Level)) };

    [Fact]
    public void Quan_ly_ghi_duoc_moi_database_nghiep_vu_qua_may_chu()
    {
        // mọi hằng tên database trong lõi: module mới quên khai quyền → test này đỏ
        string[] heThong = { "he-thong", "tro-ly", "dien-thoai" };   // máy / hệ thống tự ghi, không phải thao tác của người dùng
        var dbs = typeof(AppServices).Assembly.GetTypes().SelectMany(t => t.GetFields(BindingFlags.Public | BindingFlags.NonPublic | BindingFlags.Static | BindingFlags.DeclaredOnly))
            .Where(f => f.IsLiteral && f.FieldType == typeof(string) && (f.Name.StartsWith("Db") || f.Name.EndsWith("Db")) && f.Name != "DbFileName")
            .Select(f => (string)f.GetRawConstantValue()!).Distinct().Except(heThong).ToList();
        Assert.Contains("lichxuat", dbs); Assert.Contains("nxt-bot-sot", dbs); Assert.Contains("cham-cong", dbs);
        var ql = U(Roles.Manager);
        Assert.Empty(dbs.Where(d => !LanService.CanAccess(ql, d, true) || !LanService.CanAccess(ql, d, false)));
    }

    [Theory]
    [InlineData("lichxuat", "lx")]
    [InlineData("nxt-bot-sot", "m3sk")]
    [InlineData("cham-cong", "m24cc")]
    [InlineData("xuat-kiem", "m5")]
    [InlineData("ton-kho-an-an", "m1")]
    [InlineData("ton-kho-an-an", "m1vtb")]
    [InlineData("ton-kho-an-an", "m3sk")]
    [InlineData("ton-kho-an-an", "dkpl")]
    [InlineData("ton-kho-gui", "dkpl")]
    [InlineData("tong-hop", "m3dm")]
    public void Dung_quyen_Sua_cua_muc_do_thi_ghi_duoc(string db, string key)
    {
        Assert.True(LanService.CanAccess(U(Roles.Staff, (key, Perm.Edit)), db, true));
        if (key != "dkpl") Assert.True(LanService.CanAccess(U(Roles.Staff, (key, Perm.View)), db, false));
        Assert.False(LanService.CanAccess(U(Roles.Staff, (key, Perm.View), ("m14", Perm.Edit)), db, true));
    }

    [Fact]
    public void Bang_he_thong_va_tuy_chon_giao_dien()
    {
        var nv = U(Roles.Staff, ("m14", Perm.View));
        Assert.True(LanService.CanAccess(nv, "cai-dat-tai-khoan", true));    // ghim, thứ tự menu đi theo tài khoản
        Assert.False(LanService.CanAccess(nv, "dien-thoai", true));
        Assert.False(LanService.CanAccess(nv, "database-la", true));
    }

    private static int FreePort() { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var p = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }

    private AppServices May(string name, string role, string? code)
    {
        var path = Path.Combine(_root, name, "kho.db"); var port = FreePort();
        var s = new AppServices(path);
        s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); s.Auth.Login("admin", "matkhau1");
        s.Auth.CreateUser("quanly", "Quản lý", "matkhau2", Roles.Manager);
        s.Settings.Set("lan_addrs", $"127.0.0.1:{port}"); s.Settings.Set("lan_name", name);
        LanService.Configure(s.Settings, s.Session, role, code, port);
        s = new AppServices(path); _live.Add(s);   // cấu hình LAN đọc lúc mở app
        s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = 0.05; s.Lan.Start();
        return s;
    }

    private static void Until(Func<bool> ok, string what)
    {
        var end = DateTime.Now.AddSeconds(15);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(30); }
        Assert.Fail("Hết giờ chờ: " + what);
    }

    [Fact]
    public void Quan_ly_o_may_con_nhap_nhanh_lich_xuat_va_luu_len_may_chu()
    {
        var srv = May("chu", LanService.RoleServer, null); Until(() => srv.Lan.Serving, "máy chủ lên");
        var cli = May("con", LanService.RoleClient, srv.Lan.ConnectionCode()); Until(() => cli.Lan.Online, "máy con nối máy chủ");
        cli.Auth.Login("quanly", "matkhau2");
        cli.LichXuat.Load();
        var ngay = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd");
        var r = cli.LichXuat.AddQuick(new[] { new LichXuatCore.QuickRow(ngay, "LSX 26.12.516", "plan", "") });
        Assert.Single(r.Added);
        Assert.Contains("26.12.516", srv.Modules.ReadVersioned(LichXuatCore.Db, LichXuatCore.Sheet).Json);
        // phần khác của Quản lý cũng bị cùng lỗi: tùy chọn giao diện đi theo tài khoản
        cli.UserPrefs.Set("quanly", "thu", "1");
        Assert.Contains("quanly", srv.Modules.ReadVersioned(KhoLanh.Core.Services.UserPrefs.Db, KhoLanh.Core.Services.UserPrefs.Sheet).Json);
        cli.LichXuat.Update(cli.LichXuat.Rows.Single().Id, new LichXuatService.Input { Ngay = ngay, Lsx = "LSX 26.12.517", TrangThai = "plan" });
        Assert.Contains("26.12.517", srv.Modules.ReadVersioned(LichXuatCore.Db, LichXuatCore.Sheet).Json);
    }
}
