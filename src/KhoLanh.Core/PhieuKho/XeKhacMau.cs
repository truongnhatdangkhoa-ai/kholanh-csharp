using System.Text;
using System.Text.RegularExpressions;

namespace KhoLanh.Core.PhieuKho;

/// <summary>
/// 1.512 — đọc thông tin xe viết KHÁC MẪU (người khác gửi: «Xe: 51c12399», «ĐT 0900000010», «TX nguyen van a», «Cont: YMLU1234567»,
/// «Seal: YMAW111222», nhiều mục trên 1 dòng, thiếu dấu hai chấm). Chỉ điền mục mà mẫu chuẩn (<see cref="PhieuKhoCore.ParseXeEmail"/>) chưa đọc được,
/// và chỉ nhận giá trị ĐÚNG DẠNG (số cont 4 chữ + 7 số, biển số xe, số điện thoại…) nên «Cont: 40RF», «Xe: 2 chiếc» không bị nhận nhầm.
/// </summary>
public static class XeKhacMau
{
    private const RegexOptions I = RegexOptions.IgnoreCase | RegexOptions.CultureInvariant;
    private const string ContPat = @"(?<![A-Za-z0-9])[A-Za-z]{4}[ .\-]?\d{3}[ .]?\d{3}[ .\-/]?\d(?![A-Za-z0-9])";
    private const string BienPat = @"(?<![A-Za-z0-9])\d{2}[ \-]?[A-Za-z]{1,2}\d?[ .\-]{0,3}(?:\d{3}[.\- ]?\d{2}|\d{4})(?![A-Za-z0-9])";
    private const string SdtPat = @"(?<![A-Za-z0-9])(?:\+?84|0)(?:[ .\-]?\d){8,10}(?![A-Za-z0-9])";
    private const string MaPat = @"(?<![A-Za-z0-9])(?=[A-Za-z\-/]*\d)[A-Za-z0-9][A-Za-z0-9\-/]{3,}";
    private const string Noi = @"\s*[:：=.\-]*\s*";
    private static readonly Regex Cont = new(ContPat), Bien = new(BienPat), Sdt = new(SdtPat);
    // nhãn dò trên chữ đã bỏ dấu (cùng độ dài với chữ gốc)
    private static readonly Regex LCont = new(@"\b(?:container|cont|cnt|cong)\b(?:\s*(?:so|no)\b\.?)?" + Noi + "(?<v>" + ContPat + ")", I);
    private static readonly Regex LXe = new(@"\b(?:xe|bien so|bien kiem soat|bien|bks|bsx|dau keo)\b(?:\s*(?:so|xe)\b)?" + Noi + "(?<v>" + BienPat + ")", I);
    private static readonly Regex LSdt = new(@"\b(?:dien thoai|sdt|dtdd|dt|phone|tel|mobile|di dong|lien he|lh)\b(?:\s*(?:cua\s*)?(?:tai xe|lai xe|tx)\b)?" + Noi + "(?<v>" + SdtPat + ")", I);
    private static readonly Regex LSeal = new(@"\b(?:seal|niem chi|kep chi|so chi|chi(?=\s*[:：]))\b(?:\s*(?:so|no)\b\.?)?" + Noi + "(?<v>" + MaPat + ")", I);
    private static readonly Regex LBook = new(@"\b(?:booking|bkg|bk|book)\b(?:\s*(?:so|no)\b\.?)?" + Noi + "(?<v>" + MaPat + ")", I);
    private static readonly Regex LNhiet = new(@"\b(?:nhiet do|nhiet|temp(?:erature)?)\b[^\n\d+−\-]{0,30}(?<v>[+−\-]?\s*\d{1,2}(?:[.,]\d)?(?!\d))", I);
    private static readonly Regex LTx = new(@"(?:^|[,;|/•*(+\-]|\s{2,})\s*(?:(?:ho (?:va )?)?ten\s+)?(?:tai xe|lai xe|bac tai|tx|driver)\b(?<hai>\s*[:：=\-]+)?\s*(?<v>[^\n,;|/(\d:：]{2,60})", I | RegexOptions.Multiline);
    private static readonly Regex LTen = new(@"^\s*[•*\-]?\s*(?:ho (?:va )?ten|ten)(?<hai>\s*[:：=]+)\s*(?<v>[^\n,;|/(\d:：]{2,60})", I | RegexOptions.Multiline);
    private static readonly Regex HetThu = new(@"^\s*(?:thanks|thank you|tran trong|best regards|regards|cam on|--+)", I | RegexOptions.Multiline);
    private static readonly Regex NhanSau = new(@"\s*[,;|/–\-]?\s*\b(?:(?:so|bien)\s+)?(?:xe|cont|container|seal|booking|sdt|dt|dien thoai|tx|tai xe|nhiet do)\b[^:：\n]{0,20}[:：].*$", I);
    private static readonly HashSet<string> KhongPhaiTen = new() { "sẽ", "đã", "đang", "đến", "tới", "gọi", "không", "chưa", "cần", "này", "vào", "xe", "cont", "seal", "sẵn", "chờ" };

