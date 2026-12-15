using ClosedXML.Excel;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;
using Xunit;
using St = KhoLanh.Core.TonKho.XlsxOut.St;

namespace KhoLanh.Core.Tests;

/// <summary>
/// 1.428: xuất Excel Báo cáo tồn An An treo máy — kiểu ô áp từng ô (ClosedXML) quá chậm. Nay áp theo khối ô liền nhau cùng kiểu:
/// mọi ô phải ra y như cách cũ (từng ô), và file lớn phải xuất nhanh.
/// </summary>
[Collection("NhomTuThem")]
public class XlsxOutKieuKhoiTests
{
    /// <summary>Cách cũ (trước 1.428): đặt kiểu từng ô — dùng làm chuẩn so sánh.</summary>
    private static void OldStyles(IXLWorksheet ws, XlsxOut.Sheet sh)
    {
        for (var r = 0; r < sh.Aoa.Count; r++)
            for (var c = 0; c < sh.Aoa[r].Length; c++)
                if (sh.Aoa[r][c] is double d) ws.Cell(r + 1, c + 1).Value = d;
                else if (sh.Aoa[r][c] is string { Length: > 0 } x) ws.Cell(r + 1, c + 1).Value = x;
        foreach (var ((r, c), st) in sh.Styles)
        {
            var s = ws.Cell(r + 1, c + 1).Style;
            if (st.Font is not null) s.Font.FontName = st.Font;
            s.Font.FontSize = st.Size; s.Font.Bold = st.Bold;
            if (st.Color is not null) s.Font.FontColor = XLColor.FromHtml("#" + st.Color);
            if (st.Fill is not null) s.Fill.SetBackgroundColor(XLColor.FromHtml("#" + st.Fill));
            s.Alignment.Horizontal = st.HAlign switch { "center" => XLAlignmentHorizontalValues.Center, "right" => XLAlignmentHorizontalValues.Right, _ => XLAlignmentHorizontalValues.Left };
            s.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            if (st.Wrap) s.Alignment.WrapText = true;
            if (st.Border)
            {
                s.Border.LeftBorder = s.Border.RightBorder = s.Border.BottomBorder = XLBorderStyleValues.Thin;
                s.Border.TopBorder = st.TopMedium ? XLBorderStyleValues.Medium : XLBorderStyleValues.Thin;
                s.Border.LeftBorderColor = s.Border.RightBorderColor = s.Border.BottomBorderColor = s.Border.TopBorderColor = XLColor.Black;
            }
            var val = r < sh.Aoa.Count && c < sh.Aoa[r].Length ? sh.Aoa[r][c] : null;
            if (st.NumFmt is not null && val is double or int) s.NumberFormat.Format = st.NumFmt;
        }
    }

    private static string Sig(IXLCell c)
    {
        var s = c.Style;
        return string.Join("|", s.Font.FontName, s.Font.FontSize, s.Font.Bold, s.Font.FontColor, s.Fill.BackgroundColor, s.Fill.PatternType, s.Alignment.Horizontal, s.Alignment.Vertical,
            s.Alignment.WrapText, s.Border.LeftBorder, s.Border.RightBorder, s.Border.TopBorder, s.Border.BottomBorder, s.Border.TopBorderColor, c.IsEmpty() ? "" : s.NumberFormat.Format);   // ô trống: định dạng số không hiện gì
    }

    private static XlsxOut.Sheet Sample()
    {
        var sh = new XlsxOut.Sheet { Name = "T" };
        sh.Aoa.Add(new object?[] { "Tiêu đề", "" });
        sh.Aoa.Add(new object?[] { "Tên", "Kg" });
        for (var i = 0; i < 30; i++) sh.Aoa.Add(new object?[] { "Dòng " + i, i % 4 == 0 ? "" : i * 1.5 });
        sh.Aoa.Add(new object?[] { "Tổng", 99.5 });
        for (var r = 0; r < sh.Aoa.Count; r++)
            for (var c = 0; c < 2; c++)
                sh.Set(r, c, r == 0 ? new St(true, "FFFFFF", "1F4E79", "center", true)
                    : r == sh.Aoa.Count - 1 ? new St(true, null, "FFF2CC", c == 1 ? "right" : "left", TopMedium: true, NumFmt: c == 1 ? "#,##0.00" : null)
                    : r % 7 == 0 ? new St(true, null, "D6EAD3", "left", NumFmt: c == 1 ? "#,##0.00" : null)
                    : new St(false, null, null, c == 1 ? "right" : "left", NumFmt: c == 1 ? "#,##0.00" : null));
        sh.Set(40, 3, new St(Border: false));   // ô kiểu ngoài vùng dữ liệu
        return sh;
    }

