using KhoLanh.Core.Grid;

namespace KhoLanh.Core.Entry;

/// <summary>
/// TÔ MÀU Ô của trang Nhập liệu (1.62): mỗi dòng lưu thêm khóa <see cref="EntryService.ColorKey"/> dạng "c1:y,c3:r"
/// (mã cột : mã màu) — đi theo dòng khi chèn / xóa / lọc, cột đổi chỗ vẫn đúng. Module khác đọc trang bỏ qua khóa này.
/// </summary>
public static class CellColors
{
    public static readonly (string Code, string Name, string Hex)[] Palette =
    {
        ("y", "Vàng", "#FFEB9C"), ("g", "Xanh lá", "#C6EFCE"), ("b", "Xanh dương", "#CFE2FA"), ("r", "Đỏ", "#FFC7CE"),
        ("o", "Cam", "#FFDDB8"), ("p", "Tím", "#E2DAF7"), ("s", "Xám", "#E1E6EC"),
    };

    /// <summary>Mã màu → mã HTML: 7 mã chữ cũ (y, g, b…) hoặc màu tự chọn dạng "#RRGGBB" (1.285, bảng màu như Excel).</summary>
    public static string? Hex(string code)
    {
        if (IsCustom(code)) return code.ToUpperInvariant();
        return Palette.FirstOrDefault(p => p.Code == code).Hex;
    }

    /// <summary>"#RRGGBB" hợp lệ.</summary>
    public static bool IsCustom(string? code) =>
        code is { Length: 7 } && code[0] == '#' && code.Skip(1).All(Uri.IsHexDigit);

    /// <summary>Chuẩn hóa chữ người dùng gõ ("ff8800", "#F80", "#FF8800") → "#RRGGBB"; sai → null.</summary>
    public static string? NormHex(string? s)
    {
        var t = (s ?? "").Trim().TrimStart('#');
        if (t.Length == 3 && t.All(Uri.IsHexDigit)) t = string.Concat(t.Select(ch => new string(ch, 2)));
        return t.Length == 6 && t.All(Uri.IsHexDigit) ? "#" + t.ToUpperInvariant() : null;
    }

    /// <summary>Màu chủ đề của Office (10 cột như bảng màu Excel): Trắng, Đen, Xám nhạt, Xanh đậm xám, Xanh dương, Cam, Xám, Vàng đậm, Xanh biển, Xanh lá.</summary>
    public static readonly (string Name, string Hex)[] ThemeColors =
    {
        ("Trắng", "#FFFFFF"), ("Đen", "#000000"), ("Xám nhạt", "#E7E6E6"), ("Xanh đen", "#44546A"), ("Xanh dương", "#4472C4"),
        ("Cam", "#ED7D31"), ("Xám", "#A5A5A5"), ("Vàng đậm", "#FFC000"), ("Xanh biển", "#5B9BD5"), ("Xanh lá", "#70AD47"),
    };

    /// <summary>Các sắc độ của 1 màu chủ đề, từ trên xuống như Excel: nhạt hơn 80 % / 60 % / 40 %, đậm hơn 25 % / 50 %
    /// (Trắng đậm hơn 5 / 15 / 25 / 35 / 50 %, Đen nhạt hơn 50 / 35 / 25 / 15 / 5 % — theo bảng Excel).</summary>
    public static string[] Shades(string hex)
    {
        var (r, g, b) = Rgb(hex);
        if (hex.Equals("#FFFFFF", StringComparison.OrdinalIgnoreCase)) return new[] { 0.05, 0.15, 0.25, 0.35, 0.50 }.Select(f => Mix(r, g, b, false, f)).ToArray();
        if (hex.Equals("#000000", StringComparison.OrdinalIgnoreCase)) return new[] { 0.50, 0.35, 0.25, 0.15, 0.05 }.Select(f => Mix(r, g, b, true, f)).ToArray();
        return new[] { Mix(r, g, b, true, 0.80), Mix(r, g, b, true, 0.60), Mix(r, g, b, true, 0.40), Mix(r, g, b, false, 0.25), Mix(r, g, b, false, 0.50) };
    }

    /// <summary>Hàng "Màu chuẩn" của Excel: Đỏ đậm, Đỏ, Cam, Vàng, Xanh lá nhạt, Xanh lá, Xanh dương nhạt, Xanh dương, Xanh navy, Tím.</summary>
    public static readonly (string Name, string Hex)[] StandardColors =
    {
        ("Đỏ đậm", "#C00000"), ("Đỏ", "#FF0000"), ("Cam", "#FFC000"), ("Vàng", "#FFFF00"), ("Xanh lá nhạt", "#92D050"),
        ("Xanh lá", "#00B050"), ("Xanh dương nhạt", "#00B0F0"), ("Xanh dương", "#0070C0"), ("Xanh navy", "#002060"), ("Tím", "#7030A0"),
    };

