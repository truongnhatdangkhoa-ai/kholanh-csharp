using System.Text.RegularExpressions;
using KhoLanh.Core;
using KhoLanh.Core.LichXuat;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.517: phân quyền từng việc trong màn hình («m7.nap») — không ai mất quyền đang có, bỏ tích việc nào thì lõi chặn đúng việc đó.</summary>
public class PhanQuyen517Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-pq517-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public PhanQuyen517Tests() { _s = new AppServices(Path.Combine(_dir, "kho.db")); _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1"); }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static User U(string role, string? q) => new() { Username = "u", Role = role, IsActive = true, Permissions = q ?? "" };
    private static string Q(params (string K, string V)[] p) => Perm.Serialize(p.ToDictionary(x => x.K, x => x.V));
    private void Vao(string ten, string role, params (string K, string V)[] bot)
    {
        var d = new Dictionary<string, string>(Perm.Defaults(role)); foreach (var (k, v) in bot) d[k] = v;
        _s.Auth.Login("admin", "matkhau1"); _s.Auth.CreateUser(ten, ten, "matkhau1", role, Perm.Serialize(d)); _s.Auth.Login(ten, "matkhau1");
    }

    [Fact]
    public void Bang_quyen_luu_truoc_day_khong_mat_viec_nao()
    {
        // tài khoản chỉnh riêng từ bản cũ: chỉ có khóa màn hình
        var man = Perm.Items.Where(i => !i.LaViec && !i.NhayCam).ToList();
        var cu = U(Roles.Manager, Q(man.Select(i => (i.Key, i.Levels[^1])).ToArray()));
        Assert.All(Perm.Items.Where(i => i.LaViec && i.Key != Perm.XoaGoc), i => Assert.True(Perm.Has(cu, i.Key, Perm.Edit), i.Key));
        Assert.All(Perm.Items.Where(i => i.LaViec && i.Key != Perm.XoaGoc), i => Assert.True(Perm.Has(U(Roles.Manager, null), i.Key, Perm.Edit), i.Key));
        // hai việc trước đây khóa theo vai trò: giữ như cũ, nay cấp được
        Assert.False(Perm.Has(U(Roles.Staff, null), Perm.GanXe, Perm.Edit)); Assert.True(Perm.Has(U(Roles.Staff, Q(("lx", Perm.Edit), (Perm.GanXe, Perm.Edit))), Perm.GanXe, Perm.Edit));
        Assert.False(Perm.Has(cu, Perm.XoaGoc, Perm.Edit)); Assert.True(Perm.Has(U(Roles.Manager, Q(("napgoc", Perm.View), (Perm.XoaGoc, Perm.Edit))), Perm.XoaGoc, Perm.Edit));
        Assert.All(Perm.Items, i => Assert.True(Perm.Has(U(Roles.Admin, null), i.Key, i.Levels[^1])));
        Assert.True(Perm.Has(U(Roles.Staff, Q(("m1", Perm.View))), "julian"));
    }

    [Fact]
    public void Man_hinh_chi_xem_thi_viec_khong_co_hieu_luc()
    {
        var u = U(Roles.Manager, Q(("m7", Perm.Export), ("m7.nap", Perm.Edit)));
        Assert.False(Perm.Has(u, "m7.nap", Perm.Edit));
        Assert.All(Perm.Items.Where(i => i.LaViec), i => { Assert.Equal(Perm.Find(i.Cha)!.Group, i.Group); Assert.False(Perm.Find(i.Cha)!.NhayCam); });
    }

