using System.Globalization;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.PhoneSync;

/// <summary>
/// 1.434 — ĐIỆN THOẠI NỐI THẲNG MÁY CHỦ (đường /dt trên cổng HTTP 127.0.0.1 mà cloudflared chuyển vào, vd https://kho.kcenter.xyz/dt).
/// Nói ĐÚNG ngôn ngữ lệnh của Code.gs (thân JSON { token, nguoiDung, action, … }, trả { ok, … } cùng dạng) để app điện thoại chỉ cần đổi nơi gửi.
/// <list type="bullet">
/// <item>Đọc tồn (tonKho, viTri, viTriBot, tonKhoGui, tonKhoM03, kiemKe, trangThai): dựng THẲNG từ dữ liệu đang chạy bằng chính hàm đẩy lên Sheet
/// (<see cref="PhoneSyncService.Build"/>), đổi sang dạng ô như Google Sheet trả (<see cref="SheetLike"/>) → số sống, không chờ lượt đẩy.</item>
/// <item>Tạo phiếu (taoPhieu): kiểm như Code.gs createPhieu_ rồi TRỪ TỒN NGAY (<see cref="PhoneSyncService.ApplyDirect"/>), chép phiếu lên Sheet
/// (lệnh <c>pc.themPhieu</c>, trạng thái «Đã xử lý») và đẩy sớm bảng vừa đổi để khi máy chủ tắt Google Sheet vẫn đúng.</item>
/// <item>Lệnh khác / tài khoản không có trên Sheet / máy chủ chưa sẵn sàng → <c>code: DT_SKIP</c>: điện thoại tự gửi lại qua Google Sheet.</item>
/// </list>
/// Đăng nhập: cùng tài khoản + mật khẩu như Code.gs (sha256 mật khẩu so cột tokenHash tab PhanQuyen đọc từ Sheet, nhớ 3 phút).
/// Cổng chỉ mở sau lần kéo phiếu Sheet đầu tiên của phiên chạy (phiếu tạo lúc máy chủ tắt luôn được trừ trước).
/// </summary>
public sealed class PhoneGateway
{
    public const string KeyOn = "dt_gateway_on", KeyMirror = "dt_mirror_queue", Path = "/dt";
    public const string Skip = "DT_SKIP";
    public static readonly string[] AllKho = { "M01", "M01VT", "M01VTB", "M02", "M03", "M08", "BC01", "BC02", "LX", "C3D", "SCAN", "QR", "KK" };
    public static readonly string[] Modules = { "M01", "M01VT", "M01VTB", "M02", "M03" };
    /// <summary>Lệnh đọc tồn → mã bảng đồng bộ (cũng là mã kho cần có trong quyền điện thoại).</summary>
    public static readonly Dictionary<string, string> ReadActions = new()
    {
        ["tonKho"] = "M01", ["viTri"] = "M01VT", ["viTriBot"] = "M01VTB", ["tonKhoGui"] = "M02", ["tonKhoM03"] = "M03", ["kiemKe"] = "KK",
    };

    private readonly AppServices _s;
    public PhoneGateway(AppServices s)
    {
        _s = s;
        ReadPq = async ct => (await _s.Phone.ReadTableAsync(PhoneAccounts.PqTab, ct)).Rows;
        try { _s.Modules.Written += (db, sheets) => { foreach (var t in PhoneSyncService.TablesOfWrite(db, sheets)) lock (_snaps) _dirty.Add(t); }; } catch { }
    }

    public Func<DateTime> Now { get; set; } = () => DateTime.Now;
    /// <summary>Đọc tab PhanQuyen (thử nghiệm thay được).</summary>
    public Func<CancellationToken, Task<List<Dictionary<string, JsonNode?>>>> ReadPq { get; set; }
    /// <summary>Chép phiếu lên Sheet (thử nghiệm thay được) — mặc định lệnh Code.gs pc.themPhieu.</summary>
    public Func<JsonObject, CancellationToken, Task>? Mirror { get; set; }
    /// <summary>Cổng đã sẵn sàng: đã kéo phiếu Sheet ít nhất 1 lần trong phiên (thử nghiệm đặt thẳng được).</summary>
    public Func<bool>? ReadyOverride { get; set; }
    /// <summary>Bảng dựng còn dùng được bao lâu khi không thấy ghi (ghi qua LAN từ máy con không báo ở đây).</summary>
    public TimeSpan MaxAge { get; set; } = TimeSpan.FromSeconds(20);

    /// <summary>Cho điện thoại nối thẳng máy này (mặc định bật).</summary>
    public bool On { get => _s.Settings.Get(KeyOn, "1") != "0"; set => _s.Settings.Set(KeyOn, value ? "1" : "0"); }
    /// <summary>Máy này đang mời điện thoại nối thẳng: bật + đang làm máy chủ + có đường hầm + có kết nối Google Sheet.</summary>
    public bool Active => On && _s.Lan.Serving && _s.Lan.PublicUrl.Length > 0 && _s.Phone.Enabled;
    public string PublicUrl => Active ? _s.Lan.PublicUrl + Path : "";
    public bool Ready => ReadyOverride?.Invoke() ?? _s.PhoneSync.LastPullOk > DateTime.MinValue;

