using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.VisualTree;
using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.389 — Nhập kiểm kê › «Thêm hàng nhập sau kiểm kê (F6)». 1.392 (mẫu người dùng duyệt 09/12/2026): bỏ sơ đồ, thay bằng DANH SÁCH nhóm theo loại nhập
/// (hoặc Số lệnh / Khu), thu gọn được, tích từng dòng hoặc cả nhóm; lọc Kho / Khu («Tất cả khu») / Ngày nhập / tìm / «Chỉ dòng gợi ý».
/// Nạp file nhập của phần mềm chính (Kho 07 / Kho 08 — chỉ lấy Số lệnh + Ngày + Loại, cộng dồn), app tìm hàng của các số lệnh đó trong Tồn theo vị trí
/// (Lô Batch bắt đầu bằng số lệnh, bỏ khu Z). Tích sẵn = gợi ý (khu đếm xong trước ngày nhập, không sau ngày chốt tồn) → «Thêm N dòng vào trang» thành dòng kiểm kê thường, Ghi chú «nhập sau KK · 5RO-…» (chống thêm trùng).
/// 1.445 (người dùng 17/12/2026): ô «Số lệnh» — gõ / dán số lệnh, lấy hàng của số lệnh đó thẳng từ Tồn theo vị trí, không cần file nhập
/// (chưa có ngày / loại nhập → không tích sẵn, nhóm theo số lệnh). File nhập vẫn giữ để có ngày nhập cho tới khi người dùng chốt cách lấy ngày.
/// Lõi: <see cref="NhapSauKk"/>.
/// </summary>
public partial class EntryView
{
    private Button? _nsBtn;

    private void InitNhapSau()
    {
        _nsBtn = new Button { Content = "Thêm hàng nhập sau kiểm kê (F6)", IsVisible = false, Name = "NhapSauButton" };
        ToolTip.SetTip(_nsBtn, "Trong lúc kiểm kê vẫn có hàng nhập: gõ số lệnh (lấy hàng từ Tồn theo vị trí) hoặc nạp file nhập của phần mềm chính, tích dòng hàng nhập lên lại khu đã đếm xong để thêm vào trang.");
        if (SoDoButton.Parent is Panel host) host.Children.Insert(host.Children.IndexOf(SoDoButton) + 1, _nsBtn);
        KhoLanh.App.Controls.ToolRow.Pin(_nsBtn);
        _nsBtn.Click += async (_, _) => await OpenNhapSau();
        AddHandler(KeyDownEvent, async (_, e) =>
        {
            if (e.Key != Key.F6 || e.KeyModifiers != KeyModifiers.None || _nsBtn?.IsVisible != true) return;
            e.Handled = true; await OpenNhapSau();
        }, RoutingStrategies.Tunnel);
    }
    private void SyncNhapSauButton(IReadOnlyList<KhoLanh.Core.Grid.GridColumn> cols)
    {
        if (_nsBtn is null) return;
        var hs = cols.Select(c => c.Header).ToList();
        _nsBtn.IsVisible = !GcMode && Svc.CanEdit && EntryRules.VtCol(cols) >= 0 && KiemKeCore.IsKiemKe(hs);   // 1.423: Gia công không có «nhập sau kiểm kê»
    }

    private async Task OpenNhapSau()
    {
        if (!CanPickSoDo) { if (_model.ReadOnly) await Ui.Message(this, "Trang đang chỉ xem (thùng rác / không có quyền sửa) — không thêm dòng được.", "Chỉ xem"); return; }
        var s = App.Services;
        SoDoService? sd = null; List<(string Vt, string Ngay, string Ma, string Ghi, double Con, string Page)> kk = new(); NhapSauKk.Kho? store = null; var chot = "";
        if (!await Ui.RunAsync(this, () => Task.Run(() =>
        {
            var x = new SoDoService(() => s.Lan, s.Session, s.Audit, s.Entry); x.ReloadForRead(); sd = x;
            kk = NhapSauKk.KkRows(s.Entry); store = NhapSauKk.Load(s.Lan); chot = NhapSauKk.ChotOf(s.Lan);
        }))) return;
        if (sd is null || store is null) return;
        new NhapSauPicker(this, sd, kk, store, chot).Show();
    }

