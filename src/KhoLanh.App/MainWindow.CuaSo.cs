using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace KhoLanh.App;

/// <summary>
/// Tách tab thành cửa sổ riêng. Mỗi module chỉ ở MỘT nơi: thanh tab hoặc cửa sổ riêng (dữ liệu của module dùng chung 1 service, 2 màn hình cùng module dễ ghi chồng).
/// Mở module đang ở cửa sổ riêng (menu, lối tắt, Tìm nhanh) → đưa cửa sổ đó lên. Nút trong cửa sổ riêng mở module khác → hiện ở cửa sổ chính.
/// Lưu ở cửa sổ này thì cửa sổ kia tự đọc lại: ngay khi chuyển sang, hoặc khi ngừng gõ (đang xếp cạnh nhau).
/// </summary>
public partial class MainWindow
{
    private readonly Dictionary<string, CuaSoRieng> _roi = new(StringComparer.Ordinal);
    private bool _dongHet, _nenShow, _mainTruocLaMax;
    private Window? _dung; private DateTime _doiCuaSo = DateTime.MinValue;
    private long _seqThay = -1; private Dictionary<string, long>? _versThay;
    private DateTime _lastGo = DateTime.MinValue;   // lần gõ / bấm gần nhất ở mọi cửa sổ (không tính rê chuột)

    internal IReadOnlyDictionary<string, CuaSoRieng> CuaSo => _roi;

    private void InitCuaSo()
    {
        AddHandler(KeyDownEvent, (_, _) => _lastGo = DateTime.UtcNow, RoutingStrategies.Tunnel, true);
        AddHandler(PointerPressedEvent, (_, _) => _lastGo = DateTime.UtcNow, RoutingStrategies.Tunnel, true);
        Activated += (_, _) => VuaDung(this);
        // máy chủ bấm ✕ = ẩn xuống khay → các cửa sổ riêng ẩn / hiện theo
        PropertyChanged += (_, e) =>
        {
            if (e.Property != IsVisibleProperty || _dongHet) return;
            foreach (var w in _roi.Values.ToList()) { if (IsVisible) w.Show(); else w.Hide(); }
        };
        Closed += (_, _) => { _dongHet = true; Ui.KhoaKhiBan -= KhoaKhiBan; foreach (var w in _roi.Values.ToList()) w.Close(); _roi.Clear(); };
        Ui.KhoaKhiBan += KhoaKhiBan;
    }

    /// <summary>Đang chạy việc nặng có hộp chờ (nạp file, xuất Excel…): khóa cả các cửa sổ khác — như khi app chỉ có 1 cửa sổ.</summary>
    private void KhoaKhiBan(Window? chu, bool khoa)
    {
        if (_roi.Count == 0 && khoa) return;
        while (chu?.Owner is Window o) chu = o;
        foreach (var w in _roi.Values.Cast<Window>().Append(this))
            if (w.Content is Control c && (!khoa || w != chu)) c.IsEnabled = !khoa;
    }

    /// <summary>Cửa sổ khác đang mở hộp thoại / đang chạy việc → chưa được tắt app, đăng xuất, cập nhật.</summary>
    private CuaSoRieng? CuaSoBan() => _roi.Values.FirstOrDefault(w => w.OwnedWindows.Count > 0);

    // ------------------------------------------------------------------ tách / trả về

    internal enum Kieu { NhuCuaSoChinh, TaiCho, CanhNhau }

    private bool TachDuoc(string key) => DongDuoc(key) && !_roi.ContainsKey(key);

