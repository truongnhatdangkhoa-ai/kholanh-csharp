using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.339 — «Chờ xử lý» (hàng đã hạ khỏi kệ nhưng chưa xuất ra khỏi kho = tạm gửi) ở Xuất kiểm kê (người dùng duyệt mẫu 05/12/2026):
/// «Chọn dòng xuất» chỉ ĐƯA dòng vào Chờ xử lý — số liệu trang kiểm kê KHÔNG đổi. Từ Chờ xử lý có 3 việc:
/// xác nhận xuất (một phần hoặc hết, cộng dồn vào Số lượng xuất), trả về kệ (chia nhiều vị trí đích, thêm dòng mới cho từng vị trí),
/// hủy chờ (hàng quay lại kệ cũ, không đổi số liệu). Lưu ở sheet <see cref="ChoSheet"/> của db nhập liệu; không đụng Tồn kho An An / Tồn theo vị trí.
/// </summary>
public sealed partial class EntryService
{
    public const string ChoSheet = "KkCho";

    /// <summary>Một khoản chờ: dòng <see cref="Row"/> (từ 0, chỉ là gợi ý — khớp lại theo Vị trí + Mã hàng) của trang <see cref="PageId"/>, <see cref="Sl"/> = số lượng đang chờ.</summary>
    public record ChoItem(string Id, string PageId, int Row, string Vt, string Ma, double Sl, string NgayHa, string By, string Ghi = "");
    /// <summary>Khoản chờ kèm thông tin lấy từ trang: tên trang, Size, Trọng lượng, Net(kg) = Sl × TL; <see cref="Valid"/> = tìm lại được dòng.</summary>
    public record ChoRow(ChoItem Item, string PageName, string Size, double Tl, double Net, double SlDong, bool Valid, int RowNow, string Dt = "")
    {
        /// <summary>1.452: cột đối chiếu (Hợp đồng, Lô, Ngày nhập, Loại nhập) — Đặc tính ở <see cref="Dt"/>.</summary>
        public KiemKe.DoiChieuXuat.Cot Dc { get; init; } = KiemKe.DoiChieuXuat.Trong;
    }
    /// <summary>Yêu cầu hạ chờ: trang, dòng (từ 0), số lượng ("" = hết Số lượng còn lại chưa chờ / chưa xuất).</summary>
    public record ChoReq(string PageId, int Row, string Sl);
    public record DichTra(string Vt, double Sl);

    private static string FmtQ(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);
    private static bool Num(string? t, out double v) => double.TryParse((t ?? "").Trim().Replace(",", "").Replace(" ", ""), NumberStyles.Float, CultureInfo.InvariantCulture, out v);
    private static string NV(string? s) => (s ?? "").Replace(" ", "").ToUpperInvariant();

    /// <summary>Mọi khoản chờ đang có (chưa kiểm tra còn khớp với trang).</summary>
    public List<ChoItem> ChoRaw()
    {
        Require(Perm.View);
        return UniqueIds(ReadArr(ChoSheet).OfType<JsonObject>().Select(o => new ChoItem(S(o["id"]), S(o["page"]), int.TryParse(S(o["row"]), out var r) ? r : -1, S(o["vt"]), S(o["ma"]),
            Num(S(o["sl"]), out var q) ? q : 0, S(o["ngay"]), S(o["by"]), S(o["ghi"]))).Where(x => x.Id.Length > 0 && x.Sl > 0).ToList());
    }

    /// <summary>1.358: Id khoản chờ cũ có thể trùng (tạo cùng giây, ngẫu nhiên 100–999 trùng nhau) → đổi bản thứ 2 trở đi thành «id-2», «id-3»… (cố định theo thứ tự, ghi lại ở lần lưu kế).</summary>
    internal static List<ChoItem> UniqueIds(List<ChoItem> l)
    {
        var seen = new HashSet<string>(StringComparer.Ordinal);
        for (var i = 0; i < l.Count; i++)
        {
            var id = l[i].Id;
            if (seen.Add(id)) continue;
            var k = 2; string n; while (!seen.Add(n = id + "-" + k)) k++;
            l[i] = l[i] with { Id = n };
        }
        return l;
    }

