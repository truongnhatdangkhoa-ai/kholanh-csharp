using System.Text.Json.Nodes;

namespace KhoLanh.Core.Services;

/// <summary>
/// 1.344: bố cục menu đầy đủ theo tài khoản — hàm thuần. Thanh menu chính = danh sách mục THEO THỨ TỰ, mỗi mục là 1 module (nút) hoặc 1 cụm (menu thả xuống).
/// Người dùng chuyển module ra thanh chính / sang cụm khác / đổi thứ tự / tạo – đổi tên – xóa cụm / đổi tên module.
/// BẤT BIẾN (<see cref="Resolve"/>): mọi module của phần mềm xuất hiện ĐÚNG 1 LẦN — dữ liệu hỏng, trùng, tham chiếu module không còn → tự bỏ; module thiếu → về cụm mặc định (hoặc cuối thanh chính).
/// Không ẩn / xóa module; quyền truy cập do tầng giao diện lọc (cất nguyên vị trí của module chưa đủ quyền).
/// </summary>
public static class MenuPlan
{
    public abstract record Top;
    public sealed record ModTop(string Key) : Top;
    /// <param name="Id">mã cụm (cụm mặc định = tên nhóm gốc; cụm tự tạo = "u1", "u2"…)</param>
    /// <param name="Name">tên do người dùng đặt ("" = tên mặc định)</param>
    public sealed record GrpTop(string Id, string Name, List<string> Keys) : Top;

    public sealed class Layout
    {
        public List<Top> Tops { get; set; } = new();
        /// <summary>khóa module → tên hiển thị do người dùng đặt</summary>
        public Dictionary<string, string> Labels { get; set; } = new(StringComparer.Ordinal);
        public Layout Clone() => new() { Tops = Tops.Select(t => t is GrpTop g ? (Top)new GrpTop(g.Id, g.Name, g.Keys.ToList()) : t).ToList(), Labels = new(Labels, StringComparer.Ordinal) };
    }

    public const int MaxName = 40;

    /// <summary>Tên người dùng đặt: bỏ ký tự điều khiển, gộp khoảng trắng, tối đa 40 ký tự; rỗng → "".</summary>
    public static string CleanName(string? s)
    {
        if (string.IsNullOrWhiteSpace(s)) return "";
        var t = string.Join(' ', new string(s.Select(c => char.IsControl(c) ? ' ' : c).ToArray()).Split(' ', StringSplitOptions.RemoveEmptyEntries));
        return t.Length > MaxName ? t[..MaxName].TrimEnd() : t;
    }

    /// <summary>Mã cụm mới chưa trùng ("u1", "u2"…).</summary>
    public static string NewGroupId(Layout l)
    {
        var used = l.Tops.OfType<GrpTop>().Select(g => g.Id).ToHashSet(StringComparer.Ordinal);
        for (var i = 1; ; i++) if (!used.Contains("u" + i)) return "u" + i;
    }

    /// <summary>Cụm mặc định của từng module (null = nút riêng trên thanh chính).</summary>
    public static Dictionary<string, string?> Homes(Layout def)
    {
        var d = new Dictionary<string, string?>(StringComparer.Ordinal);
        foreach (var t in def.Tops) { if (t is ModTop m) d[m.Key] = null; else if (t is GrpTop g) foreach (var k in g.Keys) d[k] = g.Id; }
        return d;
    }

    /// <summary>Bố cục hiệu lực = bản lưu <paramref name="saved"/> (null = mặc định) hợp nhất với mặc định <paramref name="def"/>.</summary>
    public static Layout Resolve(Layout def, Layout? saved)
    {
        var homes = Homes(def);
        var res = new Layout();
        if (saved is null) return def.Clone();
        var seen = new HashSet<string>(StringComparer.Ordinal); var gids = new HashSet<string>(StringComparer.Ordinal);
        foreach (var t in saved.Tops)
        {
            if (t is ModTop m) { if (homes.ContainsKey(m.Key) && seen.Add(m.Key)) res.Tops.Add(new ModTop(m.Key)); }
            else if (t is GrpTop g)
            {
                var id = (g.Id ?? "").Trim(); if (id.Length == 0 || !gids.Add(id)) continue;
                var keys = new List<string>(); foreach (var k in g.Keys) if (homes.ContainsKey(k) && seen.Add(k)) keys.Add(k);
                var name = CleanName(g.Name);
                // cụm tự tạo mà không còn tên → tên chung; cụm mặc định để trống = tên mặc định
                if (name.Length == 0 && !def.Tops.OfType<GrpTop>().Any(d => d.Id == id)) name = "Cụm " + id.TrimStart('u');
                res.Tops.Add(new GrpTop(id, name, keys));
            }
        }
        // module thiếu (mới của bản cập nhật / bản lưu cũ): về cụm mặc định nếu cụm đó còn, không thì thêm cuối thanh chính — theo thứ tự mặc định
        foreach (var k in AllKeys(def))
        {
            if (seen.Contains(k)) continue;
            var home = homes[k];
            if (home is not null && res.Tops.OfType<GrpTop>().FirstOrDefault(g => g.Id == home) is { } hg) hg.Keys.Add(k);
            else res.Tops.Add(new ModTop(k));
            seen.Add(k);
        }
        foreach (var kv in saved.Labels) { var n = CleanName(kv.Value); if (n.Length > 0 && homes.ContainsKey(kv.Key)) res.Labels[kv.Key] = n; }
        return res;
    }

