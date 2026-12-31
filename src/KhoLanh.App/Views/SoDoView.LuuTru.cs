using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.App.Views;

/// <summary>1.507: Phiếu In vị trí › Lưu trữ — phiếu tự lưu mỗi lần in / xuất Excel; xem lại, in lại, xuất lại, xóa.</summary>
public sealed partial class SoDoView
{
    private readonly GridModel _ltm = new() { ReadOnly = true }, _ltdm = new() { ReadOnly = true };
    private SheetGrid _ltg = null!, _ltdg = null!;
    private DanhSachChiTiet _ltSplit = null!;
    private List<SoDoService.PhieuLuu> _ltRows = new();
    private SoDoService.KkSheet? _ltK;
    // cột chỉ hiện khi danh sách đủ rộng
    private static readonly Dictionary<string, double> LtExtra = new() { ["hang"] = 80, ["cach"] = 95, ["lan"] = 65, ["by"] = 150, ["ton"] = 110 };

    private Control BuildLuuTru()
    {
        _ltg = new SheetGrid(_ltm) { SpareRows = 0, ShowTotals = false }; _ltdg = new SheetGrid(_ltdm) { SpareRows = 0, ShowTotals = false };
        _ltg.SelectionChanged += () => { if (!_loading) LtChiTiet(); };
        _ltSplit = new DanhSachChiTiet("sd-luutru", _ltg, _ltdg, 456);
        _ltSplit.FullChanged += LtFit;
        var bar = new ToolRow { Margin = new Thickness(0, 6, 0, 4) };
        if (_export)
        {
            bar.Children.Add(GopSheet());
            bar.Children.Add(Btn("🖨 In lại (A4)", LtIn, tip: "In đúng phiếu đã lưu (ngày trên phiếu = ngày đã in)"));
            bar.Children.Add(Btn("Xuất Excel lại…", LtExcel, primary: true));
        }
        if (_edit) bar.Children.Add(Btn("Xóa…", LtXoa, danger: true, tip: "Xóa phiếu đang chọn, hoặc các phiếu đã tích, khỏi Lưu trữ").Viec("m8.xoa"));
        bar.Children.Add(ToolRow.Gap()); bar.Children.Add(ToolRow.Pin(_ltSplit.Mode));
        var p = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(bar, Dock.Top);
        p.Children.Add(bar); p.Children.Add(_ltSplit);
        return p;
    }
    private void LtFit()
    {
        foreach (var c in _ltm.Columns) if (LtExtra.TryGetValue(c.Key, out var w)) c.Width = _ltSplit.Full ? w : 0;
        _ltg.Refresh();
    }
    private static string LtLoai(SoDoService.PhieuLuu p) => p.Mode == "so" ? "Có hàng" : "Ghi tay";
    private SoDoService.PhieuLuu? LtCur() => _ltg.Row >= 0 && _ltg.Row < _ltRows.Count ? _ltRows[_ltg.Row] : null;

