using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.349 — TỰ TÁCH DÒNG khi xuất một phần (người dùng duyệt mẫu 06/12/2026): vị trí A.01.2.3 có 50 kiện, xuất 25 → dòng ① 25 kiện đã xuất (khóa) + dòng ② 25 kiện còn lại
/// (mở, nằm NGAY DƯỚI dòng ①, ghi chú «tách từ dòng n»). Xuất đủ → không tách. Hoàn xuất KHÔNG tự gộp (dễ lỗi); gộp lại bằng <see cref="GopTach"/> do người dùng bấm.
/// Sổ xuất (<c>KkSo</c>) tính tổng theo (trang, Vị trí, Mã hàng) nên hai dòng cùng vị trí + mã vẫn khớp. Net / còn lại là cột công thức nên tự tính lại khi lưu.
/// </summary>
public sealed partial class EntryService
{
    private static int HdrCol(IReadOnlyList<GridColumn> cols, string folded) { for (var i = 0; i < cols.Count; i++) if (GridFilter.Fold(cols[i].Header).Trim() == folded) return i; return -1; }
    private static int ScCol(IReadOnlyList<GridColumn> cols) => HdrCol(cols, "so luong");

    /// <summary>
    /// Đặt xuất <paramref name="q"/> (cộng dồn) cho dòng <paramref name="ri"/>: đủ → ghi SL xuất / ngày; chưa đủ → dòng ri thành phần đã xuất (Số lượng = đã xuất, khóa),
    /// chèn dòng còn lại ngay dưới. Trả true nếu đã chèn dòng mới. Không kiểm tra điều kiện (người gọi kiểm trước).
    /// </summary>
    private static bool ApplyXuatTach(IReadOnlyList<GridColumn> cols, List<string[]> data, int ri, double q, string ngay)
    {
        var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols); var sc = ScCol(cols); var gc = HdrCol(cols, "ghi chu");
        var row = data[ri]; Num(row[sc], out var have); var done = Num(row[x], out var dv) ? dv : 0; var total = done + q;
        row[x] = FmtQ(total); if (nx >= 0) row[nx] = ngay.Trim();
        if (total >= have - 1e-9) return false;
        var rest = (string[])row.Clone();
        for (var c = 0; c < cols.Count; c++) if (cols[c].Formula.Length > 0) rest[c] = "";
        rest[x] = ""; if (nx >= 0) rest[nx] = "";
        rest[^1] = "";   // màu ô không chép sang
        row[sc] = FmtQ(total); rest[sc] = FmtQ(have - total);
        if (gc >= 0) rest[gc] = ($"tách từ dòng {ri + 1} (đã xuất {FmtQ(total)} ngày {ngay.Trim()})" + (row[gc].Length > 0 ? " · " + row[gc] : "")).Trim();
        data.Insert(ri + 1, rest);
        return true;
    }

    /// <summary>Chỉ số dòng mới của khoản chờ sau khi chèn dòng «còn lại» ngay dưới các dòng <paramref name="splits"/> (chỉ số CŨ): dòng bị tách → dòng còn lại, dòng sau → dịch xuống.</summary>
    private static int ShiftRow(int old, IReadOnlyCollection<int> splits) => old < 0 ? old : old + splits.Count(s => s < old) + (splits.Contains(old) ? 1 : 0);

    /// <summary>Cập nhật gợi ý dòng của các khoản chờ thuộc trang <paramref name="pageId"/> sau khi chèn dòng (tính theo dữ liệu TRƯỚC khi chèn).</summary>
    private static void RehintCho(List<ChoItem> cur, string pageId, IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> before, IReadOnlyCollection<int> splits)
    {
        if (splits.Count == 0) return;
        for (var i = 0; i < cur.Count; i++)
        {
            if (cur[i].PageId != pageId) continue;
            var r = ChoFindRow(cols, before, cur[i]); if (r < 0) continue;
            cur[i] = cur[i] with { Row = ShiftRow(r, splits) };
        }
    }

    /// <summary>
    /// «Tách phần còn lại» cho dòng ĐÃ xuất một phần từ trước (Số lượng &gt; SL xuất &gt; 0, đang bị khóa): dòng giữ phần đã xuất (Số lượng = SL xuất), dòng mới ngay dưới = phần còn lại (mở).
    /// Bỏ qua dòng chưa xuất / đã xuất hết. Trả số dòng đã tách.
    /// </summary>
    public XuatResult TachConLai(IEnumerable<(string PageId, int Row)> rows)
    {
        Require(Perm.Edit);
        var all = Pages(false).ToDictionary(p => p.Id); var cur = ChoRaw(); var choChanged = false;
        var n = 0; var skipped = new List<string>(); var detail = new List<string>(); var names = new List<string>();
        foreach (var g in rows.GroupBy(r => r.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { skipped.Add("Trang đã bị xóa"); continue; }
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var sc = ScCol(cols); var ma = XuatKk.MaCol(cols); var vt = EntryRules.VtCol(cols);
            if (x < 0 || sc < 0 || ma < 0) { skipped.Add($"{p.Name}: thiếu cột Số lượng / Số lượng xuất / Mã hàng"); continue; }
            var data = LoadWithColors(p); var before = data.Select(r => (string[])r.Clone()).ToList(); var splits = new List<int>();
            foreach (var ri in g.Select(z => z.Row).Distinct().OrderByDescending(i => i))
            {
                var tag = $"{p.Name} #{ri + 1}";
                if (ri < 0 || ri >= data.Count) { skipped.Add(tag + ": không còn dòng này"); continue; }
                var row = data[ri];
                if (!XuatKk.IsXuat(cols, row)) { skipped.Add(tag + ": chưa xuất"); continue; }
                Num(row[sc], out var have); Num(row[x], out var done);
                if (have - done <= 1e-9) { skipped.Add(tag + ": đã xuất hết, không còn phần còn lại"); continue; }
                var nxc = XuatKk.NgayCol(cols);
                ApplyXuatTach(cols, data, ri, 0, nxc >= 0 ? row[nxc] : "");   // giữ ngày xuất cũ
                if (LsxSauHoan(cols, row, row[^1]) is { } h) data[ri + 1][h.Col] = h.Lsx;   // 1.484: phần còn lại chưa xuất → không mang LSX của lần xuất
                splits.Add(ri); n++;
                detail.Add($"{tag} {(vt >= 0 ? row[vt] : "")} {row[ma]}: giữ {FmtQ(done)} đã xuất, còn lại {FmtQ(have - done)}");
            }
            if (splits.Count == 0) continue;
            RehintCho(cur, p.Id, cols, before, splits); choChanged = true;
            Save(p, cols, data.Select(r => (IReadOnlyList<string>)r).ToList()); names.Add(p.Name);
        }
        if (choChanged) ChoWrite(cur);
        if (n > 0) _audit.Log(_session.Username, _ten + ": tách phần còn lại", $"{n} dòng ({string.Join(", ", names)}) — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : ""));
        return new XuatResult(n, skipped);
    }

    /// <summary>
    /// «Gộp lại»: dòng còn lại <c>Row</c> (chưa xuất) gộp vào dòng NGAY TRÊN nếu cùng Vị trí + Mã hàng và dòng trên đã xuất hết phần của nó (Số lượng = SL xuất) →
    /// dòng trên lấy Số lượng cộng lại (vẫn giữ SL xuất / ngày = trạng thái «xuất một phần» cũ), dòng dưới bị xóa. Khoản chờ trỏ vào dòng bị xóa chuyển lên dòng trên.
    /// </summary>
    public XuatResult GopTach(IEnumerable<(string PageId, int Row)> rows)
    {
        Require(Perm.Edit);
        var all = Pages(false).ToDictionary(p => p.Id); var cur = ChoRaw(); var choChanged = false;
        var n = 0; var skipped = new List<string>(); var names = new List<string>();
        foreach (var g in rows.GroupBy(r => r.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { skipped.Add("Trang đã bị xóa"); continue; }
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var sc = ScCol(cols); var ma = XuatKk.MaCol(cols); var vt = EntryRules.VtCol(cols);
            if (x < 0 || sc < 0 || ma < 0 || vt < 0) { skipped.Add($"{p.Name}: thiếu cột"); continue; }
            var data = LoadWithColors(p); var any = false;
            foreach (var ri in g.Select(z => z.Row).Distinct().OrderByDescending(i => i))
            {
                var tag = $"{p.Name} #{ri + 1}";
                if (ri <= 0 || ri >= data.Count) { skipped.Add(tag + ": không có dòng phía trên để gộp"); continue; }
                var low = data[ri]; var up = data[ri - 1];
                if (XuatKk.IsXuat(cols, low)) { skipped.Add(tag + ": dòng này đã xuất, không gộp"); continue; }
                if (NV(low[vt]) != NV(up[vt]) || NV(low[ma]) != NV(up[ma])) { skipped.Add(tag + ": khác Vị trí / Mã hàng với dòng trên"); continue; }
                Num(up[sc], out var upHave); var upDone = Num(up[x], out var dv) ? dv : 0; Num(low[sc], out var lowHave);
                if (upDone <= 1e-9 || upHave - upDone > 1e-9) { skipped.Add(tag + ": dòng trên chưa xuất hoặc còn phần chưa xuất"); continue; }
                var lowRow = ri;
                for (var i = 0; i < cur.Count; i++)
                    if (cur[i].PageId == p.Id) { var r = ChoFindRow(cols, data, cur[i]); if (r == lowRow) cur[i] = cur[i] with { Row = lowRow - 1 }; else if (r > lowRow) cur[i] = cur[i] with { Row = r - 1 }; choChanged = true; }
                up[sc] = FmtQ(upHave + lowHave); data.RemoveAt(ri); n++; any = true;
            }
            if (!any) continue;
            Save(p, cols, data.Select(r => (IReadOnlyList<string>)r).ToList()); names.Add(p.Name);
        }
        if (choChanged) ChoWrite(cur);
        if (n > 0) _audit.Log(_session.Username, _ten + ": gộp lại dòng tách", $"{n} dòng ({string.Join(", ", names)})");
        return new XuatResult(n, skipped);
    }
}
