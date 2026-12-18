using System.Globalization;
using ClosedXML.Excel;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.KiemTraViTri;

/// <summary>
/// 1.438: module Kiểm tra vị trí (Tồn kho › Kiểm tra vị trí). CHỈ ĐỌC: mọi trang kiểm kê (như Kiểm kê › Đối chiếu) + Tồn theo vị trí / Sơ đồ kho
/// (đã áp khóa kiểm kê). Dùng 1 <see cref="KiemKeService"/> riêng nên không đụng trạng thái màn hình Kiểm kê. Quyền riêng <see cref="PermKey"/>.
/// </summary>
public sealed class KiemTraViTriService
{
    public const string PermKey = "m9vt";
    private readonly Session _session;
    private readonly AuditService _audit;
    private readonly KiemKeService _kk;

    public KiemTraViTriService(Session session, AuditService audit, KiemKeService kk) { _session = session; _audit = audit; _kk = kk; }

    public bool CanView => _session.Can(PermKey, Perm.View);
    public bool CanExport => _session.Can(PermKey, Perm.Export);

    public KiemTraViTriCore.Result R { get; private set; } = new();
    /// <summary>Đợt kiểm kê đang so: số trang + khoảng ngày đếm.</summary>
    public string DotText { get; private set; } = "";
    /// <summary>Nguồn phần mềm kho: file Tồn theo vị trí đã nạp.</summary>
    public string NguonText { get; private set; } = "";
    public bool HasSoDo { get; private set; }
    public int NLines { get; private set; }

    public void Load()
    {
        if (!CanView) throw new BusinessException("Tài khoản không có quyền xem Kiểm tra vị trí.");
        _kk.LoadData();
        var sd = _kk.SoDo;
        HasSoDo = sd.Loaded && sd.Live.Count > 0;
        NLines = _kk.Lines.Count;
        var days = _kk.Lines.Select(l => l.Ngay).Where(d => d.Length >= 10).Distinct().OrderBy(d => d, StringComparer.Ordinal).ToList();
        DotText = _kk.Pages.Count == 0 ? "Chưa có trang kiểm kê"
            : $"{_kk.Pages.Count} trang kiểm kê" + (days.Count == 0 ? "" : days.Count == 1 ? $", đếm {D(days[0])}" : $", đếm {D(days[0])} – {D(days[^1])}");
        NguonText = !HasSoDo ? "" : (sd.FileName.Length > 0 ? sd.FileName : "Tồn theo vị trí") + (sd.DataDate.Length > 0 ? $" (dữ liệu ngày {sd.DataDate})" : "");
        R = HasSoDo ? KiemTraViTriCore.Run(sd.B, _kk.Lines, sd.QcOf, ma => sd.TpcSet.Contains(ma)) : new();
    }

    /// <summary>1.449: Ngày nhập theo số RO đầu Lô (bảng nạp ở Tồn vị trí).</summary>
    public string NgayNhap(string? lo) => _kk.SoDo.NgayNhap(lo);

    private static string D(string iso) => DateTime.TryParseExact(iso[..10], "yyyy-MM-dd", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yyyy") : iso;

    /// <summary>Excel 2 sheet: Sai vị trí (để chuyển trên phần mềm kho) + Lệch số lượng (cần đếm lại), theo đúng lọc đang xem.</summary>
    public void Export(string path, string kho, string q)
    {
        if (!CanExport) throw new BusinessException("Tài khoản không có quyền xuất file Kiểm tra vị trí.");
        var sai = R.SaiViTri.Where(x => KiemTraViTriCore.Pass(x, kho, q)).ToList();
        var lech = R.LechSl.Where(x => KiemTraViTriCore.Pass(x, kho, q)).ToList();
        var loc = (kho.Length > 0 ? " · kho " + kho : "") + (q.Length > 0 ? $" · tìm «{q}»" : "");
        using var wb = new XLWorkbook();
        KiemKeService.Table(wb.AddWorksheet("Sai vi tri"), 3, new[] { "Mã hàng", "Tên hàng", "Lô", "Ngày nhập", "Vị trí trên phần mềm", "Vị trí thực tế", "Số kiện", "Ghi chú" },
            sai.Select(x => new object?[] { x.Ma, x.Ten, x.Lo, NgayNhap(x.Lo), x.Tu, x.Den, x.Kien, x.Note }),
            $"SAI VỊ TRÍ — chuyển trên phần mềm kho · {DotText} · so với {NguonText}{loc} · xuất {DateTime.Now:dd/MM/yyyy HH:mm}");
        KiemKeService.Table(wb.AddWorksheet("Lech so luong"), 3, new[] { "Mã hàng", "Tên hàng", "Lô", "Ngày nhập", "Vị trí", "Phần mềm (kiện)", "Thực tế (kiện)", "Chênh", "Ghi chú" },
            lech.Select(x => new object?[] { x.Ma, x.Ten, x.Lo, NgayNhap(x.Lo), x.Vt, x.PhanMem, x.ThucTe, x.Chenh, x.Note }),
            $"LỆCH SỐ LƯỢNG — cần đếm lại · {DotText}{loc}");
        wb.SaveInPlace(path);
        _audit.Log(_session.Username, "Kiểm tra vị trí: xuất Excel", Path.GetFileName(path));
    }
}
