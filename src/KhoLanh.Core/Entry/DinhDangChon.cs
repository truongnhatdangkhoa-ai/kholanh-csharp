namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.542: lựa chọn của hộp «Định dạng ô…» (chuột phải bảng nhập / Ctrl+1): mỗi mục null = giữ nguyên như ô đang có.
/// Kiểu chữ: true bật / false tắt. Màu: "" = bỏ màu, mã màu (<see cref="CellColors.Palette"/> hoặc #RRGGBB) = tô.
/// </summary>
public sealed record DinhDangChon(bool? Dam = null, bool? Nghieng = null, bool? GachChan = null, bool? GachNgang = null, string? Nen = null, string? Chu = null)
{
    public bool TrongKhong => Dam is null && Nghieng is null && GachChan is null && GachNgang is null && Nen is null && Chu is null;

    /// <summary>Áp lên chuỗi kiểu của 1 dòng (cột ẩn màu ô) cho các cột <paramref name="keys"/>.</summary>
    public string ApDung(string? cur, IReadOnlyCollection<string> keys)
    {
        var s = cur ?? "";
        if (keys.Count == 0) return s;
        if (Dam is { } b) s = CellColors.SetStyle(s, keys, CellColors.Bold, b);
        if (Nghieng is { } i) s = CellColors.SetStyle(s, keys, CellColors.Italic, i);
        if (GachChan is { } u) s = CellColors.SetStyle(s, keys, CellColors.Underline, u);
        if (GachNgang is { } t) s = CellColors.SetStyle(s, keys, CellColors.Strike, t);
        if (Nen is { } n) s = CellColors.Set(s, keys, n);
        if (Chu is { } c) s = CellColors.SetFg(s, keys, c);
        return s;
    }
}
