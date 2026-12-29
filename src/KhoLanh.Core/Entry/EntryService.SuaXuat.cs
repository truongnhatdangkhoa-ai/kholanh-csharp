using System.Globalization;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.370 — Tab «Đã xuất»: sửa thẳng SL xuất / Ngày xuất của dòng đã xuất (không cần Hoàn xuất rồi xuất lại).
/// Mô hình giống Bảng dữ liệu 1.311: mỗi sửa mang giá trị CŨ, chỉ ghi khi giá trị hiện ở trang nguồn vẫn đúng giá trị cũ (đổi nơi khác → xung đột, không đè).
/// Sổ xuất <c>KkSo</c> giữ nhất quán bằng dòng «điều chỉnh» (−SL cũ ở ngày cũ, +SL mới ở ngày mới) nên Tồn kiểm kê theo ngày, Hoàn xuất sau này đều đúng.
/// </summary>
public sealed partial class EntryService
{
    /// <summary>Một sửa ở tab Đã xuất: mã trang, dòng (từ 0), SL xuất + Ngày xuất cũ / mới (chuỗi như hiện trên bảng).</summary>
    public record XuatEdit(string PageId, int Row, string OldSl, string OldNgay, string NewSl, string NewNgay);
    public record SuaXuatResult(int Rows, List<string> Pages, List<string> Conflicts);

