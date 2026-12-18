using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;

namespace KhoLanh.Core.ViTri;

/// <summary>
/// 1.449 — Ngày nhập theo số RO (người dùng chốt 18/12/2026): Lô (Batch) ở Tồn vị trí bắt đầu bằng số lệnh nhập (5RO-…).
/// Người dùng nạp file «Loại chứng từ · Ngày chứng từ · Số lệnh» của phần mềm kho gốc (từ 2023, 1 file lớn) → app lưu bảng
/// RO → Ngày nhập + Loại nhập (sheet <see cref="Sheet"/> của database Tồn vị trí, mỗi RO 1 dòng) và GHÉP LÚC HIỂN THỊ theo Lô,
/// nên nạp lại file tồn vị trí không mất ngày. Nạp nhiều lần: cộng dồn; RO đã có mà ngày / loại khác → lấy file mới.
/// Dùng chung cho mọi module lấy dữ liệu từ Tồn vị trí (Tồn theo vị trí, Sơ đồ kho, Kiểm kê, Kiểm tra vị trí, Tìm nhanh).
/// </summary>
public static class NgayNhapRo
{
    public const string Sheet = "NgayNhapRO";
    private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;

    /// <summary>Ngày nhập yyyy-MM-dd ("" nếu file không có ngày) + loại chứng từ.</summary>
    public sealed record Info(string Ngay, string Loai);

    /// <summary>Bảng tra RO → ngày nhập. Rỗng = chưa nạp file.</summary>
    public sealed class Map
    {
        public static readonly Map Empty = new(new Dictionary<string, Info>(StringComparer.Ordinal));
        public IReadOnlyDictionary<string, Info> Items { get; }
        public Map(Dictionary<string, Info> items) { Items = items; }
        public int Count => Items.Count;
        /// <summary>Ngày nhập + loại của dòng theo Lô (Batch): số lệnh ở đầu Lô. Không có → null.</summary>
        public Info? Of(string? lo)
        {
            if (Items.Count == 0 || string.IsNullOrWhiteSpace(lo)) return null;
            var so = NhapSauKk.SoOf(lo);
            return so.Length > 0 && Items.TryGetValue(so, out var i) ? i : null;
        }
        /// <summary>Ngày nhập dd/MM/yyyy theo Lô ("" nếu không có).</summary>
        public string NgayOf(string? lo) => Of(lo) is { Ngay.Length: > 0 } i ? Dmy(i.Ngay) : "";
        public string LoaiOf(string? lo) => Of(lo)?.Loai ?? "";
    }

