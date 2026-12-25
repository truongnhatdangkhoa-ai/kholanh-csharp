using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.DuPhong;

/// <summary>
/// Database dự phòng trên Supabase (gói Free). 1.489, BƯỚC 1: máy đang làm máy chủ chép bản sao dữ liệu module lên.
/// 1.490, BƯỚC 2 (DuPhongService.MayCon.cs): máy chủ tắt thì máy con tự nhận bản này. Máy chủ PC luôn giữ bản chính, máy con không ghi đè lên bản đó.
/// 1.491, BƯỚC 3 (DuPhongService.BanDem.cs): tài khoản được phép thì lưu khi máy chủ tắt.
///  - Mặc định TẮT; Quản trị bật ở Đồng bộ &amp; sao lưu › Máy chủ › ⋯ Thêm › Database dự phòng.
///  - Lần đầu mỗi phiên (và mỗi ngày): so mã băm từng bảng, chỉ gửi bảng lệch, xóa bảng thừa. Sau đó mỗi 10 giây gửi bảng vừa đổi.
///  - Chạy nền, lỗi mạng chỉ ghi vào <see cref="Loi"/> rồi thử lại (1 → 5 phút), không ảnh hưởng việc lưu của người dùng.
/// SQL phía Supabase: deploy/supabase/001_du_phong.sql, 002_may_con_xem.sql, 003_luu_ban_dem.sql.
/// </summary>
public sealed partial class DuPhongService
{
    public const string KeyOn = "dp_on", KeyUrl = "dp_url", KeyKhoa = "dp_khoa";
    /// <summary>Hạn mức database gói Free; quá mức cảnh báo thì ngừng gửi thêm để dự án không bị khóa ghi.</summary>
    public const long HanMuc = 500L << 20, NgungO = 450L << 20;
    internal int GoiToiDa = 1_500_000;   // số ký tự base64 / lệnh (vai anon của Supabase chỉ cho mỗi lệnh chạy 3 giây)

    private readonly Func<LanService> _lan;
    private readonly ModuleStore _store;
    private readonly SettingsService _settings;
    private readonly Session _session;
    private readonly HttpClient _http;
    private readonly SemaphoreSlim _gate = new(1, 1);
    private Timer? _timer;
    private int _dangChay;

    // trạng thái phiên
    private Dictionary<string, string>? _bam;   // mã bảng → «mã băm:phiên bản» đang có trên Supabase (null = chưa so lần đầu)
    private long _seq, _epoch;
    private string _url = "";   // dự án ứng với _bam (đổi địa chỉ giữa lượt chép → so lại từ đầu)
    private DateTime _soLuc = DateTime.MinValue, _nhipLuc = DateTime.MinValue, _choToi = DateTime.MinValue;
    private int _loiLien;
    private readonly List<(string Ma, long Ver)> _demXoa = new();   // bản đêm đã gộp, chờ xóa trên Supabase

    public DateTime? LanCuoi { get; private set; }
    public string Loi { get; private set; } = "";
    public int SoBang => _bam?.Count ?? 0;
    public long DungLuong { get; private set; }

    public DuPhongService(Func<LanService> lan, ModuleStore store, SettingsService settings, Session session, HttpMessageHandler? handler = null)
    {
        _lan = lan; _store = store; _settings = settings; _session = session;
        _http = new HttpClient(handler ?? new HttpClientHandler { AllowAutoRedirect = false }) { Timeout = TimeSpan.FromSeconds(60) };
    }

    public bool On => _settings.Get(KeyOn) == "1" && Url.Length > 0 && CoKhoa;
    public string Url => _settings.Get(KeyUrl);
    public bool CoKhoa => Secret.Unprotect(_settings.Get(KeyKhoa)).Length > 0;

    // ---------------------------------------------------------------- cài đặt

    /// <summary>Địa chỉ dự án: chỉ nhận https://&lt;mã&gt;.supabase.co (dán thừa đường dẫn phía sau thì cắt).</summary>
    public static string ChuanUrl(string? s)
    {
        var t = (s ?? "").Trim();
        if (t.Length > 0 && !t.Contains("://")) t = "https://" + t;
        if (!Uri.TryCreate(t, UriKind.Absolute, out var u) || u.Scheme != "https" || !u.IsDefaultPort || u.UserInfo.Length > 0
            || !System.Text.RegularExpressions.Regex.IsMatch(u.Host, @"^[a-z0-9]{10,40}\.supabase\.co$"))
            throw new BusinessException("Địa chỉ phải có dạng https://xxxxxxxx.supabase.co (chép ở trang dự án Supabase).");
        return "https://" + u.Host;
    }

