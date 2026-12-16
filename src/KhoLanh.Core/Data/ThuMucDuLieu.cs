using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace KhoLanh.Core.Data;

/// <summary>
/// 1.424: sắp xếp thư mục dữ liệu theo LOẠI file — gốc thư mục chỉ còn <c>khodata.db</c> (+ file dự phòng cài đặt <c>khodata.db.cai-dat.json</c>,
/// file WAL lúc đang mở) và <c>KhoLanh.exe</c> (nếu đặt chung). database KHÔNG đổi chỗ (cập nhật tự động, máy con, nơi lưu đã chọn đều trỏ vào nó).
/// <code>
///  he-thong/      file riêng máy này: hieu-nang.db, tro-ly-state.json, email-lich-xuat-dem.json, TaiKhoan-AppsScript.gs
///  sao-luu/       sao lưu database (tu-dong_…, truoc-khoi-phuc_…, truoc-chuan-hoa_…) — trước 1.424 là «SaoLuu»
///  sao-luu/doi-chieu/   sao lưu file Excel Đối chiếu hàng ngày — trước là «dcx-backup»
///  in/bang/, in/chung-tu/  trang in tạm (tự xóa sau 2 ngày) — trước là «in», «in-chung-tu»
///  nap/&lt;loại&gt;/&lt;yyyy-MM-dd_HH-mm-ss_mã&gt;/  bản hoàn tác nạp file — trước là nap/&lt;loại&gt;/n&lt;yyyyMMddHHmmss&gt;&lt;mã&gt;
///  nap-goc/       (1.436) file Excel gốc của mọi lần nạp — xem <see cref="NapGoc.NapGocStore"/>
///  logs/, luu-tru/, scan/  giữ nguyên
/// </code>
/// Lần mở đầu của bản mới, <see cref="ChuyenFileCu"/> tự chuyển file / thư mục cũ sang chỗ mới: KHÔNG ghi đè (trùng tên → giữ cả 2, bản cũ thêm đuôi
/// «.cu-&lt;giờ&gt;»), file đang bị khóa (cửa sổ Kho Lạnh khác đang mở) thì để nguyên và thử lại lần mở sau. Mỗi việc chuyển ghi vào
/// <c>logs/chuyen-thu-muc.log</c> để kiểm lại. Trong lúc chưa chuyển xong, chỗ đọc quan trọng (danh sách sao lưu, hoàn tác nạp) vẫn đọc cả đường cũ.
/// </summary>
public static class ThuMucDuLieu
{
    public const string HeThong = "he-thong", SaoLuu = "sao-luu", DoiChieu = "doi-chieu", In = "in", Logs = "logs", Nap = "nap", NapGoc = "nap-goc";
    /// <summary>Tên thư mục cũ (trước 1.424) — chỉ dùng để chuyển / đọc dự phòng.</summary>
    public const string SaoLuuCu = "SaoLuu", DoiChieuCu = "dcx-backup", InChungTuCu = "in-chung-tu";
    public const string NhatKy = "chuyen-thu-muc.log";

    public static string HeThongDir(string dataDir) => Path.Combine(dataDir, HeThong);
    public static string HeThongFile(string dataDir, string name) => Path.Combine(dataDir, HeThong, name);
    public static string SaoLuuDir(string dataDir) => Path.Combine(dataDir, SaoLuu);
    public static string SaoLuuCuDir(string dataDir) => Path.Combine(dataDir, SaoLuuCu);
    public static string DoiChieuDir(string dataDir) => Path.Combine(dataDir, SaoLuu, DoiChieu);
    public static string InBangDir(string dataDir) => Path.Combine(dataDir, In, "bang");
    public static string InChungTuDir(string dataDir) => Path.Combine(dataDir, In, "chung-tu");
    public static string NapDir(string dataDir) => Path.Combine(dataDir, Nap);
    /// <summary>1.436: file Excel gốc của mọi lần nạp (máy chủ / máy đơn: kho chung; máy con: «cho/» = chờ gửi lên máy chủ).</summary>
    public static string NapGocDir(string dataDir) => Path.Combine(dataDir, NapGoc);