    public static string Dmy(string iso) => DateTime.TryParseExact(iso, "yyyy-MM-dd", Inv, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yyyy", Inv) : iso;

    // ------------------------------------------------------------------ đọc / lưu (bộ nhớ đệm theo nội dung sheet)

    private static readonly object Gate = new();
    private static string? _lastJson, _lastOld;
    private static Map _last = Map.Empty;

    /// <summary>Đọc bảng RO → ngày. Nội dung sheet không đổi thì dùng lại bảng đã dựng (mọi module gọi được, rẻ).
    /// Có thêm RO từ kho cũ «Thêm hàng nhập sau kiểm kê» (<see cref="NhapSauKk.Sheet"/>) nếu bảng mới chưa có RO đó.</summary>
    public static Map Load(ISheetSource src)
    {
        string json, old;
        try { json = src.Read(ViTriService.Db, Sheet) ?? ""; } catch { json = ""; }
        try { old = src.Read(KiemKeService.Db, NhapSauKk.Sheet) ?? ""; } catch { old = ""; }
        lock (Gate)
        {
            if (_lastJson is not null && json == _lastJson && old == _lastOld) return _last;
        }
        var d = new Dictionary<string, Info>(StringComparer.Ordinal);
        foreach (var o in Arr(old).OfType<JsonObject>())
        {
            var so = NhapSauKk.SoOf(S(o["so"])); if (so.Length > 0) d[so] = new Info(S(o["ngay"]), S(o["loai"]));
        }
        foreach (var o in Arr(json).OfType<JsonObject>())
        {
            var so = NhapSauKk.SoOf(S(o["Số lệnh"])); if (so.Length > 0) d[so] = new Info(S(o["Ngày nhập"]), S(o["Loại nhập"]));
        }
        var m = new Map(d);
        lock (Gate) { _lastJson = json; _lastOld = old; _last = m; }
        return m;
    }

    /// <summary>Chỉ bảng đã nạp (không gộp kho cũ) — dùng khi ghi.</summary>
    public static Dictionary<string, Info> LoadOwn(ISheetSource src)
    {
        var d = new Dictionary<string, Info>(StringComparer.Ordinal);
        string json; try { json = src.Read(ViTriService.Db, Sheet) ?? ""; } catch { json = ""; }
        foreach (var o in Arr(json).OfType<JsonObject>())
        {
            var so = NhapSauKk.SoOf(S(o["Số lệnh"])); if (so.Length > 0) d[so] = new Info(S(o["Ngày nhập"]), S(o["Loại nhập"]));
        }
        return d;
    }

    private static JsonArray Arr(string json)
    {
        if (string.IsNullOrWhiteSpace(json)) return new JsonArray();
        try { return JsonNode.Parse(json) as JsonArray ?? new JsonArray(); } catch { return new JsonArray(); }
    }
    private static string S(JsonNode? n) => ViTriService.S(n);

    // ------------------------------------------------------------------ đọc file + xem trước

    public sealed class DocKq
    {
        public string FileName = "", Sheet = "";
        public List<NhapSauKk.Phieu> Phieus = new();
        public int Dong, BoQua;
        public List<string> Notes = new();
        public string From => Phieus.Where(p => p.Ngay.Length > 0).Select(p => p.Ngay).DefaultIfEmpty("").Min() ?? "";
        public string To => Phieus.Where(p => p.Ngay.Length > 0).Select(p => p.Ngay).DefaultIfEmpty("").Max() ?? "";
    }

    /// <summary>Đọc bảng chữ: dòng tiêu đề có «Số lệnh» + «Ngày chứng từ» (+ «Loại chứng từ»); dòng nhóm / tổng không có số lệnh bỏ qua; 1 RO nhiều ngày → ngày sớm nhất.</summary>
    public static DocKq Doc(IReadOnlyList<string[]> rows)
    {
        var k = NhapSauKk.Doc(rows, DateTime.Today.Year);
        return new DocKq { Phieus = k.Phieus, Dong = k.Dong, BoQua = k.BoQua, Notes = k.Notes };
    }

    /// <summary>Đọc file (xlsx / xls / csv): sheet đầu tiên có dòng tiêu đề hợp lệ. Không có → BusinessException.</summary>
    public static DocKq DocFile(string path)
    {
        var book = SheetText.Read(path); DocKq? first = null;
        foreach (var name in book.SheetNames)
        {
            var k = Doc(book.Sheets[name]); k.Sheet = name; k.FileName = Path.GetFileName(path);
            if (k.Phieus.Count > 0) return k;
            first ??= k;
        }
        var why = first?.Notes.FirstOrDefault() ?? "File không có sheet nào.";
        throw new BusinessException("Không đọc được số lệnh + ngày nhập trong file. " + why + "\nFile cần các cột: Loại chứng từ, Ngày chứng từ, Số lệnh (5RO-…).");
    }

    /// <summary>Kết quả so file với bảng đang lưu (bảng xem trước).</summary>
    public sealed class Plan
    {
        public int Moi, Giong;
        /// <summary>RO đã có mà ngày / loại khác: (RO, cũ, mới) — lấy theo file mới.</summary>
        public List<(string So, Info Cu, Info Moi)> Doi = new();
        public int SauNap;
        public Dictionary<string, Info> Merged = new(StringComparer.Ordinal);
        public bool CoThayDoi => Moi > 0 || Doi.Count > 0;
    }

    public static Plan MakePlan(IReadOnlyDictionary<string, Info> cur, IEnumerable<NhapSauKk.Phieu> phieus)
    {
        var p = new Plan { Merged = new Dictionary<string, Info>(cur, StringComparer.Ordinal) };
        foreach (var x in phieus)
        {
            var neu = new Info(x.Ngay, x.Loai);
            if (!cur.TryGetValue(x.So, out var old)) { p.Moi++; p.Merged[x.So] = neu; continue; }
            // file mới thiếu ngày / loại thì giữ phần cũ
            var hop = new Info(neu.Ngay.Length > 0 ? neu.Ngay : old.Ngay, neu.Loai.Length > 0 ? neu.Loai : old.Loai);
            if (hop == old) { p.Giong++; continue; }
            p.Doi.Add((x.So, old, hop)); p.Merged[x.So] = hop;
        }
        p.SauNap = p.Merged.Count;
        return p;
    }

    /// <summary>Đếm dòng tồn (theo Lô) có / chưa có ngày nhập với bảng đã gộp.</summary>
    public static (int Co, int ChuaCo, int KhongRo) Cover(IEnumerable<string> los, IReadOnlyDictionary<string, Info> map)
    {
        int co = 0, chua = 0, kro = 0;
        foreach (var lo in los)
        {
            var so = NhapSauKk.SoOf(lo);
            if (so.Length == 0) kro++;
            else if (map.ContainsKey(so)) co++;
            else chua++;
        }
        return (co, chua, kro);
    }

    /// <summary>Ghi cả bảng (sắp theo RO) — 1 lần ghi.</summary>
    public static void Save(ISheetSource src, IReadOnlyDictionary<string, Info> map)
    {
        var arr = new JsonArray(map.OrderBy(kv => kv.Key, StringComparer.Ordinal)
            .Select(kv => (JsonNode)new JsonObject { ["Số lệnh"] = kv.Key, ["Ngày nhập"] = kv.Value.Ngay, ["Loại nhập"] = kv.Value.Loai }).ToArray());
        src.Write(ViTriService.Db, new Dictionary<string, JsonArray?> { [Sheet] = arr });
    }

    public static void Clear(ISheetSource src) => src.Write(ViTriService.Db, new Dictionary<string, JsonArray?> { [Sheet] = new JsonArray() });
}
