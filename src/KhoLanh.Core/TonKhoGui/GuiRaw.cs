using ClosedXML.Excel;
using KhoLanh.Core.TonKho;

namespace KhoLanh.Core.TonKhoGui;

/// <summary>Đọc sheet Excel thành giá trị GỐC của ô (số = double, ngày = DateTime, chữ) — như sheet_to_json({header:1, defval:''}) của app cũ (khác SheetText: không làm tròn theo định dạng).</summary>
public static class GuiRaw
{
    /// <summary>1.359: workbook mở MỘT LẦN cho nhiều sheet (trước đây mỗi sheet mở lại cả file). Lỗi mở được ghi vào <see cref="Error"/>, không nuốt.</summary>
    public sealed class Handle : IDisposable
    {
        public XLWorkbook? Wb; public string? Error;
        public void Dispose() => Wb?.Dispose();
    }

    public static Handle Open(string path)
    {
        var h = new Handle();
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".xlsx" or ".xlsm") { try { h.Wb = WorkbookIo.OpenXlsx(path); } catch (Exception e) when (e is not OutOfMemoryException) { h.Error = e.Message; } }
        return h;
    }

    public static List<object?[]> ReadRaw(string path, string sheet, SheetText.Book book, Handle? shared = null, Action<string>? onFallback = null)
    {
        var own = shared is null ? Open(path) : null; var h = shared ?? own!;
        try
        {
            if (h.Wb is { } wb)
            {
                if (wb.TryGetWorksheet(sheet, out var ws)) return ReadSheet(ws);
                onFallback?.Invoke($"Không tìm thấy sheet “{sheet}” khi đọc số gốc — đang dùng bảng chữ (số có thể làm tròn theo định dạng ô).");
            }
            else if (h.Error is not null) onFallback?.Invoke("Không đọc được số gốc của file (" + h.Error + ") — đang dùng bảng chữ, số có thể làm tròn theo định dạng ô.");
        }
        catch (Exception e) when (e is not OutOfMemoryException) { onFallback?.Invoke("Lỗi khi đọc số gốc (" + e.Message + ") — đang dùng bảng chữ, số có thể làm tròn theo định dạng ô."); }
        finally { own?.Dispose(); }
        return (book.Sheets.TryGetValue(sheet, out var t) ? t : new()).Select(r => r.Select(x => (object?)x).ToArray()).ToList();
    }

    private static List<object?[]> ReadSheet(IXLWorksheet ws)
    {
        var used = ws.RangeUsed(XLCellsUsedOptions.Contents); var rows = new List<object?[]>();
        if (used is null) return rows;
        int r1 = used.FirstRow().RowNumber(), r2 = used.LastRow().RowNumber(), c1 = used.FirstColumn().ColumnNumber(), c2 = used.LastColumn().ColumnNumber();
        for (var r = r1; r <= r2; r++)
        {
            var arr = new object?[c2 - c1 + 1];
            for (var c = c1; c <= c2; c++)
            {
                var cell = ws.Cell(r, c); XLCellValue v; try { v = cell.HasFormula ? cell.CachedValue : cell.Value; } catch { arr[c - c1] = cell.GetFormattedString(); continue; }
                arr[c - c1] = v.Type switch
                {
                    XLDataType.Blank => "", XLDataType.Number => v.GetNumber(), XLDataType.DateTime => v.GetDateTime().ToOADate(), XLDataType.Boolean => v.GetBoolean() ? "TRUE" : "FALSE",
                    XLDataType.TimeSpan => v.GetTimeSpan().TotalDays, XLDataType.Text => v.GetText(), _ => cell.GetFormattedString(),
                };
            }
            rows.Add(arr);
        }
        return rows;
    }
}
