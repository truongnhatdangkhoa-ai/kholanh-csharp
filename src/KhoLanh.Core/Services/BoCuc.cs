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
/// 1.329: bố cục theo tài khoản (khóa <c>bocuc.*</c> ở <see cref="UserPrefs"/>) + MẪU theo vai / công việc do Quản trị đặt.
/// Ba lớp: mặc định phần mềm → mẫu (gán cho tài khoản; chưa gán thì mẫu trùng tên vai: «Quản trị» / «Quản lý» / «Nhân viên») → của tôi.
/// Mẫu lưu ở sheet <see cref="MauSheet"/> (dòng {mau, khoa, giaTri}) cùng db với UserPrefs nên LAN / máy xem từ xa thấy chung.
/// </summary>
public sealed class BoCuc
{
    public const string KTq = "bocuc.tq", KMenu = "bocuc.menu", KMenu2 = "bocuc.menu2", PinKey = "ui_ghim_menu", KCot = "bocuc.cot:", KMau = "bocuc.mau", MauSheet = "MauBoCuc";
    private readonly UserPrefs _prefs; private readonly Func<ISheetSource> _src;
    public BoCuc(UserPrefs prefs, Func<ISheetSource> src) { _prefs = prefs; _src = src; }

    private static string Str(JsonNode? n) => n is null ? "" : (n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToJsonString().Trim('"'));
    private List<JsonObject> MauRows()
    {
        try { return (JsonNode.Parse(_src().Read(UserPrefs.Db, MauSheet)) as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList(); } catch { return new(); }
    }

    /// <summary>Giá trị riêng của tài khoản (rỗng = chưa tự sắp xếp).</summary>
    public string Own(string user, string key) => _prefs.Get(user, key);
    public void SetOwn(string user, string key, string value) => _prefs.Set(user, key, value);

    /// <summary>Tên mẫu áp cho tài khoản: đã được Quản trị gán → mẫu đó; chưa → mẫu trùng tên vai.</summary>
    public string MauOf(string user, string role) { var m = _prefs.Get(user, KMau); return m.Length > 0 ? m : Roles.Label(role); }
    public void AssignMau(string user, string mau) => _prefs.Set(user, KMau, mau);

    /// <summary>Giá trị hiệu lực: của tôi → mẫu → "" (mặc định phần mềm).</summary>
    public string Get(string user, string role, string key)
    {
        var own = Own(user, key); if (own.Length > 0) return own;
        return MauValue(MauOf(user, role), key);
    }
    public bool HasOwn(string user, string key) => Own(user, key).Length > 0;

    public string MauValue(string mau, string key) =>
        MauRows().LastOrDefault(r => Str(r["mau"]) == mau && Str(r["khoa"]) == key) is { } r ? Str(r["giaTri"]) : "";
    public List<string> MauNames()
    {
        var l = Roles.All.Select(Roles.Label).ToList();
        foreach (var r in MauRows()) { var m = Str(r["mau"]); if (m.Length > 0 && !l.Contains(m)) l.Add(m); }
        return l;
    }
    public void SetMau(string mau, string key, string value)
    {
        var rows = MauRows().Where(r => !(Str(r["mau"]) == mau && Str(r["khoa"]) == key)).ToList();
        if (value.Length > 0) rows.Add(new JsonObject { ["mau"] = mau, ["khoa"] = key, ["giaTri"] = value });
        _src().Write(UserPrefs.Db, new Dictionary<string, JsonArray?> { [MauSheet] = new JsonArray(rows.Select(r => (JsonNode)r.DeepClone()).ToArray()) });
    }
    public void DeleteMau(string mau)
    {
        var rows = MauRows().Where(r => Str(r["mau"]) != mau).ToList();
        _src().Write(UserPrefs.Db, new Dictionary<string, JsonArray?> { [MauSheet] = new JsonArray(rows.Select(r => (JsonNode)r.DeepClone()).ToArray()) });
    }

    /// <summary>Quản trị: chép bố cục RIÊNG của <paramref name="user"/> (Tổng quan, menu, mọi bảng) làm nội dung mẫu — thay hẳn mẫu cũ.</summary>
    public int SaveAsMau(string user, string mau)
    {
        var mine = _prefs.Entries(user, "bocuc.").Where(e => e.Key != KMau).ToList();
        var rows = MauRows().Where(r => Str(r["mau"]) != mau).ToList();
        foreach (var (k, v) in mine) rows.Add(new JsonObject { ["mau"] = mau, ["khoa"] = k, ["giaTri"] = v });
        // mẫu rỗng vẫn phải «tồn tại» để hiện trong danh sách
        if (mine.Count == 0) rows.Add(new JsonObject { ["mau"] = mau, ["khoa"] = "_", ["giaTri"] = "1" });
        _src().Write(UserPrefs.Db, new Dictionary<string, JsonArray?> { [MauSheet] = new JsonArray(rows.Select(r => (JsonNode)r.DeepClone()).ToArray()) });
        return mine.Count;
    }

    /// <summary>«Về mặc định của mẫu»: xóa mọi bố cục riêng của tài khoản (không đụng việc gán mẫu), kể cả module đã ghim kiểu cũ.</summary>
    public void ResetOwn(string user) { foreach (var (k, _) in _prefs.Entries(user, "bocuc.")) if (k != KMau) _prefs.Set(user, k, ""); ClearPins(user); }
    private void ClearPins(string user) { try { if (_prefs.Get(user, PinKey).Length > 0) _prefs.Set(user, PinKey, ""); } catch { } }

    // ---- 1.344: menu đầy đủ (thanh chính + cụm + đổi tên)
    /// <summary>Bố cục menu hiệu lực: của tôi (mới) → của tôi (kiểu cũ 1.329 + ghim) → mẫu (mới) → mẫu (cũ) → mặc định. Nguồn nào hỏng thì bỏ qua; KHÔNG BAO GIỜ ném lỗi, luôn đủ mọi module đúng 1 lần.</summary>
    public MenuPlan.Layout EffectiveMenu(string user, string role, MenuPlan.Layout def)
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
                    return MenuPlan.FromLegacy(def, BoCucList.ParseMenu(Get(user, role, KMenu)), pins);
                },
                () => MenuPlan.Parse(MauValue(MauOf(user, role), KMenu2)),
                () => { var v = MauValue(MauOf(user, role), KMenu); return v.Length == 0 ? null : MenuPlan.FromLegacy(def, BoCucList.ParseMenu(v), Array.Empty<string>()); },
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
    /// <summary>Chỉ bỏ bố cục MENU riêng (Tổng quan / cột bảng giữ nguyên) → quay về mẫu của vai / mặc định.</summary>
    public void ResetMenu(string user)
    {
        if (Own(user, KMenu2).Length > 0) SetOwn(user, KMenu2, "");
        if (Own(user, KMenu).Length > 0) SetOwn(user, KMenu, "");
        ClearPins(user);
    }
}
