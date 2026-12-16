using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.NapGoc;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.436: lưu file Excel gốc của mọi lần nạp, chung trên máy chủ, giữ 45 ngày / tối đa 2 GB.</summary>
public class NapGoc436Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-napgoc-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private static readonly DateTime T0 = new(2026, 12, 1, 3, 0, 0, DateTimeKind.Utc);

    public NapGoc436Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }

    public void Dispose()
    {
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_dir, true); } catch { }
    }

    private NapGocService Svc(string name, bool local) => new(Path.Combine(_dir, name), _s.Session, () => null) { LocalOverride = local };
    private static byte[] Bytes(string s) => System.Text.Encoding.UTF8.GetBytes(s);

    [Fact]
    public void Default_keeps_45_days_and_2_GB()
    {
        var c = new GocCaiDat();
        Assert.Equal(45, c.Ngay);
        Assert.Equal(2, c.Gb);
        Assert.Contains(45, GocCaiDat.NgayChon);
        Assert.Equal(45, Svc("a", true).Store.CaiDat().Ngay);
    }

    [Fact]
    public void Same_content_is_stored_once_and_both_imports_are_logged()
    {
        var s = Svc("a", true);
        var a = s.Save(Bytes("noi dung A"), "TonKho_01.xlsx", 10, "ton-kho-an-an", "Tồn kho An An", "m1", nowUtc: T0);
        var b = s.Save(Bytes("noi dung A"), "TonKho_01 (copy).xlsx", 10, "ton-kho-an-an", "Tồn kho An An", "m1", nowUtc: T0.AddHours(1));
        Assert.Equal(a.Sha, b.Sha);
        Assert.Equal(GocEntry.Co, a.St);
        Assert.Equal((10L, 1), s.Store.Usage());
        Assert.Equal(2, s.List().Count);
        Assert.Equal(Bytes("noi dung A"), s.Lay(b));
    }

    [Fact]
    public void Files_older_than_45_days_are_deleted_but_log_lines_stay()
    {
        var s = Svc("a", true);
        var old = s.Save(Bytes("cu"), "cu.xlsx", 2, "cham-cong", "Chấm công", "m24cc", nowUtc: T0);
        var moi = s.Save(Bytes("moi"), "moi.xlsx", 3, "cham-cong", "Chấm công", "m24cc", nowUtc: T0.AddDays(40));
        Assert.Equal(0, s.Store.Purge(T0.AddDays(44)));
        Assert.Equal(1, s.Store.Purge(T0.AddDays(46)));
        var list = s.List();
        Assert.Equal(2, list.Count);
        Assert.Equal(GocEntry.Xoa, list.Single(e => e.Id == old.Id).St);
        Assert.Equal(GocEntry.Co, list.Single(e => e.Id == moi.Id).St);
        var ex = Assert.Throws<BusinessException>(() => s.Lay(list.Single(e => e.Id == old.Id)));
        Assert.Contains("đã bị xóa", ex.Message);
    }

    [Fact]
    public void Reimporting_same_file_resets_its_45_days()
    {
        var s = Svc("a", true);
        s.Save(Bytes("x"), "x.xlsx", 1, "tong-hop", "Tổng hợp", "m3", nowUtc: T0);
        s.Save(Bytes("x"), "x.xlsx", 1, "tong-hop", "Tổng hợp", "m3", nowUtc: T0.AddDays(30));
        Assert.Equal(0, s.Store.Purge(T0.AddDays(50)));
        Assert.Equal(1, s.Store.Purge(T0.AddDays(76)));
    }

    [Fact]
    public void Over_size_cap_deletes_oldest_first()
    {
        var s = Svc("a", true);
        var a = s.Save(Bytes("1111"), "a.xlsx", 4, "m", "M", "m1", nowUtc: T0);
        var b = s.Save(Bytes("2222"), "b.xlsx", 4, "m", "M", "m1", nowUtc: T0.AddMinutes(1));
        var c = s.Save(Bytes("3333"), "c.xlsx", 4, "m", "M", "m1", nowUtc: T0.AddMinutes(2));
        s.Store.MaxBytesOverride = 8;   // thử nhỏ: 3 file × 4 byte vượt 8 byte → xóa file cũ nhất
        Assert.Equal(1, s.Store.Purge(T0.AddMinutes(3)));
        var st = s.List().ToDictionary(e => e.Id, e => e.St);
        Assert.Equal(GocEntry.Xoa, st[a.Id]);
        Assert.Equal(GocEntry.Co, st[b.Id]);
        Assert.Equal(GocEntry.Co, st[c.Id]);
        Assert.Equal((8L, 2), s.Store.Usage());
    }

    [Fact]
    public void Too_large_file_is_logged_without_content()
    {
        var s = Svc("a", true);
        var e = s.Save(null, "rat-lon.xlsx", NapGocService.MaxFile + 1, "m", "M", "m1", nowUtc: T0);
        Assert.Equal(GocEntry.Lon, e.St);
        Assert.Equal((0L, 0), s.Store.Usage());
        Assert.Contains("50 MB", Assert.Throws<BusinessException>(() => s.Lay(e)).Message);
    }

    [Fact]
    public void Staff_only_sees_files_of_modules_they_can_view()
    {
        var e = new GocEntry { Perm = "m24cc", Ten = "Chấm công" };
        var staff = new User { Username = "nv", Role = Roles.Staff };
        Assert.False(NapGocService.CanSee(staff, e));   // nhân viên mặc định không xem Chấm công
        Assert.True(NapGocService.CanSee(staff, new GocEntry { Perm = "m1" }));
        Assert.True(NapGocService.CanSee(new User { Role = Roles.Admin }, e));
        Assert.False(NapGocService.CanSee(new User { Role = Roles.Admin, IsActive = false }, e));
        Assert.False(NapGocService.CanSee(staff, new GocEntry { Perm = "" }));
    }

    [Fact]
    public void Client_uploads_to_server_and_server_filters_by_permission()
    {
        var server = Svc("chu", true);
        var admin = _s.Session.CurrentUser!;
        var client = Svc("con", false);
        client.Remote = req => server.Handle(req, admin);
        var e = client.Save(Bytes("phieu"), "phieu.xlsx", 5, "cham-cong", "Chấm công", "m24cc", user: "gia-mao", nowUtc: T0);
        Assert.Equal(GocEntry.Co, e.St);
        var onServer = server.Store.Entries().Single();
        Assert.Equal("admin", onServer.User);   // máy chủ ghi tài khoản đã gửi, không tin tên máy con khai
        Assert.Equal(Bytes("phieu"), client.Lay(client.List().Single()));
        Assert.Empty(client.ChoList());

        var staff = new User { Username = "nv", Role = Roles.Staff };
        var ds = server.Handle(new JsonObject { ["a"] = "ds" }, staff);
        Assert.Empty(ds["items"]!.AsArray());
        Assert.Throws<BusinessException>(() => server.Handle(new JsonObject { ["a"] = "lay", ["id"] = onServer.Id }, staff));
        Assert.Throws<BusinessException>(() => server.Handle(new JsonObject { ["a"] = "xoa", ["id"] = onServer.Id }, staff));
        Assert.Throws<BusinessException>(() => server.Handle(new JsonObject { ["a"] = "cd", ["cfg"] = new JsonObject { ["ngay"] = 90 } }, staff));
    }

    [Fact]
    public void Server_rejects_corrupted_upload()
    {
        var server = Svc("chu", true);
        var e = new GocEntry { Id = "x1", Db = "m", Ten = "M", Perm = "m1", File = "a.xlsx", Sha = NapExcel.Sha256(Bytes("goc")), Time = "2026-12-01T03:00:00.000Z" };
        var req = new JsonObject { ["a"] = "gui", ["e"] = System.Text.Json.JsonSerializer.SerializeToNode(new { id = e.Id, db = e.Db, ten = e.Ten, perm = e.Perm, file = e.File, sha = e.Sha, time = e.Time }), ["b"] = Convert.ToBase64String(Bytes("khac")) };
        Assert.Throws<BusinessException>(() => server.Handle(req, _s.Session.CurrentUser!));
        Assert.Empty(server.Store.Entries());
    }

    [Fact]
    public void Offline_client_keeps_file_and_sends_it_later()
    {
        var server = Svc("chu", true);
        var admin = _s.Session.CurrentUser!;
        var client = Svc("con", false);
        var online = false;
        client.Remote = req => online ? server.Handle(req, admin) : null;   // null = không nối được máy chủ
        var e = client.Save(Bytes("mat mang"), "ra-dong.xlsx", 8, "bao-cao-ra-dong", "Báo cáo rã đông", "m4", nowUtc: DateTime.UtcNow);
        Assert.Equal(GocEntry.Cho, e.St);
        Assert.Single(client.ChoList());
        Assert.Equal(Bytes("mat mang"), client.Lay(e));   // file chờ vẫn tải lại được trên máy này
        Assert.Equal(0, client.GuiCho());
        online = true;
        Assert.Equal(1, client.GuiCho());
        Assert.Empty(client.ChoList());
        Assert.Equal(GocEntry.Co, server.Store.Entries().Single().St);
        Assert.Single(client.List());
    }

    [Fact]
    public void Admin_delete_and_settings()
    {
        var s = Svc("a", true);
        var e = s.Save(Bytes("xoa toi"), "x.xlsx", 7, "m", "M", "m1", nowUtc: T0);
        s.Xoa(s.List().Single());
        Assert.Equal(GocEntry.Xoa, s.List().Single().St);
        Assert.Equal((0L, 0), s.Store.Usage());
        s.LuuCaiDat(new GocCaiDat { Ngay = 90, Gb = 5 });
        Assert.Equal((90, 5), (s.CaiDat().Cfg.Ngay, s.CaiDat().Cfg.Gb));
        Assert.NotEqual("", e.Id);
    }

    [Fact]
    public void History_row_matches_its_stored_file()
    {
        var list = new List<GocEntry>
        {
            new() { Id = "1", Db = "ton-kho-an-an", Sha = "aa", Time = "2026-12-01T03:00:00.000Z", St = GocEntry.Xoa },
            new() { Id = "2", Db = "ton-kho-an-an", Sha = "aa", Time = "2026-12-10T03:00:00.000Z" },
            new() { Id = "3", Db = "ton-kho-gui", Sha = "aa", Time = "2026-12-10T03:00:00.000Z" },
        };
        Assert.Equal("1", NapGocService.Match(list, "ton-kho-an-an", "aa", "2026-12-01T03:00:01.000Z")!.Id);
        Assert.Equal("2", NapGocService.Match(list, "ton-kho-an-an", "aa", "2026-12-10T02:59:00.000Z")!.Id);
        Assert.Null(NapGocService.Match(list, "ton-kho-an-an", "bb"));
        Assert.Null(NapGocService.Match(list, "ton-kho-an-an", ""));
    }

    [Fact]
    public void Lan_handler_is_wired_and_store_lives_in_data_folder()
    {
        Assert.NotNull(_s.NapGoc);
        Assert.NotNull(_s.Lan.GocHandler);
        Assert.Equal("nap-goc", Path.GetFileName(_s.NapGoc.Store.Root));
        Assert.True(_s.Lan.GocLocal);
        Assert.NotNull(Perm.Find("napgoc"));
    }
}