    private static string NewChoId(IEnumerable<ChoItem> cur)
    {
        var used = cur.Select(c => c.Id).ToHashSet(StringComparer.Ordinal); string id;
        do id = "c" + DateTime.Now.ToString("yyMMddHHmmss") + Random.Shared.Next(100, 999); while (used.Contains(id));
        return id;
    }

    private void ChoWrite(IEnumerable<ChoItem> items)
    {
        var arr = new JsonArray();
        foreach (var x in items.Where(x => x.Sl > 1e-9))
            arr.Add(new JsonObject { ["id"] = x.Id, ["page"] = x.PageId, ["row"] = x.Row.ToString(CultureInfo.InvariantCulture), ["vt"] = x.Vt, ["ma"] = x.Ma, ["sl"] = FmtQ(x.Sl), ["ngay"] = x.NgayHa, ["by"] = x.By, ["ghi"] = x.Ghi });
        _src().Write(Db, new Dictionary<string, JsonArray?> { [ChoSheet] = arr });
    }

    internal List<ChoItem> ChoForRead() => UniqueIds(ReadArr(ChoSheet).OfType<JsonObject>().Select(o => new ChoItem(S(o["id"]), S(o["page"]), int.TryParse(S(o["row"]), out var r) ? r : -1, S(o["vt"]), S(o["ma"]),
        Num(S(o["sl"]), out var q) ? q : 0, S(o["ngay"]), S(o["by"]), S(o["ghi"]))).Where(x => x.Id.Length > 0 && x.Sl > 0).ToList());

    /// <summary>Bỏ phần hàng đang chờ xử lý khỏi số liệu một trang (kệ cũ coi như đã trống): trừ vào Số lượng dòng, hết thì bỏ dòng. Dùng cho Sơ đồ kho › kết quả kiểm kê.</summary>
    public static List<string[]> ChoApply(IReadOnlyList<GridColumn> cols, List<string[]> rows, IEnumerable<ChoItem> items)
    {
        var list = items.ToList(); if (list.Count == 0) return rows;
        var sc = -1; for (var k = 0; k < cols.Count; k++) if (GridFilter.Fold(cols[k].Header).Trim() == "so luong") { sc = k; break; }
        var x = EntryRules.XuatQtyCol(cols);
        if (sc < 0) return rows;
        var wait = new Dictionary<int, double>();
        foreach (var it in list) { var ri = ChoFindRow(cols, rows, it); if (ri >= 0) wait[ri] = wait.GetValueOrDefault(ri) + it.Sl; }
        var res = new List<string[]>();
        for (var i = 0; i < rows.Count; i++)
        {
            if (!wait.TryGetValue(i, out var w)) { res.Add(rows[i]); continue; }
            Num(rows[i][sc], out var have); var done = x >= 0 && x < rows[i].Length && Num(rows[i][x], out var dv) ? dv : 0;
            var left = have - done - w; if (left <= 1e-9) continue;
            var c = (string[])rows[i].Clone(); c[sc] = FmtQ(left); res.Add(c);
        }
        return res;
    }

    /// <summary>Tìm lại dòng của khoản chờ: đúng chỉ số gợi ý nếu Vị trí + Mã hàng còn khớp, không thì dòng đầu cùng Vị trí + Mã hàng; -1 = không còn.</summary>
    public static int ChoFindRow(IReadOnlyList<GridColumn> cols, IReadOnlyList<string[]> data, ChoItem it)
    {
        var vt = EntryRules.VtCol(cols); var ma = XuatKk.MaCol(cols);
        if (vt < 0 || ma < 0) return -1;
        bool Match(string[] r) => vt < r.Length && ma < r.Length && NV(r[vt]) == NV(it.Vt) && NV(r[ma]) == NV(it.Ma);
        if (it.Row >= 0 && it.Row < data.Count && Match(data[it.Row])) return it.Row;
        for (var i = 0; i < data.Count; i++) if (Match(data[i])) return i;
        return -1;
    }

