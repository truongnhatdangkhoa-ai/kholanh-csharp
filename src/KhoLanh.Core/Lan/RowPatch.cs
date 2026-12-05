using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;

namespace KhoLanh.Core.Lan;

/// <summary>
/// 1.331 — giao thức LAN «gói dòng» (proto 2): thay vì gửi CẢ BẢNG, gửi phần khác biệt theo DÒNG so với bản người nhận đang có.
/// Dòng nhận diện bằng chữ của dòng (giống <see cref="SheetMerge"/>); khác biệt tính bằng Myers O(ND) trên danh sách dòng.
/// An toàn: gói luôn kèm BĂM (SHA-256 của danh sách dòng) của bản gốc và bản kết quả — người nhận ghép xong mà băm không khớp
/// (bản gốc lệch, máy chủ đã khôi phục…) thì bỏ gói và xin cả bảng như trước. Không bao giờ ghi dữ liệu chưa kiểm băm.
/// Gói = mảng thao tác: số dương n = giữ n dòng, số âm -n = bỏ n dòng, mảng = thêm các dòng đó (mỗi dòng là CHỮ nguyên của dòng — không phân tích lại nên không đổi một ký tự).
/// </summary>
public static class RowPatch
{
    /// <summary>Bảng nhỏ hơn mức này (ký tự) gửi cả bảng cho nhanh gọn — gói không đáng.</summary>
    public const int MinChars = 16_000;
    /// <summary>Số bước sửa tối đa khi tính khác biệt — quá thì thôi (gửi cả bảng).</summary>
    public const int MaxEdits = 1500;

    public static List<string>? RowsOf(string? json) { if (json is null) return null; try { return RowStore.Split(json); } catch { return null; } }

    /// <summary>Băm chuẩn của một bảng (không phụ thuộc cách định dạng ngoài của mảng, chỉ chữ từng dòng).</summary>
    public static string Hash(IReadOnlyList<string> rows)
    {
        using var h = SHA256.Create();
        var nl = new byte[] { 10 };
        foreach (var r in rows) { var b = Encoding.UTF8.GetBytes(r); h.TransformBlock(b, 0, b.Length, null, 0); h.TransformBlock(nl, 0, 1, null, 0); }
        h.TransformFinalBlock(Array.Empty<byte>(), 0, 0);
        return Convert.ToHexString(h.Hash!)[..32];
    }
    public static string? Hash(string? json) => RowsOf(json) is { } r ? Hash(r) : null;

    public static string Join(IReadOnlyList<string> rows) => "[" + string.Join(",", rows) + "]";

    /// <summary>Gói từ <paramref name="oldRows"/> sang <paramref name="newRows"/>; null = không đáng làm gói (bảng nhỏ, đổi quá nhiều, gói lớn gần bằng cả bảng).</summary>
    public static JsonArray? Make(IReadOnlyList<string> oldRows, IReadOnlyList<string> newRows)
    {
        long total = 0; foreach (var r in newRows) total += r.Length;
        if (total < MinChars) return null;
        // ghép dòng → số nguyên để so nhanh
        var ids = new Dictionary<string, int>(StringComparer.Ordinal);
        int Id(string s) { if (!ids.TryGetValue(s, out var i)) ids[s] = i = ids.Count; return i; }
        var a = oldRows.Select(Id).ToArray(); var b = newRows.Select(Id).ToArray();
        int pre = 0; while (pre < a.Length && pre < b.Length && a[pre] == b[pre]) pre++;
        int suf = 0; while (suf < a.Length - pre && suf < b.Length - pre && a[a.Length - 1 - suf] == b[b.Length - 1 - suf]) suf++;
        var am = a.AsSpan(pre, a.Length - pre - suf).ToArray(); var bm = b.AsSpan(pre, b.Length - pre - suf).ToArray();
        var script = Myers(am, bm, MaxEdits);
        if (script is null) return null;
        var ops = new List<JsonNode>(); var adds = new JsonArray(); var keep = pre; var del = 0;
        void FlushAdd() { if (adds.Count > 0) { ops.Add(adds); adds = new JsonArray(); } }
        void FlushDel() { if (del > 0) { ops.Add(-del); del = 0; } }
        void FlushKeep() { if (keep > 0) { ops.Add(keep); keep = 0; } }
        foreach (var (kind, y) in script)
        {
            if (kind == 0) { FlushDel(); FlushAdd(); keep++; }
            else if (kind < 0) { FlushKeep(); FlushAdd(); del++; }
            else { FlushKeep(); FlushDel(); adds.Add(newRows[pre + y]); }
        }
        FlushDel(); FlushAdd(); FlushKeep();
        if (suf > 0) ops.Add(suf);
        var patch = new JsonArray(ops.ToArray());
        // gói phải nhỏ hơn hẳn cả bảng mới đáng gửi
        if (patch.ToJsonString().Length > total / 2) return null;
        return patch;
    }

