namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.451 — ô «Tìm tổng hợp» của popup F4 › Danh sách vị trí (thay ô Số lệnh, vì Ngày nhập đã lấy theo số RO).
/// Gõ nhiều từ cách nhau bằng dấu cách = dòng phải có ĐỦ các từ (mỗi từ ở cột bất kỳ: vị trí, mã hàng, size, đặc tính, lô / số lệnh, ngày nhập…);
/// nhiều nhóm cách nhau bằng dấu phẩy / chấm phẩy / xuống dòng = khớp MỘT trong các nhóm (vd «10208, 10211» = hàng của 2 số lệnh). Không phân biệt hoa thường.
/// </summary>
public static class TimTongHop
{
    /// <summary>Các nhóm từ; rỗng = không lọc.</summary>
    public static List<string[]> Parse(string? q) =>
        (q ?? "").Split(new[] { ',', ';', '\n', '\r' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(g => g.Split(new[] { ' ', '\t' }, StringSplitOptions.RemoveEmptyEntries))
            .Where(g => g.Length > 0).ToList();

    /// <summary>Dòng (các ô) có khớp câu tìm không.</summary>
    public static bool Match(List<string[]> groups, IReadOnlyList<string> cells)
    {
        if (groups.Count == 0) return true;
        foreach (var g in groups)
            if (g.All(t => cells.Any(c => c is not null && c.Contains(t, StringComparison.OrdinalIgnoreCase)))) return true;
        return false;
    }
}
