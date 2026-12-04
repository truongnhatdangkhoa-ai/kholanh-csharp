using ClosedXML.Excel;
using KhoLanh.Core.Grid;

namespace KhoLanh.Core;

/// <summary>
/// 1.303 — Mọi file Excel app xuất ra: cột SỐ LƯỢNG (kiện / gói / bao / thùng, SL xuất, Số kiện…) hiện SỐ NGUYÊN; số thập phân chỉ dành
/// cho trọng lượng / net / kg (người dùng: "cột số lượng không lấy số kiểu thập phân, chỉ lấy số nguyên").
/// Chạy ngay trước khi ghi file (<see cref="GhiDe.SaveInPlace"/>, <c>XlsxOut.ToStream</c>, <c>GuiExport</c>) nên phủ mọi chỗ xuất.
/// Loại cột theo tên tiêu đề (<see cref="NumFmt.ClassOf"/>, cùng luật với bảng trong app). Dòng tiêu đề = dòng chỉ có chữ (không ô số,
/// không công thức): ô chữ của dòng đó đặt lại loại cột bên dưới → 1 sheet nhiều bảng / tiêu đề 2 tầng vẫn đúng. Chỉ đổi ĐỊNH DẠNG hiển thị
/// của ô số có phần lẻ (General / có dấu "."), giá trị trong ô giữ nguyên; định dạng kế toán / % / ngày giữ nguyên.
/// </summary>
public static class XlsxSoNguyen
{
    public const string IntFmt = "#,##0";

    public static void Apply(IXLWorkbook wb)
    {
        foreach (var ws in wb.Worksheets)
        {
            try { Apply(ws); } catch { /* không để việc định dạng làm hỏng lần xuất file */ }
        }
    }

    public static void Apply(IXLWorksheet ws)
    {
        var cls = new Dictionary<int, NumFmt.Cls>();
        foreach (var row in ws.RowsUsed())
        {
            var cells = row.CellsUsed().ToList();
            if (cells.Count == 0) continue;
            var header = cells.All(c => !c.HasFormula && c.DataType is XLDataType.Text or XLDataType.Blank);
            if (header)
            {
                foreach (var c in cells)
                {
                    var t = c.GetString();
                    if (t.Trim().Length > 0) cls[c.Address.ColumnNumber] = NumFmt.ClassOf(t);
                }
                continue;
            }
            foreach (var c in cells)
            {
                if (!cls.TryGetValue(c.Address.ColumnNumber, out var k) || k != NumFmt.Cls.Count) continue;
                if (!c.HasFormula && c.DataType != XLDataType.Number) continue;
                var f = c.Style.NumberFormat.Format ?? "";
                var id = c.Style.NumberFormat.NumberFormatId;
                if (f.Length == 0 && id is not (0 or 2 or 4)) continue;        // định dạng có sẵn khác (%, ngày…) giữ nguyên
                if (f.Length > 0 && (!f.Contains('.') || f.Contains('%') || f.Contains('_') || f.Contains('"'))) continue;
                c.Style.NumberFormat.Format = IntFmt;
            }
        }
    }
}