    private static (int r, int g, int b) Rgb(string hex) => (Convert.ToInt32(hex.Substring(1, 2), 16), Convert.ToInt32(hex.Substring(3, 2), 16), Convert.ToInt32(hex.Substring(5, 2), 16));

    /// <summary>Sắc độ theo cách Excel: đổi độ sáng (L) trong HSL — nhạt hơn f: L' = L·(1−f) + f; đậm hơn f: L' = L·(1−f).</summary>
    private static string Mix(int r, int g, int b, bool lighter, double f)
    {
        double R = r / 255.0, G = g / 255.0, B = b / 255.0;
        double max = Math.Max(R, Math.Max(G, B)), min = Math.Min(R, Math.Min(G, B)), l = (max + min) / 2, h = 0, s = 0, d = max - min;
        if (d > 1e-9)
        {
            s = l > 0.5 ? d / (2 - max - min) : d / (max + min);
            h = max == R ? ((G - B) / d + (G < B ? 6 : 0)) : max == G ? (B - R) / d + 2 : (R - G) / d + 4;
            h /= 6;
        }
        l = lighter ? l * (1 - f) + f : l * (1 - f);
        double Hue(double p, double q, double t) { if (t < 0) t += 1; if (t > 1) t -= 1; return t < 1.0 / 6 ? p + (q - p) * 6 * t : t < 0.5 ? q : t < 2.0 / 3 ? p + (q - p) * (2.0 / 3 - t) * 6 : p; }
        double r2, g2, b2;
        if (s < 1e-9) r2 = g2 = b2 = l;
        else
        {
            var q = l < 0.5 ? l * (1 + s) : l + s - l * s; var p = 2 * l - q;
            r2 = Hue(p, q, h + 1.0 / 3); g2 = Hue(p, q, h); b2 = Hue(p, q, h - 1.0 / 3);
        }
        int T(double v) => (int)Math.Round(Math.Clamp(v, 0, 1) * 255);
        return $"#{T(r2):X2}{T(g2):X2}{T(b2):X2}";
    }

