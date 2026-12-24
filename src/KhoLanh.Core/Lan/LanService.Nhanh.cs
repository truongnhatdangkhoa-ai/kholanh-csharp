using System.Collections.Concurrent;
using System.Diagnostics;
using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Lan;

/// <summary>
/// 1.468 — máy yếu «đứng» đúng bằng thời gian một lượt nhận thay đổi (cham.log máy thật: 40 giây đồng bộ = 40 giây giao diện đứng), vì luồng giao diện
/// đọc bảng thì chờ lượt đó xong. Nay: giao diện / tải trang chỉ chờ có hạn rồi dùng bản đang có trên máy, đồng bộ xong thì báo (<see cref="DuLieuMoi"/>)
/// để trang tự đọc lại; áp thay đổi theo từng gói, ưu tiên thấp, nhường khi đang xuất file.
/// Ghi vẫn kiểm phiên bản ở máy chủ như cũ: sửa trên bản cũ mà máy khác đã đổi → báo trùng, không ghi đè.
/// </summary>
public sealed partial class LanService
{
    private enum DoMoi { Khong, Moi, Cu }

    // ------------------------------------------------------------------ đọc có hạn chờ

    /// <summary>App đặt: luồng đang gọi có phải luồng giao diện không (lõi không phụ thuộc giao diện).</summary>
    public static Func<bool>? LuongGiaoDien { get; set; }
    /// <summary>Luồng giao diện / tải trang chờ đồng bộ tối đa bấy nhiêu ms.</summary>
    internal int ChoToiDaMs = 1000;
    private const int ChoKhiChamMs = 100;   // lượt gần nhất đã quá hạn → các lần đọc sau chỉ chờ rất ngắn

    private static readonly AsyncLocal<bool> _docNhanh = new();
    /// <summary>Bọc việc TẢI TRANG ở luồng nền (chỉ đọc để hiện): không chờ đồng bộ quá hạn. KHÔNG dùng cho việc đọc – sửa – ghi.</summary>
    public static IDisposable DocNhanh() { var old = _docNhanh.Value; _docNhanh.Value = true; return new Thoat(() => _docNhanh.Value = old); }
    private sealed class Thoat(Action a) : IDisposable { private Action? _a = a; public void Dispose() => Interlocked.Exchange(ref _a, null)?.Invoke(); }

    private volatile bool _canMoi;      // vừa bị báo trùng → lần tải trang kế tiếp phải lấy đúng bản mới nhất
    private int _burstWait;             // số luồng đang CHỜ lượt đồng bộ (không nhường nữa)
    private readonly object _treLock = new();
    private Task? _tre; private long _treTu; private volatile bool _cham;

    private bool DocNhanhDuoc()
    {
        if (!(LuongGiaoDien?.Invoke() == true || (_docNhanh.Value && !_canMoi))) return false;
        // Máy chưa từng nhận đủ dữ liệu của máy chủ (mới cài / vừa nối lại / vừa trả vai) → bản trên máy chưa dùng được, phải chờ như cũ
        return _settings.Get("lan_sync_epoch").Length > 0 && long.TryParse(_settings.Get("lan_last_seq"), out var s) && s > 0;
    }

    private DoMoi FreshCoHan()
    {
        Task t; long tu;
        lock (_treLock)
        {
            if (_tre is not { IsCompleted: false })
            {
                _treTu = DateTime.UtcNow.Ticks;
                _tre = Task.Run(async () =>
                {
                    var sw = Stopwatch.StartNew();
                    try { await Pull(CancellationToken.None, full: false, burst: true).ConfigureAwait(false); Interlocked.Increment(ref FreshPulls); }
                    catch { /* lỗi mạng: dùng bản trên máy */ }
                    _cham = sw.ElapsedMilliseconds > ChoToiDaMs;
                });
            }
            t = _tre; tu = _treTu;
        }
        var con = (_cham ? Math.Min(ChoKhiChamMs, ChoToiDaMs) : ChoToiDaMs) - (DateTime.UtcNow.Ticks - tu) / TimeSpan.TicksPerMillisecond;
        if (!t.IsCompleted && (con <= 0 || !t.Wait((int)con))) { _cham = true; return DoMoi.Cu; }
        return FreshTu(tu) ? DoMoi.Moi : DoMoi.Cu;
    }

