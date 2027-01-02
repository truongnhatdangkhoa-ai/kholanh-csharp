using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.ChamCong;
using KhoLanh.Core.Grid;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.201 (người dùng: "dò và báo cáo nhân viên quên chấm công: có giờ vào không có giờ ra, có giờ ra không có giờ vào, làm tab riêng"):
/// tab Quên chấm liệt kê từng ngày của tháng đang xem — <see cref="CcDong.QuenCham"/> (không tính ngày có loại ngày, ngày đã chốt tay; hôm nay chưa có giờ ra thì chưa tính).
/// Bấm đúp / Enter / nút mở thẳng Chi tiết ngày của người đó để gõ giờ còn thiếu — sửa xong ngày đó tự rời danh sách.
/// </summary>
public sealed partial class ChamCongView
{
    private readonly TabItem _qTab = new() { Header = "Quên chấm" };
    private readonly GridModel _qm = new() { ReadOnly = true };
    private SheetGrid? _qg;
    private readonly ComboBox _qLoai = new() { ItemsSource = new[] { "Tất cả", "Có giờ vào, không có giờ ra", "Có giờ ra, không có giờ vào" }, SelectedIndex = 0, MinWidth = 220 };
    private readonly TextBox _qFind = new() { PlaceholderText = "Tìm mã / tên…", Width = 170 };
    private readonly TextBlock _qInfo = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private List<CcDong> _qRows = new();
    private bool _qBuilt;

    private Control BuildQuen()
    {
        _qg = new SheetGrid(_qm) { SpareRows = 0, LargeTitle = "Quên chấm công", CellBackground = (r, c) => c == 7 && r < _qRows.Count ? WarnBg : null };
        _qLoai.SelectionChanged += (_, _) => { if (!_loading) PaintQuen(); };
        _qFind.TextChanged += (_, _) => { if (!_loading) PaintQuen(); };
        _qg.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { OpenQuen(); e.Handled = true; } };
        _qg.DoubleTapped += (_, _) => OpenQuen();
        var bar = new ToolRow { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(new TextBlock { Text = "Hiện", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, 0, 6, 0) });
        bar.Children.Add(_qLoai); bar.Children.Add(_qFind);
        bar.Children.Add(ToolRow.Gap());
        bar.Children.Add(Btn("Mở Chi tiết ngày để sửa", () => { OpenQuen(); return Task.CompletedTask; }, "Bấm đúp một dòng cũng được: nhảy tới ngày đó của người đó, gõ giờ vào / giờ ra còn thiếu."));
        var top = new StackPanel { Spacing = 4, Children = { bar, _qInfo } };
        var d = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); d.Children.Add(top); d.Children.Add(Framed(_qg));
        _qBuilt = true;
        return d;
    }

    private void PaintQuen()
    {
        if (!_qBuilt) _qTab.Content = Pad(BuildQuen());
        if (_t is null) { _qRows = new(); _qm.Load(Array.Empty<GridColumn>(), new List<string[]>()); _qInfo.Text = ""; _qTab.Header = "Quên chấm"; return; }
        var all = _t.QuenCham(DateOnly.FromDateTime(DateTime.Today));
        var kind = _qLoai.SelectedIndex; var q = CcCoreText.Fold(_qFind.Text);
        _qRows = all.Where(d => (kind == 0 || d.QuenCham == (kind == 1 ? "thieu-ra" : "thieu-vao")) && (q.Length == 0 || CcCoreText.Fold(d.Nv.Ma + " " + d.Nv.Ten).Contains(q))).ToList();
        GridColumn C(string k, string h, double w, string t = "text") => new(k, h, w, t) { ReadOnly = true };
        var cols = new[] { C("ngay", "Ngày", 90), C("thu", "Thứ", 48), C("ma", "Mã NV", 70), C("ten", "Họ tên", 190), C("nhom", "Bộ phận", 80), C("vao", "Giờ vào", 76), C("ra", "Giờ ra", 76), C("tt", "Tình trạng", 230) };
        _qm.Load(cols, _qRows.Select(d => new[] { d.Ngay.ToString("dd/MM/yyyy"), CcCore.Thu(d.Ngay), d.Nv.Ma, d.Nv.Ten, d.Nv.Nhom, d.Vao, d.Ra, ChamCongService.Thang.QuenChamText(d.QuenCham) }).ToList());
        _qg?.Refresh();
        var tr = all.Count(d => d.QuenCham == "thieu-ra"); var tv = all.Count(d => d.QuenCham == "thieu-vao"); var ng = all.Select(d => d.Nv.Id).Distinct().Count();
        _qTab.Header = all.Count > 0 ? $"Quên chấm ({all.Count})" : "Quên chấm";
        _qInfo.Text = all.Count == 0 ? "Không có ngày nào quên chấm trong tháng này." : $"{all.Count} lượt quên chấm · {ng} người: {tr} ngày có giờ vào không có giờ ra · {tv} ngày có giờ ra không có giờ vào. Bấm đúp một dòng để mở Chi tiết ngày và bổ sung giờ còn thiếu.";
    }

    private void OpenQuen()
    {
        if (_t is null || _qg is null) return;
        var r = _qg.Row;
        if (r < 0 || r >= _qRows.Count) return;
        var d = _qRows[r]; var idx = _t.Nvs.FindIndex(n => n.Id == d.Nv.Id);
        if (idx < 0) return;
        _cOnly.IsChecked = false;
        OpenChiTiet(idx);
        var row = _t.Ngays.IndexOf(d.Ngay);
        if (row >= 0 && row < _cm.RowCount) _cg.Select(row, d.QuenCham == "thieu-ra" ? CRa : CVao);
    }
}
