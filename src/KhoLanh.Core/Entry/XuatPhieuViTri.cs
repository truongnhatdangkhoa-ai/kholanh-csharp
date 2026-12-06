using System.Globalization;
using ClosedXML.Excel;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;

namespace KhoLanh.Core.Entry;

/// <summary>1.334: «Xuất tách theo Kho / Khu / Dãy» ra file THEO MẪU «Phiếu in vị trí» của Sơ đồ kho (mỗi dãy 1 sheet: Vị trí · Mã hàng rút gọn · Tr.lượng · Số lượng · Tổng VT · Kiểm kê · Ghi chú),
/// cột Số lượng = SỐ LƯỢNG CÒN LẠI; đủ vị trí theo Sơ đồ kho (vị trí trống vẫn có dòng), chỉ trong phạm vi các vị trí truyền vào.</summary>
public static class XuatPhieuViTri
{
    public sealed class Line { public string Code = "", Ma = "", Tl = ""; public double Sl; public bool HasSl; public bool Empty; public string Key = ""; }
    public sealed class Page { public string Kho = "", Khu = "", Title = "", Name = ""; public int D; public List<Line> Lines = new(); }

    private static bool TryNum(string s, out double d) => double.TryParse((s ?? "").Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);

    /// <summary>Số lượng còn lại của 1 dòng: cột «Số lượng còn lại» nếu có; không thì Số lượng − SL xuất; không thì Số lượng.</summary>
    public static double Remaining(string[] r, Dictionary<string, int> C, out bool has)
    {
        string Cell(string f) { var i = C.GetValueOrDefault(f, -1); return i >= 0 && i < r.Length ? (r[i] ?? "").Trim() : ""; }
        has = true;
        if (Cell("sc").Length > 0 && TryNum(Cell("sc"), out var sc)) return sc;
        if (TryNum(Cell("sk"), out var sk)) { var x = TryNum(Cell("xs"), out var xs) ? xs : 0; return Math.Max(0, sk - x); }
        has = false; return 0;
    }

