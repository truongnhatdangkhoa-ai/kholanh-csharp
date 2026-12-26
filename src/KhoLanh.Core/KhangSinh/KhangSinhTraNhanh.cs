using System.Text.RegularExpressions;
using static KhoLanh.Core.KhangSinh.KhangSinhCore;

namespace KhoLanh.Core.KhangSinh;

/// <summary>
/// 1.494 — Tra nhanh kháng sinh ở Tổng quan: mỗi lô MỘT dòng (kết quả lần 1 + kiểm lại mới nhất).
/// Hiểu ô tìm giống «Tìm nhanh» của Kết quả kháng sinh (<see cref="KhangSinhCore.Match"/>); riêng gõ mỗi con số thì chỉ dò theo số lô
/// (không dò cả ngày / ghi chú), đúng số lô xếp trước.
/// </summary>
public static class KhangSinhTraNhanh
{
    /// <param name="GoiY">Khác rỗng: KHÔNG có lô nào khớp đủ, <see cref="Dong"/> là các dòng gần đúng (cùng lô khác ngày, hoặc cùng ngày khác lô).</param>
    public sealed record KetQua(List<Row> Dong, int Tong, string GoiY = "");

    public static KetQua Tim(IEnumerable<Rec> recs, string? q, int max = 8)
    {
        q = (q ?? "").Trim(); var tat = recs as IReadOnlyCollection<Rec> ?? recs.ToList();
        var kq = Loc(tat, q, max);
        if (kq.Tong > 0 || tat.Count == 0) return kq;
        // 1.496: gõ lô + ngày mà không có đúng cặp đó → chỉ ra lô ấy có những ngày nào, không thì ngày ấy có những lô nào
        var tu = q.Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries);
        string ngay = string.Join(" ", tu.Where(x => LaNgay.IsMatch(x))), con = string.Join(" ", tu.Where(x => !LaNgay.IsMatch(x)));
        if (ngay.Length == 0 || con.Length == 0) return kq;
        var g = Loc(tat, con, max); if (g.Tong > 0) return g with { GoiY = $"Không có «{con}» ngày {ngay}. Các ngày khác của «{con}»:" };
        g = Loc(tat, ngay, max); return g.Tong > 0 ? g with { GoiY = $"Không có «{con}» ngày {ngay}. Các lô khác ngày {ngay}:" } : kq;
    }
    private static readonly Regex LaNgay = new(@"^\d{1,2}[/.\-]\d{1,2}(?:[/.\-]\d{2,4})?$");

    private static KetQua Loc(IEnumerable<Rec> recs, string q, int max)
    {
        // bản ghi chỉ có kiểm lại (chưa có lần 1) vẫn hiện, ô lần 1 để trống
        var rows = Sort(recs.Select(r => new Row
        {
            R = r, Date = r.Date, Batch = r.Batch, Note = r.Note, SavedAt = r.SavedAt, GroupDate = r.GroupDateL1,
            Dat = r.HasLan1 ? r.Dat : "", KyHieu = r.HasLan1 ? r.KyHieu : "", Inputs = r.Inputs,
        }), ModeL1);
        if (q.Length > 0)
        {
            var so = Regex.IsMatch(q, @"^\d+$");
            var m = Match(q); var key = LoKey(q);
            rows = rows.Where(r => so ? r.Batch.Contains(q, StringComparison.Ordinal) || LoKey(r.Batch) == key : m.Test(r)).ToList();
            if (so) rows = rows.OrderBy(r => LoKey(r.Batch) == key ? 0 : 1).ToList();   // OrderBy giữ nguyên thứ tự ngày trong từng phần
        }
        return new(rows.Take(max).ToList(), rows.Count);
    }

    /// <summary>Loại nhãn để tô màu: mỗi thị trường một màu cố định.</summary>
    public enum Loai { Nhat, Asc, Eu, My, Hq, Mks, KhongDat, Khac }

    /// <summary>"ĐẠT NHẬT, ASC-A,B, HQ" → NHẬT · ASC-A,B · HQ. Chữ lạ giữ nguyên thành nhãn «Khác», không bỏ mất.</summary>
    public static List<(string Chu, Loai Loai)> Nhan(string? dat)
    {
        var t = (dat ?? "").Trim(); if (t.Length == 0) return new();
        var up = t.Normalize(System.Text.NormalizationForm.FormC).ToUpperInvariant();
        if (up.Contains("KHÔNG ĐẠT")) return new() { (up, Loai.KhongDat) };
        up = Regex.Replace(up, @"ASC-A\s*,\s*B(?!\w)", "ASC-A+B");
        return up.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries)
            .Select(x => Regex.Replace(x.Trim(), @"^ĐẠT\s+", "").Trim()).Where(x => x.Length > 0)
            .Select(x => (x.Replace("ASC-A+B", "ASC-A,B"), LoaiOf(x))).ToList();
    }
    private static Loai LoaiOf(string x) =>
        x.StartsWith("NHẬT") ? Loai.Nhat : x.StartsWith("ASC") ? Loai.Asc : x.StartsWith("EU") ? Loai.Eu : x.StartsWith("MỸ") ? Loai.My
        : x.StartsWith("HQ") ? Loai.Hq : x.StartsWith("MKS") ? Loai.Mks : Loai.Khac;
}
