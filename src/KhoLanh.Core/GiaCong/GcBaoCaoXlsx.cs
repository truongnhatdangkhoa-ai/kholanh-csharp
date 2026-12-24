using ClosedXML.Excel;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.GiaCong;

/// <summary>
/// 1.475: file «BÁO CÁO TỒN KHO TÔM GIA CÔNG NHẬP KHẨU» theo đúng mẫu người dùng gửi 23/12/2026 (Times New Roman 16, tiêu đề nền #DCE6F1, viền mảnh):
/// sheet «Tổng» — mỗi dòng 1 (Ngày nhập · Hợp đồng · Size · Trọng lượng) với Tổng nhập / Tổng xuất / Tồn (kiện) / Tồn (NET) + dòng TỔNG;
/// sheet «Chi tiết» — từng dòng vị trí (gồm cả dòng đã xuất hết, để Tổng nhập − Tổng xuất = Tồn) + dòng TỔNG;
/// sheet «Xuất» (người dùng duyệt mẫu 23/12/2026) — các dòng đã xuất: Ngày xuất · LSX · … + dòng TỔNG, khớp «Tổng xuất» của sheet Tổng. Ô tính được giữ công thức như mẫu.
/// 1.481 (mẫu 4 sheet 23/12/2026): sheet «Tổng» thêm bảng «Tồn Thành Phẩm» riêng (theo LSX, không cộng chung) + sheet «Thành phẩm» từng dòng; 3 sheet kia chỉ nguyên liệu.
/// 1.486 (người dùng 24/12/2026): bảng nguyên liệu ở sheet «Tổng» có cột đầu «Loại nhập» (khác loại thì tách dòng); bảng thành phẩm không có cột này.
/// </summary>
public static class GcBaoCaoXlsx
{
    /// <summary>1 dòng sheet «Tổng» (<paramref name="Hd"/> = INV ở bảng nguyên liệu, LSX ở bảng thành phẩm).</summary>
    public sealed record Nhom(DateTime? Ngay, string NgayText, string Hd, string Size, double Tl, double Nhap, double Xuat, string LoaiNhap = "")
    {
        public double Ton => Math.Round(Nhap - Xuat, 4);
    }

    /// <summary>1.478: cột hợp đồng trong file báo cáo tên «INV», giống trên trang Gia công (<see cref="KhoLanh.Core.Entry.EntryService.GcInv"/>).</summary>
    public const string CotHd = KhoLanh.Core.Entry.EntryService.GcInv;

    private static string K(string s) => s.Trim().ToUpperInvariant();
    private static DateTime? Day(string s) => GcNxt.ParseDay(s, out var d) ? d.Date : null;

    /// <summary>Thứ tự như mẫu: Ngày nhập (chưa có ngày để cuối) › Hợp đồng › Vị trí; phần đã xuất và phần còn lại của 1 dòng tách nằm liền nhau.</summary>
    public static List<GcRow> Sap(IEnumerable<GcRow> rows) =>
        rows.OrderBy(r => Day(r.NgayNhap) ?? DateTime.MaxValue).ThenBy(r => K(Khoa(r)), StringComparer.Ordinal).ThenBy(r => K(r.Vt), StringComparer.Ordinal)
            .ThenBy(r => r.PageName, StringComparer.Ordinal).ThenBy(r => r.Row).ToList();

    /// <summary>Nguyên liệu theo dõi theo INV, thành phẩm theo LSX (chưa ghi LSX thì INV, như định mức).</summary>
    private static string Khoa(GcRow r) => r.Loai == GiaCongCore.Tp ? GcNxt.LsxGoc(r.LsxDm) : r.Hd;
    private static double SlXuat(GcRow r) => Math.Round(r.Sl - r.ConLai, 4);
    /// <summary>Dòng đã xuất, xếp Ngày xuất › LSX › Vị trí.</summary>
    public static List<GcRow> SapXuat(IEnumerable<GcRow> rows) =>
        rows.Where(r => SlXuat(r) > 1e-9).OrderBy(r => Day(r.NgayXuat) ?? DateTime.MaxValue).ThenBy(r => K(r.LsxDm), StringComparer.Ordinal).ThenBy(r => K(r.Vt), StringComparer.Ordinal)
            .ThenBy(r => r.PageName, StringComparer.Ordinal).ThenBy(r => r.Row).ToList();

    public static List<Nhom> Tong(IEnumerable<GcRow> rows) =>
        Sap(rows).GroupBy(r => (Ngay: Day(r.NgayNhap)?.ToString("yyyyMMdd") ?? K(r.NgayNhap), Hd: K(Khoa(r)), Size: K(r.Size), r.Tl, Loai: K(r.LoaiNhap)))
            .Select(g => new Nhom(Day(g.First().NgayNhap), g.First().NgayNhap, Khoa(g.First()).Trim(), g.First().Size.Trim(), g.Key.Tl,
                Math.Round(g.Sum(r => r.Sl), 4), Math.Round(g.Sum(r => r.Sl - r.ConLai), 4), g.First().LoaiNhap.Trim())).ToList();

