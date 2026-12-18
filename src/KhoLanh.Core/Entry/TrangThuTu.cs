using System.Globalization;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.448: thứ tự trang Nhập liệu / Kiểm kê (Danh sách trang, ô chọn trang, Xuất Excel nhiều trang).
/// Mặc định theo TÊN TỰ NHIÊN (phần số so theo giá trị: «NSX 4/12» trước «NSX 10/12», không phân biệt hoa / thường).
/// Người dùng xếp tay → mỗi trang có <see cref="EntryService.PageInfo.Order"/> (trường <c>thuTu</c> trong danh sách trang dùng chung mọi máy).
/// Trang chưa có thứ tự (trang mới, gộp / tách) tự chèn vào khe đầu tiên mà trang trước có tên ≤ và trang sau có tên &gt; tên nó.
/// </summary>
public static class TrangThuTu
{
    private static readonly CompareInfo Vi = CultureInfo.GetCultureInfo("vi-VN").CompareInfo;

    /// <summary>So tên tự nhiên: đoạn số so theo giá trị, đoạn chữ so kiểu tiếng Việt bỏ hoa / thường; hòa thì so thường để ổn định.</summary>
    public static int Natural(string? a, string? b)
    {
        a = (a ?? "").Trim(); b = (b ?? "").Trim();
        int i = 0, j = 0;
        while (i < a.Length && j < b.Length)
        {
            if (char.IsDigit(a[i]) && char.IsDigit(b[j]))
            {
                int si = i, sj = j;
                while (i < a.Length && char.IsDigit(a[i])) i++;
                while (j < b.Length && char.IsDigit(b[j])) j++;
                var na = a[si..i].TrimStart('0'); var nb = b[sj..j].TrimStart('0');
                if (na.Length != nb.Length) return na.Length.CompareTo(nb.Length);
                var c = string.CompareOrdinal(na, nb);
                if (c != 0) return c;
            }
            else
            {
                int si = i, sj = j;
                while (i < a.Length && !char.IsDigit(a[i])) i++;
                while (j < b.Length && !char.IsDigit(b[j])) j++;
                var c = Vi.Compare(a[si..i], b[sj..j], CompareOptions.IgnoreCase);
                if (c != 0) return c;
            }
        }
        var d = (a.Length - i).CompareTo(b.Length - j);
        return d != 0 ? d : string.CompareOrdinal(a, b);
    }

    /// <summary>Sắp danh sách trang theo thứ tự đã xếp + chèn trang chưa xếp theo tên (xem lớp).</summary>
    public static List<EntryService.PageInfo> Sort(IEnumerable<EntryService.PageInfo> pages)
    {
        var all = pages.ToList();
        var res = all.Where(p => p.Order is not null).OrderBy(p => p.Order!.Value)
            .ThenBy(p => p.Name, Comparer<string>.Create(Natural)).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
        foreach (var p in all.Where(p => p.Order is null).OrderBy(p => p.Name, Comparer<string>.Create(Natural)).ThenBy(p => p.Id, StringComparer.Ordinal))
        {
            res.Insert(InsertAt(res, p.Name), p);
        }
        return res;
    }

    /// <summary>Chỗ chèn trang chưa xếp: khe đầu tiên «trước ≤ tên &lt; sau»; không có thì đầu danh sách (nếu trang đầu lớn hơn) hoặc cuối.</summary>
    private static int InsertAt(List<EntryService.PageInfo> res, string name)
    {
        for (var i = 1; i < res.Count; i++)
            if (Natural(res[i - 1].Name, name) <= 0 && Natural(res[i].Name, name) > 0) return i;
        return res.Count > 0 && Natural(res[0].Name, name) > 0 ? 0 : res.Count;
    }

    /// <summary>
    /// Thứ tự mới cho TOÀN BỘ trang khi người dùng xếp lại một phần (<paramref name="wanted"/> = mã trang đang thấy, theo thứ tự muốn):
    /// các trang đó giữ đúng những chỗ chúng đang đứng trong danh sách chung, chỉ đổi thứ tự với nhau → trang đang lọc ẩn không bị xê dịch.
    /// Trả về mã trang → số thứ tự (1, 2, 3…).
    /// </summary>
    public static Dictionary<string, double> Reorder(IReadOnlyList<EntryService.PageInfo> sorted, IReadOnlyList<string> wanted)
    {
        var want = wanted.Where(id => sorted.Any(p => p.Id == id)).Distinct().ToList();
        var set = want.ToHashSet();
        var ids = sorted.Select(p => p.Id).ToList();
        var k = 0;
        for (var i = 0; i < ids.Count; i++) if (set.Contains(ids[i])) ids[i] = want[k++];
        var res = new Dictionary<string, double>();
        for (var i = 0; i < ids.Count; i++) res[ids[i]] = i + 1;
        return res;
    }

    /// <summary>Đổi chỗ trang <paramref name="id"/> lên (<paramref name="delta"/> &lt; 0) / xuống trong danh sách đang thấy. Không đổi được → null.</summary>
    public static List<string>? Move(IReadOnlyList<string> shown, IReadOnlyCollection<string> ids, int delta)
    {
        var list = shown.ToList();
        var sel = ids.ToHashSet();
        if (sel.Count == 0 || delta == 0) return null;
        var idx = Enumerable.Range(0, list.Count).Where(i => sel.Contains(list[i])).ToList();
        if (idx.Count == 0) return null;
        if (delta < 0 ? idx[0] == 0 : idx[^1] == list.Count - 1) return null;
        if (delta < 0) foreach (var i in idx) (list[i - 1], list[i]) = (list[i], list[i - 1]);
        else foreach (var i in Enumerable.Reverse(idx)) (list[i + 1], list[i]) = (list[i], list[i + 1]);
        return list;
    }

    /// <summary>Đưa trang ở vị trí <paramref name="from"/> tới <paramref name="to"/> (kéo số dòng).</summary>
    public static List<string> MoveTo(IReadOnlyList<string> shown, int from, int to)
    {
        var list = shown.ToList();
        if (from < 0 || from >= list.Count || to < 0 || to >= list.Count || from == to) return list;
        var x = list[from]; list.RemoveAt(from); list.Insert(to, x);
        return list;
    }
}
