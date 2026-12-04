using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.325 — ghim / ẩn module đi theo tài khoản sang mọi máy (bảng dùng chung), giá trị cũ của máy được chuyển lên lần đầu.</summary>
public class UserPrefs325Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-up-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _a, _b;
    public UserPrefs325Tests()
    {
        Directory.CreateDirectory(_dir);
        _a = new AppServices(Path.Combine(_dir, "a", "kho.db"));
        _b = new AppServices(Path.Combine(_dir, "b", "kho.db"));
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    // máy B dùng CHUNG bảng với máy A (giống máy con LAN đọc / ghi qua máy chủ) nhưng có settings riêng
    private UserPrefs OnA() => _a.UserPrefs;
    private UserPrefs OnB() => new(() => _a.Lan, _b.Settings);

    [Fact]
    public void Ghim_cua_tai_khoan_di_theo_sang_may_khac_va_khong_lan_tai_khoan_khac()
    {
        OnA().Set("KHOA", "ui_ghim_menu", "m1,m13");
        Assert.Equal("m1,m13", OnB().Get("khoa", "ui_ghim_menu"));        // máy B chưa từng ghim gì → thấy ghim của tài khoản
        Assert.Equal("", OnB().Get("nhanvien", "ui_ghim_menu"));          // tài khoản khác không bị ảnh hưởng
        OnB().Set("khoa", "ui_ghim_menu", "m13");
        Assert.Equal("m13", OnA().Get("khoa", "ui_ghim_menu"));           // sửa ở máy nào thì máy kia thấy
        Assert.Equal("", OnA().Get("khoa", "ui_an_menu"));                // khóa khác độc lập
    }

    [Fact]
    public void Gia_tri_cu_theo_may_duoc_chuyen_len_bang_chung_lan_dau_khong_mat_ghim()
    {
        _a.Settings.Set("ui_ghim_menu:khoa", "m3,m7");                    // bản ≤ 1.324: lưu riêng máy
        Assert.Equal("m3,m7", OnA().Get("khoa", "ui_ghim_menu"));         // lần đọc đầu: lấy giá trị cũ…
        Assert.Equal("m3,m7", OnB().Get("khoa", "ui_ghim_menu"));         // …và máy khác đã thấy (đã đưa lên bảng chung)
        _b.Settings.Set("ui_ghim_menu:khoa", "m9");                        // máy B có giá trị cũ khác nhưng bảng chung đã có → bảng chung thắng
        Assert.Equal("m3,m7", OnB().Get("khoa", "ui_ghim_menu"));
    }

    [Fact]
    public void Bo_ghim_het_o_mot_may_khong_bi_gia_tri_cu_cua_may_khac_hoi_lai()
    {
        _b.Settings.Set("ui_ghim_menu:khoa", "m9");
        OnA().Set("khoa", "ui_ghim_menu", "");                             // xóa hết ghim: ghi rõ «rỗng», khác «chưa đặt»
        Assert.Equal("", OnB().Get("khoa", "ui_ghim_menu"));
    }
}
