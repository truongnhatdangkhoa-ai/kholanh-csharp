using System.Globalization;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;

namespace KhoLanh.Core.TonKho;

/// <summary>1.410: một mã đã chuyển nhóm — nhớ bền cho mọi lần nạp file sau (thay «chuyển tay» theo số dòng).
/// Khóa: Mã hàng + Đặc tính + Khóa 3 (An An = Hợp đồng; Kho gửi = Số lô).</summary>
public sealed class MaChuyen
{
    public string Ma = "", DacTinh = "", Khoa3 = "", Ten = "", Target = "", By = "", At = "";
    public string Key => ChuyenMa.Key(Ma, DacTinh, Khoa3);
    public MaChuyen Clone() => (MaChuyen)MemberwiseClone();
}

public static class ChuyenMa
{
    public const string Sheet = "ChuyenMa";

    private static string N(string? s) => Regex.Replace((s ?? "").Trim(), @"\s+", " ").ToUpperInvariant();
    public static string Key(string? ma, string? dt, string? k3) => N(ma) + "\u0001" + N(dt) + "\u0001" + N(k3);

    public static List<MaChuyen> Parse(JsonNode? payload)
    {
        var list = new List<MaChuyen>();
        if ((payload as JsonObject)?["items"] is not JsonArray arr) return list;
        static string S(JsonNode? n) => n is null ? "" : n is JsonValue v && v.TryGetValue<string>(out var s) ? s : n.ToJsonString();
        foreach (var o in arr.OfType<JsonObject>())
        {
            var m = new MaChuyen { Ma = S(o["ma"]).Trim(), DacTinh = S(o["dt"]).Trim(), Khoa3 = S(o["k3"]).Trim(), Ten = S(o["ten"]), Target = S(o["target"]), By = S(o["by"]), At = S(o["at"]) };
            if (m.Ma.Length > 0 && m.Target.Length > 0) list.Add(m);
        }
        return list;
    }

    public static JsonObject ToJson(IEnumerable<MaChuyen> items) => new()
    {
        ["items"] = new JsonArray(items.Select(m => (JsonNode)new JsonObject
        {
            ["ma"] = m.Ma, ["dt"] = m.DacTinh, ["k3"] = m.Khoa3, ["ten"] = m.Ten, ["target"] = m.Target, ["by"] = m.By, ["at"] = m.At,
        }).ToArray()),
    };

    public static List<MaChuyen> FromSheet(JsonArray? rows)
    {
        if (rows is null || rows.Count == 0 || rows[0] is not JsonObject ro) return new();
        try { return Parse(JsonNode.Parse((ro["data"]?.ToString() ?? "").Replace("__JSON__", ""))); } catch { return new(); }
    }

    /// <summary>Thêm / thay (cùng khóa thì mục mới thay mục cũ, giữ thứ tự cũ).</summary>
    public static List<MaChuyen> Upsert(IEnumerable<MaChuyen> list, IEnumerable<MaChuyen> add)
    {
        var res = list.Select(x => x.Clone()).ToList();
        foreach (var a in add)
        {
            var k = res.FindIndex(x => x.Key == a.Key);
            if (k >= 0) res[k] = a.Clone(); else res.Add(a.Clone());
        }
        return res;
    }

    /// <summary>Dòng nào khớp mục chuyển nào: chỉ số dòng → nhóm đích. keyOf trả khóa của dòng (null = bỏ qua).</summary>
    public static Dictionary<int, string> Match(int rowCount, Func<int, string?> keyOf, IEnumerable<MaChuyen> items, IEnumerable<string>? groups = null)
    {
        var ok = groups?.ToHashSet();
        var map = new Dictionary<string, string>();
        foreach (var m in items) if (ok is null || ok.Contains(m.Target)) map[m.Key] = m.Target;
        var res = new Dictionary<int, string>();
        if (map.Count == 0) return res;
        for (var i = 0; i < rowCount; i++) if (keyOf(i) is { } k && map.TryGetValue(k, out var g)) res[i] = g;
        return res;
    }

    /// <summary>An An (Load Data dạng bảng chữ): khóa theo cột Mã hàng / Đặc tính / Hợp đồng.</summary>
    public static Dictionary<int, string> MatchTable(IReadOnlyList<string> headers, IReadOnlyList<string[]> rows, IEnumerable<MaChuyen> items, IEnumerable<string>? groups = null)
    {
        int Col(string l) { for (var i = 0; i < headers.Count; i++) if (JsText.HeadersMatch(headers[i], l)) return i; return -1; }
        int cm = Col("Mã hàng"), cd = Col("Đặc tính"), ch = Col("Hợp đồng");
        if (cm < 0) return new();
        string C(string[] r, int c) => c >= 0 && c < r.Length ? r[c] ?? "" : "";
        return Match(rows.Count, i => Key(C(rows[i], cm), C(rows[i], cd), C(rows[i], ch)), items, groups);
    }

    /// <summary>Gộp: chuyển tay cũ theo số dòng (chỉ của file đang nạp) + mã chuyển nhớ bền (mã chuyển thắng).</summary>
    public static Dictionary<int, string> Merge(IReadOnlyDictionary<int, string>? manual, Dictionary<int, string> byCode)
    {
        var d = manual is null ? new Dictionary<int, string>() : new Dictionary<int, string>(manual);
        foreach (var (i, g) in byCode) d[i] = g;
        return d;
    }

    public static string Now() => DateTime.Now.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture);
}
