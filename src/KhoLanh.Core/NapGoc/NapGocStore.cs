using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Serialization;
using System.Text.RegularExpressions;

namespace KhoLanh.Core.NapGoc;

/// <summary>1 lần nạp file Excel (dòng nhật ký «File đã nạp»).</summary>
public sealed class GocEntry
{
    /// <summary>Đã lưu trên máy chủ.</summary>
    public const string Co = "co";
    /// <summary>Chờ gửi lên máy chủ (máy nạp đang mất nối) — chỉ có trên máy đã nạp.</summary>
    public const string Cho = "cho";
    /// <summary>File đã xóa (quá hạn giữ / vượt dung lượng / Quản trị xóa) — dòng nhật ký vẫn giữ.</summary>
    public const string Xoa = "xoa";
    /// <summary>File quá lớn, không lưu (chỉ ghi nhật ký).</summary>
    public const string Lon = "lon";

    [JsonPropertyName("id")] public string Id { get; set; } = "";
    /// <summary>Lúc nạp (ISO UTC).</summary>
    [JsonPropertyName("time")] public string Time { get; set; } = "";
    /// <summary>Database của module nạp vào (vd ton-kho-an-an).</summary>
    [JsonPropertyName("db")] public string Db { get; set; } = "";
    /// <summary>Tên chỗ nạp hiển thị (vd «Tồn kho An An»).</summary>
    [JsonPropertyName("ten")] public string Ten { get; set; } = "";
    /// <summary>Mục quyền cần có để xem / tải file (vd m1); trống = chỉ Quản trị.</summary>
    [JsonPropertyName("perm")] public string Perm { get; set; } = "";
    [JsonPropertyName("file")] public string File { get; set; } = "";
    [JsonPropertyName("size")] public long Size { get; set; }
    [JsonPropertyName("sha")] public string Sha { get; set; } = "";
    [JsonPropertyName("user")] public string User { get; set; } = "";
    [JsonPropertyName("host")] public string Host { get; set; } = "";
    [JsonPropertyName("st")] public string St { get; set; } = Co;
    /// <summary>Lúc file bị xóa (ISO UTC) + lý do.</summary>
    [JsonPropertyName("xoaLuc")] public string XoaLuc { get; set; } = "";
    [JsonPropertyName("xoaVi")] public string XoaVi { get; set; } = "";

    [JsonIgnore] public bool HasFile => St is Co or Cho;
    [JsonIgnore] public string StLabel => St switch { Co => "Đã lưu", Cho => "Chờ gửi máy chủ", Lon => "Quá lớn, không lưu", _ => "Đã xóa file" };
    [JsonIgnore] public DateTime When => DateTime.TryParse(Time, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : DateTime.MinValue;

    public GocEntry Clone() => (GocEntry)MemberwiseClone();
}

/// <summary>Cài đặt giữ file gốc (chung, lưu ở máy chủ).</summary>
public sealed class GocCaiDat
{
    /// <summary>Người dùng chọn 45 ngày (16/12/2026); 2 GB theo đề xuất.</summary>
    public const int NgayMacDinh = 45, GbMacDinh = 2;
    public static readonly int[] NgayChon = { 15, 30, 45, 60, 90, 180 };
    public static readonly int[] GbChon = { 1, 2, 5, 10, 20 };
    [JsonPropertyName("ngay")] public int Ngay { get; set; } = NgayMacDinh;
    [JsonPropertyName("gb")] public int Gb { get; set; } = GbMacDinh;
    [JsonIgnore] public long MaxBytes => Math.Max(1, Gb) * 1024L * 1024 * 1024;
    public GocCaiDat Valid() => new() { Ngay = Ngay is >= 1 and <= 3650 ? Ngay : NgayMacDinh, Gb = Gb is >= 1 and <= 1000 ? Gb : GbMacDinh };
}

/// <summary>
/// 1.436: kho file Excel gốc của MỌI lần nạp — thư mục «nap-goc/» cạnh database của máy giữ dữ liệu chung (máy chủ chính, hoặc máy đơn):
/// <code>
///  nap-goc/tep/&lt;sha256&gt;   nội dung file (cùng nội dung nạp nhiều lần chỉ lưu 1 bản)
///  nap-goc/nhat-ky.json      nhật ký mọi lần nạp (giữ tối đa <see cref="MaxLog"/> dòng — dòng của file đã xóa vẫn giữ)
///  nap-goc/cai-dat.json      hạn giữ (ngày) + dung lượng tối đa (GB)
///  nap-goc/cho/              (máy con) file chờ gửi lên máy chủ khi đang mất nối
/// </code>
/// File không đi theo đồng bộ dữ liệu module (máy khác chỉ tải khi bấm «Tải file gốc»).
/// </summary>
public sealed class NapGocStore
{
    public const int MaxLog = 5000;
    private static readonly JsonSerializerOptions Opt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping, WriteIndented = false };
    private static readonly object Gate = new();

