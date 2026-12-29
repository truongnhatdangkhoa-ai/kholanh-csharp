using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;

namespace KhoLanh.Core.Services;

/// <summary>
/// 1.325: cài đặt giao diện THEO TÀI KHOẢN, đi theo tài khoản sang mọi máy (ghim module, ẩn / hiện module).
/// Lưu ở bảng dùng chung db <see cref="Db"/> sheet <see cref="Sheet"/> (mỗi dòng = tài khoản + khóa + giá trị) qua <see cref="ISheetSource"/>
/// nên LAN / máy xem từ xa thấy chung như mọi module. Máy chưa có giá trị trên bảng chung nhưng có giá trị cũ trong settings của máy
/// (bản ≤ 1.324 lưu riêng từng máy) → lấy giá trị cũ và đưa lên bảng chung ngay lần đọc đầu (không mất ghim hiện có).
/// Settings của máy vẫn được ghi kèm làm bản sao khi không đọc được bảng chung.
/// </summary>
public sealed class UserPrefs
{
    public const string Db = ModuleBridge.TuyChonDb, Sheet = "GiaoDien";
    private readonly Func<ISheetSource> _src;
    private readonly SettingsService _settings;
    public UserPrefs(Func<ISheetSource> src, SettingsService settings) { _src = src; _settings = settings; }

    private static string Norm(string user) => (user ?? "").Trim().ToLowerInvariant();
    private static string Str(JsonNode? n) => n is null ? "" : (n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToJsonString().Trim('"'));

    private List<JsonObject> Rows() =>
        (JsonNode.Parse(_src().Read(Db, Sheet)) as JsonArray ?? new JsonArray()).OfType<JsonObject>().ToList();

    /// <summary>Khóa settings cũ (theo máy) của bản ≤ 1.324: «<paramref name="key"/>:&lt;tên đăng nhập&gt;».</summary>
    private static string LocalKey(string key, string user) => key + ":" + user;

    /// <summary>Giá trị của tài khoản: bảng chung → (chưa có) settings cũ của máy, đồng thời đưa lên bảng chung → "".</summary>
    public string Get(string user, string key)
    {
        user = Norm(user); if (user.Length == 0) return "";
        try
        {
            var row = Rows().LastOrDefault(r => Str(r["tk"]) == user && Str(r["khoa"]) == key);
            if (row is not null) return Str(row["giaTri"]);
        }
        catch { return _settings.Get(LocalKey(key, user), ""); }   // không đọc được bảng chung → dùng bản sao trên máy
        var old = _settings.Get(LocalKey(key, user), "");
        if (old.Length > 0) { try { Write(user, key, old); } catch { } }   // chuyển lần đầu: máy này có giá trị cũ mà bảng chung chưa có
        return old;
    }

    /// <summary>1.329: các khóa của tài khoản bắt đầu bằng <paramref name="prefix"/> (chỉ bảng chung) với giá trị khác rỗng.</summary>
    public List<(string Key, string Value)> Entries(string user, string prefix)
    {
        user = Norm(user);
        try { return Rows().Where(r => Str(r["tk"]) == user && Str(r["khoa"]).StartsWith(prefix, StringComparison.Ordinal) && Str(r["giaTri"]).Length > 0).Select(r => (Str(r["khoa"]), Str(r["giaTri"]))).ToList(); }
        catch { return new(); }
    }

    /// <summary>Ghi giá trị (rỗng cũng ghi: «đã xóa hết» khác với «chưa từng đặt») + bản sao trên máy.</summary>
    public void Set(string user, string key, string value)
    {
        user = Norm(user); if (user.Length == 0) return;
        try { _settings.Set(LocalKey(key, user), value); } catch { }
        Write(user, key, value);
    }

    private void Write(string user, string key, string value)
    {
        var rows = Rows().Where(r => !(Str(r["tk"]) == user && Str(r["khoa"]) == key)).ToList();
        rows.Add(new JsonObject { ["tk"] = user, ["khoa"] = key, ["giaTri"] = value });
        _src().Write(Db, new Dictionary<string, JsonArray?> { [Sheet] = new JsonArray(rows.Select(r => (JsonNode)r.DeepClone()).ToArray()) });
    }
}
