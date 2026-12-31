using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TongHop;

namespace KhoLanh.Core.RaDong;

/// <summary>
/// 1.378 — nhận cột file nạp của Báo cáo rã đông theo TÊN (trước đây: cột Net phải tên đúng "Net", không thấy thì lấy CỘT SỐ ĐẦU TIÊN;
/// cột ngày = cột ĐẦU TIÊN có chữ "ngày" → file đổi tên cột Net / đổi thứ tự "Ngày SX" lên trước "Ngày chứng từ" là lưu sai im lặng).
/// Nay: tên đồng nghĩa có sẵn (<see cref="Defs"/>) + tên gọi khác người dùng đã chọn (<see cref="CotNap"/>, sheet NapAlias của db bao-cao-ra-dong)
/// được đổi về tên chuẩn ngay khi đọc; cột Ngày chọn theo thứ tự ưu tiên, không chắc thì để trống và màn hình hỏi (<see cref="CanChon"/>).
/// </summary>
public static class RaDongCot
{
    public const string Ma = "Mã hàng", Ngay = "Ngày chứng từ", Net = "Net";

    /// <summary>Cột module cần + tên đồng nghĩa (so theo <see cref="MauFile.Key"/>). KHÔNG có "TLg Net" (đó là kg / kiện, không phải tổng Net).</summary>
    public static readonly MauFile.Cot[] Defs =
    {
        new(Ma, "Mã HH", "Mã SP", "Mã sản phẩm", "Item code"),
        new(Ngay, "Ngày CT", "Ngày", "Ngày xuất", "Ngày xuất kho", "Date"),
        new(Net, "Net (kg)", "Net kg", "Tổng Net", "Tổng Net (kg)", "KL Net", "Khối lượng Net", "Trọng lượng Net", "Tổng kg", "Tổng khối lượng"),
    };

    private static string K(string? s) => MauFile.Key(s);

    /// <summary>Cột ngày "phụ" — không bao giờ tự lấy làm ngày xuất (ngày sản xuất, hết hạn, nhập…).</summary>
    private static bool NgayPhu(string k) =>
        new[] { "sx", "sanxuat", "nsx", "hethan", "hsd", "hansudung", "handung", "nhap", "donggoi", "sinh", "capnhat" }.Any(k.Contains);

    private static bool LaNgay(string k) => k.Contains("ngay") || k.Contains("date");

    /// <summary>
    /// Đổi tiêu đề về tên chuẩn: tên đồng nghĩa có sẵn trước, rồi tên gọi khác đã nhớ. Không đổi khi file đã có cột mang đúng tên chuẩn
    /// (tránh 2 cột cùng tên). Trả số cột đã đổi.
    /// </summary>
    public static int ChuanHoa(List<string> headers, IReadOnlyDictionary<string, List<string>>? alias)
    {
        var n = 0;
        foreach (var d in Defs)
        {
            if (headers.Any(h => K(h) == K(d.Label))) continue;
            var want = d.Alias.Select(K).ToList();
            // theo thứ tự ưu tiên của danh sách đồng nghĩa ("Ngày CT" trước "Ngày")
            var i = want.Select(w => headers.FindIndex(h => K(h) == w)).FirstOrDefault(x => x >= 0, -1);
            if (i < 0) continue;
            headers[i] = d.Label; n++;
        }
        if (alias is { Count: > 0 })
        {
            var row = headers.ToArray();
            n += CotNap.Ap(new List<string[]> { row }, alias, Defs);
            for (var i = 0; i < row.Length; i++) headers[i] = row[i];
        }
        return n;
    }

    /// <summary>Dòng có cột Mã hàng (theo tên, tên đồng nghĩa, hoặc tên gọi khác đã nhớ) → dòng tiêu đề.</summary>
    public static bool LaDongTieuDe(IEnumerable<string> cells, IReadOnlyDictionary<string, List<string>>? alias)
    {
        var names = new[] { Ma }.Concat(Defs[0].Alias).Concat(alias is not null && alias.TryGetValue(K(Ma), out var l) ? l : new()).Select(K).ToHashSet();
        return cells.Any(c => { var n = TongHopService.NormSearch(c); return n.Contains("ma hang") || names.Contains(K(c)); });
    }

    /// <summary>Cột ngày xuất: "Ngày chứng từ" › "Ngày CT" › "Ngày" › "Date" › "Ngày xuất"; không có thì chỉ lấy khi có ĐÚNG 1 cột ngày không phải ngày phụ. "" = không chắc / không có.</summary>
    public static string FindNgay(IReadOnlyList<string> headers)
    {
        var keys = headers.Select(K).ToList();
        foreach (var p in new[] { "ngaychungtu", "ngayct", "ngay", "date", "ngayxuat", "ngayxuatkho" })
        {
            var i = keys.IndexOf(p);
            if (i >= 0) return headers[i];
        }
        var cand = headers.Where(h => LaNgay(K(h)) && !NgayPhu(K(h))).Distinct().ToList();
        return cand.Count == 1 ? cand[0] : "";
    }

