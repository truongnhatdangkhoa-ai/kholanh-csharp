namespace KhoLanh.Core.Services;

/// <summary>
/// 1.326: trạng thái đồng bộ gọn cho người dùng — 5 mức + máy đơn. Ưu tiên khi trùng: Xung đột › Ngoại tuyến › Chờ gửi › Đang đồng bộ › Đã đồng bộ.
/// Hàm thuần (không đụng LanService) để test từng tổ hợp; giao diện chỉ vẽ.
/// </summary>
public static class SyncStatus
{
    public enum State { MayDon, DaDongBo, DangDongBo, ChoGui, NgoaiTuyen, XungDot }

    public record Input(bool Enabled, bool Online, bool Serving, bool Away, bool Syncing, bool Frozen, int Pending, int Conflicts, DateTime? LastSynced, string Via = "", int MayCon = 0, bool DuPhong = false, bool LuuDem = false);

    /// <param name="Muc">ok | info | warn | bad — màu Băng sạch (không chỉ dựa vào màu: luôn có nhãn chữ).</param>
    public record Result(State State, string Label, string Detail, string Muc);

    public static Result Decide(Input i)
    {
        if (!i.Enabled)
            return new(State.MayDon, "Đã lưu trên máy này", "Máy đang chạy riêng (chưa nối máy chủ): dữ liệu lưu ngay trên máy này.", "info");
        if (i.Conflicts > 0)
            return new(State.XungDot, $"{i.Conflicts} xung đột", "Có thay đổi của hai máy trùng nhau, cần người có quyền chọn bản đúng (Hệ thống › Đồng bộ › Máy chủ › Trùng sửa).", "bad");
        var offline = !i.Serving && !i.Online;
        if (offline && i.DuPhong && i.LuuDem)
            return new(State.NgoaiTuyen, i.Pending > 0 ? $"Lưu dự phòng · {i.Pending} chờ gửi" : "Lưu dự phòng",
                "Máy chủ đang tắt: phần bạn lưu được gửi lên Supabase, máy khác thấy sau ít giây. Máy chủ mở lại sẽ tự lấy về.", "warn");
        if (offline && i.DuPhong)
            return new(State.NgoaiTuyen, i.Pending > 0 ? $"Bản dự phòng · {i.Pending} chờ gửi" : "Bản dự phòng",
                "Máy chủ đang tắt: máy này đã có dữ liệu mới nhất máy chủ kịp chép lên Supabase. Phần bạn sửa được giữ trên máy, máy chủ bật lại sẽ tự gửi và gộp.", "warn");
        if (offline)
            return new(State.NgoaiTuyen, i.Pending > 0 ? $"Ngoại tuyến · {i.Pending} chờ gửi" : "Ngoại tuyến",
                i.Away ? "Máy ngoài mạng kho: làm việc bình thường, thay đổi được giữ và tự gửi khi về mạng kho."
                       : "Không nối được máy chủ: làm việc trên dữ liệu của máy này, có máy chủ lại sẽ tự gửi và gộp.",
                i.Away ? "warn" : "bad");
        if (i.Pending > 0)
            return new(State.ChoGui, $"{i.Pending} chờ gửi", "Thay đổi đang chờ gửi lên máy chủ, sẽ tự gửi trong ít giây.", "warn");
        if (i.Syncing)
            return new(State.DangDongBo, "Đang đồng bộ…", "Đang nhận / gửi dữ liệu với máy chủ.", "info");
        var at = i.LastSynced is { } d ? " " + d.ToString("HH:mm") : "";
        if (i.Frozen)
            return new(State.DangDongBo, "Đang chuyển máy chủ…", "Máy chủ đang đổi vai, vài giây nữa xong.", "info");
        return new(State.DaDongBo, "Đã đồng bộ" + (i.Serving ? "" : at),
            i.Serving ? $"Máy này là máy chủ · {i.MayCon} máy đang nối." : (i.Via == "net" ? "Nối máy chủ qua Internet." : "Nối máy chủ qua mạng LAN."), "ok");
    }
}