    /// <summary>Đồng bộ vừa mang về thay đổi ở các database mà giao diện đã đọc bằng bản cũ → trang đang mở nên đọc lại. Gọi ở luồng nền.</summary>
    public event Action<IReadOnlyCollection<string>>? DuLieuMoi;
    private readonly ConcurrentDictionary<string, long> _docCu = new();   // database đã trả bản cũ → lúc đọc gần nhất
    private void NoteCu(string db) => _docCu[db] = DateTime.UtcNow.Ticks;

    private void BaoDuLieuMoi(HashSet<string> changed, long sentAt)
    {
        _canMoi = false;
        if (_docCu.IsEmpty) return;
        var hit = changed.Where(_docCu.ContainsKey).ToList();
        foreach (var (db, at) in _docCu) if (at <= sentAt || hit.Contains(db)) _docCu.TryRemove(db, out _);
        if (hit.Count > 0) try { DuLieuMoi?.Invoke(hit); } catch { /* người nghe lỗi không ảnh hưởng đồng bộ */ }
    }

    // Máy chủ vừa khởi động lại / đổi nhiệm kỳ (vd phục hồi từ sao lưu): số phiên bản cũ có thể trùng số mà khác nội dung. Bảng đọc bằng bản cũ trong
    // lúc đó được nhớ theo NỘI DUNG; trước khi ghi phải nhận xong nhiệm kỳ mới và nội dung còn y như lúc đọc.
    private readonly ConcurrentDictionary<string, string> _docNhiemKyCu = new();
    private void NoteNhiemKyCu(string db, string sheet, string json)
    {
        if (_settings.Get("lan_sync_epoch") != _serverEpoch.ToString()) _docNhiemKyCu[K(db, sheet)] = json;
        else _docNhiemKyCu.TryRemove(K(db, sheet), out _);
    }

    private void KiemNhiemKyCu(string db, IEnumerable<string> sheets)
    {
        var ds = sheets.Where(s => _docNhiemKyCu.ContainsKey(K(db, s))).ToList();
        if (ds.Count == 0) return;
        Interlocked.Increment(ref _burstWait);
        try { Task.Run(() => Pull(CancellationToken.None, full: false, burst: true)).GetAwaiter().GetResult(); }
        catch { /* kiểm ngay dưới */ }
        finally { Interlocked.Decrement(ref _burstWait); }
        if (!Online) return;   // mất máy chủ → vào sổ chờ, máy chủ gộp 3 chiều như cũ
        if (_settings.Get("lan_sync_epoch") != _serverEpoch.ToString()) throw new BusinessException("Đang nhận dữ liệu mới từ máy chủ — bấm lưu lại sau giây lát.");
        foreach (var s in ds)
        {
            var (json, v) = _store.ReadVersioned(db, s);
            if (!_docNhiemKyCu.TryGetValue(K(db, s), out var doc) || doc != json) { _canMoi = true; throw new SheetConflictException(db, s); }
            _readVersions[K(db, s)] = v; _docNhiemKyCu.TryRemove(K(db, s), out _);
        }
    }

    // ------------------------------------------------------------------ nhường khi xuất file

    private int _nhuongN; private long _nhuongTu;
    /// <summary>Bọc việc nặng của người dùng (xuất Excel…): đồng bộ nền hoãn / dừng giữa các gói tới khi xong (tối đa 2 phút).</summary>
    public IDisposable Nhuong()
    {
        if (Interlocked.Increment(ref _nhuongN) == 1) Interlocked.Exchange(ref _nhuongTu, DateTime.UtcNow.Ticks);
        return new Thoat(() => Interlocked.Decrement(ref _nhuongN));
    }
    private bool DangNhuong => Volatile.Read(ref _nhuongN) > 0 && DateTime.UtcNow.Ticks - Interlocked.Read(ref _nhuongTu) < T(120).Ticks;