    /// <summary>Danh sách Chờ xử lý, mới hạ trước, kèm Size / TL / Net lấy từ trang. Khoản không còn tìm được dòng → <c>Valid = false</c> (nên «Hủy chờ»).</summary>
    public List<ChoRow> ChoList(Func<PageInfo, bool>? only = null)
    {
        Require(Perm.View);
        var raw = ChoRaw(); if (raw.Count == 0) return new();
        var pages = Pages(false).ToDictionary(p => p.Id);
        var cache = new Dictionary<string, List<string[]>>();
        var res = new List<ChoRow>();
        var ng = DcNguon(); var makers = new Dictionary<string, Func<IReadOnlyList<string>, KiemKe.DoiChieuXuat.Cot>>();
        foreach (var it in raw)
        {
            if (!pages.TryGetValue(it.PageId, out var p)) { res.Add(new ChoRow(it, "(trang đã xóa)", "", 0, 0, 0, false, -1)); continue; }
            if (only is not null && !only(p)) continue;
            if (!cache.TryGetValue(p.Id, out var data)) cache[p.Id] = data = LoadWithColors(p);
            var ri = ChoFindRow(p.Columns, data, it);
            if (ri < 0) { res.Add(new ChoRow(it, p.Name, "", 0, 0, 0, false, -1)); continue; }
            var row = data[ri];
            string G(Func<string, bool> f) { var c = p.Columns.FindIndex(x => f(GridFilter.Fold(x.Header).Trim())); return c >= 0 && c < row.Length ? row[c] ?? "" : ""; }
            Num(G(h => h == "trong luong"), out var tl); Num(G(h => h == "so luong"), out var sld);
            if (!makers.TryGetValue(p.Id, out var mk)) makers[p.Id] = mk = KiemKe.DoiChieuXuat.Maker(p.Columns.Select(x => x.Header), ng);
            var dc = mk(row);
            res.Add(new ChoRow(it, p.Name, G(h => h == "size"), tl, it.Sl * tl, sld, true, ri, G(h => h == "dac tinh")) { Dc = dc });
        }
        return res.OrderByDescending(r => r.Item.NgayHa, StringComparer.Ordinal).ThenBy(r => r.PageName, StringComparer.Ordinal).ToList();
    }

    /// <summary>1.452: nguồn cột đối chiếu ở các bảng chọn dòng xuất — bảng số RO (Ngày nhập / Loại nhập) + Tồn vị trí (Đặc tính / Hợp đồng khi trang thiếu).</summary>
    public KiemKe.DoiChieuXuat.Nguon DcNguon() { try { return KiemKe.DoiChieuXuat.Nguon.Load(_src()); } catch { return KiemKe.DoiChieuXuat.Nguon.Empty; } }

    /// <summary>Số lượng đang chờ theo (mã trang, dòng) — dùng tô «Chờ xử lý» ở Bảng dữ liệu. Chỉ tính khoản còn khớp với dòng.</summary>
    public Dictionary<(string PageId, int Row), double> ChoQty(IReadOnlyDictionary<string, (IReadOnlyList<GridColumn> Cols, IReadOnlyList<string[]> Data)> pages)
    {
        var d = new Dictionary<(string, int), double>();
        foreach (var it in ChoRaw())
        {
            if (!pages.TryGetValue(it.PageId, out var pg)) continue;
            var ri = ChoFindRow(pg.Cols, pg.Data, it); if (ri < 0) continue;
            d[(it.PageId, ri)] = d.GetValueOrDefault((it.PageId, ri)) + it.Sl;
        }
        return d;
    }