    // ------------------------------------------------------------------ 1.530: loại chứng từ

    /// <summary>Cột loại chứng từ của file tổng; "" = file không có.</summary>
    public static string FindLoai(IReadOnlyList<string> headers)
    {
        foreach (var p in new[] { "loaichungtu", "loaict", "loaiphieu" })
            if (headers.FirstOrDefault(h => K(h) == p) is { } h0) return h0;
        return "";
    }

    /// <summary>«Xuất xả» — cùng cách nhận với Đối chiếu hàng ngày (bỏ dấu, hoa / thường, ký tự rác «_x000d_», xuống dòng); nhận thêm «Xuất rã đông».</summary>
    public static bool LaXuatXa(string loai) => DcxEngine.SlotOfLoai(loai) == "radong" || DcxEngine.NormLoai(loai) == "xuat ra dong";

    /// <summary>Tên loại để hiện: bỏ «_x000d_», gộp khoảng trắng.</summary>
    public static string SachLoai(string s) => Regex.Replace(Regex.Replace(s, "_x000d_", " ", RegexOptions.IgnoreCase), @"\s+", " ").Trim();

    /// <summary>Ô đầu của dòng không có mã hàng là tên nhóm («Xuất xả», «Nhập …») → tên đã làm sạch; không phải → "".</summary>
    public static string TenNhom(string s) => DcxEngine.NormLoai(s) is var k && (k.StartsWith("xuat ", StringComparison.Ordinal) || k.StartsWith("nhap ", StringComparison.Ordinal)) ? SachLoai(s) : "";

    /// <summary>Mọi cột có chữ ngày / date (để người dùng chọn khi <see cref="FindNgay"/> không chắc).</summary>
    public static List<string> CotNgay(IReadOnlyList<string> headers) => headers.Where(h => LaNgay(K(h))).Distinct().ToList();

    /// <summary>
    /// Cột cần người dùng chọn trước khi dùng số liệu: Ngày (có cột ngày nhưng không chắc cột nào) · Net (không có cột Net và không tự tính được từ Số lượng × Trọng lượng).
    /// </summary>
    public static List<MauFile.Cot> CanChon(RaDongService.Data d, RaDongService.Groups g)
    {
        var o = new List<MauFile.Cot>();
        if (!g.HasDate && CotNgay(d.Headers).Count > 0) o.Add(Defs[1]);
        if (g.NetCol.Length == 0) o.Add(Defs[2]);
        return o;
    }

    /// <summary>
    /// Kiểm bằng chính dữ liệu: ô Net / Số lượng có chữ nhưng không phải số (đang bị tính 0), ô ngày không đọc được,
    /// dòng có đủ Số lượng · Trọng lượng · Net mà Net ≠ SL × TL (lệch &gt; 1 % và &gt; 0,5 kg) — dấu hiệu nhận nhầm cột.
    /// </summary>
    public static List<string> KiemSo(RaDongService.Data d, RaDongService.Groups g, string slCol)
    {
        var o = new List<string>();
        static string S(JsonNode? n) => RaDongService.S(n).Trim();
        static double? Num(JsonNode? n) => RaDongService.Num(n);
        int badNet = 0, badSl = 0, badNgay = 0, lech = 0, du = 0;
        var netGoc = g.NetCol.Length > 0 && d.Headers.Contains(g.NetCol);
        foreach (var r in d.Rows)
        {
            if (netGoc && S(r.GetValueOrDefault(g.NetCol)).Length > 0 && Num(r.GetValueOrDefault(g.NetCol)) is null) badNet++;
            if (slCol.Length > 0 && S(r.GetValueOrDefault(slCol)).Length > 0 && Num(r.GetValueOrDefault(slCol)) is null) badSl++;
            if (g.HasDate && S(r.GetValueOrDefault(g.DateCol)).Length > 0 && !RaDongService.IsoOk(RaDongService.DmyToIso(TongHopService.FormatDate(r.GetValueOrDefault(g.DateCol))))) badNgay++;
            if (netGoc && slCol.Length > 0 && g.WeightCol.Length > 0
                && Num(r.GetValueOrDefault(g.NetCol)) is { } net && Num(r.GetValueOrDefault(slCol)) is { } sl && Num(r.GetValueOrDefault(g.WeightCol)) is { } tl && sl != 0 && tl != 0)
            {
                du++;
                if (Math.Abs(net - sl * tl) > Math.Max(0.5, Math.Abs(net) * 0.01)) lech++;
            }
        }
        if (badNet > 0) o.Add($"{badNet} ô cột “{g.NetCol}” không phải số — đang tính 0.");
        if (badSl > 0) o.Add($"{badSl} ô cột “{slCol}” không phải số — đang tính 0.");
        if (badNgay > 0) o.Add($"{badNgay} ô cột “{g.DateCol}” không đọc được ngày — các dòng này vào nhóm “(Không có ngày)”.");
        if (lech > 0) o.Add($"{lech}/{du} dòng có Net khác Số lượng × {g.WeightCol} — kiểm tra lại cột Net có đúng không.");
        return o;
    }
}
