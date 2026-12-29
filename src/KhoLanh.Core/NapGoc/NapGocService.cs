using System.Globalization;
using System.Text.Encodings.Web;
using System.Text.Json;
using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.NapGoc;

/// <summary>
/// 1.436: giữ file Excel gốc của mọi lần nạp (người dùng duyệt đề xuất 16/12/2026: lưu chung trên máy chủ, giữ 45 ngày, tối đa 2 GB).
///  • Máy giữ dữ liệu chung (máy đơn / máy đang làm máy chủ) lưu thẳng vào <see cref="NapGocStore"/>.
///  • Máy con gửi file lên máy chủ qua lệnh LAN «goc» (<see cref="LanService.CallGoc"/>); mất nối → để ở «nap-goc/cho/», gửi lại khi nối được
///    (<see cref="GuiCho"/> chạy mỗi 2 phút).
///  • Xem / tải: máy chủ lọc theo quyền của tài khoản (mục quyền của module nạp); Quản trị xem hết, đổi hạn giữ, xóa file.
/// Lưu file KHÔNG BAO GIỜ chặn việc nạp: lỗi chỉ ghi vào logs/nap-goc.log.
/// </summary>
public sealed class NapGocService
{
    /// <summary>Lớn hơn thì không lưu file (đường hầm Cloudflare nhận tối đa 100 MB / yêu cầu).</summary>
    public const long MaxFile = 50L * 1024 * 1024;
    private static readonly JsonSerializerOptions Opt = new() { Encoder = JavaScriptEncoder.UnsafeRelaxedJsonEscaping };

    /// <summary>Dịch vụ của app đang chạy — các chỗ nạp gọi <see cref="Luu"/> (test không đặt thì bỏ qua).</summary>
    public static NapGocService? Current { get; set; }

    private readonly Session _session;
    private readonly Func<LanService?> _lan;
    private readonly string _dataDir;
    public NapGocStore Store { get; }

    /// <summary>Test: gọi thẳng máy chủ giả (thay cho LAN). Trả null = không nối được.</summary>
    public Func<JsonObject, JsonObject?>? Remote { get; set; }
    /// <summary>Test: coi máy này là máy giữ dữ liệu chung hay không (null = theo LAN).</summary>
    public bool? LocalOverride { get; set; }
    /// <summary>Lần lưu nền gần nhất (test chờ).</summary>
    public Task Last { get; private set; } = Task.CompletedTask;

    public NapGocService(string dataDir, Session session, Func<LanService?> lan)
    {
        _dataDir = dataDir; _session = session; _lan = lan;
        Store = new NapGocStore(Data.ThuMucDuLieu.NapGocDir(dataDir));
    }

    private string ChoDir => Path.Combine(Store.Root, "cho");
    public bool IsLocal => LocalOverride ?? (_lan() is not { } l || l.GocLocal);

    // ================================================================== ghi khi nạp

    /// <summary>
    /// Gọi SAU KHI nạp file thành công: chép file gốc (đọc ngay để file đổi sau đó không ảnh hưởng), lưu / gửi máy chủ ở nền.
    /// <paramref name="db"/> = database của module, <paramref name="ten"/> = tên chỗ nạp hiển thị, <paramref name="perm"/> = mục quyền xem module.
    /// </summary>
    public static void Luu(string? path, string db, string ten, string perm)
    {
        if (Current is not { } s || string.IsNullOrEmpty(path)) return;
        try
        {
            if (!File.Exists(path)) return;
            var len = new FileInfo(path).Length;
            var bytes = len <= MaxFile ? File.ReadAllBytes(path) : null;
            var name = Path.GetFileName(path);
            var user = s._session.Username;
            s.Last = Task.Run(() =>
            {
                try { s.Save(bytes, name, len, db, ten, perm, user); }
                catch (Exception e) { s.LogErr("Lưu file gốc " + name, e); }
            });
        }
        catch (Exception e) { s.LogErr("Đọc file gốc " + path, e); }
    }

    /// <summary>Lưu 1 lần nạp (đồng bộ). <paramref name="bytes"/> null = file quá lớn, chỉ ghi nhật ký.</summary>
    public GocEntry Save(byte[]? bytes, string fileName, long size, string db, string ten, string perm, string? user = null, DateTime? nowUtc = null)
    {
        var now = nowUtc ?? DateTime.UtcNow;
        var e = new GocEntry
        {
            Id = TonKho.NapExcel.NewId(now.ToLocalTime()), Time = Iso(now), Db = db, Ten = ten, Perm = perm, File = fileName, Size = size,
            Sha = bytes is null ? "" : TonKho.NapExcel.Sha256(bytes), User = user ?? _session.Username, Host = Environment.MachineName,
            St = bytes is null ? GocEntry.Lon : GocEntry.Co,
        };
        if (IsLocal) return Store.Put(e, bytes, now);
        try { return Upload(e, bytes); }
        catch (Exception ex) when (ex is LanUnreachableException or BusinessException or IOException or TimeoutException)
        {
            SaveCho(e, bytes);
            e.St = GocEntry.Cho;
            return e;
        }
    }

