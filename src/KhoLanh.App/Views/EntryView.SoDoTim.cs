using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.446: kiểu chọn «2. Danh sách vị trí» của «Chọn vị trí trên sơ đồ (F4)» — bảng như Tồn theo vị trí (Vị trí, Mã hàng, Size, Đặc tính, Lô, Ngày nhập, SL tồn, Net, Trên trang),
/// tích đầu dòng / «Chọn tất cả» → thêm dòng cuối trang. 1.454: «Tất cả khu» gồm cả khu Z (chưa vị trí, ở cuối), tích được như dòng thường.
/// 1.451 (người dùng 18/12/2026): bỏ ô «Số lệnh» (Ngày nhập đã lấy theo số RO) → ô «Tìm tổng hợp» (<see cref="TimTongHop"/>) + tìm / lọc theo từng cột ở bảng.
/// Dòng thêm điền Ngày nhập theo số RO nếu trang có cột Ngày nhập. F6 = mở popup ở Danh sách vị trí, con trỏ ở ô Tìm tổng hợp.
/// </summary>
public partial class EntryView
{
    private static readonly IBrush SdLock = AppTheme.Brush("#EEF1F4"), SdLockText = AppTheme.Brush("#8A96A3");
    private static bool _sdList, _sdAllKho;
    private static string _sdQLast = "";   // ô Tìm tổng hợp — giữ trong phiên   // _sdAllKho (1.450): Danh sách vị trí đang «Tất cả kho» — giữ trong phiên

