using System.Globalization;
using System.IO.Compression;
using System.Text;
using KhoLanh.Core.Grid;
using St = KhoLanh.Core.TonKho.XlsxOut.St;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// 1.440 — GHI THẲNG file .xlsx từ <see cref="XlsxOut"/> (không qua ClosedXML). Người dùng: «kho xuất file báo cáo bị đứng máy khi sử dụng ở máy yếu».
/// Đo file Tổng tồn 24.000 dòng (9 sheet, 466k ô), 1 nhân CPU: ClosedXML ~10,8 s, cấp phát ~2,5 GB, đỉnh bộ nhớ ~550 MB (máy ít RAM phải dùng ổ đĩa
/// → cả máy đứng); ghi thẳng ~1,6 s (kể cả dựng bảng), ~320 MB cấp phát, đỉnh ~260 MB.
/// <para>Ra file Y NHƯ đường cũ (ClosedXML + <see cref="XlsxSoNguyen"/>): cùng giá trị, công thức, kiểu ô (font, màu, nền, căn lề, xuống dòng, viền,
/// định dạng số — kể cả luật số nguyên của <see cref="XlsxSoNguyen"/> tính thẳng trên mảng), độ rộng cột, cố định dòng, AutoFilter, gộp ô,
/// vừa trang. Kiểm từng ô ở <c>XlsxGhiThangTests</c> (so với <see cref="XlsxOut.ToStream"/> = đường ClosedXML cũ).</para>
/// </summary>
public static class XlsxGhiThang
{
    private const string Main = "http://schemas.openxmlformats.org/spreadsheetml/2006/main",
        RelNs = "http://schemas.openxmlformats.org/officeDocument/2006/relationships",
        PkgRel = "http://schemas.openxmlformats.org/package/2006/relationships",
        Xml = "<?xml version=\"1.0\" encoding=\"UTF-8\" standalone=\"yes\"?>";
    private static readonly UTF8Encoding Utf8 = new(false);

    /// <summary>Kiểu 1 ô trong file: kiểu của <see cref="XlsxOut"/> (null = ô không đặt kiểu) + định dạng số thật sự ghi.</summary>
    /// <param name="NoSides">cạnh viền bị bỏ (ô nằm trong vùng gộp — ClosedXML bỏ viền bên trong vùng): 1 trái · 2 phải · 4 trên · 8 dưới.</param>
    private readonly record struct XfKey(St? St, string? NumFmt, byte NoSides = 0, bool NlWrap = false);