    private GocEntry Upload(GocEntry e, byte[]? bytes)
    {
        var req = new JsonObject { ["a"] = "gui", ["e"] = JsonSerializer.SerializeToNode(e, Opt) };
        if (bytes is not null) req["b"] = Convert.ToBase64String(bytes);
        var r = Call(req, TimeSpan.FromMinutes(5));
        return r["e"].Deserialize<GocEntry>(Opt) ?? e;
    }

    private void SaveCho(GocEntry e, byte[]? bytes)
    {
        Directory.CreateDirectory(ChoDir);
        if (bytes is not null) NapGocStore.AtomicWrite(Path.Combine(ChoDir, e.Id + ".bin"), bytes);
        NapGocStore.AtomicWrite(Path.Combine(ChoDir, e.Id + ".json"), System.Text.Encoding.UTF8.GetBytes(JsonSerializer.Serialize(e, Opt)));
    }

    /// <summary>Các lần nạp trên máy này đang chờ gửi lên máy chủ.</summary>
    public List<GocEntry> ChoList()
    {
        var o = new List<GocEntry>();
        if (!Directory.Exists(ChoDir)) return o;
        foreach (var f in Directory.GetFiles(ChoDir, "*.json"))
        {
            try { if (JsonSerializer.Deserialize<GocEntry>(File.ReadAllText(f), Opt) is { } e) { e.St = GocEntry.Cho; o.Add(e); } }
            catch { /* hỏng thì bỏ qua */ }
        }
        return o;
    }

    /// <summary>Gửi các file đang chờ lên máy chủ (máy con vừa nối lại). Máy đang giữ dữ liệu chung thì nhận luôn vào kho. Trả số file đã gửi.</summary>
    public int GuiCho()
    {
        var n = 0;
        var cfg = new GocCaiDat();
        foreach (var e in ChoList().OrderBy(x => x.Time, StringComparer.Ordinal))
        {
            var bin = Path.Combine(ChoDir, e.Id + ".bin"); var js = Path.Combine(ChoDir, e.Id + ".json");
            byte[]? bytes = File.Exists(bin) ? File.ReadAllBytes(bin) : null;
            var lon = bytes is null;
            e.St = lon ? GocEntry.Lon : GocEntry.Co;
            // chờ quá hạn giữ mặc định thì thôi gửi (máy chủ cũng sẽ xóa ngay)
            if (e.When < DateTime.UtcNow.AddDays(-cfg.Ngay * 2)) { TryDel(bin); TryDel(js); continue; }
            try
            {
                if (IsLocal) Store.Put(e, bytes, e.When); else Upload(e, bytes);
                TryDel(bin); TryDel(js); n++;
            }
            catch (Exception ex) when (ex is LanUnreachableException or IOException or TimeoutException) { break; }
            catch (BusinessException ex) { LogErr("Máy chủ không nhận file gốc " + e.File, ex); TryDel(bin); TryDel(js); }   // máy chủ từ chối hẳn (quyền / file hỏng) → bỏ, không chặn các file sau
        }
        return n;
    }

    private DateTime _lastPurge = DateTime.MinValue;
    private Timer? _timer;

    /// <summary>Việc nền mỗi 2 phút: gửi file chờ; máy giữ dữ liệu chung dọn theo hạn giữ (6 giờ / lần).</summary>
    public void Tick()
    {
        try
        {
            if (Directory.Exists(ChoDir) && Directory.EnumerateFiles(ChoDir, "*.json").Any()) GuiCho();
            if (IsLocal && DateTime.UtcNow - _lastPurge > TimeSpan.FromHours(6)) { _lastPurge = DateTime.UtcNow; Store.Purge(); }
        }
        catch (Exception e) { LogErr("Việc nền file gốc", e); }
    }

    public void StartTimer() => _timer ??= new Timer(_ => Tick(), null, TimeSpan.FromSeconds(45), TimeSpan.FromMinutes(2));

    // ================================================================== xem / tải / quản trị