    // ------------------------------------------------------------------ áp thay đổi theo gói

    private const int GoiBang = 50; private const int GoiChu = 1_000_000;

    /// <summary>Áp các bảng nhận về theo từng gói (mỗi gói 1 giao dịch, nhả khóa giữa các gói để thao tác lưu của người dùng chen vào được).
    /// Dừng giữa chừng không sao: mốc <c>lan_last_seq</c> chỉ ghi sau khi áp hết → lượt sau nhận lại. Trả các database có nội dung đổi.</summary>
    private async Task<HashSet<string>> ApDung(JsonArray items, Dictionary<string, (string? Data, long V)> resolved, long stamp, bool taiDu, long seq, bool burst, DoDongBo do_, CancellationToken ct)
    {
        var changed = new HashSet<string>(StringComparer.Ordinal);
        var got = new HashSet<string>(StringComparer.Ordinal);
        var goi = new List<ModuleStore.SheetRow>(); long chu = 0; var dau = true;
        var have = _store.AllVersions().ToDictionary(x => K(x.DbKey, x.Sheet), x => x.Version);
        async Task Day()
        {
            if (goi.Count == 0) return;
            if (!burst)
            {
                if (!dau) await Task.Delay(20, ct).ConfigureAwait(false);   // hở một nhịp cho lệnh ghi khác
                while (DangNhuong && Volatile.Read(ref _burstWait) == 0) await Task.Delay(50, ct).ConfigureAwait(false);
            }
            dau = false;
            GhiGoi(goi); goi.Clear(); chu = 0;
        }
        foreach (var it in items.OfType<JsonObject>())
        {
            var db = it["db"]!.ToString(); var sheet = it["sheet"]!.ToString(); var k = K(db, sheet);
            got.Add(k);
            if (it["same"]?.GetValue<bool>() == true) { do_.Bang++; do_.Giong++; continue; }   // 1.488: máy chủ đã so mã băm, giống hệt bản trên máy
            var r = resolved.TryGetValue(k, out var rs) ? new ModuleStore.SheetRow(db, sheet, rs.V, rs.Data) : new ModuleStore.SheetRow(db, sheet, it["v"]!.GetValue<long>(), it["data"]?.ToString());
            do_.Bang++; do_.Chu += r.Data?.Length ?? 0; do_.Lon(k, r.Data?.Length ?? 0);
            if (goi.Count > 0 && chu + (r.Data?.Length ?? 0) > GoiChu) await Day().ConfigureAwait(false);
            goi.Add(r); chu += r.Data?.Length ?? 0;
            if (goi.Count >= GoiBang) await Day().ConfigureAwait(false);
        }
        await Day().ConfigureAwait(false);
        // Tải lại toàn bộ: bảng cục bộ không có trên máy chủ thì xóa — TRỪ bảng có phiên bản mới hơn mốc máy chủ vừa báo
        // (vừa ghi xong sau khi máy chủ lập câu trả lời; xóa nhầm thì lần sửa kế tiếp lúc mất máy chủ mất bản gốc → gộp nhân đôi dòng).
        if (taiDu)
            lock (_dataLock)
            {
                var giu = GiuLai(stamp);
                var bo = _store.AllVersions().Where(x => !got.Contains(K(x.DbKey, x.Sheet)) && !giu(K(x.DbKey, x.Sheet)) && x.Version <= seq)
                    .Select(x => new ModuleStore.SheetRow(x.DbKey, x.Sheet, 0, null)).ToList();
                _store.SetExactMany(bo);
                foreach (var x in bo) changed.Add(x.DbKey);
            }
        return changed;

        void GhiGoi(List<ModuleStore.SheetRow> ds)
        {
            // lượt có người đang chờ thì chạy bình thường; lượt nền / đã quá hạn chờ → ưu tiên thấp
            using var _ = !burst || (_cham && Volatile.Read(ref _burstWait) == 0) ? LowPriority.Scope() : null;
            var sw = Stopwatch.StartNew();
            lock (_dataLock)
            {
                do_.ChoKhoa += sw.ElapsedMilliseconds; sw.Restart();
                var giu = GiuLai(stamp);
                var ghi = ds.Where(r => !giu(K(r.DbKey, r.Sheet)) && !GiongTrenMay(r)).ToList();
                do_.Ghep += sw.ElapsedMilliseconds; sw.Restart();
                _store.SetExactMany(ghi);
                do_.Dia += sw.ElapsedMilliseconds; do_.Ghi += ghi.Count;
                foreach (var r in ghi) changed.Add(r.DbKey);
            }
        }

        // cùng phiên bản + cùng nội dung (bảng do chính máy này vừa lưu; tải lại toàn bộ sau khi máy chủ khởi động lại) → khỏi ghi đĩa
        bool GiongTrenMay(ModuleStore.SheetRow r)
        {
            if (have.TryGetValue(K(r.DbKey, r.Sheet), out var v) ? v != r.Version && !_touched.ContainsKey(K(r.DbKey, r.Sheet)) : r.Data is not null && !_touched.ContainsKey(K(r.DbKey, r.Sheet))) return false;
            var (json, lv) = _store.ReadVersioned(r.DbKey, r.Sheet);
            return lv == r.Version && (r.Data is null ? !Exists(r.DbKey, r.Sheet) : json == r.Data && Exists(r.DbKey, r.Sheet));
        }
    }

