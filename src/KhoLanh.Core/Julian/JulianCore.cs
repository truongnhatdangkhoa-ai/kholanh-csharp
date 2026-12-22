using System.Globalization;
using System.Text.RegularExpressions;
using ClosedXML.Excel;

namespace KhoLanh.Core.Julian;

/// <summary>
/// 1.463: ngày Julian = số thứ tự ngày trong năm (01/01 = 001 … 31/12 = 365, năm nhuận 366). Hàm thuần, không lưu dữ liệu.
/// Bản điện thoại dùng cùng quy tắc: <c>www/julian.js</c> (repo kholanh-csharp-mobile).
/// </summary>
public static class JulianCore
{
    public const int MinYear = 1900, MaxYear = 2100;

    public static int Days(int year) => DateTime.IsLeapYear(year) ? 366 : 365;
    public static string So(DateTime d) => d.DayOfYear.ToString("000", CultureInfo.InvariantCulture);

    private static readonly string[] ThuTen = { "Chủ nhật", "Thứ hai", "Thứ ba", "Thứ tư", "Thứ năm", "Thứ sáu", "Thứ bảy" };
    public static string Thu(DateTime d) => ThuTen[(int)d.DayOfWeek];
    public static string Ngay(DateTime d) => d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    /// <summary>Mọi ngày trong năm, theo thứ tự Julian.</summary>
    public static IEnumerable<DateTime> List(int year) => Enumerable.Range(0, Days(year)).Select(i => new DateTime(year, 1, 1).AddDays(i));

    /// <summary>
    /// Đổi 2 chiều. Số Julian: «138» (năm đang chọn), «26138» (2 số cuối của năm + Julian), «2026138». Ngày: «18/5», «18.5.2026», «18-05-26».
    /// Không hiểu / ngày không có thật → Date null + Error (chữ trống → cả hai trống).
    /// </summary>
    public static (DateTime? Date, string Error) Tra(string? text, int year)
    {
        var t = (text ?? "").Trim();
        if (t.Length == 0) return (null, "");
        if (Regex.IsMatch(t, @"^([0-9]{1,3}|[0-9]{5}|[0-9]{7})$"))
        {
            var n = int.Parse(t.Length > 3 ? t[^3..] : t, CultureInfo.InvariantCulture);
            var y = t.Length switch { 5 => 2000 + int.Parse(t[..2]), 7 => int.Parse(t[..4]), _ => year };
            if (y is < MinYear or > MaxYear) return (null, $"Năm phải từ {MinYear} đến {MaxYear}.");
            if (n < 1 || n > Days(y)) return (null, $"Năm {y} chỉ có ngày Julian 001 đến {Days(y)}.");
            return (new DateTime(y, 1, 1).AddDays(n - 1), "");
        }
        var m = Regex.Match(t, @"^([0-9]{1,2})\s*[/.,\-\s]\s*([0-9]{1,2})(?:\s*[/.,\-\s]\s*([0-9]{4}|[0-9]{2}))?$");
        if (!m.Success) return (null, "Gõ số Julian (138 hoặc 26138) hoặc ngày (18/5, 18/5/2026).");
        int d = int.Parse(m.Groups[1].Value), mo = int.Parse(m.Groups[2].Value), yy = year;
        if (m.Groups[3].Success) { yy = int.Parse(m.Groups[3].Value); if (m.Groups[3].Length == 2) yy += 2000; }
        if (yy is < MinYear or > MaxYear) return (null, $"Năm phải từ {MinYear} đến {MaxYear}.");
        if (mo is < 1 or > 12 || d < 1 || d > DateTime.DaysInMonth(yy, mo)) return (null, $"Ngày {d}/{mo}/{yy} không có thật.");
        return (new DateTime(yy, mo, d), "");
    }

    /// <summary>File Excel 2 sheet: bảng năm (ngày × tháng, in vừa 1 trang A4 ngang) + danh sách từng ngày.</summary>
    public static void Export(string path, int year)
    {
        using var wb = new XLWorkbook();
        var ws = wb.AddWorksheet("Bang nam");
        ws.Cell(1, 1).Value = $"BẢNG NGÀY JULIAN NĂM {year}";
        ws.Range(1, 1, 1, 13).Merge().Style.Font.SetBold().Font.SetFontSize(14).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Cell(2, 1).Value = "Ngày";
        for (var m = 1; m <= 12; m++) ws.Cell(2, m + 1).Value = $"Tháng {m}";
        for (var d = 1; d <= 31; d++) ws.Cell(d + 2, 1).Value = d;
        foreach (var x in List(year))
        {
            var c = ws.Cell(x.Day + 2, x.Month + 1); c.Value = x.DayOfYear;
            if (x.DayOfWeek == DayOfWeek.Sunday) c.Style.Font.SetFontColor(XLColor.FromHtml("#B42318"));
        }
        var all = ws.Range(2, 1, 33, 13);
        all.Style.Border.SetInsideBorder(XLBorderStyleValues.Thin).Border.SetOutsideBorder(XLBorderStyleValues.Thin).Alignment.SetHorizontal(XLAlignmentHorizontalValues.Center);
        ws.Range(3, 2, 33, 13).Style.NumberFormat.Format = "000";
        foreach (var r in new[] { ws.Range(2, 1, 2, 13), ws.Range(3, 1, 33, 1) }) r.Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E6F0FC"));
        ws.Cell(34, 1).Value = "Số màu đỏ là Chủ nhật.";
        ws.Columns(1, 13).Width = 9.5;
        ws.SheetView.Freeze(2, 1);
        ws.PageSetup.PageOrientation = XLPageOrientation.Landscape; ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.FitToPages(1, 1);
        ws.PageSetup.CenterHorizontally = true;

        var ds = wb.AddWorksheet("Danh sach");
        var h = new[] { "Julian", "Ngày", "Thứ", "Tháng" };
        for (var i = 0; i < h.Length; i++) ds.Cell(1, i + 1).Value = h[i];
        ds.Range(1, 1, 1, 4).Style.Font.SetBold().Fill.SetBackgroundColor(XLColor.FromHtml("#E6F0FC"));
        foreach (var x in List(year))
        {
            var r = x.DayOfYear + 1;
            ds.Cell(r, 1).Value = x.DayOfYear; ds.Cell(r, 2).Value = x; ds.Cell(r, 3).Value = Thu(x); ds.Cell(r, 4).Value = x.Month;
        }
        ds.Column(1).Style.NumberFormat.Format = "000"; ds.Column(2).Style.NumberFormat.Format = "dd/mm/yyyy";
        ds.Column(1).Width = 9; ds.Column(2).Width = 13; ds.Column(3).Width = 12; ds.Column(4).Width = 9;
        ds.SheetView.FreezeRows(1); ds.PageSetup.SetRowsToRepeatAtTop(1, 1);
        wb.SaveInPlace(path);
    }
}
