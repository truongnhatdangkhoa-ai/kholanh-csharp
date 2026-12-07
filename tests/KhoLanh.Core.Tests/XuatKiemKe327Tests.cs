using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.327: dòng đã xuất khóa / Hoàn xuất / khoảng xuất / chốt lưu danh sách đã xuất.</summary>
public class XuatKiemKe327Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-xk-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string Ma1 = "VRHLBTNXECR003140IME1", Ma2 = "VRHLBTNXXXR002630IME1";
    public XuatKiemKe327Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private EntryService.PageInfo Page(string name, params (string vt, string ma, string sl, string xuat, string ngay)[] rows)
    {
        var e = _s.Entry;
        var kk = e.Templates().First(x => x.Id == "kiem-ke");
        var p = e.Create(name, kk);
        int C(string h) => p.Columns.FindIndex(c => c.Header == h);
        var n = p.Columns.Count;
        var data = rows.Select(r => { var a = new string[n + 1]; Array.Fill(a, ""); a[C("Vị trí")] = r.vt; a[C("Mã hàng")] = r.ma; a[C("Số lượng")] = r.sl; a[C("Số lượng xuất")] = r.xuat; a[C("Ngày xuất")] = r.ngay; return a; }).ToList();
        return e.Save(p, p.Columns, data);
    }

    [Fact]
    public void Dong_da_xuat_nhan_ra_khoa_va_hoan_xuat_can_ly_do_ghi_nhat_ky()
    {
        var e = _s.Entry;
        var p = Page("T1", ("TG1.A.01.1.1", Ma1, "10", "4", "02/12/2026"), ("TG1.A.01.1.2", Ma2, "6", "", ""), ("TG1.A.01.1.3", "", "", "3", ""));
        var list = e.XuatList(KiemKeService.IsKkPage);
        Assert.Single(list);                                     // dòng 3 có SL xuất nhưng không có mã → không tính
        Assert.Equal((p.Name, 1, Ma1, "4"), (list[0].PageName, list[0].RowNo, list[0].Ma, list[0].Sl));
        Assert.Equal(1, e.XuatCounts(new[] { p.Id })[p.Id]);

        // Bảng dữ liệu không được sửa dòng đã xuất
        var a = e.AggregateByTemplate(KiemKeService.IsKkPage).Single();
        var sl = a.Columns.FindIndex(c => c.Header == "Số lượng");
        var bad = e.ApplyEdits(a, new[] { new EntryService.CellEdit(p.Id, 0, sl, "10", "11") });
        Assert.Equal(0, bad.Cells); Assert.Contains("đã xuất", bad.Conflicts.Single());
        Assert.Equal(1, e.ApplyEdits(a, new[] { new EntryService.CellEdit(p.Id, 1, sl, "6", "7") }).Cells);   // dòng chưa xuất vẫn sửa được

        Assert.Throws<BusinessException>(() => e.HoanXuat(new[] { (p.Id, 0) }, "  "));
        Assert.Equal(0, e.HoanXuat(new[] { (p.Id, 1) }, "thử"));                  // dòng chưa xuất bỏ qua
        Assert.Equal(1, e.HoanXuat(new[] { (p.Id, 0) }, "nhập nhầm"));
        Assert.Empty(e.XuatList(KiemKeService.IsKkPage));
        var pg = e.Pages().Single(x => x.Id == p.Id);
        var row = e.LoadWithColors(pg)[0];
        Assert.Equal("", row[pg.Columns.FindIndex(c => c.Header == "Số lượng xuất")]);
        Assert.Equal("", row[pg.Columns.FindIndex(c => c.Header == "Ngày xuất")]);
        Assert.Equal("10", row[pg.Columns.FindIndex(c => c.Header == "Số lượng còn lại")]);   // công thức tính lại
        Assert.Contains(_s.Audit.Recent(50), x => x.Action.Contains("hoàn xuất") && x.Detail.Contains("nhập nhầm"));
        // hết khóa → sửa được
        Assert.Equal(1, e.ApplyEdits(e.AggregateByTemplate(KiemKeService.IsKkPage).Single(), new[] { new EntryService.CellEdit(p.Id, 0, sl, "10", "12") }).Cells);
    }

    [Fact]
    public void Chon_dong_xuat_ghi_SL_va_ngay_vao_trang_khoa_dong_va_bo_qua_dong_sai_331()
    {
        var e = _s.Entry;
        var p = Page("T2", ("TG1.A.01.1.1", Ma1, "10", "", ""), ("TG1.A.01.1.2", Ma2, "6", "", ""), ("TG1.A.01.1.3", Ma1, "5", "2", "01/12/2026"), ("TG1.A.01.1.4", "", "4", "", ""));
        Assert.Throws<BusinessException>(() => e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "") }, " "));
        var r = e.XuatDong(new[]
        {
            new EntryService.XuatItem(p.Id, 0, ""),        // xuất hết 10
            new EntryService.XuatItem(p.Id, 1, "4"),       // xuất một phần
            new EntryService.XuatItem(p.Id, 2, "1"),       // đã xuất → bỏ qua
            new EntryService.XuatItem(p.Id, 3, "1"),       // không có mã → bỏ qua
        }, "05/12/2026");
        Assert.Equal(2, r.Rows); Assert.Equal(2, r.Skipped.Count);
        var pg = e.Pages().Single(x => x.Id == p.Id);
        int C(string h) => pg.Columns.FindIndex(c => c.Header == h);
        var d = e.LoadWithColors(pg);
        Assert.Equal(("10", "05/12/2026", "0"), (d[0][C("Số lượng xuất")], d[0][C("Ngày xuất")], d[0][C("Số lượng còn lại")]));
        Assert.Equal(("4", "0"), (d[1][C("Số lượng xuất")], d[1][C("Số lượng còn lại")]));   // 1.349: xuất một phần → dòng 1 giữ phần đã xuất,
        Assert.Equal(("", "2"), (d[2][C("Số lượng xuất")], d[2][C("Số lượng còn lại")]));       //        dòng 2 = phần còn lại (mở)
        Assert.Equal(3, e.XuatList(KiemKeService.IsKkPage).Count);   // 2 vừa xuất + 1 có sẵn
        Assert.Equal(0, e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "") }, "05/12/2026").Rows);   // xuất lại: khóa
        Assert.Equal(0, e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 1, "") }, "05/12/2026").Rows);
        Assert.Contains(_s.Audit.Recent(50), x => x.Action.Contains("xuất kiểm kê") && x.Detail.Contains("05/12/2026"));
        var big = e.XuatDong(new[] { new EntryService.XuatItem(p.Id, 4, "") }, "05/12/2026");   // dòng không mã (đã dịch xuống 1)
        Assert.Equal(0, big.Rows);
        Assert.Equal(2, e.HoanXuat(new[] { (p.Id, 0), (p.Id, 1) }, "nhầm"));   // Hoàn xuất vẫn dùng được
    }

    [Fact]
    public void Dong_da_xuat_van_sua_duoc_cot_Ngay_nhap_366()
    {
        var m = new GridModel();
        m.Load(new[] { new GridColumn("a", "Mã hàng", 50), new GridColumn("b", "Số lượng xuất", 50), new GridColumn("n", "Ngày nhập", 50) },
            new List<string[]> { new[] { "Y", "5", "07/12/2026" } });
        m.RowFrozen = r => r < m.RowCount && m.Get(r, 1).Length > 0;
        m.FrozenExemptCol = c => c == 2;
        m.SetCells(new[] { (0, 2, "05/12/2026") });
        Assert.Equal("05/12/2026", m.Get(0, 2));
        m.SetCells(new[] { (0, 1, "9"), (0, 0, "Z") });
        Assert.Equal("5", m.Get(0, 1)); Assert.Equal("Y", m.Get(0, 0));   // ô khác vẫn khóa
    }

    [Fact]
    public void Luoi_dong_bang_khoa_dong_nhung_cho_o_tu_dien_cung_lan_go()
    {
        var m = new GridModel();
        m.Load(new[] { new GridColumn("a", "Mã", 50), new GridColumn("b", "SL xuất", 50), new GridColumn("c", "Ngày xuất", 50) },
            new List<string[]> { new[] { "X", "", "" }, new[] { "Y", "5", "01/12" } });
        m.RowFrozen = r => r < m.RowCount && m.Get(r, 1).Length > 0;
        m.Derive = ch => ch.Where(x => x.c == 1 && x.after.Length > 0).Select(x => (x.r, 2, "hôm nay"));
        m.SetCells(new[] { (1, 0, "Z") });
        Assert.Equal("Y", m.Get(1, 0));                          // dòng 1 đã xuất: bị khóa
        Assert.True(m.LockedHit);
        m.SetCells(new[] { (0, 1, "3") });                        // gõ SL xuất vào dòng 0: được; ô tự điền kèm theo vẫn ghi
        Assert.Equal("3", m.Get(0, 1)); Assert.Equal("hôm nay", m.Get(0, 2));
        m.SetCells(new[] { (0, 0, "W") });                        // ngay sau đó dòng 0 khóa
        Assert.Equal("X", m.Get(0, 0));
        m.DeleteRows(0, 1);
        Assert.Equal(2, m.RowCount);                              // không xóa được dòng khóa
        m.SetCells(new[] { (0, 1, ""), (0, 2, "") }, force: true);   // Hoàn xuất (ép)
        m.SetCells(new[] { (0, 0, "W") });
        Assert.Equal("W", m.Get(0, 0));
    }

    [Fact]
    public void Khoang_xuat_bat_dau_sau_ban_chot_hieu_luc_truoc_do()
    {
        EntryService.PageInfo P(string t) => new("p" + t, "T" + t, "kiem-ke", t, t, "", 1, false, new List<GridColumn>());
        KiemKeService.Chot C(int v, string at) => new() { Ver = v, Kind = "chot", At = at, By = "KHOA", LyDo = "x" };
        var pages = new[] { P("2026-11-20 08:00:00"), P("2026-11-21 09:00:00"), P("2026-12-01 08:05:00"), P("2026-12-02 10:00:00"), P("2026-12-04 07:00:00") };
        var c1 = C(1, DateTime.SpecifyKind(new DateTime(2026, 11, 22, 3, 0, 0), DateTimeKind.Local).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"));
        var c2 = C(2, DateTime.SpecifyKind(new DateTime(2026, 12, 3, 17, 30, 0), DateTimeKind.Local).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"));
        var eff = new List<KiemKeService.Chot> { c1, c2 };
        var r1 = KiemKeXuat.RangeFor(eff, pages, c1, DateTime.Now);
        Assert.Equal(new DateTime(2026, 11, 20, 8, 0, 0), r1.From);                       // đợt đầu: từ trang đầu tiên
        var r2 = KiemKeXuat.RangeFor(eff, pages, c2, DateTime.Now);
        Assert.Equal(new DateTime(2026, 12, 1, 8, 5, 0), r2.From);                        // sau chốt v1
        Assert.Equal(new DateTime(2026, 12, 3, 17, 30, 0), r2.To);
        Assert.True(KiemKeXuat.InRange(pages[3], r2.From, r2.To)); Assert.False(KiemKeXuat.InRange(pages[4], r2.From, r2.To));
        var live = KiemKeXuat.RangeFor(eff, pages, null, new DateTime(2026, 12, 5, 9, 0, 0));
        Assert.Equal(new DateTime(2026, 12, 4, 7, 0, 0), live.From);                      // đang kiểm kê: sau chốt v2
        Assert.False(live.Chot);
    }

    [Fact]
    public void Chot_ky_luu_kem_danh_sach_dong_da_xuat()
    {
        var p = Page("T1", ("TG1.A.01.1.1", Ma1, "10", "4", "02/12/2026"), ("TG1.A.01.1.2", Ma2, "6", "", ""));
        var kk = _s.KiemKe; kk.Load(); kk.SetChosen(new[] { p.Id }, false);
        var c = kk.DoChot("xong");
        var snap = kk.ChotXuat(c.Ver);
        Assert.Equal((Ma1, "4"), (snap.Single().Ma, snap.Single().Sl));
        _s.Entry.HoanXuat(new[] { (p.Id, 0) }, "đổi ý");                                  // hoàn xuất sau chốt → bản chốt vẫn giữ bằng chứng
        Assert.Single(kk.ChotXuat(c.Ver));
        Assert.Single(kk.EffectiveChots());
        kk.MoChot("đếm lại");
        Assert.Empty(kk.EffectiveChots());
    }
}