    /// <summary>Bỏ dấu, GIỮ nguyên độ dài (vị trí tìm được dùng thẳng trên chữ gốc đã chuẩn hóa NFC).</summary>
    private static string BoDau(string nfc)
    {
        var sb = new StringBuilder(nfc.Length);
        foreach (var c in nfc) sb.Append(c == 'đ' ? 'd' : c == 'Đ' ? 'D' : c < 128 ? c : c.ToString().Normalize(NormalizationForm.FormD)[0]);
        return sb.ToString();
    }
    private static string Than(string text)
    {
        var s = (text ?? "").Normalize(NormalizationForm.FormC).Replace('\u00a0', ' ').Replace("\r", "");
        var m = HetThu.Match(BoDau(s)); return m.Success && m.Index > 0 ? s[..m.Index] : s;   // bỏ chữ ký (có số điện thoại công ty)
    }

    /// <summary>Các số cont khác nhau trong thư (viết liền, chữ hoa).</summary>
    public static List<string> SoCont(string text) => Cont.Matches(Than(text)).Select(m => Gon(m.Value)).Distinct().ToList();
    private static string Gon(string v) => Regex.Replace(v, @"[\s.\-/]+", "").ToUpperInvariant();
    public static bool LaCont(string v) => Regex.IsMatch(Gon(v ?? ""), @"^[A-Z]{4}\d{7}$");

    /// <summary>Giá trị mẫu chuẩn vừa đọc còn dính mục khác cùng dòng («Số cont: A / Seal: B») → cắt lại đúng mục.</summary>
    public static string CatMuc(string khoa, string v)
    {
        var x = v.Normalize(NormalizationForm.FormC); var m = NhanSau.Match(BoDau(x));
        if (m.Success && m.Index > 0) x = x[..m.Index].Trim();
        if (khoa == "cont" && Cont.Match(x) is { Success: true } c && c.Length < x.Length) return c.Value;
        if (khoa == "soXe" && Cont.IsMatch(x) && Bien.Match(x) is { Success: true } b) return b.Value;
        if (khoa == "seal" && Cont.Match(x) is { Success: true } s && s.Length < x.Length) return x.Remove(s.Index, s.Length).Trim(' ', '/', '-', ',', ';');
        return x;
    }

