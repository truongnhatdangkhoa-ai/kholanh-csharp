using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

public class EntryTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-entry-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;

    public EntryTests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }

    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Pages_save_load_trash_and_restore()
    {
        var e = _s.Entry;
        var tpl = EntryService.BuiltIn[0];
        var p = e.Create("Nhập 1", tpl);
        var rows = new List<string[]> { new[] { "01/11/2026", "A1", "Tôm", "16/20", "10", "20", "200", "K1", "", "" }, new string[10].Select(_ => "").ToArray() };
        p = e.Save(p, tpl.Columns, rows);
        Assert.Equal(1, p.Rows); // dòng trống cuối bị bỏ
        var back = e.Load(e.Pages().Single());
        Assert.Equal("Tôm", back[0][2]);
        e.Rename(p.Id, "Nhập kho sáng");
        Assert.Equal("Nhập kho sáng", e.Pages().Single().Name);
        e.Delete(p.Id);
        Assert.Empty(e.Pages());
        Assert.Single(e.Pages(deleted: true));
        e.Restore(p.Id);
        Assert.Single(e.Pages());
        e.Delete(p.Id); e.Delete(p.Id, forever: true);
        Assert.Empty(e.Pages(true));
        Assert.DoesNotContain("T-" + p.Id, _s.Modules.ListSheets(EntryService.NhapLieuDb));
    }

    [Fact]
    public void Templates_and_excel_round_trip()
    {
        var e = _s.Entry;
        var cols = new List<GridColumn> { new("c0", "Mã", 100), new("c1", "Số lượng", 90, "number"), new("c2", "Ngày", 90, "date") };
        e.SaveTemplate("Mẫu A", cols);
        Assert.Contains(e.Templates(), t => t.Name == "Mẫu A" && !t.BuiltIn && t.Columns.Count == 3);
        var path = Path.Combine(_dir, "x.xlsx");
        e.ExportExcel(path, "Trang 1", cols, new List<string[]> { new[] { "0123", "1.234,5", "05/11/2026" }, new[] { "B", "7", "" } });
        var (c, r, sheets) = EntryService.ReadExcel(path);
        Assert.Equal(new[] { "Trang 1" }, sheets);
        Assert.Equal(new[] { "Mã", "Số lượng", "Ngày" }, c.Select(x => x.Header));
        Assert.Equal("0123", r[0][0]);
        Assert.Equal("1234.5", r[0][1]);
        Assert.Equal("05/11/2026", r[0][2]);
        Assert.True(EntryService.TryNumber("1.234.567", out var d) && d == 1234567);
        Assert.True(EntryService.TryNumber("1.234,5", out d) && d == 1234.5);
        Assert.True(EntryService.TryNumber("1,234", out d) && d == 1234);
        Assert.True(EntryService.TryNumber("1,5", out d) && d == 1.5);
    }

    [Fact]
    public void Edit_builtin_template_colors_and_formulas_persist()
    {
        var e = _s.Entry;
        var kk = e.Templates().First(t => t.Id == "kiem-ke");
        Assert.False(kk.Edited);
        var cols = kk.Columns.Select(c => c.Clone()).ToList();
        cols.Add(new GridColumn("c20", "Tổng 2", 90, "number") { Formula = "=[Tổng Net(kg)]*2" });
        e.SaveTemplate("Kiểm kê", cols, "kiem-ke");
        var edited = e.Templates().Single(t => t.Id == "kiem-ke");
        Assert.True(edited.BuiltIn && edited.Edited);
        Assert.Equal("=[Tổng Net(kg)]*2", edited.Columns[^1].Formula);
        Assert.Equal(EntryRules.Today, edited.Columns.Single(c => c.Header == "Ngày nhập").Auto);
        Assert.Throws<BusinessException>(() => e.SaveTemplate("X", new[] { new GridColumn("c0", "A") { Formula = "=SUM(" } }));

        // trang tạo từ mẫu: lưu tính lại công thức, giữ màu ô (bỏ màu của cột không còn)
        var p = e.Create("KK", edited);
        var row = new[] { "A1", "MA", "", "10", "3", "", "", "", "", "", "", "", "", "", "", "c1:y,c5:r,c99:g" };   // 1.115: + Lô, Đặc tính
        p = e.Save(p, p.Columns, new List<string[]> { row });
        var back = e.LoadWithColors(p)[0];
        Assert.Equal("30", back[5]);
        Assert.Equal("3", back[11]);      // số lượng còn lại
        Assert.Equal("30", back[12]);     // net còn lại
        Assert.Equal("60", back[14]);
        Assert.Equal("c1:y,c5:r", back[15]);
        Assert.Equal(15, e.Load(p)[0].Length);

        e.DeleteTemplate("kiem-ke");                    // về mặc định
        Assert.False(e.Templates().Single(t => t.Id == "kiem-ke").Edited);
        Assert.Equal(14, e.Templates().Single(t => t.Id == "kiem-ke").Columns.Count);
    }

    [Fact]
    public void Staff_without_edit_cannot_change_pages()
    {
        _s.Auth.CreateUser("nv01", "NV", "matkhau1", Roles.Staff, Perm.Serialize(new Dictionary<string, string> { ["m6"] = Perm.View }));
        var p = _s.Entry.Create("P", EntryService.BuiltIn[0]);
        _s.Auth.Login("nv01", "matkhau1");
        Assert.Single(_s.Entry.Pages());
        Assert.Throws<BusinessException>(() => _s.Entry.Save(p, p.Columns, new List<string[]>()));
        Assert.Throws<BusinessException>(() => _s.Entry.Create("Q", EntryService.BuiltIn[0]));
    }
}

