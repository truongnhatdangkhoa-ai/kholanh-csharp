using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.DuPhong;

/// <summary>1.490 — BƯỚC 2: máy chủ phát địa chỉ + khóa cho máy con; máy chủ tắt thì máy con tự tải phần còn thiếu từ Supabase (chỉ đọc).</summary>
public sealed partial class DuPhongService
{
    /// <summary>Máy con: địa chỉ + khóa công khai nhận từ máy chủ (đã khóa theo tài khoản Windows).</summary>
    public const string KeyCon = "dp_con";

    /// <summary>Gắn vào phần LAN (gọi lại mỗi lần tạo LanService mới).</summary>
    public void Noi(LanService lan)
    {
        lan.DuPhongPhat = () => On ? new JsonObject { ["u"] = Url, ["k"] = Secret.Unprotect(_settings.Get(KeyKhoa)), ["tk"] = MangTk(TaiKhoanGhi()) } : null;
        lan.DemDuocGhi = () => ConGhi;
        lan.DemChoLay = () => DangChoLay;
        lan.DuPhongNhan = NhanCauHinh;
        lan.DuPhongTai = NhanAsync;
    }

    private void NhanCauHinh(JsonObject? o)
    {
        var moi = "";
        if (o is not null)
            try { moi = ChuanUrl(o["u"]?.ToString()) + " " + ChuanKhoa(o["k"]?.ToString()) + (o["tk"] is JsonArray { Count: > 0 } tk ? " " + Convert.ToBase64String(Encoding.UTF8.GetBytes(tk.ToJsonString())) : ""); } catch (BusinessException) { return; }
        if (Secret.Unprotect(_settings.Get(KeyCon)) != moi) _settings.Set(KeyCon, moi.Length == 0 ? "" : Secret.Protect(moi));
    }

    private Noi_? CauHinhCon() => Secret.Unprotect(_settings.Get(KeyCon)).Split(' ') is { Length: 2 or 3 } p ? new Noi_(p[0], p[1]) : null;
    /// <summary>Máy con đã nhận địa chỉ database dự phòng từ máy chủ.</summary>
    public bool ConSan => CauHinhCon() is not null;
    /// <summary>1.492: Quản trị cho tài khoản đang đăng nhập lưu khi máy chủ tắt.</summary>
    public bool ConGhi => CoTk(ConTaiKhoan(), _session.Username);
    private static bool CoTk(List<string> ds, string ten) => ten.Length > 0 && (ds.Contains(MoiTk) || ds.Contains(ten, StringComparer.OrdinalIgnoreCase));

    /// <summary>Máy con: các tài khoản được lưu, nhận từ máy chủ (bản 1.491 ghi «g» theo máy → coi như chưa có ai).</summary>
    private List<string> ConTaiKhoan()
    {
        if (Secret.Unprotect(_settings.Get(KeyCon)).Split(' ') is not { Length: 3 } p) return new();
        try { return DocTk(Encoding.UTF8.GetString(Convert.FromBase64String(p[2]))); } catch (FormatException) { return new(); }
    }

    /// <summary>
    /// So bản sao với dữ liệu máy này, chỉ tải bảng khác. Không bao giờ lùi: bản sao cũ hơn lần máy này nối máy chủ gần nhất thì bỏ qua.
    /// </summary>
    public async Task<bool> NhanAsync(CancellationToken ct = default)
    {
        if (await NhanBanSao(ct).ConfigureAwait(false) is not { } x) return false;
        try { await DemAsync(x.Lan, x.Khoa, x.Noi, x.TT, ct).ConfigureAwait(false); }
        catch (OperationCanceledException) when (ct.IsCancellationRequested) { throw; }
        catch (Exception e) { LoiDem = e is BusinessException ? e.Message : "Chưa gửi / nhận được phần lưu ban đêm: " + e.Message; _demSo = -1; }   // bản sao của máy chủ vẫn dùng được
        x.Lan.DuPhongNhanh = DemNong;
        return true;
    }

