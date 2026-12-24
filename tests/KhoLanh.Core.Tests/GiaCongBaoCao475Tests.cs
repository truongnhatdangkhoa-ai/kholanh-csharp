using ClosedXML.Excel;
using KhoLanh.Core.GiaCong;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.475: Gia công — Hợp đồng lấy theo Sơ đồ kho + báo cáo tồn theo mẫu người dùng gửi.</summary>
public class GiaCongBaoCao475Tests
{
    private static GcRow R(int row, string vt, string size, double sl, double xuat, string nhap, string hd, string ngayXuat = "", double tl = 10.8) =>
        new("p", "Trang", row, GiaCongCore.Nl, vt, "VRHLBTNXAITGC3140IME1", size, tl, sl, xuat, sl - xuat, nhap, ngayXuat, "", hd, "", "CKQ", "");

    [Fact]
    public void Lay_tu_so_do_co_hop_dong()
    {
        var cot = SoDoChon.Cot.Of(new[] { "Loại", "Vị trí", "Mã hàng", "Size", "Số lượng", "LSX", "Hợp đồng", "Đặc tính" });
        var r = new KkRow { Code = "TG2.F.09.4.2", Known = true, Ma = "MA1", Ten = "Tôm HLSO 31/40 - CKQ - MAT-EX-001/26", Sl0 = 60, Tl = 10.8 };
        var c = SoDoChon.Cells(cot, r, (_, _) => "31/40").ToDictionary(x => x.C, x => x.V);
        Assert.Equal("MAT-EX-001/26", c[6]); Assert.Equal("CKQ", c[7]); Assert.False(c.ContainsKey(5));
        // trang không có cột Hợp đồng (mẫu Kiểm kê) → như cũ
        Assert.Equal(-1, SoDoChon.Cot.Of(new[] { "Vị trí", "Mã hàng", "Đặc tính" }).Hd);
    }

    [Fact]
    public void Dien_hop_dong_con_trong_chi_khi_chac()
    {
        Item It(string ma, string dt, string hd) => new() { Ma = ma, Ten = $"Tôm - {dt} - {hd}", Sl = 1 };
        var by = new Dictionary<string, Pos>
        {
            ["TG2.F.09.4.2"] = new() { Code = "TG2.F.09.4.2", It = { It("MA1", "CKQ", "HD1"), It("MA1", "CKQ", "HD1"), It("MA2", "CKQ", "HD2") } },
            ["TG2.F.09.4.3"] = new() { Code = "TG2.F.09.4.3", It = { It("MA1", "CKQ", "HD1"), It("MA1", "IQF", "HD3") } },
        };
        Assert.Equal("HD1", SoDoChon.HopDongCua(by, "TG2.F.09.4.2", "ma1", ""));
        Assert.Equal("", SoDoChon.HopDongCua(by, "TG2.F.09.4.3", "MA1", ""));       // 2 hợp đồng → không đoán
        Assert.Equal("HD3", SoDoChon.HopDongCua(by, "TG2.F.09.4.3", "MA1", "IQF"));  // đặc tính phân biệt được
        Assert.Equal("", SoDoChon.HopDongCua(by, "TG2.F.09.4.4", "MA1", ""));
        Assert.Equal("", SoDoChon.HopDongCua(by, "", "MA1", ""));
    }