    private sealed class NhapSauPicker
    {
        private static readonly IBrush NBg = AppTheme.Brush("#F4F7FA"), NDone = AppTheme.Brush("#E3F4EA"), NDoneText = AppTheme.Brush("#1E7B4A"), NWarn = AppTheme.Brush("#9A5B00"),
            NLine = AppTheme.Brush("#DCE3EA"), NText = AppTheme.Brush("#1A2433"), NMuted = AppTheme.Brush("#5D6B78");
        private readonly EntryView _v; private readonly SoDoService _sd; private readonly List<(string Vt, string Ngay, string Ma, string Ghi, double Con, string Page)> _kk;
        private NhapSauKk.Kho _store; private readonly string _chot;
        private List<NhapSauKk.Dong> _rows = new();
        /// <summary>1.445: dòng sau khi lọc theo số lệnh đang tìm (không tìm = tất cả <see cref="_rows"/>).</summary>
        private List<NhapSauKk.Dong> _show = new();
        private NhapSauKk.DemNgay _dem = new();
        private readonly Dictionary<string, bool> _tick = new(StringComparer.Ordinal);
        private readonly HashSet<string> _closed = new(StringComparer.Ordinal);
        private readonly ComboBox _kho = new() { MinWidth = 110 }, _khu = new() { MinWidth = 140 };
        private readonly WrapPanel _dates = new() { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        private readonly WrapPanel _byRow = new() { ItemSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBox _q = new() { Watermark = "Tìm mã hàng, số lệnh, vị trí", Width = 240 };
        private readonly CheckBox _onlyG = new() { Content = "Chỉ dòng gợi ý", VerticalAlignment = VerticalAlignment.Center };
        private readonly CheckBox _onlyT = new() { Content = "Chỉ dòng nghi trùng", VerticalAlignment = VerticalAlignment.Center, Name = "nsOnlyT" };
        private readonly StackPanel _groups = new() { Spacing = 8 };
        private readonly TextBlock _info = new() { Foreground = NMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _khuSt = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _tot = new() { Foreground = NMuted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _msg = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        private readonly Border _msgBox = new() { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6), Margin = new Thickness(0, 8, 0, 0) };
        private readonly Button _add = new() { Classes = { "primary" }, Name = "nsAdd" };
        private readonly List<Action> _counters = new();
        private string _khoSel = "", _khuSel = "", _ngay = "", _by = "loai"; private bool _loading;
        private List<string> _khuList = new();
        private Window? _w;
        // 1.445: tìm theo số lệnh (gõ / dán) — giữ trong phiên app để mở lại cửa sổ còn nguyên
        private static string _soLast = "";
        private List<string> _tim = new();
        private readonly TextBox _so = new() { Watermark = "Gõ hoặc dán số lệnh: 5RO-010208 hoặc 10208, nhiều số cách nhau bằng dấu phẩy", Width = 420, Name = "nsSo" };
        private static readonly string[] LoaiOrd = { "Nhập sản xuất", "Nhập gởi kho", "Nhập kiểm hàng", "Nhập khác", "Nhập mua ngoài" };

        public NhapSauPicker(EntryView v, SoDoService sd, List<(string, string, string, string, double, string)> kk, NhapSauKk.Kho store, string chot)
        {
            _v = v; _sd = sd; _kk = kk; _store = store; _chot = chot;
            _tim = NhapSauKk.TimOf(_soLast); _so.Text = _soLast;
            if (store.Phieus.Count == 0) _by = "so";   // 1.445: không có file nhập thì không có loại nhập → nhóm theo số lệnh
            Rebuild();
        }

        /// <summary>Ghép lại dòng (sau khi nạp file / thêm dòng): ngày đếm xong từng khu + dòng đã thêm tính cả trang đang sửa (chưa lưu).</summary>
        private void Rebuild()
        {
            var vtC = EntryRules.VtCol(_v.PageCols); var cot = SoDoChon.Cot.Of(_v.PageCols.Select(c => c.Header));
            var curNgay = KiemKeCore.NgayOf(_v._page?.Name ?? "", _v._page?.CreatedAt ?? DateTime.Today.ToString("yyyy-MM-dd"));
            var ndC = NhapSauKk.NgayNhapCol(_v.PageCols.Select(c => c.Header));
            var pc = KiemKeCore.PageCols(_v.PageCols.Select(c => c.Header));
            string G(int r, string k) => pc.TryGetValue(k, out var ci) ? _v._model.Get(r, ci) : "";
            var cur = Enumerable.Range(0, _v._model.RowCount).Select(r => (Vt: _v._model.Get(r, vtC), Ma: cot.Ma >= 0 ? _v._model.Get(r, cot.Ma) : "", Ghi: cot.Ghi >= 0 ? _v._model.Get(r, cot.Ghi) : "",
                Nd: ndC >= 0 ? NhapSauKk.NgayIso(_v._model.Get(r, ndC), curNgay) : "",
                Con: NhapSauKk.ConLai(G(r, "sk"), G(r, "xs"), G(r, "sc")))).Where(x => x.Vt.Trim().Length > 0).ToList();
            // mốc = Ngày nhập của dòng đã đếm; bỏ dòng do chính popup này thêm («nhập sau KK · …»)
            static bool Dem(string ghi) => !(ghi ?? "").Contains(NhapSauKk.GhiTag, StringComparison.OrdinalIgnoreCase);
            _dem = NhapSauKk.DemNgay.Of(_kk.Where(x => Dem(x.Ghi)).Select(x => (x.Vt, x.Ngay)).Concat(cur.Where(x => Dem(x.Ghi)).Select(x => (x.Vt, x.Nd))));
            var added = NhapSauKk.AddedOf(_kk.Select(x => (x.Vt, x.Ma, x.Ghi)).Concat(cur.Select(x => (x.Vt, x.Ma, x.Ghi))));
            _rows = NhapSauKk.Ghep(_sd.B.Pos, _store.Phieus, _dem, _chot, added, _tim);
            // 1.394: cảnh báo trùng với hàng đã đếm (trang đang sửa: dùng số trên màn hình thay cho bản đã lưu)
            var pid = _v._page?.Id ?? "";
            NhapSauKk.DanhTrung(_rows, _kk.Where(x => x.Page != pid).Select(x => (x.Vt, x.Ma, x.Ghi, x.Con)).Concat(cur.Select(x => (x.Vt, x.Ma, x.Ghi, x.Con))));
            foreach (var d in _rows) if (!_tick.ContainsKey(d.Key)) _tick[d.Key] = d.Tick;
            _show = _tim.Count == 0 ? _rows : _rows.Where(d => NhapSauKk.Khop(d.So, _tim)).ToList();
        }

        private List<string> Khos => _show.Select(d => d.Kho).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        private List<string> Khus(string kho) => _show.Where(d => d.Kho == kho).Select(d => d.Khu).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        /// <summary>Dòng theo Kho + Khu (rỗng = tất cả khu).</summary>
        private IEnumerable<NhapSauKk.Dong> Base => _show.Where(d => d.Kho == _khoSel && (_khuSel.Length == 0 || d.Khu == _khuSel));
        /// <summary>Dòng đang hiện: Kho/Khu + Ngày nhập + ô tìm + «Chỉ dòng gợi ý».</summary>
        private List<NhapSauKk.Dong> Vis
        {
            get
            {
                var q = (_q.Text ?? "").Trim();
                return Base.Where(d => NgayOk(d, _ngay) && (_onlyG.IsChecked != true || d.Tick) && (_onlyT.IsChecked != true || (d.Trung.Length > 0 && !d.Added))
                        && (q.Length == 0 || (d.Code + " " + d.Ma + " " + d.So).Contains(q, StringComparison.OrdinalIgnoreCase)))
                    .OrderBy(d => d.Kho, StringComparer.Ordinal).ThenBy(d => d.Khu, StringComparer.Ordinal).ThenBy(d => d.D).ThenBy(d => d.T).ThenBy(d => d.K)
                    .ThenBy(d => d.Ma, StringComparer.Ordinal).ThenBy(d => d.Ngay, StringComparer.Ordinal).ToList();
            }
        }
        /// <summary>1.445: nút lọc «Chưa có ngày» (dòng tìm theo số lệnh / phiếu không có ngày) — "" = tất cả.</summary>
        private const string ChuaNgay = "-";
        private static bool NgayOk(NhapSauKk.Dong d, string ng) => ng.Length == 0 || (ng == ChuaNgay ? d.Ngay.Length == 0 : d.Ngay == ng);
        private string GroupOf(NhapSauKk.Dong d) => _by switch { "so" => d.So, "khu" => "Khu " + d.Khu, _ => d.Loai.Length > 0 ? d.Loai : "(không rõ loại)" };
        private bool Ticked(NhapSauKk.Dong d) => !d.Added && _tick.GetValueOrDefault(d.Key);

        public void Show()
        {
            var load = new Button { Content = "Nạp file nhập…" }; ToolTip.SetTip(load, "File Excel nhập của phần mềm chính (Báo cáo Kho 07 · Nhập xuất chi tiết hoặc Kho 08 · Nhập xuất trong ngày). Nạp nhiều file / nhiều ngày thì cộng dồn.");
            var clear = new Button { Content = "Xóa file đã nạp", Classes = { "ghost" } };
            // 1.445: ô số lệnh — Enter / «Tìm» lấy hàng của các số lệnh đó trong Tồn theo vị trí
            var find = new Button { Content = "Tìm số lệnh", Name = "nsSoFind" }; var unfind = new Button { Content = "Bỏ tìm", Classes = { "ghost" }, Name = "nsSoClear" };
            ToolTip.SetTip(_so, "Lấy mọi dòng trong Tồn theo vị trí có Lô bắt đầu bằng số lệnh này (bỏ khu Z). Gõ đủ 5RO-010208 hoặc chỉ phần số 10208; nhiều số cách nhau bằng dấu phẩy, dấu cách hoặc xuống dòng.");
            find.Click += (_, _) => FindSo();
            unfind.Click += (_, _) => { _so.Text = ""; FindSo(); };
            _so.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; FindSo(); } };
            load.Click += async (_, _) => await LoadFile();
            clear.Click += async (_, _) => await ClearFiles();
            _kho.SelectionChanged += (_, e) => { if (_loading || !ReferenceEquals(e.Source, _kho) || _kho.SelectedItem is not string k) return; Avalonia.Threading.Dispatcher.UIThread.Post(() => { _khoSel = Khos.FirstOrDefault(x => KhoLabel(x) == k) ?? _khoSel; _khuSel = ""; Render(); }); };
            _khu.SelectionChanged += (_, e) => { if (_loading || !ReferenceEquals(e.Source, _khu) || _khu.SelectedIndex < 0 || _khu.SelectedIndex >= _khuList.Count) return; var k = _khuList[_khu.SelectedIndex]; Avalonia.Threading.Dispatcher.UIThread.Post(() => { _khuSel = k; Render(); }); };
            // 1.393: gõ tìm → chờ 250 ms ngừng gõ mới dựng lại danh sách (trước: dựng lại cả danh sách mỗi phím)
            var qTimer = new Avalonia.Threading.DispatcherTimer { Interval = TimeSpan.FromMilliseconds(250) };
            qTimer.Tick += (_, _) => { qTimer.Stop(); Render(); };
            _q.TextChanged += (_, _) => { if (_loading) return; qTimer.Stop(); qTimer.Start(); };
            _onlyG.IsCheckedChanged += (_, _) => { if (!_loading) Render(); };
            _onlyT.IsCheckedChanged += (_, _) => { if (!_loading) Render(); };
            ToolTip.SetTip(_onlyT, "Dòng nhập có cùng mã với hàng đã đếm ở cùng tầng (lệch khoang trong tầng, ≤ 4 pallet ≈ 200–240 kiện), bỏ hàng đã xuất hết. Dòng nghi trùng không tích sẵn.");
            var openAll = new Button { Content = "Mở hết nhóm", Classes = { "ghost" } }; var closeAll = new Button { Content = "Thu gọn hết", Classes = { "ghost" } };
            openAll.Click += (_, _) => { _closed.Clear(); Render(); };
            var copyAll = new Button { Content = "Chép danh sách", Classes = { "ghost" }, Name = "nsCopy" };
            ToolTip.SetTip(copyAll, "Chép các dòng đang hiện (kèm tiêu đề, tách bằng Tab) để dán vào Excel. Bấm 1 dòng rồi Ctrl+C = chép dòng đó; chuột phải dòng = chép ô / dòng / dòng đang tích; kéo chuột trên chữ để bôi đen.");
            copyAll.Click += (_, _) => { var v = Vis; Copy(TableOf(v), $"{v.Count} dòng đang hiện (kèm tiêu đề, dán được vào Excel)"); };
            closeAll.Click += (_, _) => { foreach (var d in Vis) _closed.Add(GroupOf(d)); Render(); };
            _add.Click += (_, _) => AddRows();

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var hb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; hb.Children.Add(load); hb.Children.Add(clear);
            DockPanel.SetDock(hb, Dock.Right); head.Children.Add(hb);
            var hl = new WrapPanel { ItemSpacing = 8, LineSpacing = 4 };
            hl.Children.Add(new Border { Classes = { "pill", "accent" }, Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = $"Thêm vào trang «{_v._page?.Name ?? "đang nhập"}»", FontWeight = FontWeight.SemiBold, FontSize = 12.5 } });
            hl.Children.Add(_info); head.Children.Add(hl);
            var soRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            soRow.Children.Add(Lbl("Số lệnh")); soRow.Children.Add(_so); soRow.Children.Add(find); soRow.Children.Add(unfind);
            var sel = new WrapPanel { ItemSpacing = 8, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            sel.Children.Add(Lbl("Kho")); sel.Children.Add(_kho); sel.Children.Add(Lbl("Khu")); sel.Children.Add(_khu); sel.Children.Add(_khuSt); sel.Children.Add(_q); sel.Children.Add(_onlyG); sel.Children.Add(_onlyT);
            var dateRow = new WrapPanel { ItemSpacing = 6, Margin = new Thickness(0, 0, 0, 4) }; dateRow.Children.Add(Lbl("Ngày nhập")); dateRow.Children.Add(_dates);
            var grpRow = new WrapPanel { ItemSpacing = 6, Margin = new Thickness(0, 0, 0, 8) };
            grpRow.Children.Add(openAll); grpRow.Children.Add(closeAll); grpRow.Children.Add(Lbl("Nhóm theo")); grpRow.Children.Add(_byRow); grpRow.Children.Add(copyAll);
            var top = new StackPanel(); top.Children.Add(soRow); top.Children.Add(sel); top.Children.Add(dateRow); top.Children.Add(grpRow);
            _msgBox.Child = _msg;
            var sum = new DockPanel { Margin = new Thickness(0, 8, 0, 0) }; DockPanel.SetDock(_add, Dock.Right); sum.Children.Add(_add); sum.Children.Add(_tot);
            var close = new Button { Content = "Đóng", IsCancel = true };
            var hint = new TextBlock { Text = "Esc: đóng · tích sẵn = gợi ý (ngày nhập sau Ngày nhập lớn nhất đã đếm ở vị trí đó trên trang kiểm kê, không sau ngày chốt tồn; cùng ngày thì «xem lại»; vị trí chưa có dòng thì xét theo dãy, rồi khu) · dòng tìm theo số lệnh chưa có ngày nhập: tích tay · dòng đã thêm không thêm lần nữa · khu Z không hiện", Foreground = NMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var foot = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(close, Dock.Right); foot.Children.Add(close); foot.Children.Add(hint);
            var bottom = new StackPanel(); bottom.Children.Add(sum); bottom.Children.Add(_msgBox); bottom.Children.Add(foot);
            var body = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
            body.Children.Add(head); body.Children.Add(top); body.Children.Add(bottom);
            body.Children.Add(new ScrollViewer { Content = _groups, Height = 430, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
            _w = Ui.Dialog("Thêm hàng nhập sau kiểm kê", body, 1060);
            _w.AddHandler(InputElement.KeyDownEvent, OnCopyKey, RoutingStrategies.Bubble);
            close.Click += (_, _) => _w.Close();
            _w.Closed += (_, _) => _v._grid.Focus();
            Render();
            _ = Ui.Show(_v, _w);
        }

        private static TextBlock Lbl(string t) => new() { Text = t, Foreground = NMuted, VerticalAlignment = VerticalAlignment.Center };
        private void Say(string text, string tone)
        {
            _msgBox.IsVisible = text.Length > 0; _msg.Text = text;
            var (bg, fg) = tone switch { "ok" => ("#E3F4EA", "#1E7B4A"), "warn" => ("#FFF2D6", "#9A5B00"), _ => ("#EEEBFC", "#5B4BC4") };
            _msgBox.Background = AppTheme.Brush(bg); _msg.Foreground = AppTheme.Brush(fg);
        }
        private static string N(double v) => v.ToString("#,0.##", System.Globalization.CultureInfo.InvariantCulture);
        private static double Net(NhapSauKk.Dong d) => d.Sl * d.Tl;
        private static Button Seg(string text, bool on, Action click)
        {
            var b = new Button { Content = text, Padding = new Thickness(9, 2), MinWidth = 0, Classes = { on ? "primary" : "ghost" } };
            b.Click += (_, _) => click(); return b;
        }

        private void Render()
        {
            var ph = _store.Phieus.Count;
            _info.Text = (ph == 0 ? "Chưa nạp file nhập"
                : $"File nhập: {ph} số lệnh ({NhapSauKk.Dm(_store.TuNgay)} – {NhapSauKk.Dm(_store.DenNgay)}) · {string.Join(", ", _store.Files.TakeLast(2))}")
                + (_tim.Count > 0 ? $" · Đang tìm {_tim.Count} số lệnh" : "")
                + $" · Tồn theo vị trí: {(_sd.DataDate.Length > 0 ? _sd.DataDate : "—")} · Ngày chốt tồn: {(_chot.Length > 0 ? NhapSauKk.Dm(_chot) : "chưa có")}";
            _loading = true;
            var khos = Khos;
            if (!khos.Contains(_khoSel)) _khoSel = khos.FirstOrDefault() ?? "";
            _kho.ItemsSource = khos.Select(KhoLabel).ToList(); _kho.SelectedIndex = khos.IndexOf(_khoSel);
            var khus = Khus(_khoSel);
            if (_khuSel.Length > 0 && !khus.Contains(_khuSel)) _khuSel = "";
            int Open(string k) => _show.Count(d => d.Kho == _khoSel && (k.Length == 0 || d.Khu == k) && !d.Added);
            _khuList = new[] { "" }.Concat(khus).ToList();
            _khu.ItemsSource = _khuList.Select(k => (k.Length == 0 ? "Tất cả khu" : "Khu " + k) + $" ({Open(k)})").ToList(); _khu.SelectedIndex = _khuList.IndexOf(_khuSel);
            _loading = false;
            var kds = _khuSel.Length == 0 ? new List<string>() : _dem.Vt.Where(kv => kv.Key.StartsWith(_khoSel + "." + _khuSel + ".", StringComparison.Ordinal)).Select(kv => kv.Value).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            var kn = kds.LastOrDefault() ?? "";
            _khuSt.Text = _khuSel.Length == 0 ? "" : kds.Count == 0 ? "khu chưa kiểm kê: không tích sẵn"
                : $"đã kiểm kê · gợi ý so với Ngày nhập của từng vị trí trên trang kiểm kê (mới nhất {NhapSauKk.Dm(kn)})";
            _khuSt.Foreground = kn.Length > 0 ? NDoneText : NWarn;
            // ngày nhập (theo Kho / Khu đang xem)
            var bs = Base.ToList();
            var ngs = bs.Select(d => d.Ngay.Length > 0 ? d.Ngay : ChuaNgay).Distinct().OrderBy(x => x == ChuaNgay ? 1 : 0).ThenBy(x => x, StringComparer.Ordinal).ToList();
            if (_ngay.Length > 0 && !ngs.Contains(_ngay)) _ngay = "";
            _dates.Children.Clear();
            foreach (var ng in new[] { "" }.Concat(ngs))
            {
                var n = bs.Count(d => NgayOk(d, ng) && !d.Added); var g = ng;
                _dates.Children.Add(Seg((ng.Length == 0 ? "Tất cả" : ng == ChuaNgay ? "Chưa có ngày" : NhapSauKk.Dm(ng)) + $" ({n})", ng == _ngay, () => { _ngay = g; Render(); }));
            }
            _byRow.Children.Clear();
            foreach (var (k, t) in new[] { ("loai", "Loại nhập"), ("so", "Số lệnh"), ("khu", "Khu") })
                _byRow.Children.Add(Seg(t, k == _by, () => { _by = k; _closed.Clear(); Render(); }));
            RenderGroups();
            if (_msgBox.Tag is not null) { }
            else if (ph == 0 && _tim.Count == 0) Say("Gõ số lệnh rồi bấm Enter: app lấy hàng của số lệnh đó trong Tồn theo vị trí. Có thể nạp thêm file nhập của phần mềm chính (Kho 07 / Kho 08) để có ngày nhập và loại nhập.", "info");
            else if (_show.Count == 0) Say("Không thấy hàng của các số lệnh " + (_tim.Count > 0 ? "đang tìm" : "đã nạp") + " trong Tồn theo vị trí (ngoài khu Z). Nạp file Tồn theo vị trí mới nhất ở module Tồn vị trí rồi mở lại.", "warn");
            else Say("", "");
            _msgBox.Tag = null;
        }

        private const string RowCols = "28,130,*,100,62,72,80,230";
        private const int PageRows = 150;
        private const string RowColsLoai = "28,130,*,100,110,62,72,80,230";

        private void RenderGroups()
        {
            _groups.Children.Clear(); _counters.Clear();
            var vis = Vis;
            var names = vis.Select(GroupOf).Distinct().ToList();
            names = _by == "loai"
                ? names.OrderBy(n => Array.IndexOf(LoaiOrd, n) is var i && i >= 0 ? i : 99).ThenBy(n => n, StringComparer.Ordinal).ToList()
                : names.OrderBy(n => n, StringComparer.Ordinal).ToList();
            foreach (var nm in names) _groups.Children.Add(Group(nm, vis.Where(d => GroupOf(d) == nm).ToList()));
            if (names.Count == 0 && _show.Count > 0)
                _groups.Children.Add(new TextBlock { Text = "Không có dòng nhập nào khớp bộ lọc" + (_ngay == ChuaNgay ? " chưa có ngày nhập" : _ngay.Length > 0 ? $" ngày {NhapSauKk.Dm(_ngay)}" : "") + (_khuSel.Length > 0 ? $" ở khu {_khuSel}" : "") + ".", Foreground = NMuted, Margin = new Thickness(6, 10) });
            Count();
            void Count()
            {
                var tk = vis.Where(Ticked).ToList();
                var nt = vis.Count(d => d.Trung.Length > 0 && !d.Added); var ntk = tk.Count(d => d.Trung.Length > 0);
                _tot.Text = $"{vis.Count} dòng đang hiện · tích {tk.Count} dòng ({N(tk.Sum(d => d.Sl))} kiện/gói, {N(tk.Sum(Net))} kg)"
                    + (nt > 0 ? $" · ⚠ {nt} dòng nghi trùng hàng đã đếm" + (ntk > 0 ? $" ({ntk} đang tích)" : "") : "");
                _tot.Foreground = ntk > 0 ? NWarn : NMuted;
                _add.Content = $"Thêm {tk.Count} dòng vào trang"; _add.IsEnabled = tk.Count > 0;
            }
            _counters.Add(Count);
        }

        private void Recount() { foreach (var a in _counters) a(); }

        // ------------------------------------------------------------------ 1.401: chép (người dùng: «các giá trị không copy được»)
        // Bôi đen chữ bằng chuột (TextSelect chung toàn app) vẫn dùng được; thêm: bấm 1 dòng → Ctrl+C chép cả dòng; chuột phải → chép ô / dòng / dòng đã tích /
        // cả danh sách (tách bằng Tab, dán thẳng vào Excel); nút «Chép danh sách». Chữ dài bị cắt «…» vẫn chép đủ.
        private NhapSauKk.Dong? _cur; private Border? _curB;
        private static readonly IBrush NCur = AppTheme.Brush("#E8F1FD");
        private static readonly System.Globalization.CultureInfo Inv = System.Globalization.CultureInfo.InvariantCulture;
        private const string CopyHead = "Vị trí\tMã hàng\tTên hàng\tSố lệnh\tLoại\tNgày nhập\tSố lượng\tĐơn vị\tNet(kg)\tGợi ý";
        private static string GoiYOf(NhapSauKk.Dong d) => d.Added ? "đã thêm" : d.Trung.Length > 0 ? "⚠ " + d.Trung + " · " + d.Why : d.Why;
        internal static string LineOf(NhapSauKk.Dong d) => string.Join("\t", d.Code, d.Ma, d.Ten, d.So, d.Loai,
            PhatSinhIso(d.Ngay), d.Sl.ToString("0.####", Inv), d.Dv, Net(d).ToString("0.####", Inv), GoiYOf(d));
        private static string PhatSinhIso(string iso) => iso.Length == 10 ? $"{iso[8..10]}/{iso[5..7]}/{iso[..4]}" : iso;
        internal static string TableOf(IEnumerable<NhapSauKk.Dong> rows) => CopyHead + "\n" + string.Join("\n", rows.Select(LineOf));

        private void Copy(string text, string what)
        {
            if (_w?.Clipboard is not { } cb || text.Length == 0) return;
            _ = cb.SetTextAsync(text);
            Say($"Đã chép {what}.", "ok"); _msgBox.Tag = "keep";
        }

        private void HookCopy(Border rb, NhapSauKk.Dong d)
        {
            rb.AddHandler(InputElement.PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(rb).Properties.IsLeftButtonPressed && !e.GetCurrentPoint(rb).Properties.IsRightButtonPressed) return;
                if (_curB is not null && _curB != rb && _curB.Tag is NhapSauKk.Dong od) _curB.Background = od.Added ? NDone : Brushes.Transparent;
                _cur = d; _curB = rb; if (!d.Added) rb.Background = NCur;
                if (e.Source is not CheckBox && (e.Source as Visual)?.FindAncestorOfType<CheckBox>(true) is null) rb.Focus();   // rời ô tìm → Ctrl+C về dòng này
            }, RoutingStrategies.Tunnel, handledEventsToo: true);
            rb.AddHandler(Control.ContextRequestedEvent, (_, e) =>
            {
                var items = new List<MenuItem>();
                MenuItem It(string h, Action a) { var m = new MenuItem { Header = h }; m.Click += (_, _) => a(); return m; }
                var sel = KhoLanh.App.Controls.TextSelect.SelectedText();
                if (sel.Length > 0) items.Add(It("Chép đoạn đã bôi đen", () => Copy(sel, "đoạn đã bôi đen")));
                if (e.Source is Visual sv && (sv as TextBlock ?? sv.FindAncestorOfType<TextBlock>(true)) is { } tb && rb.IsVisualAncestorOf(tb) && !string.IsNullOrEmpty(tb.Text))
                {
                    var full = tb.Text!.StartsWith("⚠ ", StringComparison.Ordinal) || tb.Text == d.Why ? GoiYOf(d) : tb.Text;
                    items.Add(It($"Chép «{(full.Length > 40 ? full[..40] + "…" : full)}»", () => Copy(full, "ô")));
                }
                items.Add(It("Chép cả dòng", () => Copy(LineOf(d), "1 dòng")));
                var tk = Vis.Where(Ticked).ToList();
                if (tk.Count > 0) items.Add(It($"Chép các dòng đang tích ({tk.Count})", () => Copy(TableOf(tk), $"{tk.Count} dòng đang tích (kèm tiêu đề, dán được vào Excel)")));
                var all = Vis;
                items.Add(It($"Chép cả danh sách đang hiện ({all.Count} dòng)", () => Copy(TableOf(all), $"{all.Count} dòng (kèm tiêu đề, dán được vào Excel)")));
                new ContextMenu { ItemsSource = items, Placement = PlacementMode.Pointer }.Open(rb);
                e.Handled = true;
            }, RoutingStrategies.Tunnel | RoutingStrategies.Bubble);
        }

        /// <summary>Ctrl+C khi chưa bôi đen chữ: chép dòng đang chọn (bấm vào dòng).</summary>
        private void OnCopyKey(object? _, KeyEventArgs e)
        {
            if (e.Handled || e.Key != Key.C || (e.KeyModifiers & KeyModifiers.Control) == 0 || (e.KeyModifiers & (KeyModifiers.Alt | KeyModifiers.Shift)) != 0) return;
            if (_w?.FocusManager?.GetFocusedElement() is TextBox) return;
            if (KhoLanh.App.Controls.TextSelect.HasSelection) return;
            if (_cur is null) return;
            Copy(LineOf(_cur), "1 dòng (Vị trí, Mã hàng, Số lệnh, Ngày nhập, Số lượng, Net, Gợi ý — tách bằng Tab)");
            e.Handled = true;
        }

        private Control Group(string nm, List<NhapSauKk.Dong> gr)
        {
            var open = gr.Where(d => !d.Added).ToList(); var isClosed = _closed.Contains(nm);
            var caret = new TextBlock { Text = isClosed ? "▸" : "▾", Foreground = NMuted, VerticalAlignment = VerticalAlignment.Center, Width = 16 };
            var gcb = new CheckBox { Name = "nsGrp", IsEnabled = open.Count > 0, VerticalAlignment = VerticalAlignment.Center, Tag = nm };
            ToolTip.SetTip(gcb, "Tích / bỏ cả nhóm");
            var meta = new TextBlock { Foreground = NMuted, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
            var pill = new TextBlock { FontSize = 12, FontWeight = FontWeight.SemiBold };
            var pillB = new Border { Classes = { "pill" }, Padding = new Thickness(8, 2), VerticalAlignment = VerticalAlignment.Center, Child = pill };
            var title = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
            title.Children.Add(new TextBlock { Text = nm, FontWeight = FontWeight.SemiBold, FontSize = 14, Foreground = NText }); title.Children.Add(meta);
            var hg = new Grid { ColumnDefinitions = new ColumnDefinitions("20,28,*,Auto") };
            Grid.SetColumn(gcb, 1); Grid.SetColumn(title, 2); Grid.SetColumn(pillB, 3);
            hg.Children.Add(caret); hg.Children.Add(gcb); hg.Children.Add(title); hg.Children.Add(pillB);
            var header = new Border { Background = NBg, Padding = new Thickness(10, 6), Child = hg, Cursor = new Cursor(StandardCursorType.Hand) };
            var rowsPanel = new StackPanel { IsVisible = !isClosed };
            var rowBoxes = new List<(NhapSauKk.Dong D, CheckBox Cb)>();
            void Sync()
            {
                var n = open.Count(Ticked);
                gcb.IsChecked = open.Count == 0 ? false : n == open.Count ? true : n == 0 ? false : null;
                var tr = open.Count(d => d.Trung.Length > 0);
                meta.Text = $"{gr.Count} dòng · {N(gr.Sum(d => d.Sl))} kiện/gói" + (open.Count < gr.Count ? $" · đã thêm {gr.Count - open.Count}" : "") + (tr > 0 ? $" · ⚠ {tr} nghi trùng" : "");
                pill.Text = $"tích {n}/{open.Count}";
                pillB.Classes.Set("accent", n > 0);
                foreach (var (d, cb) in rowBoxes) cb.IsChecked = Ticked(d);
            }
            void Fill()
            {
                if (rowsPanel.Children.Count > 0) return;
                var cols = _by == "loai" ? RowCols : RowColsLoai;
                var hd = new Grid { ColumnDefinitions = new ColumnDefinitions(cols), Margin = new Thickness(10, 4, 10, 2) };
                var hs = new List<string> { "", "Vị trí", "Mã hàng", "Số lệnh" }; if (_by != "loai") hs.Add("Loại"); hs.AddRange(new[] { "Ngày nhập", "Số lượng", "Net(kg)", "Gợi ý" });
                for (var i = 0; i < hs.Count; i++) { var t = new TextBlock { Text = hs[i], FontSize = 12, Foreground = NMuted, FontWeight = FontWeight.SemiBold, HorizontalAlignment = hs[i] is "Số lượng" or "Net(kg)" ? HorizontalAlignment.Right : HorizontalAlignment.Left, Margin = new Thickness(4, 0) }; Grid.SetColumn(t, i); hd.Children.Add(t); }
                rowsPanel.Children.Add(hd);
                AddRowsUi(0);
            }
            // 1.393: nhóm lớn chỉ dựng trước PageRows dòng (mỗi dòng ~10 control) + nút «Hiện thêm» — tích cả nhóm vẫn tính đủ mọi dòng
            void AddRowsUi(int from)
            {
                var cols = _by == "loai" ? RowCols : RowColsLoai;
                var to = Math.Min(gr.Count, from + PageRows);
                foreach (var d in gr.Skip(from).Take(to - from))
                {
                    var g = new Grid { ColumnDefinitions = new ColumnDefinitions(cols) };
                    var cb = new CheckBox { Name = "nsRow", IsChecked = Ticked(d), IsEnabled = !d.Added, VerticalAlignment = VerticalAlignment.Center, Tag = d.Key };
                    var dd = d; cb.Click += (_, _) => { _tick[dd.Key] = cb.IsChecked == true; Sync(); Recount(); };
                    rowBoxes.Add((d, cb));
                    var vals = new List<string> { d.Code, d.Ma, d.So }; if (_by != "loai") vals.Add(d.Loai);
                    vals.AddRange(new[] { NhapSauKk.Dm(d.Ngay), N(d.Sl), N(Net(d)), d.Added ? "đã thêm" : d.Trung.Length > 0 ? "⚠ " + d.Trung : d.Why });
                    g.Children.Add(cb);
                    for (var i = 0; i < vals.Count; i++)
                    {
                        var last = i == vals.Count - 1; var num = i == vals.Count - 2 || i == vals.Count - 3;
                        var t = new TextBlock { Text = vals[i], FontSize = 12.5, Margin = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis,
                            HorizontalAlignment = num ? HorizontalAlignment.Right : HorizontalAlignment.Left,
                            Foreground = d.Added ? NDoneText : last && (d.State == NhapSauKk.Cung || d.Trung.Length > 0) ? NWarn : last ? NMuted : NText };
                        if (last || i == 1) ToolTip.SetTip(t, last && d.Trung.Length > 0 ? d.Trung + "\n" + d.Why : vals[i]);
                        Grid.SetColumn(t, i + 1); g.Children.Add(t);
                    }
                    var rb = new Border { Background = d.Added ? NDone : Brushes.Transparent, BorderBrush = NLine, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(10, 4), Child = g, Tag = d, Name = "nsLine", Focusable = true };
                    HookCopy(rb, d);
                    rowsPanel.Children.Add(rb);
                }
                if (to < gr.Count)
                {
                    var more = new Button { Content = $"Hiện thêm {Math.Min(PageRows, gr.Count - to)} dòng (còn {gr.Count - to})", Classes = { "ghost" }, Margin = new Thickness(10, 4) };
                    more.Click += (_, _) => { rowsPanel.Children.Remove(more); AddRowsUi(to); Sync(); };
                    rowsPanel.Children.Add(more);
                }
            }
            if (!isClosed) Fill();
            gcb.Click += (_, _) =>
            {
                var all = open.Any(d => !Ticked(d));
                foreach (var d in open) _tick[d.Key] = all;
                Sync(); Recount();
            };
            header.PointerPressed += (_, e) =>
            {
                if (e.Source is Visual sv && sv.FindAncestorOfType<CheckBox>(true) is not null) return;
                var c = !rowsPanel.IsVisible; if (c) { Fill(); Sync(); _closed.Remove(nm); } else _closed.Add(nm);
                rowsPanel.IsVisible = c; caret.Text = c ? "▾" : "▸";
            };
            Sync();
            return new Border { BorderBrush = NLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), ClipToBounds = true, Child = new StackPanel { Children = { header, rowsPanel } } };
        }

        private void AddRows()
        {
            var v = _v; var rs = Vis.Where(Ticked).ToList(); if (rs.Count == 0) return;
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header)); var ngCol = NhapSauKk.NgayNhapCol(v.PageCols.Select(c => c.Header));
            var start = v._model.UsedRows(); var cells = new List<(int, int, string)>();
            for (var i = 0; i < rs.Count; i++) foreach (var (c, val) in NhapSauKk.Cells(cot, ngCol, rs[i], _sd.SizeOf)) cells.Add((start + i, c, val));
            v._model.SetCells(cells);
            v._grid.Select(start, Math.Max(0, cot.Vt)); v._grid.Refresh();
            Rebuild();
            Say($"Đã thêm {rs.Count} dòng ({N(rs.Sum(d => d.Sl))}) từ dòng {start + 1}. Bấm Lưu (Ctrl+S) để ghi trang.", "ok"); _msgBox.Tag = "keep";
            Render();
        }

