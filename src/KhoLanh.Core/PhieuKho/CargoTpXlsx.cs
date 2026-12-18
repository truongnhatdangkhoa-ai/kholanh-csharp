using ClosedXML.Excel;

namespace KhoLanh.Core.PhieuKho;

/// <summary>
/// 1.453: file Excel «Cargo xuất nội địa thành phẩm» (dựng mới, không mẫu): sheet «Cargo» liệt kê theo từng DATE (mỗi date 1 dòng cộng, cuối có tổng từng loại + TOTAL),
/// sheet «Phiếu xuất kho» đầu phiếu nội địa + phần I Thành phẩm (gồm TP tạm), phần II Bán thành phẩm theo thị trường.
/// </summary>
public static class CargoTpXlsx
{
    private const string Font = "Times New Roman";
    private static readonly XLColor Head = XLColor.FromHtml("#DDEBF7"), DateBg = XLColor.FromHtml("#FFF2CC"), SubBg = XLColor.FromHtml("#F2F2F2"), TotBg = XLColor.FromHtml("#E2EFDA");

    public static string Dmy(string iso) => iso.Length == 10 ? $"{iso[8..10]}/{iso[5..7]}/{iso[..4]}" : "";

    public static byte[] Build(CargoRec c, CargoTp.Data d, CargoProfile prof)
    {
        using var wb = new XLWorkbook();
        CargoSheet(wb.AddWorksheet("Cargo"), c, d, prof);
        PhieuSheet(wb.AddWorksheet("Phiếu xuất kho"), c, d, prof);
        using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }

    private static void Base(IXLRange r) { r.Style.Font.FontName = Font; r.Style.Font.FontSize = 11; }
    private static void Grid(IXLRange r) { r.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; r.Style.Border.InsideBorder = XLBorderStyleValues.Thin; }
    private static void Num(IXLCell c, double v, bool kg) { c.Value = v; c.Style.NumberFormat.Format = kg ? "#,##0.00" : "#,##0"; c.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right; }

