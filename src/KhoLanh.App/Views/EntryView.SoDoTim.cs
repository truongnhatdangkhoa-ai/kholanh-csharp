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
/// 1.446 (người dùng duyệt mẫu 17/12/2026): phần thêm của «Chọn vị trí trên sơ đồ (F4)».
/// • Ô «Số lệnh» (chỉ trang kiểm kê): gõ / dán số lệnh → ô có hàng của số lệnh tô cam, nút dãy ghi số ô, tự nhảy tới ô đầu, chọn sẵn các ô;
///   «Chỉ lấy hàng của số lệnh đang tìm» = dòng thêm chỉ gồm hàng của số lệnh đó (Ghi chú «nhập sau KK · 5RO-…» để không thêm trùng), «Chọn tất cả ô của số lệnh».
/// • Kiểu chọn «2. Danh sách vị trí»: bảng như Tồn theo vị trí (Vị trí, Mã hàng, Size, Đặc tính, Lô, SL tồn, Net, Trên trang), tích đầu dòng / «Chọn tất cả» → thêm dòng cuối trang.
///   Dòng khu Z và dòng số lệnh đã thêm: xám, không tích được; dòng nghi trùng hàng đã đếm: vàng.
/// Ngày nhập: để mặc định của trang (hôm nay) — người dùng sẽ đề xuất cách lấy ngày sau. Lõi: <see cref="SoLenhChon"/>.
/// </summary>
public partial class EntryView
{
    private static readonly IBrush SdTim = AppTheme.Brush("#FFE3D3"), SdTimLine = AppTheme.Brush("#C2410C"),
        SdLock = AppTheme.Brush("#EEF1F4"), SdLockText = AppTheme.Brush("#8A96A3"), SdTrung = AppTheme.Brush("#FFF2D6");
    private static string _sdSoLast = "";
    private static bool _sdList, _sdGhi = true, _sdOnlySo = true, _sdAllKho;   // _sdAllKho (1.450): Danh sách vị trí đang «Tất cả kho» — giữ trong phiên

    private sealed partial class SoDoPicker
    {
        private static readonly CultureInfo Inv = CultureInfo.InvariantCulture;
        private readonly List<(string Vt, string Ngay, string Ma, string Ghi, double Con, string Page)>? _kk;
        private readonly bool _focusSo;
        // tìm số lệnh
        private readonly TextBox _so = new() { Watermark = "Gõ hoặc dán số lệnh: 5RO-010208 hoặc 10208, nhiều số cách nhau bằng dấu phẩy", Width = 430, Name = "SdSo" };
        private readonly CheckBox _ghi = new() { Content = "Ghi chú «nhập sau KK · số lệnh»", VerticalAlignment = VerticalAlignment.Center, Name = "SdGhi" };
        private readonly TextBlock _soInfo = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = SdMuted, Margin = new Thickness(0, 4, 0, 0) };
        private readonly CheckBox _onlySo = new() { Content = "Chỉ lấy hàng của số lệnh đang tìm", Name = "SdOnlySo" };
        private readonly Button _allTim = new() { Name = "SdAllTim", HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center };
        private List<string> _tim = new();
        private List<NhapSauKk.Dong> _dongs = new();
        private Dictionary<string, int> _tCodes = new(StringComparer.Ordinal);
        private int _khuZ;
        // kiểu chọn
        private Control _mapArea = new Panel(), _listArea = new Panel();
        private TextBlock? _hint;
        private readonly Button _vMap = new() { Content = "1. Sơ đồ", Padding = new Thickness(10, 2), MinWidth = 0, Name = "SdViewMap" };
        private readonly Button _vList = new() { Content = "2. Danh sách vị trí", Padding = new Thickness(10, 2), MinWidth = 0, Name = "SdViewList" };
        // danh sách vị trí
        private readonly GridModel _lm = new() { ReadOnly = true };
        private SheetGrid? _lg;
        private readonly ComboBox _lKho = new() { MinWidth = 110 }, _lKhu = new() { MinWidth = 120 };
        private readonly TextBox _lQ = new() { Watermark = "Lọc vị trí, mã hàng, lô", Width = 200 };
        private readonly CheckBox _lOnlyTim = new() { Content = "Chỉ dòng của số lệnh đang tìm", VerticalAlignment = VerticalAlignment.Center, Name = "SdLOnlyTim" };
        private readonly CheckBox _lHide = new() { Content = "Ẩn dòng đã có trên trang", VerticalAlignment = VerticalAlignment.Center, IsChecked = true };
        private readonly Button _lAll = new() { Content = "Chọn tất cả", Name = "SdLAll" }, _lNone = new() { Content = "Bỏ chọn", Classes = { "ghost" } };
        private readonly Button _lAdd = new() { Classes = { "primary" }, Name = "SdLAdd" };
        private readonly TextBlock _lTot = new() { Foreground = SdMuted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _lMsg = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        private readonly Border _lMsgBox = new() { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 8, 0, 0), IsVisible = false };
        private List<SoLenhChon.Line> _lines = new();
        private List<string> _lKhus = new();
        private string _lKhoSel = "", _lKhuSel = ""; private bool _lLoading;

