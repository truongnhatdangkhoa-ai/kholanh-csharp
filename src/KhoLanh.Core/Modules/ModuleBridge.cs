using System.Text;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Dapper;
using KhoLanh.Core.Data;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Modules;

/// <summary>
/// Kho dữ liệu các module (database + sheet).
/// Mỗi (dbKey, sheet) là một mảng dòng JSON — y như window.dbAPI của app cũ (main.js: db:read-sheet / db:write-sheet / db:write-sheets).
/// </summary>
public class ModuleStore
{
    private readonly Database _db;
    private readonly Session _session;
    private static readonly Regex SafeName = new(@"^[\p{L}\p{N} _.\-()]{1,80}$", RegexOptions.Compiled);

    public ModuleStore(Database db, Session session) { _db = db; _session = session; }

    public static void CheckName(string what, string? s)
    {
        if (string.IsNullOrEmpty(s) || !SafeName.IsMatch(s)) throw new BusinessException($"Tên {what} không hợp lệ: \"{s}\".");
    }

    /// <summary>Trả về JSON mảng dòng (chuỗi gốc đã lưu) — sheet chưa có thì "[]".</summary>
    public string ReadSheetJson(string dbKey, string sheet)
    {
        CheckName("database", dbKey); CheckName("sheet", sheet);
        ReadTrack.Note(dbKey);
        using var c = _db.Open();
        return RowStore.GetData(c, null, dbKey, sheet) ?? "[]";
    }

    public JsonArray ReadSheet(string dbKey, string sheet) =>
        JsonNode.Parse(ReadSheetJson(dbKey, sheet)) as JsonArray ?? new JsonArray();

    public List<string> ListSheets(string dbKey)
    {
        CheckName("database", dbKey);
        ReadTrack.Note(dbKey);
        using var c = _db.Open();
        return c.Query<string>("SELECT sheet FROM module_sheets WHERE db_key=@dbKey ORDER BY sheet", new { dbKey }).ToList();
    }

    // ---------------- số phiên bản (mạng LAN) ----------------
    // Mỗi lần ghi một bảng, bảng nhận số phiên bản = số thứ tự toàn cục tăng dần (lan_meta.seq). Bảng bị xóa để lại "bia mộ"
    // (sheet_tombstones) mang số phiên bản để máy khác biết mà xóa theo. Bản cũ được giữ trong sheet_history (3 bản gần nhất)
    // để gộp 3 chiều khi hai nơi cùng sửa.

    public record SheetRow(string DbKey, string Sheet, long Version, string? Data);

    /// <summary>Nội dung + số phiên bản hiện tại (bảng chưa có / đã xóa: "[]" và số của bia mộ hoặc 0).</summary>
    public (string Json, long Version) ReadVersioned(string dbKey, string sheet)
    {
        CheckName("database", dbKey); CheckName("sheet", sheet);
        using var c = _db.Open();
        var r = c.QuerySingleOrDefault<(string data, long version, long storage)?>("SELECT data, version, storage FROM module_sheets WHERE db_key=@dbKey AND sheet=@sheet", new { dbKey, sheet });
        if (r is { } x) return (x.storage == 1 ? RowStore.ReadJson(c, null, dbKey, sheet) : x.data, x.version);
        var t = c.ExecuteScalar<long?>("SELECT version FROM sheet_tombstones WHERE db_key=@dbKey AND sheet=@sheet", new { dbKey, sheet }) ?? 0;
        return ("[]", t);
    }

    public long CurrentSeq()
    {
        using var c = _db.Open();
        return Seq(c, null);
    }

    private static long Seq(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction? tx) =>
        Math.Max(long.TryParse(c.ExecuteScalar<string?>("SELECT v FROM lan_meta WHERE k='seq'", transaction: tx), out var m) ? m : 0,
            Math.Max(c.ExecuteScalar<long?>("SELECT MAX(version) FROM module_sheets", transaction: tx) ?? 0,
                     c.ExecuteScalar<long?>("SELECT MAX(version) FROM sheet_tombstones", transaction: tx) ?? 0));

    private static void SetSeq(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx, long v) =>
        c.Execute("INSERT INTO lan_meta(k, v) VALUES('seq', @v) ON CONFLICT(k) DO UPDATE SET v=excluded.v", new { v = v.ToString() }, tx);

