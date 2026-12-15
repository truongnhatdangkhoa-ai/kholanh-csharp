using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.PhoneSync;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.76 — tài khoản PC dùng chung trên điện thoại (cùng mật khẩu), quyền điện thoại riêng, tab PhanQuyen của app điện thoại mới.</summary>
public class PhoneAccountsTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-pa-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private static readonly DateTime Now = new(2026, 11, 25, 9, 0, 0);

    public PhoneAccountsTests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
        _s.PhoneAccounts.Now = () => Now;
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private PhoneAccounts.Entry E(string ten) => _s.PhoneAccounts.List().First(e => e.Ten == ten);

    [Fact]
    public void Ma_bam_giong_Apps_Script_sha256Hex()
    {
        // Code.gs: Utilities.computeDigest(SHA_256, text, UTF_8) → hex chữ thường
        Assert.Equal("ba7816bf8f01cfea414140de5dae2223b00361a396177a9cb410ff61f20015ad", PhoneAccounts.Sha256Hex("abc"));
        Assert.Equal(PhoneAccounts.Sha256Hex("Kho lạnh 1"), PhoneAccounts.Sha256Hex("Kho lạnh 1"));
        Assert.Equal(64, PhoneAccounts.Sha256Hex("Mật khẩu có dấu").Length);
    }

    [Fact]
    public void Ghi_ma_khi_dang_nhap_tao_dat_va_doi_mat_khau()
    {
        Assert.Equal(PhoneAccounts.Sha256Hex("matkhau1"), E("admin").Hash);            // đăng nhập đúng
        _s.Auth.CreateUser("thang", "Thắng", "thang123", Roles.Staff);
        Assert.Equal(PhoneAccounts.Sha256Hex("thang123"), E("thang").Hash);           // tạo tài khoản
        var id = _s.Auth.ListUsers().First(u => u.Username == "thang").Id;
        _s.Auth.ResetPassword(id, "moi45678");
        Assert.Equal(PhoneAccounts.Sha256Hex("moi45678"), E("thang").Hash);           // Quản trị đặt lại
        _s.Auth.Logout(); _s.Auth.Login("thang", "moi45678");
        _s.Auth.ChangeOwnPassword("moi45678", "tudoi999");
        Assert.Equal(PhoneAccounts.Sha256Hex("tudoi999"), E("thang").Hash);           // tự đổi
        Assert.False(E("thang").Bat);                                                  // có mã nhưng chưa bật điện thoại
        Assert.Throws<BusinessException>(() => _s.PhoneAccounts.SaveRights(new[] { new PhoneAccounts.Entry { Ten = "thang", Bat = true } })); // chỉ Quản trị
    }

    [Fact]
    public void Tab_PhanQuyen_gop_tai_khoan_dien_thoai_va_bao_thieu_trung()
    {
        _s.Auth.CreateUser("thang", "Thắng", "thang123", Roles.Staff);
        _s.Auth.CreateUser("lan", "Lan", "lan12345", Roles.Manager);
        _s.Auth.CreateUser("khoa", "Khoa", "khoa1234", Roles.Staff);
        _s.PhoneAccounts.SaveRights(new[]
        {
            new PhoneAccounts.Entry { Ten = "thang", Bat = true, VaiTro = "xuat", Kho = new() { "M02", "M01", "XX" } },
            new PhoneAccounts.Entry { Ten = "admin", Bat = true, VaiTro = "quantri" },               // Quản trị chưa chọn kho = đủ kho
            new PhoneAccounts.Entry { Ten = "lan", Bat = false, VaiTro = "quanly" },
        });
        // "khoa" bật điện thoại nhưng mã bị xóa (giả như chưa đăng nhập PC từ bản này)
        var list = _s.PhoneAccounts.List(); var k = list.First(e => e.Ten == "khoa"); k.Bat = true; k.Hash = "";
        var users = _s.Auth.UsersForPhone();
        Assert.All(users, u => Assert.Equal("", u.PasswordHash));                                 // không lộ mã băm PBKDF2 của PC
        var cur = new List<IDictionary<string, JsonNode?>>
        {
            Row("hashcu", "lan", "Lan cũ", "quanly", "M02", "Bật"),                               // tài khoản PC đã có trên ĐT → PC quyết định
            Row(PhoneAccounts.Sha256Hex("dt999999"), "baove", "Bảo vệ", "xem", "M02", "Bật"),     // chỉ có trên ĐT → giữ nguyên
        };
        var plan = PhoneAccounts.BuildPlan(cur, users, list, Now);
        Dictionary<string, JsonNode?> R(string ten) => plan.Rows.First(r => r["ten"]!.ToString() == ten);
        Assert.Equal(new[] { "lan", "baove", "admin", "khoa", "thang" }, plan.Rows.Select(r => r["ten"]!.ToString()));
        Assert.Equal("Tắt", R("lan")["trangThai"]!.ToString());                                  // tắt điện thoại ở PC → khóa trên ĐT
        Assert.Equal(PhoneAccounts.Sha256Hex("dt999999"), R("baove")["tokenHash"]!.ToString());
        Assert.Equal("Bật", R("thang")["trangThai"]!.ToString());
        Assert.Equal(PhoneAccounts.Sha256Hex("thang123"), R("thang")["tokenHash"]!.ToString()); // đăng nhập ĐT bằng mật khẩu PC
        Assert.Equal("xuat", R("thang")["quyen"]!.ToString());
        Assert.Equal("M02,M01", R("thang")["kho"]!.ToString());                                   // mã kho lạ bị bỏ
        Assert.Equal("", R("thang")["maTruyCap"]!.ToString());                                    // không ghi mật khẩu dạng chữ
        Assert.Equal("Thắng", R("thang")["tenHienThi"]!.ToString());
        Assert.Equal(PhoneAccounts.Kho.Length, R("admin")["kho"]!.ToString().Split(',').Length);
        Assert.Contains(plan.Warnings, w => w.StartsWith("khoa:"));                               // bật mà chưa có mã
        Assert.DoesNotContain(plan.Rows, r => r["ten"]!.ToString() == "nguoila");

        // không đổi gì → bảng như cũ (không ghi lại, giữ mốc capNhat)
        var again = PhoneAccounts.BuildPlan(plan.Rows.Select(r => (IDictionary<string, JsonNode?>)r).ToList(), users, list, Now.AddHours(1));
        Assert.True(PhoneAccounts.SameTable(plan.Rows.Select(r => (IDictionary<string, JsonNode?>)r).ToList(), again.Rows.Select(r => (IDictionary<string, JsonNode?>)r).ToList()));

        // trùng mật khẩu giữa 2 dòng đang bật → báo (app ĐT chỉ nhận người đầu)
        var dup = new List<IDictionary<string, JsonNode?>> { Row(PhoneAccounts.Sha256Hex("thang123"), "baove", "Bảo vệ", "xem", "M02", "Bật") };
        Assert.Contains(PhoneAccounts.BuildPlan(dup, users, list, Now).Warnings, w => w.StartsWith("Trùng mật khẩu") && w.Contains("thang") && w.Contains("baove"));
    }

    [Fact]
    public void Tai_khoan_PC_bi_khoa_thi_tat_tren_dien_thoai()
    {
        _s.Auth.CreateUser("thang", "Thắng", "thang123", Roles.Staff);
        _s.PhoneAccounts.SaveRights(new[] { new PhoneAccounts.Entry { Ten = "thang", Bat = true, VaiTro = "xuat", Kho = new() { "M02" } } });
        var id = _s.Auth.ListUsers().First(u => u.Username == "thang").Id;
        _s.Auth.UpdateUser(id, "Thắng", Roles.Staff, false);
        var plan = PhoneAccounts.BuildPlan(new List<IDictionary<string, JsonNode?>>(), _s.Auth.UsersForPhone(), _s.PhoneAccounts.List(), Now);
        Assert.DoesNotContain(plan.Rows, r => r["ten"]!.ToString() == "thang");                  // chưa từng lên ĐT + đang khóa → không tạo dòng
        var had = new List<IDictionary<string, JsonNode?>> { Row(PhoneAccounts.Sha256Hex("thang123"), "thang", "Thắng", "xuat", "M02", "Bật") };
        Assert.Equal("Tắt", PhoneAccounts.BuildPlan(had, _s.Auth.UsersForPhone(), _s.PhoneAccounts.List(), Now).Rows.Single()["trangThai"]!.ToString());
    }

    [Fact]
    public void Quyen_va_mat_khau_sua_tren_dien_thoai_khong_bi_PC_ghi_de_1431()
    {
        // ĐT 3.2: Quản trị tạo "nv01" ngay trên điện thoại → TaiKhoan (PC tải về khi đăng nhập) + dòng PhanQuyen capNhat ISO "Z"
        _s.Auth.CreateUser("nv01", "Nhân viên 1", "pcpass1", Roles.Staff);      // = PC đã tải tài khoản về; PC chưa có quyền điện thoại (Bat = false)
        var dtRow = Row(PhoneAccounts.Sha256Hex("dtpass9"), "nv01", "Nhân viên 1", "xuat", "M01,M02", "Bật");
        dtRow["capNhat"] = "2026-11-26T01:00:00.000Z";                            // mới hơn mọi mốc của PC (Now = 25/11 9:00 giờ máy)
        var cur = new List<IDictionary<string, JsonNode?>> { dtRow };
        var plan = PhoneAccounts.BuildPlan(cur, _s.Auth.UsersForPhone(), _s.PhoneAccounts.List(), Now);
        var r = plan.Rows.Single(x => x["ten"]!.ToString() == "nv01");
        Assert.Equal("Bật", r["trangThai"]!.ToString());                                         // trước 1.431: PC ghi "Tắt"
        Assert.Equal("xuat", r["quyen"]!.ToString());
        Assert.Equal("M01,M02", r["kho"]!.ToString());
        Assert.Equal(PhoneAccounts.Sha256Hex("dtpass9"), r["tokenHash"]!.ToString());          // mật khẩu đặt trên điện thoại mới hơn
        Assert.True(PhoneAccounts.SameTable(cur, plan.Rows.Select(x => (IDictionary<string, JsonNode?>)x).ToList()));   // không ghi lại
        var a = Assert.Single(plan.Adopt);
        Assert.Equal("nv01", a.Ten); Assert.True(a.Bat); Assert.Equal(new[] { "M01", "M02" }, a.Kho);

        // PC nhận về → màn hình Tài khoản › Điện thoại thấy đúng; lần sau không còn gì để nhận
        _s.PhoneAccounts.Adopt(plan.Adopt);
        Assert.True(E("nv01").Bat); Assert.Equal("xuat", E("nv01").VaiTro); Assert.Equal(PhoneAccounts.Sha256Hex("dtpass9"), E("nv01").Hash);
        var again = PhoneAccounts.BuildPlan(cur, _s.Auth.UsersForPhone(), _s.PhoneAccounts.List(), Now.AddHours(1));
        Assert.Empty(again.Adopt);
        Assert.True(PhoneAccounts.SameTable(cur, again.Rows.Select(x => (IDictionary<string, JsonNode?>)x).ToList()));

        // Quản trị PC sửa SAU đó → PC thắng; lưu mà không đổi gì thì không đóng mốc (không giành quyền của điện thoại)
        var before = E("nv01").SuaLuc;
        _s.PhoneAccounts.SaveRights(new[] { new PhoneAccounts.Entry { Ten = "nv01", Bat = true, VaiTro = "xuat", Kho = new() { "M01", "M02" } } });
        Assert.Equal(before, E("nv01").SuaLuc);
        _s.PhoneAccounts.Now = () => new DateTime(2026, 11, 28, 9, 0, 0);
        _s.PhoneAccounts.SaveRights(new[] { new PhoneAccounts.Entry { Ten = "nv01", Bat = true, VaiTro = "xem", Kho = new() { "M02" } } });
        var pcWins = PhoneAccounts.BuildPlan(cur, _s.Auth.UsersForPhone(), _s.PhoneAccounts.List(), Now);
        var r2 = pcWins.Rows.Single(x => x["ten"]!.ToString() == "nv01");
        Assert.Equal("xem", r2["quyen"]!.ToString()); Assert.Equal("M02", r2["kho"]!.ToString());
        Assert.Empty(pcWins.Adopt);

        // tài khoản bị khóa ở PC → vẫn Tắt trên điện thoại dù dòng điện thoại đang Bật
        var id = _s.Auth.ListUsers().First(u => u.Username == "nv01").Id;
        _s.Auth.UpdateUser(id, "Nhân viên 1", Roles.Staff, false);
        _s.PhoneAccounts.Now = () => Now;
        Assert.Equal("Tắt", PhoneAccounts.BuildPlan(cur, _s.Auth.UsersForPhone(), new List<PhoneAccounts.Entry>(), Now).Rows.Single()["trangThai"]!.ToString());
    }

    [Fact]
    public void Moc_doc_gio_may_va_ISO_Z()
    {
        Assert.Equal(new DateTime(2026, 12, 15, 7, 0, 0, DateTimeKind.Utc), PhoneAccounts.Moc("2026-12-15T07:00:00.000Z"));
        Assert.Equal(new DateTime(2026, 12, 15, 9, 0, 0, DateTimeKind.Local).ToUniversalTime(), PhoneAccounts.Moc("2026-12-15T09:00:00"));
        Assert.Null(PhoneAccounts.Moc("")); Assert.Null(PhoneAccounts.Moc("không phải ngày"));
        Assert.True(PhoneAccounts.PhoneWrote("2026-12-15T07:00:00.000Z")); Assert.False(PhoneAccounts.PhoneWrote("2026-12-15T09:00:00"));
    }

    private static IDictionary<string, JsonNode?> Row(string hash, string ten, string hienThi, string quyen, string kho, string tt) =>
        new Dictionary<string, JsonNode?>
        {
            ["tokenHash"] = hash, ["ten"] = ten, ["tenHienThi"] = hienThi, ["quyen"] = quyen, ["kho"] = kho, ["trangThai"] = tt,
            ["capNhat"] = "2026-11-01T08:00:00", ["maTruyCap"] = "", ["pcModules"] = "", ["email"] = "", ["_rowNumber"] = 2,
        };
}
