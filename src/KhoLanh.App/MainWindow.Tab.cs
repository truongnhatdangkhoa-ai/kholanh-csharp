using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;

namespace KhoLanh.App;

/// <summary>
/// 1.476: thanh tab module (người dùng chốt 23/12/2026: «Thanh tab trong app»). Mỗi module 1 tab, tối đa <see cref="TabMax"/>; Tổng quan luôn có, không đóng.
/// Tab chỉ là danh sách khóa module — màn hình vẫn nằm ở bộ giữ <c>_cache</c> (không bỏ trang của tab đang mở). Chỉ có 1 tab thì ẩn thanh.
/// Danh sách tab nhớ theo tài khoản trên máy này; mở lại app chỉ dựng màn hình khi bấm vào tab.
/// </summary>
public partial class MainWindow
{
    internal const int TabMax = 8;
    private const string TabHome = "lx";
    private readonly List<string> _tabKeys = new();
    private readonly Dictionary<string, DateTime> _tabAt = new(StringComparer.Ordinal);
    private bool _tuTab, _dangHoi, _daHoiDong;
    private string _dauCham = "";
    private readonly DispatcherTimer _tabTimer = new() { Interval = TimeSpan.FromSeconds(2) };

    private static string TabSetting => "ui_tab:" + (App.Services.Session.Username ?? "").ToLowerInvariant();

    /// <summary>Các tab đang mở, đúng thứ tự trên thanh (bỏ module vừa mất quyền).</summary>
    internal List<string> OpenTabs => _tabKeys.Where(k => ItemOf(k) is { } i && Allowed(i)).ToList();

    private NavItem? ItemOf(string key) => _menu.SelectMany(m => m.items).FirstOrDefault(i => i.Key == key);
    private string TabLabel(string key) => ItemOf(key) is { } i ? LabelOf(i) : key;

