using System.Globalization;
using ClosedXML.Excel;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;

namespace KhoLanh.Core.Entry;

public sealed partial class EntryService
{
    /// <summary>Kết quả đọc 1 trang tính: cột (tên = dòng tiêu đề), dòng dữ liệu, tên các sheet, dòng tiêu đề trong file (đếm từ 1, 0 = không dùng tiêu đề),
    /// số ô dữ liệu được điền từ ô gộp.</summary>
    public sealed record ExcelDoc(List<GridColumn> Cols, List<string[]> Rows, List<string> Sheets, int HeaderRow, int MergedCells);

    /// <summary>Đọc một trang tính Excel (giữ chữ ký cũ): tiêu đề tự tìm (xem <see cref="ReadExcelDoc"/>).</summary>
    public static (List<GridColumn> cols, List<string[]> rows, List<string> sheets) ReadExcel(string path, string? sheetName = null, bool firstRowHeader = true)
    {
        var d = ReadExcelDoc(path, sheetName, firstRowHeader);
        return (d.Cols, d.Rows, d.Sheets);
    }

    /// <summary>
    /// 1.430: đọc một trang tính Excel / CSV / XLS. Không khóa file (<see cref="WorkbookIo"/>); ô gộp → mọi ô của vùng gộp cùng giá trị
    /// (trước đây dòng dưới của ô gộp bị trống); <paramref name="firstRowHeader"/> = có dòng tiêu đề: tìm trong 30 dòng đầu — có <paramref name="defs"/>
    /// (cột của trang đang mở) thì dòng khớp nhiều cột nhất, không thì dòng nhiều ô chữ nhất (bỏ dòng tên báo cáo / ngày in phía trên).
    /// </summary>
    public static ExcelDoc ReadExcelDoc(string path, string? sheetName = null, bool firstRowHeader = true,
        IReadOnlyList<MauFile.Cot>? defs = null, IReadOnlyDictionary<string, List<string>>? alias = null)
    {
        List<string[]> grid; List<string> names; HashSet<(int R, int C)> merged;
        try { (grid, names, merged) = ReadGrid(path, sheetName); }
        catch (Exception e) when (e is not BusinessException)
        {
            throw new BusinessException(e is IOException ? "Không mở được file (có thể đang mở ở chương trình khác): " + e.Message : "Không đọc được file Excel: " + e.Message);
        }
        if (grid.Count == 0) return new ExcelDoc(new(), new(), names, 0, 0);
        var width = grid.Max(r => r.Length);
        foreach (var i in Enumerable.Range(0, grid.Count)) if (grid[i].Length < width) grid[i] = grid[i].Concat(Enumerable.Repeat("", width - grid[i].Length)).ToArray();

        var h = firstRowHeader ? NapLuoi.DongTieuDe(grid, defs, alias) : -1;
        var dataFrom = h + 1;
        var mergedData = merged.Count(x => x.R >= dataFrom);   // chỉ đếm ô gộp trong phần dữ liệu (không đếm dòng tên báo cáo)
        var rows = grid.Skip(dataFrom).ToList();
        while (rows.Count > 0 && rows[^1].All(string.IsNullOrWhiteSpace)) rows.RemoveAt(rows.Count - 1);
        // cột không tiêu đề và không có dữ liệu (lề trái / phải của bảng) → bỏ
        var keep = Enumerable.Range(0, width).Where(c => (h >= 0 && grid[h][c].Trim().Length > 0) || rows.Any(r => r[c].Trim().Length > 0)).ToList();
        if (keep.Count == 0) keep = Enumerable.Range(0, width).ToList();
        if (!firstRowHeader) keep = Enumerable.Range(0, keep.Max() + 1).ToList();   // không tiêu đề: giữ cột A… như cũ (Tổng hợp / Danh mục đọc theo vị trí cột)

        var cols = new List<GridColumn>();
        foreach (var c in keep)
        {
            var head = h >= 0 ? grid[h][c].Trim() : "";
            cols.Add(new GridColumn("c" + cols.Count, head.Length > 0 ? head : GridModel.ColumnName(c), 110));
        }
        rows = rows.Select(r => keep.Select(c => r[c]).ToArray()).ToList();
        // đoán kiểu cột số / độ rộng
        for (var i = 0; i < cols.Count; i++)
        {
            var vals = rows.Select(x => x[i]).Where(v => v.Length > 0).Take(200).ToList();
            if (vals.Count > 0 && vals.All(v => double.TryParse(v, NumberStyles.Float, CultureInfo.InvariantCulture, out _)) && !vals.Any(v => v.Length > 1 && v[0] == '0' && char.IsDigit(v[1])))
                cols[i].Type = "number";
            var len = Math.Max(cols[i].Header.Length, vals.Count == 0 ? 6 : vals.Max(v => v.Length));
            cols[i].Width = Math.Clamp(len * 8 + 20, 60, 320);
        }
        return new ExcelDoc(cols, rows, names, h + 1, mergedData);
    }