    public static IEnumerable<string> AllKeys(Layout l) => l.Tops.SelectMany(t => t is ModTop m ? new List<string> { m.Key } : ((GrpTop)t).Keys);

    // ---------------------------------------------------------------- thao tác sửa (trả về bố cục mới; không đụng bản gốc)

    private static (Layout l, int idx, GrpTop? grp, int pos) Find(Layout src, string key)
    {
        var l = src.Clone();
        for (var i = 0; i < l.Tops.Count; i++)
        {
            if (l.Tops[i] is ModTop m && m.Key == key) return (l, i, null, -1);
            if (l.Tops[i] is GrpTop g && g.Keys.IndexOf(key) is var p and >= 0) return (l, i, g, p);
        }
        return (l, -1, null, -1);
    }
    private static Layout Detach(Layout l, string key)
    {
        for (var i = 0; i < l.Tops.Count; i++)
        {
            if (l.Tops[i] is ModTop m && m.Key == key) { l.Tops.RemoveAt(i); return l; }
            if (l.Tops[i] is GrpTop g && g.Keys.Remove(key)) return l;
        }
        return l;
    }

    /// <summary>Đưa module vào cụm <paramref name="groupId"/> tại vị trí <paramref name="pos"/> (-1 = cuối). Cụm không có → không đổi.</summary>
    public static Layout MoveToGroup(Layout src, string key, string groupId, int pos = -1)
    {
        if (!AllKeys(src).Contains(key) || !src.Tops.OfType<GrpTop>().Any(g => g.Id == groupId)) return src;
        var l = Detach(src.Clone(), key);
        var g = l.Tops.OfType<GrpTop>().First(x => x.Id == groupId);
        g.Keys.Insert(pos < 0 || pos > g.Keys.Count ? g.Keys.Count : pos, key);
        return l;
    }

    /// <summary>Đưa module ra thanh chính tại vị trí <paramref name="index"/> (-1 = cuối), tính theo danh sách SAU khi đã rút module khỏi chỗ cũ.</summary>
    public static Layout MoveToBar(Layout src, string key, int index = -1)
    {
        if (!AllKeys(src).Contains(key)) return src;
        var l = Detach(src.Clone(), key);
        l.Tops.Insert(index < 0 || index > l.Tops.Count ? l.Tops.Count : index, new ModTop(key));
        return l;
    }

    /// <summary>Đặt module ngay TRƯỚC / SAU module khác <paramref name="target"/>, ở nơi module đó đang đứng (trên thanh chính → thành nút; trong cụm → vào cụm đó). Theo tên, không phải chỉ số — không sai lệch khi có module chưa đủ quyền bị giấu.</summary>
    public static Layout PlaceNear(Layout src, string key, string target, bool after)
    {
        if (key == target || !AllKeys(src).Contains(key) || !AllKeys(src).Contains(target)) return src;
        var l = Detach(src.Clone(), key);
        for (var i = 0; i < l.Tops.Count; i++)
        {
            if (l.Tops[i] is ModTop m && m.Key == target) { l.Tops.Insert(after ? i + 1 : i, new ModTop(key)); return l; }
            if (l.Tops[i] is GrpTop g && g.Keys.IndexOf(target) is var p and >= 0) { g.Keys.Insert(after ? p + 1 : p, key); return l; }
        }
        return src;
    }
    /// <summary>Đặt module trước / sau CỤM <paramref name="groupId"/> trên thanh chính (thành nút).</summary>
    public static Layout PlaceNearGroup(Layout src, string key, string groupId, bool after)
    {
        if (!AllKeys(src).Contains(key) || !src.Tops.OfType<GrpTop>().Any(g => g.Id == groupId)) return src;
        var l = Detach(src.Clone(), key); var i = l.Tops.FindIndex(t => t is GrpTop g && g.Id == groupId);
        l.Tops.Insert(after ? i + 1 : i, new ModTop(key)); return l;
    }
    /// <summary>Đặt cụm <paramref name="groupId"/> trước / sau mục khác của thanh chính: <paramref name="target"/> là khóa module (nút, hoặc module trong cụm → tính theo cụm đó) hoặc "g:&lt;mã cụm&gt;".</summary>
    public static Layout PlaceGroupNear(Layout src, string groupId, string target, bool after)
    {
        var l = src.Clone(); var gi = l.Tops.FindIndex(t => t is GrpTop g && g.Id == groupId); if (gi < 0) return src;
        int ti(Layout x) => x.Tops.FindIndex(t => target.StartsWith("g:") ? t is GrpTop g && g.Id == target[2..] : t is ModTop m ? m.Key == target : ((GrpTop)t).Keys.Contains(target));
        if (ti(l) < 0 || ti(l) == gi) return src;
        var g2 = l.Tops[gi]; l.Tops.RemoveAt(gi); var j = ti(l); l.Tops.Insert(after ? j + 1 : j, g2); return l;
    }