    /// <summary>Tách tab thành cửa sổ riêng, giữ nguyên trang đang làm.</summary>
    internal CuaSoRieng? TachTab(string key, Kieu kieu, PixelPoint? tai = null)
    {
        if (!_tabKeys.Contains(key) || !TachDuoc(key) || ItemOf(key) is not { } item) return null;
        DoDuLieu();
        Control? page = null; long seq = -2; Dictionary<string, long>? vers = null;
        if (key == _current)
        {
            RoiO(); RestoreLifted();   // trả phần đầu trang đã kéo lên hàng tên trang về đúng chỗ trong trang
            page = PageHost.Content as Control;
            if (_cache.TryGetValue(key, out var c) && ReferenceEquals(c.Page, page)) (seq, vers) = (c.Seq, c.Vers);
            var l = OpenTabs; var i = l.IndexOf(key);
            _goingBack = true;
            try { Show(i + 1 < l.Count ? l[i + 1] : l[i - 1], null); } finally { _goingBack = false; }
        }
        else if (_cache.TryGetValue(key, out var c)) (page, seq, vers) = (c.Page, c.Seq, c.Vers);
        if (page is not null) DropPre(page);
        _cache.Remove(key); _tabKeys.Remove(key); _back.Remove(key);

        var w = new CuaSoRieng(this, key, TabLabel(key), NavIcons.GetValueOrDefault(key, "doc"));
        _roi[key] = w;
        GanPhim(w);
        w.Activated += (_, _) => VuaDung(w);
        w.Closing += (_, e) => { if (!e.Cancel) { w.RoiO(); Trao(w); } };
        w.Closed += (_, _) => TraVeTab(w);
        // trang chưa dựng (tab nhớ từ lần trước) hoặc dữ liệu đã đổi mà trang không tự đọc lại được → dựng mới; còn lại dùng đúng trang cũ
        var now = DbVersions();
        var tuoi = page is not null && (seq == DataSeq() || (vers is not null && now is not null && KhoLanh.Core.Modules.ReadTrack.Fresh(DepsOf(key), vers, now)) || page is IUnsaved { HasUnsaved: true });
        if (page is null || (!tuoi && page is not IReloadOnShow)) { page = DungTrang(item, out seq, out vers); tuoi = false; }
        else if (!tuoi) (seq, vers) = (DataSeq(), now);
        lock (_deps) _shownAt[key] = DateTime.UtcNow;
        w.Seq = seq; w.Vers = vers;
        DatTrang(w, page, tuoi);

        var wa = VungLamViec(out var scale);
        if (kieu == Kieu.NhuCuaSoChinh && WindowState != WindowState.Normal) w.WindowState = WindowState.Maximized;
        else if (tai is { } p)
        {
            w.WindowStartupLocation = WindowStartupLocation.Manual;
            w.Width = Math.Min(1100, wa.Width / scale * 0.8); w.Height = Math.Min(700, wa.Height / scale * 0.8);
            w.Position = new PixelPoint(p.X - (int)(120 * scale), p.Y - (int)(14 * scale));
        }
        w.Show();
        if (kieu == Kieu.CanhNhau) XepCanhNhau(w); else w.Activate();
        LuuTab(); PaintTabs(); TenCuaSo();
        return w;
    }

    private Control DungTrang(NavItem item, out long seq, out Dictionary<string, long>? vers)
    {
        seq = DataSeq(); vers = DbVersions();
        lock (_deps) { _deps[item.Key] = new HashSet<string>(StringComparer.Ordinal); _building = item.Key; }
        try { using (KhoLanh.Core.TroLy.Perf.Measure("Mở module", item.Label)) return item.Create(); }
        finally { lock (_deps) _building = null; }
    }

    /// <summary>Gắn trang vào cửa sổ riêng. <paramref name="conMoi"/>: dữ liệu trang đã đọc còn đúng → không đọc lại.</summary>
    private static void DatTrang(CuaSoRieng w, Control page, bool conMoi)
    {
        if (!conMoi) { w.Host.Content = page; return; }
        Ui.Reusing = page;
        w.Host.Content = page;
        Dispatcher.UIThread.Post(() => { if (ReferenceEquals(Ui.Reusing, page)) Ui.Reusing = null; }, DispatcherPriority.Background);
    }