    [Fact]
    public void Kieu_theo_khoi_y_nhu_tung_o()
    {
        var sh = Sample();
        var x = new XlsxOut { Sheets = { sh } };
        using var ms = x.ToStream();
        using var wbNew = new XLWorkbook(ms);
        using var wbOld = new XLWorkbook();
        var wsOld = wbOld.Worksheets.Add("T");
        OldStyles(wsOld, sh);
        XlsxSoNguyen.Apply(wbOld);
        var wsNew = wbNew.Worksheet(1);
        for (var r = 1; r <= 42; r++)
            for (var c = 1; c <= 4; c++)
                Assert.True(Sig(wsOld.Cell(r, c)) == Sig(wsNew.Cell(r, c)), $"Ô {r},{c}: cũ {Sig(wsOld.Cell(r, c))} ≠ mới {Sig(wsNew.Cell(r, c))}");
        Assert.True(XlsxOut.StyleRuns(sh).Count < sh.Styles.Count / 2);   // thực sự gộp khối
    }

    [Fact]
    public void Bao_cao_tong_ton_lon_xuat_nhanh()
    {
        var h = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Khách hàng", "Mạ băng", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng", "Size", "Đặc tính", "Hợp đồng", "Số lô" }.ToList();
        var rnd = new Random(1); var tts = new[] { "Thành phẩm", "Tạm", "Nguyên liệu" }; var mas = new[] { "ARHL", "AXXX", "BPDT", "ARGC", "ANKX" };
        var khs = new[] { "HÀN QUỐC", "ECUADOR", "NHẬT", "" }; var szs = new[] { "16/20", "21/25", "26/30" };
        var rows = Enumerable.Range(0, 20000).Select(i => new[] { tts[rnd.Next(3)], mas[rnd.Next(5)] + rnd.Next(1000, 9999), "Tôm " + i, khs[rnd.Next(4)], "",
            i % 5 == 0 ? "" : rnd.Next(1, 100).ToString(), (rnd.NextDouble() * 500).ToString("0.00"), "10", szs[rnd.Next(3)], "EU-X", "HD" + rnd.Next(100), "L" + i }).ToList();
        var d = new AnAnData { Headers = h, Rows = rows }; d.Invalidate();
        // Đo tối đa 2 lần, lấy lần nhanh nhất: máy CI dùng chung đôi khi chậm đột biến (1.432 từng đỏ 8,8 s
        // trong khi bình thường ≈ 3 s) — lỗi chậm thật (≈ 12 s trước 1.428) thì cả 2 lần đều vượt ngưỡng.
        double took = double.MaxValue; MemoryStream ms = null!;
        for (int lan = 0; lan < 2 && took >= 8; lan++)
        {
            ms?.Dispose();
            var sw = System.Diagnostics.Stopwatch.StartNew();
            var x = AnAnExport.BaoCaoAll(d, "14/12/2026")!;
            ms = x.ToStream();
            took = Math.Min(took, sw.Elapsed.TotalSeconds);
        }
        using var _ms = ms;
        // trước 1.428 ≈ 12 s trên máy CI Linux; nay ≈ 3 s — ngưỡng rộng cho máy CI chậm
        Assert.True(took < 8, $"Xuất Báo cáo tổng tồn 20.000 dòng mất {took:0.0} s");
        Console.WriteLine($"XUAT {took:0.00}");
        using var wb = new XLWorkbook(ms);
        var ws = wb.Worksheet("Tổng Tồn");
        Assert.Equal("Báo Cáo Tổng Hợp", ws.Column(1).CellsUsed().First(c => c.GetString() == "Báo Cáo Tổng Hợp").GetString());
    }
}