    /// <summary>Bảng chữ của 1 sheet (từ dòng 1, cột A) + tên các sheet + số ô lấy giá trị từ ô gộp. xlsx: ngày → dd/MM/yyyy, số → dạng gốc.</summary>
    private static (List<string[]> Grid, List<string> Names, HashSet<(int R, int C)> Merged) ReadGrid(string path, string? sheetName)
    {
        var ext = Path.GetExtension(path).ToLowerInvariant();
        if (ext is ".csv" or ".xls")
        {
            var book = SheetText.Read(path);
            var nm = sheetName is not null && book.Sheets.ContainsKey(sheetName) ? sheetName : book.SheetNames.FirstOrDefault();
            return (nm is null ? new() : book.Sheets[nm].Select(r => r.ToArray()).ToList(), book.SheetNames, new());
        }
        using var wb = WorkbookIo.OpenXlsx(path);
        var names = wb.Worksheets.Select(w => w.Name).ToList();
        var ws = sheetName is not null && wb.Worksheets.TryGetWorksheet(sheetName, out var w0) ? w0 : wb.Worksheets.First();
        var used = ws.RangeUsed();
        if (used is null) return (new(), names, new());
        var gop = NapLuoi.Gop(ws);
        int r2 = used.LastRow().RowNumber(), c2 = used.LastColumn().ColumnNumber();
        foreach (var (k, _) in gop) { r2 = Math.Max(r2, k.R); c2 = Math.Max(c2, k.C); }
        var merged = new HashSet<(int R, int C)>();
        var grid = new List<string[]>();
        for (var r = 1; r <= r2; r++)
        {
            var row = new string[c2];
            for (var c = 1; c <= c2; c++)
            {
                var cell = NapLuoi.O(ws, gop, r, c);
                row[c - 1] = Text(cell);
                if (row[c - 1].Length > 0 && gop.ContainsKey((r, c))) merged.Add((r - 1, c - 1));
            }
            grid.Add(row);
        }
        // bỏ dòng trống ở cuối do vùng gộp trống
        while (grid.Count > 0 && grid[^1].All(x => x.Length == 0)) grid.RemoveAt(grid.Count - 1);
        return (grid, names, merged);
    }

    private static string Text(IXLCell cell)
    {
        try
        {
            if (cell.IsEmpty()) return "";
            if (cell.DataType == XLDataType.DateTime) { var d = cell.GetDateTime(); return d.ToString(d.TimeOfDay == TimeSpan.Zero ? "dd/MM/yyyy" : "dd/MM/yyyy HH:mm"); }
            if (cell.DataType == XLDataType.Number) return cell.GetDouble().ToString("0.############", CultureInfo.InvariantCulture);
            return cell.GetFormattedString();
        }
        catch { return cell.GetFormattedString(); }
    }

    // ------------------------------------------------------------------ khớp cột khi thêm vào trang đang mở

