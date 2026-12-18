using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.448: thứ tự trang — tên tự nhiên + tự xếp dùng chung (trường thuTu).</summary>
public class ThuTuTrang448Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-thutu-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;

    public ThuTuTrang448Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static EntryService.PageInfo P(string name, double? order = null) =>
        new(name, name, "kiem-ke", "", "", "", 0, false, new List<GridColumn>()) { Order = order };

    [Fact]
    public void Ten_tu_nhien_so_theo_gia_tri_khong_phan_biet_hoa_thuong()
    {
        var names = new[] { "NSX 10/12", "KHO 4 Z", "Kho 2 G", "DỜI VỊ TRÍ", "NSX 4/12", "KHO 2 E", "KHO 4 - K", "NHẬP GỬI KHO 3.12", "KHO 3 J", "KHO 2 Z", "NSX 9/12" };
        var sorted = TrangThuTu.Sort(names.Select(n => P(n))).Select(p => p.Name).ToList();
        Assert.Equal(new[] { "DỜI VỊ TRÍ", "KHO 2 E", "Kho 2 G", "KHO 2 Z", "KHO 3 J", "KHO 4 - K", "KHO 4 Z", "NHẬP GỬI KHO 3.12", "NSX 4/12", "NSX 9/12", "NSX 10/12" }, sorted);
    }

    [Fact]
    public void Trang_chua_xep_chen_sau_trang_da_xep_co_ten_nho_hon()
    {
        // người dùng đưa DỜI VỊ TRÍ xuống cuối; trang mới «KHO 2 H» chèn sau KHO 2 G
        var pages = new[] { P("KHO 2 E", 1), P("Kho 2 G", 2), P("KHO 3 J", 3), P("DỜI VỊ TRÍ", 4), P("KHO 2 H"), P("A mới") };
        Assert.Equal(new[] { "A mới", "KHO 2 E", "Kho 2 G", "KHO 2 H", "KHO 3 J", "DỜI VỊ TRÍ" }, TrangThuTu.Sort(pages).Select(p => p.Name));
    }

    [Fact]
    public void Xep_mot_phan_giu_cho_trang_dang_an()
    {
        var sorted = new[] { P("a"), P("b"), P("c"), P("d"), P("e") };
        // đang lọc chỉ thấy b, d, e → muốn e, b, d
        var map = TrangThuTu.Reorder(sorted, new[] { "e", "b", "d" });
        Assert.Equal(new[] { "a", "e", "c", "b", "d" }, map.OrderBy(x => x.Value).Select(x => x.Key));
        Assert.Equal(new[] { "b", "a", "c" }, TrangThuTu.Move(new[] { "a", "b", "c" }, new[] { "b" }, -1));
        Assert.Equal(new[] { "a", "d", "b", "c" }, TrangThuTu.Move(new[] { "a", "b", "c", "d" }, new[] { "b", "c" }, 1));
        Assert.Null(TrangThuTu.Move(new[] { "a", "b" }, new[] { "a" }, -1));
        Assert.Equal(new[] { "b", "c", "a" }, TrangThuTu.MoveTo(new[] { "a", "b", "c" }, 0, 2));
    }

    [Fact]
    public void Luu_thu_tu_dung_chung_giu_khi_luu_trang_va_xep_lai_theo_ten()
    {
        var e = _s.Entry;
        var tpl = EntryService.BuiltIn[0];
        var a = e.Create("NSX 10/12", tpl); var b = e.Create("NSX 4/12", tpl); var c = e.Create("KHO 2 E", tpl);
        Assert.Equal(new[] { "KHO 2 E", "NSX 4/12", "NSX 10/12" }, e.Pages().Select(p => p.Name));

        e.SetOrder(new[] { a.Id, c.Id, b.Id });
        Assert.Equal(new[] { "NSX 10/12", "KHO 2 E", "NSX 4/12" }, e.Pages().Select(p => p.Name));

        // lưu dữ liệu trang (bản PageInfo cũ chưa có thứ tự) không làm mất thứ tự; đổi tên cũng giữ
        e.Save(b, b.Columns, new List<string[]> { new[] { "x" } });
        e.Rename(c.Id, "KHO 2 F");
        Assert.Equal(new[] { "NSX 10/12", "KHO 2 F", "NSX 4/12" }, e.Pages().Select(p => p.Name));

        // trang mới chưa xếp → chèn theo tên
        e.Create("KHO 3 J", tpl);
        Assert.Equal(new[] { "NSX 10/12", "KHO 2 F", "KHO 3 J", "NSX 4/12" }, e.Pages().Select(p => p.Name));

        e.ResetOrder();
        Assert.Equal(new[] { "KHO 2 F", "KHO 3 J", "NSX 4/12", "NSX 10/12" }, e.Pages().Select(p => p.Name));
    }
}
