using System.Text.RegularExpressions;
using static KhoLanh.Core.DoiChieu.DcxEngine;

namespace KhoLanh.Core.DoiChieu;

/// <summary>
/// 1.362 — Cột của file Kho / Xưởng ở Đối chiếu hàng ngày:
/// (A) <see cref="Analyze"/> cho biết app ĐÃ NHẬN cột nào + kiểm bằng dữ liệu thật (ngày, mã 21 ký tự, SL × NET = KG);
/// (B) <see cref="Resolve"/> tìm lại cột khi file đổi tên / đổi chỗ cột, đề xuất để người dùng xác nhận.
/// Hàm thuần, không đụng giao diện / dữ liệu.
/// </summary>
public static class DcxCols
{
    /// <summary>Level: 0 ổn · 1 nên xem · 2 nghi sai.</summary>
    public sealed record ColInfo(string Field, int J, string Name, List<string> Samples, int Level, string Check);

    public sealed record Proposal(string Field, string OldName, int J, string NewName, string Reason, bool Sure);

    private const int MaxRows = 600;

    private static object? At(object?[]? row, int j) => row is not null && j >= 0 && j < row.Length ? row[j] : null;
    private static bool Blank(object? v) => v is null || Str(v).Trim().Length == 0;

    private static List<object?[]> Data(List<object?[]> aoa, int hr)
    {
        var l = new List<object?[]>();
        for (var i = hr + 1; i < aoa.Count && l.Count < MaxRows; i++) l.Add(aoa[i] ?? Array.Empty<object?>());
        return l;
    }

    // ------------------------------------------------------------------ A: cột đã nhận + kiểm tra

    public static List<ColInfo> Analyze(List<object?[]> aoa, ParseResult res)
    {
        var o = new List<ColInfo>();
        if (!res.Ok) return o;
        var data = Data(aoa, res.HeaderRow);
        string NameOf(int j) => res.Headers.FirstOrDefault(h => h.J == j)?.Name ?? "";
        foreach (var (f, _) in Field)
        {
            if (!res.Map.TryGetValue(f, out var j)) continue;
            var vals = data.Select(r => At(r, j)).Where(v => !Blank(v)).ToList();
            var samples = vals.Take(3).Select(v => Str(v).Trim()).ToList();
            int level = 0; string check = "";
            double Ratio(Func<object?, bool> ok) => vals.Count == 0 ? 0 : (double)vals.Count(ok) / vals.Count;
            switch (f)
            {
                case "ngay":
                    if (vals.Count == 0) { level = 2; check = "Cột trống"; break; }
                    var rd = Ratio(v => ParseDate(v) is not null);
                    (level, check) = rd >= 0.8 ? (0, $"Đọc ra ngày: {vals.Count(v => ParseDate(v) is not null)}/{vals.Count}") : (rd >= 0.3 ? 1 : 2, $"Chỉ {vals.Count(v => ParseDate(v) is not null)}/{vals.Count} ô đọc ra ngày");
                    break;
                case "ma":
                    if (vals.Count == 0) { level = 2; check = "Cột trống"; break; }
                    var nc = vals.Count(v => IsCode21(NormMa(v)));
                    (level, check) = nc == vals.Count ? (0, $"Mã 21 ký tự: {nc}/{vals.Count}") : (nc == 0 && vals.Count >= 3 ? 2 : 1, $"{vals.Count - nc}/{vals.Count} giá trị không phải mã 21 ký tự");
                    break;
                case "sl":
                    if (vals.Count == 0) { level = 2; check = "Cột trống"; break; }
                    var rs = Ratio(v => ParseNum(v) is not null);
                    (level, check) = rs >= 0.9 ? (0, "Số") : (rs >= 0.5 ? 1 : 2, $"Chỉ {(int)(rs * 100)}% ô là số");
                    break;
                case "net":
                    if (vals.Count == 0) { level = 2; check = "Cột trống"; break; }
                    (level, check) = CheckNet(data, res, j, NameOf);
                    break;
            }
            o.Add(new ColInfo(f, j, NameOf(j), samples, level, check));
        }
        return o;
    }