    /// <summary>File riêng máy chuyển vào he-thong/.</summary>
    public static readonly string[] FileHeThong = { "hieu-nang.db", "tro-ly-state.json", "email-lich-xuat-dem.json", "TaiKhoan-AppsScript.gs" };

    /// <summary>
    /// Chuyển file cũ ở gốc thư mục dữ liệu sang thư mục theo loại. Chạy mỗi lần mở (nhanh: chỉ kiểm vài đường dẫn); lỗi không chặn mở app.
    /// Trả về số mục đã chuyển.
    /// </summary>
    public static int ChuyenFileCu(string dataDir)
    {
        var log = new StringBuilder(); var n = 0;
        try
        {
            if (!Directory.Exists(dataDir)) return 0;
            // 1) file riêng máy (SQLite kèm -wal / -shm)
            foreach (var f in FileHeThong)
            {
                var src = Path.Combine(dataDir, f);
                if (!File.Exists(src)) continue;
                var dst = HeThongFile(dataDir, f);
                if (f.EndsWith(".db", StringComparison.OrdinalIgnoreCase))
                {
                    // database đang mở (cửa sổ khác) thì không chuyển — chuyển db thiếu file WAL là mất số liệu gần nhất
                    if (!MoveFile(src, dst, log, out var dstUsed)) continue;
                    n++;
                    foreach (var side in new[] { "-wal", "-shm" })
                        if (File.Exists(src + side)) MoveFile(src + side, dstUsed + side, log, out _, exact: true);
                }
                else if (MoveFile(src, dst, log, out _)) n++;
            }
            // 2) sao lưu database
            n += MoveDir(SaoLuuCuDir(dataDir), SaoLuuDir(dataDir), log);
            foreach (var f in SafeFiles(dataDir, "truoc-chuan-hoa_*.db"))
                if (MoveFile(f, Path.Combine(SaoLuuDir(dataDir), Path.GetFileName(f)), log, out _)) n++;
            // 3) sao lưu Đối chiếu
            n += MoveDir(Path.Combine(dataDir, DoiChieuCu), DoiChieuDir(dataDir), log);
            // 4) trang in tạm
            n += MoveDir(Path.Combine(dataDir, InChungTuCu), InChungTuDir(dataDir), log);
            var inDir = Path.Combine(dataDir, In);
            foreach (var f in SafeFiles(inDir, "*"))
                if (MoveFile(f, Path.Combine(InBangDir(dataDir), Path.GetFileName(f)), log, out _)) n++;
            // 5) bản hoàn tác nạp file: tên thư mục mã → ngày giờ
            n += DoiTenNap(NapDir(dataDir), log);
        }
        catch (Exception e) { log.AppendLine($"  Lỗi: {e.Message}"); }
        if (log.Length > 0)
            try
            {
                var dir = Path.Combine(dataDir, Logs); Directory.CreateDirectory(dir);
                File.AppendAllText(Path.Combine(dir, NhatKy), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} — sắp xếp thư mục dữ liệu ({n} mục)\n{log}\n", new UTF8Encoding(false));
            }
            catch { /* ghi nhật ký không được: bỏ qua */ }
        return n;
    }

    private static IEnumerable<string> SafeFiles(string dir, string pattern)
    {
        try { return Directory.Exists(dir) ? Directory.GetFiles(dir, pattern) : Array.Empty<string>(); }
        catch { return Array.Empty<string>(); }
    }

    /// <summary>Tên chưa dùng: trùng tên → «tên.cu-yyyyMMdd-HHmmss[-k].đuôi» (không bao giờ ghi đè).</summary>
    internal static string FreeName(string dst)
    {
        if (!File.Exists(dst) && !Directory.Exists(dst)) return dst;
        var dir = Path.GetDirectoryName(dst)!; var ext = Path.GetExtension(dst); var stem = Path.GetFileNameWithoutExtension(dst);
        var tag = DateTime.Now.ToString("yyyyMMdd-HHmmss", CultureInfo.InvariantCulture);
        for (var k = 0; ; k++)
        {
            var p = Path.Combine(dir, $"{stem}.cu-{tag}{(k == 0 ? "" : "-" + k)}{ext}");
            if (!File.Exists(p) && !Directory.Exists(p)) return p;
        }
    }