    /// <summary>Tên đồng nghĩa có sẵn cho cột của trang Kiểm kê / Gia công (so theo <see cref="MauFile.Key"/>).</summary>
    private static readonly Dictionary<string, string[]> DongNghia = new()
    {
        ["vitri"] = new[] { "VT", "Vị trí kho", "Vị trí hàng", "Location", "Loc" },
        ["mahang"] = new[] { "Mã", "Mã HH", "Mã SP", "Mã sản phẩm", "Mã hàng hóa", "Item code", "Code" },
        ["size"] = new[] { "Qui cách đóng", "Quy cách đóng", "Kích cỡ", "Cỡ" },
        ["trongluong"] = new[] { "TL", "T.Lượng", "Tr.lượng", "TLg Net", "Trọng lượng (kg)", "Trọng lượng/kiện", "Kg/kiện" },
        ["soluong"] = new[] { "SL", "Số lượng tồn", "SL tồn", "Số kiện", "Số lượng (kiện)", "Kiện", "Số lượng kiểm kê", "SL kiểm kê", "Kiểm kê" },
        ["tongnetkg"] = new[] { "Net", "Net (kg)", "Tổng Net", "Tổng kg" },
        ["ghichu"] = new[] { "Note", "Notes", "Diễn giải" },
        ["ngaynhap"] = new[] { "Ngày", "Ngày chứng từ", "Ngày NK", "Ngày nhập kho" },
        ["lo"] = new[] { "Số lô", "Lô (Batch)", "Lô hàng", "Lot", "Lot No", "Batch" },
        ["dactinh"] = new[] { "ĐT", "Đặc điểm" },
        ["hopdong"] = new[] { "HĐ", "Số hợp đồng", "Số HĐ", "Contract" },
        ["inv"] = new[] { "Hợp đồng", "HĐ", "Số hợp đồng", "Số HĐ", "Contract", "Invoice" },   // 1.478: cột INV của Gia công = cột Hợp đồng của file gốc
        ["soluongxuat"] = new[] { "SL xuất", "Xuất" },
        ["ngayxuat"] = new[] { "Ngày XK" },
        ["lsx"] = new[] { "Lệnh sản xuất", "Số LSX" },
    };

    /// <summary>Cột NHẬP ĐƯỢC của trang (bỏ cột công thức / cột ẩn) thành mô tả cột nạp (tên + tên đồng nghĩa).</summary>
    public static List<MauFile.Cot> CotNapCua(IEnumerable<GridColumn> pageCols) =>
        pageCols.Where(c => c.Formula.Length == 0 && c.Key != ColorKey && c.Key != GopKey && c.Header.Trim().Length > 0)
            .Select(c => new MauFile.Cot(c.Header.Trim(), DongNghia.TryGetValue(MauFile.Key(c.Header), out var a) ? a : Array.Empty<string>()))
            .ToList();

    /// <summary>
    /// 1.430: cột của trang ↔ cột trong file: đúng tên → tên gọi khác đã nhớ → tên đồng nghĩa. Trả mảng theo thứ tự <paramref name="defs"/>:
    /// chỉ số cột của file, -1 = chưa nhận được (màn hình cho người dùng chọn).
    /// </summary>
    public static int[] KhopCot(IReadOnlyList<string> fileHeaders, IReadOnlyList<MauFile.Cot> defs, IReadOnlyDictionary<string, List<string>>? alias)
    {
        var m = NapLuoi.Khop(fileHeaders, defs, alias);
        return defs.Select(d => m.TryGetValue(d.Label, out var i) ? i : -1).ToArray();
    }

    /// <summary>Tên gọi khác đã nhớ cho cột của bộ trang này (sheet NapAlias của database <see cref="Db"/>).</summary>
    public Dictionary<string, List<string>> TenCotDaNho() => CotNap.Doc(_src(), Db);

    /// <summary>Nhớ: cột «<paramref name="tenTrongFile"/>» của file Excel là cột «<paramref name="cotTrang"/>» (máy chỉ xem / mất mạng thì bỏ qua).</summary>
    public void NhoTenCot(string cotTrang, string tenTrongFile)
    {
        try { CotNap.Them(_src(), Db, cotTrang, tenTrongFile); } catch { /* lần sau chọn lại */ }
    }
}
