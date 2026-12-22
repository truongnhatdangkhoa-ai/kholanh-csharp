using System.Text;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.461: chèn / xóa cột ở trang Ghi chú như Excel. Tên cột là chữ A, B, C… theo vị trí (cột người dùng tự đặt tên thì giữ tên);
/// mã cột (khóa dữ liệu, màu ô) không đổi. Công thức cột đang gọi <c>[Tên cột]</c> hoặc chữ cột (<c>B*C</c>) tự đổi theo vị trí mới.
/// Dòng dữ liệu = giá trị các cột + 1 phần tử cuối là màu ô.
/// </summary>
public static class GhiChuCot
{
    public static (List<GridColumn> Cols, List<string[]> Rows) Chen(IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> rows, int at, int count = 1)
    {
        at = Math.Clamp(at, 0, cols.Count); count = Math.Max(1, count);
        var next = cols.Select(c => c.Key.StartsWith('c') && int.TryParse(c.Key[1..], out var n) ? n : -1).DefaultIfEmpty(-1).Max() + 1;
        var idx = Enumerable.Range(0, cols.Count).ToList();
        idx.InsertRange(at, Enumerable.Repeat(-1, count));
        return Dung(cols, rows, idx, () => new GridColumn("c" + next++, "", 100));
    }

    public static (List<GridColumn> Cols, List<string[]> Rows) Xoa(IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> rows, int from, int to)
    {
        from = Math.Max(0, from); to = Math.Min(cols.Count - 1, to);
        if (to < from) return (cols.Select(c => c.Clone()).ToList(), rows.ToList());
        if (to - from + 1 >= cols.Count) throw new BusinessException("Trang phải còn ít nhất một cột.");
        for (var i = 0; i < cols.Count; i++)
            if ((i < from || i > to) && cols[i].Formula.Length > 0 && Goi(cols[i].Formula, cols).Any(k => k >= from && k <= to))
                throw new BusinessException($"Cột «{cols[i].Header}» có công thức đang dùng cột định xóa. Bỏ công thức đó trước.");
        return Dung(cols, rows, Enumerable.Range(0, cols.Count).Where(i => i < from || i > to).ToList(), null);
    }

    /// <summary>Cột chưa đặt tên riêng (tên đang là chữ cột theo vị trí).</summary>
    public static bool TenMacDinh(IReadOnlyList<GridColumn> cols, int i) => cols[i].Header == GridModel.ColumnName(i);

    private static (List<GridColumn>, List<string[]>) Dung(IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> rows, List<int> idx, Func<GridColumn>? make)
    {
        var res = new List<GridColumn>();
        for (var n = 0; n < idx.Count; n++)
        {
            var i = idx[n];
            var c = i < 0 ? make!() : cols[i].Clone();
            if (i < 0 || TenMacDinh(cols, i)) c.Header = GridModel.ColumnName(n);
            if (c.Formula.Length > 0) c.Formula = Doi(c.Formula, k => idx.IndexOf(k));
            res.Add(c);
        }
        res = EntryService.RenameRefs(cols, res);
        var outRows = rows.Select(r =>
        {
            var x = new string[idx.Count + 1];
            for (var n = 0; n < idx.Count; n++) x[n] = idx[n] >= 0 && idx[n] < r.Length ? r[idx[n]] : "";
            x[^1] = r.Length > cols.Count ? CellColors.Clean(r[cols.Count], res) : "";
            return x;
        }).ToList();
        return (res, outRows);
    }

    /// <summary>Chỉ số các cột một công thức đang gọi (theo chữ cột hoặc [Tên cột]).</summary>
    public static HashSet<int> Goi(string formula, IReadOnlyList<GridColumn> cols)
    {
        var s = new HashSet<int>();
        Doi(formula, k => { s.Add(k); return k; });
        foreach (System.Text.RegularExpressions.Match m in System.Text.RegularExpressions.Regex.Matches(formula, @"\[([^\[\]]*)\]"))
        {
            var n = GridFilter.Fold(m.Groups[1].Value).Trim();
            for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() == n) { s.Add(i); break; }
        }
        return s;
    }

    /// <summary>Đổi các tham chiếu chữ cột (A, B2, $C) trong công thức; bỏ qua chữ trong "…", [Tên cột], tên hàm.</summary>
    private static string Doi(string f, Func<int, int> map)
    {
        var sb = new StringBuilder(); var i = 0;
        while (i < f.Length)
        {
            var ch = f[i];
            if (ch is '"' or '[')
            {
                var e = f.IndexOf(ch == '"' ? '"' : ']', i + 1); if (e < 0) e = f.Length - 1;
                sb.Append(f, i, e - i + 1); i = e + 1; continue;
            }
            if (char.IsDigit(ch))
            {   // số (kể cả 1.5e3) — chữ e không phải cột E
                var nm = System.Text.RegularExpressions.Regex.Match(f[i..], @"^[0-9.]+([eE][+-]?\d+)?");
                sb.Append(nm.Value); i += nm.Length; continue;
            }
            if (!char.IsLetter(ch) && ch != '$' && ch != '_') { sb.Append(ch); i++; continue; }
            var j = i;
            while (j < f.Length && (char.IsLetterOrDigit(f[j]) || f[j] is '_' or '.' or '$')) j++;
            var w = f[i..j]; var k = j; while (k < f.Length && f[k] == ' ') k++;
            var m = System.Text.RegularExpressions.Regex.Match(w, @"^\$?([A-Za-z]{1,2})\$?(\d*)$");
            if (m.Success && !(k < f.Length && f[k] == '('))
            {
                var old = 0; foreach (var c in m.Groups[1].Value.ToUpperInvariant()) old = old * 26 + (c - 'A' + 1);
                var now = map(old - 1);
                w = now < 0 ? w : now == old - 1 ? w : GridModel.ColumnName(now) + m.Groups[2].Value;
            }
            sb.Append(w); i = j;
        }
        return sb.ToString();
    }
}
