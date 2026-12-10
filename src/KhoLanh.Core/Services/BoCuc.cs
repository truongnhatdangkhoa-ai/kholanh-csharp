using System.Text.Json;
using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;

namespace KhoLanh.Core.Services;

/// <summary>1.329: thứ tự thẻ Tổng quan / nhóm + module trong menu / cột bảng — hàm thuần. CHỈ ĐỔI CHỖ: hợp nhất, không thể làm mất mục nào.</summary>
public static class BoCucList
{
    /// <summary>Thứ tự đã lưu ∩ mục hiện có (bỏ mục không còn, bỏ trùng), mục MỚI của phần mềm mà bản lưu chưa biết thêm vào CUỐI.</summary>
    public static List<string> Merge(IEnumerable<string>? saved, IEnumerable<string> all)
    {
        var a = all.ToList(); var set = new HashSet<string>(a, StringComparer.Ordinal); var seen = new HashSet<string>(StringComparer.Ordinal);
        var res = new List<string>();
        foreach (var s in saved ?? Array.Empty<string>()) if (set.Contains(s) && seen.Add(s)) res.Add(s);
        foreach (var s in a) if (seen.Add(s)) res.Add(s);
        return res;
    }

    public static List<string> ParseList(string json)
    {
        try { return (JsonNode.Parse(json) as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList() ?? new(); } catch { return new(); }
    }
    public static string ToJson(IEnumerable<string> list) => new JsonArray(list.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()).ToJsonString();

    // ---- menu: {"g":[nhóm...], "m":{"nhóm":[khóa module...]}}
    public sealed record MenuLayout(List<string> Groups, Dictionary<string, List<string>> Items)
    {
        public static MenuLayout Empty => new(new(), new());
        public bool IsEmpty => Groups.Count == 0 && Items.Count == 0;
    }
    public static MenuLayout ParseMenu(string json)
    {
        try
        {
            var o = JsonNode.Parse(json) as JsonObject; if (o is null) return MenuLayout.Empty;
            var g = (o["g"] as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList() ?? new();
            var m = new Dictionary<string, List<string>>(StringComparer.Ordinal);
            if (o["m"] is JsonObject mo) foreach (var kv in mo) m[kv.Key] = (kv.Value as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").Where(x => x.Length > 0).ToList() ?? new();
            return new(g, m);
        }
        catch { return MenuLayout.Empty; }
    }
    public static string ToJson(MenuLayout l)
    {
        var m = new JsonObject(); foreach (var kv in l.Items) m[kv.Key] = new JsonArray(kv.Value.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        return new JsonObject { ["g"] = new JsonArray(l.Groups.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()), ["m"] = m }.ToJsonString();
    }

    /// <summary>Menu hiện có (nhóm → khóa module) xếp theo bố cục đã lưu. Nhóm / module mới thêm cuối; module chỉ ở đúng nhóm gốc của nó.</summary>
    public static List<(string Group, List<string> Keys)> ApplyMenu(IReadOnlyList<(string Group, List<string> Keys)> menu, MenuLayout layout)
    {
        var groups = Merge(layout.Groups, menu.Select(x => x.Group));
        var res = new List<(string, List<string>)>();
        foreach (var g in groups)
        {
            var orig = menu.First(x => x.Group == g).Keys;
            res.Add((g, layout.Items.TryGetValue(g, out var saved) ? Merge(saved, orig) : orig.ToList()));
        }
        return res;
    }

    // ---- cột bảng: {"o":[tiêu đề cột theo thứ tự], "p": số cột ghim trái}
    public sealed record ColLayout(List<string> Order, int Pinned);
    public static ColLayout? ParseCols(string json)
    {
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return null;
            var ord = (o["o"] as JsonArray)?.Select(n => n?.GetValue<string>() ?? "").ToList() ?? new();
            return ord.Count == 0 ? null : new(ord, o["p"]?.GetValue<int>() ?? 0);
        }
        catch { return null; }
    }
    public static string ToJson(ColLayout l) => new JsonObject { ["o"] = new JsonArray(l.Order.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray()), ["p"] = l.Pinned }.ToJsonString();

    /// <summary>Hoán vị hiển thị: kết quả[vị trí nhìn thấy] = chỉ số cột gốc. Khớp theo TÊN cột; cột mới / trùng tên chưa có trong bản lưu đứng cuối theo thứ tự gốc.
    /// Tên trùng nhau trong cùng bảng được ghép lần lượt (lần 1, lần 2…).</summary>
    public static int[] ColumnOrder(IReadOnlyList<string> headers, ColLayout? layout)
    {
        var n = headers.Count; var id = Enumerable.Range(0, n).ToArray();
        if (layout is null) return id;
        var used = new bool[n]; var res = new List<int>();
        foreach (var name in layout.Order)
            for (var i = 0; i < n; i++) if (!used[i] && headers[i] == name) { used[i] = true; res.Add(i); break; }
        for (var i = 0; i < n; i++) if (!used[i]) res.Add(i);
        return res.ToArray();
    }
}

/// <summary>
/// 1.329: bố cục theo tài khoản (khóa <c>bocuc.*</c> ở <see cref="UserPrefs"/>, đi theo tài khoản sang mọi máy).
/// 1.399: bỏ «Mẫu bố cục theo vai» — chỉ còn 2 lớp: bố cục riêng của tài khoản → mặc định phần mềm (sheet MauBoCuc cũ không còn đọc).
/// </summary>
public sealed class BoCuc
{
    public const string KTq = "bocuc.tq", KMenu = "bocuc.menu", KMenu2 = "bocuc.menu2", PinKey = "ui_ghim_menu", KCot = "bocuc.cot:";
    /// <summary>Khóa gán mẫu theo vai cũ (1.329–1.398) — chỉ để <see cref="ResetOwn"/> không coi là bố cục.</summary>
    private const string KMauCu = "bocuc.mau";
    private readonly UserPrefs _prefs;
    public BoCuc(UserPrefs prefs) { _prefs = prefs; }

    /// <summary>Giá trị riêng của tài khoản (rỗng = chưa tự sắp xếp → mặc định phần mềm).</summary>
    public string Own(string user, string key) => _prefs.Get(user, key);
    public void SetOwn(string user, string key, string value) => _prefs.Set(user, key, value);
    public bool HasOwn(string user, string key) => Own(user, key).Length > 0;

    /// <summary>Xóa mọi bố cục riêng của tài khoản (kể cả module đã ghim kiểu cũ) → mặc định phần mềm.</summary>
    public void ResetOwn(string user) { foreach (var (k, _) in _prefs.Entries(user, "bocuc.")) if (k != KMauCu) _prefs.Set(user, k, ""); ClearPins(user); }
    private void ClearPins(string user) { try { if (_prefs.Get(user, PinKey).Length > 0) _prefs.Set(user, PinKey, ""); } catch { } }

    // ---- 1.344: menu đầy đủ (thanh chính + cụm + đổi tên)
    /// <summary>Bố cục menu hiệu lực: của tôi (mới) → của tôi (kiểu cũ 1.329 + ghim) → mặc định. Nguồn nào hỏng thì bỏ qua; KHÔNG BAO GIỜ ném lỗi, luôn đủ mọi module đúng 1 lần.</summary>
    public MenuPlan.Layout EffectiveMenu(string user, MenuPlan.Layout def)
    {
        try
        {
            var cand = new List<Func<MenuPlan.Layout?>>
            {
                () => MenuPlan.Parse(Own(user, KMenu2)),
                () =>
                {
                    var pins = _prefs.Get(user, PinKey).Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => x.Trim()).Where(x => x.Length > 0).ToList();
                    if (Own(user, KMenu).Length == 0 && pins.Count == 0) return null;
                    return MenuPlan.FromLegacy(def, BoCucList.ParseMenu(Own(user, KMenu)), pins);
                },
            };
            foreach (var c in cand) { MenuPlan.Layout? l = null; try { l = c(); } catch { } if (l is not null) return MenuPlan.Resolve(def, l); }
        }
        catch { }
        return def.Clone();
    }
    /// <summary>Lưu bố cục menu riêng (thay hẳn bản kiểu 1.329 + ghim của tài khoản — không còn 2 nguồn chồng nhau).</summary>
    public void SaveMenu(string user, MenuPlan.Layout l)
    {
        SetOwn(user, KMenu2, MenuPlan.ToJson(l));
        if (Own(user, KMenu).Length > 0) SetOwn(user, KMenu, "");
        ClearPins(user);
    }
    /// <summary>Chỉ bỏ bố cục MENU riêng → mặc định phần mềm.</summary>
    public void ResetMenu(string user)
    {
        if (Own(user, KMenu2).Length > 0) SetOwn(user, KMenu2, "");
        if (Own(user, KMenu).Length > 0) SetOwn(user, KMenu, "");
        ClearPins(user);
    }
}
