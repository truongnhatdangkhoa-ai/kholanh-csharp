using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.SoDo;
using KhoLanh.Core.ViTri;

namespace KhoLanh.Core.KiemTraViTri;

/// <summary>
/// 1.459 (người dùng: «app lấy tồn từ tồn vị trí đã trừ tồn nên ra sai, cần lấy theo file gốc nạp vào»): dựng lại TỒN THEO FILE GỐC cho Kiểm tra vị trí.
/// Sheet <c>ViTri</c> là tồn ĐÃ TRỪ các phiếu xuất của app (phiếu PC + phiếu điện thoại, sheet <c>ViTriPhieuDienThoai</c>), trong khi phần mềm kho chính
/// vẫn ghi đủ số của file nạp → cộng lại đúng số đã trừ của từng dòng (khóa Mã|Lô|Vị trí#n như <see cref="ViTriService.RowKeys"/>) là ra file gốc:
/// chỉ phiếu đang trừ (<c>deducted</c>), thuộc đợt nạp hiện tại (<see cref="ViTriService.Active"/>), bỏ dòng phiếu mà file đã tự giảm (<c>fileDa</c> = không bị trừ lại khi nạp).
/// <para>Phần đã khóa kiểm kê (số chụp lúc khóa) cũng đã trừ phiếu lúc đó → cộng lại phiếu đã trừ TRƯỚC lúc khóa của đợt nạp lúc khóa (<see cref="ForLock"/>).</para>
/// </summary>
public static class TonGoc
{
    /// <summary>Một dòng phiếu đã trừ khỏi tồn: khóa dòng, số lượng, lúc trừ (giờ máy), đợt nạp (ms, như <c>loadAt</c>), mã phiếu.</summary>
    public sealed record Tra(string Key, double Qty, DateTime? Luc, double Batch, string Phieu);

    /// <summary>Đọc kho phiếu (ô JSON <c>{ slips: [...] }</c>) → các dòng đang trừ tồn. <paramref name="importedAt"/> = <c>importedAt</c> của ViTriMeta.</summary>
    public static List<Tra> FromSlips(JsonNode? store, double importedAt)
    {
        var o = new List<Tra>();
        if (store?["slips"] is not JsonArray slips) return o;
        foreach (var s in slips.OfType<JsonObject>())
        {
            if (!Bool(s["deducted"])) continue;
            var batch = BatchOf(s, importedAt);
            // lúc trừ: phiếu gộp lấy lúc trừ sớm nhất của các phiếu gốc (lúc gộp muộn hơn lúc trừ thật)
            var luc = ViTriService.Local(Str(s["deductedAt"]));
            if (s["mergedFrom"] is JsonArray mf)
                foreach (var m in mf.OfType<JsonObject>())
                    if (ViTriService.Local(Str(m["deductedAt"])) is { } t && (luc is null || t < luc)) luc = t;
            var id = Str(s["id"]);
            if (s["lines"] is not JsonArray lines) continue;
            foreach (var l in lines.OfType<JsonObject>())
            {
                if (Bool(l["fileDa"])) continue;   // file mới đã giảm đúng số phiếu → lúc nạp không trừ lại
                var key = Str(l["key"]).Trim(); var q = Num(l["qty"]);
                if (key.Length == 0 || !(q > 0)) continue;
                o.Add(new Tra(key, q, luc, batch, id));
            }
        }
        return o;
    }

    /// <summary>Đợt nạp của phiếu — giống <see cref="ViTriService.Batch"/>: có <c>loadAt</c> thì dùng; phiếu điện thoại / không rõ ngày = đợt hiện tại;
    /// phiếu tạo trước lần nạp hiện tại = đợt cũ (1).</summary>
    public static double BatchOf(JsonObject s, double importedAt)
    {
        if (s["loadAt"] is JsonValue v && v.TryGetValue<double>(out var la)) return la;
        if (importedAt == 0) return 0;
        if (s["phoneId"] is not null || ViTriService.Local(Str(s["createdAt"])) is not { } t) return importedAt;
        return ViTriService.Ms(t.ToUniversalTime()) >= importedAt ? importedAt : 1;
    }

