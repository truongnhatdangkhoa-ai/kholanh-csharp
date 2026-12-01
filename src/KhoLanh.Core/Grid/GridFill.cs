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
    public static string Next(IReadOnlyList<string> src, int k, bool series)
    {
        if (src.Count == 0) return "";
        if (series)
        {
            var last = src[^1];
            if (Split(last, out var h, out var n, out var w))
            {
                long step = 1;
                if (src.Count >= 2 && Split(src[^2], out var h2, out var n2, out _) && h2 == h) step = n - n2;
                if (src.Count < 2 || (src.Count >= 2 && Split(src[^2], out var h3, out _, out _) && h3 == h))
                {
                    var v = n + step * (k + 1);
                    if (v >= 0) return h + v.ToString().PadLeft(w, '0');
                }
            }
        }
        return src[k % src.Count];
    }
}
