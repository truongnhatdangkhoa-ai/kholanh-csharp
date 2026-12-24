using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.380 — Nhập kiểm kê › «Chọn vị trí trên sơ đồ (F4)» (F4): popup sơ đồ 1 dãy (tầng × khoang), lấy vị trí ngay trong trang đang nhập
/// (thay nút cũ Sơ đồ kho › Phiếu In vị trí › «Chuyển sang Nhập liệu»). 2 chế độ:
/// «Điền dòng đang chọn» (bấm 1 ô → điền dòng, con trỏ xuống dòng trống kế; popup giữ nguyên để bấm tiếp) và
/// «Chọn nhiều → thêm dòng» (chọn nhiều ô / cả dãy → thêm cuối trang, bỏ qua vị trí đã có). «Kèm hàng theo sổ» điền luôn Mã hàng / Số lượng / Đặc tính theo Tồn theo vị trí (bỏ chữ «lô» 5RO-… của tồn vị trí).
/// Ô đã có trên trang viền xanh; bấm vào → cảnh báo trùng, bấm lần nữa mới điền. Dữ liệu sơ đồ đọc riêng (không xét quyền Sơ đồ kho, như kiểm tra vị trí lạ).
/// 1.386: nút «⚡ Chuyển vị trí nhanh» như Sơ đồ kho › Phiếu In vị trí — ô lẫn nhiều size (vàng) chuyển nhóm ít hàng sang ô trống cùng tầng (tím);
/// sau khi chuyển, «Kèm hàng theo sổ» điền theo chỗ MỚI + Ghi chú «chuyển từ …» (khớp phiếu đã in). Chỉ trong popup, không đổi tồn; giữ theo dãy tới khi đóng app / Hoàn tác.
/// 1.446: 2 kiểu chọn «1. Sơ đồ» / «2. Danh sách vị trí» (bảng như Tồn theo vị trí) — EntryView.SoDoTim.cs, lõi <see cref="KhoLanh.Core.KiemKe.SoLenhChon"/>.
/// 1.451: bỏ ô «Số lệnh» (Ngày nhập đã theo số RO) → Danh sách vị trí có ô Tìm tổng hợp + lọc theo từng cột; F6 mở thẳng Danh sách vị trí, con trỏ ở ô tìm.
/// </summary>
public partial class EntryView
{
    private static bool _sdWithSo = true;
    private static (string Kho, string Khu, int D)? _sdLast;
    private static readonly HashSet<string> _sdMoved = new(StringComparer.Ordinal);   // 1.386: các dãy đã bấm «Chuyển vị trí nhanh»
    private static readonly IBrush SdEmpty = AppTheme.Card, SdHas = AppTheme.Brush("#E3F4EA"), SdOn = AppTheme.Brush("#EAF2FD"),
        SdPick = AppTheme.Brush("#1F6FD6"), SdLine = AppTheme.Brush("#C9D2DC"), SdAccent = AppTheme.Brush("#1F6FD6"), SdText = AppTheme.Brush("#1A2433"),
        SdMuted = AppTheme.Brush("#5D6B78"), SdWhite = AppTheme.Brush("#FFFFFF", "#FFFFFF"),
        SdMove = AppTheme.Brush("#FFF2D6"), SdMoveLine = AppTheme.Brush("#9A5B00"), SdMoved = AppTheme.Brush("#EEEBFC"), SdMovedLine = AppTheme.Brush("#5B4BC4");

    private bool CanPickSoDo => _model is { ReadOnly: false } && EntryRules.VtCol(PageCols) >= 0;

