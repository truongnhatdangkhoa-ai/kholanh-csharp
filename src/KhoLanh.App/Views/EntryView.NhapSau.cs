using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.Entry;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.389 — Nhập kiểm kê › «Thêm hàng nhập sau kiểm kê (F6)» (mẫu người dùng duyệt 09/12/2026): popup sơ đồ giống «Chọn vị trí trên sơ đồ (F4)».
/// Nạp file nhập của phần mềm chính (Kho 07 / Kho 08 — chỉ lấy Số lệnh + Ngày + Loại, cộng dồn), app tìm hàng của các số lệnh đó trong Tồn theo vị trí
/// (Lô Batch bắt đầu bằng số lệnh, bỏ khu Z). Ô có hàng nhập mới tô vàng; bấm ô / cả dãy / cả khu → danh sách dòng có ô tích (tích sẵn = gợi ý:
/// khu đếm xong trước ngày nhập, không sau ngày chốt tồn) → «Thêm N dòng vào trang» thành dòng kiểm kê thường, Ghi chú «nhập sau KK · 5RO-…» (chống thêm trùng).
/// Lõi: <see cref="NhapSauKk"/>.
/// </summary>
public partial class EntryView
{
    private Button? _nsBtn;

    private void InitNhapSau()
    {
        _nsBtn = new Button { Content = "Thêm hàng nhập sau kiểm kê (F6)", IsVisible = false, Name = "NhapSauButton" };
        ToolTip.SetTip(_nsBtn, "Trong lúc kiểm kê vẫn có hàng nhập: nạp file nhập của phần mềm chính, chọn trên sơ đồ các ô có hàng nhập lên lại khu đã đếm xong, tích dòng cần thêm vào trang.");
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
        _nsBtn.IsVisible = Svc.CanEdit && EntryRules.VtCol(cols) >= 0 && KiemKeCore.IsKiemKe(hs);
    }