    /// <summary>Nhật ký các lần nạp tài khoản đang đăng nhập được xem (mới nhất trước), kèm các lần chờ gửi của máy này.</summary>
    public List<GocEntry> List(string? db = null)
    {
        _session.RequireLogin();
        List<GocEntry> list;
        if (IsLocal) list = Store.Entries().Where(e => CanSee(_session.CurrentUser!, e)).ToList();
        else
        {
            var r = Call(new JsonObject { ["a"] = "ds", ["db"] = db ?? "" }, TimeSpan.FromSeconds(30));
            list = r["items"].Deserialize<List<GocEntry>>(Opt) ?? new();
        }
        var cho = ChoList().Where(e => !list.Any(x => x.Id == e.Id));
        return list.Concat(cho).Where(e => db is null || e.Db == db).OrderByDescending(e => e.Time, StringComparer.Ordinal).ToList();
    }

    /// <summary>Lần nạp ứng với 1 dòng «Lịch sử nạp» cũ (cùng module + cùng nội dung file), gần lúc nạp nhất.</summary>
    public static GocEntry? Match(List<GocEntry> list, string db, string sha, string? timeIso = null) =>
        list.Where(e => e.Db == db && e.Sha.Length > 0 && e.Sha == sha)
            .OrderBy(e => timeIso is null ? 0 : Math.Abs((e.When - (DateTime.TryParse(timeIso, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var t) ? t : e.When)).TotalSeconds))
            .ThenByDescending(e => e.HasFile)
            .FirstOrDefault();

    /// <summary>Nội dung file gốc của 1 lần nạp.</summary>
    public byte[] Lay(GocEntry e)
    {
        _session.RequireLogin();
        var cho = Path.Combine(ChoDir, e.Id + ".bin");
        if (File.Exists(cho)) return File.ReadAllBytes(cho);
        if (!e.HasFile || e.Sha.Length == 0) throw new BusinessException(e.St == GocEntry.Lon ? "File này lớn hơn 50 MB nên không được lưu." : "File gốc của lần nạp này đã bị xóa (quá hạn giữ hoặc Quản trị xóa).");
        if (IsLocal)
        {
            var own = Store.Entries().FirstOrDefault(x => x.Id == e.Id) ?? throw new BusinessException("Không tìm thấy lần nạp này.");
            if (!CanSee(_session.CurrentUser!, own)) throw new BusinessException("Tài khoản không có quyền xem file của " + own.Ten + ".");
            return Store.Read(own.Sha);
        }
        var r = Call(new JsonObject { ["a"] = "lay", ["id"] = e.Id }, TimeSpan.FromMinutes(5));
        return Convert.FromBase64String(r["b"]?.ToString() ?? "");
    }

    public void Xoa(GocEntry e)
    {
        _session.Require(Perm.XoaGoc);
        if (!CanSee(_session.CurrentUser!, e)) throw new BusinessException("Tài khoản không có quyền với file của " + e.Ten + ".");
        if (e.St == GocEntry.Cho) { TryDel(Path.Combine(ChoDir, e.Id + ".bin")); TryDel(Path.Combine(ChoDir, e.Id + ".json")); return; }
        if (IsLocal) Store.Delete(e.Id, _session.Username);
        else Call(new JsonObject { ["a"] = "xoa", ["id"] = e.Id }, TimeSpan.FromSeconds(30));
    }

    /// <summary>Hạn giữ + dung lượng đang dùng (của máy chủ).</summary>
    public (GocCaiDat Cfg, long Bytes, int Files) CaiDat()
    {
        _session.RequireLogin();
        if (IsLocal) { var (b, f) = Store.Usage(); return (Store.CaiDat(), b, f); }
        var r = Call(new JsonObject { ["a"] = "cd" }, TimeSpan.FromSeconds(30));
        return (r["cfg"].Deserialize<GocCaiDat>(Opt) ?? new(), r["bytes"]?.GetValue<long>() ?? 0, r["files"]?.GetValue<int>() ?? 0);
    }

    public void LuuCaiDat(GocCaiDat c)
    {
        _session.Require(Perm.XoaGoc);
        if (IsLocal) Store.LuuCaiDat(c);
        else Call(new JsonObject { ["a"] = "cd", ["cfg"] = JsonSerializer.SerializeToNode(c.Valid(), Opt) }, TimeSpan.FromSeconds(30));
    }

    // ================================================================== phía máy chủ

    public static bool CanSee(User u, GocEntry e) =>
        u.IsActive && (Roles.IsAdmin(u.Role) || (e.Perm.Length > 0 && Perm.Has(u, e.Perm)));