    /// <summary>Ghép gói vào bản gốc; null = gói không khớp bản gốc (thiếu / thừa dòng).</summary>
    public static List<string>? Apply(IReadOnlyList<string> baseRows, JsonArray? ops)
    {
        if (ops is null) return null;
        var res = new List<string>(baseRows.Count); var p = 0;
        try
        {
            foreach (var op in ops)
            {
                if (op is JsonArray add) { foreach (var r in add) res.Add(r!.GetValue<string>()); }
                else
                {
                    var n = op!.GetValue<int>();
                    if (n > 0) { if (p + n > baseRows.Count) return null; for (var i = 0; i < n; i++) res.Add(baseRows[p + i]); p += n; }
                    else { if (p - n > baseRows.Count) return null; p -= n; }
                }
            }
        }
        catch { return null; }
        return p == baseRows.Count ? res : null;
    }

    /// <summary>Ghép + kiểm băm kết quả. Null khi gói / băm không khớp.</summary>
    public static string? ApplyChecked(string? baseJson, string baseHash, JsonArray? ops, string resultHash)
    {
        var rows = RowsOf(baseJson); if (rows is null || Hash(rows) != baseHash) return null;
        var res = Apply(rows, ops); if (res is null || Hash(res) != resultHash) return null;
        return Join(res);
    }

    /// <summary>Gói gửi đi: băm bản gốc, băm kết quả, thao tác. Null nếu không đáng gửi gói.</summary>
    public static (string Bh, string Dh, JsonArray Ops)? Diff(string? oldJson, string newJson)
    {
        var o = RowsOf(oldJson); var n = RowsOf(newJson); if (o is null || n is null) return null;
        var ops = Make(o, n); if (ops is null) return null;
        return (Hash(o), Hash(n), ops);
    }

    /// <summary>Như <see cref="Diff"/> nhưng dạng đối tượng JSON {bh, dh, ops}.</summary>
    public static JsonObject? Describe(string? oldJson, string newJson) =>
        Diff(oldJson, newJson) is { } d ? new JsonObject { ["bh"] = d.Bh, ["dh"] = d.Dh, ["ops"] = d.Ops } : null;

    // ---- Myers: danh sách (kind, y) theo thứ tự: 0 = giữ, <0 = bỏ dòng a, >0 = thêm dòng b[y]
    private static List<(int kind, int y)>? Myers(int[] a, int[] b, int maxD)
    {
        int n = a.Length, m = b.Length;
        if (n == 0 && m == 0) return new();
        var max = Math.Min(n + m, maxD);
        var v = new int[2 * max + 3]; int off = max + 1;
        var trace = new List<int[]>();
        var found = false;
        for (var d = 0; d <= max && !found; d++)
        {
            var snap = new int[2 * d + 3];   // v[k] cho k ∈ [-d-1, d+1] trước vòng d
            for (var k = -d - 1; k <= d + 1; k++) snap[k + d + 1] = v[k + off];
            trace.Add(snap);
            for (var k = -d; k <= d; k += 2)
            {
                int x = (k == -d || (k != d && v[k - 1 + off] < v[k + 1 + off])) ? v[k + 1 + off] : v[k - 1 + off] + 1;
                var y = x - k;
                while (x < n && y < m && a[x] == b[y]) { x++; y++; }
                v[k + off] = x;
                if (x >= n && y >= m) { found = true; break; }
            }
        }
        if (!found) return null;
        var rev = new List<(int, int)>();
        int cx = n, cy = m;
        for (var d = trace.Count - 1; d >= 0; d--)
        {
            var s = trace[d]; int Vk(int k) => s[k + d + 1];
            var k = cx - cy;
            var prevK = (k == -d || (k != d && Vk(k - 1) < Vk(k + 1))) ? k + 1 : k - 1;
            var px = d == 0 ? 0 : Vk(prevK); var py = d == 0 ? 0 : px - prevK;
            while (cx > px && cy > py) { rev.Add((0, cy - 1)); cx--; cy--; }
            if (d > 0)
            {
                if (cx == px) rev.Add((1, cy - 1));        // đi xuống: thêm b[cy-1]
                else rev.Add((-1, 0));                      // đi phải: bỏ a[cx-1]
            }
            cx = px; cy = py;
        }
        rev.Reverse();
        return rev;
    }
}