    private async Task LtLoad()
    {
        List<SoDoService.PhieuLuu> l;
        try { l = await Task.Run(Svc.LuuTruList); }
        catch (Exception ex) { _status.Text = "Không đọc được Lưu trữ: " + Ui.Describe(ex); return; }
        var cur = LtCur()?.Id;
        _loading = true;
        try
        {
            _ltRows = l;
            _ltm.Load(new[]
            {
                new GridColumn("ts", "Ngày giờ", 125), new GridColumn("ten", "Phiếu", 180), new GridColumn("loai", "Loại", 72), new GridColumn("n", "Dòng", 58, "number"),
                new GridColumn("hang", "Có hàng", 0, "number"), new GridColumn("cach", "Đã lưu khi", 0), new GridColumn("lan", "Số lần", 0, "number"), new GridColumn("by", "Người", 0), new GridColumn("ton", "Tồn ngày", 0),
            }, l.Select(p => new[]
            {
                p.Luc.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture), p.Ten, LtLoai(p), p.Dong.ToString(CultureInfo.InvariantCulture),
                p.CoHang.ToString(CultureInfo.InvariantCulture), p.Cach, p.Lan.ToString(CultureInfo.InvariantCulture), p.By, p.NgayTon,
            }).ToList());
            LtFit();
            if (l.Count > 0) _ltg.Select(Math.Max(0, l.FindIndex(p => p.Id == cur)), 0);
        }
        finally { _loading = false; }
        LtChiTiet();
    }

    private void LtChiTiet()
    {
        _ltK = null; var p = LtCur();
        if (p is not null) try { _ltK = SoDoService.MoPhieuLuu(p); } catch (Exception ex) { _status.Text = "Không mở được phiếu đã lưu: " + Ui.Describe(ex); }
        var rows = _ltK?.Pages.SelectMany(x => x.Rows).ToList() ?? new();
        _ltdm.Load(new[] { new GridColumn("vt", "Vị trí", 118), new GridColumn("ma", "Mã hàng", 190), new GridColumn("tl", "Trọng lượng", 95), new GridColumn("sl", "Số lượng", 90), new GridColumn("ghi", "Ghi chú", 170), new GridColumn("lo", "Lô (tham khảo)", 200) },
            rows.Select(x => new[] { x.Code, x.Ma == "trống" ? "" : x.Ma, x.Tl, x.Sl, x.Ghi, x.Lo }).ToList());
        _ltdg.Refresh();
        if (p is null) { _ltSplit.SetHead("Chưa có phiếu nào", "Phiếu tự lưu vào đây mỗi lần in hoặc xuất Excel.", ""); return; }
        _ltSplit.SetHead(p.Ten, $"{p.Luc:dd/MM/yyyy HH:mm} · {p.By} · {p.Cach}" + (p.Lan > 1 ? $" ({p.Lan} lần)" : "") + (p.NgayTon.Length > 0 ? " · tồn ngày " + p.NgayTon : ""),
            p.Mode == "so" ? $"{p.Dong} dòng · {p.Dong - p.CoHang} vị trí trống" : $"{p.Dong} vị trí");
    }

    /// <summary>Lưu phiếu vừa in / xuất. Lỗi chỉ báo ở dòng trạng thái: file đã ra xong, không để việc lưu làm hỏng.</summary>
    private async Task LtLuu(SoDoService.KkSheet k, string cach)
    {
        if (!_edit) { _status.Text = "Phiếu không lưu vào Lưu trữ: tài khoản chưa có quyền Full ở Sơ đồ kho."; return; }
        try
        {
            var chup = Svc.ChupKk(k);
            await Task.Run(() => Svc.LuuTru(chup, cach));
            _status.Text = "Đã lưu phiếu vào tab Lưu trữ (" + DateTime.Now.ToString("HH:mm:ss") + ")";
        }
        catch (Exception ex) { _status.Text = "Chưa lưu được phiếu vào Lưu trữ: " + Ui.Describe(ex); }
    }

    private async Task LtIn()
    {
        if (LtCur() is not { } p || _ltK is not { } k) return;
        var gop = _gopSheet;
        await Ui.PrintVia(this, $"Phiếu in vị trí {KhoLabel(k.Kho)} khu {k.Khu}{KkSuffix(k)}", tmp => Svc.ExportKk(tmp, k, p.Luc, gop));
    }
    private async Task LtExcel()
    {
        if (LtCur() is not { } p || _ltK is not { } k) return;
        var gop = _gopSheet;
        var path = await Ui.SaveFile(this, "Xuất lại phiếu in vị trí ra Excel", Ui.SafeFileName($"Phieu in vi tri {KhoLabel(k.Kho)} khu {k.Khu}{KkSuffix(k)} {p.Luc:dd.MM.yyyy}") + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.RunNen(this, () => Svc.ExportKk(path, k, p.Luc, gop), $"Đang xuất “{Path.GetFileName(path)}”…", "Sơ đồ kho · phiếu in vị trí")) Ui.Exported(this, path);
    }
    private async Task LtXoa()
    {
        var ds = _ltg.CheckedRows.Where(r => r < _ltRows.Count).Select(r => _ltRows[r]).ToList();
        if (ds.Count == 0 && LtCur() is { } c) ds.Add(c);
        if (ds.Count == 0) return;
        if (!await Ui.Confirm(this, (ds.Count == 1 ? $"Xóa phiếu {ds[0].Ten} ({ds[0].Luc:dd/MM/yyyy HH:mm})" : $"Xóa {ds.Count} phiếu đã tích") + " khỏi Lưu trữ? Không lấy lại được. Tồn kho không đổi.", "Xóa phiếu đã lưu", "Xóa")) return;
        var ids = ds.Select(x => x.Id).ToList();
        try { var n = await Task.Run(() => Svc.XoaLuuTru(ids)); _status.Text = $"Đã xóa {n} phiếu khỏi Lưu trữ."; }
        catch (Exception ex) { await Ui.Message(this, Ui.Describe(ex), "Không xóa được"); }
        await LtLoad();
    }
}