    private readonly Dictionary<CuaSoRieng, Control> _trao = new();
    /// <summary>Gỡ trang khỏi cửa sổ sắp đóng.</summary>
    private void Trao(CuaSoRieng w) { if (w.Trang is { } p) { _trao[w] = p; w.Host.Content = null; } }

    private void TraVeTab(CuaSoRieng w)
    {
        _roi.Remove(w.Key);
        if (_dung == w) _dung = null;
        if (!_trao.Remove(w, out var page) || _dongHet) return;
        if (ItemOf(w.Key) is not { } item || !Allowed(item)) { lock (_deps) _deps.Remove(w.Key); return; }   // vừa mất quyền xem module
        if (page is not IKeepFresh && CacheEnabled) _cache[w.Key] = (page, w.Late.Count > 0 ? -2 : w.Seq, w.Vers, DateTime.Now);
        GhiTab(w.Key); TenCuaSo();
        if (_mainTruocLaMax && _roi.Count == 0) { _mainTruocLaMax = false; if (WindowState == WindowState.Normal) WindowState = WindowState.Maximized; }
    }

    /// <summary>Nơi khác mở nội dung mới của module đang ở cửa sổ riêng (đúng phiếu, đúng trang).</summary>
    private async void MoTrongCuaSo(CuaSoRieng w, Control page)
    {
        if (w.Trang is IUnsaved { HasUnsaved: true } && !await HoiChuaLuuAsync(w.Key, "Mở nội dung khác")) return;
        if (!_roi.ContainsKey(w.Key)) return;   // cửa sổ vừa đóng trong lúc hỏi
        lock (_deps) { if (!_deps.TryGetValue(w.Key, out var ds)) _deps[w.Key] = ds = new HashSet<string>(StringComparer.Ordinal); ds.Add("?"); _shownAt[w.Key] = DateTime.UtcNow; }
        w.Seq = -2; w.Vers = null; w.Late.Clear(); _buocLui.Remove(w.Key);
        DatTrang(w, page, false);
    }

    internal async Task LamMoiCuaSoAsync(CuaSoRieng w)
    {
        try { App.Services.Lan.RetryNow(); } catch { }
        if (!await HoiChuaLuuAsync(w.Key, "Làm mới")) return;
        DungLai(w);
    }
    private void DungLai(CuaSoRieng w)
    {
        if (ItemOf(w.Key) is not { } item || !_roi.ContainsKey(w.Key)) return;
        w.Host.Content = null; _buocLui.Remove(w.Key);
        var page = DungTrang(item, out w.Seq, out w.Vers); w.Late.Clear();
        lock (_deps) _shownAt[w.Key] = DateTime.UtcNow;
        DatTrang(w, page, false);
    }

    /// <summary>Tên cửa sổ chính có tên module khi có cửa sổ riêng — phân biệt ở Alt + Tab.</summary>
    private void TenCuaSo() => Title = _roi.Count == 0 || _current.Length == 0 ? "Kho Lạnh" : TabLabel(_current) + " — Kho Lạnh";

    // ------------------------------------------------------------------ xếp cạnh nhau

    private PixelRect VungLamViec(out double scale)
    {
        var s = Screens.ScreenFromWindow(this) ?? Screens.Primary;
        scale = s?.Scaling is > 0 and var k ? k : 1;
        return s?.WorkingArea ?? new PixelRect(0, 0, 1366, 728);
    }

    /// <summary>Cửa sổ chính nửa trái, <paramref name="w"/> nửa phải của màn hình đang có cửa sổ chính.</summary>
    internal void XepCanhNhau(CuaSoRieng w)
    {
        if (WindowState != WindowState.Normal) { _mainTruocLaMax = WindowState != WindowState.Minimized; WindowState = WindowState.Normal; }
        w.WindowState = WindowState.Normal;
        void Dat() { if (!_roi.ContainsKey(w.Key)) return; var wa = VungLamViec(out var sc); CuaSoRieng.DatNua(this, wa, false, sc); CuaSoRieng.DatNua(w, wa, true, sc); }
        Dat();
        // cỡ khung (viền, thanh tiêu đề) chỉ đúng sau khi Windows đã bỏ phóng to → đặt lại 1 lần
        Dispatcher.UIThread.Post(() => { Dat(); Activate(); w.Activate(); }, DispatcherPriority.Background);
    }

