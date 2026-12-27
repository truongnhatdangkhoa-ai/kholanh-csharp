using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoKho;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.504: Hệ thống › Trang mẫu — lưu mẫu cột phiếu NXT Bột/Sốt từng loại vào danh sách mới nhất.</summary>
public class MauCotSoKho504Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-mau504-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public MauCotSoKho504Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Session.CurrentUser = new User { Id = 9, Username = "admin", Role = Roles.Admin, IsActive = true };
    }
    public void Dispose() { _s.Lan.Dispose(); SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private SoKhoService May() => new(() => _s.Lan, _s.Session, _s.Audit);
    private static List<SkCol> DoiTen(SoKhoService s, string loai, string khoa, string ten)
    {
        var c = SkTemplate.For(s.DocMau(), loai).Columns.Select(x => x.Clone()).ToList();
        c.First(x => x.Key == khoa).Label = ten;
        if (loai == "nhap") c.RemoveAll(x => x.Key == "hanDung");   // như bấm «Xóa cột đang chọn»
        return c;
    }

    [Fact]
    public void Luu_mau_mot_loai_giu_mau_loai_khac_may_khac_vua_luu()
    {
        var a = May(); var b = May();
        Assert.Single(a.DocMau()); Assert.Single(b.DocMau());   // cả hai máy cùng đang mở
        a.LuuMau("nhap", DoiTen(a, "nhap", "ghiChu", "Ghi chú nhập"), new[] { "hanDung" });
        b.LuuMau("xuat", DoiTen(b, "xuat", "ghiChu", "Ghi chú xuất"), Array.Empty<string>());
        a.LuuMau("", DoiTen(a, "", "ghiChu", "Ghi chú chung"), Array.Empty<string>());
        a.LuuMau("nhap", DoiTen(a, "nhap", "maHang", "Mã"), new[] { "hanDung" });   // lưu lần 2: thay, không thêm

        var c = May(); var all = c.DocMau();
        Assert.Equal(3, all.Count);
        string Ten(string loai) => SkTemplate.For(all, loai).Columns.First(x => x.Key == "ghiChu").Label;
        Assert.Equal(("Ghi chú nhập", "Ghi chú xuất", "Ghi chú chung"), (Ten("nhap"), Ten("xuat"), Ten("chuyen")));
        Assert.Contains("hanDung", SkTemplate.Rieng(all, "nhap")!.Removed);
        Assert.Null(SkTemplate.Rieng(all, "chuyen"));
        Assert.True(SkTemplate.Rieng(all, "")!.MacDinh);
    }

    [Fact]
    public void Chi_nguoi_co_quyen_moi_doc_luu()
    {
        var s = May(); var cols = SkTemplate.Default().Columns;
        _s.Session.CurrentUser = new User { Id = 10, Username = "x", Role = Roles.Staff, IsActive = true, Permissions = "{}" };
        if (!s.CanEdit) Assert.Throws<BusinessException>(() => s.LuuMau("nhap", cols, Array.Empty<string>()));
        _s.Session.CurrentUser = null;
        Assert.Throws<BusinessException>(() => s.DocMau());
    }
}