    private async Task OpenNhapSau()
    {
        if (!CanPickSoDo) { if (_model.ReadOnly) await Ui.Message(this, "Trang đang chỉ xem (thùng rác / không có quyền sửa) — không thêm dòng được.", "Chỉ xem"); return; }
        var s = App.Services;
        SoDoService? sd = null; List<(string Vt, string Ngay, string Ma, string Ghi)> kk = new(); NhapSauKk.Kho? store = null; var chot = "";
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
        private static readonly IBrush NBg = AppTheme.Card, NNew = AppTheme.Brush("#FFF2D6"), NNewLine = AppTheme.Brush("#9A5B00"), NDone = AppTheme.Brush("#E3F4EA"),
            NDoneLine = AppTheme.Brush("#1E7B4A"), NPick = AppTheme.Brush("#1F6FD6"), NLine = AppTheme.Brush("#C9D2DC"), NText = AppTheme.Brush("#1A2433"), NMuted = AppTheme.Brush("#5D6B78");
        private readonly EntryView _v; private readonly SoDoService _sd; private readonly List<(string Vt, string Ngay, string Ma, string Ghi)> _kk;
        private NhapSauKk.Kho _store; private readonly string _chot;
        private List<NhapSauKk.Dong> _rows = new();
        private readonly Dictionary<string, bool> _tick = new(StringComparer.Ordinal);
        private readonly HashSet<string> _picked = new(StringComparer.Ordinal);
        private readonly ComboBox _kho = new() { MinWidth = 110 }, _khu = new() { MinWidth = 100 };
        private readonly WrapPanel _days = new() { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        private readonly WrapPanel _dates = new() { ItemSpacing = 4, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center };
        private readonly Grid _map = new() { HorizontalAlignment = HorizontalAlignment.Left };
        private readonly TextBlock _info = new() { Foreground = NMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        private readonly TextBlock _khuSt = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
        private readonly TextBlock _selInfo = new() { Foreground = NMuted, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
        private readonly StackPanel _list = new();
        private readonly TextBlock _msg = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5 };
        private readonly Border _msgBox = new() { Padding = new Thickness(10, 8), CornerRadius = new CornerRadius(6) };
        private readonly Button _add = new() { Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        private string _khoSel = "", _khuSel = "", _ngay = ""; private int _day = 1; private bool _loading;
        private Window? _w;

        public NhapSauPicker(EntryView v, SoDoService sd, List<(string, string, string, string)> kk, NhapSauKk.Kho store, string chot)
        { _v = v; _sd = sd; _kk = kk; _store = store; _chot = chot; Rebuild(); }

        /// <summary>Ghép lại dòng (sau khi nạp file / thêm dòng): ngày đếm xong từng khu + dòng đã thêm tính cả trang đang sửa (chưa lưu).</summary>
        private void Rebuild()
        {
            var vtC = EntryRules.VtCol(_v.PageCols); var cot = SoDoChon.Cot.Of(_v.PageCols.Select(c => c.Header));
            var cur = Enumerable.Range(0, _v._model.RowCount).Select(r => (Vt: _v._model.Get(r, vtC), Ma: cot.Ma >= 0 ? _v._model.Get(r, cot.Ma) : "", Ghi: cot.Ghi >= 0 ? _v._model.Get(r, cot.Ghi) : "")).Where(x => x.Vt.Trim().Length > 0).ToList();
            var curNgay = KiemKeCore.NgayOf(_v._page?.Name ?? "", _v._page?.CreatedAt ?? DateTime.Today.ToString("yyyy-MM-dd"));
            var others = _kk.Where(x => true).ToList();
            var khu = NhapSauKk.KhuDates(others.Select(x => (x.Vt, x.Ngay)).Concat(cur.Select(x => (x.Vt, curNgay))));
            var added = NhapSauKk.AddedOf(others.Select(x => (x.Vt, x.Ma, x.Ghi)).Concat(cur.Select(x => (x.Vt, x.Ma, x.Ghi))));
            _rows = NhapSauKk.Ghep(_sd.B.Pos, _store.Phieus, khu, _chot, added);
            foreach (var d in _rows) if (!_tick.ContainsKey(d.Key)) _tick[d.Key] = d.Tick;
        }

        private List<NhapSauKk.Dong> Vis => _rows.Where(d => _ngay.Length == 0 || d.Ngay == _ngay).ToList();
        private List<string> Khos => _rows.Select(d => d.Kho).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        private List<string> Khus(string kho) => _rows.Where(d => d.Kho == kho).Select(d => d.Khu).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
        // 1.391: dãy theo bộ lọc Ngày nhập — chỉ hiện dãy có hàng nhập của ngày đang lọc (trước đây dãy trống vẫn hiện → sơ đồ trắng)
        private List<int> Days => Vis.Where(d => d.Kho == _khoSel && d.Khu == _khuSel).Select(d => d.D).Distinct().OrderBy(x => x).ToList();
        private List<string> _khuList = new();
        private int OpenIn(string kho, string khu, int? day = null) => Vis.Count(d => d.Kho == kho && d.Khu == khu && (day is null || d.D == day) && !d.Added);

        public void Show()
        {
            var load = new Button { Content = "Nạp file nhập…" }; ToolTip.SetTip(load, "File Excel nhập của phần mềm chính (Báo cáo Kho 07 · Nhập xuất chi tiết hoặc Kho 08 · Nhập xuất trong ngày). Nạp nhiều file / nhiều ngày thì cộng dồn.");
            var clear = new Button { Content = "Xóa file đã nạp", Classes = { "ghost" } };
            load.Click += async (_, _) => await LoadFile();
            clear.Click += async (_, _) => await ClearFiles();
            _kho.SelectionChanged += (_, e) => { if (_loading || !ReferenceEquals(e.Source, _kho) || _kho.SelectedItem is not string k) return; Avalonia.Threading.Dispatcher.UIThread.Post(() => { _khoSel = Khos.FirstOrDefault(x => KhoLabel(x) == k) ?? _khoSel; _khuSel = ""; _picked.Clear(); Render(); }); };
            _khu.SelectionChanged += (_, e) => { if (_loading || !ReferenceEquals(e.Source, _khu) || _khu.SelectedIndex < 0 || _khu.SelectedIndex >= _khuList.Count) return; var k = _khuList[_khu.SelectedIndex]; Avalonia.Threading.Dispatcher.UIThread.Post(() => { _khuSel = k; _day = 0; _picked.Clear(); Render(); }); };
            var pickDay = new Button { Content = "Chọn cả dãy" }; var pickKhu = new Button { Content = "Chọn cả khu" }; var none = new Button { Content = "Bỏ chọn", Classes = { "ghost" } };
            pickDay.Click += (_, _) => { foreach (var d in Vis.Where(d => d.Kho == _khoSel && d.Khu == _khuSel && d.D == _day)) _picked.Add(d.Code); Render(); };
            pickKhu.Click += (_, _) => { foreach (var d in Vis.Where(d => d.Kho == _khoSel && d.Khu == _khuSel)) _picked.Add(d.Code); Render(); };
            none.Click += (_, _) => { _picked.Clear(); Render(); };
            var all = new Button { Content = "Tích hết", Classes = { "ghost" } }; var noTick = new Button { Content = "Bỏ tích", Classes = { "ghost" } };
            all.Click += (_, _) => { foreach (var d in SelRows()) if (!d.Added) _tick[d.Key] = true; Render(); };
            noTick.Click += (_, _) => { foreach (var d in SelRows()) _tick[d.Key] = false; Render(); };
            _add.Click += (_, _) => AddRows();

            var head = new DockPanel { Margin = new Thickness(0, 0, 0, 8) };
            var hb = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; hb.Children.Add(load); hb.Children.Add(clear);
            DockPanel.SetDock(hb, Dock.Right); head.Children.Add(hb);
            var hl = new WrapPanel { ItemSpacing = 8, LineSpacing = 4 };
            hl.Children.Add(new Border { Classes = { "pill", "accent" }, Padding = new Thickness(10, 3), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = $"Thêm vào trang «{_v._page?.Name ?? "đang nhập"}»", FontWeight = FontWeight.SemiBold, FontSize = 12.5 } });
            hl.Children.Add(_info); head.Children.Add(hl);
            var sel = new WrapPanel { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 6) };
            sel.Children.Add(Lbl("Kho")); sel.Children.Add(_kho); sel.Children.Add(Lbl("Khu")); sel.Children.Add(_khu); sel.Children.Add(_khuSt);
            var dayRow = new WrapPanel { ItemSpacing = 6, Margin = new Thickness(0, 0, 0, 4) }; dayRow.Children.Add(Lbl("Dãy")); dayRow.Children.Add(_days);
            var dateRow = new WrapPanel { ItemSpacing = 6, Margin = new Thickness(0, 0, 0, 6) }; dateRow.Children.Add(Lbl("Ngày nhập")); dateRow.Children.Add(_dates);
            var legend = new WrapPanel { ItemSpacing = 12, Margin = new Thickness(0, 0, 0, 6) };
            legend.Children.Add(Swatch(NBg, NLine, "Không có hàng nhập mới")); legend.Children.Add(Swatch(NNew, NNewLine, "Có hàng nhập mới"));
            legend.Children.Add(Swatch(NDone, NDoneLine, "Đã thêm vào trang")); legend.Children.Add(Swatch(NPick, NPick, "Đang chọn"));
            var left = new StackPanel(); left.Children.Add(sel); left.Children.Add(dayRow); left.Children.Add(dateRow); left.Children.Add(legend);
            left.Children.Add(new ScrollViewer { Content = _map, MaxHeight = 430, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Auto });
            _msgBox.Child = _msg;
            var right = new StackPanel { Spacing = 8, Width = 330, Margin = new Thickness(18, 0, 0, 0) };
            var r1 = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 }; r1.Children.Add(pickDay); r1.Children.Add(pickKhu); r1.Children.Add(none);
            var r2 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 }; r2.Children.Add(all); r2.Children.Add(noTick);
            right.Children.Add(r1); right.Children.Add(_selInfo);
            right.Children.Add(new Border { BorderBrush = NLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = new ScrollViewer { Content = _list, Height = 280 } });
            right.Children.Add(r2); right.Children.Add(_add); right.Children.Add(_msgBox);
            var mid = new DockPanel(); DockPanel.SetDock(right, Dock.Right); mid.Children.Add(right); mid.Children.Add(left);
            var close = new Button { Content = "Đóng", IsCancel = true };
            var hint = new TextBlock { Text = "Esc: đóng · tích sẵn = gợi ý (khu đếm xong trước ngày nhập, không sau ngày chốt tồn) · khu Z không hiện · rê chuột lên ô để xem hàng", Foreground = NMuted, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
            var foot = new DockPanel { Margin = new Thickness(0, 12, 0, 0) }; DockPanel.SetDock(close, Dock.Right); foot.Children.Add(close); foot.Children.Add(hint);
            var body = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
            body.Children.Add(head); body.Children.Add(foot); body.Children.Add(mid);
            _w = Ui.Dialog("Thêm hàng nhập sau kiểm kê", body, 1000);
            close.Click += (_, _) => _w.Close();
            _w.Closed += (_, _) => _v._grid.Focus();
            Render();
            _ = Ui.Show(_v, _w);
        }

        private static TextBlock Lbl(string t) => new() { Text = t, Foreground = NMuted, VerticalAlignment = VerticalAlignment.Center };
        private static Control Swatch(IBrush bg, IBrush bd, string t)
        {
            var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            p.Children.Add(new Border { Width = 12, Height = 12, Background = bg, BorderBrush = bd, BorderThickness = new Thickness(1.5), CornerRadius = new CornerRadius(2), VerticalAlignment = VerticalAlignment.Center });
            p.Children.Add(new TextBlock { Text = t, FontSize = 12, Foreground = NMuted });
            return p;
        }
        private void Say(string text, string tone)
        {
            _msgBox.IsVisible = text.Length > 0; _msg.Text = text;
            var (bg, fg) = tone switch { "ok" => ("#E3F4EA", "#1E7B4A"), "warn" => ("#FFF2D6", "#9A5B00"), _ => ("#EEEBFC", "#5B4BC4") };
            _msgBox.Background = AppTheme.Brush(bg); _msg.Foreground = AppTheme.Brush(fg);
        }
        private List<NhapSauKk.Dong> SelRows() => Vis.Where(d => _picked.Contains(d.Code)).ToList();
        private static string N(double v) => v.ToString("#,0.##");

        private void Render()
        {
            var ph = _store.Phieus.Count;
            _info.Text = ph == 0 ? "Chưa nạp file nhập — bấm «Nạp file nhập…»."
                : $"File nhập: {ph} số lệnh ({NhapSauKk.Dm(_store.TuNgay)} – {NhapSauKk.Dm(_store.DenNgay)}) · {string.Join(", ", _store.Files.TakeLast(2))}"
                  + $" · Tồn theo vị trí: {(_sd.DataDate.Length > 0 ? _sd.DataDate : "—")} · Ngày chốt tồn: {(_chot.Length > 0 ? NhapSauKk.Dm(_chot) : "chưa có")}";
            _loading = true;
            var khos = Khos;
            if (!khos.Contains(_khoSel)) _khoSel = khos.FirstOrDefault() ?? "";
            _kho.ItemsSource = khos.Select(KhoLabel).ToList(); _kho.SelectedIndex = khos.IndexOf(_khoSel);
            var khus = Khus(_khoSel);
            if (!khus.Contains(_khuSel)) _khuSel = khus.FirstOrDefault() ?? "";
            _khuList = khus; _khu.ItemsSource = khus.Select(k => { var n = OpenIn(_khoSel, k); return n > 0 ? $"Khu {k} ({n})" : $"Khu {k}"; }).ToList(); _khu.SelectedIndex = khus.IndexOf(_khuSel);
            _loading = false;
            var kn = _rows.FirstOrDefault(d => d.Kho == _khoSel && d.Khu == _khuSel)?.KhuNgay ?? "";
            _khuSt.Text = _khuSel.Length == 0 ? "" : kn.Length > 0 ? $"đã kiểm kê xong {NhapSauKk.Dm(kn)}" : "khu chưa kiểm kê: không tích sẵn";
            _khuSt.Foreground = AppTheme.Brush(kn.Length > 0 ? "#1E7B4A" : "#9A5B00");
            var days = Days; if (!days.Contains(_day)) _day = days.FirstOrDefault();
            _days.Children.Clear();
            foreach (var d in days)
            {
                var nd = OpenIn(_khoSel, _khuSel, d);
                var b = new Button { Content = nd > 0 ? $"{Two(d)} ({nd})" : Two(d), Padding = new Thickness(9, 2), MinWidth = 0, Classes = { d == _day ? "primary" : "ghost" } };
                b.Click += (_, _) => { _day = d; Render(); }; _days.Children.Add(b);
            }
            if (days.Count == 0 && _khuSel.Length > 0) _days.Children.Add(new TextBlock { Text = _ngay.Length > 0 ? $"khu này không có hàng nhập ngày {NhapSauKk.Dm(_ngay)}" : "khu này không có hàng nhập", Foreground = NMuted, VerticalAlignment = VerticalAlignment.Center });
            // ngày nhập (của khu đang xem)
            var inKhu = _rows.Where(d => d.Kho == _khoSel && d.Khu == _khuSel && !d.Added).ToList();
            _dates.Children.Clear();
            foreach (var ng in new[] { "" }.Concat(inKhu.Select(d => d.Ngay).Distinct().OrderBy(x => x, StringComparer.Ordinal)))
            {
                var n = inKhu.Count(d => ng.Length == 0 || d.Ngay == ng);
                var b = new Button { Content = (ng.Length == 0 ? "Tất cả" : NhapSauKk.Dm(ng)) + $" ({n})", Padding = new Thickness(9, 2), MinWidth = 0, Classes = { ng == _ngay ? "primary" : "ghost" } };
                var g = ng; b.Click += (_, _) => { _ngay = g; Render(); }; _dates.Children.Add(b);
            }
            RenderMap(); RenderList();
            if (ph == 0) Say("Nạp file nhập của phần mềm chính (Kho 07 hoặc Kho 08). App chỉ lấy Số lệnh + Ngày chứng từ + Loại; hàng và vị trí lấy từ Tồn theo vị trí.", "info");
            else if (_rows.Count == 0) Say("Không thấy hàng của các số lệnh đã nạp trong Tồn theo vị trí (ngoài khu Z). Nạp file Tồn theo vị trí mới nhất ở module Tồn vị trí rồi mở lại.", "warn");
            else if (_msgBox.Tag is null) Say("", "");
            _msgBox.Tag = null;
        }

        private void RenderMap()
        {
            _map.Children.Clear(); _map.RowDefinitions.Clear(); _map.ColumnDefinitions.Clear();
            if (_khoSel.Length == 0) return;
            var pos = _sd.B.Pos.Where(p => !p.Z && p.Kho == _khoSel && p.Khu == _khuSel && p.D == _day).ToList();
            var vis = Vis.Where(d => d.Kho == _khoSel && d.Khu == _khuSel && d.D == _day).ToList();
            int nt = Math.Max(pos.Count > 0 ? pos.Max(p => p.T) : 0, vis.Count > 0 ? vis.Max(d => d.T) : 0), nk = Math.Max(pos.Count > 0 ? pos.Max(p => p.K) : 0, vis.Count > 0 ? vis.Max(d => d.K) : 0);
            _map.ColumnDefinitions.Add(new ColumnDefinition(34, GridUnitType.Pixel));
            for (var k = 0; k < nk; k++) _map.ColumnDefinitions.Add(new ColumnDefinition(92, GridUnitType.Pixel));
            _map.RowDefinitions.Add(new RowDefinition(22, GridUnitType.Pixel));
            for (var t = 0; t < nt; t++) _map.RowDefinitions.Add(new RowDefinition(50, GridUnitType.Pixel));
            for (var k = 1; k <= nk; k++) Put(new TextBlock { Text = "Khoang " + k, FontSize = 11.5, Foreground = NMuted, HorizontalAlignment = HorizontalAlignment.Center }, 0, k);
            for (var t = 1; t <= nt; t++) Put(new TextBlock { Text = "T" + t, FontWeight = FontWeight.SemiBold, Foreground = NMuted, VerticalAlignment = VerticalAlignment.Center }, nt - t + 1, 0);
            for (var t = 1; t <= nt; t++)
                for (var k = 1; k <= nk; k++)
                {
                    var code = CodeOf(_khoSel, _khuSel, _day, t, k);
                    var rs = vis.Where(d => d.Code == code).ToList();
                    if (rs.Count == 0) { Put(new Border { Margin = new Thickness(2), Background = NBg, BorderBrush = NLine, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6) }, nt - t + 1, k); continue; }
                    var done = rs.All(d => d.Added); var pk = _picked.Contains(code);
                    var open = rs.Where(d => !d.Added).ToList();
                    var b = new Button
                    {
                        Content = new TextBlock { Text = done ? "đã thêm" : $"+{N(open.Sum(d => d.Sl))}\n{open.Select(d => d.Ma).Distinct().Count()} mã", TextAlignment = TextAlignment.Center, FontSize = 12 },
                        Margin = new Thickness(2), Padding = new Thickness(2), MinWidth = 0, HorizontalAlignment = HorizontalAlignment.Stretch, VerticalAlignment = VerticalAlignment.Stretch,
                        HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center,
                        Background = done ? NDone : NNew, Foreground = done ? NDoneLine : NNewLine, FontWeight = FontWeight.SemiBold,
                        BorderBrush = pk ? NPick : done ? NDoneLine : NNewLine, BorderThickness = new Thickness(pk ? 2.5 : 1),
                    };
                    ToolTip.SetTip(b, code + "\n" + string.Join("\n", rs.Select(d => $"{d.Ma} · {N(d.Sl)} {d.Dv} · {NhapSauKk.Dm(d.Ngay)} · {d.So}{(d.Added ? " · đã thêm" : "")}")));
                    b.Click += (_, _) => { if (!_picked.Remove(code)) _picked.Add(code); Render(); };
                    Put(b, nt - t + 1, k);
                }
        }
        private void Put(Control c, int r, int col) { Grid.SetRow(c, r); Grid.SetColumn(c, col); _map.Children.Add(c); }

