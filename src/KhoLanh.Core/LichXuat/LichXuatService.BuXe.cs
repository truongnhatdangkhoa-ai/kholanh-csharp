using System.Text.RegularExpressions;
using KhoLanh.Core.PhieuKho;

namespace KhoLanh.Core.LichXuat;

/// <summary>
/// 1.520 — phiếu xuất khẩu mới có MỘT PHẦN thông tin xe (vd thư khác mẫu lúc duyệt chỉ đọc được số điện thoại) → điền nốt ô còn trống từ thư
/// «Thông tin xe» đã duyệt, để phiếu có đủ số như trên lịch. Không bao giờ đè ô đã có chữ.
/// </summary>
public sealed partial class LichXuatService
{
    private static readonly string[] XeBu = { "cont", "soXe", "seal", "taiXe", "sdt", "booking" };
    private static string XeSo(string? v) => Regex.Replace(v ?? "", @"[^0-9A-Za-z]", "").ToUpperInvariant();
    private static bool XeKhac(string a, string b) => XeSo(a) is { Length: > 0 } x && XeSo(b) is { Length: > 0 } y && x != y;
    private static bool XeThieu(Phieu p) => XeBu.Any(k => string.IsNullOrWhiteSpace(p.Xe.Get(k)) && !(k is "cont" or "seal" && PhieuKhoCore.IsXe(p)));

    private DateTime _buXeAt;
    /// <summary>Rà các phiếu xuất khẩu quanh ngày nhận thư, điền ô thông tin xe còn trống. Gọi lúc mở Lịch xuất / Phiếu xuất kho (tối đa 20 giây / lần) — không chờ lượt quét Gmail,
    /// vì máy đang mở có thể không phải máy quét thư.</summary>
    public List<string> BuXePhieu(bool force = false)
    {
        if (!CanPnx || !DuocTuGhi() || (!force && (DateTime.UtcNow - _buXeAt).TotalSeconds < 20)) return new();
        _buXeAt = DateTime.UtcNow;
        return ReplayXe(null);
    }

    /// <summary>Điền ô trống của <paramref name="c"/> theo <paramref name="its"/> (cũ → mới, thư mới thắng). Bỏ thư của cont / xe khác. Trả số ô đã điền.</summary>
    private static int BuOTrong(Phieu c, List<LichXuatEmail.Row> its, List<Phieu> all)
    {
        var lsx = PhieuKhoCore.LsxList(c.Lsx).Select(PhieuKhoCore.LsxNorm).ToHashSet();
        // phiếu khác của cùng LSX quanh ngày này = LSX đi nhiều chuyến → phải khớp được số cont / số xe mới điền
        var khac = all.Where(p => p.Id != c.Id && p.Loai == "xuat_khau" && Math.Abs(DayDiff(p.Ngay, c.Ngay)) <= XeNgay && PhieuKhoCore.LsxList(p.Lsx).Any(z => lsx.Contains(PhieuKhoCore.LsxNorm(z)))).ToList();
        var n = 0;
        foreach (var x in Enumerable.Reverse(its))
        {
            var t = PhieuKhoCore.ParseXeEmail(x.GhiChu).Xe; string G(string k) => t.GetValueOrDefault(k, "").Trim();
            if (XeKhac(c.Xe.Cont, G("cont"))) continue;
            var cungCont = XeSo(c.Xe.Cont).Length > 0 && XeSo(c.Xe.Cont) == XeSo(G("cont"));
            var cungXe = XeSo(c.Xe.SoXe).Length > 0 && XeSo(c.Xe.SoXe) == XeSo(G("soXe"));
            if (!cungCont && !cungXe && (khac.Count > 0 || XeKhac(c.Xe.SoXe, G("soXe")))) continue;
            // người dùng đã gõ xe / tài xế khác thư (đổi xe) → không ghép tài xế của thư với số điện thoại, số xe của người khác
            var khacXe = XeKhac(c.Xe.SoXe, G("soXe")); var khacNguoi = khacXe || XeKhac(c.Xe.Sdt, G("sdt")) || (c.Xe.TaiXe.Trim().Length > 0 && G("taiXe").Length > 0 && !c.Xe.TaiXe.Trim().Equals(G("taiXe"), StringComparison.OrdinalIgnoreCase));
            foreach (var k in XeBu)
            {
                if (G(k).Length == 0 || !string.IsNullOrWhiteSpace(c.Xe.Get(k)) || (k is "cont" or "seal" && PhieuKhoCore.IsXe(c)) || (khacNguoi && (k is "taiXe" or "sdt"))) continue;
                c.Xe.Set(k, G(k)); n++;
            }
        }
        return n;
    }
}