    /// <summary>Bảng «Tồn Thành Phẩm»: 1 dòng / LSX gốc · Size · Trọng lượng (người dùng 23/12/2026: không tách ngày nhập, không ghi date).</summary>
    public static List<Nhom> TongTp(IEnumerable<GcRow> rows) =>
        rows.GroupBy(r => (Lsx: K(Khoa(r)), Size: K(r.Size), r.Tl))
            .Select(g => new Nhom(null, "", Khoa(g.First()).Trim(), g.First().Size.Trim(), g.Key.Tl, Math.Round(g.Sum(r => r.Sl), 4), Math.Round(g.Sum(r => r.Sl - r.ConLai), 4)))
            .OrderBy(x => K(x.Hd), StringComparer.Ordinal).ThenBy(x => K(x.Size), StringComparer.Ordinal).ThenBy(x => x.Tl).ToList();

    public static void Save(string path, IReadOnlyList<GcRow> rows, DateTime day) => GhiDe.Write(path, Build(rows, day));

    public static byte[] Build(IReadOnlyList<GcRow> rows, DateTime day)
    {
        using var wb = new XLWorkbook();
        var sum = wb.AddWorksheet("Tổng"); var det = wb.AddWorksheet("Chi tiết"); var xu = wb.AddWorksheet("Xuất");
        var nl = rows.Where(r => r.Loai != GiaCongCore.Tp).ToList(); var tp = rows.Where(r => r.Loai == GiaCongCore.Tp).ToList();
        TongSheet(sum, Tong(nl), TongTp(tp), day); ChiTietSheet(det, Sap(nl)); XuatSheet(xu, SapXuat(nl));
        if (tp.Count > 0) ThanhPhamSheet(wb.AddWorksheet("Thành phẩm"), Sap(tp));   // 1.484: chưa có thành phẩm thì không tạo bảng / sheet
        using var ms = new MemoryStream();
        wb.SaveAs(ms, new SaveOptions { EvaluateFormulasBeforeSaving = true });   // có sẵn kết quả công thức: xem trước trên điện thoại / Zalo không bị trống
        return ms.ToArray();
    }