        private async Task LoadFile()
        {
            if (_w is null) return;
            var path = await Ui.OpenFile(_w, "Chọn file nhập của phần mềm chính", "xlsx;xls;xlsm;csv", "Excel");
            if (path is null) return;
            var s = App.Services; var near = _chot.Length > 0 ? _chot : DateTime.Today.ToString("yyyy-MM-dd");
            var user = s.Session.Username; var name = Path.GetFileName(path);
            var (ok, r) = await Ui.Busy(_w, "Đang đọc file nhập…", () =>
            {
                var k = NhapSauKk.DocFile(path, int.Parse(near[..4]), near);
                if (k.Phieus.Count == 0) return (k, (0, 0), (NhapSauKk.Kho?)null);
                var m = NhapSauKk.Merge(s.Lan, k.Phieus, name, user);
                s.Audit.Log(user, "Kiểm kê: nạp file nhập sau kiểm kê", $"{name} · {k.Phieus.Count} số lệnh");
                return (k, m, NhapSauKk.Load(s.Lan));
            });
            if (!ok) return;
            var (doc, (moi, cn), store) = r;
            if (store is null) { await Ui.Message(_w, "Không đọc được số lệnh nào từ file.\n" + string.Join("\n", doc.Notes), "Nạp file nhập"); return; }
            KhoLanh.Core.NapGoc.NapGocService.Luu(path, "so-lieu-kiem-ke", "Kiểm kê · file nhập sau kiểm kê", "m9");   // 1.436
            _store = store; Rebuild();
            var ngays = doc.Phieus.Select(p => p.Ngay).Where(x => x.Length > 0).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            Say($"Đã nạp {name}: {doc.Dong} dòng, {doc.Phieus.Count} số lệnh" + (ngays.Count > 0 ? $" ({NhapSauKk.Dm(ngays[0])} – {NhapSauKk.Dm(ngays[^1])})" : "")
                + $" · {moi} số lệnh mới" + (cn > 0 ? $", {cn} cập nhật" : "") + (doc.Notes.Count > 0 ? " · " + string.Join(" ", doc.Notes) : ""), doc.Notes.Count > 0 ? "warn" : "ok");
            _msgBox.Tag = "keep"; Render();
        }