    /// <summary>Xử lý lệnh LAN «goc» của máy con (máy này đang giữ dữ liệu chung). <paramref name="u"/> = tài khoản đã kiểm ở máy chủ.</summary>
    public JsonObject Handle(JsonObject req, User u)
    {
        var a = req["a"]?.ToString() ?? "";
        switch (a)
        {
            case "gui":
            {
                var e = req["e"].Deserialize<GocEntry>(Opt) ?? throw new BusinessException("Thiếu thông tin lần nạp.");
                if (!CanSee(u, e)) throw new BusinessException($"Tài khoản \"{u.Username}\" không có quyền với {e.Ten}.");
                e.User = u.Username;   // máy chủ ghi đúng tài khoản đã gửi
                byte[]? bytes = req["b"] is { } b ? Convert.FromBase64String(b.ToString()) : null;
                if (bytes is not null)
                {
                    if (bytes.LongLength > MaxFile) { bytes = null; e.St = GocEntry.Lon; }
                    else if (TonKho.NapExcel.Sha256(bytes) != e.Sha) throw new BusinessException("File gốc gửi lên bị hỏng (sai mã kiểm tra).");
                    else e.Size = bytes.LongLength;
                }
                else if (e.St != GocEntry.Lon) e.St = GocEntry.Lon;
                var saved = Store.Put(e, bytes, e.When == DateTime.MinValue ? null : Min(e.When, DateTime.UtcNow));
                return Ok(new JsonObject { ["e"] = JsonSerializer.SerializeToNode(saved, Opt) });
            }
            case "ds":
            {
                var db = req["db"]?.ToString() ?? "";
                var items = Store.Entries().Where(e => CanSee(u, e) && (db.Length == 0 || e.Db == db)).ToList();
                return Ok(new JsonObject { ["items"] = JsonSerializer.SerializeToNode(items, Opt) });
            }
            case "lay":
            {
                var e = Store.Entries().FirstOrDefault(x => x.Id == req["id"]?.ToString()) ?? throw new BusinessException("Không tìm thấy lần nạp này trên máy chủ.");
                if (!CanSee(u, e)) throw new BusinessException($"Tài khoản \"{u.Username}\" không có quyền xem file của {e.Ten}.");
                if (!e.HasFile) throw new BusinessException("File gốc của lần nạp này đã bị xóa (quá hạn giữ hoặc Quản trị xóa).");
                return Ok(new JsonObject { ["b"] = Convert.ToBase64String(Store.Read(e.Sha)) });
            }
            case "xoa":
                if (!Perm.Has(u, Perm.XoaGoc, Perm.Edit)) throw new BusinessException("Tài khoản chưa được cấp quyền xóa file gốc.");
                if (Store.Entries().FirstOrDefault(x => x.Id == req["id"]?.ToString()) is { } del && !CanSee(u, del)) throw new BusinessException($"Tài khoản \"{u.Username}\" không có quyền với file của {del.Ten}.");
                Store.Delete(req["id"]?.ToString() ?? "", u.Username);
                return Ok(new JsonObject());
            case "cd":
            {
                if (req["cfg"] is { } c)
                {
                    if (!Perm.Has(u, Perm.XoaGoc, Perm.Edit)) throw new BusinessException("Tài khoản chưa được cấp quyền đổi hạn giữ file gốc.");
                    Store.LuuCaiDat(c.Deserialize<GocCaiDat>(Opt) ?? new());
                }
                var (bytes, files) = Store.Usage();
                return Ok(new JsonObject { ["cfg"] = JsonSerializer.SerializeToNode(Store.CaiDat(), Opt), ["bytes"] = bytes, ["files"] = files });
            }
            default:
                throw new BusinessException("Lệnh file gốc không hỗ trợ: " + a);
        }
    }

    private static DateTime Min(DateTime a, DateTime b) => a < b ? a : b;
    private static JsonObject Ok(JsonObject o) { o["ok"] = true; return o; }

    private JsonObject Call(JsonObject req, TimeSpan timeout)
    {
        JsonObject? r;
        if (Remote is { } f) r = f(req) ?? throw new LanUnreachableException("Không nối được máy chủ.");
        else
        {
            var lan = _lan() ?? throw new LanUnreachableException("Chưa nối máy chủ.");
            r = lan.CallGoc(req, timeout);
        }
        if (r["ok"]?.GetValue<bool>() != true) throw new BusinessException(r["error"]?.ToString() ?? "Máy chủ báo lỗi.");
        return r;
    }

    private static string Iso(DateTime utc) => utc.ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);
    private static void TryDel(string p) { try { if (File.Exists(p)) File.Delete(p); } catch { } }

    private void LogErr(string what, Exception e)
    {
        try
        {
            var dir = Path.Combine(_dataDir, Data.ThuMucDuLieu.Logs); Directory.CreateDirectory(dir);
            File.AppendAllText(Path.Combine(dir, "nap-goc.log"), $"{DateTime.Now:yyyy-MM-dd HH:mm:ss} {what}: {e.Message}{Environment.NewLine}");
        }
        catch { /* ghi log không được thì thôi */ }
    }
}
