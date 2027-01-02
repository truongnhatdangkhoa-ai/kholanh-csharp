using System.Globalization;
using ClosedXML.Excel;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;

namespace KhoLanh.Core.KiemKe;

/// <summary>1.539 (người dùng 02/01/2027): Tồn kiểm kê › Xuất Excel › «Bản in kiểm tra · mã rút gọn» — ít cột, vừa 1 chiều ngang A4 dọc, có cột trống «Kiểm lại».
/// Mã rút gọn cùng quy tắc Phiếu In vị trí (<see cref="SoDoService.LabelPartsKk"/>: «BTP 13/15»; thành phẩm / không quy ra được → mã đầy đủ).
/// KHÔNG gộp dòng; hai mã khác nhau mà ra cùng tên rút gọn + cùng trọng lượng thì thêm phần cuối mã để phân biệt.</summary>
public static class TonKkIn
{
    public sealed record Dong(string Vt, string Ma, string Ten, string Tl, string ConLai, string Lo, string DacTinh, string GhiChu);

    private static bool Num(string? s, out double d) => double.TryParse((s ?? "").Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
    private static string Key(string ma) => (ma ?? "").Replace(" ", "").ToUpperInvariant();
    private static string TlKey(string tl) => Num(tl, out var d) ? d.ToString("0.###", CultureInfo.InvariantCulture) : (tl ?? "").Trim();

    /// <summary>Tên hiện của từng dòng (cùng thứ tự). <paramref name="tagOf"/> (mã, tên hàng) → mã rút gọn, "" = giữ mã đầy đủ.</summary>
    public static List<string> RutGon(IReadOnlyList<Dong> rows, Func<string, string, string> tagOf)
    {
        // một mã chỉ có MỘT tên trong cả bản in, dù có dòng thiếu Tên hàng
        var tag = rows.GroupBy(r => Key(r.Ma)).ToDictionary(g => g.Key, g => g.Key.Length == 0 ? "" : g.Select(r => tagOf(r.Ma, r.Ten)).FirstOrDefault(t => t.Length > 0) ?? "");
        var duoi = new HashSet<string>(); var dayDu = new HashSet<string>();
        foreach (var g in rows.Where(r => tag[Key(r.Ma)].Length > 0).GroupBy(r => (tag[Key(r.Ma)], TlKey(r.Tl))))
        {
            var ms = g.Select(r => Key(r.Ma)).Distinct().ToList(); if (ms.Count < 2) continue;
            var rieng = ms.Select(Duoi).Distinct().Count() == ms.Count;
            foreach (var m in ms) (rieng ? duoi : dayDu).Add(m);
        }
        return rows.Select(r => { var k = Key(r.Ma); var t = tag[k]; return t.Length == 0 || dayDu.Contains(k) ? r.Ma.Trim() : duoi.Contains(k) ? t + " · " + Duoi(k) : t; }).ToList();
    }
    private static string Duoi(string ma) => ma.Length > 4 ? ma[^4..] : ma;

    /// <summary>Xếp theo đường đi kiểm: kho → khu → dãy → tầng → khoang; dòng không có vị trí để cuối.</summary>
    public static List<Dong> Xep(IEnumerable<Dong> rows) => rows.Select(r => (r, p: SoDoCore.Parse(r.Vt)))
        .OrderBy(x => x.p is null ? 1 : 0).ThenBy(x => x.p?.Kho, StringComparer.Ordinal).ThenBy(x => x.p?.Khu, StringComparer.Ordinal)
        .ThenBy(x => x.p?.D).ThenBy(x => x.p?.T).ThenBy(x => x.p?.K).Select(x => x.r).ToList();

    public static readonly string[] Cot = { "Vị trí", "Mã hàng", "Tr.lượng", "Còn lại", "Kiểm lại", "Đặc tính", "Lô", "Ghi chú" };

    public static void Write(string path, string title, string sub, IReadOnlyList<Dong> dong, Func<string, string, string> tagOf)
    {
        var rows = Xep(dong); var ten = RutGon(rows, tagOf);
        using var wb = new XLWorkbook(); var nc = Cot.Length;
        var ws = wb.AddWorksheet("Bản in kiểm tra");
        ws.Style.Font.FontName = "Times New Roman"; ws.Style.Font.FontSize = 13;
        ws.Cell(1, 1).Value = title; ws.Range(1, 1, 1, nc).Merge(); ws.Cell(1, 1).Style.Font.Bold = true; ws.Cell(1, 1).Style.Font.FontSize = 15; ws.Row(1).Height = 24;
        ws.Cell(2, 1).Value = sub; ws.Range(2, 1, 2, nc).Merge(); ws.Row(2).Height = 20;
        for (var c = 0; c < nc; c++) ws.Cell(3, c + 1).Value = Cot[c];
        var hd = ws.Range(3, 1, 3, nc); hd.Style.Font.Bold = true; hd.Style.Fill.BackgroundColor = XLColor.FromHtml("#D9D9D9"); hd.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; ws.Row(3).Height = 22;
        double tong = 0;
        for (var i = 0; i < rows.Count; i++)
        {
            var x = rows[i]; var r = 4 + i;
            ws.Cell(r, 1).SetValue(x.Vt); ws.Cell(r, 2).SetValue(ten[i]);
            if (Num(x.Tl, out var tl)) { ws.Cell(r, 3).SetValue(tl); ws.Cell(r, 3).Style.NumberFormat.Format = "#,##0.00#"; } else ws.Cell(r, 3).SetValue(x.Tl);
            if (Num(x.ConLai, out var cl)) { ws.Cell(r, 4).SetValue(cl); ws.Cell(r, 4).Style.NumberFormat.Format = "#,##0"; tong += cl; } else ws.Cell(r, 4).SetValue(x.ConLai);
            ws.Cell(r, 6).SetValue(x.DacTinh); ws.Cell(r, 7).SetValue(x.Lo); ws.Cell(r, 8).SetValue(x.GhiChu);
            if (SoDoCore.TangShade(x.Vt)) ws.Range(r, 1, r, nc).Style.Fill.BackgroundColor = XLColor.FromHtml(SoDoCore.TangShadeHex);
        }
        var last = 4 + rows.Count;
        ws.Cell(last, 1).SetValue($"Tổng ({rows.Count} dòng)"); ws.Range(last, 1, last, 3).Merge(); ws.Cell(last, 4).SetValue(tong); ws.Cell(last, 4).Style.NumberFormat.Format = "#,##0"; ws.Range(last, 1, last, nc).Style.Font.Bold = true;
        var tbl = ws.Range(3, 1, last, nc); tbl.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; tbl.Style.Border.InsideBorder = XLBorderStyleValues.Thin; tbl.Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
        ws.Range(4, 3, last, 4).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
        ws.Range(4, 6, last, nc).Style.Alignment.WrapText = true;
        double Rong(int c, double min, double max, IEnumerable<string> v) => ws.Column(c).Width = Math.Clamp(v.Select(s => s.Length).DefaultIfEmpty(0).Max() * 1.25 + 2, min, max);
        Rong(1, 15, 20, rows.Select(x => x.Vt)); Rong(2, 15, 34, ten); ws.Column(3).Width = 10; ws.Column(4).Width = 10; ws.Column(5).Width = 12;
        Rong(6, 12, 20, rows.Select(x => x.DacTinh)); Rong(7, 10, 20, rows.Select(x => x.Lo)); ws.Column(8).Width = 20;
        ws.SheetView.FreezeRows(3);
        var ps = ws.PageSetup; ps.PaperSize = XLPaperSize.A4Paper; ps.PageOrientation = XLPageOrientation.Portrait; ps.FitToPages(1, 0); ps.SetRowsToRepeatAtTop(3, 3);
        ps.Margins.Left = 0.3; ps.Margins.Right = 0.3; ps.Margins.Top = 0.4; ps.Margins.Bottom = 0.5;
        ps.Footer.Right.AddText("Trang "); ps.Footer.Right.AddText(XLHFPredefinedText.PageNumber); ps.Footer.Right.AddText("/"); ps.Footer.Right.AddText(XLHFPredefinedText.NumberOfPages);
        // tra ngược: tên rút gọn → mã đầy đủ
        var tra = rows.Select((x, i) => (Ten: ten[i], Ma: Key(x.Ma))).Where(x => x.Ma.Length > 0 && Key(x.Ten) != x.Ma).Distinct().OrderBy(x => x.Ten, StringComparer.Ordinal).ThenBy(x => x.Ma, StringComparer.Ordinal).ToList();
        if (tra.Count > 0)
        {
            var w2 = wb.AddWorksheet("Mã đầy đủ"); w2.Style.Font.FontName = "Times New Roman"; w2.Style.Font.FontSize = 13;
            w2.Cell(1, 1).Value = "Mã rút gọn"; w2.Cell(1, 2).Value = "Mã hàng đầy đủ"; w2.Row(1).Style.Font.Bold = true;
            for (var i = 0; i < tra.Count; i++) { w2.Cell(i + 2, 1).SetValue(tra[i].Ten); w2.Cell(i + 2, 2).SetValue(tra[i].Ma); }
            w2.Column(1).Width = 30; w2.Column(2).Width = 34; w2.SheetView.FreezeRows(1);
        }
        wb.SaveInPlace(path);
    }
}
