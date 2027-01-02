using System.Text.Json;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.542: THỨ TỰ CỘT RIÊNG CỦA TÀI KHOẢN cho bảng nhập (Nhập kiểm kê, Gia công): chỉ đổi thứ tự cột người đó THẤY trên màn hình,
/// trang lưu vẫn giữ thứ tự chung (người khác mở vẫn thấy như cũ). Lưu ở <c>UserPrefs</c> khóa <see cref="Khoa"/> = danh sách tên cột (theo mẫu trang).
/// Cột không có trong danh sách (cột mới thêm sau) đứng ngay sau cột đứng trước nó trong thứ tự của trang.
/// </summary>
public static class ThuTuCot
{
    /// <summary>Khóa lưu theo tài khoản: <c>bocuc.cot:&lt;module&gt;:&lt;mẫu trang&gt;</c>.</summary>
    public static string Khoa(string module, string mau) => "bocuc.cot:" + module + ":" + (string.IsNullOrWhiteSpace(mau) ? "trang" : mau.Trim());

    private static string N(string h) => string.Join(' ', (h ?? "").Trim().ToLowerInvariant().Split(' ', StringSplitOptions.RemoveEmptyEntries));

    /// <summary>Đọc danh sách tên cột đã lưu (chuỗi JSON; lỗi / trống → rỗng).</summary>
    public static List<string> Doc(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new();
        try { return JsonSerializer.Deserialize<List<string>>(json)?.Where(s => !string.IsNullOrWhiteSpace(s)).ToList() ?? new(); }
        catch { return new(); }
    }

    public static string Ghi(IEnumerable<string> tenCot) => JsonSerializer.Serialize(tenCot.ToList());

    /// <summary>
    /// Thứ tự hiện: phần tử thứ i = chỉ số (trong thứ tự của trang) của cột đứng ở vị trí i trên màn hình.
    /// Danh sách rỗng hoặc không khớp cột nào → giữ nguyên thứ tự trang.
    /// </summary>
    public static int[] ThuTu(IReadOnlyList<string> tenCotTrang, IReadOnlyList<string> daLuu)
    {
        var n = tenCotTrang.Count;
        var hang = new Dictionary<string, int>();
        for (var i = 0; i < daLuu.Count; i++) hang.TryAdd(N(daLuu[i]), i);
        var seen = new HashSet<string>();
        var biet = new List<int>();
        for (var i = 0; i < n; i++) { var k = N(tenCotTrang[i]); if (hang.ContainsKey(k) && seen.Add(k)) biet.Add(i); }
        if (biet.Count == 0) return Enumerable.Range(0, n).ToArray();
        var kq = biet.OrderBy(i => hang[N(tenCotTrang[i])]).ToList();
        var dat = new HashSet<int>(kq);
        for (var i = 0; i < n; i++)
        {
            if (dat.Contains(i)) continue;
            var sau = i == 0 ? -1 : kq.IndexOf(i - 1);   // đứng ngay sau cột đứng trước nó trong trang
            kq.Insert(sau + 1, i); dat.Add(i);
        }
        return kq.ToArray();
    }

    /// <summary>Thứ tự có phải giữ nguyên không.</summary>
    public static bool GiuNguyen(int[] thuTu) { for (var i = 0; i < thuTu.Length; i++) if (thuTu[i] != i) return false; return true; }

    /// <summary>Sắp 1 dòng theo thứ tự (các ô sau số cột — vd cột ẩn màu ô — giữ nguyên ở cuối).</summary>
    public static string[] Xep(IReadOnlyList<string> dong, int[] thuTu)
    {
        var kq = new string[Math.Max(dong.Count, thuTu.Length)];
        for (var i = 0; i < thuTu.Length; i++) kq[i] = thuTu[i] < dong.Count ? dong[thuTu[i]] : "";
        for (var i = thuTu.Length; i < dong.Count; i++) kq[i] = dong[i];
        return kq;
    }

    /// <summary>Đưa 1 dòng đang hiện về lại thứ tự của trang (ngược của <see cref="Xep"/>).</summary>
    public static string[] Tra(IReadOnlyList<string> dong, int[] thuTu)
    {
        var kq = new string[Math.Max(dong.Count, thuTu.Length)];
        for (var i = 0; i < thuTu.Length; i++) kq[thuTu[i]] = i < dong.Count ? dong[i] : "";
        for (var i = thuTu.Length; i < dong.Count; i++) kq[i] = dong[i];
        return kq;
    }

    /// <summary>Khóa chiều cao dòng bảng nhập theo tài khoản: <c>bocuc.dong:&lt;module&gt;</c>.</summary>
    public static string KhoaCaoDong(string module) => "bocuc.dong:" + module;

    /// <summary>Chiều cao dòng đã lưu (điểm ảnh, 16 – 160); trống / lỗi → null (= mặc định theo mật độ).</summary>
    public static double? DocCao(string? s) =>
        double.TryParse((s ?? "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var h) && h >= 16 && h <= 160 ? Math.Round(h) : null;

    public static string GhiCao(double h) => double.IsNaN(h) ? "" : Math.Round(h).ToString(System.Globalization.CultureInfo.InvariantCulture);
}
