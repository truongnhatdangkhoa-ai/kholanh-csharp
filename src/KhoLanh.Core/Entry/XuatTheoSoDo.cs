using System.Globalization;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;

namespace KhoLanh.Core.Entry;

/// <summary>1.333: xuất Excel tách Kho / Khu / Dãy ĐỦ VỊ TRÍ theo Sơ đồ kho (4 hoặc 3 khoang tùy dãy; vị trí trống vẫn có 1 dòng chỉ ghi mã vị trí),
/// tùy chọn gộp dòng cùng size / cùng mã rút gọn trong một vị trí (như Phiếu In vị trí) và thêm cột ghi tay «Kiểm lần 2» / «Ghi chú kiểm lại».</summary>
public static class XuatTheoSoDo
{
    public sealed record Options(bool GopSize, bool GopMa, bool CotKiemLai);
    public sealed record Sheet(string Name, IReadOnlyList<GridColumn> Columns, IReadOnlyList<IReadOnlyList<string>> Rows);

    public const string Khac = "Chua co vi tri";
    /// <summary>1.334: chỉ giữ vị trí Sơ đồ kho nằm trong bộ lọc Kho / Khu / Dãy đang chọn ("" = tất cả).</summary>
    public static HashSet<string> FilterCodes(IEnumerable<string> codes, string kho, string khu, string day)
    {
        var r = new HashSet<string>(StringComparer.Ordinal);
        foreach (var c in codes)
        {
            var p = SoDoCore.Parse(c);
            if (p is null) { if (kho.Length == 0 && khu.Length == 0 && day.Length == 0) r.Add(c); continue; }
            if ((kho.Length == 0 || p.Kho == kho) && (khu.Length == 0 || p.Khu == khu) && (day.Length == 0 || SoDoCore.Two(p.D) == day)) r.Add(c);
        }
        return r;
    }

    public static string KeyOf(SoDoCore.VtParts? p, int level)
    {
        if (p is null) return Khac;
        var kho = SoDoCore.KhoLabel(p.Kho);
        return level == 0 ? kho : level == 1 ? $"{kho} Khu {p.Khu}" : $"{kho} Khu {p.Khu} Day {SoDoCore.Two(p.D)}";
    }

