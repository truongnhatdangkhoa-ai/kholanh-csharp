using System.Globalization;
using System.Text.Json.Nodes;

namespace KhoLanh.Core.Lan;

/// <summary>
/// 1.490 — máy con dùng bản sao trên Supabase khi máy chủ tắt (bước 2 của database dự phòng, xem <c>DuPhong/DuPhongService</c>).
/// Bản sao mang đúng số phiên bản của máy chủ nên áp vào y như một lượt «nhận thay đổi»: phần đang chờ gửi của máy này được giữ nguyên,
/// máy chủ bật lại thì nối và gộp như cũ. Phần lưu ban đêm: LanService.BanDem.cs.
/// </summary>
public sealed partial class LanService
{
    /// <summary>Máy chủ: địa chỉ + khóa công khai Supabase gửi kèm lượt «changes» cho máy con (kèm các tài khoản được lưu ban đêm; null = đang tắt).</summary>
    public Func<JsonObject?>? DuPhongPhat { get; set; }
    /// <summary>Máy con: nhận địa chỉ + khóa từ máy chủ.</summary>
    public Action<JsonObject?>? DuPhongNhan { get; set; }
    /// <summary>Máy con, đang mất máy chủ: kiểm bản sao và tải phần khác về. Trả true nếu dữ liệu máy này đã bằng bản sao.</summary>
    public Func<CancellationToken, Task<bool>>? DuPhongTai { get; set; }

    /// <summary>Đầu chữ của <see cref="OfflineSource"/> khi nguồn là Supabase (khác bản Drive cá nhân).</summary>
    public const string NguonDuPhong = "Database dự phòng";
    public bool DungDuPhong => !Online && !Serving && OfflineSource.StartsWith(NguonDuPhong, StringComparison.Ordinal);

    /// <summary>1.491: đang có người lưu ban đêm → hỏi Supabase mỗi 5 giây thay vì 15.</summary>
    internal bool DuPhongNhanh { get; set; }

    private DateTime _dpToi = DateTime.MinValue; private volatile bool _dpDuoc;

    private bool LaMayCon => Enabled && Role is RoleClient or RoleStandby && !Serving;
    /// <summary>1.532: dữ liệu trên máy đã theo kịp máy chủ hoặc bản dự phòng trong phiên này (máy con vừa mở, chưa nhận được gì → false).</summary>
    public bool DaCoBanMoi => !LaMayCon || Online || _dpDuoc;
    /// <summary>
    /// 1.532: app được TỰ ghi (không phải người dùng bấm) vào bảng dùng chung không. Máy con mất máy chủ thì không: ghi trên bản cũ làm bảng nằm trong sổ chờ,
    /// <see cref="GiuLai"/> giữ luôn bản cũ, bản mới từ Supabase không vào được. Máy chủ vừa mở, chưa lấy xong bản đêm cũng chờ, để không trùng dòng với bản đêm.
    /// </summary>
    public bool DuocTuGhi => LaMayCon ? Online : !(Serving && DemChoLay?.Invoke() == true);

    private async Task MaybeDuPhong(DateTime now, CancellationToken ct)
    {
        if (DuPhongTai is not { } tai || Role != RoleClient || AwayMode || now < _dpToi) return;
        DateTime fail; lock (_state) fail = _failSince;
        if (fail == DateTime.MinValue || now - fail < T(6)) return;   // chập chờn vài giây thì chưa hỏi
        try { _dpDuoc = await tai(ct).ConfigureAwait(false); _dpToi = DateTime.Now + T(DuPhongNhanh ? 5 : 15); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch { _dpDuoc = false; _dpToi = DateTime.Now + T(120); }   // không có Internet / Supabase lỗi: đừng làm chậm việc tìm máy chủ
    }

    /// <summary>Dữ liệu máy này khớp máy chủ tới đâu: nhiệm kỳ (−1 = chưa rõ) và số thứ tự.</summary>
    internal (long Ky, long Seq) MocDongBo() =>
        (long.TryParse(_settings.Get("lan_sync_epoch"), out var k) ? k : -1, long.TryParse(_settings.Get("lan_last_seq"), out var s) ? s : 0);

    /// <summary>Đang dùng bản Drive chụp SAU lúc bản sao được chép → bản sao cũ hơn, không dùng.</summary>
    internal bool DriveMoiHon(DateTime luc) =>
        OfflineSource.Length > 0 && !OfflineSource.StartsWith(NguonDuPhong, StringComparison.Ordinal)
        && DateTime.TryParse(_settings.Get("lan_offline_at"), CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) && d > luc;

    internal void GhiNguonDuPhong(DateTime luc)
    {
        var chu = $"{NguonDuPhong} (Supabase) · máy chủ chép lần cuối {luc:HH:mm dd/MM/yyyy}";
        if (OfflineSource == chu) return;
        _settings.Set("lan_offline_at", luc.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture));
        _settings.Set("lan_offline_src", chu);
        Raise();
    }

    /// <summary>Áp bản sao (đủ mọi bảng; bảng không đổi mang cờ «same») như một lượt tải đủ từ máy chủ. False = vừa nối lại máy chủ, bỏ.</summary>
    internal async Task<bool> ApDungDuPhong(long ky, long seq, JsonArray items, CancellationToken ct)
    {
        await _pullGate.WaitAsync(ct).ConfigureAwait(false);
        try
        {
            if (Online || Serving) return false;
            using var _perf = KhoLanh.Core.TroLy.Perf.Measure("Đồng bộ LAN", "nhận từ database dự phòng");
            var do_ = new DoDongBo { Net = true, TaiDu = true };
            var changed = await ApDung(items, new(), Interlocked.Read(ref _touchSeq), true, seq, false, do_, ct).ConfigureAwait(false);
            _perf.Detail += KhoLanh.Core.TroLy.Perf.TimingMark + do_; _perf.Rows = do_.Bang;
            SetNeuDoi("lan_last_seq", seq.ToString());
            SetNeuDoi("lan_sync_epoch", ky.ToString());
            if (changed.Count > 0) try { DuLieuMoi?.Invoke(changed); } catch { /* người nghe lỗi không ảnh hưởng đồng bộ */ }
            return true;
        }
        finally { _pullGate.Release(); }
    }
}