        /// <summary>1.445: tìm hàng theo số lệnh đã gõ (ô trống = bỏ tìm). Báo số lệnh không có trong Tồn theo vị trí / chỉ có ở khu Z.</summary>
        private void FindSo()
        {
            var text = (_so.Text ?? "").Trim(); _soLast = text; _tim = NhapSauKk.TimOf(text);
            if (_store.Phieus.Count == 0) _by = "so";
            Rebuild();
            if (_tim.Count > 0)
            {
                var found = _show;
                if (found.Any(d => d.Tim)) { _loading = true; _onlyG.IsChecked = false; _loading = false; }   // dòng tìm theo số lệnh không tích sẵn → đừng ẩn
                var (khong, chiZ) = NhapSauKk.TimThieu(_sd.B.Pos, _tim);
                // nhảy tới Kho của dòng tìm được (nếu đang xem kho khác)
                if (found.Count > 0 && !found.Any(d => d.Kho == _khoSel)) { _khoSel = found[0].Kho; _khuSel = ""; }
                _ngay = ""; _closed.Clear();
                var msg = found.Count == 0 ? "Không thấy hàng của số lệnh đã gõ trong Tồn theo vị trí (ngoài khu Z)."
                    : $"Tìm thấy {found.Count} dòng của {found.Select(d => d.So).Distinct().Count()} số lệnh ({N(found.Sum(d => d.Sl))} kiện/gói)."
                      + (found.Any(d => d.Tim) ? " Chưa có ngày nhập nên không tích sẵn: tích tay dòng cần thêm." : "");
                if (khong.Count > 0) msg += $" Không có trong Tồn theo vị trí: {string.Join(", ", khong.Take(8))}.";
                if (chiZ.Count > 0) msg += $" Chỉ có ở khu Z (chưa vào vị trí): {string.Join(", ", chiZ.Take(8))}.";
                Say(msg, found.Count == 0 || khong.Count > 0 || chiZ.Count > 0 ? "warn" : "ok"); _msgBox.Tag = "keep";
            }
            Render();
        }

        private async Task ClearFiles()
        {
            if (_w is null || _store.Phieus.Count == 0) return;
            if (!await Ui.Confirm(_w, $"Xóa {_store.Phieus.Count} số lệnh đã nạp từ file nhập? Dòng đã thêm vào trang kiểm kê vẫn giữ nguyên.", "Xóa file đã nạp", "Xóa")) return;
            var s = App.Services;
            if (!(await Ui.Busy(_w, "Đang xóa…", () => { NhapSauKk.Clear(s.Lan); s.Audit.Log(s.Session.Username, "Kiểm kê: xóa file nhập sau kiểm kê", ""); })).Done) return;
            _store = new NhapSauKk.Kho(); Rebuild(); Render();
        }
    }
}