    public string Root { get; }
    public NapGocStore(string root) { Root = root; }
    /// <summary>Chỉ dùng khi kiểm thử: dung lượng tối đa tính bằng byte thay cho số GB đã cài.</summary>
    public long? MaxBytesOverride { get; set; }

    private string TepDir => Path.Combine(Root, "tep");
    private string LogPath => Path.Combine(Root, "nhat-ky.json");
    private string CfgPath => Path.Combine(Root, "cai-dat.json");
    public static bool ValidSha(string? sha) => sha is not null && Regex.IsMatch(sha, "^[0-9a-f]{64}$");
    public string TepPath(string sha) => ValidSha(sha) ? Path.Combine(TepDir, sha) : throw new Services.BusinessException("Mã file không hợp lệ.");

    // ------------------------------------------------------------------ nhật ký

    public List<GocEntry> Entries()
    {
        lock (Gate) return ReadLog();
    }

    private List<GocEntry> ReadLog()
    {
        try { return File.Exists(LogPath) ? JsonSerializer.Deserialize<List<GocEntry>>(File.ReadAllText(LogPath), Opt) ?? new() : new(); }
        catch { return new(); }
    }

    private void WriteLog(List<GocEntry> log)
    {
        Directory.CreateDirectory(Root);
        if (log.Count > MaxLog) log = log.OrderBy(x => x.Time, StringComparer.Ordinal).Skip(log.Count - MaxLog).ToList();
        AtomicWrite(LogPath, System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(log, Opt)));
    }

    private static void Upsert(List<GocEntry> log, GocEntry e)
    {
        var i = log.FindIndex(x => x.Id == e.Id);
        if (i >= 0) log[i] = e; else log.Add(e);
    }

    // ------------------------------------------------------------------ cài đặt

    public GocCaiDat CaiDat()
    {
        lock (Gate)
        {
            try { return File.Exists(CfgPath) ? (JsonSerializer.Deserialize<GocCaiDat>(File.ReadAllText(CfgPath), Opt) ?? new()).Valid() : new(); }
            catch { return new(); }
        }
    }

    public void LuuCaiDat(GocCaiDat c)
    {
        lock (Gate) { Directory.CreateDirectory(Root); AtomicWrite(CfgPath, System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(c.Valid(), Opt))); }
        Purge();
    }

    // ------------------------------------------------------------------ file

    /// <summary>Lưu 1 lần nạp: file (nếu có) + dòng nhật ký «Đã lưu». Cùng nội dung đã có → chỉ làm mới ngày giữ.</summary>
    public GocEntry Put(GocEntry e, byte[]? bytes, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        e = e.Clone();
        lock (Gate)
        {
            if (bytes is not null)
            {
                if (!ValidSha(e.Sha)) throw new Services.BusinessException("Mã file không hợp lệ.");
                Directory.CreateDirectory(TepDir);
                var p = TepPath(e.Sha);
                if (!File.Exists(p) || new FileInfo(p).Length != bytes.LongLength) AtomicWrite(p, bytes);
                File.SetLastWriteTimeUtc(p, now);   // hạn giữ tính từ lần nạp gần nhất của nội dung này
                e.St = GocEntry.Co;
            }
            var log = ReadLog(); Upsert(log, e); WriteLog(log);
        }
        Purge(now);
        lock (Gate) return ReadLog().FirstOrDefault(x => x.Id == e.Id) ?? e;
    }

    public byte[] Read(string sha)
    {
        var p = TepPath(sha);
        lock (Gate)
            return File.Exists(p) ? File.ReadAllBytes(p) : throw new Services.BusinessException("File gốc này không còn trên máy chủ (đã quá hạn giữ hoặc đã bị xóa).");
    }

    public bool Has(string sha) => ValidSha(sha) && File.Exists(Path.Combine(TepDir, sha));

    /// <summary>Quản trị xóa file của 1 lần nạp (file dùng chung với lần nạp khác cùng nội dung thì các dòng đó cũng thành «Đã xóa file»).</summary>
    public void Delete(string id, string user, DateTime? nowUtc = null)
    {
        lock (Gate)
        {
            var log = ReadLog();
            var e = log.FirstOrDefault(x => x.Id == id) ?? throw new Services.BusinessException("Không tìm thấy lần nạp này.");
            if (ValidSha(e.Sha)) TryDelete(Path.Combine(TepDir, e.Sha));
            MarkGone(log, "Quản trị xóa (" + user + ")", nowUtc ?? DateTime.UtcNow);
            WriteLog(log);
        }
    }

    /// <summary>Tổng dung lượng file đang giữ + số file.</summary>
    public (long Bytes, int Files) Usage()
    {
        lock (Gate)
        {
            if (!Directory.Exists(TepDir)) return (0, 0);
            var fs = new DirectoryInfo(TepDir).GetFiles();
            return (fs.Sum(f => f.Length), fs.Length);
        }
    }

    /// <summary>
    /// Dọn theo hạn giữ: xóa file nạp gần nhất quá <see cref="GocCaiDat.Ngay"/> ngày, rồi vượt dung lượng thì xóa file cũ nhất trước.
    /// Dòng nhật ký của file đã xóa đổi thành «Đã xóa file» (không xóa dòng). Trả số file đã xóa.
    /// </summary>
    public int Purge(DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var cfg = CaiDat();
        lock (Gate)
        {
            var n = 0;
            if (Directory.Exists(TepDir))
            {
                var files = new DirectoryInfo(TepDir).GetFiles().Where(f => !f.Name.EndsWith(".tmp", StringComparison.Ordinal)).OrderBy(f => f.LastWriteTimeUtc).ToList();
                var lim = now.AddDays(-cfg.Ngay);
                foreach (var f in files.Where(f => f.LastWriteTimeUtc < lim).ToList()) { if (TryDelete(f.FullName)) n++; files.Remove(f); }
                var total = files.Sum(f => f.Length);
                foreach (var f in files.ToList())
                {
                    if (total <= (MaxBytesOverride ?? cfg.MaxBytes)) break;
                    if (TryDelete(f.FullName)) { n++; total -= f.Length; }
                }
            }
            var log = ReadLog();
            if (MarkGone(log, $"Quá hạn giữ {cfg.Ngay} ngày / dung lượng {cfg.Gb} GB", now)) WriteLog(log);
            return n;
        }
    }

    /// <summary>Dòng «Đã lưu» mà file không còn → «Đã xóa file».</summary>
    private bool MarkGone(List<GocEntry> log, string why, DateTime now)
    {
        var changed = false;
        foreach (var e in log.Where(x => x.St == GocEntry.Co))
            if (!ValidSha(e.Sha) || !File.Exists(Path.Combine(TepDir, e.Sha)))
            { e.St = GocEntry.Xoa; e.XoaLuc = now.ToString("yyyy-MM-dd'T'HH:mm:ss'Z'", CultureInfo.InvariantCulture); e.XoaVi = why; changed = true; }
        return changed;
    }

    private static bool TryDelete(string p) { try { if (File.Exists(p)) File.Delete(p); return true; } catch { return false; } }

    internal static void AtomicWrite(string path, byte[] data)
    {
        var tmp = path + "." + Guid.NewGuid().ToString("N")[..8] + ".tmp";
        using (var fs = new FileStream(tmp, FileMode.Create, FileAccess.Write, FileShare.None)) { fs.Write(data); fs.Flush(true); }
        File.Move(tmp, path, overwrite: true);
    }
}
