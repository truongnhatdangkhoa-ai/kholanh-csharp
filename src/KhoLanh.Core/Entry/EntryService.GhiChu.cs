using System.Text.Json.Nodes;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.461: phần riêng của module GHI CHÚ (Công cụ › Ghi chú) — cùng lõi trang với Nhập liệu, database riêng <see cref="GhiChuDb"/>.
/// Mỗi trang có người tạo (<see cref="PageInfo.Owner"/>) và mức chia sẻ (<see cref="PageInfo.Share"/>), lõi kiểm ở mọi thao tác.
/// Database khác không ghi 2 trường này nên không bị ảnh hưởng.
/// </summary>
public sealed partial class EntryService
{
    public const string GhiChuDb = "ghi-chu", GhiChuPerm = "ghichu";
    /// <summary>Mọi người xem và sửa · Mọi người xem, chỉ người tạo sửa · Chỉ người tạo thấy.</summary>
    public const string ShareAll = "", ShareXem = "xem", ShareRieng = "rieng";
    public const int GhiChuCols = 26;

    /// <summary>Trang ghi chú trống: 26 cột A–Z, gõ tự do.</summary>
    public static readonly Template GhiChuTpl = new("ghi-chu", "Ghi chú", Enumerable.Range(0, GhiChuCols).Select(i => new GridColumn("c" + i, GridModel.ColumnName(i), 100)).ToList(), true);

    /// <summary>Bộ trang này có phân người tạo / chia sẻ từng trang không (chỉ Ghi chú).</summary>
    private bool CoChu => Db == GhiChuDb;

    public bool IsOwner(PageInfo p) => p.Owner.Length == 0 || p.Owner.Equals(_session.Username, StringComparison.OrdinalIgnoreCase);
    public bool CanSee(PageInfo p) => p.Share != ShareRieng || IsOwner(p);
    /// <summary>Sửa được nội dung / tên trang.</summary>
    public bool CanEditPage(PageInfo p) => CanEdit && (p.Share == ShareAll || IsOwner(p));
    /// <summary>Đưa vào thùng rác / khôi phục: người sửa được trang, hoặc Quản trị (trang thấy được).</summary>
    public bool CanDeletePage(PageInfo p) => CanEdit && CanSee(p) && (CanEditPage(p) || Roles.IsAdmin(_session.Role));
    /// <summary>Xóa hẳn: chỉ người tạo hoặc Quản trị (trang thấy được).</summary>
    public bool CanPurgePage(PageInfo p) => CanEdit && CanSee(p) && (IsOwner(p) || Roles.IsAdmin(_session.Role));

    /// <summary>Kiểm quyền theo bản MỚI NHẤT của trang trong danh sách (máy khác có thể vừa đổi mức chia sẻ).</summary>
    private void CheckPage(string id, Func<PageInfo, bool> ok, string what)
    {
        if (!CoChu) return;
        var p = ReadArr(ListSheet).OfType<JsonObject>().Where(o => S(o["id"]) == id).Select(ToInfo).FirstOrDefault();
        if (p is null || !CanSee(p)) throw new BusinessException("Trang ghi chú này không còn (đã xóa hẳn hoặc người tạo chuyển thành «Chỉ mình tôi»).");
        if (!ok(p)) throw new BusinessException($"Trang «{p.Name}» do {p.Owner} tạo và chỉ người tạo {what} được.");
    }

    /// <summary>Tên ghi vào nhật ký thao tác (Quản trị đọc được): trang riêng không lộ tên.</summary>
    private string TenNhatKy(PageInfo? p) => p is null ? "" : p.Share == ShareRieng ? "(trang riêng)" : p.Name;

    /// <summary>Đổi mức chia sẻ của trang — chỉ người tạo.</summary>
    public PageInfo SetShare(string id, string share)
    {
        Require(Perm.Edit);
        if (!CoChu) throw new BusinessException("Bộ trang này không có mức chia sẻ.");
        if (share is not (ShareAll or ShareXem or ShareRieng)) throw new BusinessException("Mức chia sẻ không hợp lệ.");
        CheckPage(id, IsOwner, "đổi mức chia sẻ");
        PageInfo? res = null;
        SaveList(l => l.Select(p => p.Id == id ? res = p with { Share = share } : p).ToList());
        _audit.Log(_session.Username, _ten + ": đổi mức chia sẻ", TenNhatKy(res));
        return res ?? throw new BusinessException("Trang ghi chú này không còn.");
    }

    // ------------------------------------------------------------------ tìm theo nội dung

    private readonly Dictionary<string, (string At, string Text)> _textCache = new();

    /// <summary>Các trang có TÊN hoặc NỘI DUNG chứa <paramref name="q"/> (không phân biệt hoa thường, dấu). Trống → trả nguyên danh sách.</summary>
    public List<PageInfo> TimTrang(IReadOnlyList<PageInfo> pages, string q)
    {
        var f = GridFilter.Fold(q).Trim();
        if (f.Length == 0) return pages.ToList();
        return pages.Where(p => GridFilter.Fold(p.Name).Contains(f, StringComparison.Ordinal) || PageText(p).Contains(f, StringComparison.Ordinal)).ToList();
    }

    private string PageText(PageInfo p)
    {
        lock (_textCache) if (_textCache.TryGetValue(p.Id, out var t) && t.At == p.UpdatedAt) return t.Text;
        string s;
        try { s = GridFilter.Fold(string.Join("\n", Load(p).SelectMany(r => r).Where(v => v.Length > 0))); }
        catch (BusinessException) { return ""; }
        lock (_textCache) _textCache[p.Id] = (p.UpdatedAt, s);
        return s;
    }

    // ------------------------------------------------------------------ nhập Excel nguyên trạng

    /// <summary>Đọc 1 trang tính thành trang ghi chú: giữ đúng vị trí ô như file (cột A, B, C…, không tìm dòng tiêu đề), chữ giữ nguyên, thêm cột trống cho đủ 26.</summary>
    public static ExcelDoc ReadGhiChu(string path, string? sheet = null)
    {
        var d = ReadExcelDoc(path, sheet, false);
        var cols = d.Cols.Select((c, i) => new GridColumn("c" + i, GridModel.ColumnName(i), Math.Clamp(c.Width, 60, 320))).ToList();
        while (cols.Count < GhiChuCols) cols.Add(new GridColumn("c" + cols.Count, GridModel.ColumnName(cols.Count), 100));
        var rows = d.Rows.Select(r => r.Concat(Enumerable.Repeat("", Math.Max(0, cols.Count - r.Length))).ToArray()).ToList();
        return d with { Cols = cols, Rows = rows };
    }
}