    /// <summary>Chuyển 1 file, không ghi đè. exact = phải đúng tên đích (file -wal / -shm đi theo db), đích đã có thì bỏ qua.</summary>
    private static bool MoveFile(string src, string dst, StringBuilder log, out string used, bool exact = false)
    {
        used = dst;
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
            if (exact && File.Exists(dst)) { log.AppendLine($"  Giữ nguyên (đích đã có): {src}"); return false; }
            used = FreeName(dst);
            File.Move(src, used, false);
            log.AppendLine($"  {src} → {used}");
            return true;
        }
        catch (Exception e) { log.AppendLine($"  Chưa chuyển được (thử lại lần mở sau): {src} — {e.Message}"); return false; }
    }

    /// <summary>Chuyển cả thư mục: đích chưa có → đổi tên 1 lần; đích đã có → chuyển từng file (không ghi đè), thư mục cũ rỗng thì xóa.</summary>
    private static int MoveDir(string src, string dst, StringBuilder log)
    {
        if (!Directory.Exists(src) || Same(src, dst)) return 0;
        try
        {
            if (!Directory.Exists(dst))
            {
                Directory.CreateDirectory(Path.GetDirectoryName(dst)!);
                Directory.Move(src, dst);
                log.AppendLine($"  {src}\\ → {dst}\\");
                return 1;
            }
        }
        catch (Exception e) { log.AppendLine($"  Đổi tên thư mục không được, chuyển từng file: {src} — {e.Message}"); }
        var n = 0;
        try
        {
            foreach (var f in Directory.GetFiles(src, "*", SearchOption.AllDirectories))
            {
                var rel = Path.GetRelativePath(src, f);
                if (MoveFile(f, Path.Combine(dst, rel), log, out _)) n++;
            }
            DeleteEmpty(src);
        }
        catch (Exception e) { log.AppendLine($"  Lỗi khi chuyển {src}: {e.Message}"); }
        return n;
    }

    private static void DeleteEmpty(string dir)
    {
        try
        {
            foreach (var d in Directory.GetDirectories(dir)) DeleteEmpty(d);
            if (Directory.GetFileSystemEntries(dir).Length == 0) Directory.Delete(dir);
        }
        catch { /* còn file / đang mở: để nguyên */ }
    }

    private static bool Same(string a, string b) =>
        string.Equals(Path.GetFullPath(a).TrimEnd('\\', '/'), Path.GetFullPath(b).TrimEnd('\\', '/'), StringComparison.Ordinal);

    // ---- nạp file: tên thư mục hoàn tác ----
    private static readonly Regex NapId = new(@"^n(\d{4})(\d{2})(\d{2})(\d{2})(\d{2})(\d{2})([A-Za-z0-9_.-]*)$", RegexOptions.Compiled);

    /// <summary>Mã đợt nạp «n20261201085826o42» → tên thư mục «2026-12-01_08-58-26_o42» (một-một, đọc ngược được). Mã khác dạng → null.</summary>
    public static string? NapFolderName(string id)
    {
        var m = NapId.Match(id ?? "");
        if (!m.Success) return null;
        var g = m.Groups;
        return $"{g[1].Value}-{g[2].Value}-{g[3].Value}_{g[4].Value}-{g[5].Value}-{g[6].Value}" + (g[7].Value.Length > 0 ? "_" + g[7].Value : "");
    }

    private static int DoiTenNap(string root, StringBuilder log)
    {
        var n = 0;
        if (!Directory.Exists(root)) return 0;
        foreach (var mod in Directory.GetDirectories(root))
            foreach (var d in Directory.GetDirectories(mod))
            {
                var name = Path.GetFileName(d);
                if (NapFolderName(name) is not { } neu) continue;
                var dst = Path.Combine(mod, neu);
                try
                {
                    if (Directory.Exists(dst)) { log.AppendLine($"  Giữ nguyên (đích đã có): {d}"); continue; }
                    Directory.Move(d, dst);
                    log.AppendLine($"  {d}\\ → {neu}\\");
                    n++;
                }
                catch (Exception e) { log.AppendLine($"  Chưa đổi tên được: {d} — {e.Message}"); }
            }
        return n;
    }
}
