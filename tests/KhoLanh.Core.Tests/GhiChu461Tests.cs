using ClosedXML.Excel;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.461: Ghi chú kiểu Excel — database riêng, chia sẻ theo từng trang, chèn / xóa cột, xuất nhập Excel nguyên trạng.</summary>
public class GhiChu461Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-gc461-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private EntryService G => _s.GhiChu;

    public GhiChu461Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        As("admin", Roles.Admin);
    }
    public void Dispose() { _s.Lan.Dispose(); SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private void As(string u, string role) => _s.Session.CurrentUser = new User { Id = 9, Username = u, Role = role, IsActive = true };
    private static string[] R(int n, params string[] v) => v.Concat(Enumerable.Repeat("", n - v.Length)).ToArray();

    [Fact]
    public void Trang_rieng_chi_nguoi_tao_thay_va_khong_lo_ten_trong_nhat_ky()
    {
        As("lan", Roles.Staff);
        var p = G.Create("Lương tháng 12", EntryService.GhiChuTpl);
        G.Save(p, p.Columns, new[] { R(26, "bí mật") });
        G.SetShare(p.Id, EntryService.ShareRieng);
        Assert.Single(G.Pages());
        As("minh", Roles.Manager);
        Assert.Empty(G.Pages());
        Assert.Throws<BusinessException>(() => G.Load(p));
        Assert.Throws<BusinessException>(() => G.LoadWithColors(p));
        Assert.Throws<BusinessException>(() => G.Save(p, p.Columns, new[] { R(26, "x") }));
        As("admin", Roles.Admin);
        Assert.Empty(G.Pages());
        Assert.Throws<BusinessException>(() => G.Delete(p.Id));
        As("LAN", Roles.Staff);   // tên đăng nhập không phân biệt hoa thường
        Assert.Equal("bí mật", G.Load(G.Pages().Single())[0][0]);
        G.Delete(p.Id);
        using var c = _s.Db.Open();
        Assert.Equal(0L, Dapper.SqlMapper.ExecuteScalar<long>(c, "SELECT COUNT(*) FROM audit_log WHERE action='Ghi chú: xóa trang' AND detail LIKE '%Lương%'"));
    }

    [Fact]
    public void Trang_chi_toi_sua_nguoi_khac_xem_khong_sua_khong_doi_chia_se()
    {
        As("lan", Roles.Staff);
        var p = G.Create("Quy trình", EntryService.GhiChuTpl);
        G.SetShare(p.Id, EntryService.ShareXem);
        As("minh", Roles.Staff);
        var q = G.Pages().Single();
        Assert.False(G.CanEditPage(q)); Assert.False(G.CanDeletePage(q));
        Assert.Empty(G.Load(q));
        Assert.Throws<BusinessException>(() => G.Save(q, q.Columns, new[] { R(26, "x") }));
        Assert.Throws<BusinessException>(() => G.Rename(q.Id, "Khác"));
        Assert.Throws<BusinessException>(() => G.SetShare(q.Id, ""));
        Assert.Throws<BusinessException>(() => G.Delete(q.Id));
        As("admin", Roles.Admin);   // Quản trị dọn được trang thấy được, không sửa nội dung
        Assert.False(G.CanEditPage(q)); Assert.True(G.CanDeletePage(q));
    }

    [Fact]
    public void Trang_dung_chung_nguoi_khac_sua_duoc_va_giu_nguoi_tao()
    {
        As("lan", Roles.Staff);
        var p = G.Create("Bàn giao ca", EntryService.GhiChuTpl);
        As("minh", Roles.Staff);
        var q = G.Pages().Single();
        var saved = G.Save(q, q.Columns, new[] { R(26, "xe tới 7:30") });
        Assert.Equal(("lan", "minh"), (saved.Owner, saved.UpdatedBy));
        G.Delete(q.Id);
        Assert.Throws<BusinessException>(() => G.Delete(q.Id, forever: true));   // xóa hẳn: chỉ người tạo / Quản trị
        G.Restore(q.Id);
        Assert.Equal("Bàn giao ca", G.Pages().Single().Name);
        Assert.Empty(_s.Entry.Pages());
    }

    [Fact]
    public void Quyen_va_doc_qua_may_chu_theo_quyen_ghi_chu()
    {
        Assert.Equal(Perm.Edit, Perm.Defaults(Roles.Staff)["ghichu"]);
        var u = new User { Username = "a", Role = Roles.Staff, IsActive = true, Permissions = "{\"m1\":\"sua\",\"ghichu\":\"\"}" };
        Assert.False(KhoLanh.Core.Lan.LanService.CanAccess(u, EntryService.GhiChuDb, false));   // có Tồn kho nhưng không có Ghi chú
        u.Permissions = "{\"m1\":\"sua\"}";   // chỉnh riêng từ trước 1.461
        Assert.True(KhoLanh.Core.Lan.LanService.CanAccess(u, EntryService.GhiChuDb, true));
        Assert.True(KhoLanh.Core.Lan.LanService.CanAccess(u, "ton-kho-an-an", false));
    }

    [Fact]
    public void Tim_theo_ten_va_noi_dung_khong_dau()
    {
        var a = G.Create("Tài xế", EntryService.GhiChuTpl); var b = G.Create("Khác", EntryService.GhiChuTpl);
        b = G.Save(b, b.Columns, new[] { R(26, "", "Hàng giữ cho khách") });
        Assert.Equal(b.Id, G.TimTrang(G.Pages(), "hang giu").Single().Id);
        Assert.Equal(a.Id, G.TimTrang(G.Pages(), "TAI XE").Single().Id);
        Assert.Equal(2, G.TimTrang(G.Pages(), " ").Count);
    }

    private static List<GridColumn> C(int n) => Enumerable.Range(0, n).Select(i => new GridColumn("c" + i, GridModel.ColumnName(i))).ToList();

    [Fact]
    public void Chen_xoa_cot_doi_chu_cot_cong_thuc_giu_mau()
    {
        var cols = C(5); cols[3].Formula = "=B*C+1.5e2&\"B\"&LEFT([B],1)"; cols[4].Header = "Tổng";
        var rows = new List<string[]> { new[] { "a", "2", "3", "x", "t", CellColors.Set("", new[] { "c1" }, "y") } };
        var (c2, r2) = GhiChuCot.Chen(cols, rows, 1, 2);
        Assert.Equal(new[] { "A", "B", "C", "D", "E", "F", "Tổng" }, c2.Select(x => x.Header));
        Assert.Equal(new[] { "c0", "c5", "c6", "c1", "c2", "c3", "c4" }, c2.Select(x => x.Key));
        Assert.Equal("=D*E+1.5e2&\"B\"&LEFT([D],1)", c2[5].Formula);
        Assert.Equal(new[] { "a", "", "", "2", "3", "x", "t", "c1:y" }, r2[0]);
        var (c3, r3) = GhiChuCot.Xoa(c2, r2, 1, 2);
        Assert.Equal(cols.Select(x => (x.Key, x.Header, x.Formula)), c3.Select(x => (x.Key, x.Header, x.Formula)));
        Assert.Equal(rows[0], r3[0]);
        Assert.Throws<BusinessException>(() => GhiChuCot.Xoa(cols, rows, 1, 1));   // công thức đang dùng cột B
        Assert.Throws<BusinessException>(() => GhiChuCot.Xoa(C(2), new List<string[]>(), 0, 1));
        var (_, r4) = GhiChuCot.Xoa(C(5), rows, 1, 1);
        Assert.Equal("", r4[0][^1]);   // màu của cột đã xóa bỏ theo
    }

    [Fact]
    public void Xuat_roi_nhap_excel_giu_nguyen_vi_tri_o()
    {
        var cols = EntryService.GhiChuTpl.Columns.Select(c => c.Clone()).ToList();
        var rows = new[] { R(27, "Tiêu đề"), R(27), R(27, "", "0901000111", "12.5", "26.11.097") };
        rows[0][26] = CellColors.SetStyle("", new[] { "c0" }, CellColors.Bold, true);
        var f = Path.Combine(_dir, "gc.xlsx");
        G.ExportExcel(f, "Trang 1", cols, rows);
        using (var wb = new XLWorkbook(f))
        {
            var ws = wb.Worksheet(1);
            Assert.Equal("Tiêu đề", ws.Cell(1, 1).GetString()); Assert.True(ws.Cell(1, 1).Style.Font.Bold);
            Assert.Equal(XLDataType.Text, ws.Cell(3, 2).DataType);
            Assert.Equal(12.5, ws.Cell(3, 3).GetDouble());
            Assert.Equal("26.11.097", ws.Cell(3, 4).GetString());
        }
        var d = EntryService.ReadGhiChu(f);
        Assert.Equal(26, d.Cols.Count); Assert.All(d.Cols, c => Assert.Equal("text", c.Type));
        Assert.Equal("Tiêu đề", d.Rows[0][0]);
        Assert.Equal(new[] { "", "0901000111", "12.5", "26.11.097" }, d.Rows[2].Take(4));
        cols[1].Header = "Điện thoại";   // có cột tự đặt tên → có dòng tiêu đề
        G.ExportExcel(f, "Trang 1", cols, rows);
        using var wb2 = new XLWorkbook(f);
        Assert.Equal("Điện thoại", wb2.Worksheet(1).Cell(1, 2).GetString()); Assert.Equal("Tiêu đề", wb2.Worksheet(1).Cell(2, 1).GetString());
    }

    [Fact]
    public void Dan_qua_cot_cuoi_khong_trung_ma_cot()
    {
        var m = new GridModel { AllowAddColumns = true };
        m.Load(new[] { new GridColumn("c0", "A"), new GridColumn("c4", "B"), new GridColumn("_bg", "", 0) { ReadOnly = true } }, new[] { new[] { "x", "", "c0:y" } });
        m.Paste(new CellRange(0, 1, 0, 1), "1\t2\t3\t4");
        Assert.Equal(m.ColCount, m.Columns.Select(c => c.Key).Distinct().Count());
        Assert.Equal(new[] { "A", "B", "C", "D", "E", "" }, m.Columns.Select(c => c.Header));
        Assert.Equal(new[] { "x", "1", "2", "3", "4", "c0:y" }, m.Row(0));
        m.Undo(); Assert.Equal(new[] { "x", "", "c0:y" }, m.Row(0));
        m.Redo(); Assert.Equal(new[] { "x", "1", "2", "3", "4", "c0:y" }, m.Row(0));
    }
}