    /// <summary>Dựng toàn bộ file vào <paramref name="output"/>. Hủy (<paramref name="ct"/>) được kiểm giữa các dòng.</summary>
    public static void Write(XlsxOut x, Stream output, CancellationToken ct = default)
    {
        var names = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
        var sheetNames = x.Sheets.Select(s => SafeName(s.Name)).ToList();
        foreach (var n in sheetNames) if (!names.Add(n)) throw new ArgumentException($"A worksheet with the same name ({n}) has already been added.");

        var xfs = new Dictionary<XfKey, int>();
        var sst = new Dictionary<string, int>(StringComparer.Ordinal); var sstList = new List<string>();
        var filters = new List<(int I, string Ref)>();
        using var zip = new ZipArchive(output, ZipArchiveMode.Create, true, Utf8);
        for (var si = 0; si < x.Sheets.Count; si++)
        {
            ct.ThrowIfCancellationRequested();
            using var w = Entry(zip, $"xl/worksheets/sheet{si + 1}.xml");
            var sh = x.Sheets[si];
            WriteSheet(w, sh, xfs, sst, sstList, ct);
            if (sh.AutoFilter is not null && sh.Aoa.Count > sh.AutoFilter.Value.r) filters.Add((si, FilterRef(sh)));
            sh.Nha();   // 1.469: ghi xong sheet nào bỏ khỏi bộ nhớ sheet đó
        }
        using (var w = Entry(zip, "xl/sharedStrings.xml"))
        {
            w.Write(Xml); w.Write($"<sst xmlns=\"{Main}\" count=\"{sstList.Count}\" uniqueCount=\"{sstList.Count}\">");
            foreach (var s in sstList) { w.Write("<si><t xml:space=\"preserve\">"); Esc(w, s); w.Write("</t></si>"); }
            w.Write("</sst>");
        }
        using (var w = Entry(zip, "xl/styles.xml")) WriteStyles(w, xfs);

        var wb = new StringBuilder(Xml).Append($"<workbook xmlns=\"{Main}\" xmlns:r=\"{RelNs}\"><bookViews><workbookView/></bookViews><sheets>");
        for (var i = 0; i < sheetNames.Count; i++) wb.Append($"<sheet name=\"{Attr(sheetNames[i])}\" sheetId=\"{i + 1}\" r:id=\"rId{i + 1}\"/>");
        wb.Append("</sheets>");
        if (filters.Count > 0)
        {
            wb.Append("<definedNames>");
            foreach (var (i, fr) in filters)
                wb.Append($"<definedName name=\"_xlnm._FilterDatabase\" localSheetId=\"{i}\" hidden=\"1\">{Attr("'" + sheetNames[i].Replace("'", "''") + "'!" + Abs(fr))}</definedName>");
            wb.Append("</definedNames>");
        }
        wb.Append("<calcPr calcId=\"191029\" fullCalcOnLoad=\"1\"/></workbook>");
        Text(zip, "xl/workbook.xml", wb.ToString());

        var rels = new StringBuilder(Xml).Append($"<Relationships xmlns=\"{PkgRel}\">");
        for (var i = 0; i < x.Sheets.Count; i++) rels.Append($"<Relationship Id=\"rId{i + 1}\" Type=\"{RelNs}/worksheet\" Target=\"worksheets/sheet{i + 1}.xml\"/>");
        rels.Append($"<Relationship Id=\"rId{x.Sheets.Count + 1}\" Type=\"{RelNs}/styles\" Target=\"styles.xml\"/>");
        rels.Append($"<Relationship Id=\"rId{x.Sheets.Count + 2}\" Type=\"{RelNs}/sharedStrings\" Target=\"sharedStrings.xml\"/></Relationships>");
        Text(zip, "xl/_rels/workbook.xml.rels", rels.ToString());
        Text(zip, "_rels/.rels", $"{Xml}<Relationships xmlns=\"{PkgRel}\"><Relationship Id=\"rId1\" Type=\"{RelNs}/officeDocument\" Target=\"xl/workbook.xml\"/></Relationships>");
        var ctx = new StringBuilder(Xml).Append("<Types xmlns=\"http://schemas.openxmlformats.org/package/2006/content-types\">")
            .Append("<Default Extension=\"rels\" ContentType=\"application/vnd.openxmlformats-package.relationships+xml\"/><Default Extension=\"xml\" ContentType=\"application/xml\"/>")
            .Append("<Override PartName=\"/xl/workbook.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sheet.main+xml\"/>")
            .Append("<Override PartName=\"/xl/styles.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.styles+xml\"/>")
            .Append("<Override PartName=\"/xl/sharedStrings.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.sharedStrings+xml\"/>");
        for (var i = 0; i < x.Sheets.Count; i++) ctx.Append($"<Override PartName=\"/xl/worksheets/sheet{i + 1}.xml\" ContentType=\"application/vnd.openxmlformats-officedocument.spreadsheetml.worksheet+xml\"/>");
        Text(zip, "[Content_Types].xml", ctx.Append("</Types>").ToString());
    }

    // ------------------------------------------------------------------ 1 sheet

    private static void WriteSheet(StreamWriter w, XlsxOut.Sheet sh, Dictionary<XfKey, int> xfs, Dictionary<string, int> sst, List<string> sstList, CancellationToken ct)
    {
        var intCells = SoNguyenO(sh);
        // ô có kiểu / công thức nằm ngoài độ dài dòng của Aoa (vd ô trống chỉ có kiểu)
        var extra = new Dictionary<int, int>();
        void Ext(int r, int c) { var len = r < sh.Aoa.Count ? sh.Aoa[r].Length : 0; if (c >= len && (!extra.TryGetValue(r, out var m) || m < c)) extra[r] = c; }
        for (var r = 0; r < sh.Styles.RowCount; r++) if (sh.Styles.LastCol(r) is >= 0 and var lc) Ext(r, lc);
        foreach (var k in sh.Formulas.Keys) Ext(k.r, k.c);
        var merged = MergeMap(sh);
        foreach (var k in merged.Keys) Ext(k.r, k.c);
        var lastRow = Math.Max(sh.Aoa.Count - 1, extra.Count == 0 ? -1 : extra.Keys.Max());

        w.Write(Xml); w.Write($"<worksheet xmlns=\"{Main}\" xmlns:r=\"{RelNs}\">");
        if (sh.FitToPage) w.Write("<sheetPr><pageSetUpPr fitToPage=\"1\"/></sheetPr>");
        w.Write("<sheetViews><sheetView workbookViewId=\"0\">");
        if (sh.FreezeRows > 0) w.Write($"<pane ySplit=\"{sh.FreezeRows}\" topLeftCell=\"A{sh.FreezeRows + 1}\" activePane=\"bottomLeft\" state=\"frozen\"/><selection pane=\"bottomLeft\"/>");
        w.Write("</sheetView></sheetViews><sheetFormatPr defaultRowHeight=\"15\"/>");
        var widths = sh.Widths ?? XlsxOut.AutoWidths(sh.Aoa);
        if (widths.Length > 0)
        {
            w.Write("<cols>");
            // ClosedXML cộng ~0.71 khi ghi (XlsxOut cũ đặt Width = w + 0.832 - 0.711) → trong file là w + 0.83203125
            for (var c = 0; c < widths.Length; c++) w.Write($"<col min=\"{c + 1}\" max=\"{c + 1}\" width=\"{Num(Math.Round(widths[c] + 0.83203125, 6))}\" customWidth=\"1\"/>");
            w.Write("</cols>");
        }
        w.Write("<sheetData>");
        var colNames = new List<string>();
        string Col(int c) { while (colNames.Count <= c) colNames.Add(XlsxOut.ColName(colNames.Count)); return colNames[c]; }
        // các ô liền trên cùng cột thường cùng kiểu → nhớ số hiệu kiểu gần nhất của mỗi cột, khỏi tạo + băm khóa cho từng ô
        var nho = new List<(St? St, string? Fmt, byte No, bool Nl, int S)>();
        int KieuSo(int c, St? st, string? fmt, byte no, bool nl)
        {
            while (nho.Count <= c) nho.Add((null, null, 0, false, 0));
            var k = nho[c];
            if (ReferenceEquals(k.St, st) && k.Fmt == fmt && k.No == no && k.Nl == nl) return k.S;
            var gon = nl && st is not null ? st with { Wrap = true, NumFmt = null } : st is null ? null : st with { NumFmt = null };
            var s = st is null && fmt is null && !nl ? 0 : Xf(xfs, new XfKey(gon, fmt, st is { Border: true } ? no : (byte)0, nl && st is null));
            nho[c] = (st, fmt, no, nl, s); return s;
        }
        for (var r = 0; r <= lastRow; r++)
        {
            if ((r & 511) == 0) ct.ThrowIfCancellationRequested();
            var row = r < sh.Aoa.Count ? sh.Aoa[r] : Array.Empty<object?>();
            var last = Math.Max(row.Length - 1, extra.TryGetValue(r, out var e) ? e : -1);
            var opened = false;
            for (var c = 0; c <= last; c++)
            {
                var v = c < row.Length ? row[c] : null;
                sh.Styles.TryGetValue((r, c), out var st);
                sh.Formulas.TryGetValue((r, c), out var f);
                // như XlsxOut.StyleRuns: ô chữ không nhận định dạng số
                var fmt = EffFmt(st, v);
                byte no = 0; var inMerge = merged.TryGetValue((r, c), out var m);
                if (inMerge)
                {
                    // ClosedXML Range.Merge(): ô khác ô đầu mất giá trị, nhận kiểu ô đầu (trừ viền: giữ viền riêng); viền bên trong vùng gộp bị bỏ
                    if ((r, c) != (m.r1, m.c1))
                    {
                        v = null; f = null;
                        sh.Styles.TryGetValue((m.r1, m.c1), out var st0);
                        fmt = EffFmt(st0, V(sh, m.r1, m.c1));
                        st = st0 is null ? null : st0 with { Border = st is { Border: true }, TopMedium = st?.TopMedium ?? false };
                    }
                    no = (byte)((c > m.c1 ? 1 : 0) | (c < m.c2 ? 2 : 0) | (r > m.r1 ? 4 : 0) | (r < m.r2 ? 8 : 0));
                }
                var isNum = v is double or int; var text = TextOf(v); var isText = text is not null;
                if (!isNum && !isText && st is null && f is null && !inMerge) continue;
                if (!opened) { w.Write("<row r=\""); w.Write(r + 1); w.Write("\">"); opened = true; }
                if (intCells.TryGetValue(r, out var ic) && ic.Contains(c)) fmt = XlsxSoNguyen.IntFmt;
                // ClosedXML tự bật «xuống dòng» cho ô chữ có ký tự xuống dòng
                var nl = isText && f is null && text!.Contains('\n');
                var s = KieuSo(c, st, fmt, no, nl);
                w.Write("<c r=\""); w.Write(Col(c)); w.Write(r + 1); w.Write('"');
                if (s > 0) { w.Write(" s=\""); w.Write(s); w.Write('"'); }
                if (f is not null) { w.Write("><f>"); Esc(w, f); w.Write("</f></c>"); }
                else if (isNum)
                {
                    var d = v is int i ? i : (double)v!;
                    if (double.IsFinite(d)) { w.Write("><v>"); w.Write(Num(d)); w.Write("</v></c>"); }
                    else { w.Write(" t=\"e\"><v>#NUM!</v></c>"); }
                }
                else if (isText)
                {
                    var t = text!;
                    if (!sst.TryGetValue(t, out var k)) { k = sstList.Count; sst[t] = k; sstList.Add(t); }
                    w.Write(" t=\"s\"><v>"); w.Write(k); w.Write("</v></c>");
                }
                else w.Write("/>");
            }
            if (opened) w.Write("</row>");
        }
        w.Write("</sheetData>");
        if (sh.AutoFilter is not null && sh.Aoa.Count > sh.AutoFilter.Value.r) w.Write($"<autoFilter ref=\"{FilterRef(sh)}\"/>");
        if (sh.Merges.Count > 0)
        {
            w.Write($"<mergeCells count=\"{sh.Merges.Count}\">");
            foreach (var (r1, c1, r2, c2) in sh.Merges) w.Write($"<mergeCell ref=\"{Col(c1)}{r1 + 1}:{Col(c2)}{r2 + 1}\"/>");
            w.Write("</mergeCells>");
        }
        w.Write("<pageMargins left=\"0.7\" right=\"0.7\" top=\"0.75\" bottom=\"0.75\" header=\"0.3\" footer=\"0.3\"/>");
        if (sh.FitToPage) w.Write("<pageSetup orientation=\"portrait\" fitToWidth=\"1\" fitToHeight=\"0\"/>");
        w.Write("</worksheet>");
    }

    private static object? V(XlsxOut.Sheet sh, int r, int c) => r < sh.Aoa.Count && c < sh.Aoa[r].Length ? sh.Aoa[r][c] : null;
    private static string? EffFmt(St? st, object? v) => st?.NumFmt is not null && v is not (double or int or null) && !(v is string { Length: 0 }) ? null : st?.NumFmt;

    /// <summary>Ô thuộc vùng gộp → vùng đó.</summary>
    private static Dictionary<(int r, int c), (int r1, int c1, int r2, int c2)> MergeMap(XlsxOut.Sheet sh)
    {
        var m = new Dictionary<(int, int), (int, int, int, int)>();
        foreach (var g in sh.Merges)
            for (var r = g.r1; r <= g.r2; r++) for (var c = g.c1; c <= g.c2; c++) m[(r, c)] = g;
        return m;
    }

    private static string FilterRef(XlsxOut.Sheet sh)
    {
        var (ar, c1, c2) = sh.AutoFilter!.Value;
        return $"{XlsxOut.ColName(c1)}{ar + 1}:{XlsxOut.ColName(c2)}{Math.Max(ar + 1, sh.Aoa.Count)}";
    }
    private static string Abs(string a1Range) =>
        string.Join(":", a1Range.Split(':').Select(p => { var i = 0; while (i < p.Length && char.IsLetter(p[i])) i++; return "$" + p[..i] + "$" + p[i..]; }));

    // ------------------------------------------------------------------ luật số nguyên (= XlsxSoNguyen.Apply trên ClosedXML)

    /// <summary>
    /// Ô số nhận định dạng số nguyên <c>#,##0</c> — cùng luật với <see cref="XlsxSoNguyen.Apply(ClosedXML.Excel.IXLWorksheet)"/>: dòng tiêu đề = dòng mà mọi ô
    /// có nội dung đều là chữ (không công thức); cột loại «số lượng» theo tiêu đề gần nhất phía trên (chưa có thì tiêu đề gần nhất phía dưới);
    /// chỉ đổi ô số / công thức đang để định dạng chung hoặc định dạng có phần lẻ.
    /// </summary>
    internal static HashSet<(int r, int c)> SoNguyenCells(XlsxOut.Sheet sh) => SoNguyenO(sh).SelectMany(kv => kv.Value.Select(c => (kv.Key, c))).ToHashSet();

    private static Dictionary<int, List<int>> SoNguyenO(XlsxOut.Sheet sh)
    {
        // các ô "có nội dung" theo từng dòng (giá trị khác rỗng hoặc công thức), xếp theo cột
        var merged = MergeMap(sh);
        bool Gone(int r, int c) => merged.TryGetValue((r, c), out var g) && (r, c) != (g.r1, g.c1);   // ô gộp (không phải ô đầu) mất giá trị
        var used = new SortedDictionary<int, List<int>>();
        for (var r = 0; r < sh.Aoa.Count; r++)
        {
            var row = sh.Aoa[r];
            for (var c = 0; c < row.Length; c++) if (row[c] is double or int || TextOf(row[c]) is not null) Add(r, c);
        }
        foreach (var (r, c) in sh.Formulas.Keys) if (!(r < sh.Aoa.Count && c < sh.Aoa[r].Length && (sh.Aoa[r][c] is double or int || TextOf(sh.Aoa[r][c]) is not null))) Add(r, c);
        void Add(int r, int c) { if (Gone(r, c)) return; if (!used.TryGetValue(r, out var l)) used[r] = l = new(); l.Add(c); }

        object? V(int r, int c) => XlsxGhiThang.V(sh, r, c);
        var rows = used.Select(kv => (R: kv.Key, Cells: kv.Value.Distinct().OrderBy(c => c).ToList())).ToList();
        var heads = new Dictionary<int, Dictionary<int, NumFmt.Cls>>();
        for (var i = 0; i < rows.Count; i++)
        {
            var (r, cells) = rows[i];
            if (!cells.All(c => !sh.Formulas.ContainsKey((r, c)) && TextOf(V(r, c)) is not null)) continue;
            var named = cells.Where(c => TextOf(V(r, c))!.Trim().Length > 0).ToList();
            var k = NumFmt.ClassesOf(named.Select(c => TextOf(V(r, c))).ToList());
            heads[i] = named.Select((c, j) => (c, k[j])).ToDictionary(t => t.c, t => t.Item2);
        }
        var headIdx = heads.Keys.OrderBy(x => x).ToList();
        var res = new Dictionary<int, List<int>>();
        var cls = new Dictionary<int, NumFmt.Cls>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (heads.TryGetValue(i, out var h)) { foreach (var kv in h) cls[kv.Key] = kv.Value; continue; }
            var (r, cells) = rows[i];
            foreach (var c in cells)
            {
                if (!cls.TryGetValue(c, out var k)) k = Below(i, c);
                if (k != NumFmt.Cls.Count) continue;
                var v = V(r, c); var hasF = sh.Formulas.ContainsKey((r, c));
                if (!hasF && v is not (double or int)) continue;
                sh.Styles.TryGetValue((r, c), out var st);
                var f = EffFmt(st, v);
                if (f is { Length: > 0 } && (!f.Contains('.') || f.Contains('%') || f.Contains('_') || f.Contains('"'))) continue;
                if (!res.TryGetValue(r, out var l)) res[r] = l = new(4);
                l.Add(c);
            }
        }
        return res;

        NumFmt.Cls Below(int i, int c)
        {
            foreach (var hi in headIdx) if (hi > i && heads[hi].TryGetValue(c, out var k)) return k;
            return NumFmt.Cls.None;
        }
    }

