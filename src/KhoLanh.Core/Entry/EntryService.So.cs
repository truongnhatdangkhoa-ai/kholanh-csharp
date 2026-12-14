using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Models;

namespace KhoLanh.Core.Entry;

/// <summary>
/// 1.342 — SỔ LỊCH SỬ XUẤT kiểm kê (người dùng duyệt mẫu 05/12/2026): mỗi lần xác nhận xuất ghi 1 dòng (ngày, dòng kiểm kê, số lượng); hoàn xuất ghi dòng âm.
/// Chỉ THÊM dòng, không sửa / xóa. Cột «Số lượng xuất» / «Ngày xuất» trên trang kiểm kê giữ nguyên cách dùng cũ; sổ chỉ dùng để tính TỒN THEO NGÀY (tab «Tồn kiểm kê»).
/// Dòng kiểm kê trong sổ nhận diện bằng (mã trang, Vị trí, Mã hàng). Số xuất cũ / sửa tay ngoài sổ được nạp / đối chiếu bằng <see cref="SoDongBo"/>.
/// </summary>
public sealed partial class EntryService
{
    public const string SoSheet = "KkSo";
    public const string NguonXacNhan = "xac-nhan", NguonNapCu = "nap-cu", NguonDieuChinh = "dieu-chinh", NguonHoan = "hoan";

    /// <summary>Một dòng sổ: <see cref="Sl"/> dương = xuất, âm = hoàn / điều chỉnh giảm; <see cref="Ngay"/> dạng dd/MM/yyyy.</summary>
    public record SoItem(string Id, string PageId, string Vt, string Ma, double Sl, string Ngay, string Nguon, string By, string At, string Ghi = "");
    /// <summary>Chênh giữa «Số lượng xuất» trên trang và tổng sổ của một dòng kiểm kê (cùng trang + Vị trí + Mã hàng).</summary>
    public record SoDiff(string PageId, string PageName, string Vt, string Ma, double Xuat, double So, string Ngay, bool NoNgay);

    public static string SoNguonText(string n) => n switch
    {
        NguonXacNhan => "Xác nhận xuất", NguonNapCu => "Nạp từ dữ liệu cũ ⚑", NguonDieuChinh => "Điều chỉnh theo trang", NguonHoan => "Hoàn xuất", _ => n,
    };

    public List<SoItem> SoList() { Require(Perm.View); return SoRead(); }

    internal List<SoItem> SoRead() => ReadArr(SoSheet).OfType<JsonObject>().Select(o => new SoItem(S(o["id"]), S(o["page"]), S(o["vt"]), S(o["ma"]),
        Num(S(o["sl"]), out var q) ? q : 0, S(o["ngay"]), S(o["nguon"]), S(o["by"]), S(o["at"]), S(o["ghi"]))).Where(x => x.Id.Length > 0 && Math.Abs(x.Sl) > 1e-9).ToList();