    private static void CargoSheet(IXLWorksheet ws, CargoRec c, CargoTp.Data d, CargoProfile prof)
    {
        string[] head = { "STT", "DATE", "Loại hàng", "Mặt hàng", "Size", "Packing / Quy cách", "Mã hàng", "Số kiện", "Kg" };
        const int N = 9;
        ws.Cell(1, 1).Value = "CARGO LIST — " + prof.Ten.Replace("Cargo ", "").ToUpperInvariant();
        ws.Range(1, 1, 1, N).Merge(); ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 15; ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        ws.Cell(2, 1).Value = $"Số : {c.SoPhieu}    ·    Ngày xuất : {Dmy(c.Ngay)}    ·    Cont/Xe : {c.ContXe}    ·    Seal : {c.Seal}";
        ws.Cell(3, 1).Value = $"Kho xuất : {c.Kho}    ·    Người nhận hàng : {c.NguoiNhan}";
        ws.Range(2, 1, 2, N).Merge(); ws.Range(3, 1, 3, N).Merge();
        const int H = 5;
        for (var i = 0; i < N; i++) ws.Cell(H, i + 1).Value = head[i];
        var hr = ws.Range(H, 1, H, N); hr.Style.Font.Bold = true; hr.Style.Fill.BackgroundColor = Head; hr.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; hr.Style.Alignment.WrapText = true;
        var r = H; var stt = 0;
        foreach (var g in d.Dates.GroupBy(x => x.Iso))
        {
            r++; ws.Cell(r, 1).Value = g.Key.Length > 0 ? "DATE " + Dmy(g.Key) : "CHƯA RÕ DATE";
            var dr = ws.Range(r, 1, r, N); dr.Merge(); dr.Style.Font.Bold = true; dr.Style.Fill.BackgroundColor = DateBg;
            foreach (var x in g)
            {
                r++; stt++;
                ws.Cell(r, 1).Value = stt; ws.Cell(r, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Cell(r, 2).Value = g.Key.Length > 0 ? Dmy(g.Key) : ""; ws.Cell(r, 2).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Cell(r, 3).Value = x.Loai; ws.Cell(r, 4).Value = x.Ten; ws.Cell(r, 5).Value = x.Size; ws.Cell(r, 6).Value = x.Pack; ws.Cell(r, 7).Value = x.Ma;
                Num(ws.Cell(r, 8), x.Kien, false); Num(ws.Cell(r, 9), x.Kg, true);
            }
            r++; ws.Cell(r, 2).Value = "Cộng " + (g.Key.Length > 0 ? Dmy(g.Key) : "chưa rõ date"); ws.Range(r, 2, r, 7).Merge();
            Num(ws.Cell(r, 8), g.Sum(x => x.Kien), false); Num(ws.Cell(r, 9), CargoCore.R6(g.Sum(x => x.Kg)), true);
            var sr = ws.Range(r, 1, r, N); sr.Style.Font.Bold = true; sr.Style.Fill.BackgroundColor = SubBg;
        }
        var loais = d.KienLoai.Keys.OrderBy(CargoTp.LoaiOrder).ToList();
        if (loais.Count > 1)
            foreach (var l in loais)
            {
                r++; ws.Cell(r, 2).Value = "Tổng " + l; ws.Range(r, 2, r, 7).Merge();
                Num(ws.Cell(r, 8), d.KienLoai[l], false); Num(ws.Cell(r, 9), d.KgLoai[l], true); ws.Range(r, 1, r, N).Style.Font.Bold = true;
            }
        r++; ws.Cell(r, 2).Value = "TOTAL"; ws.Range(r, 2, r, 7).Merge(); Num(ws.Cell(r, 8), d.Kien, false); Num(ws.Cell(r, 9), d.Kg, true);
        var tr = ws.Range(r, 1, r, N); tr.Style.Font.Bold = true; tr.Style.Fill.BackgroundColor = TotBg;
        Grid(ws.Range(H, 1, r, N)); Base(ws.Range(1, 1, r, N)); ws.Cell(1, 1).Style.Font.FontSize = 15;
        double[] w = { 6, 12, 13, 34, 11, 18, 30, 11, 13 }; for (var i = 0; i < N; i++) ws.Column(i + 1).Width = w[i];
        ws.SheetView.FreezeRows(H);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.FitToPages(1, 0); ws.PageSetup.SetRowsToRepeatAtTop(H, H);
    }

    private static void PhieuSheet(IXLWorksheet ws, CargoRec c, CargoTp.Data d, CargoProfile prof)
    {
        const int N = 8;
        var hasBtp = d.Phieu.Any(p => p.Phan == "II");
        ws.Cell(1, 1).Value = "PHIẾU XUẤT KHO"; ws.Range(1, 1, 1, N).Merge();
        ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 16; ws.Cell(1, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        var dt = c.Ngay.Length == 10 ? $"Ngày {c.Ngay[8..10]} tháng {c.Ngay[5..7]} năm {c.Ngay[..4]}" : "";
        ws.Cell(2, 1).Value = $"( {c.Kho} )" + (dt.Length > 0 ? "    " + dt : ""); ws.Range(2, 1, 2, N).Merge(); ws.Cell(2, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        string[] left = { "Kho xuất : " + c.Kho, "Người nhận hàng : " + c.NguoiNhan, "Lý do xuất : " + (prof.LyDo.Length > 0 ? prof.LyDo : "XUẤT NỘI ĐỊA") };
        string[] right = { "Số : " + c.SoPhieu, "Cont/Xe : " + c.ContXe, "Seal : " + c.Seal, "Kiểu xuất : " + prof.KieuXuat };
        for (var i = 0; i < 4; i++)
        {
            if (i < left.Length) { ws.Cell(4 + i, 1).Value = left[i]; ws.Range(4 + i, 1, 4 + i, 5).Merge(); }
            ws.Cell(4 + i, 6).Value = right[i]; ws.Range(4 + i, 6, 4 + i, N).Merge();
        }
        const int H = 9;
        string[] head = { "STT", "Tên hàng", "Size", "Quy cách", hasBtp ? "Date / Thị trường" : "Date", "ĐVT", "Số lượng", "Trọng lượng (kg)" };
        for (var i = 0; i < N; i++) ws.Cell(H, i + 1).Value = head[i];
        var hr = ws.Range(H, 1, H, N); hr.Style.Font.Bold = true; hr.Style.Fill.BackgroundColor = Head; hr.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; hr.Style.Alignment.WrapText = true;
        var r = H; var stt = 0;
        foreach (var part in d.Phieu.GroupBy(p => p.Phan))
        {
            if (hasBtp || d.Phieu.Select(p => p.Phan).Distinct().Count() > 1)
            {
                r++; ws.Cell(r, 1).Value = part.Key == "I" ? "I" : "II"; ws.Cell(r, 2).Value = part.Key == "I" ? "THÀNH PHẨM" : "BÁN THÀNH PHẨM";
                ws.Range(r, 2, r, N).Merge(); ws.Range(r, 1, r, N).Style.Font.Bold = true; ws.Range(r, 1, r, N).Style.Fill.BackgroundColor = DateBg;
            }
            foreach (var p in part)
            {
                r++; stt++;
                ws.Cell(r, 1).Value = stt; ws.Cell(r, 1).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
                ws.Cell(r, 2).Value = p.Ten; ws.Cell(r, 3).Value = p.Size; ws.Cell(r, 4).Value = p.Pack;
                ws.Cell(r, 5).Value = p.Market.Length > 0 ? p.Market + " · " + p.Dates : p.Dates; ws.Cell(r, 6).Value = "Kiện";
                Num(ws.Cell(r, 7), p.Kien, false); Num(ws.Cell(r, 8), p.Kg, true);
                ws.Cell(r, 2).Style.Alignment.WrapText = true; ws.Cell(r, 5).Style.Alignment.WrapText = true;
            }
            if (hasBtp)
            {
                r++; ws.Cell(r, 2).Value = "Cộng " + (part.Key == "I" ? "thành phẩm" : "bán thành phẩm"); ws.Range(r, 2, r, 6).Merge();
                Num(ws.Cell(r, 7), part.Sum(p => p.Kien), false); Num(ws.Cell(r, 8), CargoCore.R6(part.Sum(p => p.Kg)), true);
                ws.Range(r, 1, r, N).Style.Font.Bold = true; ws.Range(r, 1, r, N).Style.Fill.BackgroundColor = SubBg;
            }
        }
        r++; ws.Cell(r, 2).Value = "Tổng"; ws.Range(r, 2, r, 6).Merge(); Num(ws.Cell(r, 7), d.Kien, false); Num(ws.Cell(r, 8), d.Kg, true);
        ws.Range(r, 1, r, N).Style.Font.Bold = true; ws.Range(r, 1, r, N).Style.Fill.BackgroundColor = TotBg;
        Grid(ws.Range(H, 1, r, N));
        r += 1; ws.Cell(r, 1).Value = "Tổng số lượng (viết bằng chữ) : " + PhieuKhoCore.DocSo(d.Kien) + " kiện"; ws.Range(r, 1, r, N).Merge(); ws.Cell(r, 1).Style.Font.Italic = true;
        r += 2;
        string[] sign = { "Người lập phiếu", "Thủ kho", "Người nhận hàng", "Giám đốc" }; int[] at = { 1, 3, 5, 7 };
        for (var i = 0; i < 4; i++)
        {
            ws.Cell(r, at[i]).Value = sign[i]; ws.Range(r, at[i], r, at[i] + 1).Merge();
            ws.Cell(r, at[i]).Style.Font.Bold = true; ws.Cell(r, at[i]).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
            ws.Cell(r + 1, at[i]).Value = "(Ký, họ tên)"; ws.Range(r + 1, at[i], r + 1, at[i] + 1).Merge();
            ws.Cell(r + 1, at[i]).Style.Font.Italic = true; ws.Cell(r + 1, at[i]).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center;
        }
        Base(ws.Range(1, 1, r + 1, N)); ws.Cell(1, 1).Style.Font.FontSize = 16;
        double[] w = { 6, 34, 11, 16, 24, 8, 12, 16 }; for (var i = 0; i < N; i++) ws.Column(i + 1).Width = w[i];
        ws.PageSetup.PageOrientation = XLPageOrientation.Portrait; ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.FitToPages(1, 0);
    }
}