    // ------------------------------------------------------------------ kiểu

    private static int Xf(Dictionary<XfKey, int> xfs, XfKey k)
    {
        if (!xfs.TryGetValue(k, out var i)) { i = xfs.Count + 1; xfs[k] = i; }
        return i;
    }

    private static string Argb(string hex) { var h = hex.TrimStart('#').ToUpperInvariant(); return h.Length == 6 ? "FF" + h : h; }

    private static void WriteStyles(StreamWriter w, Dictionary<XfKey, int> xfs)
    {
        var fonts = new List<string> { "<font><sz val=\"11\"/><color rgb=\"FF000000\"/><name val=\"Calibri\"/><family val=\"2\"/></font>" };
        var fontIdx = new Dictionary<string, int> { [fonts[0]] = 0 };
        var fills = new List<string> { "<fill><patternFill patternType=\"none\"/></fill>", "<fill><patternFill patternType=\"gray125\"/></fill>" };
        var fillIdx = new Dictionary<string, int>();
        var fmts = new Dictionary<string, int>();
        var borders = new List<string> { "<border><left/><right/><top/><bottom/><diagonal/></border>" }; var borderIdx = new Dictionary<string, int>();
        var cellXfs = new StringBuilder("<xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\"/>");
        foreach (var (k, _) in xfs.OrderBy(kv => kv.Value))
        {
            var nf = 0;
            if (k.NumFmt is { } f && !fmts.TryGetValue(f, out nf)) { nf = 164 + fmts.Count; fmts[f] = nf; }
            if (k.St is not { } st)
            {
                cellXfs.Append($"<xf numFmtId=\"{nf}\" fontId=\"0\" fillId=\"0\" borderId=\"0\" xfId=\"0\" applyNumberFormat=\"1\"");
                cellXfs.Append(k.NlWrap ? " applyAlignment=\"1\"><alignment wrapText=\"1\"/></xf>" : "/>");
                continue;
            }
            var font = $"<font>{(st.Bold ? "<b/>" : "")}<sz val=\"{Num(st.Size)}\"/><color rgb=\"{(st.Color is null ? "FF000000" : Argb(st.Color))}\"/><name val=\"{Attr(st.Font ?? "Calibri")}\"/><family val=\"2\"/></font>";
            if (!fontIdx.TryGetValue(font, out var fi)) { fi = fonts.Count; fonts.Add(font); fontIdx[font] = fi; }
            var fl = 0;
            if (st.Fill is not null)
            {
                var fill = $"<fill><patternFill patternType=\"solid\"><fgColor rgb=\"{Argb(st.Fill)}\"/><bgColor indexed=\"64\"/></patternFill></fill>";
                if (!fillIdx.TryGetValue(fill, out fl)) { fl = fills.Count; fills.Add(fill); fillIdx[fill] = fl; }
            }
            var b = 0;
            if (st.Border)
            {
                var bx = BorderXml(st.TopMedium, k.NoSides);
                if (!borderIdx.TryGetValue(bx, out b)) { b = borders.Count; borders.Add(bx); borderIdx[bx] = b; }
            }
            var h = st.HAlign switch { "center" => "center", "right" => "right", _ => "left" };
            cellXfs.Append($"<xf numFmtId=\"{nf}\" fontId=\"{fi}\" fillId=\"{fl}\" borderId=\"{b}\" xfId=\"0\" applyNumberFormat=\"1\" applyFont=\"1\" applyFill=\"1\" applyBorder=\"1\" applyAlignment=\"1\">");
            cellXfs.Append($"<alignment horizontal=\"{h}\" vertical=\"center\"{(st.Wrap ? " wrapText=\"1\"" : "")}/></xf>");
        }
        w.Write(Xml); w.Write($"<styleSheet xmlns=\"{Main}\">");
        if (fmts.Count > 0) { w.Write($"<numFmts count=\"{fmts.Count}\">"); foreach (var (f, id) in fmts) w.Write($"<numFmt numFmtId=\"{id}\" formatCode=\"{Attr(f)}\"/>"); w.Write("</numFmts>"); }
        w.Write($"<fonts count=\"{fonts.Count}\">{string.Concat(fonts)}</fonts>");
        w.Write($"<fills count=\"{fills.Count}\">{string.Concat(fills)}</fills>");
        w.Write($"<borders count=\"{borders.Count}\">{string.Concat(borders)}</borders>");
        w.Write("<cellStyleXfs count=\"1\"><xf numFmtId=\"0\" fontId=\"0\" fillId=\"0\" borderId=\"0\"/></cellStyleXfs>");
        w.Write($"<cellXfs count=\"{xfs.Count + 1}\">{cellXfs}</cellXfs>");
        w.Write("<cellStyles count=\"1\"><cellStyle name=\"Normal\" xfId=\"0\" builtinId=\"0\"/></cellStyles></styleSheet>");
    }

    private static string BorderXml(bool topMedium, byte no)
    {
        static string Side(string tag, string? style) => style is null ? $"<{tag}/>" : $"<{tag} style=\"{style}\"><color rgb=\"FF000000\"/></{tag}>";
        return "<border>" + Side("left", (no & 1) != 0 ? null : "thin") + Side("right", (no & 2) != 0 ? null : "thin")
            + Side("top", (no & 4) != 0 ? null : topMedium ? "medium" : "thin") + Side("bottom", (no & 8) != 0 ? null : "thin") + "<diagonal/></border>";
    }

    // ------------------------------------------------------------------ tiện ích

    private static StreamWriter Entry(ZipArchive zip, string name) => new(zip.CreateEntry(name, CompressionLevel.Fastest).Open(), Utf8, 1 << 16);
    private static void Text(ZipArchive zip, string name, string text) { using var w = Entry(zip, name); w.Write(text); }

    /// <summary>Chữ của 1 ô như XlsxOut cũ ghi (giá trị không phải số → ToString; rỗng = ô trống); số → null.</summary>
    private static string? TextOf(object? v) => v switch { null or double or int => null, string s => s.Length > 0 ? s : null, _ => v.ToString() is { Length: > 0 } t ? t : null };

    /// <summary>Số ghi 15 chữ số có nghĩa như ClosedXML / Excel (179024.65000000002 → 179024.65).</summary>
    private static string Num(double d) => d.ToString("G15", CultureInfo.InvariantCulture);

    /// <summary>Tên sheet hợp lệ — như XlsxOut cũ (bỏ ký tự cấm, ≤ 31 ký tự, rỗng → Sheet1).</summary>
    internal static string SafeName(string s)
    {
        foreach (var ch in new[] { ':', '\\', '/', '?', '*', '[', ']' }) s = s.Replace(ch, ' ');
        return s.Length > 31 ? s[..31] : s.Length == 0 ? "Sheet1" : s;
    }

    private static string Attr(string s) { var sb = new StringWriter(); Esc(sb, s, true); return sb.ToString(); }

    /// <summary>Thoát ký tự XML; ký tự điều khiển không hợp lệ trong XML ghi dạng _xHHHH_ (như Excel / OpenXML), nửa cặp surrogate lẻ → U+FFFD.</summary>
    private static void Esc(TextWriter w, string s, bool attr = false)
    {
        var start = 0;
        for (var i = 0; i < s.Length; i++)
        {
            var ch = s[i];
            string? rep = ch switch
            {
                '&' => "&amp;", '<' => "&lt;", '>' => "&gt;",
                '"' when attr => "&quot;",
                '\n' when attr => "&#10;", '\r' when attr => "&#13;", '\t' when attr => "&#9;",
                _ when ch < 0x20 && ch is not ('\t' or '\n' or '\r') => $"_x{(int)ch:X4}_",
                _ when char.IsHighSurrogate(ch) => i + 1 < s.Length && char.IsLowSurrogate(s[i + 1]) ? null : "�",
                _ when char.IsLowSurrogate(ch) => i > 0 && char.IsHighSurrogate(s[i - 1]) ? null : "�",
                '￾' or '￿' => "�",
                _ => null,
            };
            if (rep is null) continue;
            if (i > start) w.Write(s.AsSpan(start, i - start));
            w.Write(rep); start = i + 1;
        }
        if (start < s.Length) w.Write(s.AsSpan(start));
    }
}