    public static List<Page> Build(IReadOnlyList<GridColumn> cols, IEnumerable<string[]> rows, IEnumerable<string> diagramCodes, XuatTheoSoDo.Options o, Func<string, string, (string Tag, string Kg)>? partsOf = null)
    {
        var C = KiemKeCore.PageCols(cols.Select(c => c.Header));
        int vt = C.GetValueOrDefault("vt", -1), ma = C.GetValueOrDefault("ma", -1), tl = C.GetValueOrDefault("tl", -1), ten = C.GetValueOrDefault("ten", -1);
        var size = -1; for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header) == "size") { size = i; break; }
        string Cell(string[] r, int i) => i >= 0 && i < r.Length ? r[i] ?? "" : "";
        var diagram = diagramCodes.Select(SoDoCore.Parse).Where(p => p is not null && !p!.Z).Select(p => p!)
            .OrderBy(p => p.Kho, StringComparer.Ordinal).ThenBy(p => p.Khu, StringComparer.Ordinal).ThenBy(p => p.D).ThenBy(p => p.T).ThenBy(p => p.K).ToList();
        var pages = new Dictionary<(string, string, int), (List<string> Order, Dictionary<string, List<string[]>> Pos)>();
        (List<string> Order, Dictionary<string, List<string[]>> Pos) Slot(SoDoCore.VtParts p)
        {
            var k = (p.Kho, p.Khu, p.D);
            if (!pages.TryGetValue(k, out var s)) pages[k] = s = (new List<string>(), new Dictionary<string, List<string[]>>());
            return s;
        }
        foreach (var p in diagram) { var s = Slot(p); s.Order.Add(p.Code); s.Pos[p.Code] = new(); }
        var khac = new List<string[]>();
        foreach (var r in rows)
        {
            var p = vt >= 0 ? SoDoCore.Parse(Cell(r, vt)) : null;
            if (p is null || p.Z) { khac.Add(r); continue; }
            var s = Slot(p);
            if (s.Pos.TryGetValue(p.Code, out var l)) l.Add(r); else { s.Order.Add(p.Code); s.Pos[p.Code] = new() { r }; }
        }
        Line ToLine(string code, string[] r)
        {
            var m = Cell(r, ma); var t = ten >= 0 ? Cell(r, ten) : "";
            var (tag, kg) = partsOf?.Invoke(m, t) ?? ("", "");
            var tlText = kg.Length > 0 ? kg : (Cell(r, tl).Trim() is { Length: > 0 } x ? x + (TryNum(x, out _) ? " kg" : "") : "");
            var sl = Remaining(r, C, out var has);
            if (m.Trim().Length == 0 && (!has || sl == 0)) return new Line { Code = code, Empty = true };   // 1.336: dòng chỉ có vị trí (không mã, không số lượng) = vị trí trống, không ghi «0»
            var shown = tag.Length > 0 ? tag : m;
            return new Line { Code = code, Ma = shown, Tl = tlText, Sl = sl, HasSl = has, Key = (o.GopMa ? shown : m + "|" + Cell(r, size)) + "|" + tlText };
        }
        List<Line> Group(string code, List<string[]> g)
        {
            if (g.Count == 0) return new() { new Line { Code = code, Empty = true } };
            var res = g.Select(r => ToLine(code, r)).ToList();
            if (!o.GopSize && !o.GopMa) return res;
            var outL = new List<Line>(); var idx = new Dictionary<string, Line>();
            foreach (var x in res)
            {
                if (x.Ma.Length == 0) { outL.Add(x); continue; }
                if (idx.TryGetValue(x.Key, out var f)) { f.Sl += x.Sl; f.HasSl |= x.HasSl; } else { idx[x.Key] = x; outL.Add(x); }
            }
            return outL;
        }
        var result = new List<Page>();
        foreach (var kv in pages.OrderBy(k => k.Key.Item1, StringComparer.Ordinal).ThenBy(k => k.Key.Item2, StringComparer.Ordinal).ThenBy(k => k.Key.Item3))
        {
            var pg = new Page { Kho = kv.Key.Item1, Khu = kv.Key.Item2, D = kv.Key.Item3 };
            pg.Title = $"PHIẾU IN VỊ TRÍ — {SoDoCore.KhoLabel(pg.Kho)} · Khu {pg.Khu} · Dãy {SoDoCore.Two(pg.D)}";
            foreach (var code in kv.Value.Order) pg.Lines.AddRange(Group(code, kv.Value.Pos[code]));
            result.Add(pg);
        }
        if (khac.Count > 0)
        {
            var pg = new Page { Title = "PHIẾU IN VỊ TRÍ — Chưa có vị trí / sai dạng", Name = "Chua co vi tri" };
            foreach (var r in khac) pg.Lines.Add(ToLine(Cell(r, vt), r));
            result.Add(pg);
        }
        var one = result.Where(p => p.Name.Length == 0).Select(p => (p.Kho, p.Khu)).Distinct().Count() <= 1;
        foreach (var p in result.Where(p => p.Name.Length == 0)) p.Name = (one ? "" : $"{SoDoCore.KhoLabel(p.Kho)} {p.Khu} ") + "Day " + SoDoCore.Two(p.D);
        return result;
    }

    public static void Write(string path, IReadOnlyList<Page> pages, Action<XLWorkbook>? more = null)
    {
        using var wb = new XLWorkbook();
        var used = new HashSet<string>();
        var ngay = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        foreach (var pg in pages)
        {
            var nm = pg.Name.Length > 31 ? pg.Name[..31] : pg.Name; var i = 2; while (!used.Add(nm.ToLowerInvariant())) nm = pg.Name + " " + i++;
            var ws = wb.AddWorksheet(nm);
            ws.Style.Font.FontName = "Times New Roman"; ws.Style.Font.FontSize = 15;
            const int nc = 7;
            ws.Cell(1, 1).Value = pg.Title; ws.Range(1, 1, 1, nc).Merge(); ws.Cell(1, 1).Style.Font.Bold = true; ws.Row(1).Height = 24;
            ws.Cell(2, 1).Value = "Ngày: " + ngay + " · Số lượng = còn lại"; ws.Range(2, 1, 2, nc).Merge(); ws.Row(2).Height = 21;
            var head = new[] { "Vị trí", "Mã hàng", "Tr.lượng", "Số lượng", "", "Kiểm kê", "Ghi chú" };
            for (var c = 0; c < nc; c++) { var h = ws.Cell(3, c + 1); h.Value = head[c]; h.Style.Font.Bold = true; h.Style.Fill.BackgroundColor = XLColor.FromHtml("#E8E8E8"); h.Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Center; }
            ws.Row(3).Height = 24;
            var r = 4;
            foreach (var x in pg.Lines)
            {
                ws.Cell(r, 1).SetValue(x.Code); ws.Cell(r, 2).SetValue(x.Ma); ws.Cell(r, 3).SetValue(x.Tl);
                if (x.HasSl) { var c = ws.Cell(r, 4); c.SetValue(x.Sl); c.Style.NumberFormat.Format = "#,##0.##"; }
                ws.Row(r).Height = 26; r++;
            }
            for (var s0 = 0; s0 < pg.Lines.Count;)   // Tổng VT: gộp ô các dòng liền nhau cùng vị trí (≥ 2 dòng có hàng)
            {
                var e0 = s0; while (e0 + 1 < pg.Lines.Count && pg.Lines[e0 + 1].Code == pg.Lines[s0].Code) e0++;
                if (e0 > s0)
                {
                    var cell = ws.Cell(4 + s0, 5); cell.SetValue(pg.Lines.Skip(s0).Take(e0 - s0 + 1).Sum(l => l.Sl)); cell.Style.NumberFormat.Format = "#,##0.##"; cell.Style.Font.Bold = true;
                    ws.Range(4 + s0, 5, 4 + e0, 5).Merge();
                }
                s0 = e0 + 1;
            }
            var last = Math.Max(3, r - 1);
            for (var q = 0; q < pg.Lines.Count; q++) if (SoDoCore.TangShade(pg.Lines[q].Code)) ws.Range(4 + q, 1, 4 + q, nc).Style.Fill.BackgroundColor = XLColor.FromHtml(SoDoCore.TangShadeHex);   // 1.348
            var tbl = ws.Range(3, 1, last, nc);
            tbl.Style.Border.OutsideBorder = XLBorderStyleValues.Thin; tbl.Style.Border.InsideBorder = XLBorderStyleValues.Thin;
            ws.Range(4, 3, last, 5).Style.Alignment.Horizontal = XLAlignmentHorizontalValues.Right;
            ws.Range(4, 1, last, nc).Style.Alignment.Vertical = XLAlignmentVerticalValues.Center;
            ws.Columns(1, 4).AdjustToContents(3, last); foreach (var col in ws.Columns(1, 4)) col.Width = Math.Max(col.Width * 1.1, 10);
            ws.Column(5).Width = 7; ws.Column(6).Width = 16; ws.Column(7).Width = 24;
            ws.SheetView.FreezeRows(3);
            ws.PageSetup.PaperSize = XLPaperSize.A4Paper; ws.PageSetup.PageOrientation = XLPageOrientation.Portrait; ws.PageSetup.FitToPages(1, 0);
            ws.PageSetup.Margins.Left = 0.4; ws.PageSetup.Margins.Right = 0.4; ws.PageSetup.Margins.Top = 0.5; ws.PageSetup.Margins.Bottom = 0.6;
            ws.PageSetup.SetRowsToRepeatAtTop(3, 3);
        }
        more?.Invoke(wb);
        if (wb.Worksheets.Count == 0) wb.AddWorksheet("Trong");
        wb.SaveInPlace(path);
    }
}