    private sealed partial class SoDoPicker
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly bool _focusQ;
        // kiểu chọn
        private Control _mapArea = new Panel(), _listArea = new Panel();
        private TextBlock? _hint;
        private readonly Button _vMap = new() { Content = "1. Sơ đồ", Padding = new Thickness(10, 2), MinWidth = 0, Name = "SdViewMap" };
        private readonly Button _vList = new() { Content = "2. Danh sách vị trí", Padding = new Thickness(10, 2), MinWidth = 0, Name = "SdViewList" };
        // danh sách vị trí
        private readonly GridModel _lm = new() { ReadOnly = true };
        private SheetGrid? _lg;
        private readonly ComboBox _lKho = new() { MinWidth = 110 }, _lKhu = new() { MinWidth = 120 };
        private readonly TextBox _lQ = new() { PlaceholderText = "Tìm tổng hợp: vị trí, mã, size, đặc tính, hợp đồng, lô, ngày nhập…", Width = 380, Name = "SdLQ" };
        private readonly CheckBox _lHide = new() { Content = "Ẩn dòng đã thêm", Name = "SdLHide", VerticalAlignment = VerticalAlignment.Center, IsChecked = true };
        private readonly Button _lAll = new() { Content = "Chọn tất cả", Name = "SdLAll" }, _lNone = new() { Content = "Bỏ chọn", Name = "SdLNone", Classes = { "ghost" } };
        private readonly Button _lAdd = new() { Classes = { "primary" }, Name = "SdLAdd" };
        private readonly TextBlock _lTot = new() { Foreground = SdMuted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _lMsg = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        private readonly Border _lMsgBox = new() { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
        private List<SoLenhChon.Line> _lines = new();
        private List<string> _lKhus = new();
        private string _lKhoSel = "", _lKhuSel = ""; private bool _lLoading;

        private bool IsList => _sdList;
        private double _listH0 = 440;

        /// <summary>1.471: mở thẳng kiểu Danh sách → cửa sổ rộng tới 1320, bảng cao hơn, trong phạm vi màn hình.</summary>
        private double OpenWidth()
        {
            if (!IsList || TopLevel.GetTopLevel(_v) is not Window owner) return 1000;
            var scr = owner.Screens.ScreenFromWindow(owner)?.WorkingArea; var sc = (owner.RenderScaling <= 0 ? 1 : owner.RenderScaling) * (AppTheme.Scale <= 0 ? 1 : AppTheme.Scale);
            _listH0 = Math.Clamp((scr?.Height ?? 768) / sc * 0.9 - 210, 380, 640);   // 210 = đầu trang + dòng nhắc + nút Đóng + thanh tiêu đề cửa sổ
            return Math.Clamp((scr?.Width ?? 1366) / sc * 0.95, 860, 1320);
        }

        /// <summary>1.471: khi cửa sổ thôi cao theo nội dung (Ui.AllowResize) thì bỏ chiều cao cố định → bảng giãn theo cửa sổ.</summary>
        private void FillListHeight(Window w) => w.PropertyChanged += (_, e) =>
        {
            if (e.Property == Window.SizeToContentProperty && w.SizeToContent == SizeToContent.Manual) _listArea.Height = double.NaN;
        };

        private void InitList()
        {
            _lKhoSel = _sdAllKho ? "" : _khoSel; _lKhuSel = "";
            _lQ.Text = _sdQLast;
            if (_focusQ) _sdList = true;
        }

        // ------------------------------------------------------------------ kiểu chọn

        private Control ViewToggle()
        {
            _vMap.Click += (_, _) => { _sdList = false; ApplyView(); };
            _vList.Click += (_, _) => { _sdList = true; ApplyView(); };
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
            p.Children.Add(Lbl("Kiểu chọn")); p.Children.Add(_vMap); p.Children.Add(_vList);
            return p;
        }

        private void ApplyView()
        {
            // lúc mở (cửa sổ cao theo nội dung): bảng cao bằng sơ đồ, mở thẳng kiểu Danh sách thì _listH0.
            // 1.471: cửa sổ đã có cỡ riêng (kéo giãn / phóng to được) → không đặt cao cố định, bảng chiếm hết chỗ trống (FillListHeight)
            if (IsList && _w is not { SizeToContent: SizeToContent.Manual }) _listArea.Height = _mapArea.IsVisible && _mapArea.Bounds.Height > 200 ? _mapArea.Bounds.Height : double.IsNaN(_listArea.Height) ? _listH0 : _listArea.Height;
            _mapArea.IsVisible = !IsList; _listArea.IsVisible = IsList;
            _vMap.Classes.Set("primary", !IsList); _vMap.Classes.Set("ghost", IsList);
            _vList.Classes.Set("primary", IsList); _vList.Classes.Set("ghost", !IsList);
            _target.Text = IsList ? "Thêm dòng mới cuối trang" : Many ? "Thêm dòng mới cuối trang" : $"Đang điền dòng {Math.Max(0, _v._grid.Row) + 1}";
            if (_hint is not null) _hint.Text = IsList
                ? "Esc: đóng · tích đầu dòng (tích ô tiêu đề = chọn hết dòng đang hiện) · dòng vàng: mã đã đủ số tồn hoặc đã thêm, dễ trùng · dòng Tìm… / nút ▾ đầu cột: lọc theo cột · khu Z (chưa vị trí) ở cuối «Tất cả khu»"
                : "Esc: đóng · popup giữ nguyên để bấm tiếp dòng sau · rê chuột lên ô để xem hàng theo sổ";
            if (IsList) ReloadList();
        }

        // ------------------------------------------------------------------ 2. Danh sách vị trí

        private Control BuildList()
        {
            // 1.451: dòng tìm + lọc ▾ theo từng cột (như các bảng khác)
            _lg = new SheetGrid(_lm) { SpareRows = 0, RowChecks = true, Filterable = true, FillSpread = true, LargeTitle = "Danh sách vị trí", EmptyText = "Không có dòng nào khớp bộ lọc." };
            _lg.RowLocked = r => r >= 0 && r < _lines.Count && _lines[r].Locked;
            _lg.CellBackground = (r, _) => r >= 0 && r < _lines.Count && _lines[r].Locked ? SdLock : r >= 0 && r < _lines.Count && Tt(_lines[r]).Muc != ChongTrung.Muc.Moi ? SdMove : null;
            _lg.CellForeground = (r, _) => r >= 0 && r < _lines.Count && _lines[r].Locked ? SdLockText : null;
            _lg.ChecksChanged += LCount;
            _lg.FilterChanged += LCount;
            _lKho.ItemsSource = new[] { "Tất cả kho" }.Concat(_khos.Select(KhoLabel)).ToList();   // 1.450: dòng đầu = mọi kho
            _lKho.SelectionChanged += (_, e) => { if (_lLoading || !ReferenceEquals(e.Source, _lKho) || _lKho.SelectedIndex < 0) return; _lKhoSel = _lKho.SelectedIndex == 0 ? "" : _khos[_lKho.SelectedIndex - 1]; _sdAllKho = _lKhoSel.Length == 0; _lKhuSel = ""; Avalonia.Threading.Dispatcher.UIThread.Post(ReloadList); };
            _lKhu.SelectionChanged += (_, e) => { if (_lLoading || !ReferenceEquals(e.Source, _lKhu) || _lKhu.SelectedIndex < 0 || _lKhu.SelectedIndex >= _lKhus.Count) return; _lKhuSel = _lKhus[_lKhu.SelectedIndex]; Avalonia.Threading.Dispatcher.UIThread.Post(ReloadList); };
            var qTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            qTimer.Tick += (_, _) => { qTimer.Stop(); ReloadList(); };
            _lQ.TextChanged += (_, _) => { _sdQLast = _lQ.Text ?? ""; qTimer.Stop(); qTimer.Start(); };
            _lQ.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; qTimer.Stop(); ReloadList(); } };
            ToolTip.SetTip(_lQ, "Gõ nhiều từ cách nhau bằng dấu cách: dòng phải có đủ các từ (ở cột bất kỳ), vd «TG1.A 170 46.H».\nNhiều nhóm cách nhau bằng dấu phẩy: khớp một trong các nhóm, vd «10208, 10211» = hàng của 2 số lệnh.\nLọc thêm theo từng cột ở dòng Tìm… / nút ▾ đầu cột.");
            _lHide.IsCheckedChanged += (_, _) => ReloadList();
            _lAll.Click += (_, _) => { if (_lg is { } g) g.SetChecked(g.ShownRows.Where(r => r < _lines.Count && Tt(_lines[r]).Muc == ChongTrung.Muc.Moi).ToList(), true); };
            _lNone.Click += (_, _) => { if (_lg is { } g) g.SetChecked(Enumerable.Range(0, _lm.RowCount), false); };
            _lAdd.Click += async (_, _) => await AddList();
            ToolTip.SetTip(_lAll, "Tích mọi dòng đang hiện, trừ dòng vàng (đã thêm / mã đã đủ số tồn). Dòng vàng cần thì tích tay.");
            ToolTip.SetTip(_lHide, "Ẩn dòng đã có trên MỌI trang kiểm kê: cùng Mã hàng + số RO + Vị trí (dòng cũ chưa lưu số RO: cùng Mã hàng + Vị trí).\nVị trí có nhiều dòng thì chỉ ẩn đúng dòng đã thêm.");

            var sel = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            sel.Children.Add(Lbl("Kho")); sel.Children.Add(_lKho); sel.Children.Add(Lbl("Khu")); sel.Children.Add(_lKhu); sel.Children.Add(_lQ);
            sel.Children.Add(_lHide);
            _lMsgBox.Child = _lMsg;
            var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; btns.Children.Add(_lAll); btns.Children.Add(_lNone); btns.Children.Add(_lAdd);
            var sum = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(btns, Dock.Right); sum.Children.Add(btns); sum.Children.Add(_lTot);
            var p = new DockPanel(); DockPanel.SetDock(sel, Dock.Top); DockPanel.SetDock(_lMsgBox, Dock.Bottom); DockPanel.SetDock(sum, Dock.Bottom);
            p.Children.Add(sel); p.Children.Add(_lMsgBox); p.Children.Add(sum);
            p.Children.Add(new Border { BorderBrush = SdLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), ClipToBounds = true, Child = _lg });
            _listArea = p;
            return p;
        }

        private void LSay(string text, string tone)
        {
            _lMsgBox.IsVisible = text.Length > 0; _lMsg.Text = text;
            var (bg, fg) = tone switch { "ok" => ("#E3F4EA", "#1E7B4A"), "warn" => ("#FFF2D6", "#9A5B00"), _ => ("#EEEBFC", "#5B4BC4") };
            _lMsgBox.Background = AppTheme.Brush(bg); _lMsg.Foreground = AppTheme.Brush(fg);
        }

        /// <summary>Dựng lại bảng Danh sách vị trí theo Kho / Khu / ô Tìm tổng hợp / «Ẩn dòng đã có trên trang» (lọc theo cột của bảng giữ nguyên).</summary>
        private void ReloadList()
        {
            if (_lg is null) return;
            _lLoading = true;
            if (_lKhoSel.Length > 0 && !_khos.Contains(_lKhoSel)) _lKhoSel = _khos[0];
            _lKho.SelectedIndex = _lKhoSel.Length == 0 ? 0 : _khos.IndexOf(_lKhoSel) + 1;
            var khus = (_lKhoSel.Length == 0 ? _khos.SelectMany(_sd.KhuList).Distinct().OrderBy(k => k, StringComparer.Ordinal) : _sd.KhuList(_lKhoSel).AsEnumerable()).ToList();
            var hasZ = _sd.B.Pos.Any(p => p.Z && p.It.Count > 0);
            _lKhus = new[] { "" }.Concat(khus).Concat(hasZ ? new[] { "Z" } : Array.Empty<string>()).ToList();
            if (!_lKhus.Contains(_lKhuSel)) _lKhuSel = "";
            _lKhu.ItemsSource = _lKhus.Select(k => k.Length == 0 ? "Tất cả khu" : k == "Z" ? "Khu Z (chưa vị trí)" : "Khu " + k).ToList();
            _lKhu.SelectedIndex = _lKhus.IndexOf(_lKhuSel);
            _lLoading = false;

            var on = OnPage(); var q = TimTongHop.Parse(_lQ.Text); var hide = _lHide.IsChecked == true;
            TinhTrung();
            // chưa thêm nhưng vị trí đã có dòng khác trên trang đang mở → chỉ báo, không ẩn
            string OnTxt(SoLenhChon.Line l) => Tt(l).Text is { Length: > 0 } t ? t : on.TryGetValue(l.P.Code, out var rs) ? $"vị trí có hàng khác (dòng {string.Join(", ", rs.Take(3).Select(r => r + 1))}{(rs.Count > 3 ? "…" : "")})" : "";
            string[] Cells(SoLenhChon.Line l) => new[]
            {
                l.P.Code, l.It.Ma, OnTxt(l), _sd.SizeOf(l.It.Ma, l.It.Ten), SoDoChon.DacTinh(l.It.Ten), SoDoChon.HopDong(l.It.Ten), l.It.Lo, _sd.NgayNhap(l.It.Lo),
                l.It.Sl.ToString("0.####", Inv), (l.It.Net != 0 ? l.It.Net : l.It.Sl * l.It.Tl).ToString("0.##", Inv), _sd.LoaiNhap(l.It.Lo),
            };
            var rows = new List<string[]>(); _lines = new();
            foreach (var l in SoLenhChon.Lines(_sd.B.Pos, Array.Empty<string>(), Array.Empty<NhapSauKk.Dong>(), false, _lKhoSel, _lKhuSel))
            {
                if (hide && Tt(l).Muc == ChongTrung.Muc.DaThem) continue;
                var c = Cells(l);
                if (!TimTongHop.Match(q, c)) continue;
                _lines.Add(l); rows.Add(c);
            }
            // 1.471: tìm lại thì giữ bề rộng cột đang có (kể cả cột người dùng tự kéo)
            _lm.Load(_lm.ColCount > 0 ? _lm.Columns.ToArray() : new[]
            {
                new GridColumn("vt", "Vị trí", 92), new GridColumn("ma", "Mã hàng", 180), new GridColumn("on", "Đã thêm", 150), new GridColumn("size", "Size", 62), new GridColumn("dt", "Đặc tính", 80), new GridColumn("hd", _v.GcMode ? EntryService.GcInv : "Hợp đồng", 110),
                new GridColumn("lo", "Lô", 160), new GridColumn("nn", "Ngày nhập", 82, "date"), new GridColumn("sl", "SL tồn", 64, "number"), new GridColumn("net", "Net", 82, "number"),
                new GridColumn("ln", "Loại nhập", 120),   // 1.486
            }, rows);
            _lg.Refresh();
            LCount();
            if (_khac is null) LSay("Chưa đọc được các trang kiểm kê khác — chỉ nhận dòng đã thêm trên trang đang mở.", "warn");
        }

        /// <summary>Dòng đã tích VÀ đang hiện (lọc theo cột ẩn dòng nào thì dòng đó không thêm), theo thứ tự đang thấy.</summary>
        private List<SoLenhChon.Line> LPicked()
        {
            if (_lg is null) return new();
            var ck = _lg.CheckedRows.ToHashSet();
            return _lg.ShownRows.Where(r => ck.Contains(r) && r < _lines.Count).Select(r => _lines[r]).Where(l => !l.Locked).ToList();
        }

        private void LCount()
        {
            var pk = LPicked();
            var n = SoLenhChon.Rows(pk, SoDoChon.Cot.Of(_v.PageCols.Select(c => c.Header)), -1, false, _sd.SizeOf).Count;
            var shown = _lg?.ShownRows.Count(r => r < _lines.Count) ?? _lines.Count;
            _lTot.Text = $"{shown} dòng đang hiện" + (shown != _lines.Count ? $" (lọc theo cột, {_lines.Count} dòng trước lọc)" : "")
                + $" · đã chọn {pk.Count} dòng ({SoLenhChon.Num(pk.Sum(l => l.It.Sl))} kiện/gói, {SoLenhChon.Num(pk.Sum(l => l.It.Net != 0 ? l.It.Net : l.It.Sl * l.It.Tl))} kg)";
            _lAdd.Content = $"Thêm {n} dòng vào trang"; _lAdd.IsEnabled = n > 0;
        }

        // ------------------------------------------------------------------ 1.472: chống nhập trùng theo mã hàng (ChongTrung)

        private readonly List<ChongTrung.Row>? _khac;   // dòng của các trang kiểm kê khác, đọc lúc mở popup; null = không đọc được
        private List<SoLenhChon.Line>? _tonAll; private ChongTrung.KetQua? _trung; private int _trungVer = -1;
        private ChongTrung.TinhTrang Tt(SoLenhChon.Line l) => _trung!.Of(l.It);
        /// <summary>Tính lại khi trang đang mở đã đổi (gõ tìm thì dùng lại kết quả cũ).</summary>
        private void TinhTrung()
        {
            if (_trung is not null && _trungVer == _v._model.Version) return;
            _tonAll ??= SoLenhChon.Lines(_sd.B.Pos, Array.Empty<string>(), Array.Empty<NhapSauKk.Dong>(), false, "", "");
            var here = ChongTrung.RowsOf("", _v.PageCols, _v._model.Snapshot());
            _trung = ChongTrung.Tinh(_tonAll, _khac is null ? here : here.Concat(_khac).ToList()); _trungVer = _v._model.Version;
        }

        /// <summary>Dòng đầu tiên sau dòng cuối có nội dung (dòng chỉ còn số RO lưu ngầm coi như trống).</summary>
        private int FirstFree() { var n = _v._model.RowCount; while (n > 0 && _v.RowEmpty(n - 1)) n--; return n; }

        /// <summary>Điền các ô + số RO lưu ngầm trong cùng 1 lần hoàn tác. Cột chỉ đọc / dòng khóa vẫn được bỏ qua như khi gõ.</summary>
        private void PutCells(List<(int R, int C, string V)> cells, IEnumerable<(int R, string Ma, string Lo)> ros)
        {
            var m = _v._model; var cc = _v.ColorCol;
            var all = cells.Where(x => x.C >= 0 && x.C < m.ColCount && !m.Columns[x.C].ReadOnly && !m.IsLocked(x.R, x.C)).ToList();
            if (cc >= 0) foreach (var (r, ma, lo) in ros) if (!m.RowLocked(r)) all.Add((r, cc, CellColors.SetRo(m.Get(r, cc), NhapSauKk.SoOf(lo), ma)));
            m.SetCells(all, force: true);
        }

        private async Task AddList()
        {
            var v = _v; var pk = LPicked(); if (pk.Count == 0) return;
            TinhTrung();
            var (nghi, loi) = _trung!.KiemThem(pk);
            if (nghi.Count > 0)
            {
                var sach = pk.Where(l => !nghi.Contains(l.It)).ToList();
                var ops = new List<string>(); if (sach.Count > 0) ops.Add($"Chỉ thêm {sach.Count} dòng không bị nghi trùng");
                ops.Add((sach.Count > 0 ? $"Vẫn thêm cả {pk.Count} dòng" : $"Vẫn thêm {pk.Count} dòng") + " (đếm thực tế có hàng thật)");
                var k = await Ui.Pick(_w!, $"{nghi.Count} dòng có thể bị nhập trùng:\n\n• " + string.Join("\n• ", loi.Take(8)) + (loi.Count > 8 ? $"\n• … và {loi.Count - 8} mã khác" : ""), "Có thể nhập trùng", ops, 620);
                if (k < 0) return;
                if (sach.Count > 0 && k == 0) pk = sach;
            }
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header)); var ngCol = NhapSauKk.NgayNhapCol(v.PageCols.Select(c => c.Header));
            var rows = SoLenhChon.Rows(pk, cot, ngCol, false, _sd.SizeOf, _sd.NgayNhap, _sd.LoaiNhap);   // 1.451: Ngày nhập theo số RO · 1.486: Loại nhập
            if (rows.Count == 0) return;
            var start = FirstFree(); var cells = new List<(int, int, string)>();
            for (var i = 0; i < rows.Count; i++) foreach (var (c, val) in rows[i]) cells.Add((start + i, c, val));
            PutCells(cells, pk.Select((l, i) => (start + i, l.It.Ma, l.It.Lo)));
            v._grid.Select(start, Math.Max(0, cot.Vt)); v._grid.Refresh();
            ReloadList();
            LSay($"Đã thêm {rows.Count} dòng từ dòng {start + 1}. Bấm Lưu (Ctrl+S) để ghi trang.", "ok");
            Render();
        }
    }
}