    /// <summary>Chỉ nhận khóa công khai (publishable / anon). Khóa bí mật có toàn quyền dự án nên không được để trong app.</summary>
    public static string ChuanKhoa(string? s)
    {
        var t = new string((s ?? "").Where(c => !char.IsWhiteSpace(c)).ToArray());
        const string biMat = "Đây là khóa BÍ MẬT (toàn quyền dự án) — không dùng trong app. Hãy chép khóa «Publishable key».";
        if (t.StartsWith("sb_secret_", StringComparison.Ordinal)) throw new BusinessException(biMat);
        if (t.StartsWith("sb_publishable_", StringComparison.Ordinal) && t.Length > 25) return t;
        if (t.Split('.') is { Length: 3 } p && t.StartsWith("eyJ", StringComparison.Ordinal))
        {
            string? vai = null;
            try
            {
                var b = p[1].Replace('-', '+').Replace('_', '/');
                vai = JsonNode.Parse(Convert.FromBase64String(b.PadRight(b.Length + (4 - b.Length % 4) % 4, '=')))?["role"]?.ToString();
            }
            catch { /* không đọc được → báo sai khóa bên dưới */ }
            if (vai == "anon") return t;
            if (vai is not null) throw new BusinessException(biMat);
        }
        throw new BusinessException("Khóa phải là «Publishable key» (bắt đầu bằng sb_publishable_), chép ở Supabase › Project Settings › API Keys.");
    }

    /// <summary>Lưu cài đặt. <paramref name="khoa"/> trống = giữ khóa đã lưu.</summary>
    public void Luu(string url, string khoa, bool bat)
    {
        CanQuanTri();
        var u = ChuanUrl(url);
        var k = string.IsNullOrWhiteSpace(khoa) ? null : ChuanKhoa(khoa);
        if (k is null && !CoKhoa) throw new BusinessException("Chưa dán khóa «Publishable key».");
        _settings.Set(KeyUrl, u);
        if (k is not null) _settings.Set(KeyKhoa, Secret.Protect(k));
        _settings.Set(KeyOn, bat ? "1" : "0");
        DatLai();
    }

    public void Tat() { CanQuanTri(); _settings.Set(KeyOn, "0"); DatLai(); }

    private void CanQuanTri()
    {
        if (!KhoLanh.Core.Models.Roles.IsAdmin(_session.Role)) throw new BusinessException("Chỉ tài khoản Quản trị được cài database dự phòng.");
    }

    private void DatLai() { _bam = null; _choToi = DateTime.MinValue; _loiLien = 0; Loi = ""; }

    // ---------------------------------------------------------------- chạy nền

    public void StartTimer()
    {
        _timer ??= new Timer(_ => _ = Nhip(), null, TimeSpan.FromSeconds(4), TimeSpan.FromSeconds(10));
    }

    private async Task Nhip()
    {
        if (Interlocked.Exchange(ref _dangChay, 1) == 1) return;
        try { if (DateTime.UtcNow >= _choToi) await ChayAsync().ConfigureAwait(false); }
        catch { /* lỗi đã ghi vào Loi */ }
        finally { Interlocked.Exchange(ref _dangChay, 0); }
    }