    private static bool ParseNgayXuat(string? t, out string norm)
    {
        norm = "";
        if (!DateTime.TryParseExact((t ?? "").Trim(), new[] { "dd/MM/yyyy", "d/M/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d)) return false;
        norm = d.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture); return d.Date <= DateTime.Today;
    }

    /// <summary>
    /// Sửa SL xuất / Ngày xuất của các dòng ĐÃ XUẤT. Bắt buộc lý do (một lý do cho cả lượt, ghi nhật ký).
    /// Từng dòng bỏ qua vào <see cref="SuaXuatResult.Conflicts"/> khi: trang / dòng không còn, dòng không còn ở trạng thái đã xuất, giá trị hiện ≠ giá trị cũ (máy khác vừa sửa),
    /// SL mới không phải số &gt; 0 (muốn bỏ hẳn: «Hoàn xuất»), SL mới &gt; Số lượng − các khoản đang Chờ xử lý của dòng, Ngày mới sai dạng dd/MM/yyyy hoặc ở tương lai.
    /// </summary>
    public SuaXuatResult SuaXuat(IReadOnlyList<XuatEdit> edits, string lyDo)
    {
        Require(Perm.Edit); _session.Viec(_perm + ".xuat");
        if (string.IsNullOrWhiteSpace(lyDo)) throw new BusinessException("Cần nhập lý do sửa số xuất.");
        var all = Pages(false).ToDictionary(p => p.Id);
        var conflicts = new List<string>(); var names = new List<string>(); var detail = new List<string>(); var n = 0;
        var chos = ChoRaw(); var adjust = new List<(string PageId, string Vt, string Ma, double OldQ, string OldD, double NewQ, string NewD)>();
        var plan = new List<(PageInfo P, List<string[]> Data, List<(int Row, string Sl, string Ngay)> Set)>();
        foreach (var g in edits.GroupBy(e => e.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { conflicts.Add($"Trang đã bị xóa ({g.Count()} dòng)"); continue; }
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols); var ma = XuatKk.MaCol(cols); var vt = EntryRules.VtCol(cols);
            var sc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "so luong");
            if (x < 0 || nx < 0 || ma < 0) { conflicts.Add($"{p.Name}: thiếu cột Số lượng xuất / Ngày xuất / Mã hàng"); continue; }
            var data = LoadWithColors(p); var set = new List<(int, string, string)>();
            foreach (var e in g.GroupBy(z => z.Row).Select(z => z.Last()))
            {
                var tag = $"{p.Name} #{e.Row + 1}";
                if (e.Row < 0 || e.Row >= data.Count) { conflicts.Add(tag + ": không còn dòng này"); continue; }
                var row = data[e.Row];
                if (!XuatKk.IsXuat(cols, row)) { conflicts.Add(tag + ": dòng không còn ở trạng thái đã xuất"); continue; }
                if ((row[x] ?? "").Trim() != (e.OldSl ?? "").Trim() || (row[nx] ?? "").Trim() != (e.OldNgay ?? "").Trim())
                { conflicts.Add($"{tag}: đã đổi ở trang nguồn (đang là SL {row[x]}, ngày {row[nx]}) — tải lại rồi sửa"); continue; }
                var sl = (e.NewSl ?? "").Trim(); var dayText = (e.NewNgay ?? "").Trim();
                if (sl == (e.OldSl ?? "").Trim() && dayText == (e.OldNgay ?? "").Trim()) continue;
                if (!Num(sl, out var q) || !(q > 0)) { conflicts.Add($"{tag}: SL xuất phải là số lớn hơn 0 (muốn bỏ hẳn thì «Hoàn xuất»)"); continue; }
                q = Math.Round(q, 4);
                if (!ParseNgayXuat(dayText, out var day)) { conflicts.Add($"{tag}: Ngày xuất phải đúng dạng dd/MM/yyyy và không ở tương lai"); continue; }
                if (sc >= 0 && Num(row[sc], out var have))
                {
                    var wait = chos.Where(c => c.PageId == p.Id && ChoFindRow(cols, data, c) == e.Row).Sum(c => c.Sl);
                    if (q > have - wait + 1e-9) { conflicts.Add($"{tag}: SL xuất {FmtQ(q)} lớn hơn phần được xuất của dòng ({FmtQ(Math.Max(0, have - wait))} = Số lượng {FmtQ(have)} − đang chờ {FmtQ(wait)})"); continue; }
                }
                Num(row[x], out var oq);
                adjust.Add((p.Id, vt >= 0 ? row[vt] : "", row[ma], oq, (row[nx] ?? "").Trim(), q, day));
                detail.Add($"{tag} {(vt >= 0 ? row[vt] : "")} {row[ma]}: SL {row[x]} → {FmtQ(q)}, ngày {row[nx]} → {day}".Replace("  ", " ").Trim());
                set.Add((e.Row, FmtQ(q), day)); n++;
            }
            if (set.Count > 0) plan.Add((p, data, set));
        }
        if (n == 0) return new SuaXuatResult(0, names, conflicts);
        // Sổ phải khớp trang TRƯỚC khi điều chỉnh (nạp số xuất cũ chưa có trong sổ), rồi mới ghi cặp −cũ / +mới
        SoDongBo(plan.Select(z => z.P.Id).ToList(), NguonDieuChinh);
        foreach (var (p, data, set) in plan)
        {
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols);
            foreach (var (row, sl, day) in set) { data[row][x] = sl; data[row][nx] = day; }
            Save(p, cols, data.Select(r => (IReadOnlyList<string>)r).ToList());
            names.Add(p.Name);
        }
        var so = new List<SoItem>();
        foreach (var a in adjust)
        {
            if (Math.Abs(a.OldQ - a.NewQ) < 1e-9 && a.OldD == a.NewD) continue;
            var ghi = "sửa số xuất — " + lyDo.Trim();
            if (a.OldQ > 0) so.Add(NewSo(a.PageId, a.Vt, a.Ma, -a.OldQ, a.OldD, NguonDieuChinh, ghi));
            so.Add(NewSo(a.PageId, a.Vt, a.Ma, a.NewQ, a.NewD, NguonDieuChinh, ghi));
        }
        SoAppend(so);
        _audit.Log(_session.Username, _ten + ": sửa số xuất", $"{n} dòng ({string.Join(", ", names)}) — lý do: {lyDo.Trim()} — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : ""));
        return new SuaXuatResult(n, names, conflicts);
    }
}