    // ---- thống kê cho màn Đồng bộ điện thoại
    private int _requests, _direct;
    public int Requests => _requests;
    public int DirectSlips => _direct;
    public DateTime LastAt { get; private set; }
    public string LastUser { get; private set; } = "";
    public string LastMirrorError { get; private set; } = "";

    // ================================================================ vào / ra
    public async Task<string> HandleAsync(string body, string ip = "")
    {
        JsonObject res;
        try { res = await HandleAsync(JsonNode.Parse(body) as JsonObject ?? new JsonObject()).ConfigureAwait(false); }
        catch (JsonException) { res = new JsonObject { ["ok"] = false, ["error"] = "Yêu cầu không đúng định dạng." }; }
        catch (BusinessException e) { res = new JsonObject { ["ok"] = false, ["error"] = e.Message }; }
        catch (Exception e) { res = SkipRes("Máy chủ lỗi: " + e.Message); }
        return res.ToJsonString(J);
    }
    private static readonly JsonSerializerOptions J = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private static JsonObject SkipRes(string why) => new() { ["ok"] = false, ["code"] = Skip, ["error"] = why };

    public async Task<JsonObject> HandleAsync(JsonObject req)
    {
        Interlocked.Increment(ref _requests); LastAt = Now();
        var action = S(req["action"]);
        if (action == "dt.ping")
        {
            if (!Ready && On) KickPull();
            return new JsonObject { ["ok"] = true, ["dt"] = 1, ["on"] = On, ["ready"] = On && Ready, ["ban"] = typeof(PhoneGateway).Assembly.GetName().Version?.ToString(3) ?? "", ["may"] = _s.Lan.MachineName };
        }
        if (!On) return SkipRes("Máy chủ đã tắt nối thẳng điện thoại.");
        if (!Ready) { KickPull(); return SkipRes("Máy chủ đang nhận phiếu tồn đọng trên Google Sheet."); }
        if (!ReadActions.ContainsKey(action) && action is not ("trangThai" or "taoPhieu")) return SkipRes($"Lệnh \"{action}\" đi qua Google Sheet.");
        var user = await ResolveAsync(S(req["token"]), req["nguoiDung"] is null ? null : S(req["nguoiDung"])).ConfigureAwait(false);
        if (user is null) return SkipRes("Tài khoản chưa nhận ra ở máy chủ — hỏi Google Sheet.");
        LastUser = user.Ten;
        MaybeBackground();
        if (ReadActions.TryGetValue(action, out var code))
        {
            if (!user.Kho.Contains(code)) return new JsonObject { ["ok"] = false, ["code"] = "FORBIDDEN", ["error"] = "Bạn không được cấp quyền" };
            if (!_s.PhoneSync.CanTable(code)) return SkipRes("Máy chủ không có quyền bảng " + code + ".");
            return await Task.Run(() => ReadTable(action, code)).ConfigureAwait(false);
        }
        if (action == "trangThai") return await Task.Run(() => TrangThai(user)).ConfigureAwait(false);
        return await TaoPhieuAsync(user, req["phieu"] as JsonObject).ConfigureAwait(false);
    }

