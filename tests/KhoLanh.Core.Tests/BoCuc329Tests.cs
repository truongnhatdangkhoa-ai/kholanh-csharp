using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.329 — sắp xếp thẻ / menu / cột + mẫu theo vai: chỉ đổi chỗ, hợp nhất không làm mất mục, 3 lớp mặc định → mẫu → của tôi.</summary>
public class BoCuc329Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-bc-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _a;
    public BoCuc329Tests() { Directory.CreateDirectory(_dir); _a = new AppServices(Path.Combine(_dir, "a", "kho.db")); }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Hop_nhat_khong_mat_muc_nao_muc_moi_them_cuoi_muc_cu_da_bo_thi_bo_qua()
    {
        var r = BoCucList.Merge(new[] { "c", "x", "a", "c" }, new[] { "a", "b", "c", "d" });
        Assert.Equal(new[] { "c", "a", "b", "d" }, r);
        Assert.Equal(new[] { "a", "b" }, BoCucList.Merge(null, new[] { "a", "b" }));
        Assert.Equal(new[] { "a", "b" }, BoCucList.Merge(new[] { "b", "a" }, new[] { "a" }.Concat(new[] { "b" })).OrderBy(x => x));
    }

    [Fact]
    public void Menu_xep_lai_nhom_va_module_ma_module_moi_van_hien_cuoi_nhom()
    {
        var menu = new List<(string, List<string>)> { ("A", new() { "a1", "a2" }), ("B", new() { "b1" }), ("C", new() { "c1", "c2", "c3" }) };
        var lay = new BoCucList.MenuLayout(new() { "C", "A" }, new() { ["C"] = new() { "c3", "zz", "c1" } });
        var r = BoCucList.ApplyMenu(menu, lay);
        Assert.Equal(new[] { "C", "A", "B" }, r.Select(x => x.Group));
        Assert.Equal(new[] { "c3", "c1", "c2" }, r[0].Keys);                       // zz không còn → bỏ; c2 chưa có trong bản lưu → cuối
        Assert.Equal(new[] { "a1", "a2" }, r[1].Keys);
        Assert.Equal(menu.SelectMany(g => g.Item2).Order(), r.SelectMany(g => g.Keys).Order());   // không mất / thêm module
        var back = BoCucList.ParseMenu(BoCucList.ToJson(lay));
        Assert.Equal(lay.Groups, back.Groups); Assert.Equal(lay.Items["C"], back.Items["C"]);
    }

    [Fact]
    public void Thu_tu_cot_theo_ten_ben_khi_ban_cap_nhat_them_cot_va_xu_ly_ten_trung()
    {
        var h = new[] { "Mã", "Tên", "SL", "Ghi chú", "SL" };
        Assert.Equal(new[] { 0, 1, 2, 3, 4 }, BoCucList.ColumnOrder(h, null));
        var lay = new BoCucList.ColLayout(new() { "SL", "Mã", "Cột đã bỏ", "SL" }, 1);
        var o = BoCucList.ColumnOrder(h, lay);
        Assert.Equal(new[] { 2, 0, 4, 1, 3 }, o);                                   // hai cột «SL» ghép lần lượt; cột còn lại cuối
        Assert.Equal(h.Length, o.Distinct().Count());
        var rt = BoCucList.ParseCols(BoCucList.ToJson(lay))!; Assert.Equal(1, rt.Pinned); Assert.Equal(lay.Order, rt.Order);
        Assert.Null(BoCucList.ParseCols("")); Assert.Null(BoCucList.ParseCols("rác"));
    }

    [Fact]
    public void Ba_lop_mac_dinh_mau_cua_toi_va_mau_theo_vai_hoac_do_quan_tri_gan()
    {
        var b = _a.BoCuc;
        Assert.Equal("", b.Get("kho1", Roles.Staff, BoCuc.KTq));                    // mặc định phần mềm
        b.SetMau("Nhân viên", BoCuc.KTq, "[\"b\",\"a\"]");
        Assert.Equal("[\"b\",\"a\"]", b.Get("kho1", Roles.Staff, BoCuc.KTq));       // tự theo mẫu trùng tên vai
        Assert.Equal("", b.Get("ql", Roles.Manager, BoCuc.KTq));                    // vai khác không bị ảnh hưởng
        b.SetMau("Kho đêm", BoCuc.KTq, "[\"a\"]"); b.AssignMau("kho1", "Kho đêm");   // Quản trị gán mẫu riêng
        Assert.Equal("[\"a\"]", b.Get("kho1", Roles.Staff, BoCuc.KTq));
        b.SetOwn("kho1", BoCuc.KTq, "[\"x\"]");                                      // của tôi thắng
        Assert.Equal("[\"x\"]", b.Get("kho1", Roles.Staff, BoCuc.KTq));
        b.ResetOwn("kho1");                                                          // «Về mẫu của vai trò»
        Assert.Equal("[\"a\"]", b.Get("kho1", Roles.Staff, BoCuc.KTq));
        Assert.Equal("Kho đêm", b.MauOf("kho1", Roles.Staff));                       // ResetOwn không bỏ việc gán mẫu
        Assert.Contains("Kho đêm", b.MauNames());
    }

    [Fact]
    public void Luu_bo_cuc_cua_toi_thanh_mau_chep_moi_khoa_bocuc_va_thay_mau_cu()
    {
        var b = _a.BoCuc;
        b.SetOwn("qt", BoCuc.KTq, "[\"a\"]"); b.SetOwn("qt", BoCuc.KCot + "m1", "{\"o\":[\"X\"],\"p\":0}");
        Assert.Equal(2, b.SaveAsMau("qt", "Văn phòng"));
        Assert.Equal("[\"a\"]", b.MauValue("Văn phòng", BoCuc.KTq));
        Assert.Equal("{\"o\":[\"X\"],\"p\":0}", b.MauValue("Văn phòng", BoCuc.KCot + "m1"));
        b.SetOwn("qt", BoCuc.KCot + "m1", ""); b.SetOwn("qt", BoCuc.KTq, "");
        Assert.Equal(0, b.SaveAsMau("qt", "Văn phòng"));                             // thay hẳn: mẫu rỗng nhưng vẫn còn tên
        Assert.Equal("", b.MauValue("Văn phòng", BoCuc.KTq)); Assert.Contains("Văn phòng", b.MauNames());
        b.DeleteMau("Văn phòng"); Assert.DoesNotContain("Văn phòng", b.MauNames());
    }
}