        private void RenderList()
        {
            var rs = SelRows(); var tk = rs.Where(d => !d.Added && _tick.GetValueOrDefault(d.Key)).ToList();
            _selInfo.Text = _picked.Count == 0 ? "Bấm ô màu vàng trên sơ đồ, hoặc «Chọn cả dãy / cả khu»."
                : $"{_picked.Count} ô · {rs.Count} dòng nhập · tích {tk.Count} dòng ({N(tk.Sum(d => d.Sl))})";
            _list.Children.Clear();
            foreach (var d in rs)
            {
                var cb = new CheckBox { IsChecked = !d.Added && _tick.GetValueOrDefault(d.Key), IsEnabled = !d.Added, Margin = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Top };
                var key = d.Key; cb.IsCheckedChanged += (_, _) => { _tick[key] = cb.IsChecked == true; RenderList(); };
                var txt = new StackPanel();
                txt.Children.Add(new TextBlock { Text = $"{d.Code} · {d.Ma}", FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Foreground = NText });
                txt.Children.Add(new TextBlock { Text = $"{NhapSauKk.Dm(d.Ngay)} · {d.So} · {d.Loai} · {(d.Added ? "đã thêm" : d.Why)}", FontSize = 11.5, Foreground = NMuted, TextWrapping = TextWrapping.Wrap });
                var num = new TextBlock { Text = N(d.Sl), FontWeight = FontWeight.SemiBold, Margin = new Thickness(6, 2), VerticalAlignment = VerticalAlignment.Top };
                var row = new DockPanel(); DockPanel.SetDock(cb, Dock.Left); DockPanel.SetDock(num, Dock.Right); row.Children.Add(cb); row.Children.Add(num); row.Children.Add(txt);
                _list.Children.Add(new Border { BorderBrush = NLine, BorderThickness = new Thickness(0, 0, 0, 1), Padding = new Thickness(0, 4), Child = row });
            }
            if (rs.Count == 0) _list.Children.Add(new TextBlock { Text = "Chưa chọn ô nào.", Foreground = NMuted, Margin = new Thickness(10) });
            _add.Content = $"Thêm {tk.Count} dòng vào trang"; _add.IsEnabled = tk.Count > 0;
        }