    /// <summary>Đổi chỗ cả cụm trên thanh chính (chỉ số sau khi rút cụm ra).</summary>
    public static Layout MoveGroup(Layout src, string groupId, int index)
    {
        var l = src.Clone(); var i = l.Tops.FindIndex(t => t is GrpTop g && g.Id == groupId); if (i < 0) return src;
        var g2 = l.Tops[i]; l.Tops.RemoveAt(i); l.Tops.Insert(Math.Clamp(index, 0, l.Tops.Count), g2); return l;
    }

    /// <summary>Lên / xuống 1 bước trong danh sách chứa nó (cụm hoặc thanh chính). <paramref name="d"/> = -1 / +1.</summary>
    public static Layout Step(Layout src, string key, int d)
    {
        var (l, idx, g, pos) = Find(src, key); if (idx < 0) return src;
        if (g is null) { var j = idx + d; if (j < 0 || j >= l.Tops.Count) return src; (l.Tops[idx], l.Tops[j]) = (l.Tops[j], l.Tops[idx]); return l; }
        var q = pos + d; if (q < 0 || q >= g.Keys.Count) return src; (g.Keys[pos], g.Keys[q]) = (g.Keys[q], g.Keys[pos]); return l;
    }
    public static Layout StepGroup(Layout src, string groupId, int d)
    {
        var l = src.Clone(); var i = l.Tops.FindIndex(t => t is GrpTop g && g.Id == groupId); var j = i + d;
        if (i < 0 || j < 0 || j >= l.Tops.Count) return src; (l.Tops[i], l.Tops[j]) = (l.Tops[j], l.Tops[i]); return l;
    }

    /// <summary>Tạo cụm trống (cuối thanh chính). Tên rỗng → «Cụm mới».</summary>
    public static (Layout, string id) AddGroup(Layout src, string name)
    {
        var l = src.Clone(); var id = NewGroupId(l); var n = CleanName(name); if (n.Length == 0) n = "Cụm mới";
        l.Tops.Add(new GrpTop(id, n, new())); return (l, id);
    }
    public static Layout RenameGroup(Layout src, string groupId, string name)
    {
        var l = src.Clone(); var i = l.Tops.FindIndex(t => t is GrpTop g && g.Id == groupId); if (i < 0) return src;
        var g = (GrpTop)l.Tops[i]; l.Tops[i] = g with { Name = CleanName(name) }; return l;
    }
    /// <summary>Đổi tên module ("" = về tên gốc).</summary>
    public static Layout RenameModule(Layout src, string key, string name)
    {
        if (!AllKeys(src).Contains(key)) return src;
        var l = src.Clone(); var n = CleanName(name); if (n.Length == 0) l.Labels.Remove(key); else l.Labels[key] = n; return l;
    }

    /// <summary>Xóa cụm: module về cụm mặc định của nó nếu cụm đó đang có (và khác cụm bị xóa), không thì thành nút ngay tại chỗ cụm. KHÔNG mất module nào.</summary>
    public static Layout RemoveGroup(Layout src, string groupId, Layout def)
    {
        var l = src.Clone(); var i = l.Tops.FindIndex(t => t is GrpTop g && g.Id == groupId); if (i < 0) return src;
        var g = (GrpTop)l.Tops[i]; l.Tops.RemoveAt(i); var homes = Homes(def); var at = i;
        foreach (var k in g.Keys)
        {
            var home = homes.GetValueOrDefault(k);
            if (home is not null && home != groupId && l.Tops.OfType<GrpTop>().FirstOrDefault(x => x.Id == home) is { } hg) hg.Keys.Add(k);
            else l.Tops.Insert(Math.Min(at++, l.Tops.Count), new ModTop(k));
        }
        return l;
    }

