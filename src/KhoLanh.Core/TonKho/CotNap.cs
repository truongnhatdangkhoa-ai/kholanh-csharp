using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.TonKho;

/// <summary>File không đọc được vì thiếu cột bắt buộc; mang theo tiêu đề đã đọc để màn hình mời người dùng chọn cột (<see cref="CotNap"/>).</summary>
public sealed class CotThieuException : BusinessException
{
    public List<string> Headers { get; }
    public CotThieuException(string message, List<string> headers) : base(message) { Headers = headers; }
}

/// <summary>
/// 1.364 — nhận cột file nạp theo TÊN, dùng chung cho Tồn kho An An / Tồn kho gửi / Tồn theo vị trí (và Kế toán, Cuối kỳ):
/// khi file đổi tên cột bắt buộc, người dùng chọn 1 lần cột nào trong file là cột nào → lưu "tên gọi khác" (sheet <see cref="Sheet"/>
/// của database module, máy LAN / Drive dùng chung cùng thấy). Mọi lần đọc sau, tiêu đề mang tên gọi khác được ĐỔI về tên chuẩn
/// trên bảng chữ vừa đọc (<see cref="Ap(List{string[]},IReadOnlyDictionary{string,List{string}},IReadOnlyList{MauFile.Cot})"/>)
/// → các bộ đọc riêng của từng module không phải sửa, file đúng mẫu không bị đổi gì.
/// </summary>
public static class CotNap
{
    public const string Sheet = "NapAlias";
    /// <summary>Số dòng đầu của mỗi sheet được xét là vùng tiêu đề (các bộ đọc cũng chỉ tìm tiêu đề trong 30 dòng đầu).</summary>
    public const int HeaderRows = 40;
    /// <summary>Độ giống tối thiểu để gợi ý sẵn một cột trong file cho cột bị thiếu.</summary>
    public const double MinGiong = 0.6;

    /// <summary>Gợi ý: cột bắt buộc <see cref="Label"/> đang thiếu, cột “<see cref="Header"/>” trong file giống nhất (null = không có gì giống).</summary>
    public sealed record Thieu(string Label, string? Header, double Giong);

    private static string K(string? s) => MauFile.Key(s);
    /// <summary>Tiêu đề 2 dòng trong 1 ô ("Mã hàng⏎Item") → dòng đầu.</summary>
    private static string First(string? s) { s ??= ""; var i = s.IndexOfAny(new[] { '\r', '\n' }); return (i >= 0 ? s[..i] : s).Trim(); }

    private static IEnumerable<string> Names(MauFile.Cot c, IReadOnlyDictionary<string, List<string>> al) =>
        new[] { c.Label }.Concat(c.Alias).Concat(al.TryGetValue(K(c.Label), out var l) ? l : new());

    // ------------------------------------------------------------------ lưu / đọc

    /// <summary>Tên gọi khác đã lưu: khóa = <see cref="MauFile.Key"/> của tên chuẩn, giá trị = các tên trong file (chữ gốc). Lỗi đọc → rỗng.</summary>
    public static Dictionary<string, List<string>> Doc(ISheetSource? src, string db)
    {
        var o = new Dictionary<string, List<string>>();
        if (src is null) return o;
        try
        {
            if (JsonNode.Parse(src.Read(db, Sheet)) is not JsonArray a || a.Count == 0 || a[0] is not JsonObject r) return o;
            var cell = r["data"] is JsonValue v && v.TryGetValue<string>(out var s) ? s : null;
            if (cell is null || !cell.StartsWith(AnAnStore.JsonTag)) return o;
            if (JsonNode.Parse(cell[AnAnStore.JsonTag.Length..]) is not JsonObject j || j["alias"] is not JsonObject al) return o;
            foreach (var (k, v2) in al)
                o[k] = (v2 as JsonArray ?? new()).Select(x => AnAnStore.S(x)).Where(x => x.Length > 0).Distinct().ToList();
        }
        catch { /* chưa có / mất mạng */ }
        return o;
    }

