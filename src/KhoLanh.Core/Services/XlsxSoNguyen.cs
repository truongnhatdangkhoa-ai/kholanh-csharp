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
        var rows = ws.RowsUsed().Select(r => (Row: r, Cells: r.CellsUsed().ToList())).Where(x => x.Cells.Count > 0).ToList();
        // Lượt 1: dòng tiêu đề (chỉ có chữ) → loại từng cột (theo cả dòng: «Tồn cuối» cạnh «Trọng lượng» = số lượng)
        var heads = new Dictionary<int, Dictionary<int, NumFmt.Cls>>();
        for (var i = 0; i < rows.Count; i++)
        {
            var cells = rows[i].Cells;
            if (!cells.All(c => !c.HasFormula && c.DataType is XLDataType.Text or XLDataType.Blank)) continue;
            var named = cells.Where(c => c.GetString().Trim().Length > 0).ToList();
            var k = NumFmt.ClassesOf(named.Select(c => (string?)c.GetString()).ToList());
            heads[i] = named.Select((c, j) => (c.Address.ColumnNumber, k[j])).ToDictionary(x => x.ColumnNumber, x => x.Item2);
        }
        // Lượt 2: ô số theo tiêu đề gần nhất PHÍA TRÊN; cột chưa có tiêu đề ở trên (dòng Tổng / SUBTOTAL đặt TRÊN dòng tiêu đề,
        // vd Tôm Giám Sát) → theo dòng tiêu đề gần nhất phía dưới có tên ở cột đó.
        var cls = new Dictionary<int, NumFmt.Cls>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (heads.TryGetValue(i, out var h)) { foreach (var kv in h) cls[kv.Key] = kv.Value; continue; }
            foreach (var c in rows[i].Cells)
            {
                var col = c.Address.ColumnNumber;
                if (!cls.TryGetValue(col, out var k)) k = Below(heads, i, col);
                if (k != NumFmt.Cls.Count) continue;
                if (!c.HasFormula && c.DataType != XLDataType.Number) continue;
                var f = c.Style.NumberFormat.Format ?? "";
                var id = c.Style.NumberFormat.NumberFormatId;
                if (f.Length == 0 && id is not (0 or 2 or 4)) continue;        // định dạng có sẵn khác (%, ngày…) giữ nguyên
                if (f.Length > 0 && (!f.Contains('.') || f.Contains('%') || f.Contains('_') || f.Contains('"'))) continue;
                c.Style.NumberFormat.Format = IntFmt;
            }
        }
    }

    private static NumFmt.Cls Below(Dictionary<int, Dictionary<int, NumFmt.Cls>> heads, int row, int col)
    {
        foreach (var i in heads.Keys.Where(x => x > row).OrderBy(x => x))
            if (heads[i].TryGetValue(col, out var k)) return k;
        return NumFmt.Cls.None;
    }
}
