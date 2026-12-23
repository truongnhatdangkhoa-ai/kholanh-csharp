using ClosedXML.Excel;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.GiaCong;

/// <summary>
/// 1.475: file «BÁO CÁO TỒN KHO TÔM GIA CÔNG NHẬP KHẨU» theo đúng mẫu người dùng gửi 23/12/2026 (Times New Roman 16, tiêu đề nền #DCE6F1, viền mảnh):
/// sheet «Tổng» — mỗi dòng 1 (Ngày nhập · Hợp đồng · Size · Trọng lượng) với Tổng nhập / Tổng xuất / Tồn (kiện) / Tồn (NET) + dòng TỔNG;
/// sheet «Chi tiết» — từng dòng vị trí (gồm cả dòng đã xuất hết, để Tổng nhập − Tổng xuất = Tồn) + dòng TỔNG;
/// sheet «Xuất» (người dùng duyệt mẫu 23/12/2026) — các dòng đã xuất: Ngày xuất · LSX · … + dòng TỔNG, khớp «Tổng xuất» của sheet Tổng. Ô tính được giữ công thức như mẫu.
/// </summary>
public static class GcBaoCaoXlsx
{
    /// <summary>1 dòng sheet «Tổng».</summary>
    public sealed record Nhom(DateTime? Ngay, string NgayText, string Hd, string Size, double Tl, double Nhap, double Xuat)
    {
        public double Ton => Math.Round(Nhap - Xuat, 4);
    }

    /// <summary>1.478: cột hợp đồng trong file báo cáo tên «INV», giống trên trang Gia công (<see cref="KhoLanh.Core.Entry.EntryService.GcInv"/>).</summary>
    public const string CotHd = KhoLanh.Core.Entry.EntryService.GcInv;

    private static string K(string s) => s.Trim().ToUpperInvariant();
    private static DateTime? Day(string s) => GcNxt.ParseDay(s, out var d) ? d.Date : null;

    /// <summary>Thứ tự như mẫu: Ngày nhập (chưa có ngày để cuối) › Hợp đồng › Vị trí; phần đã xuất và phần còn lại của 1 dòng tách nằm liền nhau.</summary>
    public static List<GcRow> Sap(IEnumerable<GcRow> rows) =>
        rows.OrderBy(r => Day(r.NgayNhap) ?? DateTime.MaxValue).ThenBy(r => K(r.Hd), StringComparer.Ordinal).ThenBy(r => K(r.Vt), StringComparer.Ordinal)
            .ThenBy(r => r.PageName, StringComparer.Ordinal).ThenBy(r => r.Row).ToList();

    private static double SlXuat(GcRow r) => Math.Round(r.Sl - r.ConLai, 4);
    /// <summary>Dòng đã xuất, xếp Ngày xuất › LSX › Vị trí.</summary>
    public static List<GcRow> SapXuat(IEnumerable<GcRow> rows) =>
        rows.Where(r => SlXuat(r) > 1e-9).OrderBy(r => Day(r.NgayXuat) ?? DateTime.MaxValue).ThenBy(r => K(r.LsxDm), StringComparer.Ordinal).ThenBy(r => K(r.Vt), StringComparer.Ordinal)
            .ThenBy(r => r.PageName, StringComparer.Ordinal).ThenBy(r => r.Row).ToList();

    public static List<Nhom> Tong(IEnumerable<GcRow> rows) =>
        Sap(rows).GroupBy(r => (Ngay: Day(r.NgayNhap)?.ToString("yyyyMMdd") ?? K(r.NgayNhap), Hd: K(r.Hd), Size: K(r.Size), r.Tl))
            .Select(g => new Nhom(Day(g.First().NgayNhap), g.First().NgayNhap, g.First().Hd.Trim(), g.First().Size.Trim(), g.Key.Tl,
                Math.Round(g.Sum(r => r.Sl), 4), Math.Round(g.Sum(r => r.Sl - r.ConLai), 4))).ToList();

    public static void Save(string path, IReadOnlyList<GcRow> rows, string loai, DateTime day) => GhiDe.Write(path, Build(rows, loai, day));