        private void AddRows()
        {
            var v = _v; var rs = SelRows().Where(d => !d.Added && _tick.GetValueOrDefault(d.Key)).ToList(); if (rs.Count == 0) return;
            var cot = SoDoChon.Cot.Of(v.PageCols.Select(c => c.Header)); var ngCol = NhapSauKk.NgayNhapCol(v.PageCols.Select(c => c.Header));
            var start = v._model.UsedRows(); var cells = new List<(int, int, string)>();
            for (var i = 0; i < rs.Count; i++) foreach (var (c, val) in NhapSauKk.Cells(cot, ngCol, rs[i], _sd.SizeOf)) cells.Add((start + i, c, val));
            v._model.SetCells(cells);
            v._grid.Select(start, Math.Max(0, cot.Vt)); v._grid.Refresh();
            _picked.Clear(); Rebuild();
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
            _store = store; Rebuild();
            var ngays = doc.Phieus.Select(p => p.Ngay).Where(x => x.Length > 0).Distinct().OrderBy(x => x, StringComparer.Ordinal).ToList();
            Say($"Đã nạp {name}: {doc.Dong} dòng, {doc.Phieus.Count} số lệnh" + (ngays.Count > 0 ? $" ({NhapSauKk.Dm(ngays[0])} – {NhapSauKk.Dm(ngays[^1])})" : "")
                + $" · {moi} số lệnh mới" + (cn > 0 ? $", {cn} cập nhật" : "") + (doc.Notes.Count > 0 ? " · " + string.Join(" ", doc.Notes) : ""), doc.Notes.Count > 0 ? "warn" : "ok");
            _msgBox.Tag = "keep"; Render();
        }

        private async Task ClearFiles()
        {
            if (_w is null || _store.Phieus.Count == 0) return;
            if (!await Ui.Confirm(_w, $"Xóa {_store.Phieus.Count} số lệnh đã nạp từ file nhập? Dòng đã thêm vào trang kiểm kê vẫn giữ nguyên.", "Xóa file đã nạp", "Xóa")) return;
            var s = App.Services;
            if (!(await Ui.Busy(_w, "Đang xóa…", () => { NhapSauKk.Clear(s.Lan); s.Audit.Log(s.Session.Username, "Kiểm kê: xóa file nhập sau kiểm kê", ""); })).Done) return;
            _store = new NhapSauKk.Kho(); _picked.Clear(); Rebuild(); Render();
        }
    }
}