    /// <summary>Ghi nhiều sheet trong 1 giao dịch. Giá trị null = xóa sheet (giống db:write-sheets cũ).
    /// <paramref name="expected"/>: số phiên bản lúc đọc — bảng đã bị nơi khác sửa thì từ chối cả lượt (không ghi đè).</summary>
    public Dictionary<string, long> WriteSheets(string dbKey, IDictionary<string, JsonArray?> sheets, IDictionary<string, long>? expected = null, string? by = null)
    {
        CheckName("database", dbKey);
        foreach (var name in sheets.Keys) CheckName("sheet", name);
        var map = sheets.ToDictionary(p => p.Key, p => p.Value is null ? null : Clean(p.Value));
        return WriteRaw(dbKey, map, expected, by);
    }

    /// <summary>Như WriteSheets nhưng dữ liệu đã là chuỗi JSON mảng dòng (dùng cho đồng bộ LAN).</summary>
    public Dictionary<string, long> WriteRaw(string dbKey, IDictionary<string, string?> sheets, IDictionary<string, long>? expected = null, string? by = null)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        if (expected is not null)
            foreach (var (name, exp) in expected)
            {
                if (!sheets.ContainsKey(name)) continue;
                var cur = c.ExecuteScalar<long?>("SELECT version FROM module_sheets WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx)
                          ?? c.ExecuteScalar<long?>("SELECT version FROM sheet_tombstones WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx) ?? 0;
                if (cur != exp)
                    throw new SheetConflictException(dbKey, name);
            }
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        var seq = Seq(c, tx);
        var result = new Dictionary<string, long>();
        foreach (var (name, data) in sheets)
        {
            var v = ++seq;
            Put(c, tx, dbKey, name, data, v, now, by ?? _session.Username);
            result[name] = v;
        }
        SetSeq(c, tx, seq);
        tx.Commit();
        try { Written?.Invoke(dbKey, result.Keys.ToList()); } catch { /* người nghe lỗi không ảnh hưởng ghi */ }
        return result;
    }

    /// <summary>1.72 (B6): vừa ghi xong 1 database module trên MÁY NÀY (db_key, các sheet) — để đẩy phiếu lên điện thoại ngay.</summary>
    public event Action<string, IReadOnlyList<string>>? Written;

    /// <summary>Máy bản sao: đặt đúng nội dung + số phiên bản nhận từ máy chủ.</summary>
    public void SetExact(string dbKey, string sheet, string? data, long version)
    {
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        Put(c, tx, dbKey, sheet, data, version, DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), "");
        SetSeq(c, tx, Math.Max(Seq(c, tx), version));
        tx.Commit();
    }

    /// <summary>1.468: như <see cref="SetExact"/> cho nhiều bảng trong MỘT giao dịch (1 lần ép ghi đĩa thay vì mỗi bảng 1 lần — ổ HDD máy yếu mỗi lần ~10–50 ms).</summary>
    public void SetExactMany(IReadOnlyCollection<SheetRow> rows)
    {
        if (rows.Count == 0) return;
        using var c = _db.Open();
        using var tx = c.BeginTransaction();
        var now = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss");
        foreach (var r in rows) Put(c, tx, r.DbKey, r.Sheet, r.Data, r.Version, now, "");
        SetSeq(c, tx, Math.Max(Seq(c, tx), rows.Max(r => r.Version)));
        tx.Commit();
    }

