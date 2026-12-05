using System.Globalization;
using KhoLanh.Core.Entry;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.327: khoảng thời gian của tab «Xuất kiểm kê». Bắt đầu = giờ tạo trang kiểm kê ĐẦU TIÊN sau bản chốt hiệu lực trước đó (bản đã hủy chốt không tính — hủy rồi chốt lại vẫn cùng một đợt);
/// kết thúc = giờ chốt của bản đang chọn, hoặc bây giờ nếu chưa chốt. Chỉ lấy trang kiểm kê có giờ tạo nằm trong khoảng.
/// </summary>
public static class KiemKeXuat
{
    public sealed record Range(DateTime From, DateTime To, bool Chot, int Ver, string ChotBy, string LyDo);

    public static DateTime? ParseLocal(string? s) =>
        DateTime.TryParse(s, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : null;
    public static DateTime ChotLocal(KiemKeService.Chot c) =>
        DateTime.TryParse(c.At, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var d) ? d.ToLocalTime() : DateTime.Now;

    /// <summary><paramref name="sel"/> = null: đang kiểm kê (chưa chốt) → kết thúc = <paramref name="now"/>.</summary>
    public static Range RangeFor(IReadOnlyList<KiemKeService.Chot> effective, IEnumerable<EntryService.PageInfo> kkPages, KiemKeService.Chot? sel, DateTime now)
    {
        var to = sel is null ? now : ChotLocal(sel);
        DateTime? after = null;
        foreach (var c in effective)
        {
            if (sel is not null && c.Ver >= sel.Ver) continue;
            var t = ChotLocal(c);
            if (t < to && (after is null || t > after)) after = t;
        }
        var from = kkPages.Select(p => ParseLocal(p.CreatedAt)).Where(t => t is not null && (after is null || t > after) && t <= to).Select(t => t!.Value).DefaultIfEmpty(after ?? to).Min();
        return new Range(from, to, sel is not null, sel?.Ver ?? 0, sel?.By ?? "", sel?.LyDo ?? "");
    }

    public static bool InRange(EntryService.PageInfo p, DateTime from, DateTime to) =>
        ParseLocal(p.CreatedAt) is { } t && t >= from && t <= to;
}