    /// <summary>Phiếu đang trừ của đợt nạp hiện tại.</summary>
    public static List<Tra> Active(IEnumerable<Tra> all, double importedAt) => all.Where(t => t.Batch == importedAt).ToList();

    /// <summary>Phiếu đã trừ vào số chụp của 1 lần khóa kiểm kê (<paramref name="lockTs"/> dạng <c>yyyy-MM-ddTHH:mm</c>, giờ máy):
    /// đợt nạp lúc khóa (đợt hiện tại nếu khóa sau lần nạp, không thì đợt cũ gần nhất trước lúc khóa) và trừ trước lúc khóa.</summary>
    public static List<Tra> ForLock(IReadOnlyList<Tra> all, double importedAt, string lockTs)
    {
        if (!DateTime.TryParse(lockTs, CultureInfo.InvariantCulture, DateTimeStyles.AssumeLocal, out var lk)) return Active(all, importedAt);
        var lkMs = ViTriService.Ms(lk.ToUniversalTime());
        double batch;
        if (importedAt == 0 || lkMs >= importedAt) batch = importedAt;
        else
        {
            var old = all.Select(t => t.Batch).Where(b => b < importedAt && b <= lkMs).DefaultIfEmpty(double.NaN).Max();
            if (double.IsNaN(old)) return new();
            batch = old;
        }
        var until = lk.AddMinutes(1);   // giờ khóa chỉ ghi tới phút
        return all.Where(t => t.Batch == batch && (t.Luc is null || t.Luc < until)).ToList();
    }

    /// <summary>Cộng lại số đã trừ vào bản sao các dòng tồn. Khóa dòng tính trên CHÍNH danh sách đưa vào (dòng trùng Mã|Lô|Vị trí luôn cùng vị trí
    /// nên số thứ tự #n trong phần đã khóa giống trong cả file). Trả dòng mới + số lượng đã cộng + số khóa dòng phiếu không còn dòng tồn + số phiếu thật sự được cộng.</summary>
    public static (List<SoDoCore.StockRow> Rows, double Added, int Missing, int NPhieu) Restore(IReadOnlyList<SoDoCore.StockRow> rows, IEnumerable<Tra> tra)
    {
        var tl = tra as IReadOnlyList<Tra> ?? tra.ToList();
        var add = new Dictionary<string, double>(StringComparer.Ordinal);
        foreach (var t in tl) add[t.Key] = add.GetValueOrDefault(t.Key) + t.Qty;
        var o = rows.Select(r => r.Clone()).ToList();
        if (add.Count == 0) return (o, 0, 0, 0);
        var seen = new Dictionary<string, int>(StringComparer.Ordinal); var used = new HashSet<string>(StringComparer.Ordinal); double sum = 0;
        foreach (var r in o)
        {
            var ma = r.Ma.Trim(); if (ma.Length == 0) continue;
            var b = ma + "|" + r.Lo.Trim() + "|" + r.Vt.Trim(); var n = seen.GetValueOrDefault(b); seen[b] = n + 1;
            var k = b + "#" + n;
            if (add.TryGetValue(k, out var q)) { r.Sl = ViTriService.Round(r.Sl + q); sum += q; used.Add(k); }
        }
        return (o, ViTriService.Round(sum), add.Keys.Count(k => !used.Contains(k)), tl.Where(t => used.Contains(t.Key)).Select(t => t.Phieu).Distinct(StringComparer.Ordinal).Count());
    }

    private static string Str(JsonNode? n) => ViTriService.S(n);
    private static bool Bool(JsonNode? n) => n is JsonValue v && (v.TryGetValue<bool>(out var b) ? b : string.Equals(v.ToString(), "true", StringComparison.OrdinalIgnoreCase));
    private static double Num(JsonNode? n) => n is JsonValue v && v.TryGetValue<double>(out var d) ? (double.IsFinite(d) ? d : 0) : (DoiChieu.DcxEngine.ParseNum(Str(n)) ?? 0);
}