    private static void Ghi(ISheetSource src, string db, Dictionary<string, List<string>> al)
    {
        var j = new JsonObject { ["v"] = 1 };
        var a = new JsonObject();
        foreach (var (k, l) in al.Where(x => x.Value.Count > 0)) a[k] = new JsonArray(l.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        j["alias"] = a;
        src.Write(db, new Dictionary<string, JsonArray?> { [Sheet] = AnAnStore.JsonCell(j) });
    }

    /// <summary>Ghi nhớ: cột “<paramref name="tenTrongFile"/>” của file là cột “<paramref name="label"/>” của module.</summary>
    public static void Them(ISheetSource src, string db, string label, string tenTrongFile)
    {
        var t = JsText.JsTrim(tenTrongFile ?? ""); if (K(t).Length == 0) return;
        var al = Doc(src, db); var key = K(label);
        if (!al.TryGetValue(key, out var l)) al[key] = l = new();
        if (!l.Any(x => K(x) == K(t))) l.Add(t);
        Ghi(src, db, al);
    }

    /// <summary>Bỏ mọi tên gọi khác đã nhớ của cột <paramref name="label"/>.</summary>
    public static void Bo(ISheetSource src, string db, string label)
    {
        var al = Doc(src, db); if (al.Remove(K(label))) Ghi(src, db, al);
    }

    // ------------------------------------------------------------------ áp tên gọi khác lên bảng vừa đọc

    /// <summary>
    /// Đổi tiêu đề mang tên gọi khác về tên chuẩn (30–40 dòng đầu của bảng). Không đổi khi cùng dòng đã có cột mang đúng tên chuẩn / tên chấp nhận sẵn
    /// (tránh 2 cột cùng tên). Trả số ô đã đổi.
    /// </summary>
    public static int Ap(List<string[]> grid, IReadOnlyDictionary<string, List<string>> al, IReadOnlyList<MauFile.Cot> defs)
    {
        if (al.Count == 0) return 0;
        var n = 0;
        for (var r = 0; r < Math.Min(HeaderRows, grid.Count); r++)
        {
            var row = grid[r];
            n += ApRow(row.Length, i => First(row[i]), (i, s) => row[i] = s, al, defs);
        }
        return n;
    }

    /// <summary>Như trên cho bảng giá trị gốc của Tồn kho gửi (chỉ ô chữ được đổi).</summary>
    public static int Ap(List<object?[]> grid, IReadOnlyDictionary<string, List<string>> al, IReadOnlyList<MauFile.Cot> defs)
    {
        if (al.Count == 0) return 0;
        var n = 0;
        for (var r = 0; r < Math.Min(HeaderRows, grid.Count); r++)
        {
            var row = grid[r];
            n += ApRow(row.Length, i => First(row[i] as string ?? ""), (i, s) => row[i] = s, al, defs);
        }
        return n;
    }

    /// <summary>Đổi tên cho mọi sheet của sổ làm việc đã đọc.</summary>
    public static int Ap(SheetText.Book book, IReadOnlyDictionary<string, List<string>> al, IReadOnlyList<MauFile.Cot> defs) =>
        al.Count == 0 ? 0 : book.SheetNames.Sum(n => book.Sheets.TryGetValue(n, out var g) ? Ap(g, al, defs) : 0);

    private static int ApRow(int len, Func<int, string> get, Action<int, string> set, IReadOnlyDictionary<string, List<string>> al, IReadOnlyList<MauFile.Cot> defs)
    {
        var keys = Enumerable.Range(0, len).Select(i => K(get(i))).ToList();
        var has = keys.Where(k => k.Length > 0).ToHashSet();
        var n = 0;
        foreach (var d in defs)
        {
            if (!al.TryGetValue(K(d.Label), out var names) || names.Count == 0) continue;
            if (new[] { d.Label }.Concat(d.Alias).Any(a => has.Contains(K(a)))) continue;   // cột đúng tên đã có → không đổi
            var want = names.Select(K).ToHashSet();
            var i = keys.FindIndex(k => k.Length > 0 && want.Contains(k));
            if (i < 0) continue;
            set(i, d.Label); keys[i] = K(d.Label); has.Add(keys[i]); n++;
        }
        return n;
    }

    // ------------------------------------------------------------------ cột bắt buộc còn thiếu + gợi ý

    /// <summary>
    /// Cột bắt buộc không thấy trong <paramref name="headers"/> (tiêu đề đã đọc, đã áp tên gọi khác) kèm cột giống nhất chưa dùng vào việc khác.
    /// Mỗi cột trong file chỉ gợi ý cho một cột thiếu (cặp giống nhất trước).
    /// </summary>
    public static List<Thieu> ThieuCot(IReadOnlyList<string> headers, IReadOnlyList<MauFile.Cot> defs, IReadOnlyDictionary<string, List<string>>? al = null)
    {
        al ??= new Dictionary<string, List<string>>();
        var have = headers.Select(K).Where(k => k.Length > 0).ToHashSet();
        var found = defs.Where(d => Names(d, al).Any(a => have.Contains(K(a)))).ToList();
        var used = found.SelectMany(d => Names(d, al).Select(K)).ToHashSet();
        var free = headers.Where(h => K(h).Length > 0 && !used.Contains(K(h))).Distinct().ToList();
        var miss = defs.Except(found).ToList();
        var pairs = miss.SelectMany(d => free.Select(h => (d, h, s: MauFile.Giong(d.Label, h)))).Where(x => x.s >= MinGiong).OrderByDescending(x => x.s).ToList();
        var pick = new Dictionary<string, (string H, double S)>(); var taken = new HashSet<string>();
        foreach (var (d, h, s) in pairs)
            if (!pick.ContainsKey(d.Label) && taken.Add(h)) pick[d.Label] = (h, s);
        return miss.Select(d => pick.TryGetValue(d.Label, out var p) ? new Thieu(d.Label, p.H, p.S) : new Thieu(d.Label, null, 0)).ToList();
    }

    /// <summary>Các cột trong file chưa được cột bắt buộc nào dùng — để người dùng chọn tay cho cột bị thiếu.</summary>
    public static List<string> CotConLai(IReadOnlyList<string> headers, IReadOnlyList<MauFile.Cot> defs, IReadOnlyDictionary<string, List<string>>? al = null)
    {
        al ??= new Dictionary<string, List<string>>();
        var used = defs.SelectMany(d => Names(d, al).Select(K)).ToHashSet();
        return headers.Where(h => K(h).Length > 0 && !used.Contains(K(h))).Distinct().ToList();
    }
}