    public static List<Sheet> Build(IReadOnlyList<GridColumn> cols, IEnumerable<string[]> rows, int level, IEnumerable<string> diagramCodes, Options o, Func<string, string, string>? labelOf = null)
    {
        var C = KiemKeCore.PageCols(cols.Select(c => c.Header));
        var vt = C.GetValueOrDefault("vt", -1); var ma = C.GetValueOrDefault("ma", -1); var tl = C.GetValueOrDefault("tl", -1); var ten = C.GetValueOrDefault("ten", -1);
        var size = -1; for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header) == "size") { size = i; break; }
        var sumCols = new HashSet<int>(new[] { "sk", "net", "xs", "sc", "nc" }.Select(f => C.GetValueOrDefault(f, -1)).Where(i => i >= 0));
        var outCols = cols.ToList();
        if (o.CotKiemLai) { outCols.Add(new GridColumn("kiem2", "Kiểm lần 2", 100)); outCols.Add(new GridColumn("kiem2gc", "Ghi chú kiểm lại", 160)); }
        var n = cols.Count; var w = outCols.Count;
        string Cell(string[] r, int i) => i >= 0 && i < r.Length ? r[i] ?? "" : "";

        // vị trí theo sơ đồ (không tính khu Z = chưa nhập vị trí), xếp dãy → tầng → khoang
        var diagram = diagramCodes.Select(SoDoCore.Parse).Where(p => p is not null && !p!.Z).Select(p => p!)
            .OrderBy(p => p.Kho, StringComparer.Ordinal).ThenBy(p => p.Khu, StringComparer.Ordinal).ThenBy(p => p.D).ThenBy(p => p.T).ThenBy(p => p.K).ToList();
        var dataRows = rows.ToList();
        var byKey = new Dictionary<string, (List<string> Order, Dictionary<string, List<string[]>> Pos, List<string[]> Extra)>();
        (List<string>, Dictionary<string, List<string[]>>, List<string[]>) Slot(string key)
        {
            if (!byKey.TryGetValue(key, out var s)) byKey[key] = s = (new List<string>(), new Dictionary<string, List<string[]>>(), new List<string[]>());
            return s;
        }
        foreach (var p in diagram) { var s = Slot(KeyOf(p, level)); s.Item1.Add(p.Code); s.Item2[p.Code] = new(); }
        foreach (var r in dataRows)
        {
            var p = vt >= 0 ? SoDoCore.Parse(Cell(r, vt)) : null;
            var s = Slot(KeyOf(p, level));
            if (p is not null && s.Item2.TryGetValue(p.Code, out var l)) l.Add(r);
            else if (p is not null && !p.Z) { s.Item1.Add(p.Code); s.Item2[p.Code] = new() { r }; }   // vị trí hợp lệ nhưng ngoài sơ đồ: vẫn giữ, xếp sau
            else s.Item3.Add(r);
        }

        string[] Pad(string[] r) { var x = new string[w]; for (var i = 0; i < w; i++) x[i] = i < n ? Cell(r, i) : ""; return x; }
        static string Num(double d) => d.ToString("0.###", CultureInfo.InvariantCulture);
        static bool TryNum(string s, out double d) => double.TryParse((s ?? "").Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out d);
        List<string[]> Merge(List<string[]> g)
        {
            if (!o.GopSize && !o.GopMa) return g;
            var map = new Dictionary<string, List<string[]>>(); var order = new List<string>();
            foreach (var r in g)
            {
                var m = Cell(r, ma);
                if (m.Length == 0) { var k0 = "#" + order.Count; map[k0] = new() { r }; order.Add(k0); continue; }
                var lab = o.GopMa ? (labelOf?.Invoke(m, ten >= 0 ? Cell(r, ten) : "") ?? "") : "";
                var key = (o.GopMa && lab.Length > 0 ? lab : m + "|" + Cell(r, size)) + "|" + Cell(r, tl);
                if (!map.TryGetValue(key, out var l)) { map[key] = l = new(); order.Add(key); }
                l.Add(r);
            }
            var res = new List<string[]>();
            foreach (var k in order)
            {
                var l = map[k]; if (l.Count == 1) { res.Add(l[0]); continue; }
                var x = (string[])l[0].Clone();
                for (var i = 0; i < x.Length; i++)
                {
                    if (i == vt || i == tl || i == size) continue;
                    var vals = l.Select(r => Cell(r, i)).ToList();
                    if (sumCols.Contains(i) && vals.Where(v => v.Trim().Length > 0).All(v => TryNum(v, out _))) { x[i] = vals.Any(v => v.Trim().Length > 0) ? Num(vals.Sum(v => TryNum(v, out var d) ? d : 0)) : ""; continue; }
                    if (i == ma && o.GopMa) { var labs = l.Select(r => Cell(r, ma)).Distinct().ToList(); if (labs.Count > 1) { var lb = labelOf?.Invoke(Cell(l[0], ma), ten >= 0 ? Cell(l[0], ten) : ""); x[i] = string.IsNullOrEmpty(lb) ? string.Join(" · ", labs) : lb; } continue; }
                    x[i] = string.Join(" · ", vals.Select(v => v.Trim()).Where(v => v.Length > 0).Distinct());
                }
                res.Add(x);
            }
            return res;
        }

        var sheets = new List<Sheet>();
        foreach (var kv in byKey.OrderBy(k => k.Key == Khac ? 1 : 0).ThenBy(k => k.Key, StringComparer.Ordinal))
        {
            var (order, pos, extra) = kv.Value; var outRows = new List<IReadOnlyList<string>>();
            foreach (var code in order)
            {
                var g = pos[code];
                if (g.Count == 0) { var e = new string[w]; Array.Fill(e, ""); if (vt >= 0) e[vt] = code; outRows.Add(e); }
                else foreach (var r in Merge(g)) { var x = Pad(r); if (vt >= 0) x[vt] = code; outRows.Add(x); }
            }
            foreach (var r in extra) outRows.Add(Pad(r));
            sheets.Add(new Sheet(kv.Key, outCols, outRows));
        }
        return sheets;
    }
}
