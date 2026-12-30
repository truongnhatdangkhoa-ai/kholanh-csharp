using System.Text.RegularExpressions;
using KhoLanh.Core.ChungTu;

namespace KhoLanh.Core.TongHop;

/// <summary>
/// 1.522: TÊN HÀNG tự ghép từ Mã hóa sản phẩm phải viết như file gốc của phần mềm kho: các phần cách nhau bằng dấu phẩy, cuối tên là (trọng lượng x số gói) —
/// vd «Tôm TCT PTO tẩm bột Uchiko (An An), IQF, Chính, Có HC (NPP, E500), JAPAN, MATSUOKA, R00, 11.8gr (1 kg x 10 gói)».
/// Các bản trước ghép bằng « • » rồi LƯU vào Danh mục mã hàng / trang nhập → chỗ đọc tên đã lưu gọi <see cref="Phay"/>.
/// </summary>
public static class TenHang
{
    private const RegexOptions I = RegexOptions.IgnoreCase;
    // đoạn 9: "1.0 kg/gói", "5 lb", "300 gr/gói" ("11.8gr" không có «/gói» là Size)
    private static readonly Regex ReTl = new(@"^\d+(?:[.,]\d+)?\s*(?:(?:kg|lbs?|oz)\b|gr?\s*/)", I);
    // đoạn 10: "10 gói/thùng", "10túi/ctn", "5 gói /thùng", "10 gói"
    private static readonly Regex ReGoi = new(@"^\d+\s*(?:\p{L}+\s*/\s*(?:thùng|ctn|bdl|kiện)|(?:gói|túi)\s*$)", I);
    private static readonly HashSet<string> Trong = new(StringComparer.OrdinalIgnoreCase) { "Không có", "X", "XX", "XXX", "XXXX" };

    /// <summary>Đuôi tên: " (9 kg x 1 gói)"; không có trọng lượng → rỗng.</summary>
    public static string Duoi(string tl, string goi)
    {
        var w = Regex.Replace(Regex.Replace(tl, @"\s*/\s*gói\s*$", "", I), @"^(\d+)\.0+(?=\s|$)", "$1").Trim();
        var q = Regex.Replace(goi, @"\s*/\s*thùng.*$", "", I).Trim();
        return w.Length > 0 && q.Length > 0 ? $" ({w} x {q})" : w.Length > 0 ? $" ({w})" : "";
    }

    /// <summary>Tên theo mã 21 ký tự; đoạn chưa khai báo thì bỏ qua (khác <see cref="ChungTuService.Compose"/> = báo lỗi). Mã sai độ dài → rỗng.</summary>
    public static string Ghep(string? ma, Func<int, string, string?> tra)
    {
        var c = ChungTuService.Compose(ma, tra); if (c.Ok) return c.Ten;
        var m = ChungTuService.NormMa(ma); if (m.StartsWith("TPC-")) m = m[4..];
        if (m.Length != TongHopService.CodeLength) return "";
        string P(int seg, int len)
        {
            var s = m.Substring(TongHopService.Offset(seg), len);
            return s.All(ch => ch == 'X') ? "" : tra(seg, s)?.Trim() ?? "";
        }
        var p = TongHopService.Segs.ToDictionary(s => s.Seg, s => P(s.Seg, s.Length));
        return Noi(Enumerable.Range(1, 8).Select(i => p[i]), p[9], p[10]);
    }

    /// <summary>Tên đã lưu kiểu cũ «A • B • 1.0 kg/gói • 10 gói/thùng» → «A, B (1 kg x 10 gói)». Tên không có « • » giữ nguyên từng chữ.</summary>
    public static string Phay(string? ten)
    {
        if (ten is null) return "";
        if (!ten.Contains(" • ", StringComparison.Ordinal)) return ten;
        var a = ten.Split('•').Select(x => x.Trim()).Where(x => x.Length > 0 && !Trong.Contains(x)).ToList();
        string Lay(Func<string, bool> dung) { if (a.Count < 2 || !dung(a[^1])) return ""; var x = a[^1]; a.RemoveAt(a.Count - 1); return x; }
        var goi = Lay(ReGoi.IsMatch); var tl = Lay(ReTl.IsMatch);
        return Noi(a, tl, goi);
    }

    private static string Noi(IEnumerable<string> phan, string tl, string goi)
    {
        var duoi = Duoi(tl, goi);
        if (duoi.Length == 0 && goi.Length > 0) phan = phan.Append(goi);
        return (string.Join(", ", phan.Where(x => x.Length > 0)) + duoi).Trim();
    }
}