    // ================================================================ tài khoản (như resolveUser_ của Code.gs)
    public sealed record DtUser(string Ten, string HienThi, string VaiTro, bool QuanLy, List<string> Kho)
    {
        public string Quyen => VaiTro == "xem" ? "xem" : "xuat";
    }
    private List<Dictionary<string, JsonNode?>>? _pq; private DateTime _pqAt = DateTime.MinValue, _pqTry = DateTime.MinValue;
    private readonly SemaphoreSlim _pqLock = new(1, 1);
    public static string Sha256Hex(string s) => Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(s))).ToLowerInvariant();

    public async Task<DtUser?> ResolveAsync(string token, string? nguoiDung)
    {
        if (token.Length == 0) return null;
        var hash = Sha256Hex(token);
        var u = Find(await PqAsync(false).ConfigureAwait(false), hash, nguoiDung, out var seen);
        if (u is null && !seen && Now() - _pqTry > TimeSpan.FromSeconds(30)) u = Find(await PqAsync(true).ConfigureAwait(false), hash, nguoiDung, out _);   // mật khẩu vừa đổi / tài khoản mới
        return u;
    }
    private async Task<List<Dictionary<string, JsonNode?>>> PqAsync(bool force)
    {
        if (!force && _pq is not null && Now() - _pqAt < TimeSpan.FromMinutes(3)) return _pq;
        await _pqLock.WaitAsync().ConfigureAwait(false);
        try
        {
            if (!force && _pq is not null && Now() - _pqAt < TimeSpan.FromMinutes(3)) return _pq;
            _pqTry = Now();
            using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(25));
            try { _pq = await ReadPq(cts.Token).ConfigureAwait(false); _pqAt = Now(); }
            catch when (_pq is not null) { /* Google lỗi: dùng bản cũ */ }
            return _pq ?? new();
        }
        finally { _pqLock.Release(); }
    }
    /// <summary>resolveUser_ (Code.gs): dòng đầu có tokenHash khớp quyết định; khóa / sai tên → không nhận.</summary>
    public static DtUser? Find(List<Dictionary<string, JsonNode?>> rows, string hash, string? nguoiDung, out bool seen)
    {
        seen = false;
        foreach (var r in rows)
        {
            if (S(r.GetValueOrDefault("tokenHash")).Trim().ToLowerInvariant() != hash) continue;
            seen = true;
            if (S(r.GetValueOrDefault("trangThai")).Trim() != "Bật") return null;
            var ten = S(r.GetValueOrDefault("ten")).Trim();
            if (nguoiDung is not null && !string.Equals(nguoiDung.Trim(), ten, StringComparison.OrdinalIgnoreCase)) return null;
            var kho = S(r.GetValueOrDefault("kho")).Split(',').Select(x => x.Trim()).Where(x => AllKho.Contains(x)).ToList();
            var hien = S(r.GetValueOrDefault("tenHienThi")).Trim(); if (hien.Length == 0) hien = ten;
            var q = S(r.GetValueOrDefault("quyen")).Trim();
            var vt = q is "xuat" or "quanly" or "quantri" ? q : "xem";
            if (vt == "quantri" && kho.Count == 0) kho = AllKho.ToList();
            return new DtUser(ten, hien, vt, vt is "quanly" or "quantri", kho);
        }
        return null;
    }

    // ================================================================ bảng dựng sẵn (dạng ô như Google Sheet trả)
    public sealed record VTab(List<string> Headers, List<List<JsonNode?>> Rows)
    {
        public int Col(string name) => Headers.IndexOf(name);
        /// <summary>findHeader_ của Code.gs: đúng tên, không thì so bỏ dấu / hoa thường / ký tự đặc biệt.</summary>
        public int Find(string name)
        {
            var i = Headers.IndexOf(name); if (i >= 0) return i;
            var n = NormHeader(name);
            for (var j = 0; j < Headers.Count; j++) if (NormHeader(Headers[j]) == n) return j;
            return -1;
        }
        public JsonArray Json() => new(Rows.Select(r => (JsonNode)new JsonArray(r.Select(c => c?.DeepClone()).ToArray())).ToArray());
    }
    private sealed record Snap(DateTime At, Dictionary<string, VTab> Tabs, Dictionary<string, JsonNode?> Meta, string Sig, string Stamp);
    private readonly Dictionary<string, Snap> _snaps = new();
    private readonly HashSet<string> _dirty = new();
    private readonly object _build = new();

    /// <summary>
    /// pcWriteTable_ + readTab_ của Code.gs: cột toàn số (hoặc trống) giữ số, cột có chữ → chữ (String(v) kiểu JS); dòng trống hết bị bỏ.
    /// </summary>
    public static VTab SheetLike(IList<string> columns, List<Dictionary<string, JsonNode?>> rows)
    {
        var cols = columns.Count > 0 ? columns.ToList() : new List<string> { "(không có dữ liệu)" };
        var grid = rows.Select(r => cols.Select(c => r.TryGetValue(c, out var v) && v is not null ? v : null).ToList()).ToList();
        for (var c = 0; c < cols.Count; c++)
        {
            var allNum = grid.All(r => r[c] is null || IsNum(r[c]) || (r[c] is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 0));
            foreach (var r in grid)
            {
                var v = r[c];
                if (v is null || (v is JsonValue sv && sv.TryGetValue<string>(out var str) && str.Length == 0)) { r[c] = JsonValue.Create(""); continue; }
                r[c] = allNum ? v.DeepClone() : JsonValue.Create(JsString(v));
            }
        }
        var keep = grid.Where(r => r.Any(x => !(x is JsonValue v && v.TryGetValue<string>(out var s) && s.Length == 0))).ToList();
        return new VTab(cols, keep);
    }
    private static double Dbl(JsonValue v) => v.TryGetValue<double>(out var d) ? d : double.Parse(v.ToJsonString(), CultureInfo.InvariantCulture);
    private static bool IsNum(JsonNode? n) => n is JsonValue v && v.GetValueKind() == JsonValueKind.Number;
    /// <summary>String(v) của JavaScript cho giá trị JSON.</summary>
    public static string JsString(JsonNode? n) => n switch
    {
        null => "",
        JsonValue v when v.GetValueKind() == JsonValueKind.String => v.GetValue<string>(),
        JsonValue v when v.GetValueKind() == JsonValueKind.Number => PhoneSyncService.JsNum(Dbl(v)),
        JsonValue v when v.GetValueKind() == JsonValueKind.True => "true",
        JsonValue v when v.GetValueKind() == JsonValueKind.False => "false",
        JsonArray a => string.Join(",", a.Select(JsString)),
        _ => "[object Object]",
    };

    private string NowIso() => Now().ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'", CultureInfo.InvariantCulture);

    /// <summary>Dựng (hoặc lấy bản còn mới) bảng <paramref name="code"/>. Mốc «PC đẩy lúc» của cổng = lúc nội dung đổi lần cuối.</summary>
    private Snap Get(string code, bool fresh = false)
    {
        lock (_build)
        {
            Snap? old; bool dirty;
            lock (_snaps) { _snaps.TryGetValue(code, out old); dirty = _dirty.Remove(code); }
            if (old is not null && !fresh && !dirty && Now() - old.At < MaxAge) return old;
            var meta = new Dictionary<string, JsonNode?>();
            var built = _s.PhoneSync.Build(code, meta);
            var sig = PhoneSyncService.SigOf(built);
            string stamp;
            if (old is not null) stamp = old.Sig == sig ? old.Stamp : NowIso();
            else stamp = _s.PhoneSync.Status.GetValueOrDefault(code) is { } st && st.Sig == sig && st.At.Length > 0 ? st.At : NowIso();
            meta.Remove("lastPushAt_" + code);
            var snap = new Snap(Now(), built.ToDictionary(b => b.Tab, b => SheetLike(b.Columns, b.Rows)), meta, sig, stamp);
            lock (_snaps) _snaps[code] = snap;
            return snap;
        }
    }
    /// <summary>Xóa bản dựng (thử nghiệm / sau khi trừ tồn).</summary>
    public void Invalidate(string code) { lock (_snaps) _dirty.Add(code); }

    private Dictionary<string, JsonNode?>? _sheetMeta; private DateTime _sheetMetaTry = DateTime.MinValue;
    /// <summary>Meta trả điện thoại = Meta trên Sheet (mọi giá trị là chữ như readTab_ trả) + phần bảng cổng vừa dựng + mốc của cổng.</summary>
    private JsonObject MetaOf(IEnumerable<(string Code, Snap Snap)> snaps)
    {
        var baseMeta = _s.PhoneSync.LastMeta;
        if (baseMeta is null)
        {
            baseMeta = _sheetMeta;
            if (Now() - _sheetMetaTry > TimeSpan.FromMinutes(5))
            {
                _sheetMetaTry = Now();
                _ = Task.Run(async () => { try { using var c = new CancellationTokenSource(TimeSpan.FromSeconds(60)); _sheetMeta = await _s.PhoneSync.ReadSheetMetaAsync(c.Token); } catch { } });
            }
        }
        var o = new JsonObject();
        foreach (var (k, v) in baseMeta ?? new()) o[k] = JsString(v);
        foreach (var (code, sn) in snaps)
        {
            foreach (var (k, v) in sn.Meta) o[k] = JsString(v);
            o["lastPushAt_" + code] = sn.Stamp;
        }
        o["dtVia"] = "pc";
        return o;
    }

    private JsonObject ReadTable(string action, string code)
    {
        var sn = Get(code);
        var main = code switch { "M01" => PhoneSyncService.Tab.M01, "M01VT" => PhoneSyncService.Tab.M01VT, "M01VTB" => PhoneSyncService.Tab.M01VTB, "M02" => PhoneSyncService.Tab.M02, "M03" => PhoneSyncService.Tab.M03, _ => PhoneSyncService.Tab.Kk };
        var t = sn.Tabs.GetValueOrDefault(main) ?? new VTab(new(), new());
        var res = new JsonObject { ["ok"] = true, ["headers"] = new JsonArray(t.Headers.Select(h => (JsonNode)h).ToArray()), ["rows"] = t.Json() };
        if (code != "KK") res["pending"] = new JsonObject();
        res["meta"] = MetaOf(new[] { (code, sn) });
        if (code == "M03")
        {
            var lsx = sn.Tabs.GetValueOrDefault(PhoneSyncService.Tab.M03Lsx);
            res["lsx"] = new JsonArray((lsx?.Rows ?? new()).Select(x => (JsonNode)new JsonObject
            {
                ["id"] = JsString(x.ElementAtOrDefault(0)), ["code"] = JsString(x.ElementAtOrDefault(1)), ["name"] = JsString(x.ElementAtOrDefault(2)), ["khachHang"] = JsString(x.ElementAtOrDefault(3)),
            }).ToArray());
        }
        return res;
    }

    private JsonObject TrangThai(DtUser user)
    {
        var list = new List<(string, Snap)>();
        foreach (var code in ReadActions.Values.Distinct())
            if (user.Kho.Contains(code) && _s.PhoneSync.CanTable(code))
                try { list.Add((code, Get(code))); } catch { /* bảng lỗi: điện thoại dùng mốc Sheet */ }
        return new JsonObject { ["ok"] = true, ["meta"] = MetaOf(list), ["pending"] = new JsonObject() };
    }

    // ================================================================ tạo phiếu (như createPhieu_ của Code.gs, rồi trừ tồn ngay)
    private static readonly Regex IdOk = new(@"^dt_[A-Za-z0-9_-]{6,60}$");
    public TimeSpan GateWait { get; set; } = TimeSpan.FromSeconds(20);

    private async Task<JsonObject> TaoPhieuAsync(DtUser user, JsonObject? p)
    {
        if (p is null) return Err("Thiếu dữ liệu phiếu.");
        var id = S(p["id"]).Trim();
        if (!IdOk.IsMatch(id)) return Err("Mã nội bộ phiếu không hợp lệ.");
        if (p["items"] is not JsonArray items || items.Count == 0) return Err("Phiếu chưa có dòng hàng nào.");
        if (items.Count > 300) return Err("Một phiếu tối đa 300 dòng hàng.");
        if (user.Quyen != "xuat") return Forbid();
        var mod = Modules.Contains(S(p["module"])) ? S(p["module"]) : "M02";
        if (!user.Kho.Contains(mod)) return Forbid();
        if (!_s.PhoneSync.CanTable(mod)) return SkipRes("Máy chủ không có quyền bảng " + mod + ".");
        var lsx = "";
        if (mod == "M03") { lsx = S(p["lsxXuat"]).Trim(); if (lsx.Length == 0) return Err("Phiếu Module 03 phải chọn \"LSX xuất\"."); }
        var nguoiTao = user.HienThi; var nguoiDung = user.Ten;   // theo tài khoản, không tự gõ (như Code.gs với tài khoản riêng)
        var ghiChu = Cut(S(p["ghiChu"]), 300);
        var maPhieu = S(p["maPhieu"]).Trim(); if (maPhieu.Length == 0) maPhieu = id;

        if (!await PhoneSyncService.Gate.WaitAsync(GateWait).ConfigureAwait(false)) return SkipRes("Máy chủ đang đồng bộ — gửi qua Google Sheet.");
        try
        {
            var r = await Task.Run<(JsonObject Res, PhoneSlip? Slip, List<JsonObject>? Items)>(() =>
            {
                var sn = Get(mod, fresh: true);
                var (its, err) = BuildItems(mod, id, items, sn);
                if (err is not null) return (err, null, null);
                var ngay = NowIso();
                var slip = new PhoneSlip(id, maPhieu, ngay, nguoiTao, ghiChu, mod, lsx, its!.Select(ToItem).ToList());
                var ap = _s.PhoneSync.ApplyDirect(slip);
                Invalidate(mod);
                if (!ap.Imported.Contains(id)) return (Err(ap.Errors.FirstOrDefault() is { } e ? e.Replace($"Phiếu {maPhieu}: ", "") : "Máy chủ chưa nhận được phiếu."), null, null);
                return (new JsonObject { ["ok"] = true, ["maPhieu"] = maPhieu, ["daXuLy"] = true, ["xuLyLuc"] = ngay, ["duplicate"] = ap.NewCount == 0 }, slip, its);
            }).ConfigureAwait(false);
            if (r.Slip is { } s && r.Res["duplicate"]?.GetValue<bool>() == false)
            {
                Interlocked.Increment(ref _direct);
                EnqueueMirror(s, nguoiDung, r.Items!);
                _s.PhoneSync.PushSoon(new[] { mod });
            }
            return r.Res;
        }
        finally { PhoneSyncService.Gate.Release(); }
    }
    private static JsonObject Err(string m, string? code = null) { var o = new JsonObject { ["ok"] = false, ["error"] = m }; if (code is not null) o["code"] = code; return o; }
    private static JsonObject Forbid() => Err("Bạn không được cấp quyền", "FORBIDDEN");
    private static string Cut(string s, int n) => s.Length > n ? s[..n] : s;
    private static PhoneItem ToItem(JsonObject o) => new(S(o["maHang"]), S(o["tenHang"]), S(o["phieuNhap"]), S(o["soLo"]), S(o["size"]),
        PhoneWebApp.Num(o["soKien"]), PhoneWebApp.Num(o["soLuongXuat"]), S(o["itemKey"]), o["rowIndex"]?.DeepClone(), S(o["hopDong"]), S(o["viTri"]));

    /// <summary>buildItemsM02_ / M01_ / VT_ / Key_ / VTB_ của Code.gs trên bảng dựng sống (không có phiếu chờ: phiếu đã nhận đã nằm trong số).</summary>
    private static (List<JsonObject>? Items, JsonObject? Err) BuildItems(string mod, string id, JsonArray req, Snap sn)
    {
        var tab = mod switch { "M01" => PhoneSyncService.Tab.M01, "M01VT" => PhoneSyncService.Tab.M01VT, "M01VTB" => PhoneSyncService.Tab.M01VTB, "M03" => PhoneSyncService.Tab.M03, _ => PhoneSyncService.Tab.M02 };
        var t = sn.Tabs.GetValueOrDefault(tab) ?? new VTab(new(), new());
        var want = new Dictionary<string, double>(); var byKey = new Dictionary<string, List<JsonNode?>>(); var order = new List<string>();
        var outp = new List<JsonObject>();
        JsonNode? At(List<JsonNode?> r, int i) => i >= 0 && i < r.Count ? r[i]?.DeepClone() : JsonValue.Create("");
        if (mod == "M02")
        {
            int iMa = t.Col("Mã hàng"), iLo = t.Col("Số lô"), iSz = t.Col("Size"), iPn = t.Col("Phiếu nhập/Voucher"), iSk = t.Col("Số kiện"), iTen = t.Col("Tên hàng");
            if (iMa < 0 || iSk < 0) throw new BusinessException("Chưa có dữ liệu tồn kho gửi (PC chưa có dữ liệu).");
            foreach (var r in t.Rows) byKey[MatchKey(At(r, iMa), At(r, iLo), At(r, iSz), At(r, iPn))] = r;
            foreach (var it in req.OfType<JsonObject>())
            {
                var qty = Number(it["soLuongXuat"]);
                if (!(qty > 0)) return (null, Err($"Số lượng xuất phải lớn hơn 0 (mã {JsString(it["maHang"])})."));
                var k = MatchKey(it["maHang"], it["soLo"], it["size"], it["phieuNhap"]);
                if (!byKey.TryGetValue(k, out var r)) return (null, Err($"Lô {JsString(it["maHang"])} / {JsString(it["soLo"])} không còn trong tồn kho mới nhất — tải lại danh sách."));
                if (!want.ContainsKey(k)) order.Add(k);
                want[k] = want.GetValueOrDefault(k) + qty;
                outp.Add(new JsonObject { ["phieuId"] = id, ["maHang"] = At(r, iMa), ["tenHang"] = iTen >= 0 ? At(r, iTen) : JsonValue.Create(S(it["tenHang"])), ["phieuNhap"] = At(r, iPn), ["soLo"] = At(r, iLo), ["size"] = At(r, iSz), ["soKien"] = Number(At(r, iSk)), ["soLuongXuat"] = qty });
            }
            var thieu = order.Where(k => want[k] > Number(At(byKey[k], iSk)) + 1e-9).Select(k => $"{JsString(At(byKey[k], iMa))} lô {JsString(At(byKey[k], iLo))}: còn {PhoneSyncService.JsNum(Number(At(byKey[k], iSk)))}, xin xuất {PhoneSyncService.JsNum(want[k])}").ToList();
            return thieu.Count > 0 ? (null, Err("Không đủ hàng:\n" + string.Join("\n", thieu), "THIEU_HANG")) : (outp, null);
        }
        int iKey = t.Col("_key");
        int iQty = mod switch { "M01" => t.Find("Tồn cuối"), "M01VT" => t.Find("SL Tồn"), "M01VTB" => t.Find("SL"), _ => t.Find("Tổng (kg)") };
        if (iKey < 0 || iQty < 0) throw new BusinessException("Tồn kho " + mod + " ở máy chủ chưa đúng định dạng.");
        foreach (var r in t.Rows) byKey[JsString(At(r, iKey)).Trim()] = r;
        int iMa2, iTen2, iX1 = -1, iX2 = -1, iSz2 = -1, iHd = -1, iRow = -1;
        switch (mod)
        {
            case "M01": iMa2 = t.Find("Mã hàng"); iTen2 = t.Find("Tên hàng"); iSz2 = t.Find("Size"); iHd = t.Find("Hợp đồng"); iRow = t.Col("_row"); break;
            case "M01VT": iMa2 = t.Find("Mã hàng"); iTen2 = t.Find("Tên hàng"); iX2 = t.Find("Lô (Batch)"); iX1 = t.Find("Vị trí"); break;
            case "M01VTB": iMa2 = t.Find("Mã hàng"); iTen2 = t.Find("Ghi chú"); iX1 = t.Find("Vị trí"); iX2 = t.Find("NSX"); break;
            default: iMa2 = t.Find("Mã Hàng"); iTen2 = t.Find("Loại Hàng"); iX1 = t.Find("Vị trí"); iX2 = t.Find("LSX / Hợp đồng"); break;
        }
        foreach (var it in req.OfType<JsonObject>())
        {
            var qty = Number(it["soLuongXuat"]);
            if (!(qty > 0)) return (null, Err($"Số lượng xuất phải lớn hơn 0 (mã {JsString(it["maHang"])})."));
            var key = JsString(it["itemKey"]).Trim();
            if (!byKey.TryGetValue(key, out var r))
                return (null, Err(mod == "M01VT" ? $"Dòng {JsString(it["maHang"])} tại {JsString(it["viTri"])} không còn trong tồn theo vị trí mới nhất — tải lại danh sách."
                    : $"Dòng {(mod is "M01" ? JsString(it["maHang"]) : (JsString(it["maHang"]) is { Length: > 0 } m ? m : key))} không còn trong tồn kho mới nhất — tải lại danh sách."));
            if (!want.ContainsKey(key)) order.Add(key);
            want[key] = want.GetValueOrDefault(key) + qty;
            var o = new JsonObject
            {
                ["phieuId"] = id, ["maHang"] = iMa2 >= 0 ? At(r, iMa2) : JsonValue.Create(S(it["maHang"])), ["tenHang"] = iTen2 >= 0 ? At(r, iTen2) : JsonValue.Create(S(it["tenHang"])),
                ["phieuNhap"] = "", ["soLo"] = iX2 >= 0 ? At(r, iX2) : JsonValue.Create(""), ["size"] = iSz2 >= 0 ? At(r, iSz2) : JsonValue.Create(""),
                ["soKien"] = LooseNum(At(r, iQty)), ["soLuongXuat"] = qty, ["itemKey"] = key,
                ["rowIndex"] = iRow >= 0 ? At(r, iRow) : JsonValue.Create(""), ["hopDong"] = iHd >= 0 ? At(r, iHd) : JsonValue.Create(""),
            };
            if (mod != "M01") o["viTri"] = iX1 >= 0 ? At(r, iX1) : JsonValue.Create("");
            outp.Add(o);
        }
        var eps = mod is "M03" or "M01VTB" ? 1e-6 : 1e-9;
        var miss = order.Where(k => want[k] > LooseNum(At(byKey[k], iQty)) + eps).Select(k =>
        {
            var r = byKey[k]; var ten = iMa2 >= 0 ? JsString(At(r, iMa2)) : k;
            var at = mod == "M01" ? "" : iX1 >= 0 ? " @ " + JsString(At(r, iX1)) : "";
            return $"{ten}{at}: còn {PhoneSyncService.JsNum(LooseNum(At(r, iQty)))}, xin xuất {PhoneSyncService.JsNum(want[k])}";
        }).ToList();
        return miss.Count > 0 ? (null, Err("Không đủ hàng:\n" + string.Join("\n", miss), "THIEU_HANG")) : (outp, null);
    }
    private static string MatchKey(params JsonNode?[] v) => string.Join("|", v.Select(x => JsString(x).Trim()));
    /// <summary>Number(v) của JS (chuỗi không phải số → NaN → 0 khi so «> 0» thì sai).</summary>
    private static double Number(JsonNode? n)
    {
        if (n is JsonValue v && v.GetValueKind() == JsonValueKind.Number) return Dbl(v);
        var s = JsString(n).Trim(); if (s.Length == 0) return 0;
        return double.TryParse(s, NumberStyles.Float, CultureInfo.InvariantCulture, out var d) ? d : double.NaN;
    }
    /// <summary>looseNum_ của Code.gs.</summary>
    public static double LooseNum(JsonNode? n)
    {
        if (n is JsonValue v && v.GetValueKind() == JsonValueKind.Number) return Dbl(v);
        var s = Regex.Replace(JsString(n).Trim(), @"[ \s]", "");
        if (s.Length == 0) return 0;
        bool c = s.Contains(','), d = s.Contains('.');
        if (c && d) s = s.LastIndexOf(',') > s.LastIndexOf('.') ? s.Replace(".", "").Replace(",", ".") : s.Replace(",", "");
        else if (c) s = Regex.IsMatch(s, @"^-?\d+,\d{1,2}$") ? s.Replace(",", ".") : s.Replace(",", "");
        var m = Regex.Match(s, @"^-?\d+(\.\d+)?");
        return m.Success ? double.Parse(m.Value, CultureInfo.InvariantCulture) : 0;
    }
    public static string NormHeader(string h)
    {
        var d = (h ?? "").Normalize(NormalizationForm.FormD);
        var sb = new StringBuilder(); foreach (var ch in d) if (CharUnicodeInfo.GetUnicodeCategory(ch) != UnicodeCategory.NonSpacingMark) sb.Append(ch);
        var s = sb.ToString().Replace('đ', 'd').Replace('Đ', 'd').ToLowerInvariant();
        s = Regex.Replace(s, @"[.,()/\\\-_:;]", " ");
        return Regex.Replace(s, @"\s+", " ").Trim();
    }
    private static string S(JsonNode? n) => PhoneWebApp.Str(n);

    // ================================================================ chép phiếu lên Sheet + việc nền
    private void EnqueueMirror(PhoneSlip s, string nguoiDung, List<JsonObject> items)
    {
        var o = new JsonObject
        {
            ["phieu"] = new JsonObject { ["id"] = s.Id, ["maPhieu"] = s.MaPhieu, ["ngayTao"] = s.NgayTao, ["nguoiTao"] = s.NguoiTao, ["ghiChu"] = s.GhiChu, ["module"] = s.Module, ["lsxXuat"] = s.LsxXuat, ["nguoiDung"] = nguoiDung },
            ["items"] = new JsonArray(items.Select(i => (JsonNode)i.DeepClone()).ToArray()),
            ["xuLyLuc"] = s.NgayTao,
        };
        lock (_mq) { var q = Queue(); q.Add(o); SaveQueue(q); }
        _ = Task.Run(FlushMirrorAsync);
    }
    private readonly object _mq = new();
    private JsonArray Queue() { try { return JsonNode.Parse(_s.Settings.Get(KeyMirror, "[]")) as JsonArray ?? new(); } catch { return new(); } }
    private void SaveQueue(JsonArray q) => _s.Settings.Set(KeyMirror, q.ToJsonString(J));
    public int MirrorPending { get { lock (_mq) return Queue().Count; } }
    private int _mirroring;

    /// <summary>Gửi các phiếu đang chờ chép lên Sheet (Code.gs pc.themPhieu). Code.gs cũ chưa có lệnh → bỏ (điện thoại vẫn giữ phiếu trên máy).</summary>
    public async Task FlushMirrorAsync()
    {
        if (Interlocked.Exchange(ref _mirroring, 1) == 1) return;
        try
        {
            while (true)
            {
                JsonObject? head; lock (_mq) head = Queue().FirstOrDefault() as JsonObject;
                if (head is null) return;
                try
                {
                    using var cts = new CancellationTokenSource(TimeSpan.FromSeconds(90));
                    if (Mirror is not null) await Mirror((JsonObject)head.DeepClone(), cts.Token).ConfigureAwait(false);
                    else await _s.Phone.CallAsync("pc.themPhieu", (JsonObject)head.DeepClone(), 90, cts.Token).ConfigureAwait(false);
                    LastMirrorError = "";
                }
                catch (Exception e) when (e.Message.Contains("Không có chức năng"))
                {
                    LastMirrorError = "Code.gs chưa có lệnh pc.themPhieu (dán Code.gs mới + Triển khai phiên bản mới) — phiếu nối thẳng chưa hiện trên Google Sheet.";
                }
                catch (Exception e) { LastMirrorError = e.Message; return; }   // mạng lỗi: thử lại lượt sau
                lock (_mq)
                {
                    var q = Queue(); var id = head["phieu"]?["id"]?.ToString();
                    for (var i = 0; i < q.Count; i++) if (q[i]?["phieu"]?["id"]?.ToString() == id) { q.RemoveAt(i); break; }
                    SaveQueue(q);
                }
            }
        }
        finally { Interlocked.Exchange(ref _mirroring, 0); }
    }

    private DateTime _kickAt = DateTime.MinValue, _bgAt = DateTime.MinValue;
    /// <summary>Kéo phiếu Sheet nền (máy chủ vừa bật: nhận phiếu đêm qua trước khi mở cổng).</summary>
    public void KickPull()
    {
        if (!On || !_s.Phone.Enabled || Now() - _kickAt < TimeSpan.FromSeconds(60)) return;
        _kickAt = Now();
        _ = Task.Run(PullOnceAsync);
    }
    private async Task PullOnceAsync()
    {
        if (!await PhoneSyncService.Gate.WaitAsync(0).ConfigureAwait(false)) return;
        try
        {
            using var cts = new CancellationTokenSource(TimeSpan.FromMinutes(3));
            var r = await _s.PhoneSync.PullAsync(cts.Token).ConfigureAwait(false);
            foreach (var m in r.Modules) Invalidate(m);
            if (r.Modules.Count > 0) _s.PhoneSync.PushSoon(r.Modules);
        }
        catch { }
        finally { PhoneSyncService.Gate.Release(); }
    }
    /// <summary>Khi điện thoại đang dùng cổng: mỗi 2 phút kéo phiếu lỡ gửi qua Sheet (lúc rớt mạng) + chép phiếu còn chờ.</summary>
    private void MaybeBackground()
    {
        if (Now() - _bgAt < TimeSpan.FromMinutes(2)) return;
        _bgAt = Now();
        if (Now() - _s.PhoneSync.LastPullOk > TimeSpan.FromMinutes(2)) { _kickAt = DateTime.MinValue; KickPull(); }
        _ = Task.Run(FlushMirrorAsync);
    }
}