        private bool IsList => _sdList;
        private bool TimOn => _kk is not null && _tim.Count > 0;
        private bool TimOnly => TimOn && _onlySo.IsChecked == true;
        private Dictionary<int, int> TimDay => TimOn ? SoLenhChon.DayCounts(_dongs, _khoSel, _khuSel) : new();

        private void InitTim()
        {
            _ghi.IsChecked = _sdGhi; _onlySo.IsChecked = _sdOnlySo;
            _lKhoSel = _sdAllKho ? "" : _khoSel; _lKhuSel = "";
            if (_kk is null) return;
            _so.Text = _sdSoLast; _tim = NhapSauKk.TimOf(_sdSoLast);
            _lOnlyTim.IsChecked = _tim.Count > 0;
        }

        // ------------------------------------------------------------------ ô Số lệnh

        private Control BuildSoBox()
        {
            var find = new Button { Content = "Tìm", Name = "SdSoFind" }; var unfind = new Button { Content = "Bỏ tìm", Classes = { "ghost" } };
            ToolTip.SetTip(_so, "Lấy mọi dòng trong Tồn theo vị trí có Lô bắt đầu bằng số lệnh này. Gõ đủ 5RO-010208 hoặc chỉ phần số 10208; nhiều số cách nhau bằng dấu phẩy, dấu cách hoặc xuống dòng. Enter = tìm.");
            ToolTip.SetTip(_ghi, "Ghi chú của dòng thêm = «nhập sau KK · 5RO-…»: app nhận ra dòng đã thêm, mở lại không thêm lần nữa.");
            find.Click += (_, _) => FindSo();
            unfind.Click += (_, _) => { _so.Text = ""; FindSo(); };
            _so.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; FindSo(); } };
            _ghi.IsCheckedChanged += (_, _) => _sdGhi = _ghi.IsChecked == true;
            _onlySo.IsCheckedChanged += (_, _) => { _sdOnlySo = _onlySo.IsChecked == true; Render(); };
            ToolTip.SetTip(_onlySo, "Bật: bấm / thêm ô có số lệnh đang tìm chỉ lấy hàng của số lệnh đó (hàng cũ đã đếm trong ô không lặp lại). Tắt: như thường (cả ô theo sổ).");
            _allTim.Click += (_, _) =>
            {
                if (_many.IsChecked != true) _many.IsChecked = true;
                foreach (var c in _tCodes.Where(kv => kv.Value > 0).Select(kv => kv.Key)) _picked.Add(c);
                Render();
            };
            var row = new WrapPanel { ItemSpacing = 8, LineSpacing = 6 };
            row.Children.Add(Lbl("Số lệnh")); row.Children.Add(_so); row.Children.Add(find); row.Children.Add(unfind); row.Children.Add(_ghi);
            var box = new StackPanel(); box.Children.Add(row); box.Children.Add(_soInfo);
            return new Border { Background = AppTheme.Brush("#FFF7F2"), BorderBrush = AppTheme.Brush("#F5C9AE"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 8), Margin = new Thickness(0, 0, 0, 8), Child = box };
        }

        private void FindSo()
        {
            _sdSoLast = (_so.Text ?? "").Trim(); _tim = NhapSauKk.TimOf(_sdSoLast);
            _picked.Clear(); _warn = ""; _msgBox.Tag = null;
            _lLoading = true; _lOnlyTim.IsChecked = _tim.Count > 0; _lLoading = false;
            RebuildTim(jump: true, pick: true);
            if (IsList) ReloadList();
            Render();
        }

        /// <summary>Ghép lại hàng của số lệnh đang tìm: dòng đã thêm (cả trang đang sửa, chưa lưu) + nghi trùng hàng đã đếm.
        /// <paramref name="jump"/>: sơ đồ nhảy tới ô đầu; <paramref name="pick"/>: chuyển «Chọn nhiều» + chọn sẵn các ô còn hàng chưa thêm (bỏ ô nghi trùng).</summary>
        private void RebuildTim(bool jump, bool pick)
        {
            if (!TimOn) { _dongs = new(); _tCodes = new(StringComparer.Ordinal); _khuZ = 0; return; }
            var cur = PageRows();
            var added = NhapSauKk.AddedOf(_kk!.Select(x => (x.Vt, x.Ma, x.Ghi)).Concat(cur.Select(x => (x.Vt, x.Ma, x.Ghi))));
            var pid = _v._page?.Id ?? "";
            _dongs = SoLenhChon.Dongs(_sd.B.Pos, _tim, added, _kk!.Where(x => x.Page != pid).Select(x => (x.Vt, x.Ma, x.Ghi, x.Con)).Concat(cur));
            _tCodes = SoLenhChon.Codes(_dongs);
            _khuZ = SoLenhChon.KhuZ(_sd.B.Pos, _tim);
            if (jump && SoLenhChon.First(_dongs) is { } f && _khos.Contains(f.Kho))
            {
                _loading = true;
                _khoSel = f.Kho; _kho.SelectedIndex = _khos.IndexOf(_khoSel);
                _khuSel = f.Khu; FillKhu(); _day = f.D;
                _loading = false;
            }
            if (pick)
            {
                foreach (var c in _dongs.Where(d => !d.Added && d.Trung.Length == 0).Select(d => d.Code)) _picked.Add(c);
                if (_tCodes.Values.Any(n => n > 0) && _many.IsChecked != true) _many.IsChecked = true;
            }
        }

        /// <summary>Dòng của trang đang sửa (chưa lưu): vị trí, mã, ghi chú, còn lại — để biết dòng đã thêm + nghi trùng.</summary>
        private List<(string Vt, string Ma, string Ghi, double Con)> PageRows()
        {
            var m = _v._model; var vtC = EntryRules.VtCol(_v.PageCols); var cot = SoDoChon.Cot.Of(_v.PageCols.Select(c => c.Header));
            var pc = KiemKeCore.PageCols(_v.PageCols.Select(c => c.Header));
            string G(int r, string k) => pc.TryGetValue(k, out var ci) ? m.Get(r, ci) : "";
            return Enumerable.Range(0, m.RowCount).Select(r => (Vt: m.Get(r, vtC), Ma: cot.Ma >= 0 ? m.Get(r, cot.Ma) : "", Ghi: cot.Ghi >= 0 ? m.Get(r, cot.Ghi) : "",
                Con: NhapSauKk.ConLai(G(r, "sk"), G(r, "xs"), G(r, "sc")))).Where(x => x.Vt.Trim().Length > 0).ToList();
        }

        private string TimTip(string code)
        {
            if (!TimOn) return "";
            var ds = _dongs.Where(d => d.Code == code).ToList(); if (ds.Count == 0) return "";
            return "\nSố lệnh đang tìm:\n" + string.Join("\n", ds.Select(d => $"{d.So} · {_sd.ShowMa(d.Ma, d.Ten, true)} · {SoLenhChon.Num(d.Sl)} {d.Dv}"
                + (d.Added ? " · đã thêm" : d.Trung.Length > 0 ? " · ⚠ " + d.Trung : "")));
        }

        /// <summary>Phần số lệnh của bảng bên phải (sau mỗi lần vẽ sơ đồ): câu báo, «Chọn tất cả ô của số lệnh», nhãn nút thêm.</summary>
        private void RenderTimBar()
        {
            _soInfo.Text = _kk is null ? "" : TimOn ? SoLenhChon.Info(_tim, _dongs, _khuZ) : "Gõ số lệnh rồi Enter: ô có hàng của số lệnh tô cam, chọn sẵn để thêm cuối trang.";
            _soInfo.Foreground = TimOn && _dongs.Count == 0 ? SdMoveLine : TimOn ? SdTimLine : SdMuted;
            var nOpen = _tCodes.Count(kv => kv.Value > 0);
            _onlySo.IsVisible = TimOn;
            _allTim.IsVisible = TimOn && nOpen > 0;
            _allTim.Content = $"Chọn tất cả ô của số lệnh ({nOpen})";
            if (TimOnly && Many && _picked.Count > 0)
            {
                var (ds, other) = SoLenhChon.SplitTim(_picked, _dongs);
                var n = ds.Count + other.Count;
                _add.Content = $"Thêm {n} dòng ({_picked.Count} ô) vào trang";
                var tr = ds.Count(d => d.Trung.Length > 0);
                if (tr > 0 && _warn.Length == 0 && _msgBox.Tag is null) { Say($"⚠ {tr} dòng đang chọn nghi trùng hàng đã đếm (cùng mã, cùng tầng). Bỏ chọn ô đó nếu đã đếm rồi.", "warn"); _msgBox.Tag = "keep"; }
            }
        }

        /// <summary>«Điền dòng đang chọn» + chỉ số lệnh: điền hàng chưa thêm của số lệnh ở ô này vào dòng <paramref name="r"/> (nhiều mã → chèn dòng dưới).</summary>
        private void FillTim(string code, int r)
        {
            var v = _v; var ds = _dongs.Where(d => d.Code == code && !d.Added).ToList();
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header)); var ngCol = NhapSauKk.NgayNhapCol(v.PageCols.Select(c => c.Header));
            if (ds.Count > 1) v._model.InsertRows(r + 1, ds.Count - 1);
            var cells = new List<(int, int, string)>();
            for (var i = 0; i < ds.Count; i++) foreach (var (c, val) in SoLenhChon.DongCells(cot, ngCol, ds[i], _ghi.IsChecked == true, _sd.SizeOf)) cells.Add((r + i, c, val));
            v._model.SetCells(cells);
            var next = SoDoChon.NextEmpty(v._model.RowCount, v.RowEmpty, r + ds.Count);
            v._grid.Select(next, Math.Max(0, cot.Vt)); v._grid.Refresh();
            RebuildTim(jump: false, pick: false);
            Say($"Đã điền {ds.Count} dòng hàng của số lệnh {string.Join(", ", ds.Select(d => d.So).Distinct())} ở {code} vào dòng {r + 1}. Con trỏ xuống dòng {next + 1}.", "ok");
            _msgBox.Tag = "keep"; Render();
        }

        /// <summary>«Chọn nhiều» + chỉ số lệnh: ô có số lệnh → các dòng hàng chưa thêm của số lệnh; ô khác → như thường (bỏ vị trí đã có trên trang).</summary>
        private void AddPickedTim()
        {
            var v = _v; var on = OnPage();
            var (ds, other) = SoLenhChon.SplitTim(_picked, _dongs);
            var (oAdd, oSkip) = SoDoChon.SplitPicked(other, on);
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header)); var ngCol = NhapSauKk.NgayNhapCol(v.PageCols.Select(c => c.Header));
            var rows = ds.Select(d => SoLenhChon.DongCells(cot, ngCol, d, _ghi.IsChecked == true, _sd.SizeOf)).ToList();
            if (oAdd.Count > 0) rows.AddRange(SoDoChon.RowsOf(_sd.B.ByCode, oAdd, _withSo.IsChecked == true, View()).Select(x => SoDoChon.Cells(cot, x, _sd.SizeOf)));
            if (rows.Count == 0) { Say("Không thêm dòng nào: hàng của số lệnh ở các ô đã chọn đều đã thêm vào trang.", "warn"); _msgBox.Tag = "keep"; Render(); return; }
            var start = v._model.UsedRows(); var cells = new List<(int, int, string)>();
            for (var i = 0; i < rows.Count; i++) foreach (var (c, val) in rows[i]) cells.Add((start + i, c, val));
            v._model.SetCells(cells);
            v._grid.Select(start, Math.Max(0, cot.Vt)); v._grid.Refresh();
            var nCodes = _picked.Count; _picked.Clear();
            RebuildTim(jump: false, pick: false);
            Say($"Đã thêm {rows.Count} dòng ({nCodes} ô) từ dòng {start + 1}: {ds.Count} dòng hàng của số lệnh ({SoLenhChon.Num(ds.Sum(d => d.Sl))})"
                + (oAdd.Count > 0 ? $", {oAdd.Count} ô khác theo sổ" : "") + (oSkip.Count > 0 ? $", bỏ qua {oSkip.Count} vị trí đã có trên trang" : "") + ". Bấm Lưu (Ctrl+S) để ghi trang.", "ok");
            _msgBox.Tag = "keep"; Render();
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
            // bảng cao bằng sơ đồ (cửa sổ không nhảy kích thước khi đổi kiểu); mở thẳng kiểu Danh sách thì 440
            if (IsList) _listArea.Height = _mapArea.IsVisible && _mapArea.Bounds.Height > 200 ? _mapArea.Bounds.Height : double.IsNaN(_listArea.Height) ? 440 : _listArea.Height;
            _mapArea.IsVisible = !IsList; _listArea.IsVisible = IsList;
            _vMap.Classes.Set("primary", !IsList); _vMap.Classes.Set("ghost", IsList);
            _vList.Classes.Set("primary", IsList); _vList.Classes.Set("ghost", !IsList);
            _target.Text = IsList ? "Thêm dòng mới cuối trang" : Many ? "Thêm dòng mới cuối trang" : $"Đang điền dòng {Math.Max(0, _v._grid.Row) + 1}";
            if (_hint is not null) _hint.Text = IsList
                ? "Esc: đóng · tích đầu dòng (tích ô tiêu đề = chọn hết dòng đang hiện) · dòng xám: khu Z / đã thêm, không chọn được · dòng vàng: nghi trùng hàng đã đếm"
                : "Esc: đóng · popup giữ nguyên để bấm tiếp dòng sau · rê chuột lên ô để xem hàng theo sổ";
            if (IsList) ReloadList();
        }

        // ------------------------------------------------------------------ 2. Danh sách vị trí

        private Control BuildList()
        {
            _lg = new SheetGrid(_lm) { SpareRows = 0, RowChecks = true, Filterable = false, LargeTitle = "Danh sách vị trí", EmptyText = "Không có dòng nào khớp bộ lọc." };
            _lg.RowLocked = r => r >= 0 && r < _lines.Count && _lines[r].Locked;
            _lg.CellBackground = (r, _) => r < 0 || r >= _lines.Count ? null : _lines[r] is var l && l.Locked ? SdLock : l.D is { } d ? (d.Trung.Length > 0 ? SdTrung : SdTim) : null;
            _lg.CellForeground = (r, _) => r >= 0 && r < _lines.Count && _lines[r].Locked ? SdLockText : null;
            _lg.ChecksChanged += LCount;
            _lKho.ItemsSource = new[] { "Tất cả kho" }.Concat(_khos.Select(KhoLabel)).ToList();   // 1.450: dòng đầu = mọi kho
            _lKho.SelectionChanged += (_, e) => { if (_lLoading || !ReferenceEquals(e.Source, _lKho) || _lKho.SelectedIndex < 0) return; _lKhoSel = _lKho.SelectedIndex == 0 ? "" : _khos[_lKho.SelectedIndex - 1]; _sdAllKho = _lKhoSel.Length == 0; _lKhuSel = ""; Avalonia.Threading.Dispatcher.UIThread.Post(ReloadList); };
            _lKhu.SelectionChanged += (_, e) => { if (_lLoading || !ReferenceEquals(e.Source, _lKhu) || _lKhu.SelectedIndex < 0 || _lKhu.SelectedIndex >= _lKhus.Count) return; _lKhuSel = _lKhus[_lKhu.SelectedIndex]; Avalonia.Threading.Dispatcher.UIThread.Post(ReloadList); };
            var qTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            qTimer.Tick += (_, _) => { qTimer.Stop(); ReloadList(); };
            _lQ.TextChanged += (_, _) => { qTimer.Stop(); qTimer.Start(); };
            _lOnlyTim.IsCheckedChanged += (_, _) => { if (!_lLoading) ReloadList(); };
            _lHide.IsCheckedChanged += (_, _) => ReloadList();
            _lAll.Click += (_, _) => { if (_lg is { } g) g.SetChecked(g.ShownRows, true); };
            _lNone.Click += (_, _) => { if (_lg is { } g) g.SetChecked(Enumerable.Range(0, _lm.RowCount), false); };
            _lAdd.Click += (_, _) => AddList();
            ToolTip.SetTip(_lAll, "Tích mọi dòng đang hiện trong bảng (trừ dòng xám).");

            var sel = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            sel.Children.Add(Lbl("Kho")); sel.Children.Add(_lKho); sel.Children.Add(Lbl("Khu")); sel.Children.Add(_lKhu); sel.Children.Add(_lQ);
            if (_kk is not null) sel.Children.Add(_lOnlyTim);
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

        private bool LOnlyTim => TimOn && _lOnlyTim.IsChecked == true;

        /// <summary>Dựng lại bảng Danh sách vị trí theo bộ lọc; tìm số lệnh mới → tích sẵn dòng của số lệnh chưa thêm (bỏ nghi trùng).</summary>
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
            _lOnlyTim.IsVisible = TimOn;
            _lKho.IsEnabled = _lKhu.IsEnabled = !LOnlyTim;
            _lLoading = false;

            var on = OnPage(); var q = (_lQ.Text ?? "").Trim(); var hide = _lHide.IsChecked == true;
            _lines = SoLenhChon.Lines(_sd.B.Pos, TimOn ? _tim : Array.Empty<string>(), _dongs, LOnlyTim, _lKhoSel, _lKhuSel)
                .Where(l => !hide || (l.D is { } d ? !d.Added : !on.ContainsKey(l.P.Code)))
                .Where(l => q.Length == 0 || $"{l.P.Code} {l.It.Ma} {l.It.Ten} {l.It.Lo}".Contains(q, StringComparison.OrdinalIgnoreCase))
                .ToList();
            string OnTxt(SoLenhChon.Line l) => l.P.Z ? "khu Z" : l.D is { Added: true } ? "đã thêm" : on.TryGetValue(l.P.Code, out var rs) ? "dòng " + string.Join(", ", rs.Select(r => r + 1)) : l.D is { Trung.Length: > 0 } d ? "⚠ " + d.Trung : "";
            _lm.Load(new[]
            {
                new GridColumn("vt", "Vị trí", 92), new GridColumn("ma", "Mã hàng", 180), new GridColumn("size", "Size", 62), new GridColumn("dt", "Đặc tính", 80),
                new GridColumn("lo", "Lô", 160), new GridColumn("nn", "Ngày nhập", 82, "date"), new GridColumn("sl", "SL tồn", 64, "number"), new GridColumn("net", "Net", 82, "number"), new GridColumn("on", "Trên trang", 130),
            }, _lines.Select(l => new[]
            {
                l.P.Code, l.It.Ma, _sd.SizeOf(l.It.Ma, l.It.Ten), SoDoChon.DacTinh(l.It.Ten), l.It.Lo, _sd.NgayNhap(l.It.Lo),
                l.It.Sl.ToString("0.####", Inv), (l.It.Net != 0 ? l.It.Net : l.It.Sl * l.It.Tl).ToString("0.##", Inv), OnTxt(l),
            }).ToList());
            if (LOnlyTim) _lg.SetChecked(Enumerable.Range(0, _lines.Count).Where(i => _lines[i].D is { Added: false, Trung.Length: 0 }), true);
            _lg.Refresh();
            LCount();
        }

        private List<SoLenhChon.Line> LPicked() => _lg?.CheckedRows.Where(r => r < _lines.Count).Select(r => _lines[r]).Where(l => !l.Locked).ToList() ?? new();

        private void LCount()
        {
            var pk = LPicked();
            var n = SoLenhChon.Rows(pk, SoDoChon.Cot.Of(_v.PageCols.Select(c => c.Header)), -1, true, _sd.SizeOf).Count;
            var tr = pk.Count(l => l.D is { Trung.Length: > 0 });
            _lTot.Text = $"{_lines.Count} dòng đang hiện · đã chọn {pk.Count} dòng ({SoLenhChon.Num(pk.Sum(l => l.It.Sl))} kiện/gói, {SoLenhChon.Num(pk.Sum(l => l.It.Net != 0 ? l.It.Net : l.It.Sl * l.It.Tl))} kg)"
                + (tr > 0 ? $" · ⚠ {tr} dòng nghi trùng hàng đã đếm" : "");
            _lTot.Foreground = tr > 0 ? SdMoveLine : SdMuted;
            _lAdd.Content = $"Thêm {n} dòng vào trang"; _lAdd.IsEnabled = n > 0;
        }

        private void AddList()
        {
            var v = _v; var pk = LPicked(); if (pk.Count == 0) return;
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header)); var ngCol = NhapSauKk.NgayNhapCol(v.PageCols.Select(c => c.Header));
            var rows = SoLenhChon.Rows(pk, cot, ngCol, _ghi.IsChecked == true, _sd.SizeOf);
            if (rows.Count == 0) return;
            var start = v._model.UsedRows(); var cells = new List<(int, int, string)>();
            for (var i = 0; i < rows.Count; i++) foreach (var (c, val) in rows[i]) cells.Add((start + i, c, val));
            v._model.SetCells(cells);
            v._grid.Select(start, Math.Max(0, cot.Vt)); v._grid.Refresh();
            var nTim = pk.Where(l => l.D is not null).Select(l => l.D!.Key).Distinct().Count();
            RebuildTim(jump: false, pick: false);
            ReloadList();
            LSay($"Đã thêm {rows.Count} dòng từ dòng {start + 1}" + (nTim > 0 ? $" ({nTim} dòng hàng của số lệnh đang tìm)" : "") + ". Bấm Lưu (Ctrl+S) để ghi trang.", "ok");
            Render();
        }
    }
}
