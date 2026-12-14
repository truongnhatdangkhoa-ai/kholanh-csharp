using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Entry;

public sealed partial class EntryService
{
    /// <summary>1.423: một ô sửa theo TÊN CỘT (bỏ dấu, vd «lsx») ở dòng của trang — dùng cho LSX của dòng đã xuất ở tab Xuất của Gia công.</summary>
    public record OEdit(string PageId, int Row, string Header, string Old, string New);

    /// <summary>
    /// 1.423: ghi các ô <see cref="OEdit"/> (kể cả dòng đã xuất đang khóa ở giao diện) — bắt buộc lý do, một nhật ký cho cả lượt.
    /// Bỏ qua (trả về danh sách) khi trang / dòng / cột không còn, cột là công thức, hoặc giá trị hiện tại ≠ <c>Old</c> (máy khác vừa sửa).
    /// </summary>
    public (int Cells, List<string> Conflicts) SuaO(IReadOnlyList<OEdit> edits, string lyDo)
    {
        Require(Perm.Edit);
        if (string.IsNullOrWhiteSpace(lyDo)) throw new BusinessException("Cần nhập lý do sửa.");
        var all = Pages(false).ToDictionary(p => p.Id);
        var conflicts = new List<string>(); var detail = new List<string>(); var n = 0;
        foreach (var g in edits.GroupBy(e => e.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { conflicts.Add($"Trang đã bị xóa ({g.Count()} ô)"); continue; }
            var data = LoadWithColors(p); var any = false;
            foreach (var e in g)
            {
                var tag = $"{p.Name} #{e.Row + 1}";
                var c = HdrCol(p.Columns, GridFilter.Fold(e.Header).Trim());
                if (c < 0 || p.Columns[c].Formula.Length > 0) { conflicts.Add($"{tag}: trang không có cột «{e.Header}»"); continue; }
                if (e.Row < 0 || e.Row >= data.Count) { conflicts.Add(tag + ": không còn dòng này"); continue; }
                if ((data[e.Row][c] ?? "").Trim() != (e.Old ?? "").Trim()) { conflicts.Add($"{tag}: đã đổi ở trang nguồn (đang là «{data[e.Row][c]}»)"); continue; }
                if ((e.New ?? "").Trim() == (e.Old ?? "").Trim()) continue;
                data[e.Row][c] = (e.New ?? "").Trim(); any = true; n++;
                detail.Add($"{tag} {p.Columns[c].Header}: «{e.Old}» → «{e.New}»");
            }
            if (any) Save(p, p.Columns, data.Select(r => (IReadOnlyList<string>)r).ToList());
        }
        if (n > 0) _audit.Log(_session.Username, _ten + ": sửa dòng đã xuất", $"{n} ô — lý do: {lyDo.Trim()} — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : ""));
        return (n, conflicts);
    }
}
