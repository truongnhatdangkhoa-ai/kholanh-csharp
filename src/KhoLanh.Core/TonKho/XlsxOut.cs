using ClosedXML.Excel;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// Dựng file Excel giống cách app cũ dựng bằng SheetJS (aoa_to_sheet + style từng ô): mảng 2 chiều giá trị (chữ / số),
/// mỗi ô một kiểu (font Times New Roman 14, nền, căn lề, viền, định dạng số), độ rộng cột tự tính như computeAutoColWidths,
/// cố định dòng đầu, AutoFilter, công thức SUBTOTAL, gộp ô.
/// </summary>
public sealed class XlsxOut
{
    public sealed record St(bool Bold = false, string? Color = null, string? Fill = null, string HAlign = "left", bool Wrap = false, bool TopMedium = false, string? NumFmt = null, bool Border = true, string? Font = "Times New Roman", double Size = 14);

    public sealed class Sheet
    {
        public string Name = "Sheet1";
        private sealed class Than
        {
            public List<object?[]> Aoa = new(); public KieuO Styles = new(); public Dictionary<(int r, int c), string> Formulas = new();
            public List<(int r1, int c1, int r2, int c2)> Merges = new(); public (int r, int c1, int c2)? AutoFilter; public int FreezeRows = 1; public double[]? Widths; public bool FitToPage;
        }
        private Than? _t; private Action<Sheet>? _dung;
        private Than B { get { if (_t is null) { _t = new(); _dung?.Invoke(this); } return _t; } }
        /// <summary>1.469: sheet chỉ DỰNG lúc ghi tới nó, ghi xong bỏ khỏi bộ nhớ (<see cref="Nha"/>) — file nhiều sheet không giữ mọi sheet cùng lúc.
        /// <paramref name="dung"/> phải dựng ra cùng kết quả mỗi lần gọi (đọc lại sau khi nhả thì dựng lại).</summary>
        public static Sheet DungSau(string name, Action<Sheet> dung) => new() { Name = name, _dung = dung };
        /// <summary>Lấy nguyên nội dung của sheet đã dựng.</summary>
        internal void LayCua(Sheet s) => _t = s.B;
        /// <summary>Bỏ nội dung khỏi bộ nhớ (chỉ sheet <see cref="DungSau"/>).</summary>
        internal void Nha() { if (_dung is not null) _t = null; }

        public List<object?[]> Aoa { get => B.Aoa; set => B.Aoa = value; }
        public KieuO Styles => B.Styles;
        public Dictionary<(int r, int c), string> Formulas => B.Formulas;
        public List<(int r1, int c1, int r2, int c2)> Merges => B.Merges;
        public (int r, int c1, int c2)? AutoFilter { get => B.AutoFilter; set => B.AutoFilter = value; }   // dòng tiêu đề (0-based) + cột đầu / cuối
        public int FreezeRows { get => B.FreezeRows; set => B.FreezeRows = value; }
        public double[]? Widths { get => B.Widths; set => B.Widths = value; }
        public bool FitToPage { get => B.FitToPage; set => B.FitToPage = value; }
        public void Set(int r, int c, St st) => Styles[(r, c)] = st;
    }

