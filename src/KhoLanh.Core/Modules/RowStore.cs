using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using Dapper;
using KhoLanh.Core.Data;
using Microsoft.Data.Sqlite;

namespace KhoLanh.Core.Modules;

/// <summary>
/// 1.326: lưu từng DÒNG của mỗi bảng module trong bảng thật <c>sheet_row</c> (mã dòng <c>rid</c> ổn định, số phiên bản dòng <c>ver</c>)
/// thay cho một ô văn bản JSON chứa cả bảng. Giao diện <see cref="ModuleStore"/> / <see cref="ISheetSource"/> giữ nguyên (đọc / ghi
/// theo mảng dòng JSON) nên mọi module chạy như cũ; khác là khi ghi chỉ các dòng THỰC SỰ đổi mới bị ghi (so với bản đang lưu),
/// lịch sử bản trước cũng chỉ lưu các dòng bị đổi (<c>sheet_rlog</c>) thay cho 3 bản sao đầy đủ của cả bảng.
/// Bản JSON cũ của bảng được giữ nguyên trong <c>module_sheets_cu</c> (chỉ đọc) để quay lui.
/// </summary>
public static class RowStore
{
    public const int Keep = 3;            // số lần ghi gần nhất giữ lại để khôi phục bản trước (như sheet_history cũ)

    public static string NewRid() => Guid.NewGuid().ToString("N")[..16];

    // ---------------------------------------------------------------- đọc

    /// <summary>Nội dung bảng dạng chuỗi JSON mảng dòng (ghép thẳng từ chữ từng dòng, không phân tích lại).</summary>
    public static string ReadJson(SqliteConnection c, SqliteTransaction? tx, string db, string sheet)
    {
        var sb = new StringBuilder("[");
        using var cmd = c.CreateCommand();
        cmd.Transaction = tx;
        cmd.CommandText = "SELECT data FROM sheet_row WHERE db_key=@d AND sheet=@s ORDER BY pos";
        cmd.Parameters.AddWithValue("@d", db); cmd.Parameters.AddWithValue("@s", sheet);
        using var r = cmd.ExecuteReader();
        var first = true;
        while (r.Read())
        {
            if (!first) sb.Append(',');
            first = false;
            sb.Append(r.GetString(0));
        }
        return sb.Append(']').ToString();
    }