    private static void Put(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx, string dbKey, string name, string? data, long v, string now, string by)
    {
        var meta = c.QuerySingleOrDefault<(long version, long storage)?>("SELECT version, storage FROM module_sheets WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx);
        var existed = meta is not null;
        var oldVer = meta?.version ?? 0;
        var rowMode = meta?.storage == 1;
        var prevVer = existed ? oldVer : c.ExecuteScalar<long?>("SELECT version FROM sheet_tombstones WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx) ?? 0;

        if (data is null)
        {
            if (rowMode) RowStore.DeleteRows(c, tx, dbKey, name, v, true, prevVer);
            else if (existed) SaveLegacyHistory(c, tx, dbKey, name, now);
            c.Execute("DELETE FROM module_sheets WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx);
            c.Execute("INSERT INTO sheet_tombstones(db_key, sheet, version) VALUES(@dbKey, @name, @v) ON CONFLICT(db_key, sheet) DO UPDATE SET version=excluded.version",
                new { dbKey, name, v }, tx);
            return;
        }
        // bảng cũ còn kiểu JSON (lúc mở chuyển không được hoặc mới nạp từ máy khác): chuyển ngay lúc ghi
        if (existed && !rowMode && oldVer > 0)
        {
            var oldJson = c.ExecuteScalar<string>("SELECT data FROM module_sheets WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx) ?? "[]";
            if (RowStore.ConvertOne(c, tx, dbKey, name, oldJson, oldVer)) rowMode = true;
        }
        var n = 0;
        var stored = false;
        if (!existed || rowMode)
        {
            try { n = JsonNode.Parse(data) is JsonArray a0 ? a0.Count : 0; } catch { n = 0; }
            stored = RowStore.WriteRows(c, tx, dbKey, name, data, v, existed && rowMode, prevVer);
        }
        if (stored)
        {
            c.Execute(
                """
                INSERT INTO module_sheets(db_key, sheet, data, row_count, updated_at, updated_by, version, storage)
                VALUES(@dbKey, @name, '', @n, @now, @by, @v, 1)
                ON CONFLICT(db_key, sheet) DO UPDATE SET data='', storage=1, row_count=excluded.row_count,
                    updated_at=excluded.updated_at, updated_by=excluded.updated_by, version=excluded.version
                """,
                new { dbKey, name, n, now, by, v }, tx);
            c.Execute("DELETE FROM sheet_tombstones WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx);
            return;
        }
        // dữ liệu không phải mảng object: giữ kiểu JSON cũ (hiếm / chỉ test)
        if (rowMode) c.Execute("DELETE FROM sheet_row WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx);
        else if (existed) SaveLegacyHistory(c, tx, dbKey, name, now);
        var nn = JsonNode.Parse(data) is JsonArray a ? a.Count : 0;
        c.Execute(
            """
            INSERT INTO module_sheets(db_key, sheet, data, row_count, updated_at, updated_by, version, storage)
            VALUES(@dbKey, @name, @data, @nn, @now, @by, @v, 0)
            ON CONFLICT(db_key, sheet) DO UPDATE SET data=excluded.data, storage=0, row_count=excluded.row_count,
                updated_at=excluded.updated_at, updated_by=excluded.updated_by, version=excluded.version
            """,
            new { dbKey, name, data, nn, now, by, v }, tx);
        c.Execute("DELETE FROM sheet_tombstones WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx);
    }

    /// <summary>Đường cũ: bảng kiểu JSON giữ 3 bản sao đầy đủ.</summary>
    private static void SaveLegacyHistory(Microsoft.Data.Sqlite.SqliteConnection c, Microsoft.Data.Sqlite.SqliteTransaction tx, string dbKey, string name, string now)
    {
        var old = c.QuerySingleOrDefault<(string data, long version)?>("SELECT data, version FROM module_sheets WHERE db_key=@dbKey AND sheet=@name", new { dbKey, name }, tx);
        if (old is not { } o || o.version <= 0) return;
        c.Execute("INSERT INTO sheet_history(db_key, sheet, version, data, saved_at) VALUES(@dbKey, @name, @v, @d, @now)",
            new { dbKey, name, v = o.version, d = o.data, now }, tx);
        c.Execute("""
            DELETE FROM sheet_history WHERE db_key=@dbKey AND sheet=@name AND id NOT IN
              (SELECT id FROM sheet_history WHERE db_key=@dbKey AND sheet=@name ORDER BY version DESC LIMIT 3)
            """, new { dbKey, name }, tx);
    }

    /// <summary>Các bảng (kể cả bảng đã xóa) có số phiên bản lớn hơn <paramref name="since"/>.</summary>
    public List<SheetRow> ChangesSince(long since)
    {
        using var c = _db.Open();
        var list = c.Query<(string db_key, string sheet, long version, string data, long storage)>(
            "SELECT db_key, sheet, version, data, storage FROM module_sheets WHERE version > @since ORDER BY version", new { since }).ToList()
            .Select(r => new SheetRow(r.db_key, r.sheet, r.version, r.storage == 1 ? RowStore.ReadJson(c, null, r.db_key, r.sheet) : r.data)).ToList();
        list.AddRange(c.Query<(string db_key, string sheet, long version)>(
            "SELECT db_key, sheet, version FROM sheet_tombstones WHERE version > @since", new { since })
            .Select(r => new SheetRow(r.db_key, r.sheet, r.version, null)));
        return list.OrderBy(r => r.Version).ToList();
    }

    /// <summary>Bản hiện tại + các bản cũ còn giữ của một bảng (mới trước). Data null = bảng đã xóa.</summary>
    public List<SheetRow> History(string dbKey, string sheet)
    {
        using var c = _db.Open();
        var list = new List<SheetRow>();
        var cur = c.QuerySingleOrDefault<(string data, long version, long storage)?>("SELECT data, version, storage FROM module_sheets WHERE db_key=@dbKey AND sheet=@sheet", new { dbKey, sheet });
        if (cur is { } x) list.Add(new SheetRow(dbKey, sheet, x.version, x.storage == 1 ? RowStore.ReadJson(c, null, dbKey, sheet) : x.data));
        else if (c.ExecuteScalar<long?>("SELECT version FROM sheet_tombstones WHERE db_key=@dbKey AND sheet=@sheet", new { dbKey, sheet }) is { } tv)
            list.Add(new SheetRow(dbKey, sheet, tv, null));
        var old = c.Query<(long version, string data)>("SELECT version, data FROM sheet_history WHERE db_key=@dbKey AND sheet=@sheet", new { dbKey, sheet })
            .Select(h => new SheetRow(dbKey, sheet, h.version, h.data)).ToList();
        old.AddRange(RowStore.Previous(c, dbKey, sheet).Where(p => p.Json is not null).Select(p => new SheetRow(dbKey, sheet, p.Ver, p.Json)));
        list.AddRange(old.OrderByDescending(r => r.Version));
        return list;
    }

    /// <summary>Chuẩn hóa mảng dòng như khi ghi.</summary>
    public static string CleanRows(JsonArray rows) => Clean(rows);

    /// <summary>Mọi bảng đang có (để đồng bộ toàn bộ).</summary>
    /// <summary>1.136: phiên bản lớn nhất của từng database (gồm bảng đã xóa) — đổi = có bảng trong database đó vừa đổi.</summary>
    public Dictionary<string, long> DbVersions()
    {
        using var c = _db.Open();
        var d = new Dictionary<string, long>();
        foreach (var (k, v) in c.Query<(string, long)>("SELECT db_key, MAX(version) FROM module_sheets GROUP BY db_key UNION ALL SELECT db_key, MAX(version) FROM sheet_tombstones GROUP BY db_key"))
            d[k] = Math.Max(v, d.TryGetValue(k, out var o) ? o : 0);
        return d;
    }

    public List<(string DbKey, string Sheet, long Version)> AllVersions()
    {
        using var c = _db.Open();
        return c.Query<(string, string, long)>("SELECT db_key, sheet, version FROM module_sheets").ToList();
    }

    /// <summary>Nội dung bảng ở phiên bản lớn nhất ≤ <paramref name="v"/> (hiện tại hoặc trong lịch sử); null = khi đó chưa có bảng.</summary>
    public string? DataAtOrBefore(string dbKey, string sheet, long v)
    {
        using var c = _db.Open();
        var cur = c.QuerySingleOrDefault<(string data, long version, long storage)?>("SELECT data, version, storage FROM module_sheets WHERE db_key=@dbKey AND sheet=@sheet", new { dbKey, sheet });
        if (cur is { } x && x.version <= v) return x.storage == 1 ? RowStore.ReadJson(c, null, dbKey, sheet) : x.data;
        var legacy = c.ExecuteScalar<string?>("SELECT data FROM sheet_history WHERE db_key=@dbKey AND sheet=@sheet AND version <= @v ORDER BY version DESC LIMIT 1", new { dbKey, sheet, v });
        if (legacy is not null) return legacy;
        foreach (var (ver, json) in RowStore.Previous(c, dbKey, sheet))
            if (ver <= v) return json;
        return null;
    }

    /// <summary>Mọi bảng (nội dung đầy đủ, kiểu lưu nào cũng được) — dùng cho chụp lên Drive.</summary>
    public List<(string Db, string Sheet, long Version, string Data)> ExportAll()
    {
        using var c = _db.Open();
        return RowStore.ReadAllFrom(c);
    }

    /// <summary>
    /// Giống clean() trong core/db-engine.js của app cũ: bỏ ô undefined (JSON không có), số không hữu hạn → "".
    /// System.Text.Json không chứa NaN/Infinity nên chỉ cần chuẩn hóa: dòng không phải object → {}.
    /// </summary>
    private static string Clean(JsonArray rows)
    {
        var outArr = new JsonArray();
        foreach (var r in rows)
            outArr.Add(r is JsonObject o ? o.DeepClone() : new JsonObject());
        return outArr.ToJsonString(Json.Options);
    }
}

internal static class Json
{
    public static readonly JsonSerializerOptions Options = new()
    {
        Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping,
        WriteIndented = false,
    };
}

/// <summary>Ánh xạ database / trang → mục phân quyền (m1…m13).</summary>
public static class ModuleBridge
{
    /// <summary>Mục phân quyền tương ứng database / trang của module.</summary>
    public static string? PermKey(string dbKeyOrPage) => dbKeyOrPage switch
    {
        var x when x.Contains("ton-kho-an-an") => "m1",
        var x when x.Contains("ton-kho-gui") => "m2",
        "ton-vi-tri-an-an" => "m7",
        "so-do-vi-tri" => "m8",
        "so-lieu-kiem-ke" => "m9",
        "ket-qua-khang-sinh" => "m10",
        "tong-hop" => "m3",
        "bao-cao-ra-dong" => "m4",
        "bao-cao-hang-ngay" => "m5",
        "nhap-lieu" => "m6",
        "in-chung-tu-kho" => "m12",
        "phieu-nhap-xuat" => "m13",
        "container-3d" => "m14",
        "so-lieu-cuoi-ky" => "m7ck",
        "gia-cong" or "gia-cong-nxt" => "m25gc",
        "ghi-chu" => "ghichu",
        "lichxuat" => "lx",
        "nxt-bot-sot" => "m3sk",
        "cham-cong" => "m24cc",
        "xuat-kiem" => "m5",
        _ => null,
    };

    /// <summary>1.516: bảng tùy chọn giao diện theo tài khoản (ghim, thứ tự menu) — tài khoản nào cũng ghi được.</summary>
    public const string TuyChonDb = "cai-dat-tai-khoan";

    /// <summary>
    /// 1.516: các mục quyền mà mức Sửa được GHI database này qua máy chủ = mục của module + module khác cùng ghi vào database đó
    /// (Vị Trí Bột nằm trong ton-kho-an-an, Danh mục mã hàng nằm trong tong-hop…). Trống = chỉ Quản trị.
    /// Module mới có database riêng PHẢI thêm vào <see cref="PermKey"/>, nếu không Quản lý ở máy con bị máy chủ từ chối (kiểm: QuyenMayChu516Tests).
    /// </summary>
    public static string[] WriteKeys(string db)
    {
        if (db == "dien-thoai") return new[] { "phone", "taikhoan" };
        if (PermKey(db) is not { } k) return Array.Empty<string>();
        return k switch
        {
            "m1" => new[] { "m1", "m1vtb", "m3sk", "dkpl" },   // Vị Trí Bột + đẩy tồn từ NXT Bột/Sốt + quy tắc phân loại
            "m2" => new[] { "m2", "dkpl" },
            "m3" => new[] { "m3", "m3dm" },                     // Danh mục mã hàng ghi MaDaTao
            _ => new[] { k },
        };
    }
}

/// <summary>Bảng vừa bị máy khác (hoặc trang khác) sửa sau lúc mình đọc: không ghi đè, báo người dùng làm mới.</summary>
public class SheetConflictException : BusinessException
{
    public string DbKey { get; }
    public string Sheet { get; }
    public SheetConflictException(string dbKey, string sheet)
        : base($"Bảng \"{sheet}\" vừa được máy khác sửa. Để không ghi đè dữ liệu của họ, thao tác này chưa được lưu — bấm Làm mới (F5) để tải dữ liệu mới rồi làm lại.")
    { DbKey = dbKey; Sheet = sheet; }
}
