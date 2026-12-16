using ClosedXML.Excel;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Xunit;
using St = KhoLanh.Core.TonKho.XlsxOut.St;

namespace KhoLanh.Core.Tests;

/// <summary>
/// 1.440: «kho xuất file báo cáo bị đứng máy khi sử dụng ở máy yếu» — <see cref="XlsxOut.Save(string, CancellationToken)"/> ghi thẳng file .xlsx
/// (<see cref="XlsxGhiThang"/>) thay ClosedXML. File mới phải Y NHƯ đường cũ (ClosedXML + XlsxSoNguyen) ở MỌI ô: giá trị, công thức, font, màu, nền,
/// căn lề, xuống dòng, viền, định dạng số; cùng gộp ô, AutoFilter, cố định dòng, độ rộng cột, vừa trang.
/// </summary>
[Collection("NhomTuThem")]
public class XlsxGhiThangTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-gt-" + Guid.NewGuid().ToString("N"));
    public XlsxGhiThangTests() => Directory.CreateDirectory(_dir);
    public void Dispose() { try { Directory.Delete(_dir, true); } catch { } }

    private static string Fmt(IXLCell c) => c.Style.NumberFormat.Format is { Length: > 0 } f ? f : "#" + c.Style.NumberFormat.NumberFormatId;
    private static string Col(XLColor c) => c.ColorType == XLColorType.Color ? c.Color.ToArgb().ToString("X8") : c.ToString();

    /// <summary>Chữ ký 1 ô; <paramref name="trong"/> = cạnh nằm BÊN TRONG vùng gộp (Excel không vẽ, ClosedXML ghi tùy lúc) → bỏ qua.</summary>
    private static string Sig(IXLCell c, (bool L, bool R, bool T, bool B) trong = default)
    {
        var s = c.Style; var b = s.Border;
        string Side(bool bo, XLBorderStyleValues v) => bo ? "-" : v.ToString();
        var val = c.HasFormula ? "=" + c.FormulaA1 : c.DataType + ":" + c.Value.ToString();
        return string.Join("|", val, s.Font.FontName, s.Font.FontSize, s.Font.Bold, Col(s.Font.FontColor), s.Fill.PatternType,
            s.Fill.PatternType == XLFillPatternValues.None ? "" : Col(s.Fill.BackgroundColor), s.Alignment.Horizontal, s.Alignment.Vertical, s.Alignment.WrapText,
            Side(trong.L, b.LeftBorder), Side(trong.R, b.RightBorder), Side(trong.T, b.TopBorder), Side(trong.B, b.BottomBorder),
            trong != default || b.LeftBorder == XLBorderStyleValues.None ? "" : Col(b.TopBorderColor), Fmt(c));
    }

    /// <summary>Ghi bằng cả 2 đường rồi so từng ô / thuộc tính sheet.</summary>
    private void SoSanh(XlsxOut x, string ten)
    {
        var cu = Path.Combine(_dir, ten + "-cu.xlsx"); var moi = Path.Combine(_dir, ten + "-moi.xlsx");
        x.SaveClosedXml(cu); x.Save(moi);
        // file mới đúng chuẩn Office Open XML (bộ kiểm của Microsoft — Excel mở không báo «sửa file»)
        using (var doc = DocumentFormat.OpenXml.Packaging.SpreadsheetDocument.Open(moi, false))
        {
            var errs = new DocumentFormat.OpenXml.Validation.OpenXmlValidator(DocumentFormat.OpenXml.FileFormatVersions.Office2016).Validate(doc).Take(5).ToList();
            Assert.True(errs.Count == 0, ten + ": " + string.Join("\n", errs.Select(e => $"{e.Part?.Uri} {e.Path?.XPath}: {e.Description}")));
        }
        using var a = new XLWorkbook(cu); using var b = new XLWorkbook(moi);
        Assert.Equal(a.Worksheets.Select(w => w.Name), b.Worksheets.Select(w => w.Name));
        foreach (var wa in a.Worksheets)
        {
            var wb = b.Worksheet(wa.Name);
            var cells = wa.CellsUsed(XLCellsUsedOptions.All).Select(c => (c.Address.RowNumber, c.Address.ColumnNumber))
                .Union(wb.CellsUsed(XLCellsUsedOptions.All).Select(c => (c.Address.RowNumber, c.Address.ColumnNumber))).ToList();
            Assert.NotEmpty(cells);
            foreach (var (r, c) in cells)
            {
                var g = wa.MergedRanges.FirstOrDefault(m => m.Contains(wa.Cell(r, c)))?.RangeAddress;
                var trong = g is null ? default : (c > g.FirstAddress.ColumnNumber, c < g.LastAddress.ColumnNumber, r > g.FirstAddress.RowNumber, r < g.LastAddress.RowNumber);
                string sa = Sig(wa.Cell(r, c), trong), sb = Sig(wb.Cell(r, c), trong);
                Assert.True(sa == sb, $"{ten} › {wa.Name} ô {wa.Cell(r, c).Address}: cũ {sa}\n≠ mới {sb}");
            }
            Assert.Equal(wa.MergedRanges.Select(m => m.RangeAddress.ToString()).OrderBy(s => s), wb.MergedRanges.Select(m => m.RangeAddress.ToString()).OrderBy(s => s));
            Assert.Equal(wa.AutoFilter.IsEnabled, wb.AutoFilter.IsEnabled);
            if (wa.AutoFilter.IsEnabled) Assert.Equal(wa.AutoFilter.Range.RangeAddress.ToString(), wb.AutoFilter.Range.RangeAddress.ToString());
            Assert.Equal(wa.SheetView.SplitRow, wb.SheetView.SplitRow);
            Assert.Equal(wa.PageSetup.PagesWide, wb.PageSetup.PagesWide);
            var last = Math.Max(wa.LastColumnUsed(XLCellsUsedOptions.All)?.ColumnNumber() ?? 0, wb.LastColumnUsed(XLCellsUsedOptions.All)?.ColumnNumber() ?? 0);
            for (var c = 1; c <= last; c++) Assert.True(Math.Abs(wa.Column(c).Width - wb.Column(c).Width) < 0.01, $"{ten} › {wa.Name} cột {c}: {wa.Column(c).Width} ≠ {wb.Column(c).Width}");
        }
    }

    private static AnAnData AnAn(int n)
    {
        var rnd = new Random(42); var h = AnAnData.RequiredColumns;
        string[] tt = { "Thành phẩm", "Tạm", "T" }, kh = { "", "", "TÂN PHONG PHÚ", "ECUADOR", "ẤN ĐỘ", "KHÁCH A" }, ma3 = { "RHL", "RHO", "RBR", "TPC", "XYZ" };
        var rows = new List<string[]>();
        for (var i = 0; i < n; i++)
        {
            var q = rnd.Next(1, 300); var w = Math.Round(rnd.NextDouble() * 20 + 1, 2);
            rows.Add(new[] { (100 + i).ToString(), "A" + ma3[rnd.Next(ma3.Length)] + rnd.Next(1000, 9999), "Tôm & cá <" + rnd.Next(9) + ">", "DT" + rnd.Next(1, 8), "HD-" + rnd.Next(1, 50), "Thùng",
                q.ToString(), "", i % 9 == 0 ? "abc" : rnd.Next(0, 50).ToString(), i % 11 == 0 ? "" : q.ToString(), (q * w).ToString("0.##", System.Globalization.CultureInfo.InvariantCulture),
                w.ToString(System.Globalization.CultureInfo.InvariantCulture), "NL", "Block", tt[rnd.Next(3)], "", "EU", kh[rnd.Next(kh.Length)],
                rnd.Next(8) == 0 ? "Tôm giám sát 20%" : "Mạ băng 10%", $"{rnd.Next(10, 40)}/{rnd.Next(41, 90)}", "10x2kg" });
        }
        var d = new AnAnData { Headers = h.ToList(), Rows = rows, DataDate = "16/12/2026" }; d.ManualValues[AnAnData.LabelKey(AnAnData.KhoGuiLabel)] = 1234.5; d.Invalidate();
        return d;
    }

    [Fact]
    public void Ton_kho_an_an_moi_file_y_nhu_cu()
    {
        var d = AnAn(400);
        SoSanh(AnAnExport.BaoCaoAll(d, "16/12/2026")!, "tongton");
        SoSanh(AnAnExport.BaoCaoAll(d, "16/12/2026", AnAnExport.HlsoExportIdsAll.ToHashSet(), new HashSet<string> { "hlso", "tomgs" }, true)!, "hlso-tuchon");
        SoSanh(AnAnExport.DuLieu(d, Enumerable.Range(0, d.Rows.Count).ToList()), "dulieu");
        SoSanh(AnAnExport.Module(d, "tpc", d.BaseRows("tpc")), "module");
        SoSanh(AnAnExport.HlsoSummary(d, "16/12/2026"), "hlso");
        SoSanh(AnAnExport.GopDacTinh(d), "gopdt");
    }

    [Fact]
    public void Ton_kho_gui_moi_file_y_nhu_cu()
    {
        var rnd = new Random(7); var g = new GuiData();
        string[] tens = { "TOM HLSO EU 16/20", "TOM GIAM SAT", "TOM NGUYEN LIEU", "TOM AN DO", "TOM ECUADOR" };
        for (var i = 0; i < 300; i++)
            g.Rows.Add(new GuiRow { MaHang = "M" + rnd.Next(1, 99), TenHang = tens[rnd.Next(tens.Length)] + " " + rnd.Next(1, 9), SoLo = "L" + rnd.Next(1, 999), Size = $"{rnd.Next(10, 40)}/{rnd.Next(41, 90)}",
                QuyCach = "10x2kg", NgayNhapKho = "01/12/2026", PhieuNhap = "PN" + i, SoKien = rnd.Next(1, 200), TrongLuong = rnd.Next(1, 5000) + 0.25 });
        SoSanh(GuiExport.Rows(g, g.Rows, "Du lieu"), "gui-rows");
        SoSanh(GuiExport.TuChon(g, "16/12/2026", true, GuiData.Groups.Select(x => x.Id).ToList())!, "gui-tuchon");
        SoSanh(GuiExport.BangTongHop(g.ComputePivot(), "16/12/2026"), "gui-bth");
        SoSanh(GuiExport.DacTinhList(g), "gui-dt");
        SoSanh(GuiExport.DacTinhGroups(g), "gui-gop");
    }

    [Fact]
    public void Truong_hop_dac_biet_y_nhu_cu()
    {
        var sh = new XlsxOut.Sheet { Name = "Kho/Lạnh:[1]", FitToPage = true, FreezeRows = 2 };
        sh.Aoa.Add(new object?[] { "Tiêu đề & <ghi chú>", "" });
        sh.Aoa.Add(new object?[] { "Tên hàng", "Số kiện", "Trọng lượng", "Ngày" });
        sh.Aoa.Add(new object?[] { "Dòng\u0001lạ\nxuống dòng", 12.5, 3.25, new DateTime(2026, 12, 16) });
        sh.Aoa.Add(new object?[] { "  có dấu cách  ", 7, "chữ", null });
        sh.Aoa.Add(new object?[] { "Tổng", 19.5, 3.25, "" });
        sh.Formulas[(4, 1)] = "SUM(B3:B4)";
        sh.Set(0, 0, new St(true, "FFFFFFFF", "FF1F4E78", "center", true, Size: 16));
        sh.Set(4, 1, new St(true, null, "DDEBF7", "right", TopMedium: true, NumFmt: "#,##0.00"));
        sh.Set(3, 2, new St(NumFmt: "#,##0.00"));
        sh.Set(6, 5, new St(Border: false, Font: null));
        sh.Merges.Add((0, 0, 0, 3));
        sh.AutoFilter = (1, 0, 3);
        var sh2 = new XlsxOut.Sheet { Name = "", FreezeRows = 0, Widths = new[] { 5.0, 60 } };
        sh2.Aoa.Add(new object?[] { "Số gói", "Net" });
        sh2.Aoa.Add(new object?[] { 1.5, 2.5 });
        SoSanh(new XlsxOut { Sheets = { sh, sh2 } }, "dacbiet");
    }

    [Fact]
    public void Huy_giua_chung_khong_dong_vao_file_cu()
    {
        var p = Path.Combine(_dir, "cu.xlsx"); File.WriteAllText(p, "noi dung cu");
        var x = AnAnExport.BaoCaoAll(AnAn(200), "16/12/2026")!;
        using var cts = new CancellationTokenSource(); cts.Cancel();
        Assert.ThrowsAny<OperationCanceledException>(() => x.Save(p, cts.Token));
        Assert.Equal("noi dung cu", File.ReadAllText(p));
    }

    [Fact]
    public void Tong_ton_lon_ghi_nhanh_hon_ClosedXML()
    {
        var x = AnAnExport.BaoCaoAll(AnAn(20000), "16/12/2026")!;
        var p1 = Path.Combine(_dir, "a.xlsx"); var p2 = Path.Combine(_dir, "b.xlsx");
        var sw = System.Diagnostics.Stopwatch.StartNew(); x.SaveClosedXml(p1); var cu = sw.Elapsed.TotalSeconds;
        double moi = double.MaxValue;
        for (var lan = 0; lan < 2; lan++) { sw.Restart(); x.Save(p2); moi = Math.Min(moi, sw.Elapsed.TotalSeconds); }
        Console.WriteLine($"GHI 20000 dòng: ClosedXML {cu:0.00} s, ghi thẳng {moi:0.00} s");
        // đo trên CI: ClosedXML ≈ 5–6 s, ghi thẳng ≈ 0,3 s; ngưỡng rộng cho máy CI chậm đột biến
        Assert.True(moi < 3 && moi * 3 < cu, $"ghi thẳng {moi:0.00} s, ClosedXML {cu:0.00} s");
        using var wb = new XLWorkbook(p2);
        Assert.Equal(x.Sheets.Count, wb.Worksheets.Count);
    }
}