    /// <summary>Điền các mục còn thiếu của <paramref name="o"/> (khóa như <see cref="PhieuKhoCore.XeFields"/>).</summary>
    public static void Them(string text, Dictionary<string, string> o)
    {
        var s = Than(text); var t = BoDau(s);
        string Goc(Group g) => s.Substring(g.Index, g.Length).Trim();
        bool Thieu(string k) => !o.ContainsKey(k);
        if (Thieu("cont"))
        {
            if (LCont.Match(t) is { Success: true } m) o["cont"] = Gon(m.Groups["v"].Value);
            else if (SoCont(text).Where(x => x[3] is 'U' or 'J' or 'Z').ToList() is { Count: 1 } l) o["cont"] = l[0];   // không nhãn: chỉ khi đúng dạng số cont quốc tế
        }
        if (Thieu("seal"))
            foreach (Match m in LSeal.Matches(t))
            {
                var v = Goc(m.Groups["v"]);
                if (Cont.Match(v + s[(m.Groups["v"].Index + m.Groups["v"].Length)..].Split('\n')[0]) is { Success: true, Index: 0 } c)
                {
                    // «Cont/Seal: YMLU1234567 / YMAW111222»
                    var sau = s[(m.Groups["v"].Index + c.Length)..].Split('\n')[0];
                    if (Regex.Match(sau, @"^[\s/,;\-]+(" + MaPat + ")") is not { Success: true } k) continue;
                    v = k.Groups[1].Value;
                }
                v = v.Trim('-', '/'); if (v.Count(char.IsDigit) < 3) continue;
                o["seal"] = v.ToUpperInvariant(); break;
            }
        if (Thieu("booking") && LBook.Match(t) is { Success: true } bk && !Cont.IsMatch(bk.Groups["v"].Value) && bk.Groups["v"].Value.Count(char.IsDigit) >= 3) o["booking"] = Goc(bk.Groups["v"]).ToUpperInvariant();
        if (Thieu("soXe"))
        {
            var m = LXe.Match(t); var v = m.Success ? m.Groups["v"].Value : "";
            if (v.Length == 0) v = Bien.Matches(t).Select(x => x.Value).FirstOrDefault(x => !o.Values.Any(y => y.Contains(x, StringComparison.OrdinalIgnoreCase))) ?? "";
            if (v.Length > 0) o["soXe"] = Regex.Replace(v, @"\s+", "").ToUpperInvariant();
        }
        if (Thieu("sdt"))
        {
            var m = LSdt.Match(t); var v = m.Success ? m.Groups["v"].Value : "";
            if (v.Length == 0)   // không nhãn: chỉ lấy số nằm cùng dòng với tài xế / xe / cont
                v = t.Split('\n').Where(l => Regex.IsMatch(l, @"\b(?:tai xe|lai xe|bac tai|tx|driver|xe|cont)\b", I)).Select(l => Sdt.Match(l)).FirstOrDefault(x => x.Success)?.Value ?? "";
            if (v.Length > 0) o["sdt"] = Regex.Replace(v, @"[^\d+]", "");
        }
        if (Thieu("taiXe"))
            foreach (var m in LTx.Matches(t).Concat(LTen.Matches(t)))
            {
                var v = Goc(m.Groups["v"]); var c = Regex.Match(BoDau(v), @"\s+-|\s*\b(?:so xe|so dt|sdt|dt|dien thoai|xe|cont|seal|so)\b", I); if (c.Success) v = v[..c.Index];
                v = Regex.Replace(v, @"\s+", " ").Trim(' ', '.', '-', '+'); var chu = v.Split(' ', StringSplitOptions.RemoveEmptyEntries);
                if (v.Length < 2 || v.Length > 40 || chu.Length > 6 || !v.All(x => char.IsLetter(x) || x is ' ' or '.' or '\'')) continue;
                if (!m.Groups["hai"].Success && chu.Any(x => KhongPhaiTen.Contains(x.ToLowerInvariant()))) continue;
                o["taiXe"] = v; break;
            }
        else if (o.TryGetValue("sdt", out var so) && Sdt.Match(o["taiXe"]) is { Success: true } p && Regex.Replace(p.Value, @"[^\d+]", "") == so && p.Index > 1)
            o["taiXe"] = o["taiXe"][..p.Index].Trim(' ', '-', '(', ',', '/', ':');
        if (Thieu("nhietDo") && LNhiet.Match(t) is { Success: true } nd) o["nhietDo"] = Regex.Replace(Goc(nd.Groups["v"]), @"\s+", "").Replace('−', '-') + "℃";
    }
}