    /// <summary>1.469: kiểu từng ô, lưu mảng theo dòng (8 byte / ô) thay Dictionary (~50 byte / ô); ô cùng kiểu dùng chung 1 đối tượng.</summary>
    public sealed class KieuO : IEnumerable<KeyValuePair<(int r, int c), St>>
    {
        private readonly List<St?[]> _rows = new();
        public int Count { get; private set; }
        public St this[(int r, int c) k]
        {
            get => TryGetValue(k, out var s) ? s : throw new KeyNotFoundException();
            set
            {
                while (_rows.Count <= k.r) _rows.Add(Array.Empty<St?>());
                var row = _rows[k.r];
                if (row.Length <= k.c) { Array.Resize(ref row, Math.Max(k.c + 1, k.r > 0 ? _rows[k.r - 1].Length : 0)); _rows[k.r] = row; }
                if (row[k.c] is null) Count++;
                // giống ô ngay trên (cùng cột) → dùng chung
                row[k.c] = k.r > 0 && _rows[k.r - 1] is var up && k.c < up.Length && up[k.c] is { } u && u == value ? u : value;
            }
        }
        public bool TryGetValue((int r, int c) k, [System.Diagnostics.CodeAnalysis.MaybeNullWhen(false)] out St st)
        {
            st = k.r < _rows.Count && k.c < _rows[k.r].Length ? _rows[k.r][k.c] : null;
            return st is not null;
        }
        /// <summary>Số dòng có kiểu / cột cuối có kiểu của dòng (−1 = không có).</summary>
        internal int RowCount => _rows.Count;
        internal int LastCol(int r) { if (r >= _rows.Count) return -1; var row = _rows[r]; var c = row.Length - 1; while (c >= 0 && row[c] is null) c--; return c; }
        public IEnumerator<KeyValuePair<(int r, int c), St>> GetEnumerator()
        {
            for (var r = 0; r < _rows.Count; r++) for (var c = 0; c < _rows[r].Length; c++) if (_rows[r][c] is { } s) yield return new((r, c), s);
        }
        System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();
    }

    public List<Sheet> Sheets = new();

    /// <summary>computeAutoColWidths(aoa, 8, 120): wch = max(8, min(120, ceil(dài × 1.15) + 3)); số đo theo toLocaleString en-US tối đa 2 số lẻ.</summary>
    public static double[] AutoWidths(List<object?[]> aoa, int min = 8, int max = 120)
    {
        var n = aoa.Count == 0 ? 0 : aoa.Max(r => r.Length);
        var w = new double[n];
        for (var c = 0; c < n; c++)
        {
            var len = 0;
            foreach (var row in aoa)
            {
                if (c >= row.Length) continue;
                var s = row[c] switch { null => "", string x => x, double d => JsText.En(d, 0, 2), int i => JsText.En(i, 0, 2), _ => row[c]!.ToString() ?? "" };
                len = Math.Max(len, JsLength(s));
            }
            w[c] = Math.Max(min, Math.Min(max, Math.Ceiling(len * 1.15) + 3));
        }
        return w;
    }

    /// <summary>String.length của JS (đếm theo UTF-16).</summary>
    public static int JsLength(string s) => s.Length;

    /// <summary>
    /// Ghi file .xlsx (1.440: ghi thẳng bằng <see cref="XlsxGhiThang"/> — nhanh ~6 lần, bộ nhớ ~½ so với ClosedXML, file y như cũ).
    /// Dựng xong trong bộ nhớ rồi mới ghi đè TẠI CHỖ (như <see cref="GhiDe.SaveInPlace"/>); hủy giữa chừng / lỗi → file cũ còn nguyên.
    /// </summary>
    public void Save(string path, CancellationToken ct = default)
    {
        using var ms = new MemoryStream();
        XlsxGhiThang.Write(this, ms, ct);
        ct.ThrowIfCancellationRequested();
        GhiDe.Write(path, ms.GetBuffer().AsSpan(0, (int)ms.Length));
    }

    /// <summary>Đường cũ (ClosedXML + <see cref="XlsxSoNguyen"/>) ghi ra file — giữ để đối chiếu trong test.</summary>
    internal void SaveClosedXml(string path)
    {
        using var wb = new XLWorkbook();
        foreach (var sh in Sheets) Write(wb, sh);
        wb.SaveInPlace(path);
    }

    public MemoryStream ToStream()
    {
        using var wb = new XLWorkbook();
        foreach (var sh in Sheets) Write(wb, sh);
        var ms = new MemoryStream(); XlsxSoNguyen.Apply(wb); wb.SaveAs(ms); ms.Position = 0; return ms;
    }