    /// <summary>"c1:y,c3:r" → (mã cột, mã màu).</summary>
    public static Dictionary<string, string> Codes(string? s)
    {
        var d = new Dictionary<string, string>();
        foreach (var part in (s ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
        {
            var i = part.LastIndexOf(':');
            if (i <= 0) continue;
            var k = part[..i]; var v = part[(i + 1)..];
            if (Hex(v) is not null || IsNgam(k) || (IsStyle(k) && v == "1")) d[k] = v;
        }
        return d;
    }

    /// <summary>(mã cột, mã màu HTML) để vẽ / xuất Excel.</summary>
    public static IEnumerable<(string Key, string Hex)> Parse(string? s) => Codes(s).Where(kv => !IsNgam(kv.Key)).Select(kv => (kv.Key, Hex(kv.Value) ?? ""));

    public static string Join(Dictionary<string, string> d) => string.Join(",", d.OrderBy(kv => kv.Key, StringComparer.Ordinal).Select(kv => kv.Key + ":" + kv.Value));

    /// <summary>Tô (code = mã màu) hoặc bỏ màu (code rỗng) các cột <paramref name="keys"/> của một dòng.</summary>
    public static string Set(string? current, IEnumerable<string> keys, string code)
    {
        var d = Codes(current);
        foreach (var k in keys) { if (string.IsNullOrEmpty(code) || Hex(code) is null) d.Remove(k); else d[k] = code; }
        return Join(d);
    }

    /// <summary>1.290: MÀU CHỮ lưu cùng chuỗi, khóa = "t." + mã cột (vd "t.c1:r").</summary>
    public const string FgPrefix = "t.";
    /// <summary>1.291: kiểu chữ như Excel — khóa "b." đậm · "i." nghiêng · "u." gạch chân · "s." gạch ngang + mã cột, giá trị "1".</summary>
    public const string Bold = "b.", Italic = "i.", Underline = "u.", Strike = "s.";
    public static bool IsStyle(string key) => key.Length > 2 && key[1] == '.' && "bius".Contains(key[0]);
    public static bool Has(string? s, string prefix, string colKey) => Codes(s).TryGetValue(prefix + colKey, out var v) && v == "1";
    /// <summary>Bật / tắt 1 kiểu chữ cho các cột <paramref name="keys"/> của một dòng.</summary>
    public static string SetStyle(string? current, IEnumerable<string> keys, string prefix, bool on)
    {
        var d = Codes(current);
        foreach (var k in keys) { if (on) d[prefix + k] = "1"; else d.Remove(prefix + k); }
        return Join(d);
    }
    /// <summary>Cờ kiểu chữ của ô: 1 đậm · 2 nghiêng · 4 gạch chân · 8 gạch ngang.</summary>
    public static int StyleFlags(string? s, string colKey)
    {
        if (string.IsNullOrEmpty(s)) return 0;
        var d = Codes(s); var f = 0;
        if (d.ContainsKey(Bold + colKey)) f |= 1;
        if (d.ContainsKey(Italic + colKey)) f |= 2;
        if (d.ContainsKey(Underline + colKey)) f |= 4;
        if (d.ContainsKey(Strike + colKey)) f |= 8;
        return f;
    }
    /// <summary>Đổi khóa mã cột nhưng giữ nguyên tiền tố kiểu (t. / b. / i. / u. / s.).</summary>
    public static string Rekey(string key, string newCol) => (IsFg(key) || IsStyle(key)) ? key[..2] + newCol : newCol;
    public static string FgKey(string colKey) => FgPrefix + colKey;
    public static bool IsFg(string key) => key.StartsWith(FgPrefix, StringComparison.Ordinal);
    /// <summary>Mã cột gốc của khóa nền / màu chữ / kiểu chữ.</summary>
    public static string BaseKey(string key) => IsFg(key) || IsStyle(key) ? key[2..] : key;

    /// <summary>Màu chữ (mã HTML) của ô theo cột, hoặc null.</summary>
    public static string? FgHex(string? s, string colKey) => Codes(s).TryGetValue(FgKey(colKey), out var code) ? Hex(code) : null;

    /// <summary>Tô màu CHỮ (code rỗng = bỏ) các cột <paramref name="keys"/>.</summary>
    public static string SetFg(string? current, IEnumerable<string> keys, string code) => Set(current, keys.Select(FgKey), code);

    /// <summary>1.472: SỐ RO lưu ngầm của dòng thêm từ popup F4 (chống nhập trùng, <see cref="KiemKe.ChongTrung"/>) — đi cùng chuỗi màu nên theo dòng khi chèn / xóa / sắp / gộp trang.
    /// Dạng «@ro:5RO-010030/MÃ HÀNG»: dòng bị đổi sang mã khác thì số RO cũ không còn hiệu lực.</summary>
    public const string RoKey = "@ro";
    private static string RoMa(string ma) => KiemKe.KiemKeCore.NormKey(ma).Replace(",", "").Replace(":", "");
    /// <summary>Số RO của dòng ("" = chưa lưu, hoặc mã hàng của dòng đã đổi).</summary>
    public static string RoOf(string? s, string ma)
    {
        if (string.IsNullOrEmpty(s) || !s.Contains(RoKey, StringComparison.Ordinal) || !Codes(s).TryGetValue(RoKey, out var v)) return "";
        var i = v.IndexOf('/'); return i > 0 && v[(i + 1)..] == RoMa(ma) ? v[..i] : "";
    }
    /// <summary>Ghi số RO cho dòng (<paramref name="ro"/> rỗng = bỏ), giữ nguyên màu.</summary>
    public static string SetRo(string? s, string ro, string ma)
    {
        var d = Codes(s); if (ro.Length == 0 || RoMa(ma).Length == 0) d.Remove(RoKey); else d[RoKey] = ro + "/" + RoMa(ma);
        return Join(d);
    }

    /// <summary>1.484: ô LSX của dòng Gia công TRƯỚC khi «Chọn dòng xuất» ghi LSX xuất vào — để «Hoàn xuất» trả lại đúng (mã hóa %XX vì LSX có thể có dấu phẩy / hai chấm).</summary>
    public const string LsxKey = "@lsx";
    /// <summary>Khóa lưu ngầm (không phải màu / kiểu chữ của cột nào) — chỗ lọc / chép chuỗi phải giữ.</summary>
    public static bool IsNgam(string key) => key is RoKey or LsxKey;
    /// <summary>LSX trước khi xuất (null = dòng không ghi nhớ).</summary>
    public static string? LsxTruoc(string? s) => Codes(s).TryGetValue(LsxKey, out var v) ? Uri.UnescapeDataString(v) : null;
    public static string SetLsxTruoc(string? s, string? lsx)
    {
        var d = Codes(s); if (lsx is null) d.Remove(LsxKey); else d[LsxKey] = Uri.EscapeDataString(lsx);
        return Join(d);
    }

    /// <summary>Bỏ màu của cột không còn trong trang.</summary>
    public static string Clean(string? s, IReadOnlyList<GridColumn> cols)
    {
        var d = Codes(s);
        foreach (var k in d.Keys.Where(k => !IsNgam(k) && cols.All(c => c.Key != BaseKey(k))).ToList()) d.Remove(k);
        return Join(d);
    }
}