    private void InitSoDoPick()
    {
        KhoLanh.App.Controls.ToolRow.Pin(SoDoButton);   // luôn ở hàng nút, không bị dồn vào «⋯ Thêm»
        SoDoButton.Click += async (_, _) => await PickFromSoDo();
        AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.None || !SoDoButton.IsVisible) return;
            if (e.Key == Key.F4) { e.Handled = true; await PickFromSoDo(); }
            else if (e.Key == Key.F6) { e.Handled = true; await PickFromSoDo(focusQ: true); }   // 1.451: F6 = Danh sách vị trí, con trỏ ở ô Tìm tổng hợp
        }, RoutingStrategies.Tunnel);
    }
    private void SyncSoDoButton(IReadOnlyList<GridColumn> cols) => SoDoButton.IsVisible = Svc.CanEdit && EntryRules.VtCol(cols) >= 0;

    private async Task PickFromSoDo(bool focusQ = false)
    {
        if (!CanPickSoDo) { if (_model.ReadOnly && SoDoButton.IsVisible) await Ui.Message(this, "Trang đang chỉ xem (thùng rác / không có quyền sửa) — không điền vị trí được.", "Chỉ xem"); return; }
        var s = App.Services;
        SoDoService? sd = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => { var x = new SoDoService(() => s.Lan, s.Session, s.Audit, s.Entry); x.ReloadForRead(); sd = x; }))) return;
        if (sd is null) return;
        var khos = sd.KhoList().Where(k => sd.KhuList(k).Count > 0).ToList();
        if (khos.Count == 0) { await Ui.Message(this, "Sơ đồ kho chưa có cấu hình kho / khu nào.", "Chưa có sơ đồ"); return; }
        // 1.472: các trang kiểm kê khác — nhận dòng đã thêm theo mã hàng (lỗi đọc → chỉ xét trang đang mở, có báo trong popup)
        List<KhoLanh.Core.KiemKe.ChongTrung.Row>? khac = null; var openId = _page?.Id; var svc = Svc;
        if (!await Ui.RunAsync(this, () => Task.Run(() => { try { khac = KhoLanh.Core.KiemKe.ChongTrung.OtherPages(svc, openId); } catch { khac = null; } }))) return;
        new SoDoPicker(this, sd, khos, focusQ, khac).Show();
    }

    /// <summary>1.475 / 1.486: điền ô INV (hợp đồng) và Loại nhập CÒN TRỐNG của trang đang mở theo Tồn theo vị trí (cùng Vị trí + Mã hàng + Đặc tính, chỉ khi có
    /// đúng 1 giá trị). Loại nhập ưu tiên số RO của chính dòng (cột Lô, rồi số RO lưu ngầm lúc lấy từ sơ đồ) nên hàng đã rời vị trí vẫn điền được.
    /// Không đụng ô đã có chữ và dòng đã xuất (khóa). 1 lần Ctrl+Z là hoàn tác.</summary>
    internal async Task DienTheoTon()
    {
        const string td = "Điền INV · Loại nhập";
        if (_page is null || _model.ReadOnly) { await Ui.Message(this, "Mở một trang sửa được rồi bấm lại.", td); return; }
        var cot = SoDoChon.Cot.Of(PageCols.Select(c => c.Header));
        if (cot.Vt < 0 || cot.Ma < 0 || (cot.Hd < 0 && cot.Ln < 0)) { await Ui.Message(this, "Trang cần có cột Vị trí, Mã hàng và cột INV hoặc Loại nhập.", td); return; }
        var s = App.Services; SoDoService? sd = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => { var x = new SoDoService(() => s.Lan, s.Session, s.Audit, s.Entry); x.ReloadForRead(); sd = x; }))) return;
        if (sd is null) return;
        var cells = new List<(int, int, string)>(); var thieuHd = new List<int>(); var thieuLn = new List<int>(); int nHd = 0, nLn = 0;
        for (var r = 0; r < _model.RowCount; r++)
        {
            string G(int c) => c >= 0 ? _model.Get(r, c).Trim() : "";
            var ma = G(cot.Ma); if (ma.Length == 0) continue;
            var hd = G(cot.Hd);
            if (cot.Hd >= 0 && hd.Length == 0 && !_model.IsLocked(r, cot.Hd))
            {
                hd = SoDoChon.HopDongCua(sd.B.ByCode, G(cot.Vt), ma, G(cot.Dt));
                if (hd.Length > 0) { cells.Add((r, cot.Hd, hd)); nHd++; } else thieuHd.Add(r + 1);
            }
            if (cot.Ln >= 0 && G(cot.Ln).Length == 0 && !_model.IsLocked(r, cot.Ln))
            {
                var ln = sd.LoaiNhap(G(cot.Lo));
                if (ln.Length == 0 && ColorCol >= 0) ln = sd.LoaiNhap(CellColors.RoOf(_model.Get(r, ColorCol), ma));
                if (ln.Length == 0) ln = SoDoChon.LoaiNhapCua(sd.B.ByCode, sd.LoaiNhap, G(cot.Vt), ma, G(cot.Dt), hd);
                if (ln.Length > 0) { cells.Add((r, cot.Ln, ln)); nLn++; } else thieuLn.Add(r + 1);
            }
        }
        if (cells.Count > 0) { _model.SetCells(cells); _grid.Refresh(); }
        static string Ds(List<int> l) => string.Join(", ", l.Take(15)) + (l.Count > 15 ? "…" : "");
        var msg = cells.Count > 0 ? $"Đã điền theo Tồn theo vị trí: INV {nHd} dòng, Loại nhập {nLn} dòng. Kiểm tra lại rồi bấm Lưu (Ctrl+Z để hoàn tác)."
            : thieuHd.Count + thieuLn.Count > 0 ? "Chưa điền được dòng nào." : "Không có ô INV / Loại nhập nào còn trống.";
        if (thieuHd.Count > 0) msg += $"\n\n{thieuHd.Count} dòng chưa có INV: vị trí không còn hàng đó, hoặc có nhiều hợp đồng cùng mã. Dòng {Ds(thieuHd)}.";
        if (thieuLn.Count > 0) msg += sd.Ro.Count == 0 ? "\n\nChưa nạp file số RO + ngày nhập ở Tồn vị trí nên chưa có Loại nhập."
            : $"\n\n{thieuLn.Count} dòng chưa có Loại nhập: vị trí không còn hàng đó, số RO chưa có trong file ngày nhập, hoặc cùng mã có nhiều loại nhập. Dòng {Ds(thieuLn)}.";
        await Ui.Message(this, msg, td);
    }

    /// <summary>Dòng trống (mọi cột của trang rỗng).</summary>
    private bool RowEmpty(int r) => r >= _model.RowCount || PageCols.Select((_, c) => c).All(c => _model.Get(r, c).Trim().Length == 0);

    /// <summary>Popup chọn vị trí — 1 lần mở; giữ tham chiếu tới trang để điền.</summary>
    private sealed partial class SoDoPicker
    {
        private readonly EntryView _v; private readonly SoDoService _sd; private readonly List<string> _khos;
        private readonly ComboBox _kho = new() { MinWidth = 110 }, _khu = new() { MinWidth = 100 };
        private readonly WrapPanel _days = new() { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        private readonly Grid _map = new() { HorizontalAlignment = HorizontalAlignment.Left };
        private readonly RadioButton _one = new() { Content = "Điền dòng đang chọn", GroupName = "sdmode", IsChecked = true };
        private readonly RadioButton _many = new() { Content = "Chọn nhiều → thêm dòng cuối trang", GroupName = "sdmode" };
        private readonly CheckBox _withSo = new() { Content = "Kèm hàng theo sổ (Mã hàng, Số lượng, Đặc tính, Hợp đồng)" };
        private readonly TextBlock _target = new() { FontWeight = FontWeight.SemiBold, FontSize = 12.5 };
        private readonly TextBlock _msg = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        private readonly Border _msgBox = new() { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6) };
        private readonly Button _pickDay = new() { Content = "Chọn cả dãy" }, _clear = new() { Content = "Bỏ chọn" };
        private readonly Button _add = new() { Classes = { "primary" } };
        private readonly StackPanel _manyBar = new() { Orientation = Orientation.Horizontal, Spacing = 6 };
        private readonly Button _move = new() { Content = "⚡ Chuyển vị trí nhanh", Name = "SdMove" }, _undo = new() { Content = "↶ Hoàn tác", Classes = { "ghost" }, Name = "SdUndo" };
        private readonly WrapPanel _moveBar = new() { ItemSpacing = 6, LineSpacing = 6 };
        private readonly HashSet<string> _picked = new(StringComparer.Ordinal);
        private string _khoSel = "", _khuSel = ""; private int _day = 1; private string _warn = ""; private bool _loading;
        private Window? _w;

        public SoDoPicker(EntryView v, SoDoService sd, List<string> khos, bool focusQ, List<KhoLanh.Core.KiemKe.ChongTrung.Row>? khac)
        {
            _khac = khac; _v = v; _sd = sd; _khos = khos; _focusQ = focusQ;
            if (v.GcMode) _withSo.Content = "Kèm hàng theo sổ (Mã hàng, Số lượng, Đặc tính, INV, Loại nhập)";   // 1.478
            // mở đúng dãy của dòng đang chọn (nếu có vị trí), không thì dãy lần trước
            var cur = Parse(v._model.Get(Math.Max(0, v._grid.Row), EntryRules.VtCol(v.PageCols)));
            var want = cur is { Z: false } ? (cur.Kho, cur.Khu, cur.D) : _sdLast ?? (khos[0], sd.KhuList(khos[0]).FirstOrDefault() ?? "", 1);
            _khoSel = khos.Contains(want.Item1) ? want.Item1 : khos[0];
            var khus = sd.KhuList(_khoSel); _khuSel = khus.Contains(want.Item2) ? want.Item2 : khus.FirstOrDefault() ?? "";
            var days = sd.DayList(_khoSel, _khuSel); _day = days.Contains(want.Item3) ? want.Item3 : days.FirstOrDefault(1);
            _withSo.IsChecked = _sdWithSo;
            InitList();
        }

        public void Show()
        {
            _loading = true;
            _kho.ItemsSource = _khos.Select(KhoLabel).ToList(); _kho.SelectedIndex = _khos.IndexOf(_khoSel);
            FillKhu();
            _loading = false;
            _kho.SelectionChanged += (_, e) => { if (_loading || !ReferenceEquals(e.Source, _kho) || _kho.SelectedIndex < 0) return; _khoSel = _khos[_kho.SelectedIndex]; Avalonia.Threading.Dispatcher.UIThread.Post(() => { _loading = true; _khuSel = _sd.KhuList(_khoSel).FirstOrDefault() ?? ""; FillKhu(); _day = _sd.DayList(_khoSel, _khuSel).FirstOrDefault(1); _loading = false; Render(); }); };
            _khu.SelectionChanged += (_, e) => { if (_loading || !ReferenceEquals(e.Source, _khu) || _khu.SelectedItem is not string k) return; _khuSel = k.Replace("Khu ", ""); _day = _sd.DayList(_khoSel, _khuSel).FirstOrDefault(1); Render(); };
            _one.IsCheckedChanged += (_, _) => { if (_one.IsChecked == true) { _picked.Clear(); _warn = ""; Say("", ""); Render(); } };
            _many.IsCheckedChanged += (_, _) => { if (_many.IsChecked == true) { _warn = ""; Say("", ""); Render(); } };
            _withSo.IsCheckedChanged += (_, _) => _sdWithSo = _withSo.IsChecked == true;
            _pickDay.Click += (_, _) => { foreach (var p in DayPos()) _picked.Add(p.Code); Render(); };
            _clear.Click += (_, _) => { _picked.Clear(); Render(); };
            _add.Click += (_, _) => AddPicked();
            ToolTip.SetTip(_move, "Như Sơ đồ kho › Phiếu In vị trí: ô lẫn nhiều size (vàng) → chuyển nhóm ít hàng sang ô trống cùng tầng gần nhất (tím). Chỉ trong popup này, không đổi tồn; «Kèm hàng theo sổ» sẽ điền theo chỗ mới + Ghi chú «chuyển từ …».");
            _move.Click += (_, _) => MoveAll();
            _undo.Click += (_, _) => { _sdMoved.Remove(DayKey); _msgBox.Tag = "keep"; Say($"Đã hoàn tác chuyển vị trí của dãy {Two(_day)} — các ô về lại theo sổ.", "ok"); Render(); };
            _moveBar.Children.Add(_move); _moveBar.Children.Add(_undo);
            _manyBar.Children.Add(_pickDay); _manyBar.Children.Add(_clear);

            var head = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 8) };
            head.Children.Add(new Border { Classes = { "pill", "accent" }, Padding = new Thickness(10, 3), Child = _target, VerticalAlignment = VerticalAlignment.Center });
            head.Children.Add(new TextBlock { Text = "Tồn theo vị trí: " + (_sd.DataDate.Length > 0 ? _sd.DataDate : "—") + (_sd.FileName.Length > 0 ? " · " + _sd.FileName : ""), Foreground = SdMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center });
            var sel = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            sel.Children.Add(Lbl("Kho")); sel.Children.Add(_kho); sel.Children.Add(Lbl("Khu")); sel.Children.Add(_khu); sel.Children.Add(Lbl("Dãy")); sel.Children.Add(_days);
            var legend = new WrapPanel { ItemSpacing = 12, Margin = new Thickness(0, 0, 0, 6) };
            legend.Children.Add(Swatch(SdEmpty, SdLine, "Trống")); legend.Children.Add(Swatch(SdHas, SdHas, "Có hàng (sổ)"));
            legend.Children.Add(Swatch(SdOn, SdAccent, "Đã có trên trang")); legend.Children.Add(Swatch(SdPick, SdPick, "Đang chọn"));
            legend.Children.Add(Swatch(SdMove, SdMoveLine, "Đề xuất chuyển")); legend.Children.Add(Swatch(SdMoved, SdMovedLine, "Đã chuyển tới"));
            var left = new StackPanel(); left.Children.Add(sel); left.Children.Add(legend);
            left.Children.Add(new ScrollViewer { Content = _map, MaxHeight = 470, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
            _msgBox.Child = _msg;
            var right = new StackPanel { Spacing = 10, Width = 250, Margin = new Thickness(18, 0, 0, 0) };
            right.Children.Add(_one); right.Children.Add(_many); right.Children.Add(_withSo); right.Children.Add(_moveBar); right.Children.Add(_msgBox); right.Children.Add(_manyBar); right.Children.Add(_add);
            var map = new DockPanel(); DockPanel.SetDock(right, Dock.Right); map.Children.Add(right); map.Children.Add(left);
            _mapArea = map;
            var mid = new Panel(); mid.Children.Add(map); mid.Children.Add(BuildList());
            var close = new Button { Content = "Đóng", IsCancel = true };
            var hint = new TextBlock { Text = "Esc: đóng · popup giữ nguyên để bấm tiếp dòng sau · rê chuột lên ô để xem hàng theo sổ", Foreground = SdMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var foot = new DockPanel { Margin = new Thickness(0, 14, 0, 0) }; DockPanel.SetDock(close, Dock.Right); foot.Children.Add(close); foot.Children.Add(hint);
            head.Children.Add(ViewToggle());
            _hint = hint;
            var top = new StackPanel(); top.Children.Add(head);
            var body = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
            body.Children.Add(top); body.Children.Add(foot); body.Children.Add(mid);
            _w = Ui.Dialog("Chọn vị trí trên sơ đồ kho", body, OpenWidth());
            FillListHeight(_w);
            close.Click += (_, _) => _w.Close();
            _w.Closed += (_, _) => { _sdLast = (_khoSel, _khuSel, _day); _v._grid.Focus(); };
            ApplyView();
            Render();
            if (_focusQ) _w.Opened += (_, _) => { _lQ.Focus(); _lQ.SelectAll(); };
            _ = Ui.Show(_v, _w);
        }

        private static TextBlock Lbl(string t) => new() { Text = t, Foreground = SdMuted, VerticalAlignment = VerticalAlignment.Center };
        private static Control Swatch(IBrush bg, IBrush bd, string t)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            p.Children.Add(new Border { Width = 12, Height = 12, Background = bg, BorderBrush = bd, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(new TextBlock { Text = t, FontSize = 12, Foreground = SdMuted });
            return p;
        }
        private void FillKhu()
        {
            var khus = _sd.KhuList(_khoSel);
            _khu.ItemsSource = khus.Select(k => "Khu " + k).ToList(); _khu.SelectedIndex = Math.Max(0, khus.IndexOf(_khuSel));
        }
        private List<Pos> DayPos() => _sd.B.Pos.Where(p => !p.Z && p.Kho == _khoSel && p.Khu == _khuSel && p.D == _day).ToList();
        private string DayKey => $"{_khoSel}.{_khuSel}.{_day}";
        private List<SoDoChon.Chuyen> Sugs() => SoDoChon.Sugs(DayPos(), _sd.GrpOf);
        /// <summary>Hàng từng ô của dãy đang xem sau «Chuyển vị trí nhanh»; chưa chuyển → null (theo sổ).</summary>
        private Dictionary<string, List<SoDoChon.Moved>>? View() => _sdMoved.Contains(DayKey) ? SoDoChon.Apply(DayPos(), Sugs()) : null;
        private void MoveAll()
        {
            var mv = Sugs(); if (mv.Count == 0) return;
            _sdMoved.Add(DayKey); _msgBox.Tag = "keep";
            Say($"Đã chuyển {mv.Count} nhóm hàng của dãy {Two(_day)} sang ô trống đề xuất (ô tím). Bấm ô để điền theo chỗ mới; Ghi chú ghi «chuyển từ …». Chỉ trong popup, không đổi tồn.", "ok");
            Render();
        }
        private bool Many => _many.IsChecked == true;
        private Dictionary<string, List<int>> OnPage()
        {
            var c = EntryRules.VtCol(_v.PageCols);
            return SoDoChon.OnPage(_v._model.RowCount, r => _v._model.Get(r, c));
        }
        private void Say(string text, string tone)
        {
            _msg.Text = text.Length > 0 ? text : Many
                ? "Bấm các ô cần đếm (bấm lại để bỏ) hoặc «Chọn cả dãy», rồi «Thêm … vào trang». Thứ tự dãy › tầng › khoang; vị trí đã có trên trang tự bỏ qua."
                : $"Bấm 1 ô để điền vào dòng {Math.Max(0, _v._grid.Row) + 1}. Ô có nhiều mã (kèm sổ) → thêm dòng ngay dưới cho từng mã.";
            var (bg, fg) = tone switch { "ok" => ("#E3F4EA", "#1E7B4A"), "warn" => ("#FFF2D6", "#9A5B00"), _ => ("#EEEBFC", "#5B4BC4") };
            _msgBox.Background = AppTheme.Brush(bg); _msg.Foreground = AppTheme.Brush(fg);
        }

        private void Render()
        {
            // dãy
            _days.Children.Clear();
            foreach (var d in _sd.DayList(_khoSel, _khuSel))
            {
                var b = new Button { Content = Two(d), Padding = new Thickness(9, 2), MinWidth = 0, Classes = { d == _day ? "primary" : "ghost" } };
                b.Click += (_, _) => { _day = d; _warn = ""; Render(); };
                _days.Children.Add(b);
            }
            // lưới tầng × khoang (tầng cao ở trên như kệ thật)
            var pos = DayPos(); var on = OnPage();
            var sugs = Sugs(); var view = _sdMoved.Contains(DayKey) ? SoDoChon.Apply(pos, sugs) : null;
            var sugFrom = view is null ? sugs.GroupBy(m => m.From).ToDictionary(g => g.Key, g => g.ToList()) : new();
            var curVt = Parse(_v._model.Get(Math.Max(0, _v._grid.Row), EntryRules.VtCol(_v.PageCols)))?.Code;
            int nt = pos.Count > 0 ? pos.Max(p => p.T) : 0, nk = pos.Count > 0 ? pos.Max(p => p.K) : 0;
            _map.Children.Clear(); _map.RowDefinitions.Clear(); _map.ColumnDefinitions.Clear();
            _map.ColumnDefinitions.Add(new ColumnDefinition(34, GridUnitType.Pixel));
            for (var k = 0; k < nk; k++) _map.ColumnDefinitions.Add(new ColumnDefinition(88, GridUnitType.Pixel));
            _map.RowDefinitions.Add(new RowDefinition(22, GridUnitType.Pixel));
            for (var t = 0; t < nt; t++) _map.RowDefinitions.Add(new RowDefinition(48, GridUnitType.Pixel));
            for (var k = 1; k <= nk; k++) Put(new TextBlock { Text = "Khoang " + k, FontSize = 11.5, Foreground = SdMuted, HorizontalAlignment = HorizontalAlignment.Center }, 0, k);
            foreach (var p in pos)
            {
                var row = nt - p.T + 1;
                var its = view?.GetValueOrDefault(p.Code)?.Select(x => x.It).ToList() ?? p.It;
                var from = view?.GetValueOrDefault(p.Code)?.Where(x => x.From.Length > 0).Select(x => x.From).Distinct().ToList() ?? new();
                var sg = sugFrom.GetValueOrDefault(p.Code);
                var pg = on.ContainsKey(p.Code); var pk = _picked.Contains(p.Code); var has = its.Count > 0;
                var lab = SoDoChon.CellLabel(its, _sd.SizeOf);
                var b = new Button
                {
                    Content = new TextBlock { Text = (pg ? "✓ " : "") + lab, TextTrimming = TextTrimming.CharacterEllipsis, HorizontalAlignment = HorizontalAlignment.Center },
                    Margin = new Thickness(2), Padding = new Thickness(4, 0), MinWidth = 0,
                    HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                    Background = pk ? SdPick : pg ? SdOn : from.Count > 0 ? SdMoved : sg is not null ? SdMove : has ? SdHas : SdEmpty,
                    Foreground = pk ? SdWhite : has || pg ? SdText : SdMuted,
                    BorderBrush = pk ? SdPick : pg ? SdAccent : p.Code == curVt ? SdText : from.Count > 0 ? SdMovedLine : sg is not null ? SdMoveLine : SdLine,
                    BorderThickness = new Thickness(pk || pg || p.Code == curVt || from.Count > 0 || sg is not null ? 2 : 1),
                    FontWeight = pg || pk ? FontWeight.SemiBold : FontWeight.Normal, FontSize = 12.5,
                };
                ToolTip.SetTip(b, p.Code + (has ? "\n" + string.Join("\n", its.Select(x => $"{_sd.ShowMa(x.Ma, x.Ten, true)} · {x.Sl:#,0.##} {x.Dv}" + (SoDoChon.DacTinh(x.Ten) is { Length: > 0 } dt ? " · " + dt : ""))) : "\nTrống theo sổ")
                    + (from.Count > 0 ? $"\nĐã chuyển tới từ {string.Join(", ", from)}" : "")
                    + (sg is not null ? "\n" + string.Join("\n", sg.Select(m => $"Đề xuất chuyển size {SizeOfGrp(m)} → {m.To}")) : "")
                    + (pg ? $"\nĐã có trên trang: dòng {string.Join(", ", on[p.Code].Select(r => r + 1))}" : ""));
                var code = p.Code;
                b.Click += (_, _) => Click(code);
                Put(b, row, p.K);
            }
            for (var t = 1; t <= nt; t++) Put(new TextBlock { Text = "T" + t, FontWeight = FontWeight.SemiBold, Foreground = SdMuted, VerticalAlignment = VerticalAlignment.Center }, nt - t + 1, 0);
            _target.Text = Many || _sdList ? "Thêm dòng mới cuối trang" : $"Đang điền dòng {Math.Max(0, _v._grid.Row) + 1}";
            _manyBar.IsVisible = _add.IsVisible = Many;
            _move.Content = sugs.Count > 0 && view is null ? $"⚡ Chuyển vị trí nhanh ({sugs.Count})" : "⚡ Chuyển vị trí nhanh";
            _move.IsEnabled = sugs.Count > 0 && view is null; _undo.IsEnabled = view is not null;
            _add.Content = $"Thêm {_picked.Count} vị trí vào trang"; _add.IsEnabled = _picked.Count > 0;
            if (_warn.Length == 0 && _msgBox.Tag is null) Say("", "");
        }
        private string SizeOfGrp(SoDoChon.Chuyen m) => m.Items.Select(x => _sd.SizeOf(x.Ma, x.Ten)).FirstOrDefault(x => x.Length > 0) ?? m.Grp;
        private void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); _map.Children.Add(c); }

        private void Click(string code)
        {
            _msgBox.Tag = null;
            if (Many) { if (!_picked.Remove(code)) _picked.Add(code); Render(); return; }
            var v = _v; var r = Math.Max(0, v._grid.Row);
            var on = OnPage();
            if (on.TryGetValue(code, out var at) && at.Any(x => x != r) && _warn != code)
            {
                _warn = code;
                Say($"{code} đã có ở dòng {string.Join(", ", at.Where(x => x != r).Select(x => x + 1))} của trang. Bấm lần nữa nếu vẫn muốn điền (vd 1 ô có 2 mã hàng) — kiểm tra trùng sẽ tô vàng.", "warn");
                _msgBox.Tag = "keep"; Render(); return;
            }
            _warn = "";
            var withSo = _withSo.IsChecked == true;
            var rows = SoDoChon.RowsOf(_sd.B.ByCode, new[] { code }, withSo, View());
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header));
            if (rows.Count > 1) v._model.InsertRows(r + 1, rows.Count - 1);
            var cells = new List<(int, int, string)>();
            for (var i = 0; i < rows.Count; i++) foreach (var (c, val) in SoDoChon.Cells(cot, rows[i], _sd.SizeOf, _sd.LoaiNhap)) cells.Add((r + i, c, val));
            PutCells(cells, rows.Select((x, i) => (r + i, x.Ma, x.Lo)));
            var next = SoDoChon.NextEmpty(v._model.RowCount, v.RowEmpty, r + rows.Count);
            v._grid.Select(next, Math.Max(0, cot.Vt)); v._grid.Refresh();
            var p = _sd.B.ByCode.GetValueOrDefault(code); var nIt = rows.Count(x => x.Known);
            var what = !withSo ? "" : nIt > 0 ? $" kèm {nIt} mã theo sổ" + (rows.Count > 1 ? $" ({rows.Count} dòng)" : "") : " (ô trống theo sổ)";
            Say($"Đã điền {code} vào dòng {r + 1}{what}. Con trỏ xuống dòng {next + 1}.", "ok");
            _msgBox.Tag = "keep"; Render();
        }

        private void AddPicked()
        {
            var v = _v; var on = OnPage();
            var (add, skip) = SoDoChon.SplitPicked(_picked, on);
            if (add.Count == 0) { Say("Không thêm dòng nào: các vị trí đã chọn đều đã có trên trang.", "warn"); _msgBox.Tag = "keep"; Render(); return; }
            var rows = SoDoChon.RowsOf(_sd.B.ByCode, add, _withSo.IsChecked == true, View());
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header));
            var start = FirstFree();
            var cells = new List<(int, int, string)>();
            for (var i = 0; i < rows.Count; i++) foreach (var (c, val) in SoDoChon.Cells(cot, rows[i], _sd.SizeOf, _sd.LoaiNhap)) cells.Add((start + i, c, val));
            PutCells(cells, rows.Select((x, i) => (start + i, x.Ma, x.Lo)));
            v._grid.Select(start, Math.Max(0, cot.Vt)); v._grid.Refresh();
            _picked.Clear();
            Say($"Đã thêm {rows.Count} dòng ({add.Count} vị trí) từ dòng {start + 1}" + (skip.Count > 0 ? $", bỏ qua {skip.Count} vị trí đã có trên trang." : "."), "ok");
            _msgBox.Tag = "keep"; Render();
        }
    }
}