    /// <summary>Phiên bản định dạng hiện tại của bản lưu (2 = 1.344; 3 = 1.400 sau khi chuyển module ở <see cref="Moved"/>).</summary>
    public const int FormatVersion = 3;
    /// <summary>1.400: module đổi cụm mặc định — bản lưu cũ hơn (v &lt; 3) đang đặt module này ở đâu cũng bỏ vị trí cũ để <see cref="Resolve"/> đưa về cụm mặc định mới
    /// (Gia công: nút riêng → cụm Tồn kho). Bản lưu từ 1.400 trở đi giữ đúng chỗ người dùng xếp. Tên tự đặt (Labels) giữ nguyên.</summary>
    public static readonly string[] Moved = { "m25gc" };

    // ---------------------------------------------------------------- lưu / đọc JSON  {"v":3,"t":[{"k":"m","i":"m9"},{"k":"g","i":"TỒN KHO","n":"","m":["m1"]}],"l":{"m9":"Tên"}}

    public static string ToJson(Layout l)
    {
        var t = new JsonArray();
        foreach (var x in l.Tops)
            t.Add(x is ModTop m ? new JsonObject { ["k"] = "m", ["i"] = m.Key }
                 : new JsonObject { ["k"] = "g", ["i"] = ((GrpTop)x).Id, ["n"] = ((GrpTop)x).Name, ["m"] = new JsonArray(((GrpTop)x).Keys.Select(y => (JsonNode)JsonValue.Create(y)!).ToArray()) });
        var lab = new JsonObject(); foreach (var kv in l.Labels) lab[kv.Key] = kv.Value;
        return new JsonObject { ["v"] = FormatVersion, ["t"] = t, ["l"] = lab }.ToJsonString();
    }

    /// <summary>Đọc bản lưu; sai định dạng → null (người gọi dùng nguồn kế tiếp / mặc định). Không ném lỗi.</summary>
    public static Layout? Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return null;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o || o["t"] is not JsonArray arr) return null;
            var l = new Layout();
            foreach (var n in arr)
            {
                if (n is not JsonObject x) continue;
                var k = Str(x["k"]); var id = Str(x["i"]); if (id.Length == 0) continue;
                if (k == "m") l.Tops.Add(new ModTop(id));
                else if (k == "g") l.Tops.Add(new GrpTop(id, Str(x["n"]), (x["m"] as JsonArray)?.Select(Str).Where(s => s.Length > 0).ToList() ?? new()));
            }
            if (o["l"] is JsonObject lo) foreach (var kv in lo) { var s = Str(kv.Value); if (s.Length > 0) l.Labels[kv.Key] = s; }
            var ver = 0; try { ver = o["v"]?.GetValue<int>() ?? 0; } catch { }
            if (ver < FormatVersion)
            {
                l.Tops.RemoveAll(t => t is ModTop m && Moved.Contains(m.Key));
                foreach (var g in l.Tops.OfType<GrpTop>()) g.Keys.RemoveAll(k => Moved.Contains(k));
            }
            return l;
        }
        catch { return null; }
    }
    private static string Str(JsonNode? n) { try { return n is JsonValue v && v.TryGetValue<string>(out var s) ? s : ""; } catch { return ""; } }

    // ---------------------------------------------------------------- nạp bố cục cũ (1.329 «bocuc.menu» + 1.302 ghim)

    /// <summary>Bố cục cũ: nhóm / module xếp trong nhóm gốc (<see cref="BoCucList.ApplyMenu"/>) + module đã ghim thành nút ngay sau mục đầu. Nhóm gốc chỉ 1 module = nút.</summary>
    public static Layout FromLegacy(Layout def, BoCucList.MenuLayout v1, IEnumerable<string> pins)
    {
        var defGroups = def.Tops.OfType<GrpTop>().ToDictionary(g => g.Id, g => g, StringComparer.Ordinal);
        // menu gốc dạng (nhóm, khóa): cụm mặc định + mỗi nút lẻ là 1 «nhóm» 1 module tên = khóa
        var menu = def.Tops.Select(t => t is GrpTop g ? (g.Id, g.Keys.ToList()) : (((ModTop)t).Key, new List<string> { ((ModTop)t).Key })).ToList();
        var ord = BoCucList.ApplyMenu(menu, v1);
        var pinSet = new List<string>(); foreach (var p in pins) if (p != "lx" && !pinSet.Contains(p)) pinSet.Add(p);
        var l = new Layout();
        foreach (var (gid, keys) in ord)
        {
            var ks = keys.Where(k => !pinSet.Contains(k)).ToList();
            if (defGroups.ContainsKey(gid)) l.Tops.Add(new GrpTop(gid, "", ks)); else foreach (var k in ks) l.Tops.Add(new ModTop(k));
        }
        var at = Math.Min(1, l.Tops.Count);
        foreach (var p in pinSet) l.Tops.Insert(at++, new ModTop(p));
        return l;   // khóa ghim không còn tồn tại / nhóm thiếu → Resolve lo
    }
}