    /// <summary>Mọi khóa việc dùng trong mã nguồn phải có trong bảng quyền (gõ sai khóa = không chặn gì) và mọi việc trong bảng đều được lõi kiểm.</summary>
    [Fact]
    public void Khoa_viec_trong_ma_nguon_khop_bang_quyen()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "src", "KhoLanh.Core"))) root = Path.GetDirectoryName(root)!;
        var dung = new HashSet<string> { Perm.GanXe, Perm.XoaGoc };
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "src", "KhoLanh.Core"), "*.cs", SearchOption.AllDirectories).Where(f => !f.Contains(Path.DirectorySeparatorChar + "obj" + Path.DirectorySeparatorChar)))
        {
            var s = File.ReadAllText(f);
            var ms = Regex.Matches(s, @"\.Viec\((_perm|PermKey) \+ ""\.(\w+)""\)"); if (ms.Count == 0) continue;
            var man = ms[0].Groups[1].Value == "_perm" ? new[] { "m6", "m25gc" } : new[] { KhoaCua(root, f) };
            foreach (Match m in ms) foreach (var k in man) { var key = k + "." + m.Groups[2].Value; Assert.True(Perm.Find(key) is not null, Path.GetFileName(f) + ": " + key); dung.Add(key); }
        }
        Assert.Empty(Perm.Items.Where(i => i.LaViec && i.Key != Perm.KhoaFile(i.Cha) && !dung.Contains(i.Key)).Select(i => i.Key));
        foreach (var f in Directory.EnumerateFiles(Path.Combine(root, "src", "KhoLanh.App"), "*.cs", SearchOption.AllDirectories))
            foreach (Match m in Regex.Matches(File.ReadAllText(f), @"(?:\.Viec|CanViec)\(""([\w.]+)""\)")) Assert.True(Perm.Find(m.Groups[1].Value) is { LaViec: true }, Path.GetFileName(f) + ": " + m.Groups[1].Value);
    }
    private static string KhoaCua(string root, string f)
    {
        var lop = Path.GetFileName(f).Split('.')[0];
        var t = typeof(Perm).Assembly.GetTypes().Single(x => x.Name == lop);
        return (string)t.GetField("PermKey", System.Reflection.BindingFlags.Static | System.Reflection.BindingFlags.Public | System.Reflection.BindingFlags.NonPublic)!.GetRawConstantValue()!;
    }

    [Fact]
    public void Bo_tich_viec_nao_chan_dung_viec_do()
    {
        Vao("quanly1", Roles.Manager, ("lx.xoa", ""), ("m7.nap", ""), ("m9.chot", ""));
        var lx = _s.LichXuat; lx.Load();
        var ngay = DateTime.Today.AddDays(1).ToString("yyyy-MM-dd");
        lx.AddQuick(new[] { new LichXuatCore.QuickRow(ngay, "26.12.001", "plan", "") });   // thêm vẫn được
        var id = Assert.Single(lx.Rows).Id;
        Assert.Contains("Xóa lịch", Assert.Throws<BusinessException>(() => lx.Delete(new[] { id })).Message);
        Assert.Single(lx.Rows);
        Assert.Contains("Nạp file tồn", Assert.Throws<BusinessException>(() => _s.ViTri.ReadFile("khong-co.xlsx")).Message);
        Assert.Contains("Chốt kỳ", Assert.Throws<BusinessException>(() => _s.KiemKe.DoChot("")).Message);

        Vao("quanly2", Roles.Manager, ("lx.them", ""));
        lx.Load();
        Assert.Contains("Thêm lịch", Assert.Throws<BusinessException>(() => lx.AddQuick(new[] { new LichXuatCore.QuickRow(ngay, "26.12.002", "plan", "") })).Message);
        // yêu cầu gửi từ điện thoại do máy này nhận hộ: không theo việc bị bỏ tích của người đang ngồi máy
        var r = _s.PhoneSync.ApplyLichXuatOps(new() { new("y1", "add", "xuat", "", ngay, "26.12.003", "plan", null) });
        Assert.Null(r["y1"]);
        lx.Delete(new[] { id });   // xóa vẫn được
    }

    [Fact]
    public void Khong_cap_viec_minh_khong_co_va_Tro_ly_cap_duoc()
    {
        Vao("quanly1", Roles.Manager, ("taikhoan", Perm.Edit), ("m7.xoa", ""));
        var day = Perm.Serialize(Perm.Defaults(Roles.Manager));
        Assert.Throws<BusinessException>(() => _s.Auth.CreateUser("nhanvien", "nv", "matkhau1", Roles.Manager, day));
        var d = new Dictionary<string, string>(Perm.Defaults(Roles.Manager)) { ["m7.xoa"] = "" };
        _s.Auth.CreateUser("nhanvien", "nv", "matkhau1", Roles.Manager, Perm.Serialize(d));
        Assert.False(_s.TroLy.CanUse);
        Vao("kithuat", Roles.Manager, (Perm.TroLy, Perm.Edit)); Assert.True(_s.TroLy.CanUse);
    }
}