    // ------------------------------------------------------------------ phím trong cửa sổ riêng

    private void GanPhim(CuaSoRieng w)
    {
        void Go(object? s, RoutedEventArgs e) => _lastInput = _lastGo = DateTime.UtcNow;
        w.AddHandler(KeyDownEvent, Go, RoutingStrategies.Tunnel, true);
        w.AddHandler(PointerPressedEvent, Go, RoutingStrategies.Tunnel, true);
        w.AddHandler(PointerWheelChangedEvent, Go, RoutingStrategies.Tunnel, true);
        w.AddHandler(PointerMovedEvent, (_, _) => _lastInput = DateTime.UtcNow, RoutingStrategies.Tunnel, true);
        w.AddHandler(KeyDownEvent, (_, e) =>
        {
            var m = e.KeyModifiers;
            if (e.Key == Avalonia.Input.Key.F10 && m == KeyModifiers.None) { e.Handled = true; SetKhoMode(!_khoMode); return; }
            if ((e.Key == Avalonia.Input.Key.H && m == KeyModifiers.Alt) || (e.Key == Avalonia.Input.Key.K && m == KeyModifiers.Control)) { e.Handled = true; HienMain(); OpenSearch(); return; }
            if (e.Key == Avalonia.Input.Key.Tab && (m & ~KeyModifiers.Shift) == KeyModifiers.Control)
            {
                e.Handled = true; w.RoiO();   // vòng qua các cửa sổ: riêng 1 → riêng 2 → … → cửa sổ chính
                var l = _roi.Values.Cast<Window>().Append(this).ToList(); var i = l.IndexOf(w) + (m.HasFlag(KeyModifiers.Shift) ? -1 : 1);
                if (l[(i + l.Count) % l.Count] is CuaSoRieng k) k.HienLen(); else HienMain();
                return;
            }
            if (e.Key == Avalonia.Input.Key.W && m == KeyModifiers.Control) { e.Handled = true; w.Close(); return; }
            if (e.Key is Avalonia.Input.Key.D0 or Avalonia.Input.Key.NumPad0 && m == KeyModifiers.Control) { e.Handled = true; Zoom(0); }
        }, RoutingStrategies.Tunnel);
        w.AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Alt || e.Delta.Y == 0) return;
            Zoom(e.Delta.Y > 0 ? 0.1 : -0.1); e.Handled = true;
        }, RoutingStrategies.Tunnel);
        // Esc: rời ô chữ → lùi từng bước trong màn hình; hết bước thì đứng yên (không đóng cửa sổ, không đổi module)
        w.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Handled || e.Key != Avalonia.Input.Key.Escape || e.KeyModifiers != KeyModifiers.None) return;
            if (w.FocusManager?.GetFocusedElement() is TextBox) { w.RoiO(); e.Handled = true; return; }
            e.Handled = LuiTrongTrang(w.Key, w.RoiO);
        }, RoutingStrategies.Bubble);
    }

    private void HienMain()
    {
        if (WindowState == WindowState.Minimized) WindowState = _mainTruocLaMax || _roi.Values.Any(w => w.WindowState == WindowState.Maximized) ? WindowState.Maximized : WindowState.Normal;
        Activate();
    }

    // ------------------------------------------------------------------ dữ liệu đổi ở cửa sổ khác

    private static long Moc(Dictionary<string, long>? d, string k) => d is not null && d.TryGetValue(k, out var v) ? v : 0;

    /// <summary>
    /// Có database vừa đổi → ghi «cần đọc lại» cho các cửa sổ có trang đã đọc nó. Cửa sổ đang dùng thì bỏ qua (chính nó vừa lưu),
    /// trừ khi mới chuyển sang ≤ 6 giây (phần tự lưu của cửa sổ kia có thể tới sau).
    /// </summary>
    private void DoDuLieu()
    {
        if (_roi.Count == 0) { _seqThay = -1; _versThay = null; return; }
        var seq = DataSeq(); if (seq == _seqThay) return;
        var v = DbVersions(); if (v is null) return;
        var cu = _versThay; _seqThay = seq; _versThay = v;
        if (cu is null) return;
        var moiDoi = DateTime.UtcNow - _doiCuaSo < TimeSpan.FromSeconds(6);
        List<string> Doi(string key) => DepsOf(key).Where(k => Moc(cu, k) != Moc(v, k)).ToList();
        if (_dung != this || moiDoi) _late.UnionWith(Doi(_current));
        foreach (var w in _roi.Values) if (_dung != w || moiDoi) w.Late.UnionWith(Doi(w.Key));
    }

    private void VuaDung(Window w)
    {
        if (_dongHet) return;
        if (_dung != w) { DoDuLieu(); _dung = w; _doiCuaSo = DateTime.UtcNow; }
        // tiêu điểm bàn phím dùng chung cả app: cửa sổ vừa lên mà ô đang đứng còn ở cửa sổ khác → phím tắt / chữ gõ đi nhầm cửa sổ
        if (TieuDiem(w) is null) { if (w is CuaSoRieng r) r.RoiO(); else if (_roi.Count > 0) { PageHost.Focusable = true; PageHost.Focus(); } }
        if (_roi.Count == 0) return;
        // chờ cú bấm chuột vừa đưa cửa sổ lên chạy xong rồi mới gắn lại trang (gắn ngay thì mất cú bấm)
        DispatcherTimer.RunOnce(() => { if (_dongHet) return; if (w is CuaSoRieng c) TuoiCuaSo(c, true); else TryReloadLate(true); }, TimeSpan.FromMilliseconds(350));
    }

    /// <summary>Nhịp 2 giây (cùng bộ đếm thanh tab).</summary>
    internal void NhipCuaSo()
    {
        if (_roi.Count == 0) return;
        DoDuLieu();
        foreach (var w in _roi.Values.ToList())
        {
            if (ItemOf(w.Key) is not { } i || !Allowed(i)) { if (w.OwnedWindows.Count == 0) w.Close(); continue; }
            w.PaintTitle(w.Trang is IUnsaved { HasUnsaved: true });
            TuoiCuaSo(w, false);
        }
        if (_dung != this) TryReloadLate(false);
    }

    /// <summary>Trang ở cửa sổ riêng đọc lại dữ liệu tại chỗ (giữ tab con, bộ lọc, vị trí cuộn) khi có thay đổi từ nơi khác.</summary>
    private void TuoiCuaSo(CuaSoRieng w, bool ngay)
    {
        if (w.Late.Count == 0 || !_roi.ContainsKey(w.Key) || !w.IsVisible || w.WindowState == WindowState.Minimized || w.Trang is not { } page) return;
        if (page is not IReloadOnShow) return;   // trang không tự đọc lại: giữ nguyên, có nút «Làm mới»
        if (page is IUnsaved { HasUnsaved: true } || w.OwnedWindows.Count > 0 || DangGo(w)) return;
        if (!ngay && (DateTime.UtcNow - _lastGo < TimeSpan.FromSeconds(1.5) || DateTime.UtcNow - w.ReloadAt < TimeSpan.FromSeconds(10))) return;
        w.Late.Clear(); w.ReloadAt = DateTime.UtcNow; w.Seq = DataSeq(); w.Vers = DbVersions();
        lock (_deps) _shownAt[w.Key] = DateTime.UtcNow;
        var f = TieuDiem(w);
        w.Host.Content = null; w.Host.Content = page;
        GiuTieuDiem(f, w);
    }

    /// <summary>Ô đang đứng, chỉ khi nằm trong chính cửa sổ <paramref name="w"/>.</summary>
    private static Control? TieuDiem(Window w) => w.FocusManager?.GetFocusedElement() is Control c && ReferenceEquals(TopLevel.GetTopLevel(c), w) ? c : null;

    /// <summary>Đang gõ dở trong một ô của cửa sổ.</summary>
    private static bool DangGo(Window w) => TieuDiem(w) is TextBox { IsReadOnly: false, Text.Length: > 0 };

    private static void GiuTieuDiem(Control? f, Window w) => Dispatcher.UIThread.Post(() =>
    {
        if (f is not null && ReferenceEquals(TopLevel.GetTopLevel(f), w) && f.IsEffectivelyVisible && w.IsActive) f.Focus();
    }, DispatcherPriority.Background);

    // ------------------------------------------------------------------ kéo tab: ngang = đổi chỗ (MainWindow.TabKeo.cs), ra ngoài = cửa sổ riêng

    private Border? _keo; private Point _keoTu; private bool _keoRa;
    internal bool DangKeo => _keo is not null;

    private void GanKeo(Border box, string key)
    {
        if (key == TabHome) return;
        box.AddHandler(PointerPressedEvent, (_, e) =>
        {
            if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed || !TachDuoc(key) || (e.Source as Visual)?.FindAncestorOfType<Button>(true)?.Classes.Contains("wtabx") == true) return;
            _keo = box; _keoTu = e.GetPosition(this); _keoRa = false; _keoX = e.GetPosition(TabPanel).X;
        }, RoutingStrategies.Tunnel);
        box.AddHandler(PointerMovedEvent, (_, e) =>
        {
            if (_keo != box) return;
            if (!e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) { ThoiKeo(); return; }
            var y = e.GetPosition(TabBand).Y;
            var ra = (y < -12 || y > TabBand.Bounds.Height + 24) && Math.Abs(e.GetPosition(this).Y - _keoTu.Y) > 24;
            if (!ra) KeoNgang(box, e.GetPosition(TabPanel).X, e.GetPosition(TabScroll).X);
            if (ra == _keoRa) return;
            if (ra) ThoiDoiCho();
            _keoRa = ra; box.Opacity = ra ? 0.45 : 1; TabHint.IsVisible = ra;
            Cursor = ra ? new Cursor(StandardCursorType.DragMove) : null;
        }, RoutingStrategies.Tunnel);
        box.AddHandler(PointerReleasedEvent, (_, e) =>
        {
            if (_keo != box) return;
            var ra = _keoRa; var tai = this.PointToScreen(e.GetPosition(this));
            var cho = _doiCho;
            ThoiKeo();
            if (!ra && cho < 0) return;   // chỉ bấm → mở tab như thường
            e.Handled = true;
            if (!ra) { Dispatcher.UIThread.Post(() => DoiChoTab(key, cho)); return; }
            Dispatcher.UIThread.Post(() => ThaTab(key, tai));   // sau khi tab nhả chuột xong
        }, RoutingStrategies.Tunnel);
        box.AddHandler(PointerCaptureLostEvent, (_, _) => { if (_keo == box) ThoiKeo(); }, RoutingStrategies.Bubble | RoutingStrategies.Direct, true);
    }

    private void ThoiKeo() { ThoiDoiCho(); if (_keo is { } b) b.Opacity = 1; _keo = null; _keoRa = false; TabHint.IsVisible = false; Cursor = null; }

    /// <summary>Thả sát mép trái / phải màn hình → xếp cạnh nhau; chỗ khác → cửa sổ tại chỗ thả.</summary>
    internal void ThaTab(string key, PixelPoint tai)
    {
        var wa = VungLamViec(out var sc); var mep = (int)(24 * sc);
        var canh = wa.Contains(tai) && (tai.X <= wa.X + mep || tai.X >= wa.Right - mep);
        TachTab(key, canh ? Kieu.CanhNhau : Kieu.TaiCho, tai);
    }
}