    private void SoAppend(IEnumerable<SoItem> add)
    {
        var l = add.ToList(); if (l.Count == 0) return;
        var arr = ReadArr(SoSheet);
        foreach (var x in l)
            arr.Add(new JsonObject { ["id"] = x.Id, ["page"] = x.PageId, ["vt"] = x.Vt, ["ma"] = x.Ma, ["sl"] = FmtQ(x.Sl), ["ngay"] = x.Ngay, ["nguon"] = x.Nguon, ["by"] = x.By, ["at"] = x.At, ["ghi"] = x.Ghi });
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SoSheet] = arr });
    }

    private int _soSeq;
    private SoItem NewSo(string pageId, string vt, string ma, double sl, string ngay, string nguon, string ghi = "") =>
        new("s" + DateTime.Now.ToString("yyMMddHHmmss", CultureInfo.InvariantCulture) + (++_soSeq).ToString(CultureInfo.InvariantCulture) + Random.Shared.Next(100, 999), pageId, vt.Trim(), ma.Trim(), sl, ngay, nguon, _session.Username, DateTime.Now.ToString("dd/MM/yyyy HH:mm:ss", CultureInfo.InvariantCulture), ghi);

    private static (string, string, string) SoKey(string pageId, string vt, string ma) => (pageId, NV(vt), NV(ma));

    /// <summary>Các dòng kiểm kê mà tổng sổ lệch «Số lượng xuất» trên trang (trang kiểm kê chưa xóa). <paramref name="pageIds"/> null = mọi trang.</summary>
    public List<SoDiff> SoLech(IEnumerable<string>? pageIds = null)
    {
        Require(Perm.View);
        var only = pageIds?.ToHashSet();
        var so = SoRead(); var sum = new Dictionary<(string, string, string), double>();
        foreach (var s in so) sum[SoKey(s.PageId, s.Vt, s.Ma)] = sum.GetValueOrDefault(SoKey(s.PageId, s.Vt, s.Ma)) + s.Sl;
        var res = new List<SoDiff>();
        foreach (var p in Pages(false))
        {
            if (!KiemKeService.IsKkPage(p) || (only is not null && !only.Contains(p.Id))) continue;
            var cols = p.Columns; var x = EntryRules.XuatQtyCol(cols); var ma = XuatKk.MaCol(cols); var vt = EntryRules.VtCol(cols); var nx = XuatKk.NgayCol(cols);
            if (x < 0 || ma < 0 || vt < 0) continue;
            var data = LoadWithColors(p);
            var g = new Dictionary<(string, string, string), (string Vt, string Ma, double Q, string Ngay, bool NoNgay)>();
            foreach (var r in data)
            {
                if (r.Length <= Math.Max(x, Math.Max(ma, vt)) || r[ma].Trim().Length == 0) continue;
                var k = SoKey(p.Id, r[vt], r[ma]); var q = Num(r[x], out var v) ? v : 0;
                var d = nx >= 0 && nx < r.Length ? r[nx].Trim() : "";
                var cur = g.TryGetValue(k, out var c) ? c : (r[vt].Trim(), r[ma].Trim(), 0, "", false);
                if (q > 0 && TonKk.ParseDay(d, out _) && (cur.Ngay.Length == 0 || TonKk.ParseDay(cur.Ngay, out var cd) && TonKk.ParseDay(d, out var dd) && dd > cd)) cur.Ngay = d;
                if (q > 0 && !TonKk.ParseDay(d, out _)) cur.NoNgay = true;
                cur.Q += q; g[k] = cur;
            }
            foreach (var (k, v) in g)
            {
                var s = sum.GetValueOrDefault(k);
                if (Math.Abs(v.Q - s) > 1e-9) res.Add(new SoDiff(p.Id, p.Name, v.Vt, v.Ma, v.Q, s, v.Ngay, v.NoNgay && v.Ngay.Length == 0));
            }
            // dòng sổ của khóa không còn dòng nào trên trang (đã xóa hết): không tự sửa
        }
        return res;
    }

    /// <summary>
    /// Ghi vào sổ phần chênh của <see cref="SoLech"/>: trang xuất nhiều hơn sổ → thêm dòng «nạp từ dữ liệu cũ» (sổ chưa có gì cho dòng đó) hoặc «điều chỉnh»,
    /// ngày = Ngày xuất mới nhất của dòng (trống → hôm nay); trang xuất ít hơn sổ → ghi dòng âm triệt tiêu từ lần xuất MỚI nhất lùi về (nguồn <paramref name="nguonGiam"/>).
    /// Trả số dòng sổ đã ghi.
    /// </summary>
    public int SoDongBo(IEnumerable<string>? pageIds = null, string nguonGiam = NguonDieuChinh, IReadOnlyList<(string PageId, string Vt, string Ma, string Ngay)>? uuTien = null, string? nguonTang = null)
    {
        Require(Perm.Edit);
        var diffs = SoLech(pageIds); if (diffs.Count == 0) return 0;
        var so = SoRead(); var add = new List<SoItem>(); var today = DateTime.Now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        foreach (var d in diffs)
        {
            var mine = so.Where(s => SoKey(s.PageId, s.Vt, s.Ma) == SoKey(d.PageId, d.Vt, d.Ma)).ToList();
            var delta = d.Xuat - d.So;
            if (delta > 0 && nguonTang is not null)   // 1.423: Gia công ghi xuất thẳng (không qua Chờ xử lý) → sổ ghi «Xác nhận xuất»
                add.Add(NewSo(d.PageId, d.Vt, d.Ma, delta, d.Ngay.Length > 0 ? d.Ngay : today, nguonTang));
            else if (delta > 0)
                add.Add(NewSo(d.PageId, d.Vt, d.Ma, delta, d.Ngay.Length > 0 ? d.Ngay : today, mine.Count == 0 ? NguonNapCu : NguonDieuChinh,
                    mine.Count == 0 ? (d.NoNgay ? "nạp từ dữ liệu cũ — thiếu Ngày xuất, tạm lấy ngày nạp" : "nạp từ dữ liệu cũ — chỉ có Ngày xuất cuối") : "điều chỉnh cho khớp Số lượng xuất trên trang"));
            else
            {
                var need = -delta;
                // 1.349: hoàn xuất một dòng trong nhiều dòng cùng vị trí + mã → trừ vào đúng NGÀY xuất của dòng đó trước, rồi mới lùi từ lần mới nhất
                var pref = (uuTien ?? new List<(string PageId, string Vt, string Ma, string Ngay)>()).Where(u => SoKey(u.PageId, u.Vt, u.Ma) == SoKey(d.PageId, d.Vt, d.Ma)).Select(u => u.Ngay.Trim()).ToHashSet();
                foreach (var grp in mine.GroupBy(s => s.Ngay).Select(g => (Ngay: g.Key, Sum: g.Sum(s => s.Sl))).Where(g => g.Sum > 1e-9)
                    .OrderByDescending(g => pref.Contains(g.Ngay.Trim())).ThenByDescending(g => TonKk.ParseDay(g.Ngay, out var dt) ? dt : DateTime.MinValue))
                {
                    if (need <= 1e-9) break;
                    var q = Math.Min(need, grp.Sum); need -= q;
                    add.Add(NewSo(d.PageId, d.Vt, d.Ma, -q, grp.Ngay, nguonGiam, nguonGiam == NguonHoan ? "hoàn xuất — trừ vào lần xuất gốc" : "điều chỉnh cho khớp Số lượng xuất trên trang"));
                }
            }
        }
        if (add.Count == 0) return 0;
        SoAppend(add);
        _audit.Log(_session.Username, _ten + ": sổ xuất kiểm kê", $"{add.Count} dòng sổ — " + string.Join("; ", add.Take(15).Select(a => $"{a.Vt} {a.Ma} {(a.Sl > 0 ? "+" : "")}{FmtQ(a.Sl)} {a.Ngay} ({SoNguonText(a.Nguon)})")) + (add.Count > 15 ? "…" : ""));
        return add.Count;
    }
}