    private static (int, string) CheckNet(List<object?[]> data, ParseResult res, int net, Func<int, string> nameOf)
    {
        if (!res.Map.TryGetValue("sl", out var sl)) return (0, "");
        var width = data.Count == 0 ? 0 : data.Max(r => r.Length);
        // net = SL × cột p ?
        (int p, int ok, int n) best = (-1, 0, 0);
        for (var p = 0; p < width; p++)
        {
            if (p == net || p == sl) continue;
            int n = 0, ok = 0;
            foreach (var r in data)
            {
                if (ParseNum(At(r, sl)) is not double s || ParseNum(At(r, p)) is not double pv || ParseNum(At(r, net)) is not double nv || s == 0 || pv == 0) continue;
                n++; if (Math.Abs(nv - s * pv) <= Math.Max(0.01, Math.Abs(nv) * 0.002)) ok++;
            }
            if (n >= 3 && ok > best.ok) best = (p, ok, n);
        }
        if (best.p >= 0 && (double)best.ok / best.n >= 0.9)
            return (0, $"= SL × cột {DcxXlsx.ColName(best.p + 1)} ({nameOf(best.p)}) · {best.ok}/{best.n} dòng");
        // cột đang nhận là kg/kiện, tổng kg nằm ở cột t ?
        (int t, int ok, int n) rev = (-1, 0, 0);
        for (var t = 0; t < width; t++)
        {
            if (t == net || t == sl) continue;
            int n = 0, ok = 0;
            foreach (var r in data)
            {
                if (ParseNum(At(r, sl)) is not double s || ParseNum(At(r, net)) is not double pv || ParseNum(At(r, t)) is not double tv || s == 0 || pv == 0) continue;
                n++; if (Math.Abs(tv - s * pv) <= Math.Max(0.01, Math.Abs(tv) * 0.002)) ok++;
            }
            if (n >= 3 && ok > rev.ok) rev = (t, ok, n);
        }
        if (rev.t >= 0 && (double)rev.ok / rev.n >= 0.9)
            return (2, $"Cột này giống kg MỖI KIỆN — tổng kg có vẻ là cột {DcxXlsx.ColName(rev.t + 1)} ({nameOf(rev.t)})");
        return (0, "Chưa kiểm được SL × kg/kiện");
    }

    // ------------------------------------------------------------------ B: tìm lại cột khi file đổi tên / đổi chỗ

    private static bool Fits(string f, List<object?[]> data, int j, int? sl)
    {
        var vals = data.Select(r => At(r, j)).Where(v => !Blank(v)).ToList();
        if (vals.Count < 1) return false;
        double R(Func<object?, bool> ok) => (double)vals.Count(ok) / vals.Count;
        switch (f)
        {
            case "ngay": return R(v => ParseDate(v) is not null) >= 0.8;
            case "ma": return R(v => IsCode21(NormMa(v))) >= 0.5;
            case "sl": return R(v => ParseNum(v) is not null) >= 0.9;
            case "net": return R(v => ParseNum(v) is not null) >= 0.9;      // SL × kg/kiện = tổng kg: kiểm ở Analyze (file Kho thường không có cột kg/kiện)
            default: return true;
        }
    }

    /// <summary>Tên cột "không có tiêu đề" (trống hoặc nhãn của app).</summary>
    public static bool NoTitle(string? name) => string.IsNullOrWhiteSpace(name) || name.Trim().StartsWith("(không có tiêu đề", StringComparison.OrdinalIgnoreCase);

    private static HashSet<string> Words(string s) => Regex.Split(Strip(s), @"[^a-z0-9]+").Where(w => w.Length > 0).ToHashSet();
    /// <summary>Độ giống tên cột (0..1): từ chung + chứa nhau.</summary>
    public static double Similar(string a, string b)
    {
        var wa = Words(a); var wb = Words(b);
        if (wa.Count == 0 || wb.Count == 0) return 0;
        var inter = wa.Intersect(wb).Count();
        var j = (double)inter / wa.Union(wb).Count();
        var sa = Strip(a); var sb = Strip(b);
        if (sa.Length >= 2 && sb.Length >= 2 && (sa.Contains(sb) || sb.Contains(sa))) j = Math.Max(j, 0.6);
        return j;
    }

    public sealed class Resolved
    {
        public Dictionary<string, int> Map = new();
        public List<Proposal> Proposals = new();
        /// <summary>Có cột đã đổi chỗ / đổi tên so với lần nhớ (kể cả đã tự nhận lại im lặng).</summary>
        public bool Changed;
        /// <summary>Trường không tìm lại được (người dùng phải chọn).</summary>
        public List<string> Lost = new();
    }