    private static void Write(XLWorkbook wb, Sheet sh)
    {
        var ws = wb.Worksheets.Add(SafeName(sh.Name));
        for (var r = 0; r < sh.Aoa.Count; r++)
        {
            var row = sh.Aoa[r];
            for (var c = 0; c < row.Length; c++)
            {
                var v = row[c];
                if (v is null) continue;
                var cell = ws.Cell(r + 1, c + 1);
                if (v is double d) cell.Value = d;
                else if (v is int i) cell.Value = i;
                else { var s = v.ToString() ?? ""; if (s.Length > 0) cell.Value = s; }
            }
        }
        // 1.428: kiểu ô áp theo KHỐI ô liền nhau cùng kiểu (mỗi cột) thay vì từng ô — ClosedXML đặt kiểu từng ô rất chậm
        // (file Tổng tồn 24.000 dòng mất ~10 s chỉ riêng bước này, chạy trên luồng giao diện → app «Not responding»).
        foreach (var (key, r1, r2, c) in StyleRuns(sh)) ApplyStyle(ws.Range(r1 + 1, c + 1, r2 + 1, c + 1).Style, key);
        foreach (var ((r, c), f) in sh.Formulas) ws.Cell(r + 1, c + 1).FormulaA1 = f;
        foreach (var (r1, c1, r2, c2) in sh.Merges) ws.Range(r1 + 1, c1 + 1, r2 + 1, c2 + 1).Merge();
        var widths = sh.Widths ?? AutoWidths(sh.Aoa);
        for (var c = 0; c < widths.Length; c++) ws.Column(c + 1).Width = widths[c] + 0.83203125 - 0.71062475; // ClosedXML tự cộng thêm ~0.71 khi ghi
        if (sh.FreezeRows > 0) ws.SheetView.FreezeRows(sh.FreezeRows);
        if (sh.AutoFilter is var (ar, ac1, ac2) && sh.Aoa.Count > ar)
            ws.Range(ar + 1, ac1 + 1, Math.Max(ar + 1, sh.Aoa.Count), ac2 + 1).SetAutoFilter();
        if (sh.FitToPage) { ws.PageSetup.PageOrientation = XLPageOrientation.Portrait; ws.PageSetup.FitToPages(1, 0); }
    }

    /// <summary>
    /// Các khối kiểu: mỗi cột, các dòng liền nhau có cùng kiểu gộp thành 1 khối (ô chữ bỏ định dạng số như khi áp từng ô; ô trống giữ).
    /// Ô có giá trị nào cũng y như áp từng ô (kiểm ở <c>XlsxOutKieuKhoiTests</c>).
    /// </summary>
    public static List<(St Style, int R1, int R2, int C)> StyleRuns(Sheet sh)
    {
        var runs = new List<(St, int, int, int)>();
        foreach (var col in sh.Styles.GroupBy(kv => kv.Key.c))
        {
            St? cur = null; int r1 = -1, prev = -2;
            foreach (var kv in col.OrderBy(kv => kv.Key.r))
            {
                var (r, c) = kv.Key;
                var val = r < sh.Aoa.Count && c < sh.Aoa[r].Length ? sh.Aoa[r][c] : null;
                // ô chữ không nhận định dạng số (như cũ); ô trống thì nhận — không đổi gì khi xem, khỏi cắt khối ở mỗi ô trống
                var st = kv.Value.NumFmt is not null && val is not (double or int or null) && !(val is string { Length: 0 }) ? kv.Value with { NumFmt = null } : kv.Value;
                if (cur is not null && r == prev + 1 && st == cur) { prev = r; continue; }
                if (cur is not null) runs.Add((cur, r1, prev, c));
                cur = st; r1 = prev = r;
            }
            if (cur is not null) runs.Add((cur, r1, prev, col.Key));
        }
        return runs;
    }

    private static void ApplyStyle(IXLStyle s, St st)
    {
        if (st.Font is not null) s.Font.FontName = st.Font;
        s.Font.FontSize = st.Size;
        s.Font.Bold = st.Bold;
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
        if (st.NumFmt is not null) s.NumberFormat.Format = st.NumFmt;
    }

    private static string SafeName(string s)
    {
        foreach (var ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) s = s.Replace(ch, ' ');
        return s.Length > 31 ? s[..31] : s.Length == 0 ? "Sheet1" : s;
    }

    /// <summary>Tên cột Excel (0 → A).</summary>
    public static string ColName(int c) { var s = ""; c++; while (c > 0) { var m = (c - 1) % 26; s = (char)('A' + m) + s; c = (c - 1) / 26; } return s; }
}
