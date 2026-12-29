using Dapper;
using Microsoft.Data.Sqlite;

namespace KhoLanh.Core.Data;

/// <summary>
/// Kết nối và lược đồ CSDL SQLite. Mỗi thao tác mở một kết nối mới (SQLite rất nhẹ),
/// bật WAL và khóa ngoại.
/// </summary>
public class Database
{
    public const int SchemaVersion = 1;

    public string FilePath { get; }
    private readonly string _connectionString;

    static Database()
    {
        SqlMapper.AddTypeHandler(new DateTimeHandler());
        DefaultTypeMap.MatchNamesWithUnderscores = true;
    }

    public Database(string filePath)
    {
        FilePath = Path.GetFullPath(filePath);
        var dir = Path.GetDirectoryName(FilePath);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        _connectionString = new SqliteConnectionStringBuilder
        {
            DataSource = FilePath,
            Mode = SqliteOpenMode.ReadWriteCreate,
            Cache = SqliteCacheMode.Private,
            Pooling = false,
        }.ToString();
    }

    /// <summary>Thư mục dữ liệu mặc định: %LOCALAPPDATA%\KhoLanhCS (tách hẳn khỏi app cũ).</summary>
    public static string DefaultDataFolder =>
        Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "KhoLanhCS");

    public SqliteConnection Open()
    {
        var c = new SqliteConnection(_connectionString);
        c.Open();
        c.Execute("PRAGMA foreign_keys = ON; PRAGMA busy_timeout = 5000;");
        if (!OperatingSystem.IsWindows() && BusyOk)
            try { sqlite3_busy_handler(c.Handle!.DangerousGetHandle(), Busy, IntPtr.Zero); } catch { BusyOk = false; }
        return c;
    }

    // 1.136 (hiệu năng): bản SQLite đóng gói cho Linux (máy chạy test / công cụ chụp, KhoLanh.Server) chờ CSDL bận theo bước 1 GIÂY
    // (đo: luồng giao diện đứng đúng 1000 ms mỗi lần 2 kết nối chạm nhau) → thay bằng 1, 2, 5, 10… ms như bản Windows (Windows vốn đã vậy), tối đa ~5 s.
    private static readonly int[] BusyDelays = { 1, 2, 5, 10, 15, 20, 25, 25, 25, 50, 50, 100 };
    [System.Runtime.InteropServices.UnmanagedFunctionPointer(System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private delegate int BusyFn(IntPtr arg, int count);
    private static readonly BusyFn Busy = (_, count) =>
    {
        var waited = 0;
        for (var i = 0; i < count; i++) waited += i < BusyDelays.Length ? BusyDelays[i] : 100;
        if (waited >= 5000) return 0;
        Thread.Sleep(count < BusyDelays.Length ? BusyDelays[count] : 100);
        return 1;
    };
    private static bool BusyOk = true;
    [System.Runtime.InteropServices.DllImport("e_sqlite3", CallingConvention = System.Runtime.InteropServices.CallingConvention.Cdecl)]
    private static extern int sqlite3_busy_handler(IntPtr db, BusyFn fn, IntPtr arg);
    public void Initialize()
    {
        using var c = Open();
        c.Execute("PRAGMA journal_mode = WAL;");
        var version = c.ExecuteScalar<long>("PRAGMA user_version;");
        if (version < 1)
        {
            using var tx = c.BeginTransaction();
            c.Execute(SchemaV1, transaction: tx);
            c.Execute("PRAGMA user_version = 1;", transaction: tx);
            tx.Commit();
            version = 1;
        }
        if (version < 2)
        {
            using var tx = c.BeginTransaction();
            c.Execute(SchemaV2, transaction: tx);
            c.Execute("PRAGMA user_version = 2;", transaction: tx);
            tx.Commit();
            version = 2;
        }
        if (version < 3)
        {
            // v3: phân quyền riêng từng tài khoản tới từng màn hình.
            using var tx = c.BeginTransaction();
            c.Execute("ALTER TABLE users ADD COLUMN permissions TEXT NOT NULL DEFAULT '';", transaction: tx);
            c.Execute("PRAGMA user_version = 3;", transaction: tx);
            tx.Commit();
            version = 3;
        }
        if (version < 4)
        {
            // v4: mạng LAN — số phiên bản từng bảng, lịch sử bản trước, sổ chờ (máy con), xung đột (máy chủ).
            using var tx = c.BeginTransaction();
            c.Execute(SchemaV4, transaction: tx);
            c.Execute("PRAGMA user_version = 4;", transaction: tx);
            tx.Commit();
            version = 4;
        }
        if (version < 5)
        {
            // v5: sổ chờ nhớ các lần đã gửi mà chưa nhận được trả lời (máy chủ có thể đã áp) → máy chủ lấy đúng bản gốc khi gộp,
            // không nhân đôi dòng (lỗi chập chờn khi máy chủ tắt / bật lại đúng lúc máy con gửi).
            using var tx = c.BeginTransaction();
            c.Execute("ALTER TABLE lan_pending ADD COLUMN sent INTEGER NOT NULL DEFAULT 0;", transaction: tx);
            c.Execute("ALTER TABLE lan_pending ADD COLUMN prev_ops TEXT NOT NULL DEFAULT '[]';", transaction: tx);
            c.Execute("PRAGMA user_version = 5;", transaction: tx);
            tx.Commit();
            version = 5;
        }
        if (version < 6)
        {
            // v6 (1.70): email Google của tài khoản — đăng nhập bằng tài khoản Google đang đăng nhập trên trình duyệt.
            using var tx = c.BeginTransaction();
            c.Execute("ALTER TABLE users ADD COLUMN google_email TEXT NOT NULL DEFAULT '';", transaction: tx);
            c.Execute("PRAGMA user_version = 6;", transaction: tx);
            tx.Commit();
        }
        if (version < 7)
        {
            // v7 (1.326): bảng module lưu từng DÒNG (sheet_row) thay cho 1 ô JSON cả bảng — xem Modules/RowStore.cs
            using var tx = c.BeginTransaction();
            c.Execute("ALTER TABLE module_sheets ADD COLUMN storage INTEGER NOT NULL DEFAULT 0;", transaction: tx);
            foreach (var sql in KhoLanh.Core.Modules.RowStore.Schema) c.Execute(sql, transaction: tx);
            c.Execute("PRAGMA user_version = 7;", transaction: tx);
            tx.Commit();
            version = 7;
        }
        if (version < 8)
        {
            // v8 (1.491): lưu ban đêm khi máy chủ tắt — mã lần sửa đã nằm trên Supabase, và các bảng đang mang bản đêm (Lan/LanService.BanDem.cs)
            using var tx = c.BeginTransaction();
            c.Execute("ALTER TABLE lan_pending ADD COLUMN dem_op TEXT NOT NULL DEFAULT '';", transaction: tx);
            c.Execute("CREATE TABLE IF NOT EXISTS lan_dem (db_key TEXT NOT NULL, sheet TEXT NOT NULL, PRIMARY KEY (db_key, sheet));", transaction: tx);
            c.Execute("PRAGMA user_version = 8;", transaction: tx);
            tx.Commit();
            version = 8;
        }
        // chuyển các bảng còn kiểu JSON (tự sao lưu trước; chạy lại an toàn: bảng đã chuyển bị bỏ qua)
        try
        {
            // 1.510: bảng đã thử mà không chuyển được (ghi ở schema_mig) thì lần đó đã sao lưu rồi — trước đây mỗi lần mở app chép thêm cả database
            if (c.ExecuteScalar<long>("SELECT COUNT(*) FROM module_sheets s WHERE storage=0 AND row_count > 0 AND NOT EXISTS (SELECT 1 FROM schema_mig m WHERE m.module = s.db_key || '/' || s.sheet)") > 0)
                SafetyCopy(c);
            KhoLanh.Core.Modules.RowStore.Migrate(c);
        }
        catch { /* CSDL chỉ đọc / đang khóa: chạy ở lần mở sau, bảng vẫn dùng kiểu cũ */ }
        // 1.136 (hiệu năng): mốc phiên bản theo database đọc mỗi lần chuyển trang — chỉ mục nhỏ, không phải lướt cột data (bảng lớn nhiều MB)
        try { c.Execute("CREATE INDEX IF NOT EXISTS ix_module_sheets_ver ON module_sheets(db_key, version);"); } catch { /* CSDL chỉ đọc / đang khóa: chạy như cũ */ }
    }

    /// <summary>
    /// 1.511 — dọn bản dữ liệu cũ giữ lại khi đổi kiểu lưu (1.326): quá 30 ngày thì xóa nội dung <c>module_sheets_cu</c>, và chỉ giữ một bản chép
    /// <c>sao-luu/truoc-chuan-hoa_*.db</c> mới nhất (bản khác quá 30 ngày thì xóa; các bản sao lưu khác không đụng). Sau đó thu gọn file database khi
    /// chỗ trống ≥ 20 MB và ≥ nửa phần đang dùng (chạy lúc mở app, trước khi có ai đọc / ghi). Lỗi → bỏ qua, lần mở sau thử lại.
    /// </summary>
    public void DonDep(DateTime now)
    {
        try
        {
            using var c = Open();
            var luc = c.ExecuteScalar<string?>("SELECT at FROM schema_mig WHERE module='sheet_row'");
            if (DateTime.TryParse(luc, System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var d) && d < now.AddDays(-30))
                c.Execute("DELETE FROM module_sheets_cu");
            long trang = c.ExecuteScalar<long>("PRAGMA page_count"), trong = c.ExecuteScalar<long>("PRAGMA freelist_count"), co = c.ExecuteScalar<long>("PRAGMA page_size");
            if (trong * co >= 20L << 20 && trong * 2 >= trang - trong) c.Execute("VACUUM; PRAGMA wal_checkpoint(TRUNCATE);");
        }
        catch (Microsoft.Data.Sqlite.SqliteException) { /* đang khóa / hết đĩa */ }
        try
        {
            var dir = ThuMucDuLieu.SaoLuuDir(Path.GetDirectoryName(FilePath)!);
            if (!Directory.Exists(dir)) return;
            foreach (var f in Directory.GetFiles(dir, "truoc-chuan-hoa_*.db").OrderByDescending(Path.GetFileName, StringComparer.Ordinal).Skip(1))
                if (DateTime.TryParseExact(Path.GetFileNameWithoutExtension(f)["truoc-chuan-hoa_".Length..], "yyyyMMdd-HHmmss", System.Globalization.CultureInfo.InvariantCulture, System.Globalization.DateTimeStyles.None, out var t)
                    && t < now.AddDays(-30)) File.Delete(f);
        }
        catch (Exception e) when (e is IOException or UnauthorizedAccessException) { /* file đang mở */ }
    }

    /// <summary>Bản chép an toàn cạnh file CSDL trước khi chuyển kiểu lưu (dọn theo DonDep).</summary>
    private void SafetyCopy(Microsoft.Data.Sqlite.SqliteConnection c)
    {
        if (string.IsNullOrEmpty(FilePath) || !File.Exists(FilePath)) return;
        var dir = ThuMucDuLieu.SaoLuuDir(Path.GetDirectoryName(FilePath)!); Directory.CreateDirectory(dir);   // 1.424: vào sao-luu/
        var target = Path.Combine(dir, $"truoc-chuan-hoa_{DateTime.Now:yyyyMMdd-HHmmss}.db");
        using var dst = new Microsoft.Data.Sqlite.SqliteConnection(new Microsoft.Data.Sqlite.SqliteConnectionStringBuilder { DataSource = target, Pooling = false }.ToString());
        dst.Open();
        c.BackupDatabase(dst);
    }

    /// <summary>
    /// v2: dữ liệu của các module gốc (Tồn kho An An, Tồn kho gửi) — mỗi (db_key, sheet) là một mảng dòng JSON,
    /// đúng cách app cũ lưu qua window.dbAPI.readSheet / writeSheet.
    /// </summary>
    private const string SchemaV2 = """
        CREATE TABLE IF NOT EXISTS module_sheets (
            db_key TEXT NOT NULL,
            sheet TEXT NOT NULL,
            data TEXT NOT NULL DEFAULT '[]',
            row_count INTEGER NOT NULL DEFAULT 0,
            updated_at TEXT NOT NULL DEFAULT '',
            updated_by TEXT NOT NULL DEFAULT '',
            PRIMARY KEY (db_key, sheet)
        );
        """;

    private const string SchemaV4 = """
        ALTER TABLE module_sheets ADD COLUMN version INTEGER NOT NULL DEFAULT 0;
        UPDATE module_sheets SET version = rowid;
        CREATE TABLE IF NOT EXISTS lan_meta (k TEXT PRIMARY KEY, v TEXT NOT NULL DEFAULT '');
        CREATE TABLE IF NOT EXISTS sheet_tombstones (
            db_key TEXT NOT NULL, sheet TEXT NOT NULL, version INTEGER NOT NULL, PRIMARY KEY (db_key, sheet));
        CREATE TABLE IF NOT EXISTS sheet_history (
            id INTEGER PRIMARY KEY AUTOINCREMENT, db_key TEXT NOT NULL, sheet TEXT NOT NULL,
            version INTEGER NOT NULL, data TEXT NOT NULL, saved_at TEXT NOT NULL);
        CREATE INDEX IF NOT EXISTS ix_sheet_history ON sheet_history(db_key, sheet, version);
        CREATE TABLE IF NOT EXISTS lan_pending (
            db_key TEXT NOT NULL, sheet TEXT NOT NULL, op_id TEXT NOT NULL, data TEXT,
            base_version INTEGER NOT NULL, base_data TEXT, username TEXT NOT NULL DEFAULT '', created_at TEXT NOT NULL,
            PRIMARY KEY (db_key, sheet));
        CREATE TABLE IF NOT EXISTS lan_applied (op_id TEXT PRIMARY KEY, at TEXT NOT NULL);
        CREATE TABLE IF NOT EXISTS lan_conflicts (
            id INTEGER PRIMARY KEY AUTOINCREMENT, at TEXT NOT NULL, machine TEXT NOT NULL, username TEXT NOT NULL,
            db_key TEXT NOT NULL, sheet TEXT NOT NULL, status TEXT NOT NULL,
            base_data TEXT, client_data TEXT, server_data TEXT, result_data TEXT, note TEXT NOT NULL DEFAULT '');
        """;

    private const string SchemaV1 = """
        CREATE TABLE IF NOT EXISTS users (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            username TEXT NOT NULL UNIQUE COLLATE NOCASE,
            full_name TEXT NOT NULL DEFAULT '',
            password_hash TEXT NOT NULL,
            salt TEXT NOT NULL,
            role TEXT NOT NULL,
            is_active INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE IF NOT EXISTS products (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE COLLATE NOCASE,
            name TEXT NOT NULL,
            category TEXT NOT NULL DEFAULT '',
            unit TEXT NOT NULL DEFAULT 'thùng',
            kg_per_unit REAL NOT NULL DEFAULT 0,
            sizes TEXT NOT NULL DEFAULT '',
            min_stock REAL NOT NULL DEFAULT 0,
            note TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE IF NOT EXISTS owners (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            code TEXT NOT NULL UNIQUE COLLATE NOCASE,
            name TEXT NOT NULL,
            phone TEXT NOT NULL DEFAULT '',
            address TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            is_active INTEGER NOT NULL DEFAULT 1
        );
        CREATE TABLE IF NOT EXISTS vouchers (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            no TEXT NOT NULL UNIQUE,
            type TEXT NOT NULL CHECK (type IN ('N','X')),
            date TEXT NOT NULL,
            owner_id INTEGER NOT NULL REFERENCES owners(id),
            partner TEXT NOT NULL DEFAULT '',
            vehicle TEXT NOT NULL DEFAULT '',
            note TEXT NOT NULL DEFAULT '',
            created_by TEXT NOT NULL DEFAULT '',
            created_at TEXT NOT NULL,
            cancelled INTEGER NOT NULL DEFAULT 0,
            cancel_reason TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_vouchers_date ON vouchers(date);
        CREATE TABLE IF NOT EXISTS voucher_lines (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            voucher_id INTEGER NOT NULL REFERENCES vouchers(id) ON DELETE CASCADE,
            product_id INTEGER NOT NULL REFERENCES products(id),
            size TEXT NOT NULL DEFAULT '',
            lot TEXT NOT NULL DEFAULT '',
            location TEXT NOT NULL DEFAULT '',
            quantity REAL NOT NULL CHECK (quantity > 0),
            weight REAL NOT NULL DEFAULT 0 CHECK (weight >= 0),
            note TEXT NOT NULL DEFAULT ''
        );
        CREATE INDEX IF NOT EXISTS ix_lines_voucher ON voucher_lines(voucher_id);
        CREATE INDEX IF NOT EXISTS ix_lines_product ON voucher_lines(product_id);
        CREATE TABLE IF NOT EXISTS audit_log (
            id INTEGER PRIMARY KEY AUTOINCREMENT,
            at TEXT NOT NULL,
            username TEXT NOT NULL DEFAULT '',
            action TEXT NOT NULL,
            detail TEXT NOT NULL DEFAULT ''
        );
        CREATE TABLE IF NOT EXISTS settings (
            key TEXT PRIMARY KEY,
            value TEXT NOT NULL DEFAULT ''
        );
        """;

    /// <summary>Lưu ngày giờ dạng ISO để so sánh chuỗi đúng thứ tự.</summary>
    private sealed class DateTimeHandler : SqlMapper.TypeHandler<DateTime>
    {
        public override void SetValue(System.Data.IDbDataParameter parameter, DateTime value)
        {
            parameter.Value = value.TimeOfDay == TimeSpan.Zero
                ? value.ToString("yyyy-MM-dd")
                : value.ToString("yyyy-MM-dd HH:mm:ss");
        }

        public override DateTime Parse(object value) => value switch
        {
            DateTime d => d,
            string s => DateTime.Parse(s, System.Globalization.CultureInfo.InvariantCulture),
            _ => Convert.ToDateTime(value, System.Globalization.CultureInfo.InvariantCulture),
        };
    }

}