    /// <summary>
    /// <paramref name="oldMap"/> / <paramref name="oldNames"/>: cột đã nhớ (chỉ số + tên lúc nhớ). Với từng trường:
    /// còn đúng tên ở đúng chỗ → giữ · tên còn nhưng đã dời chỗ, hoặc là tên gọi khác đã xác nhận → tự nhận lại (im lặng) ·
    /// tên biến mất → đoán theo chỗ cũ / tên gần giống / kiểu dữ liệu và ĐỀ XUẤT (người dùng xác nhận).
    /// </summary>
    public static Resolved Resolve(List<object?[]> aoa, int headerRow, IReadOnlyDictionary<string, int> oldMap, IReadOnlyDictionary<string, string> oldNames,
        Dictionary<string, List<string>>? aliases)
    {
        var r = new Resolved();
        var all = HeaderList(aoa, headerRow);
        var heads = all.Where(h => !h.Blank).ToList();
        var data = Data(aoa, headerRow);
        var used = new HashSet<int>();
        // 1) giữ / tự nhận lại theo tên
        var pending = new List<string>();
        foreach (var (f, j) in oldMap)
        {
            var nm = oldNames.GetValueOrDefault(f, "");
            // 1.371: cột không có tiêu đề → nhớ theo VỊ TRÍ (chữ cái cột); còn là cột không tiêu đề ở đúng chỗ đó thì giữ
            if (NoTitle(nm))
            {
                if (all.Any(h => h.J == j && h.Blank) && !used.Contains(j)) { r.Map[f] = j; used.Add(j); continue; }
                pending.Add(f); continue;
            }
            var key = Strip(nm);
            if (key.Length > 0 && heads.FirstOrDefault(h => h.J == j) is { } same && Strip(same.Name) == key) { r.Map[f] = j; used.Add(j); continue; }
            var byName = key.Length == 0 ? new() : heads.Where(h => Strip(h.Name) == key).ToList();
            if (byName.Count == 1) { r.Map[f] = byName[0].J; used.Add(byName[0].J); r.Changed |= byName[0].J != j; continue; }
            var al = aliases is not null && aliases.TryGetValue(f, out var l) ? l : null;
            var byAlias = al is null ? new() : heads.Where(h => al.Contains(Strip(h.Name))).ToList();
            if (byAlias.Count == 1) { r.Map[f] = byAlias[0].J; used.Add(byAlias[0].J); r.Changed = true; continue; }
            pending.Add(f);
        }
        // 2) tên biến mất → đoán (trường "sl" trước vì "net" cần nó để kiểm)
        foreach (var f in pending.OrderBy(x => x == "net" ? 1 : 0))
        {
            r.Changed = true;
            var old = oldNames.GetValueOrDefault(f, ""); var oldJ = oldMap[f];
            int? sl = r.Map.TryGetValue("sl", out var sj) ? sj : oldMap.TryGetValue("sl", out var so) ? so : null;
            (HeaderCol? h, double score, bool sameIdx, double sim)? pick = null;
            foreach (var h in heads)
            {
                if (used.Contains(h.J)) continue;
                var sameIdx = h.J == oldJ;
                var sim = Math.Max(Similar(old, h.Name), Names(f, aliases).Max(n => Similar(n, h.Name)));
                var fits = Fits(f, data, h.J, sl);
                if (!fits && !(f is "ghichu" or "size" or "ten" or "tl")) continue;
                var score = (sameIdx ? 2.0 : 0) + sim * 2 + (fits ? 1 : 0);
                if (score < 2.0) continue;     // phải có ít nhất: đúng chỗ cũ, hoặc tên gần giống + khớp dữ liệu
                if (pick is null || score > pick.Value.score) pick = (h, score, sameIdx, sim);
            }
            if (pick is { h: { } hit } p)
            {
                r.Map[f] = hit.J; used.Add(hit.J);
                var why = p.sameIdx ? "Đúng vị trí cũ" : "Tên gần giống";
                why += Fits(f, data, hit.J, sl) ? " · dữ liệu khớp kiểu cột này" : "";
                r.Proposals.Add(new Proposal(f, old, hit.J, hit.Name, why, p.sameIdx && p.sim > 0 || p.score >= 3.5));
            }
            else r.Lost.Add(f);
        }
        return r;
    }
}