    /// <summary>Nội dung bảng bất kể kiểu lưu (null = chưa có bảng).</summary>
    public static string? GetData(SqliteConnection c, SqliteTransaction? tx, string db, string sheet)
    {
        var m = c.QuerySingleOrDefault<(string data, long storage)?>(
            "SELECT data, storage FROM module_sheets WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx);
        if (m is not { } x) return null;
        return x.storage == 1 ? ReadJson(c, tx, db, sheet) : x.data;
    }

    /// <summary>Đọc mọi bảng từ một kết nối bất kỳ (file sao lưu cũ kiểu JSON hoặc mới kiểu dòng).</summary>
    public static List<(string Db, string Sheet, long Version, string Data)> ReadAllFrom(SqliteConnection c)
    {
        var hasStorage = c.Query<string>("SELECT name FROM pragma_table_info('module_sheets')").Contains("storage");
        var list = new List<(string, string, long, string)>();
        if (!hasStorage)
        {
            foreach (var (d, s, data, v) in c.Query<(string, string, string, long)>("SELECT db_key, sheet, data, version FROM module_sheets ORDER BY db_key, sheet"))
                list.Add((d, s, v, data));
            return list;
        }
        foreach (var (d, s, data, v, st) in c.Query<(string, string, string, long, long)>("SELECT db_key, sheet, data, version, storage FROM module_sheets ORDER BY db_key, sheet").ToList())
            list.Add((d, s, v, st == 1 ? ReadJson(c, null, d, s) : data));
        return list;
    }

    // ---------------------------------------------------------------- ghi (so khớp dòng cũ / mới)

    private record Old(string Rid, long Pos, string Data);

    /// <summary>
    /// Đặt nội dung bảng = <paramref name="json"/> (mảng object), chỉ ghi các dòng đổi. <paramref name="prevVer"/> / <paramref name="existed"/>:
    /// phiên bản và việc bảng có trước lần ghi này (để khôi phục bản trước). Trả false nếu không phải mảng object (người gọi lưu kiểu cũ).
    /// </summary>
    public static bool WriteRows(SqliteConnection c, SqliteTransaction tx, string db, string sheet, string json, long ver, bool existed, long prevVer)
    {
        List<string> news;
        try { news = Split(json); } catch { return false; }

        var olds = new List<Old>();
        if (existed)
        {
            using var rc = c.CreateCommand(); rc.Transaction = tx;
            rc.CommandText = "SELECT rid, pos, data FROM sheet_row WHERE db_key=@d AND sheet=@s ORDER BY pos";
            rc.Parameters.AddWithValue("@d", db); rc.Parameters.AddWithValue("@s", sheet);
            using var r = rc.ExecuteReader();
            while (r.Read()) olds.Add(new Old(r.GetString(0), r.GetInt64(1), r.GetString(2)));
        }

        // 1) dòng giống hệt (nội dung) → giữ mã dòng
        var byContent = new Dictionary<string, Queue<int>>(olds.Count);
        for (var j = 0; j < olds.Count; j++)
        {
            if (!byContent.TryGetValue(olds[j].Data, out var q)) byContent[olds[j].Data] = q = new Queue<int>();
            q.Enqueue(j);
        }
        var newOld = new int[news.Count];   // dòng mới i ↔ dòng cũ j (-1 chưa ghép)
        var oldUsed = new bool[olds.Count];
        for (var i = 0; i < news.Count; i++)
        {
            newOld[i] = -1;
            if (byContent.TryGetValue(news[i], out var q) && q.Count > 0) { var j = q.Dequeue(); newOld[i] = j; oldUsed[j] = true; }
        }
        // 2) dòng sửa: cùng vị trí, dòng cũ chưa ghép → sửa tại chỗ (giữ mã dòng)
        for (var i = 0; i < news.Count; i++)
            if (newOld[i] < 0 && i < olds.Count && !oldUsed[i]) { newOld[i] = i; oldUsed[i] = true; }

        using var ins = Cmd(c, tx, "INSERT INTO sheet_row(db_key, sheet, rid, pos, ver, data) VALUES(@d,@s,@rid,@pos,@ver,@data)");
        using var upd = Cmd(c, tx, "UPDATE sheet_row SET pos=@pos, ver=@ver, data=@data WHERE db_key=@d AND sheet=@s AND rid=@rid");
        using var updPos = Cmd(c, tx, "UPDATE sheet_row SET pos=@pos WHERE db_key=@d AND sheet=@s AND rid=@rid");
        using var del = Cmd(c, tx, "DELETE FROM sheet_row WHERE db_key=@d AND sheet=@s AND rid=@rid");
        using var log = Cmd(c, tx, "INSERT INTO sheet_rlog(db_key, sheet, ver, rid, op, old_pos, old_data) VALUES(@d,@s,@ver,@rid,@op,@opos,@odata)");
        void Log(string rid, string op, long? opos, string? odata)
        {
            if (!existed) return;                 // bảng chưa có trước đó: lùi về "chưa có", không cần chi tiết
            Set(log, "@d", db); Set(log, "@s", sheet); Set(log, "@ver", ver); Set(log, "@rid", rid); Set(log, "@op", op);
            Set(log, "@opos", opos); Set(log, "@odata", odata);
            log.ExecuteNonQuery();
        }

        for (var i = 0; i < news.Count; i++)
        {
            var j = newOld[i];
            if (j < 0)
            {
                var rid = NewRid();
                Set(ins, "@d", db); Set(ins, "@s", sheet); Set(ins, "@rid", rid); Set(ins, "@pos", i); Set(ins, "@ver", ver); Set(ins, "@data", news[i]);
                ins.ExecuteNonQuery();
                Log(rid, "I", null, null);
            }
            else if (olds[j].Data == news[i])
            {
                if (olds[j].Pos != i)
                {
                    Set(updPos, "@d", db); Set(updPos, "@s", sheet); Set(updPos, "@rid", olds[j].Rid); Set(updPos, "@pos", i);
                    updPos.ExecuteNonQuery();
                    Log(olds[j].Rid, "P", olds[j].Pos, null);
                }
            }
            else
            {
                Set(upd, "@d", db); Set(upd, "@s", sheet); Set(upd, "@rid", olds[j].Rid); Set(upd, "@pos", i); Set(upd, "@ver", ver); Set(upd, "@data", news[i]);
                upd.ExecuteNonQuery();
                Log(olds[j].Rid, "U", olds[j].Pos, olds[j].Data);
            }
        }
        for (var j = 0; j < olds.Count; j++)
            if (!oldUsed[j])
            {
                Set(del, "@d", db); Set(del, "@s", sheet); Set(del, "@rid", olds[j].Rid);
                del.ExecuteNonQuery();
                Log(olds[j].Rid, "D", olds[j].Pos, olds[j].Data);
            }
        NoteWrite(c, tx, db, sheet, ver, prevVer, existed);
        return true;
    }

    /// <summary>Xóa cả bảng (để lại bia mộ ở ModuleStore): các dòng vào nhật ký để còn khôi phục.</summary>
    public static void DeleteRows(SqliteConnection c, SqliteTransaction tx, string db, string sheet, long ver, bool existed, long prevVer)
    {
        if (existed)
            c.Execute("INSERT INTO sheet_rlog(db_key, sheet, ver, rid, op, old_pos, old_data) SELECT db_key, sheet, @ver, rid, 'D', pos, data FROM sheet_row WHERE db_key=@db AND sheet=@sheet",
                new { db, sheet, ver }, tx);
        c.Execute("DELETE FROM sheet_row WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx);
        NoteWrite(c, tx, db, sheet, ver, prevVer, existed);
    }

    private static void NoteWrite(SqliteConnection c, SqliteTransaction tx, string db, string sheet, long ver, long prevVer, bool existed)
    {
        c.Execute("INSERT OR REPLACE INTO sheet_wlog(db_key, sheet, ver, prev_ver, prev_exists) VALUES(@db,@sheet,@ver,@prevVer,@pe)",
            new { db, sheet, ver, prevVer, pe = existed ? 1 : 0 }, tx);
        c.Execute("""
            DELETE FROM sheet_rlog WHERE db_key=@db AND sheet=@sheet AND ver NOT IN
              (SELECT ver FROM sheet_wlog WHERE db_key=@db AND sheet=@sheet ORDER BY ver DESC LIMIT @k)
            """, new { db, sheet, k = Keep }, tx);
        c.Execute("""
            DELETE FROM sheet_wlog WHERE db_key=@db AND sheet=@sheet AND ver NOT IN
              (SELECT ver FROM sheet_wlog WHERE db_key=@db AND sheet=@sheet ORDER BY ver DESC LIMIT @k)
            """, new { db, sheet, k = Keep }, tx);
    }

    // ---------------------------------------------------------------- bản trước (dựng lại từ nhật ký dòng đổi)

    /// <summary>Các bản trước của bảng (mới trước): (phiên bản, JSON) — JSON null = khi đó chưa có bảng.</summary>
    public static List<(long Ver, string? Json)> Previous(SqliteConnection c, string db, string sheet)
    {
        var res = new List<(long, string?)>();
        var state = new Dictionary<string, (long Pos, string Data)>();
        foreach (var (rid, pos, data) in c.Query<(string, long, string)>("SELECT rid, pos, data FROM sheet_row WHERE db_key=@db AND sheet=@sheet", new { db, sheet }))
            state[rid] = (pos, data);
        var writes = c.Query<(long ver, long prev_ver, long prev_exists)>(
            "SELECT ver, prev_ver, prev_exists FROM sheet_wlog WHERE db_key=@db AND sheet=@sheet ORDER BY ver DESC", new { db, sheet }).ToList();
        foreach (var (ver, prevVer, prevExists) in writes)
        {
            foreach (var (rid, op, opos, odata) in c.Query<(string, string, long?, string?)>(
                         "SELECT rid, op, old_pos, old_data FROM sheet_rlog WHERE db_key=@db AND sheet=@sheet AND ver=@ver", new { db, sheet, ver }))
                switch (op)
                {
                    case "I": state.Remove(rid); break;
                    case "U": case "D": state[rid] = (opos ?? 0, odata ?? "{}"); break;
                    case "P": if (state.TryGetValue(rid, out var s)) state[rid] = (opos ?? 0, s.Data); break;
                }
            if (prevExists == 0) { res.Add((prevVer, null)); continue; }
            res.Add((prevVer, "[" + string.Join(",", state.Values.OrderBy(v => v.Pos).Select(v => v.Data)) + "]"));
        }
        return res;
    }

    // ---------------------------------------------------------------- chuyển từ kiểu JSON cũ

    public static string[] Schema => new[]
    {
        """
        CREATE TABLE IF NOT EXISTS sheet_row (
            db_key TEXT NOT NULL, sheet TEXT NOT NULL, rid TEXT NOT NULL, pos INTEGER NOT NULL, ver INTEGER NOT NULL, data TEXT NOT NULL)
        """,
        "CREATE UNIQUE INDEX IF NOT EXISTS ux_sheet_row_rid ON sheet_row(db_key, sheet, rid)",
        "CREATE INDEX IF NOT EXISTS ix_sheet_row_pos ON sheet_row(db_key, sheet, pos)",
        "CREATE INDEX IF NOT EXISTS ix_sheet_row_ver ON sheet_row(db_key, sheet, ver)",
        """
        CREATE TABLE IF NOT EXISTS sheet_wlog (
            db_key TEXT NOT NULL, sheet TEXT NOT NULL, ver INTEGER NOT NULL, prev_ver INTEGER NOT NULL, prev_exists INTEGER NOT NULL,
            PRIMARY KEY (db_key, sheet, ver))
        """,
        """
        CREATE TABLE IF NOT EXISTS sheet_rlog (
            db_key TEXT NOT NULL, sheet TEXT NOT NULL, ver INTEGER NOT NULL, rid TEXT NOT NULL, op TEXT NOT NULL, old_pos INTEGER, old_data TEXT)
        """,
        "CREATE INDEX IF NOT EXISTS ix_sheet_rlog ON sheet_rlog(db_key, sheet, ver)",
        "CREATE TABLE IF NOT EXISTS module_sheets_cu (db_key TEXT NOT NULL, sheet TEXT NOT NULL, data TEXT NOT NULL, PRIMARY KEY (db_key, sheet))",
        """
        CREATE TABLE IF NOT EXISTS schema_mig (
            module TEXT NOT NULL, at TEXT NOT NULL, rows_old INTEGER NOT NULL, rows_new INTEGER NOT NULL, state TEXT NOT NULL, note TEXT NOT NULL DEFAULT '',
            PRIMARY KEY (module))
        """,
    };

    public record MigResult(int Converted, int Skipped, long Rows);

    /// <summary>
    /// Chuyển mọi bảng còn kiểu JSON sang kiểu dòng. Mỗi bảng 1 giao dịch: ghi dòng → ĐỌC LẠI so với bản gốc (JsonNode.DeepEquals); lệch thì
    /// hủy bảng đó (giữ kiểu cũ, ghi vào schema_mig). Bản JSON gốc giữ ở <c>module_sheets_cu</c>. Chạy lại nhiều lần không sao.
    /// </summary>
    public static MigResult Migrate(SqliteConnection c)
    {
        int conv = 0, skip = 0; long rows = 0;
        var todo = c.Query<(string db_key, string sheet, long version)>("SELECT db_key, sheet, version FROM module_sheets WHERE storage=0").ToList();
        foreach (var (db, sheet, version) in todo)
        {
            using var tx = c.BeginTransaction();
            try
            {
                var json = c.ExecuteScalar<string>("SELECT data FROM module_sheets WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx) ?? "[]";
                var n = InsertAll(c, tx, db, sheet, json, version);
                if (n < 0) { tx.Rollback(); skip++; Note(c, db, sheet, 0, 0, "skip", "không phải mảng object"); continue; }
                var back = ReadJson(c, tx, db, sheet);
                if (!JsonNode.DeepEquals(JsonNode.Parse(json), JsonNode.Parse(back)))
                { tx.Rollback(); skip++; Note(c, db, sheet, n, n, "skip", "đọc lại không khớp bản gốc"); continue; }
                c.Execute("INSERT OR REPLACE INTO module_sheets_cu(db_key, sheet, data) VALUES(@db,@sheet,@json)", new { db, sheet, json }, tx);
                c.Execute("UPDATE module_sheets SET data='', storage=1 WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx);
                tx.Commit();
                conv++; rows += n;
            }
            catch (Exception e)
            {
                try { tx.Rollback(); } catch { }
                skip++; Note(c, db, sheet, 0, 0, "loi", e.Message);
            }
        }
        if (todo.Count > 0)
            c.Execute("INSERT OR REPLACE INTO schema_mig(module, at, rows_old, rows_new, state, note) VALUES('sheet_row', @at, @ro, @rn, 'ok', @note)",
                new { at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), ro = rows, rn = rows, note = $"{conv} bảng chuyển, {skip} bảng giữ kiểu cũ" });
        return new MigResult(conv, skip, rows);
    }

    private static void Note(SqliteConnection c, string db, string sheet, long ro, long rn, string state, string note) =>
        c.Execute("INSERT OR REPLACE INTO schema_mig(module, at, rows_old, rows_new, state, note) VALUES(@m, @at, @ro, @rn, @state, @note)",
            new { m = db + "/" + sheet, at = DateTime.Now.ToString("yyyy-MM-dd HH:mm:ss"), ro, rn, state, note });

    private static int InsertAll(SqliteConnection c, SqliteTransaction tx, string db, string sheet, string json, long ver)
    {
        List<string> parts;
        try { parts = Split(json); } catch { return -1; }
        c.Execute("DELETE FROM sheet_row WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx);
        using var ins = Cmd(c, tx, "INSERT INTO sheet_row(db_key, sheet, rid, pos, ver, data) VALUES(@d,@s,@rid,@pos,@ver,@data)");
        for (var i = 0; i < parts.Count; i++)
        {
            Set(ins, "@d", db); Set(ins, "@s", sheet); Set(ins, "@rid", NewRid()); Set(ins, "@pos", i); Set(ins, "@ver", ver); Set(ins, "@data", parts[i]);
            ins.ExecuteNonQuery();
        }
        return parts.Count;
    }

    /// <summary>Chuyển 1 bảng còn kiểu JSON ngay lúc cần ghi (bảng bị bỏ qua lúc mở). False nếu không chuyển được.</summary>
    public static bool ConvertOne(SqliteConnection c, SqliteTransaction tx, string db, string sheet, string json, long version)
    {
        var n = InsertAll(c, tx, db, sheet, json, version);
        if (n < 0) return false;
        c.Execute("INSERT OR REPLACE INTO module_sheets_cu(db_key, sheet, data) VALUES(@db,@sheet,@json)", new { db, sheet, json }, tx);
        c.Execute("UPDATE module_sheets SET data='', storage=1 WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx);
        return true;
    }

    /// <summary>Quay lui: dựng lại ô JSON từ các dòng hiện tại cho mọi bảng kiểu dòng (bản gốc <c>module_sheets_cu</c> không đủ vì đã sửa sau đó).</summary>
    public static int RollbackToJson(SqliteConnection c)
    {
        var n = 0;
        foreach (var (db, sheet) in c.Query<(string, string)>("SELECT db_key, sheet FROM module_sheets WHERE storage=1").ToList())
        {
            using var tx = c.BeginTransaction();
            var json = ReadJson(c, tx, db, sheet);
            c.Execute("UPDATE module_sheets SET data=@json, storage=0 WHERE db_key=@db AND sheet=@sheet", new { db, sheet, json }, tx);
            c.Execute("DELETE FROM sheet_row WHERE db_key=@db AND sheet=@sheet", new { db, sheet }, tx);
            tx.Commit(); n++;
        }
        return n;
    }

    // ---------------------------------------------------------------- tiện ích

    /// <summary>Tách chuỗi JSON mảng thành chữ từng dòng (mỗi phần tử phải là object).</summary>
    public static List<string> Split(string json)
    {
        using var doc = JsonDocument.Parse(json);
        if (doc.RootElement.ValueKind != JsonValueKind.Array) throw new FormatException("không phải mảng");
        var list = new List<string>(doc.RootElement.GetArrayLength());
        foreach (var e in doc.RootElement.EnumerateArray())
        {
            if (e.ValueKind != JsonValueKind.Object) throw new FormatException("dòng không phải object");
            list.Add(e.GetRawText());
        }
        return list;
    }

    private static SqliteCommand Cmd(SqliteConnection c, SqliteTransaction tx, string sql)
    {
        var cmd = c.CreateCommand(); cmd.Transaction = tx; cmd.CommandText = sql;
        foreach (var name in System.Text.RegularExpressions.Regex.Matches(sql, "@\\w+").Select(m => m.Value).Distinct())
            cmd.Parameters.Add(new SqliteParameter(name, null));
        return cmd;
    }

    private static void Set(SqliteCommand cmd, string name, object? v) => cmd.Parameters[name].Value = v ?? DBNull.Value;
}