    /// <summary>Một lượt: chép phần đã đổi lên Supabase. Trả số bảng đã gửi / xóa (0 = không có gì mới hoặc máy này không làm máy chủ).</summary>
    public async Task<int> ChayAsync(CancellationToken ct = default)
    {
        if (!On || !_lan().Serving) return 0;
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var n = await ChayLoi(ct).ConfigureAwait(false);
            Loi = ""; _loiLien = 0; _choToi = DateTime.MinValue;
            return n;
        }
        catch (Exception e)
        {
            // không chắc phần nào đã tới nơi → lượt sau so lại mã băm từ đầu
            _bam = null; _loiLien++;
            _choToi = DateTime.UtcNow.AddMinutes(Math.Min(_loiLien, 5));
            Loi = e is BusinessException ? e.Message : e is TaskCanceledException ? "Supabase không trả lời (quá 60 giây)." : "Không nối được Supabase: " + e.Message;
            throw;
        }
        finally { _gate.Release(); }
    }

    // 1.490: so cả số phiên bản — lưu lại y nội dung cũ vẫn tăng phiên bản; máy con áp bản sao mang phiên bản cũ thì lần lưu sau bị báo trùng nhầm
    private static string Dau(string bam, long ver) => bam + ":" + ver;

    private async Task<int> ChayLoi(CancellationToken ct)
    {
        var lan = _lan(); var khoa = Khoa(lan); var ep = lan.Epoch; var url = Url;
        var soLai = _bam is null || _url != url || _epoch != ep || _store.CurrentSeq() < _seq || DateTime.UtcNow - _soLuc > TimeSpan.FromHours(24);
        // 1.491: báo «máy chủ đang mở» và lấy phần máy con lưu ban đêm TRƯỚC khi chép đè (kể cả ban ngày, lỡ máy con mất đường tới máy chủ)
        if ((soLai || DateTime.UtcNow - _nhipLuc > TimeSpan.FromSeconds(60)) && await MayChu(khoa, lan, ep, ct).ConfigureAwait(false) > 0)
            foreach (var x in await LayBanDem(khoa, lan, ct).ConfigureAwait(false)) if (!_demXoa.Contains(x)) _demXoa.Add(x);
        _demDaLay = true;
        var seq = _store.CurrentSeq();   // đọc số thứ tự TRƯỚC dữ liệu: ghi chen giữa thì lượt sau gửi lại, không bỏ sót
        if (!soLai && seq == _seq) { await DonDem().ConfigureAwait(false); return 0; }
        var gui = new List<(string Ma, DuPhongKhoa.Bang? Bang, string Bam)>();
        Dictionary<string, string> bam;
        if (soLai)
        {
            bam = (await MucLuc(khoa, NoiChu, ct).ConfigureAwait(false)).ToDictionary(x => x.Ma, x => Dau(x.Bam, x.Ver));
            var co = new HashSet<string>();
            foreach (var (db, sheet, v, data) in _store.ExportAll())
            {
                var b = new DuPhongKhoa.Bang(db, sheet, v, data); var ma = khoa.Ma(db, sheet); var h = khoa.Bam(data);
                co.Add(ma);
                if (bam.GetValueOrDefault(ma) != Dau(h, v)) gui.Add((ma, b, h));
            }
            gui.AddRange(bam.Keys.Where(m => !co.Contains(m)).Select(m => (m, (DuPhongKhoa.Bang?)null, "")));
        }
        else
        {
            bam = _bam!;
            foreach (var r in _store.ChangesSince(_seq))
            {
                var ma = khoa.Ma(r.DbKey, r.Sheet);
                if (r.Data is null) { if (bam.ContainsKey(ma)) gui.Add((ma, null, "")); continue; }
                var h = khoa.Bam(r.Data);
                if (bam.GetValueOrDefault(ma) != Dau(h, r.Version)) gui.Add((ma, new DuPhongKhoa.Bang(r.DbKey, r.Sheet, r.Version, r.Data), h));
            }
        }
        if (gui.Any(g => g.Bang is not null) && DungLuong >= NgungO)
            throw new BusinessException($"Database Supabase đã {DungLuong >> 20} MB / {HanMuc >> 20} MB — tạm ngừng chép để không bị khóa.");
        await Gui(khoa, lan, ep, seq, gui, bam, ct).ConfigureAwait(false);
        _bam = bam; _seq = seq; _epoch = ep; _url = url;
        if (soLai) _soLuc = DateTime.UtcNow;
        LanCuoi = DateTime.Now;
        await DonDem().ConfigureAwait(false);
        return gui.Count;

        // kết quả gộp đã nằm trên bản sao của máy chủ → giờ mới xóa bản đêm
        async Task DonDem()
        {
            if (_demXoa.Count == 0) return;
            await XoaBanDem(khoa, lan, ep, _demXoa, ct).ConfigureAwait(false);
            _demXoa.Clear();
        }
    }

    private async Task Gui(DuPhongKhoa khoa, LanService lan, long ep, long seq, List<(string Ma, DuPhongKhoa.Bang? Bang, string Bam)> gui, Dictionary<string, string> bam, CancellationToken ct)
    {
        var goi = new JsonArray(); var co = 0; var trong = new List<(string Ma, string? Bam)>();
        async Task Day(bool xong)
        {
            // máy vừa thôi làm máy chủ giữa chừng → dừng, không ghi tiếp
            if (!lan.Serving || lan.Epoch != ep) throw new BusinessException("Máy này vừa thôi làm máy chủ — dừng chép.");
            await Goi(NoiChu, "kl_chep", new JsonObject { ["p_ma"] = khoa.MaTruyCap, ["p_pc"] = lan.MachineId, ["p_nhiem_ky"] = ep, ["p_bang"] = goi, ["p_xong"] = xong, ["p_seq"] = seq }, ct).ConfigureAwait(false);
            foreach (var (m, h) in trong) if (h is null) bam.Remove(m); else bam[m] = h;
            goi = new JsonArray(); co = 0; trong.Clear();
        }
        foreach (var (ma, b, h) in gui)
        {
            var d = b is null ? null : Convert.ToBase64String(khoa.Goi(b));
            if (goi.Count > 0 && co + (d?.Length ?? 0) > GoiToiDa) await Day(false).ConfigureAwait(false);
            goi.Add(new JsonObject { ["m"] = ma, ["v"] = b?.Ver ?? 0, ["b"] = h, ["d"] = d });
            co += d?.Length ?? 0; trong.Add((ma, b is null ? null : Dau(h, b.Ver)));
        }
        await Day(true).ConfigureAwait(false);
    }

    // ---------------------------------------------------------------- so lại từng bảng

    public record KetQuaSo(int Khop, List<string> Lech, int Thieu, int Thua, int VuaDoi, long Bytes)
    {
        public bool Dat => Lech.Count == 0 && Thieu == 0 && Thua == 0;
    }

    /// <summary>Tải MỌI bảng trên Supabase về, giải mã và so từng chữ với máy này (tính vào 5 GB tải về / tháng). Không sửa gì ở hai bên.</summary>
    public async Task<KetQuaSo> SoLaiAsync(CancellationToken ct = default)
    {
        if (!On) throw new BusinessException("Database dự phòng chưa bật.");
        if (!_lan().Serving) throw new BusinessException("Chỉ so được trên máy đang làm máy chủ.");
        await _gate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            var khoa = Khoa(_lan());
            var noi = NoiChu;
            var ml = await MucLuc(khoa, noi, ct).ConfigureAwait(false);
            var may = _store.AllVersions().ToDictionary(x => khoa.Ma(x.DbKey, x.Sheet));
            int khop = 0, vua = 0; long bytes = 0; var lech = new List<string>();
            foreach (var nhom in ChiaGoi(ml.Where(x => may.ContainsKey(x.Ma)).Select(x => (x.Ma, x.Ver, x.Co))))
                foreach (var (ma, khoi) in await Tai(khoa, noi, nhom, ct).ConfigureAwait(false))
                {
                    bytes += khoi.Length;
                    var (db, sheet, _) = may[ma];
                    DuPhongKhoa.Bang b;
                    try { b = khoa.Mo(ma, khoi); } catch (InvalidDataException) { lech.Add(db + " › " + sheet); continue; }
                    var (json, v) = _store.ReadVersioned(db, sheet);
                    if (b.Db == db && b.Sheet == sheet && b.Json == json) khop++;
                    else if (v > _seq) vua++;                       // người dùng vừa lưu, chưa tới lượt chép
                    else lech.Add(db + " › " + sheet);
                }
            var tren = ml.Select(x => x.Ma).ToHashSet();
            var thieu = 0;
            foreach (var (ma, x) in may.Where(p => !tren.Contains(p.Key))) if (x.Version > _seq) vua++; else thieu++;
            return new KetQuaSo(khop, lech, thieu, tren.Count(m => !may.ContainsKey(m)), vua, bytes);
        }
        finally { _gate.Release(); }
    }

    // ---------------------------------------------------------------- gọi Supabase

    private static DuPhongKhoa Khoa(LanService lan) =>
        new(lan.KhoaPhu("kholanh-du-phong-v1") ?? throw new BusinessException("Máy này chưa có khóa LAN."));

    private async Task<long> MayChu(DuPhongKhoa khoa, LanService lan, long ep, CancellationToken ct)
    {
        var r = await Goi(NoiChu, "kl_may_chu", new JsonObject { ["p_ma"] = khoa.MaTruyCap, ["p_pc"] = lan.MachineId, ["p_nhiem_ky"] = ep }, ct).ConfigureAwait(false);
        DungLuong = r?["dung_luong"]?.GetValue<long>() ?? 0;
        _nhipLuc = DateTime.UtcNow;
        return r?["dem"]?.GetValue<long>() ?? 0;
    }

    /// <summary>Địa chỉ dự án + khóa công khai: máy chủ lấy ở cài đặt, máy con lấy phần máy chủ phát.</summary>
    private sealed record Noi_(string Url, string Khoa);
    private Noi_ NoiChu => new(Url, Secret.Unprotect(_settings.Get(KeyKhoa)));

    private async Task<List<(string Ma, string Bam, long Ver, long Co)>> MucLuc(DuPhongKhoa khoa, Noi_ noi, CancellationToken ct) =>
        (await Goi(noi, "kl_muc_luc", new JsonObject { ["p_ma"] = khoa.MaTruyCap }, ct).ConfigureAwait(false) as JsonArray ?? new JsonArray())
        .OfType<JsonObject>().Select(o => (o["m"]!.ToString(), o["b"]!.ToString(), o["v"]!.GetValue<long>(), o["n"]!.GetValue<long>())).ToList();

    private IEnumerable<List<string>> ChiaGoi(IEnumerable<(string Ma, long Ver, long Co)> ds)
    {
        var nhom = new List<string>(); long co = 0;
        foreach (var x in ds)
        {
            if (nhom.Count > 0 && co + x.Co > GoiToiDa) { yield return nhom; nhom = new(); co = 0; }
            nhom.Add(x.Ma); co += x.Co;
        }
        if (nhom.Count > 0) yield return nhom;
    }

    private async Task<List<(string Ma, byte[] Khoi)>> Tai(DuPhongKhoa khoa, Noi_ noi, List<string> ma, CancellationToken ct) =>
        (await Goi(noi, "kl_tai", new JsonObject { ["p_ma"] = khoa.MaTruyCap, ["p_bang"] = new JsonArray(ma.Select(x => (JsonNode)x).ToArray()) }, ct).ConfigureAwait(false) as JsonArray ?? new JsonArray())
        .OfType<JsonObject>().Select(o => (o["m"]!.ToString(), Convert.FromBase64String(o["d"]!.ToString()))).ToList();

    private async Task<JsonNode?> Goi(Noi_ noi, string ham, JsonObject body, CancellationToken ct)
    {
        using var q = new HttpRequestMessage(HttpMethod.Post, noi.Url + "/rest/v1/rpc/" + ham) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
        q.Headers.TryAddWithoutValidation("apikey", noi.Khoa);
        using var r = await _http.SendAsync(q, ct).ConfigureAwait(false);
        var t = await r.Content.ReadAsStringAsync(ct).ConfigureAwait(false);
        if (r.IsSuccessStatusCode) return t.Length == 0 ? null : JsonNode.Parse(t);
        throw new BusinessException(DichLoi(r.StatusCode, t));
    }

    internal static string DichLoi(HttpStatusCode ma, string t) =>
        t.Contains("KL_SAI_MA") ? "Supabase đang gắn với khóa LAN khác (khóa LAN đã đổi, hoặc nhầm dự án)."
        : t.Contains("KL_MAY_KHAC") ? "Máy khác đang là máy chủ của bản dự phòng này."
        : t.Contains("KL_MAY_CHU_MO") ? "Máy chủ vẫn đang mở (máy này không nối tới được), phần sửa giữ trên máy."
        : t.Contains("KL_NEN_CU") ? "Máy chủ vừa chép thêm dữ liệu, đang nhận lại rồi gửi."
        : t.Contains("KL_DAY") ? "Database Supabase gần đầy, tạm ngừng lưu ban đêm."
        : t.Contains("PGRST202") ? "Dự án Supabase chưa có các bảng của Kho Lạnh (kiểm lại địa chỉ dự án)."
        : ma is HttpStatusCode.Unauthorized or HttpStatusCode.Forbidden ? "Supabase từ chối khóa — chép lại «Publishable key» của đúng dự án."
        : (int)ma is 540 or 521 or 522 ? "Dự án Supabase đang tạm dừng — vào trang Supabase bấm «Resume project»."
        : $"Supabase báo lỗi {(int)ma}: {(t.Length > 160 ? t[..160] + "…" : t)}";
}