    private async Task<(LanService Lan, DuPhongKhoa Khoa, Noi_ Noi, TT TT)?> NhanBanSao(CancellationToken ct)
    {
        var lan = _lan();
        if (CauHinhCon() is not { } noi || lan.Role != LanService.RoleClient || lan.Online || lan.Serving) return null;
        var khoa = Khoa(lan);
        using var han = CancellationTokenSource.CreateLinkedTokenSource(ct); han.CancelAfter(TimeSpan.FromSeconds(12));
        var tt = await TrangThai(khoa, noi, han.Token).ConfigureAwait(false);
        if (tt is null) return null;
        var (ky, seq) = lan.MocDongBo();
        if (tt.Ky < ky || (tt.Ky == ky && tt.Seq < seq) || lan.DriveMoiHon(tt.Luc)) return null;
        if (tt.Ky == ky && tt.Seq == seq) { lan.GhiNguonDuPhong(tt.Luc); return (lan, khoa, noi, tt); }

        var cungKy = tt.Ky == ky;
        var may = _store.AllVersions().ToDictionary(x => khoa.Ma(x.DbKey, x.Sheet));
        var items = new JsonArray(); var tai = new List<(string Ma, long Ver, long Co)>();
        var lop = lan.DsLop().Select(x => khoa.Ma(x.Db, x.Sheet)).ToHashSet();   // 1.491: bảng đang mang bản đêm: số phiên bản không nói lên nội dung
        void Same(string db, string sheet) => items.Add(new JsonObject { ["db"] = db, ["sheet"] = sheet, ["same"] = true });
        foreach (var x in await MucLuc(khoa, noi, ct).ConfigureAwait(false))
        {
            if (may.TryGetValue(x.Ma, out var m))
            {
                if (cungKy && x.Ver <= m.Version && !lop.Contains(x.Ma)) { Same(m.DbKey, m.Sheet); continue; }   // máy này đã có bản bằng hoặc mới hơn
                var (json, v) = _store.ReadVersioned(m.DbKey, m.Sheet);
                if (khoa.Bam(json) == x.Bam)
                {
                    if (v == x.Ver) Same(m.DbKey, m.Sheet);
                    else items.Add(new JsonObject { ["db"] = m.DbKey, ["sheet"] = m.Sheet, ["v"] = x.Ver, ["data"] = json });
                    continue;
                }
            }
            tai.Add((x.Ma, x.Ver, x.Co));
        }
        var thieu = tai.ToDictionary(x => x.Ma, x => x.Ver);
        foreach (var goi in ChiaGoi(tai))
            foreach (var (ma, khoi) in await Tai(khoa, noi, goi, ct).ConfigureAwait(false))
            {
                var b = khoa.Mo(ma, khoi);
                if (khoa.Ma(b.Db, b.Sheet) != ma) throw new InvalidDataException("Bản dự phòng sai tên bảng.");
                thieu.Remove(ma);
                if (cungKy && !may.ContainsKey(ma) && _store.ReadVersioned(b.Db, b.Sheet).Version >= b.Ver) continue;   // máy này đã biết bảng bị xóa sau đó
                items.Add(new JsonObject { ["db"] = b.Db, ["sheet"] = b.Sheet, ["v"] = b.Ver, ["data"] = b.Json });
            }
        // máy chủ vừa chép thêm giữa chừng → bản tải về nửa cũ nửa mới, lượt sau làm lại
        if (thieu.Count > 0 || await TrangThai(khoa, noi, ct).ConfigureAwait(false) is not { } sau || sau.Ky != tt.Ky || sau.Seq != tt.Seq) return null;
        if (!await lan.ApDungDuPhong(tt.Ky, tt.Seq, items, ct).ConfigureAwait(false)) return null;
        lan.GhiNguonDuPhong(tt.Luc);
        return (lan, khoa, noi, tt);
    }

    private sealed record TT(long Ky, long Seq, DateTime Luc, long? DemSo, bool Dong);

    /// <summary>null = máy chủ chưa chép đủ lần nào trong nhiệm kỳ này (không dùng được).</summary>
    private async Task<TT?> TrangThai(DuPhongKhoa khoa, Noi_ noi, CancellationToken ct)
    {
        var r = await Goi(noi, "kl_trang_thai", new JsonObject { ["p_ma"] = khoa.MaTruyCap }, ct).ConfigureAwait(false);
        if (r?["ky_xong"] is not { } kx || r["seq"] is not { } sq || r["dong_bo"] is not { } db || kx.GetValue<long>() != r["ky"]!.GetValue<long>()) return null;
        return new TT(kx.GetValue<long>(), sq.GetValue<long>(), DateTimeOffset.FromUnixTimeMilliseconds(db.GetValue<long>()).LocalDateTime,
            r["dem_so"]?.GetValue<long>(), r["dong"]?.GetValue<bool>() == true);
    }

    /// <summary>Máy chủ thoát app: chép nốt phần vừa đổi, chờ tối đa <paramref name="ms"/> mili giây.</summary>
    public void ChepNotLucDong(int ms = 4000)
    {
        try { if (On && _lan().Serving && DateTime.UtcNow >= _choToi) { using var c = new CancellationTokenSource(ms); Task.Run(() => ChepNot(c.Token)).Wait(ms); } }
        catch { /* lần mở sau so lại từ đầu */ }
    }

    private async Task ChepNot(CancellationToken ct)
    {
        await ChayAsync(ct).ConfigureAwait(false);
        var lan = _lan();
        await Goi(NoiChu, "kl_dong", new JsonObject { ["p_ma"] = Khoa(lan).MaTruyCap, ["p_pc"] = lan.MachineId, ["p_nhiem_ky"] = lan.Epoch }, ct).ConfigureAwait(false);   // 1.491: máy con được lưu ngay
    }
}
