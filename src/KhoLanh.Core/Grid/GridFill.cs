using System.Globalization;
using System.Text.RegularExpressions;

namespace KhoLanh.Core.Grid;

/// <summary>1.247: kéo ô vuông góc vùng chọn xuống như Excel — chuỗi có số ở cuối tăng dần ("E.01.1.1" → "E.01.1.2"), giữ số chữ số 0 đầu.</summary>
public static class GridFill
{
    private static readonly Regex Tail = new(@"^(.*?)(\d+)$", RegexOptions.Compiled);

    /// <summary>Tách phần đầu + số cuối; không có số cuối → false.</summary>
    public static bool Split(string s, out string head, out long num, out int width)
    {
        head = ""; num = 0; width = 0;
        var m = Tail.Match((s ?? "").Trim());
        if (!m.Success || m.Groups[2].Value.Length > 15) return false;
        head = m.Groups[1].Value; width = m.Groups[2].Value.Length; num = long.Parse(m.Groups[2].Value);
        return true;
    }

    /// <summary>
    /// Giá trị dòng thứ <paramref name="k"/> (0 = dòng ngay dưới nguồn) khi kéo nguồn <paramref name="src"/> xuống.
    /// <paramref name="series"/> = cột tăng dần: nguồn 1 ô có số cuối → +1 mỗi dòng; nguồn ≥ 2 ô cùng phần đầu → theo bước của 2 ô cuối.
    /// Còn lại (hoặc cột không tăng dần) → chép lặp lại nguồn như Excel.
    /// </summary>
    public static string Next(IReadOnlyList<string> src, int k, bool series, bool back = false)
    {
        if (src.Count == 0) return "";
        if (series)
        {
            var last = src[^1];
            if (Split(last, out var h, out var n, out var w))
            {
                long step = back && src.Count == 1 ? -1 : 1;
                if (src.Count >= 2 && Split(src[^2], out var h2, out var n2, out _) && h2 == h) step = n - n2;
                if (src.Count < 2 || (src.Count >= 2 && Split(src[^2], out var h3, out _, out _) && h3 == h))
                {
                    var v = n + step * (k + 1);
                    if (v >= 0) return h + v.ToString().PadLeft(w, '0');
                }
            }
        }
        if (Smart(src, k, back) is { } sm) return sm;
        return src[k % src.Count];
    }

    private static readonly string[] DateFormats = { "dd/MM/yyyy", "d/M/yyyy", "dd.MM.yyyy", "d.M.yyyy", "dd-MM-yyyy", "yyyy-MM-dd", "dd/MM/yy", "dd.MM.yy" };

    /// <summary>Đọc 1 chuỗi ngày (kèm kiểu đã khớp để ghi lại đúng kiểu).</summary>
    public static bool TryDate(string? s, out DateTime d, out string fmt)
    {
        d = default; fmt = "";
        var t = (s ?? "").Trim();
        if (t.Length < 6) return false;
        foreach (var f in DateFormats)
            if (DateTime.TryParseExact(t, f, CultureInfo.InvariantCulture, DateTimeStyles.None, out d) && d.ToString(f, CultureInfo.InvariantCulture) == t) { fmt = f; return true; }
        return false;
    }

    /// <summary>
    /// 1.285: điền chuỗi thông minh như Excel (mọi cột): NGÀY — 1 ô tăng 1 ngày, ≥ 2 ô theo bước ngày / bước tháng (cùng ngày trong tháng);
    /// SỐ — ≥ 2 ô cách đều thì kéo tiếp theo bước (1 ô = chép); CHỮ + SỐ có dấu cách trước số ("Tuần 1", "Lô 3") — tăng dần. Không khớp → null (chép lặp).
    /// </summary>
    private static string? Smart(IReadOnlyList<string> src, int k, bool back)
    {
        if (src.Count == 0 || src.Any(x => string.IsNullOrWhiteSpace(x))) return null;
        // ngày
        var ds = new List<DateTime>(); string f0 = "";
        foreach (var x in src) { if (!TryDate(x, out var d, out var f) || (f0 != "" && f != f0)) { ds.Clear(); break; } f0 = f; ds.Add(d); }
        if (ds.Count == src.Count)
        {
            var last = ds[^1];
            if (ds.Count == 1) return last.AddDays(back ? -(k + 1) : k + 1).ToString(f0, CultureInfo.InvariantCulture);
            var stepD = (ds[^1] - ds[^2]).Days;
            var monthStep = (ds[^1].Year - ds[^2].Year) * 12 + ds[^1].Month - ds[^2].Month;
            if (monthStep != 0 && ds[^1].Day == ds[^2].Day && Math.Abs(stepD) >= 28) return last.AddMonths(monthStep * (k + 1)).ToString(f0, CultureInfo.InvariantCulture);
            return last.AddDays((double)stepD * (k + 1)).ToString(f0, CultureInfo.InvariantCulture);
        }
        // số (≥ 2 ô cách đều)
        if (src.Count >= 2)
        {
            var ns = new List<double>(); var dec = 0;
            foreach (var x in src)
            {
                var t = x.Trim();
                if (!NumFmt.TryParse(t, out var v)) { ns.Clear(); break; }
                ns.Add(v);
                var i = t.IndexOf('.'); if (i >= 0) dec = Math.Max(dec, t.Length - i - 1);
            }
            if (ns.Count == src.Count)
            {
                var step = ns[^1] - ns[^2];
                for (var i = 2; i < ns.Count; i++) if (Math.Abs((ns[i] - ns[i - 1]) - step) > 1e-9) return null;
                var r = ns[^1] + step * (k + 1);
                return r.ToString(dec > 0 ? "0." + new string('0', dec) : "0", CultureInfo.InvariantCulture);
            }
        }
        // chữ + số, cách nhau dấu cách ("Tuần 1")
        var m = Tail.Match(src[^1].Trim());
        if (m.Success && m.Groups[1].Value.EndsWith(' ') && m.Groups[2].Value.Length <= 9 && char.IsLetter(m.Groups[1].Value.TrimEnd().LastOrDefault()))
        {
            var head = m.Groups[1].Value; var n = long.Parse(m.Groups[2].Value); var w = m.Groups[2].Value.Length;
            long step = back && src.Count == 1 ? -1 : 1;
            if (src.Count >= 2) { var m2 = Tail.Match(src[^2].Trim()); if (!m2.Success || m2.Groups[1].Value != head) return null; step = n - long.Parse(m2.Groups[2].Value); }
            var v = n + step * (k + 1);
            if (v >= 0) return head + v.ToString().PadLeft(w, '0');
        }
        return null;
    }
}
