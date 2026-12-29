using KhoLanh.Core;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.482: quyền nhạy cảm chỉ Quản trị thấy / cấp; người được quyền «Tạo / sửa tài khoản» không tự nâng quyền, không cấp cao hơn mình.</summary>
public class PhanQuyen482Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-pq482-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private static readonly string[] Nhay = { "dkpl", "hengio", "khoiphuc", "taikhoan", Perm.NoiLuu, Perm.DuyetThu, Perm.XoaHet, Perm.TroLy };

    public PhanQuyen482Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static string Quyen(params (string K, string V)[] them)
    {
        var d = new Dictionary<string, string>(Perm.Defaults(Roles.Manager));
        foreach (var (k, v) in them) d[k] = v;
        return Perm.Serialize(d);
    }
    private User Tao(string ten, string role, string? quyen = null) => _s.Auth.CreateUser(ten, ten, "matkhau1", role, quyen);
    private void Vao(string ten) => _s.Auth.Login(ten, "matkhau1");
    private User Doc(string ten) => _s.Auth.ListUsers().Single(u => u.Username == ten);

    [Fact]
    public void Quyen_nhay_cam_mac_dinh_chi_Quan_tri()
    {
        Assert.Equal(Nhay.OrderBy(x => x), Perm.Items.Where(i => i.NhayCam).Select(i => i.Key).OrderBy(x => x));
        foreach (var role in new[] { Roles.Manager, Roles.Staff })
            foreach (var k in Nhay) Assert.False(Perm.Has(new User { Role = role }, k, Perm.Edit), role + " " + k);
        foreach (var k in Nhay) Assert.True(Perm.Has(new User { Role = Roles.Admin }, k, Perm.Edit));
        // tài khoản có quyền riêng từ bản cũ (chưa có 3 mục mới) → vẫn tắt
        var cu = new User { Role = Roles.Manager, Permissions = "{\"m9\":\"sua\",\"backup\":\"sua\"}" };
        foreach (var k in new[] { Perm.NoiLuu, Perm.DuyetThu, Perm.XoaHet }) Assert.False(Perm.Has(cu, k));
    }

    [Fact]
    public void Khong_tu_nang_quyen_cua_minh()
    {
        var ql = Tao("qly", Roles.Manager, Quyen(("taikhoan", Perm.Edit), ("m24cc", Perm.View)));
        Vao("qly");
        Assert.Throws<BusinessException>(() => _s.Auth.SetPermissions(ql.Id, Quyen(("taikhoan", Perm.Edit))));
        Assert.Throws<BusinessException>(() => _s.Auth.UpdateUser(ql.Id, "qly", Roles.Manager, true, ""));
        // gửi kèm quyền nhạy cảm: bị bỏ qua, không lên quyền
        _s.Auth.UpdateUser(ql.Id, "Tên mới", Roles.Manager, true, Quyen(("taikhoan", Perm.Edit), ("m24cc", Perm.View), ("khoiphuc", Perm.Edit)));
        Assert.Equal("Tên mới", Doc("qly").FullName);
        Assert.False(_s.Session.Can("khoiphuc")); Assert.False(Perm.Has(Doc("qly"), "khoiphuc")); Assert.True(_s.Session.CanManageAccounts);
    }

    [Fact]
    public void Khong_cap_cao_hon_minh()
    {
        Tao("qly", Roles.Manager, Quyen(("taikhoan", Perm.Edit), ("m24cc", Perm.View)));
        var nv = Tao("nvi", Roles.Staff);
        var cao = Tao("cao", Roles.Manager);                      // chấm công: Sửa, cao hơn ql
        Vao("qly");
        Assert.Contains("Chấm công", Assert.Throws<BusinessException>(() => _s.Auth.UpdateUser(nv.Id, "nvi", Roles.Manager, true, "")).Message);
        Assert.Equal(Roles.Staff, Doc("nvi").Role);                // lỗi thì không ghi dở
        Assert.Throws<BusinessException>(() => Tao("moi", Roles.Manager));
        Assert.DoesNotContain(_s.Auth.ListUsers(), u => u.Username == "moi");
        _s.Auth.UpdateUser(nv.Id, "nvi", Roles.Manager, true, Quyen(("m24cc", Perm.View)));
        Assert.Equal(Perm.View, Perm.Level(Doc("nvi"), "m24cc"));
        // người đang có mức cao hơn: sửa tên / hạ mức khác được, mức cũ giữ
        _s.Auth.UpdateUser(cao.Id, "Cao 2", Roles.Manager, true, Quyen(("m1", Perm.View)));
        Assert.Equal(Perm.Edit, Perm.Level(Doc("cao"), "m24cc")); Assert.Equal(Perm.View, Perm.Level(Doc("cao"), "m1"));
        Assert.Throws<BusinessException>(() => _s.Auth.ResetPassword(cao.Id, "chiem1234"));
        _s.Auth.ResetPassword(nv.Id, "datlai123");
        Tao("nv3", Roles.Staff); Assert.Equal("", Doc("nv3").Permissions);
    }

    [Fact]
    public void Quyen_nhay_cam_Quan_tri_da_cap_duoc_giu()
    {
        Tao("qly", Roles.Manager, Quyen(("taikhoan", Perm.Edit)));
        var kt = Tao("ktoan", Roles.Manager, Quyen((Perm.XoaHet, Perm.Edit)));
        Vao("qly");
        // màn hình của Quản lý không có các mục nhạy cảm nên bảng gửi lên thiếu chúng
        var thieu = Perm.Parse(Quyen(("m1", Perm.View))); foreach (var k in Nhay) thieu.Remove(k);
        _s.Auth.UpdateUser(kt.Id, "ktoan", Roles.Manager, true, Perm.Serialize(thieu));
        Assert.True(Perm.Has(Doc("ktoan"), Perm.XoaHet, Perm.Edit)); Assert.Equal(Perm.View, Perm.Level(Doc("ktoan"), "m1"));
        _s.Auth.UpdateUser(kt.Id, "ktoan", Roles.Manager, true, "");   // về theo vai trò: phần Quản trị cấp vẫn còn
        Assert.True(Perm.Has(Doc("ktoan"), Perm.XoaHet, Perm.Edit)); Assert.Equal(Perm.Edit, Perm.Level(Doc("ktoan"), "m1"));
        Vao("admin");
        _s.Auth.UpdateUser(kt.Id, "ktoan", Roles.Manager, true, "");
        Assert.Equal("", Doc("ktoan").Permissions);
    }

    [Fact]
    public void Xoa_toan_bo_va_huy_chot_can_quyen_rieng()
    {
        Tao("qly", Roles.Manager); Tao("ql2", Roles.Manager, Quyen((Perm.XoaHet, Perm.Edit)));
        Vao("qly");
        var viec = new (string Ten, Action Lam)[]
        {
            ("An An", _s.AnAn.ClearLoadData), ("Gửi", _s.Gui.ClearRows), ("Vị trí", _s.ViTri.Clear), ("Kháng sinh", () => _s.KhangSinh.ClearAll()),
            ("Cuối kỳ", _s.CuoiKy.Clear), ("Chứng từ", () => _s.ChungTu.Clear("x")), ("Hủy chốt", () => _s.KiemKe.MoChot("thử")),
        };
        foreach (var (ten, lam) in viec) Assert.True(Record.Exception(lam) is BusinessException e && e.Message.Contains("Xóa toàn bộ dữ liệu"), ten);
        Vao("ql2");
        _s.AnAn.ClearLoadData(); _s.ViTri.Clear();
        Assert.Contains("chưa chốt", Assert.Throws<BusinessException>(() => _s.KiemKe.MoChot("thử")).Message);
    }

    [Fact]
    public void Duyet_thu_theo_quyen_cai_Gmail_van_chi_Quan_tri()
    {
        Tao("qly", Roles.Manager); Tao("duyet", Roles.Staff, Quyen((Perm.DuyetThu, Perm.Edit))); Tao("chixem", Roles.Staff, Quyen((Perm.DuyetThu, Perm.Edit), ("lx", Perm.View)));
        var lx = _s.LichXuat;
        Vao("qly"); Assert.False(lx.CanDuyetThu); Assert.True(lx.CanGanXe);
        Assert.Contains("Quản trị cấp", Assert.Throws<BusinessException>(() => lx.Decide("x", true)).Message);
        Vao("duyet"); Assert.True(lx.CanDuyetThu && lx.CanGanXe); Assert.False(lx.CanMail);
        Assert.Contains("Không còn thư", Assert.Throws<BusinessException>(() => lx.Decide("x", true)).Message);
        Assert.Throws<BusinessException>(() => lx.SaveTrust("a@b.c", true));
        Vao("chixem"); Assert.False(lx.CanDuyetThu);
    }

    /// <summary>Bảng quyền trong Code.gs (điện thoại tạo / sửa tài khoản) phải khớp Perm: mục, thứ tự, mức, nhạy cảm, mặc định khi thiếu.</summary>
    [Fact]
    public void Bang_quyen_Code_gs_khop_PC()
    {
        var root = AppContext.BaseDirectory;
        while (!Directory.Exists(Path.Combine(root, "tests", "apps-script"))) root = Path.GetDirectoryName(root)!;
        var gs = File.ReadAllText(Path.Combine(root, "tests", "apps-script", "Code.gs"));
        var khoi = gs[gs.IndexOf("var TK_PERM_ = [", StringComparison.Ordinal)..]; khoi = khoi[..khoi.IndexOf("];", StringComparison.Ordinal)];
        var co = System.Text.RegularExpressions.Regex.Matches(khoi, @"^\s*\['([\w.]+)', '([^']*)', [^\[]*\[([^\]]*)\](, true)?(?:, false, '(\w+)')?\]", System.Text.RegularExpressions.RegexOptions.Multiline)
            .Select(m => $"{m.Groups[1].Value}:{m.Groups[3].Value.Replace("'", "").Replace(" ", "")}:{m.Groups[4].Success}:{m.Groups[5].Value}:{(m.Groups[5].Success ? m.Groups[2].Value : "")}").ToList();
        Assert.Equal(Perm.Items.Select(i => $"{i.Key}:{string.Join(",", i.Levels)}:{i.NhayCam}:{i.Cha}:{(i.LaViec ? i.Label : "")}"), co);
        var thieu = gs[gs.IndexOf("var TK_THIEU_ = {", StringComparison.Ordinal)..]; thieu = thieu[..thieu.IndexOf('}')];
        var t = System.Text.RegularExpressions.Regex.Matches(thieu, @"(\w+): '(\w+)'").ToDictionary(m => m.Groups[1].Value, m => m.Groups[2].Value);
        Assert.Equal(Perm.MissingDefault.OrderBy(k => k.Key), t.OrderBy(k => k.Key));
    }
}