    private const string Dmy = "dd/MM/yyyy", Net = "#,##0.00";
    /// <summary>Số kiện: số nguyên như mẫu, lẻ mới hiện phần thập phân.</summary>
    private static string Kien(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? "#,##0" : Net;
    private static void Num(IXLCell c, double v, string fmt) { c.Value = v; c.Style.NumberFormat.Format = fmt; }
    private static void Fx(IXLCell c, string f, string fmt) { c.FormulaA1 = f; c.Style.NumberFormat.Format = fmt; }
    /// <summary>Dòng TỔNG. Bảng không có dòng nào thì ghi 0 (SUM vùng rỗng sẽ tự cộng chính nó).</summary>
    private static void Cong(IXLWorksheet ws, int t, int a, int b, params (int C, string F)[] cols)
    {
        foreach (var (c, f) in cols) { var l = ws.Column(c).ColumnLetter(); if (b < a) Num(ws.Cell(t, c), 0, f); else Fx(ws.Cell(t, c), $"SUM({l}{a}:{l}{b})", f); }
    }
    private static void Ngay(IXLCell c, DateTime? d, string text)
    {
        if (d is { } x) { c.Value = x; c.Style.NumberFormat.Format = Dmy; } else c.Value = text;
        c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Left;
    }
    private static void Khung(IXLWorksheet ws, int head, int last, int cols, string[] heads, double[] widths)
    {
        var all = ws.Range(1, 1, last, cols).Style; all.Font.FontName = "Times New Roman"; all.Font.FontSize = 16;
        KeBang(ws, head, last, cols, heads);
        for (var i = 0; i < widths.Length; i++) ws.Column(i + 1).Width = widths[i];
        ws.SheetView.FreezeRows(head);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.FitToPages(1, 0);
    }
    /// <summary>Kẻ 1 bảng: dòng tiêu đề <paramref name="head"/> … dòng TỔNG <paramref name="last"/>.</summary>
    private static void KeBang(IXLWorksheet ws, int head, int last, int cols, string[] heads)
    {
        for (var i = 0; i < heads.Length; i++) ws.Cell(head, i + 1).Value = heads[i];
        var tb = ws.Range(head, 1, last, cols).Style; tb.Border.OutsideBorder = XLBorderStyleValues.Thin; tb.Border.InsideBorder = XLBorderStyleValues.Thin;
        var hr = ws.Range(head, 1, head, cols).Style; hr.Font.Bold = true; hr.Fill.BackgroundColor = XLColor.FromHtml("#DCE6F1");
        ws.Range(last, 1, last, cols).Style.Font.Bold = true;
    }

    /// <summary>Tiêu đề bảng thành phẩm ở sheet «Tổng» (người dùng chọn chữ gọn 23/12/2026).</summary>
    public const string TieuDeTp = "Tồn Thành Phẩm";

    private static void TongSheet(IXLWorksheet ws, List<Nhom> nl, List<Nhom> tp, DateTime day)
    {
        // dòng 1–2 tiêu đề, bảng nguyên liệu từ dòng 4; cách 1 dòng tới tiêu đề + bảng thành phẩm (2 bảng nên không lặp dòng tiêu đề khi in nhiều trang)
        const int H = 4; int t = H + nl.Count + 1, hTp = t + 3, tTp = hTp + tp.Count + 1;
        string[] Heads(string c1, string c2, string c3) => new[] { c1, c2, c3, "Size", "Trọng lượng", "Tổng nhập", "Tổng xuất", "Tồn (kiện)", "Tồn (NET)" };
        Khung(ws, H, t, 9, Heads(KhoLanh.Core.Entry.EntryService.GcLoaiNhap, "Ngày nhập", CotHd), new[] { 27.7, 15.7, 27.7, 13.3, 17.3, 15, 14.3, 18.7, 18.9 });
        if (tp.Count > 0)
        {
            var duoi = ws.Range(t + 1, 1, tTp, 9).Style; duoi.Font.FontName = "Times New Roman"; duoi.Font.FontSize = 16;
            KeBang(ws, hTp, tTp, 9, Heads("LSX", "", ""));
            ws.Cell(hTp - 1, 1).Value = TieuDeTp; ws.Cell(hTp - 1, 1).Style.Font.Bold = true;
            BangTong(ws, hTp, tp, true);
        }
        ws.Cell(1, 1).Value = "BÁO CÁO TỒN KHO TÔM GIA CÔNG NHẬP KHẨU";
        ws.Cell(2, 1).Value = "Cập nhật ngày : " + day.ToString(Dmy, System.Globalization.CultureInfo.InvariantCulture);
        ws.Range(1, 1, 2, 1).Style.Font.Bold = true;
        BangTong(ws, H, nl, false);
    }
    /// <summary><paramref name="tp"/> = bảng thành phẩm: không có Loại nhập / Ngày nhập, LSX chiếm 3 cột đầu để các cột số thẳng hàng với bảng trên.</summary>
    private static void BangTong(IXLWorksheet ws, int head, List<Nhom> ds, bool tp)
    {
        int a = head + 1, b = head + ds.Count, t = b + 1;
        for (var i = 0; i < ds.Count; i++)
        {
            var r = a + i; var x = ds[i];
            if (tp) ws.Cell(r, 1).Value = x.Hd; else { ws.Cell(r, 1).Value = x.LoaiNhap; Ngay(ws.Cell(r, 2), x.Ngay, x.NgayText); ws.Cell(r, 3).Value = x.Hd; }
            ws.Cell(r, 4).Value = x.Size; ws.Cell(r, 5).Value = x.Tl;
            Num(ws.Cell(r, 6), x.Nhap, Kien(x.Nhap)); Num(ws.Cell(r, 7), x.Xuat, Kien(x.Xuat));
            Fx(ws.Cell(r, 8), $"F{r}-G{r}", Kien(x.Ton)); Fx(ws.Cell(r, 9), $"H{r}*E{r}", Net);
        }
        if (tp) for (var r = head; r < t; r++) ws.Range(r, 1, r, 3).Merge();
        ws.Cell(t, 1).Value = "TỔNG"; ws.Range(t, 1, t, 5).Merge(); ws.Cell(t, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        double n = ds.Sum(x => x.Nhap), xu = ds.Sum(x => x.Xuat);
        Cong(ws, t, a, b, (6, Kien(n)), (7, Kien(xu)), (8, Kien(n - xu)), (9, Net));
        ws.Rows(head, t).Height = 34.5; ws.Range(head, 1, t, 9).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
    }

    private static void ChiTietSheet(IXLWorksheet ws, List<GcRow> ds)
    {
        const int H = 2; int a = H + 1, b = H + ds.Count, t = b + 1;
        Khung(ws, H, t, 12, new[] { "Ngày nhập", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Đã xuất (kiện)", "Còn lại (kiện)", "Net còn lại (kg)", CotHd, "Đặc tính", "Ngày xuất" },
            new[] { 15.7, 18.3, 40.7, 8.4, 18.1, 13, 20.6, 19.7, 22.4, 23.4, 12.4, 14.6 });
        ws.PageSetup.SetRowsToRepeatAtTop(H, H);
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
        Cong(ws, t, a, b, (6, Kien(n)), (7, Kien(n - c0)), (8, Kien(c0)), (9, Net));
    }

    private static void XuatSheet(IXLWorksheet ws, List<GcRow> ds)
    {
        const int H = 2; int a = H + 1, b = H + ds.Count, t = b + 1;
        Khung(ws, H, t, 12, new[] { "Ngày xuất", "LSX", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "SL xuất (kiện)", "Net xuất (kg)", CotHd, "Đặc tính", "Ngày nhập", "Ghi chú" },
            new[] { 15.7, 20, 18.3, 40.7, 8.4, 18.1, 20.6, 19.7, 23.4, 12.4, 15.7, 24 });
        ws.PageSetup.SetRowsToRepeatAtTop(H, H);
        for (var i = 0; i < ds.Count; i++)
        {
            var r = a + i; var x = ds[i]; var xuat = SlXuat(x);
            Ngay(ws.Cell(r, 1), Day(x.NgayXuat), x.NgayXuat); ws.Cell(r, 2).Value = x.LsxDm; ws.Cell(r, 3).Value = x.Vt; ws.Cell(r, 4).Value = x.Ma; ws.Cell(r, 5).Value = x.Size; ws.Cell(r, 6).Value = x.Tl;
            Num(ws.Cell(r, 7), xuat, Kien(xuat)); Fx(ws.Cell(r, 8), $"G{r}*F{r}", Net);
            ws.Cell(r, 9).Value = x.Hd; ws.Cell(r, 10).Value = x.Dt; Ngay(ws.Cell(r, 11), Day(x.NgayNhap), x.NgayNhap); ws.Cell(r, 12).Value = x.Ghi;
        }
        ws.Cell(t, 2).Value = "TỔNG"; var n = ds.Sum(SlXuat);
        Cong(ws, t, a, b, (7, Kien(n)), (8, Net));
    }

    /// <summary>Sheet «Thành phẩm»: từng dòng thành phẩm (gồm cả dòng đã xuất hết), xếp Ngày nhập › LSX › Vị trí; tổng khớp bảng «Tồn Thành Phẩm» của sheet Tổng.</summary>
    private static void ThanhPhamSheet(IXLWorksheet ws, List<GcRow> ds)
    {
        const int H = 2; int a = H + 1, b = H + ds.Count, t = b + 1;
        Khung(ws, H, t, 15, new[] { "Ngày nhập", "LSX", "Date", "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng (kiện)", "Net nhập (kg)", "Đã xuất (kiện)", "Còn lại (kiện)", "Net còn lại (kg)", CotHd, "Đặc tính", "Ghi chú" },
            new[] { 15.7, 18, 12, 18.3, 40.7, 10, 18.1, 21, 19.7, 20.6, 19.7, 22.4, 23.4, 12.4, 24 });
        ws.PageSetup.SetRowsToRepeatAtTop(H, H);
        for (var i = 0; i < ds.Count; i++)
        {
            var r = a + i; var x = ds[i]; var xuat = SlXuat(x); var (lsx, date) = GcNxt.LsxTach(x.LsxDm);
            Ngay(ws.Cell(r, 1), Day(x.NgayNhap), x.NgayNhap); ws.Cell(r, 2).Value = lsx; ws.Cell(r, 3).Value = date; ws.Cell(r, 4).Value = x.Vt; ws.Cell(r, 5).Value = x.Ma; ws.Cell(r, 6).Value = x.Size; ws.Cell(r, 7).Value = x.Tl;
            Num(ws.Cell(r, 8), x.Sl, Kien(x.Sl)); Fx(ws.Cell(r, 9), $"H{r}*G{r}", Net); if (Math.Abs(xuat) > 1e-9) Num(ws.Cell(r, 10), xuat, Kien(xuat));
            Fx(ws.Cell(r, 11), $"H{r}-J{r}", Kien(x.ConLai)); Fx(ws.Cell(r, 12), $"K{r}*G{r}", Net);
            ws.Cell(r, 13).Value = x.Hd; ws.Cell(r, 14).Value = x.Dt; ws.Cell(r, 15).Value = x.Ghi;
        }
        ws.Cell(t, 2).Value = "TỔNG"; double n = ds.Sum(x => x.Sl), c0 = ds.Sum(x => x.ConLai);
        Cong(ws, t, a, b, (8, Kien(n)), (9, Net), (10, Kien(n - c0)), (11, Kien(c0)), (12, Net));
    }
}