    [Fact]
    public void Bao_cao_dung_mau_tong_nhap_tru_tong_xuat_bang_ton()
    {
        var rows = new List<GcRow>
        {
            R(3, "TG4.K.03.6.1", "31/40", 50, 0, "15/12/2026", "MAT-EX-002/26"),
            R(0, "TG2.F.09.4.2", "31/40", 60, 0, "05/12/2026", "MAT-EX-001/26"),
            R(1, "TG2.F.09.4.3", "31/40", 20, 20, "05/12/2026", "MAT-EX-001/26", "20/12/2026"),   // phần đã xuất hết
            R(2, "TG2.F.09.4.3", "31/40", 40, 0, "05/12/2026", "MAT-EX-001/26"),
        };
        using var ms = new MemoryStream(GcBaoCaoXlsx.Build(rows, new DateTime(2026, 12, 23)));
        using var wb = new XLWorkbook(ms);
        Assert.Equal(new[] { "Tổng", "Chi tiết", "Xuất" }, wb.Worksheets.Select(w => w.Name));
        var t = wb.Worksheet(1); var d = wb.Worksheet(2);
        Assert.Equal("BÁO CÁO TỒN KHO TÔM GIA CÔNG NHẬP KHẨU", t.Cell("A1").GetString());
        Assert.Equal("Cập nhật ngày : 23/12/2026", t.Cell("A2").GetString());
        Assert.Equal(new[] { "Loại nhập", "Ngày nhập", "INV", "Size", "Trọng lượng", "Tổng nhập", "Tổng xuất", "Tồn (kiện)", "Tồn (NET)" }, Enumerable.Range(1, 9).Select(c => t.Cell(4, c).GetString()));
        Assert.Equal(new[] { "Ngày nhập", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Đã xuất (kiện)", "Còn lại (kiện)", "Net còn lại (kg)", "INV", "Đặc tính", "Ngày xuất" },
            Enumerable.Range(1, 12).Select(c => d.Cell(2, c).GetString()));
        double V(IXLWorksheet w, string a) => w.Cell(a).CachedValue.GetNumber();
        Assert.Equal("05/12/2026", t.Cell("B5").GetFormattedString()); Assert.Equal("MAT-EX-001/26", t.Cell("C5").GetString());
        Assert.Equal((120.0, 20.0, 100.0), (V(t, "F5"), V(t, "G5"), V(t, "H5"))); Assert.Equal(1080, V(t, "I5"), 6);
        Assert.Equal("MAT-EX-002/26", t.Cell("C6").GetString());
        Assert.Equal("TỔNG", t.Cell("A7").GetString()); Assert.True(t.Range("A7:E7").IsMerged());
        Assert.Equal((170.0, 20.0, 150.0), (V(t, "F7"), V(t, "G7"), V(t, "H7"))); Assert.Equal(1620, V(t, "I7"), 6);
        // Chi tiết: xếp theo ngày › hợp đồng › vị trí; tổng khớp sheet Tổng
        Assert.Equal(new[] { "TG2.F.09.4.2", "TG2.F.09.4.3", "TG2.F.09.4.3", "TG4.K.03.6.1", "TỔNG" }, Enumerable.Range(3, 5).Select(r => d.Cell(r, 2).GetString()));
        Assert.True(d.Cell("G3").IsEmpty()); Assert.Equal(20, V(d, "G4")); Assert.Equal("20/12/2026", d.Cell("L4").GetFormattedString()); Assert.Equal(0, V(d, "H4"));
        Assert.Equal((170.0, 20.0, 150.0), (V(d, "F7"), V(d, "G7"), V(d, "H7"))); Assert.Equal(1620, V(d, "I7"), 6);
        var x = wb.Worksheet(3);
        Assert.Equal(new[] { "Ngày xuất", "LSX", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "SL xuất (kiện)", "Net xuất (kg)", "INV", "Đặc tính", "Ngày nhập", "Ghi chú" }, Enumerable.Range(1, 12).Select(c => x.Cell(2, c).GetString()));
        Assert.Equal(("20/12/2026", "TG2.F.09.4.3", "TỔNG"), (x.Cell("A3").GetFormattedString(), x.Cell("C3").GetString(), x.Cell("B4").GetString()));
        Assert.Equal((20.0, 20.0), (V(x, "G3"), V(x, "G4"))); Assert.Equal(216, V(x, "H4"), 6);
        Assert.Equal(("Times New Roman", 16.0), (d.Cell("A3").Style.Font.FontName, d.Cell("A3").Style.Font.FontSize));
    }

    [Fact]
    public void Chua_xuat_gi_sheet_xuat_chi_co_tieu_de_va_tong_0()
    {
        using var ms = new MemoryStream(GcBaoCaoXlsx.Build(new[] { R(0, "A", "31/40", 5, 0, "05/12/2026", "HD1") }, new DateTime(2026, 12, 23)));
        using var wb = new XLWorkbook(ms); var x = wb.Worksheet("Xuất");
        Assert.Equal("TỔNG", x.Cell("B3").GetString()); Assert.Equal(0, x.Cell("G3").GetDouble()); Assert.False(x.Cell("G3").HasFormula);
    }

    /// <summary>1 vị trí xuất 2 ngày khác nhau (tách dòng): mỗi dòng giữ đúng ngày xuất của nó, không lấy ngày cuối trong sổ.</summary>
    [Fact]
    public void Mot_vi_tri_xuat_2_ngay_giu_dung_ngay_tung_lan()
    {
        var cols = Core.Entry.EntryService.GiaCongTpl.Columns; int C(string h) => cols.FindIndex(c => c.Header == h);
        string[] Row(string sl, string xuat, string ngay) { var r = new string[cols.Count]; Array.Fill(r, ""); r[C("Vị trí")] = "TG2.F.09.4.3"; r[C("Mã hàng")] = "MA1"; r[C("Trọng lượng")] = "10.8"; r[C("Số lượng")] = sl; r[C("Số lượng xuất")] = xuat; r[C("Ngày xuất")] = ngay; r[C("Ngày nhập")] = "05/12/2026"; return r; }
        var data = new List<string[]> { Row("20", "20", "20/12/2026"), Row("30", "30", "22/12/2026"), Row("10", "", "") };
        Core.Entry.EntryService.SoItem So(string ngay, double sl) => new(ngay, "p", "TG2.F.09.4.3", "MA1", sl, ngay, "xn", "", "");
        var so = new[] { So("20/12/2026", 20), So("22/12/2026", 30) };
        var pages = new[] { ("p", "Trang", (IReadOnlyList<Core.Grid.GridColumn>)cols, data) };
        Assert.Equal(new[] { ("20/12/2026", 20.0), ("22/12/2026", 30.0) }, GcBaoCaoXlsx.SapXuat(GcNxt.TonAsOf(pages, so, new DateTime(2026, 12, 23))).Select(r => (r.NgayXuat, r.Xuat)));
        Assert.Equal(new[] { ("20/12/2026", 20.0) }, GcBaoCaoXlsx.SapXuat(GcNxt.TonAsOf(pages, so, new DateTime(2026, 12, 21))).Select(r => (r.NgayXuat, r.Xuat)));
    }

    [Fact]
    public void Tach_dong_khi_khac_trong_luong_hoac_thieu_ngay()
    {
        var g = GcBaoCaoXlsx.Tong(new[] { R(0, "A", "31/40", 1, 0, "", ""), R(1, "B", "31/40", 2, 0, "05/12/2026", "HD1"), R(2, "C", "31/40", 3, 0, "05/12/2026", "hd1 ", tl: 9) });
        Assert.Equal(3, g.Count); Assert.Null(g[2].Ngay); Assert.Equal("", g[2].Hd);
    }

    [Fact]
    public void Trang_cu_cot_Hop_dong_thanh_INV_giu_nguyen_so_lieu_478()
    {
        var cu = Core.Entry.EntryService.GiaCongTpl.Columns.Select(c => new Core.Grid.GridColumn(c.Key, c.Header == "INV" ? "Hợp đồng" : c.Header, c.Width, c.Type) { Auto = c.Auto, Formula = c.Formula }).ToList();
        var moi = Core.Entry.EntryService.UpgradeGiaCong(cu);
        Assert.Equal(Core.Entry.EntryService.GiaCongTpl.Columns.Select(c => (c.Key, c.Header, c.Formula)), moi.Select(c => (c.Key, c.Header, c.Formula)));
        // trang chưa đổi tên (bản cũ lưu) và trang đã đổi đều đọc ra cùng hợp đồng
        var d = cu.Select(c => c.Header switch { "Mã hàng" => "PD 26/30", "Số lượng" => "10", "Hợp đồng" => "MAT-EX-001", _ => "" }).ToArray();
        Assert.Equal("MAT-EX-001", GcNxt.Rows("p", "P", cu, new[] { d })[0].Hd);
        Assert.Equal("MAT-EX-001", GcNxt.Rows("p", "P", moi, new[] { d })[0].Hd);
        Assert.Equal(moi.FindIndex(c => c.Header == "INV"), SoDoChon.Cot.Of(moi.Select(c => c.Header)).Hd);
    }

    [Fact]
    public void Thanh_pham_co_bang_rieng_o_Tong_va_sheet_rieng_481()
    {
        GcRow T(int row, string vt, string size, double sl, double xuat, string nhap, string lsx) => R(row, vt, size, sl, xuat, nhap, "INV9", tl: 10) with { Loai = GiaCongCore.Tp, Lsx = lsx };
        var rows = new[]
        {
            T(5, "TG1.B.03.2.1", "31/40", 55, 0, "23/12/2026", "26.12.002-22/12"), T(6, "TG1.B.03.2.2", "31/40", 5, 0, "22/12/2026", "26.12.001-21/12"), T(4, "TG1.B.02.1.2", "31/40", 38, 10, "21/12/2026", "26.12.001-20/12"),
            T(3, "TG1.B.02.1.1", "26/30", 45, 0, "21/12/2026", "26.12.001-20/12"), R(0, "TG2.F.09.4.2", "31/40", 60, 0, "05/12/2026", "MAT-EX-001/26"),
        };
        using var ms = new MemoryStream(GcBaoCaoXlsx.Build(rows, new DateTime(2026, 12, 23))); using var wb = new XLWorkbook(ms);
        var t = wb.Worksheet("Tổng"); var p = wb.Worksheet("Thành phẩm");
        double V(IXLWorksheet w, string a) => w.Cell(a).CachedValue.GetNumber();
        // bảng nguyên liệu: 1 dòng + TỔNG, không cộng thành phẩm
        Assert.Equal((60.0, 60.0), (V(t, "F6"), V(t, "H6")));
        Assert.Equal(("Tồn Thành Phẩm", "LSX", "TỔNG"), (t.Cell("A8").GetString(), t.Cell("A9").GetString(), t.Cell("A13").GetString()));
        Assert.True(t.Range("A13:E13").IsMerged());
        Assert.Equal(new[] { ("26.12.001", "26/30", 45.0), ("26.12.001", "31/40", 43.0), ("26.12.002", "31/40", 55.0) },   // khác date / ngày nhập vẫn gộp 1 dòng
            Enumerable.Range(10, 3).Select(r => (t.Cell(r, 1).GetString(), t.Cell(r, 4).GetString(), t.Cell(r, 6).GetDouble())));
        Assert.DoesNotContain("Loại nhập", t.Row(9).CellsUsed().Select(c => c.GetString()));
        Assert.DoesNotContain("Ngày nhập", t.Row(9).CellsUsed().Select(c => c.GetString()));
        Assert.Equal((143.0, 10.0, 133.0, 1330.0), (V(t, "F13"), V(t, "G13"), V(t, "H13"), V(t, "I13")));
        // sheet Thành phẩm khớp bảng trên; Chi tiết không có thành phẩm
        Assert.Equal(new[] { ("26.12.001", "20/12", "TG1.B.02.1.1"), ("26.12.001", "20/12", "TG1.B.02.1.2"), ("26.12.001", "21/12", "TG1.B.03.2.2"), ("26.12.002", "22/12", "TG1.B.03.2.1") },
            Enumerable.Range(3, 4).Select(r => (p.Cell(r, 2).GetString(), p.Cell(r, 3).GetString(), p.Cell(r, 4).GetString())));
        Assert.Equal((143.0, 1430.0, 10.0, 133.0, 1330.0), (V(p, "H7"), V(p, "I7"), V(p, "J7"), V(p, "K7"), V(p, "L7")));
        Assert.Equal("TỔNG", wb.Worksheet("Chi tiết").Cell("B4").GetString());
    }

    [Fact]
    public void Chua_co_thanh_pham_thi_khong_tao_bang_va_sheet_484()
    {
        using var ms = new MemoryStream(GcBaoCaoXlsx.Build(new[] { R(0, "A", "31/40", 5, 0, "05/12/2026", "HD1") }, new DateTime(2026, 12, 23))); using var wb = new XLWorkbook(ms);
        Assert.Equal(new[] { "Tổng", "Chi tiết", "Xuất" }, wb.Worksheets.Select(w => w.Name));
        Assert.Equal(6, wb.Worksheet("Tổng").LastRowUsed(XLCellsUsedOptions.All)!.RowNumber());   // hết ở dòng TỔNG nguyên liệu
        // chỉ có thành phẩm: vẫn đủ bảng nguyên liệu (0) + bảng / sheet thành phẩm
        using var ms2 = new MemoryStream(GcBaoCaoXlsx.Build(new[] { R(0, "A", "31/40", 5, 0, "05/12/2026", "HD1") with { Loai = GiaCongCore.Tp } }, new DateTime(2026, 12, 23))); using var w2 = new XLWorkbook(ms2);
        Assert.Equal(0, w2.Worksheet("Tổng").Cell("F5").GetDouble()); Assert.False(w2.Worksheet("Chi tiết").Cell("F3").HasFormula);
        Assert.Equal("HD1", w2.Worksheet("Tổng").Cell("A9").GetString());   // chưa ghi LSX → lấy INV như định mức
    }
}