public class GopTrang248Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-gop-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public GopTrang248Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Gop_lai_cac_trang_da_gop_khong_loi_chi_so_298()
    {
        var e = _s.Entry;
        var c1 = new List<GridColumn> { new("vt", "Vị trí", 100), new("sl", "Số lượng", 90, "number") };
        var c2 = new List<GridColumn> { new("vt", "Vị trí", 100), new("sl", "Số lượng", 90, "number"), new("gc", "Ghi chú", 120) };
        PageInfoX Mk(string n, List<GridColumn> c, string[] r) => new(e.Save(e.Create(n, new EntryService.Template("t", "t", c, false)), c, new List<string[]> { r }));
        var a = Mk("A", c1, new[] { "E.01", "1", CellColors.Set("", new[] { "sl" }, CellColors.Palette[0].Code) }).P;
        var b = Mk("B", c2, new[] { "E.02", "2", "x", "" }).P;
        var m1 = e.Merge(new[] { a, b }, "A gộp");
        var m2 = e.Merge(new[] { b, a }, "B gộp");
        var all = e.Merge(new[] { m1, m2 }, "tất cả (gộp)");
        Assert.Equal(4, all.Rows);
        var all2 = e.Merge(new[] { all, m1, m2, a }, "lại");
        Assert.True(all2.Rows >= 8);
        e.ExportPages(Path.Combine(_dir, "g.xlsx"), new[] { all, all2 });
        Assert.True(e.Split(all2).Count >= 2);
    }
    private record PageInfoX(EntryService.PageInfo P);

    [Fact]
    public void Bang_du_lieu_gop_so_lieu_theo_loai_mau_khong_dem_doi_trang_gop_299()
    {
        var e = _s.Entry;
        var c1 = new List<GridColumn> { new("vt", "Vị trí", 100), new("sl", "Số lượng", 90, "number") };
        var c2 = new List<GridColumn> { new("vt", "Vị trí", 100), new("sl", "Số lượng", 90, "number"), new("gc", "Ghi chú", 120) };
        EntryService.PageInfo Mk(string n, string tpl, List<GridColumn> c, params string[][] r) =>
            e.Save(e.Create(n, new EntryService.Template(tpl, tpl, c, false)), c, r.ToList());
        var a = Mk("A", "m1", c1, new[] { "E.01", "1", "" }, new[] { "E.02", "2", "" });
        var b = Mk("B", "m1", c2, new[] { "E.03", "3", "x", "" });
        var z = Mk("Z", "m2", c1, new[] { "F.01", "9", "" });
        var gop = e.Merge(new[] { a, b }, "A+B (gộp)");
        var agg = e.AggregateByTemplate();
        var m1 = agg.Single(x => x.TemplateId == "m1");
        Assert.Equal(3, m1.Rows.Count);                    // trang gộp không đếm đôi vì A, B còn trong danh sách
        Assert.Equal(2, m1.PageCount);
        Assert.Contains(m1.Columns, c => c.Key == "gc");   // hợp cột
        Assert.Equal("Trang nguồn", m1.Columns[^1].Header);
        Assert.Equal(new[] { "A", "A", "B" }, m1.Rows.Select(r => r[^1]).ToArray());
        Assert.Single(agg.Single(x => x.TemplateId == "m2").Rows);
        // xóa trang nguồn → dòng của trang gộp hiện lại
        e.Delete(a.Id); e.Delete(b.Id);
        var after = e.AggregateByTemplate().Single(x => x.TemplateId == "m1");
        Assert.Equal(3, after.Rows.Count);
        Assert.All(after.Rows, r => Assert.Equal(gop.Name, r[^1]));
    }

    [Fact]
    public void Bang_du_lieu_kiem_ke_du_cot_mau_va_trang_nguon_dung_dau_309()
    {
        var e = _s.Entry;
        var kk = e.Templates().First(x => x.Id == "kiem-ke");
        var p = e.Create("Kho 2 E - 1", kk);
        e.Save(p, p.Columns, new List<IReadOnlyList<string>> { Enumerable.Range(0, kk.Columns.Count + 1).Select(i => i == 0 ? "E.01.1.1" : "").ToArray() });
        var a = e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single();
        Assert.Equal(EntryService.SrcCol, a.Columns[^1].Key);                 // 1.317: Trang nguồn nằm CUỐI bảng
        Assert.Equal(kk.Columns.Select(c => c.Header), a.Columns.Take(kk.Columns.Count).Select(c => c.Header));   // đủ cột như mẫu, đúng thứ tự
        Assert.Equal("Kho 2 E - 1", a.Rows[0][^1]);
        Assert.Equal("E.01.1.1", a.Rows[0][0]);
    }

    [Fact]
    public void Bang_du_lieu_bao_trung_vi_tri_giua_cac_trang_va_nho_nguon_310()
    {
        var e = _s.Entry;
        var kk = e.Templates().First(x => x.Id == "kiem-ke");
        var n = kk.Columns.Count;
        EntryService.PageInfo Mk(string name, params string[][] rows)
        {
            var p = e.Create(name, kk);
            return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); for (var i = 0; i < r.Length && i < n; i++) a[i] = r[i]; return a; }).ToList());
        }
        var p1 = Mk("T1", new[] { "E.01.1.1", "A1" }, new[] { "E.01.1.2", "A2" }, new[] { "E.01.1.2", "A3" });   // cùng vị trí 2 dòng TRONG 1 trang → không báo
        var p2 = Mk("T2", new[] { "", "" }, new[] { "e.01.1.1", "B1" });   // dòng 2 (chỉ số 1) trùng E.01.1.1 của T1
        var a = e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single();
        Assert.Equal(1, a.DupPositions);
        var w = a.Columns.FindIndex(c => c.Key == EntryService.WarnCol);
        var hit = a.Rows.Select((r, i) => (r, i)).Where(x => x.r[w].Length > 0).ToList();
        Assert.Equal(2, hit.Count);
        Assert.Contains("T2", hit.First(x => x.r[^1] == "T1").r[w]);
        Assert.Contains("T1", hit.First(x => x.r[^1] == "T2").r[w]);
        var o = a.Origin[hit.First(x => x.r[^1] == "T2").i];
        Assert.Equal((p2.Id, 1), o);   // nhảy đúng dòng 1 của T2
    }

    [Fact]
    public void Go_tat_ngay_3_12_thanh_ngay_day_du_317()
    {
        var t = new DateTime(2026, 12, 4);
        Assert.Equal("03/12/2026", EntryRules.NormNgay("3.12", t)); Assert.Equal("03/12/2026", EntryRules.NormNgay("3/12", t));
        Assert.Equal("03/12/2026", EntryRules.NormNgay("3-12", t)); Assert.Equal("03/12/2025", EntryRules.NormNgay("3.12.25", t));
        Assert.Equal("31/02", EntryRules.NormNgay("31/02", t)); Assert.Equal("abc", EntryRules.NormNgay("abc", t));
    }

    [Fact]
    public void Trung_vi_tri_khong_bao_khi_vi_tri_da_xuat_het_truoc_ngay_nhap_moi_316()
    {
        var e = _s.Entry;
        var kk = e.Templates().First(x => x.Id == "kiem-ke");
        var n = kk.Columns.Count;
        int Ix(string h) => kk.Columns.FindIndex(c => c.Header.ToLowerInvariant().StartsWith(h));
        var cRem = kk.Columns.FindIndex(c => c.Header.ToLowerInvariant().Contains("còn lại") && !c.Header.ToLowerInvariant().Contains("net"));
        var cIn = Ix("ngày nhập"); var cOut = Ix("ngày xuất"); var cX = Ix("số lượng xuất");
        Assert.True(cRem >= 0 && cIn >= 0 && cOut >= 0);
        EntryService.PageInfo Mk(string name, string vt, string rem, string nhap, string xuat)
        {
            var p = e.Create(name, kk);
            var a = new string[n + 1]; Array.Fill(a, ""); a[0] = vt; a[1] = "X1"; a[cRem] = rem; a[cIn] = nhap; a[cOut] = xuat; if (rem == "0") a[cX] = "50";
            return e.Save(p, p.Columns, new List<string[]> { a });
        }
        Mk("A", "E.01.1.1", "0", "02/12/2026", "03/12/2026");   // xuất hết ngày 3
        Mk("B", "E.01.1.1", "50", "03/12/2026", "");           // nhập mới ngày 3
        Assert.Equal(0, e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single().DupPositions);
        Mk("C", "E.01.1.1", "50", "03/12/2026", "");           // còn hàng cùng lúc → trùng thật
        Assert.Equal(1, e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single().DupPositions);
        // 1.317: dòng chỉ có vị trí, trống mã hàng → không tính trùng
        var pe = e.Create("D", kk); var d = new string[n + 1]; Array.Fill(d, ""); d[0] = "E.09.1.1";
        e.Save(pe, pe.Columns, new List<string[]> { d });
        var pf = e.Create("E", kk); var f = new string[n + 1]; Array.Fill(f, ""); f[0] = "E.09.1.1";
        e.Save(pf, pf.Columns, new List<string[]> { f });
        Assert.Equal(1, e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single().DupPositions);
        // 1.322: còn lại = 0 KHÔNG bao giờ tính trùng, kể cả ngày xuất SAU ngày nhập của dòng kia; dòng kia còn hàng thì không có gì để trùng
        Mk("F", "E.05.2.2", "0", "03/12/2026", "04/12/2026");
        Mk("G", "E.05.2.2", "60", "01/12/2026", "");
        Assert.Equal(1, e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single().DupPositions);
    }

    [Fact]
    public void Sua_tren_Bang_du_lieu_ghi_nguoc_ve_trang_nguon_va_khong_de_ban_da_doi_311()
    {
        var e = _s.Entry;
        var kk = e.Templates().First(x => x.Id == "kiem-ke");
        var n = kk.Columns.Count;
        EntryService.PageInfo Mk(string name, params string[][] rows)
        {
            var p = e.Create(name, kk);
            return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); for (var i = 0; i < r.Length && i < n; i++) a[i] = r[i]; return a; }).ToList());
        }
        var p1 = Mk("T1", new[] { "E.01.1.1", "A1", "", "10", "5" });
        var p2 = Mk("T2", new[] { "E.02.1.1", "B1", "", "10", "7" });
        var a = e.AggregateByTemplate(Core.KiemKe.KiemKeService.IsKkPage).Single();
        int Col(string h) => a.Columns.FindIndex(c => c.Header == h);
        var sl = Col("Số lượng"); var net = Col("Tổng Net(kg)");
        var i2 = a.Rows.FindIndex(r => r[^1] == "T2");
        var ok = e.ApplyEdits(a, new[] { new EntryService.CellEdit(p2.Id, a.Origin[i2].Row, sl, "7", "9") });
        Assert.Equal(1, ok.Cells);
        Assert.Equal("9", e.LoadWithColors(e.Pages().Single(x => x.Id == p2.Id))[0][e.Pages().Single(x => x.Id == p2.Id).Columns.FindIndex(c => c.Header == "Số lượng")]);
        Assert.Equal("90", e.LoadWithColors(e.Pages().Single(x => x.Id == p2.Id))[0][e.Pages().Single(x => x.Id == p2.Id).Columns.FindIndex(c => c.Header == "Tổng Net(kg)")]);   // công thức tính lại
        Assert.Equal("5", e.LoadWithColors(e.Pages().Single(x => x.Id == p1.Id))[0][e.Pages().Single(x => x.Id == p1.Id).Columns.FindIndex(c => c.Header == "Số lượng")]);     // trang khác giữ nguyên
        // giá trị cũ không còn khớp (đã đổi ở trang nguồn) → không ghi đè
        var bad = e.ApplyEdits(a, new[] { new EntryService.CellEdit(p2.Id, a.Origin[i2].Row, sl, "7", "99") });
        Assert.Equal(0, bad.Cells); Assert.Single(bad.Conflicts);
    }

    [Fact]
    public void Gop_lai_trang_kiem_ke_da_gop_khong_loi_chi_so_298()
    {
        var e = _s.Entry;
        var kk = e.Templates().First(x => x.Id == "kiem-ke");
        var n = kk.Columns.Count;
        EntryService.PageInfo Mk(string name, params string[][] rows)
        {
            var p = e.Create(name, kk);
            return e.Save(p, p.Columns, rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); for (var i = 0; i < r.Length && i < n; i++) a[i] = r[i]; return a; }).ToList());
        }
        var a1 = Mk("Kho 2 E - 1", new[] { "E.01.1.1", "ABC", "", "10", "3" }, new[] { "E.01.1.2", "ABD", "", "5", "" });
        var a2 = Mk("Kho 2 E - 2", new[] { "E.02.1.1", "ABC", "", "7", "" });
        var a3 = Mk("Kho 2 F - 1", new[] { "F.01.1.1", "XYZ", "", "2", "" });
        var a4 = Mk("Kho 2 F - 2", new[] { "F.02.1.1", "XYZ", "", "4", "1" });
        var m1 = e.Merge(new[] { a1, a2 }, "E (gộp)");
        var m2 = e.Merge(new[] { a3, a4 }, "F (gộp)");
        var mm = e.Merge(new[] { m1, m2 }, "E F (gộp) (gộp)");
        Assert.Equal(5, mm.Rows);
        // người dùng tô cả dòng → cột ẩn «Nguồn gộp» cũng có màu
        var mmRows = e.LoadWithColors(mm).Select(r => { var a = (string[])r.Clone(); a[^1] = CellColors.Set(a[^1], new[] { EntryService.GopKey, "c0" }, CellColors.Palette[0].Code); return (IReadOnlyList<string>)a; }).ToList();
        mm = e.Save(mm, mm.Columns, mmRows);
        var four = e.Merge(new[] { mm, m1, m2, a1 }, "bốn");
        e.LoadWithColors(four);
        e.ExportPages(Path.Combine(_dir, "k.xlsx"), new[] { mm, m1, m2, four });
        Assert.True(e.Split(four).Count >= 2);
    }

    [Fact]
    public void Gop_trang_noi_dong_theo_thu_tu_giu_mau_va_xuat_moi_trang_1_sheet()
    {
        var e = _s.Entry;
        var c1 = new List<GridColumn> { new("vt", "Vị trí", 100), new("sl", "Số lượng", 90, "number") };
        var c2 = new List<GridColumn> { new("x1", "Vị trí", 100), new("sl", "Số lượng", 90, "number"), new("gc", "Ghi chú", 120) };
        var a = e.Save(e.Create("Kho 2 E - 1", new EntryService.Template("t", "t", c1, false)), c1,
            new List<string[]> { new[] { "E.01.1.1", "5", CellColors.Set("", new[] { "sl" }, CellColors.Palette[0].Code) }, new[] { "E.01.1.2", "3", "" } });
        var b = e.Save(e.Create("Kho 2 E - 2", new EntryService.Template("t", "t", c2, false)), c2,
            new List<string[]> { new[] { "E.02.1.1", "7", "lẻ" } });
        var m = e.Merge(new[] { a, b }, "Kho 2 E gộp");
        Assert.Equal(new[] { "Vị trí", "Số lượng", "Ghi chú", "Nguồn gộp" }, m.Columns.Select(x => x.Header));   // khớp theo tên cột, cột mới nối cuối; 1.256 cột ẩn nguồn gộp
        Assert.Equal(0, m.Columns[3].Width);
        var rows = e.LoadWithColors(e.Pages().Single(p => p.Id == m.Id));
        Assert.Equal(3, rows.Count);
        Assert.Equal(new[] { "E.01.1.1", "E.01.1.2", "E.02.1.1" }, rows.Select(r => r[0]));
        Assert.Equal("lẻ", rows[2][2]);
        Assert.Contains("sl", CellColors.Codes(rows[0][4]).Keys);                                    // màu ô đi theo
        Assert.Equal(new[] { a.Id, a.Id, b.Id }, rows.Select(r => r[3]));                             // nguồn từng dòng

        // 1.256: tách lại — dòng thêm sau khi gộp đi theo dòng trên; tên = tên trang gốc; cột trống của phần đó bỏ
        var mp = e.Pages().Single(p => p.Id == m.Id);
        var mr = e.LoadWithColors(mp).Select(r => (IReadOnlyList<string>)r).ToList();
        mr.Insert(2, new[] { "E.01.1.9", "1", "", "", "" });
        mp = e.Save(mp, mp.Columns, mr);
        var parts = e.Split(mp);
        Assert.Equal(new[] { "Kho 2 E - 1", "Kho 2 E - 2" }, parts.Select(p => p.Name));
        var p1 = e.LoadWithColors(e.Pages().Single(p => p.Id == parts[0].Id));
        Assert.Equal(new[] { "E.01.1.1", "E.01.1.2", "E.01.1.9" }, p1.Select(r => r[0]));
        Assert.Equal(new[] { "Vị trí", "Số lượng" }, parts[0].Columns.Select(x => x.Header));
        Assert.Contains("sl", CellColors.Codes(p1[0][2]).Keys);
        Assert.Equal(new[] { "Vị trí", "Số lượng", "Ghi chú" }, parts[1].Columns.Select(x => x.Header));
        Assert.Throws<BusinessException>(() => e.Split(a));
        Assert.Equal(2, e.Pages().Count(p => p.Id == a.Id || p.Id == b.Id));                           // trang cũ giữ nguyên
        Assert.Throws<BusinessException>(() => e.Merge(new[] { a }, "x"));

        var path = Path.Combine(_dir, "gop.xlsx");
        e.ExportPages(path, new[] { a, b, m });
        var (_, _, sheets) = EntryService.ReadExcel(path);
        Assert.Equal(new[] { "Kho 2 E - 1", "Kho 2 E - 2", "Kho 2 E gộp" }, sheets);
        var (_, r2, _) = EntryService.ReadExcel(path, "Kho 2 E gộp");
        Assert.Equal(4, r2.Count);   // 3 dòng gộp + 1 dòng thêm sau khi gộp

        // chuyển file sang Lưu trữ cá nhân (ngăn «Nhập liệu», chưa đăng nhập Google → chỉ trên máy)
        var (sync, note) = _s.CongCuFiles.SendAsync(path, "Nhập liệu", "Nhập liệu").GetAwaiter().GetResult();
        Assert.Equal("local", sync);
        Assert.Contains("Nhập liệu", note);
        Assert.Contains(_s.LuuTru.Store.Ngans(), n => n.Name == "Nhập liệu");

        // 1.260: nhiều trang = 1 THƯ MỤC → mỗi file 1 mục (trước báo "File đã bị xóa / di chuyển")
        var dir = Path.Combine(_dir, "nhieu-trang"); Directory.CreateDirectory(dir);
        e.ExportPages(Path.Combine(dir, "a.xlsx"), new[] { a }); e.ExportPages(Path.Combine(dir, "b.xlsx"), new[] { b });
        var (sync2, note2) = _s.CongCuFiles.SendAsync(dir, "Nhập liệu", "Nhập liệu").GetAwaiter().GetResult();
        Assert.Equal("local", sync2);
        Assert.Contains("2 file", note2);
    }
}

public class DaNhap250Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-danhap-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public DaNhap250Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Danh_dau_da_nhap_xong_giu_khi_luu_lai_va_bo_duoc()
    {
        var e = _s.Entry;
        var tpl = EntryService.BuiltIn[0];
        var a = e.Create("Kho 2 E - 1", tpl); var b = e.Create("Kho 2 E - 2", tpl);
        e.SetDone(new[] { a.Id }, true);
        var pa = e.Pages().Single(p => p.Id == a.Id);
        Assert.True(pa.Done); Assert.Equal("admin", pa.DoneBy);
        Assert.False(e.Pages().Single(p => p.Id == b.Id).Done);
        var saved = e.Save(a, tpl.Columns, new List<string[]> { tpl.Columns.Select(_ => "x").ToArray() });   // bản trong bộ nhớ (chưa có cờ) lưu đè
        Assert.True(saved.Done);
        Assert.True(e.Pages().Single(p => p.Id == a.Id).Done);
        e.SetDone(new[] { a.Id }, false);
        Assert.False(e.Pages().Single(p => p.Id == a.Id).Done);
    }
}