    public static byte[] Build(IReadOnlyList<GcRow> rows, string loai, DateTime day)
    {
        using var wb = new XLWorkbook();
        var sum = wb.AddWorksheet("Tổng"); var det = wb.AddWorksheet("Chi tiết"); var xu = wb.AddWorksheet("Xuất");
        TongSheet(sum, Tong(rows), loai, day); ChiTietSheet(det, Sap(rows)); XuatSheet(xu, SapXuat(rows));
        using var ms = new MemoryStream();
        wb.SaveAs(ms, new SaveOptions { EvaluateFormulasBeforeSaving = true });   // có sẵn kết quả công thức: xem trước trên điện thoại / Zalo không bị trống
        return ms.ToArray();
    }

    private const string Dmy = "dd/MM/yyyy", Net = "#,##0.00";
    /// <summary>Số kiện: số nguyên như mẫu, lẻ mới hiện phần thập phân.</summary>
    private static string Kien(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? "#,##0" : Net;
    private static void Num(IXLCell c, double v, string fmt) { c.Value = v; c.Style.NumberFormat.Format = fmt; }
    private static void Fx(IXLCell c, string f, string fmt) { c.FormulaA1 = f; c.Style.NumberFormat.Format = fmt; }
    private static void Ngay(IXLCell c, DateTime? d, string text)
    {
        if (d is { } x) { c.Value = x; c.Style.NumberFormat.Format = Dmy; } else c.Value = text;
        c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
    }
    private static void Khung(IXLWorksheet ws, int head, int last, int cols, string[] heads, double[] widths)
    {
        for (var i = 0; i < heads.Length; i++) ws.Cell(head, i + 1).Value = heads[i];
        var all = ws.Range(1, 1, last, cols).Style; all.Font.FontName = "Times New Roman"; all.Font.FontSize = 16;
        var tb = ws.Range(head, 1, last, cols).Style; tb.Border.OutsideBorder = XLBorderStyleValues.Thin; tb.Border.InsideBorder = XLBorderStyleValues.Thin;
        var hr = ws.Range(head, 1, head, cols).Style; hr.Font.Bold = true; hr.Fill.BackgroundColor = XLColor.FromHtml("#DCE6F1");
        ws.Range(last, 1, last, cols).Style.Font.Bold = true;
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(head);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.FitToPages(1, 0); ws.PageSetup.SetRowsToRepeatAtTop(head, head);
    }

    private static void TongSheet(IXLWorksheet ws, List<Nhom> ds, string loai, DateTime day)
    {
        const int H = 4; int a = H + 1, b = H + ds.Count, t = b + 1;
        Khung(ws, H, t, 8, new[] { "Ngày nhập", CotHd, "Size", "Trọng lượng", "Tổng nhập", "Tổng xuất", "Tồn (kiện)", "Tồn (NET)" }, new[] { 15.7, 27.7, 13.3, 17.3, 15, 14.3, 18.7, 18.9 });
        ws.Cell(1, 1).Value = loai == GiaCongCore.Tp ? "BÁO CÁO TỒN KHO THÀNH PHẨM GIA CÔNG" : "BÁO CÁO TỒN KHO TÔM GIA CÔNG NHẬP KHẨU";
        ws.Cell(2, 1).Value = "Cập nhật ngày : " + day.ToString(Dmy, System.Globalization.CultureInfo.InvariantCulture);
        ws.Range(1, 1, 2, 1).Style.Font.Bold = true;
        for (var i = 0; i < ds.Count; i++)
        {
            var r = a + i; var x = ds[i];
            Ngay(ws.Cell(r, 1), x.Ngay, x.NgayText); ws.Cell(r, 2).Value = x.Hd; ws.Cell(r, 3).Value = x.Size; ws.Cell(r, 4).Value = x.Tl;
            Num(ws.Cell(r, 5), x.Nhap, Kien(x.Nhap)); Num(ws.Cell(r, 6), x.Xuat, Kien(x.Xuat));
            Fx(ws.Cell(r, 7), $"E{r}-F{r}", Kien(x.Ton)); Fx(ws.Cell(r, 8), $"G{r}*D{r}", Net);
        }
        ws.Cell(t, 1).Value = "TỔNG"; ws.Range(t, 1, t, 4).Merge(); ws.Cell(t, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        double n = ds.Sum(x => x.Nhap), xu = ds.Sum(x => x.Xuat);
        foreach (var (c, f) in new[] { (5, Kien(n)), (6, Kien(xu)), (7, Kien(n - xu)), (8, Net) }) { var l = ws.Column(c).ColumnLetter(); Fx(ws.Cell(t, c), $"SUM({l}{a}:{l}{b})", f); }
        ws.Rows(H, t).Height = 34.5; ws.Range(H, 1, t, 8).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
    }

    private static void ChiTietSheet(IXLWorksheet ws, List<GcRow> ds)
    {
        const int H = 2; int a = H + 1, b = H + ds.Count, t = b + 1;
        Khung(ws, H, t, 12, new[] { "Ngày nhập", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Đã xuất (kiện)", "Còn lại (kiện)", "Net còn lại (kg)", CotHd, "Đặc tính", "Ngày xuất" },
            new[] { 15.7, 18.3, 40.7, 8.4, 18.1, 13, 20.6, 19.7, 22.4, 23.4, 12.4, 14.6 });
        for (var i = 0; i < ds.Count; i++)
        {
            var r = a + i; var x = ds[i]; var xuat = SlXuat(x);
            Ngay(ws.Cell(r, 1), Day(x.NgayNhap), x.NgayNhap); ws.Cell(r, 2).Value = x.Vt; ws.Cell(r, 3).Value = x.Ma; ws.Cell(r, 4).Value = x.Size; ws.Cell(r, 5).Value = x.Tl;
            Num(ws.Cell(r, 6), x.Sl, Kien(x.Sl)); if (Math.Abs(xuat) > 1e-9) Num(ws.Cell(r, 7), xuat, Kien(xuat));
            Fx(ws.Cell(r, 8), $"F{r}-G{r}", Kien(x.ConLai)); Fx(ws.Cell(r, 9), $"H{r}*E{r}", Net);
            ws.Cell(r, 10).Value = x.Hd; ws.Cell(r, 11).Value = x.Dt; if (Math.Abs(xuat) > 1e-9) Ngay(ws.Cell(r, 12), Day(x.NgayXuat), x.NgayXuat);
        }
        ws.Cell(t, 2).Value = "TỔNG";
        double n = ds.Sum(x => x.Sl), c0 = ds.Sum(x => x.ConLai);
        foreach (var (c, f) in new[] { (6, Kien(n)), (7, Kien(n - c0)), (8, Kien(c0)), (9, Net) }) { var l = ws.Column(c).ColumnLetter(); Fx(ws.Cell(t, c), $"SUM({l}{a}:{l}{b})", f); }
    }

    private static void XuatSheet(IXLWorksheet ws, List<GcRow> ds)
    {
        const int H = 2; int a = H + 1, b = H + ds.Count, t = b + 1;
        Khung(ws, H, t, 12, new[] { "Ngày xuất", "LSX", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "SL xuất (kiện)", "Net xuất (kg)", CotHd, "Đặc tính", "Ngày nhập", "Ghi chú" },
            new[] { 15.7, 20, 18.3, 40.7, 8.4, 18.1, 20.6, 19.7, 23.4, 12.4, 15.7, 24 });
        for (var i = 0; i < ds.Count; i++)
        {
            var r = a + i; var x = ds[i]; var xuat = SlXuat(x);
            Ngay(ws.Cell(r, 1), Day(x.NgayXuat), x.NgayXuat); ws.Cell(r, 2).Value = x.LsxDm; ws.Cell(r, 3).Value = x.Vt; ws.Cell(r, 4).Value = x.Ma; ws.Cell(r, 5).Value = x.Size; ws.Cell(r, 6).Value = x.Tl;
            Num(ws.Cell(r, 7), xuat, Kien(xuat)); Fx(ws.Cell(r, 8), $"G{r}*F{r}", Net);
            ws.Cell(r, 9).Value = x.Hd; ws.Cell(r, 10).Value = x.Dt; Ngay(ws.Cell(r, 11), Day(x.NgayNhap), x.NgayNhap); ws.Cell(r, 12).Value = x.Ghi;
        }
        ws.Cell(t, 2).Value = "TỔNG"; var n = ds.Sum(SlXuat);
        if (ds.Count == 0) { Num(ws.Cell(t, 7), 0, "#,##0"); Num(ws.Cell(t, 8), 0, Net); return; }   // chưa xuất gì: SUM rỗng sẽ tự cộng chính nó
        Fx(ws.Cell(t, 7), $"SUM(G{a}:G{b})", Kien(n)); Fx(ws.Cell(t, 8), $"SUM(H{a}:H{b})", Net);
    }
}