    /// <summary>Bảng đang chờ gửi, hoặc vừa ghi bản mới hơn phản hồi này (ghi / đọc trong lúc chờ phản hồi): giữ bản của mình. Gọi trong <c>_dataLock</c>.</summary>
    private Func<string, bool> GiuLai(long stamp)
    {
        var pending = PendingKeys();
        return k => pending.Contains(k) || (_touched.TryGetValue(k, out var t) && t > stamp);
    }

    // ------------------------------------------------------------------ mốc đồng bộ (bớt ghi đĩa khi không có gì đổi)

    private DateTime? _syncedAt; private DateTime _syncedGhi;
    private void SetNeuDoi(string key, string value) { if (_settings.Get(key) != value) _settings.Set(key, value); }
    /// <summary>Giờ đồng bộ gần nhất: giữ trong bộ nhớ, ghi xuống đĩa tối đa 1 lần / phút (trước: mỗi lượt 15 giây ghi 3 lần dù không có gì mới).</summary>
    private void GhiLucDongBo()
    {
        var now = DateTime.Now; _syncedAt = now;
        if (now - _syncedGhi < TimeSpan.FromMinutes(1)) return;
        _syncedGhi = now; _settings.Set("lan_synced_at", now.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
    }

    // ------------------------------------------------------------------ đo từng phần (cham.log)

    internal sealed class DoDongBo
    {
        public bool Net, TaiDu, MatNoi; public long Mang, Ghep, ChoKhoa, Dia, Chu; public int Bang, Ghi, Giong;
        private readonly List<(string K, long N)> _lon = new();
        public void Lon(string k, long n) { if (n < 100_000) return; _lon.Add((k, n)); if (_lon.Count > 3) _lon.Remove(_lon.MinBy(x => x.N)); }
        private static string S(double v) => v.ToString("0.0", CultureInfo.InvariantCulture);
        public override string ToString() =>
            $"{(Net ? "Internet" : "LAN")}{(TaiDu ? " · tải đủ" : "")}{(MatNoi ? " · mất nối" : "")} · mạng {S(Mang / 1000.0)} s · ghép {S(Ghep / 1000.0)} s · ghi đĩa {S(Dia / 1000.0)} s"
            + (ChoKhoa >= 100 ? $" · chờ khóa {S(ChoKhoa / 1000.0)} s" : "")
            + $" · {Bang} bảng ({(Giong > 0 ? $"giống {Giong}, " : "")}ghi {Ghi}) {S(Chu / 1e6)} MB"
            + (_lon.Count > 0 ? " · lớn: " + string.Join(", ", _lon.OrderByDescending(x => x.N).Select(x => $"{x.K} {S(x.N / 1e6)}")) : "");
    }
}