    /// <summary>Gọi trong hàm dựng, trước khi mở màn hình đầu tiên.</summary>
    private void InitTabs()
    {
        if (ItemOf(TabHome) is { } home && Allowed(home)) _tabKeys.Add(TabHome);
        try
        {
            foreach (var k in App.Services.Settings.Get(TabSetting, "").Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (_tabKeys.Count < TabMax && !_tabKeys.Contains(k) && ItemOf(k) is { } i && Shown(i)) _tabKeys.Add(k);
        }
        catch { /* không đọc được thì mở như lần đầu */ }
        _tabTimer.Tick += (_, _) => { if (TabBand.IsVisible && !DangKeo && DauCham() != _dauCham) PaintTabs(); NhipCuaSo(); };
        _tabTimer.Start();
        Closed += (_, _) => _tabTimer.Stop();
        // chuột lăn trên thanh tab = cuộn ngang khi nhiều tab hơn bề rộng cửa sổ
        TabScroll.PointerWheelChanged += (_, e) => { TabScroll.Offset = new Vector(Math.Max(0, TabScroll.Offset.X - e.Delta.Y * 60), 0); e.Handled = true; };
        Closing += (_, e) =>
        {
            // chỉ hỏi khi người dùng tự đóng cửa sổ; đăng xuất / cập nhật đã hỏi ở nút, tắt Windows thì không giữ lại
            if (e.Cancel || _daHoiDong || IsLoggingOut || ChayAn.ExitRequested || e.IsProgrammatic
                || e.CloseReason is WindowCloseReason.ApplicationShutdown or WindowCloseReason.OSShutdown) return;
            if (ChuaLuu(null).Count == 0 && CuaSoBan() is null) return;
            e.Cancel = true;
            _ = HoiRoiDongAsync();
        };
    }

    // ------------------------------------------------------------------ phần chưa lưu

    /// <summary>Trang đang còn phần chưa lưu (<paramref name="only"/> = chỉ xét 1 module).</summary>
    private List<(string Key, IUnsaved Page)> ChuaLuu(string? only)
    {
        var res = new List<(string, IUnsaved)>();
        if (_current.Length > 0 && (only is null || only == _current) && PageHost.Content is IUnsaved { HasUnsaved: true } cur) res.Add((_current, cur));
        foreach (var (k, v) in _cache)
            if ((only is null || only == k) && v.Page is IUnsaved { HasUnsaved: true } u && !res.Any(x => ReferenceEquals(x.Item2, u))) res.Add((k, u));
        foreach (var (k, w) in _roi)
            if ((only is null || only == k) && w.Trang is IUnsaved { HasUnsaved: true } u) res.Add((k, u));   // 1.483
        return res;
    }

    /// <summary>Còn phần chưa lưu: trang tự lưu được thì lưu ngay, trang còn lại thì hỏi. True = được làm tiếp.</summary>
    internal async Task<bool> HoiChuaLuuAsync(string? only, string viec)
    {
        if (_dangHoi) return false;
        _dangHoi = true;
        try
        {
            var chu = only is not null && _roi.TryGetValue(only, out var r) ? r : (Window)this;   // 1.483: hỏi ở đúng cửa sổ đang chứa module
            if (only is null && CuaSoBan() is { } ban)
            {
                ban.HienLen();
                Ui.Notify(ban, $"Chưa {viec.ToLower(Ui.Vi)} được", $"Cửa sổ «{TabLabel(ban.Key)}» đang mở hộp thoại hoặc đang chạy. Xong hoặc đóng hộp thoại đó rồi làm lại.", Avalonia.Controls.Notifications.NotificationType.Warning);
                return false;
            }
            foreach (var (_, p) in ChuaLuu(only))
                try { await p.TuLuuAsync(); } catch (Exception ex) { Ui.Describe(ex); }   // lưu lỗi → trang vẫn «chưa lưu» → hỏi ở dưới
            var left = ChuaLuu(only).Select(x => TabLabel(x.Key)).Distinct().ToList();
            if (left.Count > 0 && chu == this && _roi.Count > 0) HienMain();
            return left.Count == 0 || await Ui.Confirm(chu, $"Còn phần CHƯA LƯU ở: {string.Join(", ", left)}.\n\n{viec} bây giờ thì phần đó sẽ mất. Muốn lưu trước thì bấm «Đóng» để quay lại.",
                "Còn phần chưa lưu", "Bỏ phần chưa lưu");
        }
        finally { _dangHoi = false; }
    }

    /// <summary>Trang con sắp đóng app (cập nhật, quay lại bản trước, đổi nơi lưu) → hỏi phần chưa lưu của mọi tab.</summary>
    internal static async Task<bool> ChoThoat(Control c, string viec) => Of(c) is not { } w || await w.HoiChuaLuuAsync(null, viec);

    internal async Task HoiRoiDongAsync()
    {
        if (!await HoiChuaLuuAsync(null, "Tắt phần mềm")) return;
        _daHoiDong = true;
        Close();
    }

    /// <summary>Bỏ hẳn màn hình đang giữ của module.</summary>
    private void BoTrang(string key)
    {
        if (_cache.Remove(key, out var c)) DropPre(c.Page);
        lock (_deps) _deps.Remove(key);
    }

    // ------------------------------------------------------------------ mở / đổi / đóng

    /// <summary>Màn hình <paramref name="key"/> vừa hiện → có tab của nó (quá <see cref="TabMax"/> thì gỡ tab lâu không xem nhất, không gỡ tab chưa lưu).</summary>
    private void GhiTab(string key)
    {
        _tabAt[key] = DateTime.UtcNow;
        if (!_tabKeys.Contains(key))
        {
            _tabKeys.Add(key);
            while (_tabKeys.Count > TabMax)
            {
                var old = _tabKeys.Where(k => k != TabHome && k != key && k != _current && ChuaLuu(k).Count == 0)
                    .OrderBy(k => _tabAt.TryGetValue(k, out var at) ? at : DateTime.MinValue).FirstOrDefault();
                if (old is null) break;
                _tabKeys.Remove(old);   // màn hình vẫn ở bộ giữ: mở lại từ menu còn nguyên việc đang làm
                Ui.Notify(this, "Đã gỡ bớt 1 tab", $"Tối đa {TabMax} tab. Tab «{TabLabel(old)}» lâu không xem đã được gỡ, mở lại từ menu.", Avalonia.Controls.Notifications.NotificationType.Information, seconds: 5);
            }
            LuuTab();
        }
        PaintTabs();
    }

    private void LuuTab() { try { App.Services.Settings.Set(TabSetting, string.Join(",", _tabKeys.Concat(_roi.Keys).Where(k => k != TabHome).Distinct())); } catch { /* không nhớ được thì thôi */ } }

    /// <summary>Bấm vào tab: như mở từ menu nhưng giữ các bước lùi (Esc) của màn hình đó.</summary>
    internal void ChonTab(string key)
    {
        if (key == _current) return;
        _tuTab = true;
        try { Show(key, null); } finally { _tuTab = false; }
    }

    /// <summary>Ctrl + Tab / Ctrl + Shift + Tab.</summary>
    internal void TabKe(int step)
    {
        var l = OpenTabs; if (l.Count < 2) return;
        RoiO();
        ChonTab(l[((l.IndexOf(_current) + step) % l.Count + l.Count) % l.Count]);
    }

    /// <summary>Rời ô đang gõ trước khi đổi / đóng tab bằng phím (bấm chuột thì ô tự mất tiêu điểm).</summary>
    private void RoiO() { PageHost.Focusable = true; PageHost.Focus(); }

    private bool DongDuoc(string key) => key != TabHome && OpenTabs.Count > 1;

    internal async Task DongTabAsync(string key)
    {
        if (!_tabKeys.Contains(key) || !DongDuoc(key)) return;
        if (key == _current) RoiO();
        if (!await HoiChuaLuuAsync(key, "Đóng tab")) return;
        var l = OpenTabs; var i = l.IndexOf(key);
        if (i < 0) return;   // đã đóng trong lúc hỏi
        if (key == _current)
        {
            _goingBack = true;   // không ghi tab vừa đóng vào lịch sử Esc
            try { Show(i + 1 < l.Count ? l[i + 1] : l[i - 1], null); } finally { _goingBack = false; }
        }
        _tabKeys.Remove(key); _tabAt.Remove(key); _back.Remove(key); _buocLui.Remove(key);
        BoTrang(key);
        LuuTab(); PaintTabs();
    }

    // ------------------------------------------------------------------ vẽ thanh

    private string DauCham() => string.Join(",", ChuaLuu(null).Select(x => x.Key).Distinct().OrderBy(x => x, StringComparer.Ordinal));

    private void PaintTabs()
    {
        var l = OpenTabs;
        _dauCham = DauCham();
        var dirty = _dauCham.Split(',').ToHashSet(StringComparer.Ordinal);
        TabPanel.Children.Clear();
        TabBand.IsVisible = l.Count > 1;
        if (l.Count <= 1) return;
        foreach (var key in l)
        {
            var on = key == _current;
            var head = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            head.Children.Add(Controls.Icon.Make(NavIcons.GetValueOrDefault(key, "doc"), 14));
            head.Children.Add(new TextBlock { Text = TabLabel(key), VerticalAlignment = VerticalAlignment.Center, MaxWidth = 180, TextTrimming = TextTrimming.CharacterEllipsis });
            if (dirty.Contains(key))
                head.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = 7, Height = 7, Fill = AppTheme.Brush("#9A5B00"), VerticalAlignment = VerticalAlignment.Center });
            var open = new Button { Classes = { "wtab" }, Content = head, Focusable = false };
            open.Click += (_, _) => ChonTab(key);
            ToolTip.SetTip(open, TabLabel(key) + (dirty.Contains(key) ? " · còn phần chưa lưu" : "") + "\nCtrl + Tab: đổi tab" + (key == TabHome ? "" : " · Ctrl + W: đóng tab\nKéo sang trái / phải: đổi chỗ tab\nKéo ra ngoài (hoặc bấm chuột phải): mở cửa sổ riêng"));
            var row = new StackPanel { Orientation = Orientation.Horizontal };
            row.Children.Add(open);
            if (key != TabHome)
            {
                var x = new Button { Classes = { "wtabx" }, Content = Controls.Icon.Make("x", 11), Focusable = false };
                x.Click += async (_, _) => await DongTabAsync(key);
                ToolTip.SetTip(x, "Đóng tab");
                row.Children.Add(x);
            }
            var box = new Border { Classes = { "wtab" }, Child = row, Tag = key };
            box.Classes.Set("on", on);
            box.AddHandler(PointerPressedEvent, (_, e) =>
            {
                if (!e.GetCurrentPoint(box).Properties.IsMiddleButtonPressed) return;
                e.Handled = true; _ = DongTabAsync(key);   // nút giữa chuột = đóng tab, như trình duyệt
            }, RoutingStrategies.Tunnel);
            GanKeo(box, key);
            if (TachDuoc(key))
            {
                var tach = new MenuItem { Header = "Mở cửa sổ riêng" }; tach.Click += (_, _) => TachTab(key, Kieu.NhuCuaSoChinh);
                var canh = new MenuItem { Header = "Mở cạnh nhau để so sánh" }; canh.Click += (_, _) => TachTab(key, Kieu.CanhNhau);
                var dong = new MenuItem { Header = "Đóng tab" }; dong.Click += async (_, _) => await DongTabAsync(key);
                box.ContextMenu = new ContextMenu { ItemsSource = new Control[] { tach, canh, new Separator(), dong } };
            }
            TabPanel.Children.Add(box);
            if (on) Dispatcher.UIThread.Post(() => box.BringIntoView(), DispatcherPriority.Background);
        }
    }
}
