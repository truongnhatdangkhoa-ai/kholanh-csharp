using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;

namespace KhoLanh.Core.TonKhoGui;

/// <summary>
/// 1.198: dựng dòng NHẬP Tồn kho An An từ phiếu xuất kho gửi. Mã kho gửi 19 ký tự → mã 21 (bảng chuyển đổi ở Số liệu cuối kỳ ưu tiên,
/// không có thì <see cref="KhoGui.AutoMa21"/> — dòng "tự đoán" để người dùng kiểm trên bảng xem trước); đặc tính theo Tên hàng / Số lô;
/// hợp đồng mặc định "NGK". Số lượng = SL xuất (kiện) của dòng phiếu; dòng xuất theo kg không chuyển được.
/// </summary>
public static class GuiNhapAnAn
{
    public sealed record Item(AnAnService.NhapLine Line, string GuiSlip, string MaGui, string Rule, string Why)
    {
        public bool Usable => Why.Length == 0;
    }

    public static List<Item> Build(IEnumerable<GuiStore.Slip> slips, GuiData d, IEnumerable<(string Gui, string Ma)> map, string hopDong = AnAnService.HopDongMacDinh)
    {
        var m = new Dictionary<string, string>();
        foreach (var (g, t) in map) { var a = KhoGui.NormMa(g); var b = KhoGui.NormMa(t); if (a.Length > 0 && b.Length > 0) m[a] = b; }
        var res = new List<Item>();
        foreach (var s in slips)
            foreach (var it in s.Items)
            {
                var gui = KhoGui.NormMa(it.MaHang); string ma = gui, rule = "", why = ""; var guess = false;
                if (it.XuatKg is > 0) why = "Dòng xuất theo kg — An An tính theo kiện, nhập tay";
                else if (!(it.SoLuongXuat > 0)) why = "SL xuất = 0";
                else if (gui.Length == 21) rule = "Đã là mã 21";
                else if (m.TryGetValue(gui, out var mm)) { ma = mm; rule = "Bảng chuyển đổi"; }
                else if (KhoGui.AutoMa21(it.MaHang, it.SoLo, it.Size) is { } a)
                {
                    if (a.Ma.Length == 0) why = a.Why; else { ma = a.Ma; rule = a.Rule; guess = true; }
                }
                var dt = d.DeriveDacTinh(it.TenHang, it.SoLo);
                if (why.Length == 0 && dt.Length == 0) why = "Không suy ra được đặc tính (Tên hàng / Số lô)";
                res.Add(new Item(new AnAnService.NhapLine(ma, dt, hopDong, it.SoLuongXuat, "", it.Size, guess), s.Id, it.MaHang, rule, why));
            }
        return res;
    }
}
