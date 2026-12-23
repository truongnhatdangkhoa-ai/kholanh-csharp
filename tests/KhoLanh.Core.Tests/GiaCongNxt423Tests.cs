using KhoLanh.Core.Entry;
using KhoLanh.Core.GiaCong;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.423: Gia công làm theo Kiểm kê — trang nhập ở database riêng «gia-cong-nxt», xuất ghi SL + Ngày + LSX + sổ xuất, tồn theo ngày, định mức theo LSX.</summary>
public class GiaCongNxt423Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-gc423-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;

    public GiaCongNxt423Tests()
    {
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static string[] Row(EntryService.Template t, params (string H, string V)[] set)
    {
        var r = new string[t.Columns.Count]; Array.Fill(r, "");
        foreach (var (h, v) in set) r[t.Columns.FindIndex(c => c.Header == h)] = v;
        return r;
    }

    [Fact]
    public void Gia_cong_pages_live_in_own_database_not_mixed_into_nhap_lieu()
    {
        var gc = _s.GiaCongNhap; var tpl = EntryService.GiaCongTpl;
        Assert.Equal(GiaCongCore.DbNxt, gc.Db);
        Assert.Equal(new[] { "gia-cong" }, gc.Templates().Where(t => t.BuiltIn).Select(t => t.Id));
        var p = gc.Create("Gia công 1", tpl);
        gc.Save(p, tpl.Columns, new List<string[]> { Row(tpl, ("Loại", "Nguyên liệu"), ("Mã hàng", "HLSO"), ("Số lượng", "10"), ("Trọng lượng", "10")) });
        Assert.Single(gc.Pages());
        Assert.Empty(_s.Entry.Pages());
        Assert.Contains("T-" + p.Id, _s.Modules.ListSheets(GiaCongCore.DbNxt));
        Assert.DoesNotContain("T-" + p.Id, _s.Modules.ListSheets(EntryService.NhapLieuDb));
        Assert.True(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage(gc.Pages().Single()));
        var back = gc.Load(gc.Pages().Single());
        Assert.Equal("100", back[0][tpl.Columns.FindIndex(c => c.Header == "Tổng Net(kg)")]);
    }

    [Fact]
    public void Xuat_writes_qty_day_lsx_splits_rest_and_so_then_ton_and_dinh_muc()
    {
        var gc = _s.GiaCongNhap; var tpl = EntryService.GiaCongTpl;
        var p = gc.Create("Gia công 1", tpl);
        p = gc.Save(p, tpl.Columns, new List<string[]>
        {
            Row(tpl, ("Loại", "Nguyên liệu"), ("Vị trí", "A1"), ("Mã hàng", "HLSO 16/20"), ("Số lượng", "10"), ("Trọng lượng", "20"), ("Ngày nhập", "01/12/2026")),
            Row(tpl, ("Loại", "Thành phẩm"), ("Vị trí", "B1"), ("Mã hàng", "PD 26/30"), ("Số lượng", "30"), ("Trọng lượng", "5"), ("INV", "HD9"), ("Ngày nhập", "05/12/2026")),
        });
        var r = gc.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "4", new Dictionary<string, string> { ["lsx"] = "LSX1" }) }, "03/12/2026");
        Assert.Equal(1, r.Rows);
        Assert.Equal(1, gc.SoDongBo(new[] { p.Id }, nguonTang: EntryService.NguonXacNhan));
        var so = gc.SoList();
        Assert.Equal(EntryService.NguonXacNhan, Assert.Single(so).Nguon);
        Assert.Equal(4, so[0].Sl);

        var page = gc.Pages().Single();
        var rows = GcNxt.Rows(page.Id, page.Name, page.Columns, gc.Load(page));
        Assert.Equal(3, rows.Count);   // dòng 0 = phần đã xuất, dòng 1 = phần còn lại 6, dòng 2 = thành phẩm
        Assert.Equal(("LSX1", 4.0, "03/12/2026"), (rows[0].Lsx, rows[0].Xuat, rows[0].NgayXuat));
        Assert.Equal(6, rows[1].ConLai); Assert.False(rows[1].DaXuat); Assert.Equal("", rows[1].Lsx);
        Assert.Equal(GiaCongCore.Tp, rows[2].Loai);

        var data = gc.Load(page);
        var pages = new[] { (page.Id, page.Name, (IReadOnlyList<KhoLanh.Core.Grid.GridColumn>)page.Columns, data) };
        var t02 = GcNxt.TonAsOf(pages, so, new DateTime(2026, 12, 2));
        Assert.Equal(10, t02.Where(x => x.Loai == GiaCongCore.Nl).Sum(x => x.ConLai));   // chưa xuất
        Assert.DoesNotContain(t02, x => x.Loai == GiaCongCore.Tp);                         // thành phẩm nhập 05/12
        var t10 = GcNxt.TonAsOf(pages, so, new DateTime(2026, 12, 10));
        Assert.Equal(6, t10.Where(x => x.Loai == GiaCongCore.Nl).Sum(x => x.ConLai));
        Assert.Equal(30, t10.Where(x => x.Loai == GiaCongCore.Tp).Sum(x => x.ConLai));

        var dm = Assert.Single(GcNxt.DinhMuc(rows.Select(x => x.Loai == GiaCongCore.Tp ? x with { Lsx = "LSX1" } : x)));
        Assert.Equal(("LSX1", 80.0, 150.0, 1), (dm.Lsx, dm.NlKg, dm.TpKg, dm.LanXuat));
        Assert.Equal("2026-12-03", dm.NgayTu);

        // hoàn xuất → sổ ghi dòng âm, tồn quay lại 10
        Assert.Equal(1, gc.HoanXuat(new[] { (page.Id, 0) }, "nhầm"));
        Assert.Equal(0, gc.SoList().Sum(x => x.Sl), 6);
    }

    [Fact]
    public void Hoan_xuat_tra_LSX_ve_nhu_truoc_khi_xuat_484()
    {
        var gc = _s.GiaCongNhap; var tpl = EntryService.GiaCongTpl;
        int C(string h) => tpl.Columns.FindIndex(c => c.Header == h);
        var p = gc.Create("Gia công 1", tpl);
        string[] Nl(string vt, string lsx, string xuat = "") => Row(tpl, ("Loại", "Nguyên liệu"), ("Vị trí", vt), ("Mã hàng", "HLSO"), ("Số lượng", "60"), ("Trọng lượng", "10.8"), ("LSX", lsx),
            ("Số lượng xuất", xuat), ("Ngày xuất", xuat.Length > 0 ? "01/12/2026" : ""));
        gc.Save(p, tpl.Columns, new List<string[]>
        {
            Nl("A1", ""), Nl("A2", "KH: 1, 2"), Nl("A3", "26.12.097", "60"),   // A3: xuất từ bản cũ, không có ghi nhớ
            Row(tpl, ("Loại", "Thành phẩm"), ("Vị trí", "B1"), ("Mã hàng", "PD"), ("Số lượng", "30"), ("LSX", "26.12.001-20/12"), ("Số lượng xuất", "30"), ("Ngày xuất", "01/12/2026")),
            Nl("A4", "", "20"),
        });
        var lsx = new Dictionary<string, string> { ["lsx"] = "26.12.097" };
        Assert.Equal(2, gc.XuatDong(new[] { new EntryService.XuatItem(p.Id, 0, "", lsx), new EntryService.XuatItem(p.Id, 1, "", lsx) }, "03/12/2026").Rows);
        List<string[]> D() => gc.LoadWithColors(gc.Pages().Single());
        Assert.Equal(new[] { "26.12.097", "26.12.097" }, D().Take(2).Select(r => r[C("LSX")]));
        Assert.Equal(4, gc.HoanXuat(new[] { (p.Id, 0), (p.Id, 1), (p.Id, 2), (p.Id, 3) }, "nhầm"));
        var d = D();
        Assert.Equal(new[] { "", "KH: 1, 2", "", "26.12.001-20/12" }, d.Take(4).Select(r => r[C("LSX")]));
        Assert.All(d.Take(4), r => { Assert.Equal("", r[C("Số lượng xuất")]); Assert.DoesNotContain(CellColors.LsxKey, r[^1]); });
        // xuất lại sau khi hoàn vẫn nhớ đúng; phần còn lại tách ra không mang LSX của lần xuất
        gc.XuatDong(new[] { new EntryService.XuatItem(p.Id, 1, "", lsx) }, "04/12/2026"); gc.HoanXuat(new[] { (p.Id, 1) }, "nhầm");
        Assert.Equal("KH: 1, 2", D()[1][C("LSX")]);
        var moi = D(); moi[4][C("LSX")] = "26.12.097"; gc.Save(gc.Pages().Single(), tpl.Columns, moi);
        Assert.Equal(1, gc.TachConLai(new[] { (p.Id, 4) }).Rows);
        Assert.Equal(new[] { "26.12.097", "" }, D().Skip(4).Take(2).Select(r => r[C("LSX")]));
    }

    [Fact]
    public void Loai_and_rows_from_ton_an_an()
    {
        Assert.Equal(GiaCongCore.Tp, GcNxt.LoaiOf("Thành phẩm"));
        Assert.Equal(GiaCongCore.Tp, GcNxt.LoaiOf("tp"));
        Assert.Equal(GiaCongCore.Nl, GcNxt.LoaiOf(""));
        Assert.Equal(GiaCongCore.Nl, GcNxt.LoaiOf("NL"));
        var tpl = EntryService.GiaCongTpl;
        var src = new[]
        {
            new GcLive("PD 26/30", "Tôm PD", "26/30", "IQF", "HD9", "C2", 12, 60),
            new GcLive("X", "", "", "", "", "C3", 0, 0),
        };
        var rows = GcNxt.RowsFromSrc(src, GiaCongCore.Tp, tpl.Columns, new DateTime(2026, 12, 13));
        var r = Assert.Single(rows);
        string C(string h) => r[tpl.Columns.FindIndex(c => c.Header == h)];
        Assert.Equal(("Thành phẩm", "C2", "PD 26/30", "12", "5", "HD9", "HD9", "13/12/2026", "IQF"),
            (C("Loại"), C("Vị trí"), C("Mã hàng"), C("Số lượng"), C("Trọng lượng"), C("LSX"), C("INV"), C("Ngày nhập"), C("Đặc tính")));
        var many = Assert.Single(GcNxt.RowsFromSrc(new[] { new GcLive("HLSO", "", "", "", "", "A1, A2", 4, 40) }, GiaCongCore.Nl, tpl.Columns, new DateTime(2026, 12, 13)));
        Assert.Equal(("", "Vị trí An An: A1, A2", "Nguyên liệu"), (many[tpl.Columns.FindIndex(c => c.Header == "Vị trí")], many[tpl.Columns.FindIndex(c => c.Header == "Ghi chú")], many[0]));
    }

    [Fact]
    public void Goi_y_thanh_pham_theo_lsx_da_xuat()
    {
        var live = new Dictionary<string, GcLive>
        {
            ["a"] = new GcLive("PD", "", "", "", "LSX1", "C2", 5, 25),
            ["b"] = new GcLive("PD", "", "", "", "HD7", "C3", 5, 25),
        };
        var rows = new[] { new GcRow("p", "P", 0, GiaCongCore.Nl, "", "HLSO", "", 10, 4, 4, 0, "", "03/12/2026", "lsx1", "", "", "", "") };
        Assert.Equal("LSX1", Assert.Single(GcNxt.GoiYTp(live, rows)).Hd);
    }

    [Theory]
    [InlineData("26.12.097-03/12", "26.12.097")]
    [InlineData(" 26.12.097 - 3/12 ", "26.12.097")]
    [InlineData("26.12.097A–03.12AB", "26.12.097A")]
    [InlineData("26.12.097", "26.12.097")]
    [InlineData("LSX 26.12.097-03/12", "26.12.097")]
    [InlineData("26.12.097-2", "26.12.097-2")]
    [InlineData("LSX 25-118", "LSX 25-118")]
    [InlineData("MAT-EX-001/26", "MAT-EX-001/26")]
    public void Lsx_goc_bo_date_san_pham_478(string s, string goc) => Assert.Equal(goc, GcNxt.LsxGoc(s));

    [Fact]
    public void Dinh_muc_gop_lsx_co_date_san_pham_478()
    {
        // số liệu như ảnh người dùng gửi: NL xuất 2 lần cho 26.12.097, TP nhập ghi 26.12.097-03/12
        GcRow R(string loai, string lsx, double sl, double xuat, double tl) => new("p", "P", 0, loai, "", "M", "", tl, sl, xuat, sl - xuat, "", xuat > 0 ? "23/12/2026" : "", lsx, "", "", "", "");
        var dm = Assert.Single(GcNxt.DinhMuc(new[] { R(GiaCongCore.Tp, "26.12.097-03/12", 21.7, 0, 10), R(GiaCongCore.Nl, "26.12.097", 100, 100, 9), R(GiaCongCore.Nl, "26.12.097", 44, 44, 9) }));
        Assert.Equal(("26.12.097", 1296.0, 217.0, 2), (dm.Lsx, dm.NlKg, dm.TpKg, dm.LanXuat));
        Assert.Equal(5.9724, dm.DinhMuc!.Value, 3); Assert.Equal(16.74, dm.ThuHoi!.Value, 2); Assert.Equal(83.26, dm.HaoHut!.Value, 2);
        var live = new Dictionary<string, GcLive> { ["a"] = new("PD", "", "", "", "26.12.097-03/12", "C2", 5, 25) };
        Assert.Single(GcNxt.GoiYTp(live, new[] { R(GiaCongCore.Nl, "26.12.097", 4, 4, 9) }));
    }
}