    /// <summary>«Chọn dòng xuất» → đưa dòng vào Chờ xử lý. Không đổi số liệu trang kiểm kê. Bỏ qua (ghi vào Skipped) dòng thiếu Mã hàng / Vị trí, SL ≤ 0 hoặc vượt phần chưa xuất / chưa chờ.</summary>
    public XuatResult HaCho(IEnumerable<ChoReq> reqs, string ngay)
    {
        Require(Perm.Edit);
        var all = Pages(false).ToDictionary(p => p.Id);
        var cur = ChoRaw(); var n = 0; var skipped = new List<string>(); var detail = new List<string>();
        foreach (var g in reqs.GroupBy(r => r.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { skipped.Add($"Trang đã bị xóa ({g.Count()} dòng)"); continue; }
            var cols = p.Columns; var ma = XuatKk.MaCol(cols); var vt = EntryRules.VtCol(cols); var x = EntryRules.XuatQtyCol(cols);
            var sc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "so luong");
            if (ma < 0 || vt < 0 || sc < 0) { skipped.Add($"{p.Name}: thiếu cột Vị trí / Mã hàng / Số lượng"); continue; }
            var data = LoadWithColors(p);
            foreach (var rq in g.GroupBy(r => r.Row).Select(z => z.First()))
            {
                var tag = $"{p.Name} #{rq.Row + 1}";
                if (rq.Row < 0 || rq.Row >= data.Count) { skipped.Add(tag + ": không còn dòng này"); continue; }
                var row = data[rq.Row];
                if (row[ma].Trim().Length == 0) { skipped.Add(tag + ": chưa có Mã hàng"); continue; }
                if (row[vt].Trim().Length == 0) { skipped.Add(tag + ": chưa có Vị trí"); continue; }
                Num(row[sc], out var have); var done = x >= 0 && Num(row[x], out var dv) ? dv : 0;
                var waiting = cur.Where(c => c.PageId == p.Id && ChoFindRow(cols, data, c) == rq.Row).Sum(c => c.Sl);
                var avail = have - done - waiting;
                var q = (rq.Sl ?? "").Trim().Length == 0 ? avail : Num(rq.Sl, out var qq) ? qq : -1;
                if (q <= 0) { skipped.Add(tag + (avail <= 0 ? ": không còn số lượng để chờ" : ": số lượng không hợp lệ")); continue; }
                if (q > avail + 1e-9) { skipped.Add($"{tag}: {FmtQ(q)} lớn hơn phần còn lại {FmtQ(avail)}"); continue; }
                cur.Add(new ChoItem(NewChoId(cur), p.Id, rq.Row, row[vt].Trim(), row[ma].Trim(), q, ngay.Trim(), _session.Username));
                detail.Add($"{p.Name} #{rq.Row + 1} {row[vt]} {row[ma]} chờ {FmtQ(q)}");
                n++;
            }
        }
        if (n > 0) { ChoWrite(cur); _audit.Log(_session.Username, _ten + ": hạ chờ xử lý", $"{n} dòng — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : "")); }
        return new XuatResult(n, skipped);
    }

    /// <summary>
    /// Xác nhận ĐÃ XUẤT các khoản chờ. <c>Sl</c> ≤ 0 = xuất hết số đang chờ. Cộng dồn vào Số lượng xuất của dòng (xuất một phần rồi xuất tiếp được), ghi Ngày xuất;
    /// phần chưa xuất ở lại Chờ xử lý. Bỏ qua khoản không còn dòng / vượt số chờ / vượt Số lượng.
    /// </summary>
    /// <summary>1.353: xác nhận xuất theo ĐÚNG ngày xuất đã chọn lúc «Chọn dòng xuất» (<see cref="ChoItem.NgayHa"/>); gom từng ngày một lần.
    /// Ngày xuất không sửa được ở bước này — muốn đổi: Hủy chờ rồi chọn lại.</summary>
    public XuatResult XacNhanXuatTheoNgayChon(IEnumerable<(string Id, double Sl)> picks)
    {
        var byId = ChoRaw().GroupBy(c => c.Id).ToDictionary(g => g.Key, g => g.First().NgayHa);
        XuatResult? all = null;
        foreach (var g in picks.GroupBy(p => byId.TryGetValue(p.Id, out var n) && n.Length > 0 ? n : DateTime.Today.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture)))
        {
            var r = XacNhanXuat(g.ToList(), g.Key);
            all = all is null ? r : new XuatResult(all.Rows + r.Rows, all.Skipped.Concat(r.Skipped).ToList());
        }
        return all ?? new XuatResult(0, new List<string>());
    }

    public XuatResult XacNhanXuat(IEnumerable<(string Id, double Sl)> picks, string ngay)
    {
        Require(Perm.Edit);
        if (string.IsNullOrWhiteSpace(ngay)) throw new BusinessException("Cần nhập ngày xuất.");
        var cur = ChoRaw(); var all = Pages(false).ToDictionary(p => p.Id);
        var n = 0; var skipped = new List<string>(); var detail = new List<string>(); var names = new List<string>(); var soNew = new List<SoItem>();
        // 1.342: ghi số xuất cũ vào sổ trước (còn Ngày xuất cũ), rồi mới cộng lần xuất này
        SoDongBo(picks.Select(pk => cur.FirstOrDefault(c => c.Id == pk.Id)?.PageId).Where(i => i is not null).Select(i => i!).Distinct());
        foreach (var g in picks.Select(pk => (pk, it: cur.FirstOrDefault(c => c.Id == pk.Id))).Where(z => z.it is not null).GroupBy(z => z.it!.PageId))
        {
            if (!all.TryGetValue(g.Key, out var p)) { skipped.Add("Trang đã bị xóa"); continue; }
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols);
            var sc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "so luong");
            if (x < 0 || sc < 0) { skipped.Add($"{p.Name}: thiếu cột Số lượng xuất"); continue; }
            var data = LoadWithColors(p); var any = false; var before = data.Select(r => (string[])r.Clone()).ToList(); var splits = new List<int>();
            // 1.349: gom theo dòng, xử lý từ dòng dưới lên để chèn dòng «còn lại» không làm lệch chỉ số các dòng chưa xử lý
            var byRow = new List<(int Ri, string Tag, ChoItem It, double Q)>();
            foreach (var (pk, it0) in g)
            {
                var it = cur.First(c => c.Id == it0!.Id); var tag = $"{p.Name} {it.Vt} {it.Ma}";
                var ri = ChoFindRow(cols, data, it);
                if (ri < 0) { skipped.Add(tag + ": không còn dòng này — hãy «Hủy chờ»"); continue; }
                var q = pk.Sl <= 0 ? it.Sl : pk.Sl;
                if (q > it.Sl + 1e-9) { skipped.Add($"{tag}: SL xuất {FmtQ(q)} lớn hơn số đang chờ {FmtQ(it.Sl)}"); continue; }
                byRow.Add((ri, tag, it, q));
            }
            foreach (var rg in byRow.GroupBy(z => z.Ri).OrderByDescending(z => z.Key))
            {
                var ri = rg.Key; var row = data[ri]; Num(row[sc], out var have); var done = Num(row[x], out var dv) ? dv : 0;
                var okList = new List<(string Tag, ChoItem It, double Q)>(); var acc = 0.0;
                foreach (var z in rg)
                {
                    if (done + acc + z.Q > have + 1e-9) { skipped.Add($"{z.Tag}: tổng SL xuất {FmtQ(done + acc + z.Q)} lớn hơn Số lượng {FmtQ(have)}"); continue; }
                    acc += z.Q; okList.Add((z.Tag, z.It, z.Q));
                }
                if (okList.Count == 0) continue;
                var split = ApplyXuatTach(cols, data, ri, acc, ngay); if (split) splits.Add(ri);
                foreach (var (tag, it, q) in okList)
                {
                    soNew.Add(NewSo(p.Id, it.Vt, it.Ma, q, ngay.Trim(), NguonXacNhan, it.Sl - q > 1e-9 ? $"xuất một phần, còn chờ {FmtQ(it.Sl - q)}" : ""));
                    cur[cur.FindIndex(c => c.Id == it.Id)] = it with { Sl = it.Sl - q };
                    detail.Add($"{tag} xuất {FmtQ(q)}{(it.Sl - q > 1e-9 ? $" (còn chờ {FmtQ(it.Sl - q)})" : "")}{(split ? " — tách dòng còn lại" : "")}");
                    n++; any = true;
                }
            }
            RehintCho(cur, p.Id, cols, before, splits);
            if (!any) continue;
            Save(p, cols, data.Select(r => (IReadOnlyList<string>)r).ToList()); names.Add(p.Name);
        }
        if (n > 0)
        {
            SoAppend(soNew);
            ChoWrite(cur);
            _audit.Log(_session.Username, _ten + ": xác nhận xuất (chờ xử lý)", $"{n} khoản ({string.Join(", ", names)}) ngày {ngay.Trim()} — " + string.Join("; ", detail.Take(20)) + (detail.Count > 20 ? "…" : ""));
        }
        return new XuatResult(n, skipped);
    }

    /// <summary>
    /// TRẢ VỀ KỆ một khoản chờ: chia <paramref name="dests"/> (vị trí đích + số lượng; tổng ≤ số đang chờ). Vị trí đích khác vị trí cũ → thêm dòng MỚI vào chính trang đó
    /// (giữ mã, size, trọng lượng, lô…, Số lượng = số trả) và trừ Số lượng dòng cũ; trả về đúng vị trí cũ → chỉ bớt số chờ. Phần chưa phân bổ ở lại Chờ xử lý.
    /// </summary>
    public int TraVeKe(string choId, IReadOnlyList<DichTra> dests, string ngay)
    {
        Require(Perm.Edit);
        var cur = ChoRaw(); var it = cur.FirstOrDefault(c => c.Id == choId) ?? throw new BusinessException("Khoản chờ không còn (đã được xử lý ở máy khác).");
        var ds = dests.Where(d => d.Sl > 0).ToList();
        if (ds.Count == 0) throw new BusinessException("Nhập ít nhất 1 vị trí đích kèm số lượng.");
        if (ds.Any(d => d.Vt.Trim().Length == 0)) throw new BusinessException("Có dòng chưa nhập vị trí đích.");
        var total = ds.Sum(d => d.Sl);
        if (total > it.Sl + 1e-9) throw new BusinessException($"Tổng số trả {FmtQ(total)} lớn hơn số đang chờ {FmtQ(it.Sl)}.");
        var p = Pages(false).FirstOrDefault(z => z.Id == it.PageId) ?? throw new BusinessException("Trang kiểm kê đã bị xóa.");
        var cols = p.Columns; var data = LoadWithColors(p);
        var ri = ChoFindRow(cols, data, it); if (ri < 0) throw new BusinessException("Không còn dòng này trong trang kiểm kê — hãy «Hủy chờ».");
        var vt = EntryRules.VtCol(cols); var sc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "so luong");
        var x = EntryRules.XuatQtyCol(cols); var nx = XuatKk.NgayCol(cols); var gc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "ghi chu");
        if (sc < 0) throw new BusinessException("Trang thiếu cột Số lượng.");
        var src = data[ri]; var oldVt = src[vt].Trim();
        var moved = ds.Where(d => NV(d.Vt) != NV(oldVt)).ToList(); var movedQ = moved.Sum(d => d.Sl);
        Num(src[sc], out var have);
        if (moved.Count > 0)
        {
            var add = new List<string[]>();
            foreach (var d in moved)
            {
                var nr = (string[])src.Clone();
                for (var c = 0; c < cols.Count; c++) if (cols[c].Formula.Length > 0) nr[c] = "";
                nr[vt] = d.Vt.Trim(); nr[sc] = FmtQ(d.Sl);
                if (x >= 0) nr[x] = ""; if (nx >= 0) nr[nx] = "";
                nr[^1] = "";   // màu ô của dòng cũ không chép sang
                if (gc >= 0) nr[gc] = ($"Trả về kệ từ {oldVt} ngày {ngay}" + (src[gc].Length > 0 ? " · " + src[gc] : "")).Trim();
                add.Add(nr);
            }
            src[sc] = FmtQ(have - movedQ);
            if (gc >= 0) src[gc] = (src[gc] + (src[gc].Length > 0 ? " · " : "") + $"Trả về kệ {ngay}: {FmtQ(movedQ)} → {string.Join(", ", moved.Select(d => d.Vt.Trim()))}").Trim();
            data.AddRange(add);
            Save(p, cols, data.Select(r => (IReadOnlyList<string>)r).ToList());
        }
        cur[cur.FindIndex(c => c.Id == it.Id)] = it with { Sl = it.Sl - total };
        ChoWrite(cur);
        _audit.Log(_session.Username, _ten + ": trả về kệ", $"{p.Name} {it.Vt} {it.Ma}: " + string.Join(", ", ds.Select(d => $"{FmtQ(d.Sl)} → {d.Vt.Trim()}")) + (it.Sl - total > 1e-9 ? $" (còn chờ {FmtQ(it.Sl - total)})" : ""));
        return moved.Count;
    }

    /// <summary>Ghi chú của khoản chờ (nhập trực tiếp ở bảng Chờ xử lý) — chỉ để theo dõi, không đổi số liệu trang kiểm kê.</summary>
    public void SetChoGhi(string id, string ghi)
    {
        Require(Perm.Edit);
        var cur = ChoRaw(); var i = cur.FindIndex(c => c.Id == id); if (i < 0) return;
        ghi = (ghi ?? "").Trim(); if (cur[i].Ghi == ghi) return;
        cur[i] = cur[i] with { Ghi = ghi }; ChoWrite(cur);
    }

    /// <summary>1.356: sửa NGÀY XUẤT của khoản chờ (dd/MM/yyyy, không ở tương lai) trước khi «Xác nhận xuất»; «Xác nhận xuất» dùng đúng ngày này. Trả ngày đã chuẩn hóa.</summary>
    public string SetChoNgay(string id, string ngay)
    {
        Require(Perm.Edit);
        var cur = ChoRaw(); var i = cur.FindIndex(c => c.Id == id);
        if (i < 0) throw new BusinessException("Khoản chờ không còn (đã xác nhận / hủy).");
        if (!DateTime.TryParseExact((ngay ?? "").Trim(), new[] { "dd/MM/yyyy", "d/M/yyyy" }, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d))
            throw new BusinessException("Ngày xuất phải đúng dạng dd/MM/yyyy.");
        if (d.Date > DateTime.Today) throw new BusinessException("Ngày xuất không được ở tương lai.");
        var s = d.ToString("dd/MM/yyyy", System.Globalization.CultureInfo.InvariantCulture);
        if (cur[i].NgayHa == s) return s;
        cur[i] = cur[i] with { NgayHa = s }; ChoWrite(cur);
        return s;
    }

    /// <summary>1.354: sửa SỐ LƯỢNG CHỜ của một khoản trước khi «Xác nhận xuất». Phải &gt; 0 (muốn bỏ hẳn thì «Hủy chờ») và không vượt phần còn lại của dòng
    /// (Số lượng − SL xuất − các khoản chờ khác cùng dòng). Giảm số chờ: phần chênh ở NGUYÊN kệ cũ (trang kiểm kê vốn không đổi khi hạ chờ) — an toàn, không phát sinh dòng mới.
    /// Trả số chờ mới.</summary>
    public double SetChoSl(string id, double sl)
    {
        Require(Perm.Edit);
        var cur = ChoRaw(); var i = cur.FindIndex(c => c.Id == id);
        if (i < 0) throw new BusinessException("Khoản chờ không còn (đã xác nhận / hủy).");
        if (!(sl > 0)) throw new BusinessException("Số lượng chờ phải lớn hơn 0 (muốn bỏ hẳn thì bấm «Hủy chờ»).");
        sl = Math.Round(sl, 4);
        var it = cur[i];
        if (Math.Abs(it.Sl - sl) < 1e-9) return sl;
        var p = Pages(false).FirstOrDefault(x => x.Id == it.PageId) ?? throw new BusinessException("Trang kiểm kê đã bị xóa — hãy «Hủy chờ».");
        var cols = p.Columns; var data = LoadWithColors(p);
        var ri = ChoFindRow(cols, data, it); if (ri < 0) throw new BusinessException("Không còn dòng này ở trang kiểm kê — hãy «Hủy chờ».");
        var sc = cols.FindIndex(c => GridFilter.Fold(c.Header).Trim() == "so luong"); var x = EntryRules.XuatQtyCol(cols);
        Num(data[ri][sc], out var have); var done = x >= 0 && Num(data[ri][x], out var dv) ? dv : 0;
        var others = cur.Where(c => c.Id != id && c.PageId == p.Id && ChoFindRow(cols, data, c) == ri).Sum(c => c.Sl);
        var max = have - done - others;
        if (sl > max + 1e-9) throw new BusinessException($"Số lượng chờ {FmtQ(sl)} lớn hơn phần còn lại của dòng ({FmtQ(Math.Max(0, max))}).");
        cur[i] = it with { Sl = sl }; ChoWrite(cur);
        _audit.Log(_session.Username, _ten + ": sửa số lượng chờ", $"{p.Name} {it.Vt} {it.Ma}: {FmtQ(it.Sl)} → {FmtQ(sl)}");
        return sl;
    }

    /// <summary>Xuất Excel danh sách chờ theo khuôn phiếu xuất của Tồn theo vị trí (tiêu đề «… : dd/MM/yyyy», Times New Roman, kẻ khung, dòng Tổng).</summary>
    public void ExportCho(string path, IReadOnlyList<ChoRow> rows, DateTime day)
    {
        Require(Perm.View);
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("Cho_Xu_Ly");
        ws.Style.Font.FontName = "Times New Roman"; ws.Style.Font.FontSize = 16;
        ws.Cell(1, 1).Value = $"HÀNG CHỜ XỬ LÝ (TẠM GỬI) : {day:dd/MM/yyyy}";
        ws.Range(1, 1, 1, 7).Merge(); ws.Cell(1, 1).Style.Font.Bold = true;
        var heads = new[] { "Mã hàng", "Vị trí", "SL xuất", "Trọng lượng", "Net (kg)", "Đặc tính", "Ghi chú" };
        for (var c = 0; c < 7; c++) { var h = ws.Cell(2, c + 1); h.Value = heads[c]; h.Style.Font.Bold = true; h.Style.Alignment.Horizontal = ClosedXML.Excel.XLAlignmentHorizontalValues.Center; }
        var r = 3;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).Value = x.Item.Ma; ws.Cell(r, 2).Value = x.Item.Vt; ws.Cell(r, 3).Value = x.Item.Sl;
            if (x.Valid) { ws.Cell(r, 4).Value = x.Tl; ws.Cell(r, 5).Value = x.Net; }
            ws.Cell(r, 6).Value = x.Dt; ws.Cell(r, 7).Value = x.Item.Ghi; r++;
        }
        ws.Cell(r, 1).Value = $"Tổng ({rows.Count} dòng)"; ws.Cell(r, 3).Value = rows.Sum(i => i.Item.Sl); ws.Cell(r, 5).Value = rows.Where(i => i.Valid).Sum(i => i.Net);
        ws.Range(r, 1, r, 7).Style.Font.Bold = true; ws.Range(r, 1, r, 7).Style.Border.TopBorder = ClosedXML.Excel.XLBorderStyleValues.Medium;
        ws.Range(3, 3, r, 3).Style.NumberFormat.Format = "#,##0"; ws.Range(3, 4, r, 5).Style.NumberFormat.Format = "#,##0.00";
        ws.Range(3, 3, r, 5).Style.Alignment.Horizontal = ClosedXML.Excel.XLAlignmentHorizontalValues.Right;
        var tbl = ws.Range(2, 1, r, 7);
        tbl.Style.Border.OutsideBorder = ClosedXML.Excel.XLBorderStyleValues.Thin; tbl.Style.Border.InsideBorder = ClosedXML.Excel.XLBorderStyleValues.Thin;
        for (var i = 1; i <= r; i++) ws.Row(i).Height = 28;
        ws.Columns(1, 7).AdjustToContents(2, r); foreach (var col in ws.Columns(1, 7)) col.Width = Math.Max(col.Width * 1.15, 10);
        ws.SheetView.FreezeRows(2);
        ws.PageSetup.PageOrientation = ClosedXML.Excel.XLPageOrientation.Portrait; ws.PageSetup.FitToPages(1, 0);
        wb.SaveInPlace(path);
    }

    /// <summary>«Hủy chờ»: hàng quay lại kệ cũ — chỉ bỏ khoản chờ, không đổi số liệu trang kiểm kê.</summary>
    public int HuyCho(IEnumerable<string> ids)
    {
        Require(Perm.Edit);
        var set = ids.ToHashSet(); var cur = ChoRaw();
        var gone = cur.Where(c => set.Contains(c.Id)).ToList(); if (gone.Count == 0) return 0;
        ChoWrite(cur.Where(c => !set.Contains(c.Id)));
        _audit.Log(_session.Username, _ten + ": hủy chờ xử lý", $"{gone.Count} khoản — " + string.Join("; ", gone.Take(20).Select(g => $"{g.Vt} {g.Ma} {FmtQ(g.Sl)}")));
        return gone.Count;
    }
}
