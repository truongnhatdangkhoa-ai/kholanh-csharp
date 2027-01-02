using KhoLanh.Core.Modules;
using Avalonia;
using Avalonia.LogicalTree;
using Avalonia.Controls.Presenters;
using Avalonia.Controls;
using Avalonia.VisualTree;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using KhoLanh.App.Controls;
using KhoLanh.App.Views;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.App;

/// <summary>Màn hình có thể hiển thị trong khung chính.</summary>
public interface IPage
{
    string Title { get; }
    string Subtitle => "";
}

/// <summary>1.72: màn hình KHÔNG giữ lại khi chuyển menu (luôn dựng mới khi mở).</summary>
public interface IKeepFresh { }

/// <summary>
/// Màn hình có phần sửa CHƯA LƯU (bảng dán số kế toán, bảng quy định, phiếu in sửa dở…). Khi còn thay đổi chưa lưu, cửa sổ chính
/// KHÔNG dựng lại trang lúc quay lại (dù dữ liệu đã đổi) và không bỏ trang khỏi bộ giữ — trước đây dựng lại là mất phần đang sửa, không báo.
/// </summary>
public interface IUnsaved
{
    bool HasUnsaved { get; }
    /// <summary>1.476: trang có tự lưu → lưu ngay phần đang chờ (trước khi đóng tab / tắt app). Trang phải bấm Lưu thì để mặc định (cửa sổ chính sẽ hỏi).</summary>
    Task TuLuuAsync() => Task.CompletedTask;
}

/// <summary>
/// 1.388: màn hình TỰ đọc lại dữ liệu mỗi lần gắn vào cửa sổ (<c>AttachedToVisualTree</c> + <see cref="Ui.SkipReload"/>). Quay lại khi dữ liệu
/// đã đổi (kể cả do chính trang vừa lưu / máy khác gửi qua LAN) → DÙNG LẠI trang cũ và đọc lại tại chỗ thay vì dựng trang mới — giữ nguyên
/// tab con, phiếu đang mở, bộ lọc, ô tìm, vị trí cuộn (trước: dựng lại là mất hết thao tác đang làm khi chuyển module).
/// </summary>
public interface IReloadOnShow { }

public partial class MainWindow : Window
{
    public event Action? LoggedOut;
    public bool IsLoggingOut { get; private set; }

    private record NavItem(string Key, string Label, Func<Control> Create);

    /// <summary>Mục "users" chỉ Quản trị; các mục khác theo phân quyền tài khoản (mức Xem trở lên).</summary>
    private static bool Allowed(NavItem i) => i.Key is "users" ? App.Services.Session.CanManageAccounts   // 1.110: Quản trị hoặc quyền "Tạo / sửa tài khoản"
        : i.Key is TrangMauView.Key ? TrangMauView.DuocXem   // 1.504: theo quyền từng module có mẫu, không có mục quyền riêng
        : i.Key is "troly" ? App.Services.TroLy.CanUse
        : i.Key is "dongbo" or "capnhat" ? App.Services.Session.CurrentUser is not null   // 1.121 / 1.387: mọi tài khoản (nội dung theo quyền)
        : i.Key is "ketnoi" ? Roles.IsAdmin(App.Services.Session.Role) || App.Services.Session.Can("backup") || App.Services.Session.Can("phone") || App.Services.Session.Can(Perm.NoiLuu)
        : App.Services.Session.Can(i.Key);

    // 1.274: tài khoản (trừ Quản trị) tự ẩn / mở module đã được phân quyền khỏi MENU của mình (chỉ ẩn hiển thị, không đổi quyền; mở lại bất cứ lúc nào)
    private HashSet<string> _hid = new();
    private const string HideKey = "ui_an_menu";   // 1.325: lưu theo tài khoản trên bảng dùng chung (UserPrefs), đi theo tài khoản sang mọi máy
    /// <summary>1.276: mọi tài khoản tự ẩn / hiện module được, TRỪ tài khoản tên «admin» (kể cả tài khoản vai Quản trị khác như KHOA).</summary>
    private static bool CanHideModules => !string.Equals(App.Services.Session.Username, "admin", StringComparison.OrdinalIgnoreCase);
    private void LoadHidden()
    {
        _hid = new();
        if (!CanHideModules) return;
        try { foreach (var k in App.Services.UserPrefs.Get(App.Services.Session.Username, HideKey).Split(',', StringSplitOptions.RemoveEmptyEntries)) if (k != "lx") _hid.Add(k.Trim()); } catch { }
    }
    /// <summary>Có quyền và không bị chính tài khoản này ẩn khỏi menu.</summary>
    private bool Shown(NavItem i) => Allowed(i) && !_hid.Contains(i.Key);

    private async void OnHideModules(object? sender, RoutedEventArgs e)
    {
        if (!CanHideModules) return;
        var boxes = new List<(NavItem it, CheckBox cb)>();
        var body = new StackPanel { Spacing = 4 };
        body.Children.Add(new TextBlock { Text = "Bỏ tích module bạn không dùng để ẩn khỏi menu. Chỉ ẩn trên menu của tài khoản này (mọi máy), không đổi quyền — tích lại là hiện lại.", Classes = { "muted" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        foreach (var (group, items) in _menu)
        {
            var list = items.Where(i => Allowed(i) && i.Key != "lx").ToList();
            if (list.Count == 0) continue;
            body.Children.Add(new TextBlock { Text = GroupLabel(group), FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 8, 0, 0) });
            foreach (var it in list)
            {
                var cb = new CheckBox { Content = LabelOf(it), IsChecked = !_hid.Contains(it.Key) };
                boxes.Add((it, cb)); body.Children.Add(cb);
            }
        }
        if (boxes.Count == 0) { await Ui.Message(this, "Tài khoản này chưa có module nào để ẩn / hiện.", "Ẩn / hiện module"); return; }
        var all = new Button { Content = "Hiện tất cả" }; all.Click += (_, _) => { foreach (var (_, cb) in boxes) cb.IsChecked = true; };
        var ok = new Button { Content = "Lưu", Classes = { "primary" }, IsDefault = true }; var cancel = new Button { Content = "Đóng", IsCancel = true };
        var root = new DockPanel { LastChildFill = true };
        var bar = Ui.Buttons(cancel, ok); DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        var top = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Margin = new Avalonia.Thickness(0, 0, 0, 6) }; top.Children.Add(all); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(new ScrollViewer { MaxHeight = 460, Content = body });
        var w = Ui.Dialog("Ẩn / hiện module", root, 420); var saved = false;
        ok.Click += (_, _) => { saved = true; w.Close(); }; cancel.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!saved) return;
        _hid = new(boxes.Where(x => x.cb.IsChecked != true).Select(x => x.it.Key));
        try { App.Services.UserPrefs.Set(App.Services.Session.Username, HideKey, string.Join(",", _hid.OrderBy(x => x))); } catch { }
        BuildNav();
        if (_hid.Contains(_current)) Navigate("lx");   // đang ở module vừa ẩn → về Tổng quan
    }

    // 1.302: mỗi tài khoản tự GHIM module ra thanh menu chính (nút riêng, không phải mở nhóm) — như Tổng quan › Thao tác nhanh
    private readonly List<(string group, NavItem[] items)> _menu;
    private readonly Dictionary<string, Button> _buttons = new();
    private string _current = "";


    public MainWindow()
    {
        InitializeComponent();
        var s = App.Services;
        var u = s.Session.CurrentUser!;
        AppTheme.LoadFor(u.Username);
        Views.PhoneAutoSync.Start();
        // 1.85: trang lấp đầy cửa sổ, nội dung cần cao hơn (mỗi bảng ≥ 8 dòng) thì cuộn dọc
        // (tab của trang nằm trên hàng tên trang; cuộn xuống thì dải tên trang che phần đã cuộn qua)
        var pi = PageArea.Children.IndexOf(PageHost);
        PageArea.Children.Remove(PageHost);
        var fs = new Controls.FillScroll(PageHost);
        PageArea.Children.Insert(pi, fs);
        fs.ScrollChanged += (_, _) => { var up = fs.Offset.Y > 0.5; PageBand.ZIndex = up ? 1 : 0; PageHead.ZIndex = up ? 2 : 0; };
        var root = (Control)Content!; Content = null;
        Content = _zoom = new LayoutTransformControl { Child = root };
        ApplyZoom();
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Key == Avalonia.Input.Key.F10 && e.KeyModifiers == Avalonia.Input.KeyModifiers.None) { e.Handled = true; SetKhoMode(!_khoMode); return; }   // 1.326: F10 = Màn hình kho
            if (e.Key == Avalonia.Input.Key.H && e.KeyModifiers == Avalonia.Input.KeyModifiers.Alt) { e.Handled = true; OpenSearch(); return; }   // 1.161: Alt + H = Tìm nhanh
            // 1.476: Ctrl + Tab / Ctrl + Shift + Tab đổi tab module, Ctrl + W đóng tab
            if (e.Key == Avalonia.Input.Key.Tab && (e.KeyModifiers & ~Avalonia.Input.KeyModifiers.Shift) == Avalonia.Input.KeyModifiers.Control)
            { e.Handled = true; TabKe(e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift) ? -1 : 1); return; }
            if (e.Key == Avalonia.Input.Key.W && e.KeyModifiers == Avalonia.Input.KeyModifiers.Control) { e.Handled = true; _ = DongTabAsync(_current); return; }
            if (!e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Control) || e.KeyModifiers.HasFlag(Avalonia.Input.KeyModifiers.Shift)) return;
            if (e.Key == Avalonia.Input.Key.K) { e.Handled = true; OpenSearch(); return; }
            // 1.247: Ctrl + "+" / Ctrl + "-" nhường cho bảng (chèn dòng); phóng to / thu nhỏ app = Alt + con lăn chuột, Ctrl + 0 = về 100 %
            if (e.Key is Avalonia.Input.Key.D0 or Avalonia.Input.Key.NumPad0) { Zoom(0); e.Handled = true; }
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        AddHandler(PointerWheelChangedEvent, (_, e) =>
        {
            if (e.KeyModifiers != Avalonia.Input.KeyModifiers.Alt || e.Delta.Y == 0) return;
            Zoom(e.Delta.Y > 0 ? 0.1 : -0.1); e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        // 1.473: ESC lùi từng tab đã mở chi tiết trong màn hình (Ui.MoTab) trước, hết mới sang màn hình trước.
        // 1.81: ESC = quay lại màn hình trước (tối đa 3 lần), hết thì về Tổng quan. Đăng ký dạng Bubble: ô bảng đang sửa,
        // danh sách lọc, hộp thoại… xử lý ESC trước (e.Handled) thì không chuyển trang. Đang gõ trong ô chữ: ESC đầu chỉ rời ô.
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.Handled || e.Key != Avalonia.Input.Key.Escape || e.KeyModifiers != Avalonia.Input.KeyModifiers.None) return;
            if (FocusManager?.GetFocusedElement() is TextBox) { PageHost.Focusable = true; PageHost.Focus(); e.Handled = true; return; }   // rời ô chữ (vùng trang nhận tiêu điểm)
            e.Handled = LuiTrongTrang() || GoBack();
        }, Avalonia.Interactivity.RoutingStrategies.Bubble);
        VersionItem.Header = $"Phiên bản {typeof(MainWindow).Assembly.GetName().Version?.ToString(3)}";
        ToolTip.SetTip(LogoImage, "KHO LẠNH · " + s.Settings.Get(SettingsService.WarehouseName, "Quản lý kho"));
        PageHost.LayoutUpdated += (_, _) =>
        {
            if (_alignQueued) return;
            if (_pageTabs is { } t)
            {
                if (!t.IsAttachedToVisualTree()) QueueAlign();
                // 1.88: dải tab đã kéo lên bị ẩn (vd mở khung soạn phiếu chiếm cả trang) → trang lại nằm sát đầu, đè lên tên trang → xếp lại
                else if (!t.IsEffectivelyVisible) { _hiddenTabs = t; QueueAlign(); }
            }
            else if (_hiddenTabs is { } h && h.IsAttachedToVisualTree() && h.IsEffectivelyVisible) { _hiddenTabs = null; QueueAlign(); }   // hiện lại → kéo tab lên như cũ
        };

        _menu = new()
        {
            ("TỔNG QUAN", new[]
            {
                new NavItem("lx", "Tổng quan", () => new TongQuanView()),
            }),
            ("PHIẾU XUẤT KHO", new[]
            {
                new NavItem("m13", "Phiếu xuất kho", () => new PhieuKhoView()),
            }),
            ("TỒN KHO", new[]
            {
                new NavItem("m1", "Tồn kho An An", () => new AnAnView()),
                new NavItem("m2", "Tồn kho gửi", () => new GuiView()),
                new NavItem("m7", "Tồn vị trí", () => new ViTriView()),
                new NavItem("m3sk", "NXT Bột/Sốt", () => new SoKhoView()),
                new NavItem("m1vtb", "Vị Trí Bột", () => new VtbView()),
                new NavItem("m8", "Sơ đồ kho", () => new SoDoView()),
                new NavItem("m9vt", "Kiểm tra vị trí", () => new KiemTraViTriView()),   // 1.438: vị trí kiểm kê thực tế ↔ phần mềm kho
                new NavItem("m25gc", "Gia công", () => new GiaCongView()),   // 1.395 · 1.400: chuyển vào cụm Tồn kho (bố cục cũ có nút riêng → MenuPlan.Moved)
            }),
            ("CHỨC NĂNG", new[]
            {
                new NavItem("m4", "Báo cáo rã đông", () => new RaDongView()),
                new NavItem("m5", "Đối chiếu hàng ngày", () => new DoiChieuView()),
                new NavItem("m9", "Kiểm kê", () => new KiemKeView()),
                new NavItem("m7ck", "Số liệu cuối kỳ", () => new CuoiKyView()),
                new NavItem("m12", "In chứng từ kho", () => new ChungTuView()),   // 1.179: chuyển từ nhóm Chứng từ (đã bỏ) · 1.180: thứ tự nhóm theo người dùng
                new NavItem("m10", "Kết quả kháng sinh", () => new KhangSinhView()),
                new NavItem("m24cc", "Chấm công", () => new ChamCongView()),
                new NavItem("m3", "Tổng hợp", () => new TongHopView()),
                new NavItem("m3dm", "Danh mục mã hàng", () => new DanhMucMaView()),
            }),
            ("CÔNG CỤ", new[]
            {
                new NavItem("m14", "Container 3D", () => new C3dView()),
                new NavItem("m15", "Scan tài liệu", () => new ScanView()),
                new NavItem("ghichu", "Ghi chú", () => new GhiChuView()),   // 1.461
                new NavItem("julian", "Ngày Julian", () => new JulianView()),   // 1.463
                new NavItem("m19", "Lưu trữ cá nhân", () => new LuuTruView()),
                new NavItem("m21", "Xử lý PDF & Excel", () => new XuLyTepView()),
                new NavItem("m22", "So sánh & Tra cứu bảng", () => new SoSanhBangView()),
                new NavItem("hengio", "Hẹn giờ tắt máy", () => new HenGioView()),
            }),
            ("HỆ THỐNG", new[]
            {
                new NavItem("users", "Tài khoản", () => new UsersView()),
                // 1.105 (phương án A): Kết nối (mọi mã / Gmail / Google) · Đồng bộ & sao lưu (thay Dữ liệu & sao lưu + Đồng bộ điện thoại) · Cài đặt máy gọn
                new NavItem("ketnoi", "Kết nối", () => new KetNoiView()),
                new NavItem("dongbo", "Đồng bộ & sao lưu", () => new DongBoView()),
                // 1.387: bỏ «Cài đặt máy» (Máy này + Khởi động cùng Windows → Kết nối; khóa cũ "backup" mở Kết nối) · Cập nhật phần mềm thành menu riêng
                new NavItem("capnhat", "Cập nhật phần mềm", () => new CapNhatView()),
                new NavItem("audit", "Nhật ký thao tác", () => new AuditView()),
                new NavItem("trangmau", "Trang mẫu", () => new TrangMauView()),   // 1.504: mẫu cột của mọi module (trước là tab «Mẫu» trong từng module)
                new NavItem("napgoc", "File đã nạp", () => new NapGocView()),   // 1.436: file Excel gốc của mọi lần nạp
                new NavItem("troly", "Trợ lý hệ thống", () => new TroLyView()),
                new NavItem("m11", "Phiếu xuất hệ thống", () => new PxhtView()),   // 1.179: chuyển từ nhóm Chứng từ (đã bỏ)
            }),
        };
        // Menu ngang 2 tầng (1.54): tầng 2 = nhóm (nhóm 1 mục bấm mở luôn, nhóm nhiều mục thả xuống chỉ có tên module) + số việc cần xử lý.
        // Module mới: thêm NavItem vào nhóm (hoặc nhóm mới) + biểu tượng trong NavIcons, thêm mục quyền trong Perm.Items.
        LoadHidden(); HideModulesItem.IsVisible = CanHideModules;
        // 1.483: thu / nới cửa sổ (nửa màn hình) → xếp lại dải tab + phần đầu trang; trước giữ bề rộng lúc mở trang nên đè lên nhau
        PageArea.SizeChanged += (_, e) => { if (Math.Abs(e.NewSize.Width - e.PreviousSize.Width) > 0.5 && !_alignQueued) QueueAlign(); };
        NavScroll.SizeChanged += (_, e) => { if (Math.Abs(KieuNav == "gon" ? e.NewSize.Height - e.PreviousSize.Height : e.NewSize.Width - e.PreviousSize.Width) > 0.5) RelayoutNav(); };
        RootDock.SizeChanged += (_, _) => { if (KieuMenuDung() != KieuNav) DoiKieuMenu(); };   // 1.537: cửa sổ hẹp → dọc rộng tự thu về dọc gọn
        BuildNav();
        HelpButton.Content = Controls.Icon.Make("info", 17);
        ToolTip.SetTip(SearchButton, "Tìm nhanh (Alt + H)");
        ToolTip.SetTip(RefreshButton, "Làm mới");
        if (App.Services.Settings.Get(KhoModeKey, "0") == "1") SetKhoMode(true, save: false);
        else PaintKhoMode();
        // 1.328: bỏ biểu tượng «Kiểm tra cập nhật» trên thanh menu (đã có «Kiểm tra cập nhật phần mềm…» trong menu tài khoản);
        // chỉ còn nút xanh «Cập nhật» khi đã có bản tải sẵn.
        // 1.97: biểu tượng tài khoản theo quyền (phương án B): ô màu + hình khiên / cặp / người, tên, nhãn quyền
        var shownName = string.IsNullOrWhiteSpace(u.FullName) ? u.Username : u.FullName;
        _navVai = u.Role; _navTen = shownName;
        PaintNavRight();   // 1.537: chữ / biểu tượng theo kiểu menu
        ToolTip.SetTip(UserButton, $"{u.FullName} · {u.RoleLabel}");
        UserInfo.Header = new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10, Children =
        {
            Controls.RoleBadge.Avatar(u.Role, 34),
            new StackPanel { Spacing = 3, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, Children =
            {
                new TextBlock { Text = shownName, FontSize = 14, FontWeight = Avalonia.Media.FontWeight.Bold, Foreground = AppTheme.Brush("#1A2433") },
                Controls.RoleBadge.Pill(u.Role),
            } },
        } };
        UserInfo.IsEnabled = true; UserInfo.IsHitTestVisible = false;   // hiện rõ (mục tắt bị làm mờ), không bấm được
        // Cập nhật online: có bản mới đã tải xong → hiện nút trên thanh menu.
        AppUpdater.Ready += OnUpdateReady;
        Closed += (_, _) => AppUpdater.Ready -= OnUpdateReady;
        ReadTrack.OnRead += OnModuleRead; Closed += (_, _) => ReadTrack.OnRead -= OnModuleRead;   // 1.136
        if (AppUpdater.StagedVersion is { } sv) OnUpdateReady(sv);
        s.Lan.Changed += OnLanChanged;
        s.DuPhong.StartTimer();   // 1.489: máy chủ chép bản sao lên Supabase (nếu Quản trị đã bật)
        try { s.PhoneSync.StartInstantPush(); } catch { /* 1.145: đẩy ngay khi có thay đổi (nếu bật ở Điện thoại) */ }
        try { s.PhoneSync.StartInstantSlipPush(); } catch { /* 1.72 (B6): đẩy phiếu PC lên điện thoại ngay khi lưu */ }
        Closed += (_, _) => s.Lan.Changed -= OnLanChanged;
        s.Lan.DuLieuMoi += OnDuLieuMoi; Closed += (_, _) => s.Lan.DuLieuMoi -= OnDuLieuMoi;   // 1.468
        _lanTimer.Tick += (_, _) => { ShowLan(); TryReloadLate(); };
        _lanTimer.Start();
        Closed += (_, _) => _lanTimer.Stop();
        ShowLan();
        ChayAn.Install(this);   // 1.129: máy chủ — đóng cửa sổ = ẩn xuống khay, máy chủ vẫn chạy
        // Lịch xuất: tự quét Gmail cập nhật lịch (tài khoản có quyền «Duyệt email Lịch xuất», đã khai báo Gmail, bật tự quét).
        s.LichXuat.StartAutoEmail();
        s.LichXuat.Auto = true; // tự tạo List (/ Phiếu) theo Lịch xuất — nhật ký PNX_AutoLog dùng chung app cũ
        s.LichXuat.AutoMade += OnAutoMade;
        Closed += (_, _) => s.LichXuat.AutoMade -= OnAutoMade;
        s.LichXuat.TheoTonXong += OnTheoTon; Closed += (_, _) => s.LichXuat.TheoTonXong -= OnTheoTon;   // 1.525
        Closed += (_, _) => s.LichXuat.StopAutoEmail();
        // Lưu trữ cá nhân: tự sao lưu Google Drive theo lịch của tài khoản (chỉ chạy khi đã đăng nhập Google trong module).
        if (s.LuuTru.CanUse) { s.LuuTru.StartAuto(); Closed += (_, _) => s.LuuTru.StopAuto(); }
        if (s.DriveCaNhan.CanUse) { s.DriveCaNhan.StartAuto(); Closed += (_, _) => s.DriveCaNhan.StopAuto(); }
        // Trợ lý giai đoạn 5: mọi máy (mọi tài khoản) ghi ảnh chụp tình trạng lên database dùng chung — 2 phút sau khi mở rồi mỗi 15 phút
        s.TroLy.StartStatus(TimeSpan.FromMinutes(4), TimeSpan.FromMinutes(15)); Closed += (_, _) => s.TroLy.StopStatus();
        StartPreload();   // 1.181: nạp sẵn trang hay mở lúc rảnh
        StallWatch.Context = StallContext; Closed += (_, _) => { if (StallWatch.Context == StallContext) StallWatch.Context = null; };
        // 1.179: máy chủ ghi tình trạng hệ thống dùng chung (máy khác chỉ xem); thoát app → ghi dấu thoát / tắt theo lịch
        s.HeThong.Start(TimeSpan.FromSeconds(30)); Closed += (_, _) => { s.HeThong.Stop(); s.HeThong.PublishOnExit(); };
        // Trợ lý hệ thống: chỉ Quản trị — quét nhanh tự động 90 giây sau khi đăng nhập rồi mỗi 6 giờ; có cảnh báo Nặng thì hiện nút trên thanh menu.
        if (s.TroLy.CanUse)
        {
            s.TroLy.Scanned += OnTroLyScanned;
            Closed += (_, _) => { s.TroLy.Scanned -= OnTroLyScanned; s.TroLy.StopAuto(); };
            // 1.102: lần mở đầu sau cập nhật → quét sớm (20 giây) để báo ngay lỗi do bản mới
            _justUpdated = App.NoteVersion();
            s.TroLy.StartAuto(TimeSpan.FromSeconds(_justUpdated ? 90 : 240), TimeSpan.FromHours(6));
            if (s.TroLy.Last is { } last) OnTroLyScanned(last);
        }
        // Số "Cần xử lý" của Danh mục mã hàng trên thanh menu: tính ngầm 30 giây sau khi mở app (như app cũ), rồi tự tính lại khi
        // danh mục / Mã hóa / tồn (An An, Gửi, vị trí, Sổ kho) đổi — kể cả do máy khác qua LAN (1.72).
        if (s.Session.Can(KhoLanh.Core.DanhMuc.DanhMucService.PermKey))
        {
            var closedEarly = false; Closed += (_, _) => closedEarly = true;   // đăng xuất trong 30 s đầu: không khởi động bộ đếm trên cửa sổ đã đóng (chạy mãi, giữ cửa sổ cũ trong bộ nhớ)
            Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (closedEarly) return; RefreshDmBadge(); _dmTimer.Start(); }, TimeSpan.FromSeconds(120));
            _dmTimer.Tick += (_, _) => RefreshDmBadge(onlyIfChanged: true);
            Closed += (_, _) => _dmTimer.Stop();
        }
        InitCuaSo();   // 1.483
        InitTabs();   // 1.476: sau ChayAn.Install (máy chủ bấm ✕ = ẩn xuống khay, không hỏi)
        Navigate(_menu.SelectMany(m => m.items).FirstOrDefault(Allowed)?.Key ?? "capnhat");
    }

    private readonly Avalonia.Threading.DispatcherTimer _lanTimer = new() { Interval = TimeSpan.FromSeconds(5) };
    // 1.468: trang vừa hiện bằng bản cũ trên máy (đồng bộ LAN đang chậm), đồng bộ xong có thay đổi → trang đang mở tự đọc lại tại chỗ.
    // Chờ tới lúc người dùng ngừng gõ / bấm 3 giây, không có hộp thoại, không sửa dở.
    private readonly HashSet<string> _late = new(StringComparer.Ordinal);
    private void OnDuLieuMoi(IReadOnlyCollection<string> dbs) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        _late.UnionWith(dbs);
        foreach (var w in _roi.Values) w.Late.UnionWith(DepsOf(w.Key).Where(dbs.Contains));   // 1.483
        TryReloadLate();
    });
    private DateTime _mainReloadAt = DateTime.MinValue;
    internal bool TryReloadLate() => TryReloadLate(false);
    /// <param name="ngay">vừa chuyển từ cửa sổ riêng sang (1.483): đọc lại ngay, không chờ ngừng thao tác.</param>
    private bool TryReloadLate(bool ngay)
    {
        if (_late.Count == 0) return false;
        if (_current.Length == 0 || PageHost.Content is not Control page || page is not IReloadOnShow || !DepsOf(_current).Any(_late.Contains)) { _late.Clear(); return false; }   // trang khác: tự đọc lại khi mở (so phiên bản)
        if (page is IUnsaved { HasUnsaved: true } || OwnedWindows.Count > 0) return false;
        if (!ngay && (_roi.Count > 0 && _dung != this ? DateTime.UtcNow - _lastGo < TimeSpan.FromSeconds(1.5) || DateTime.UtcNow - _mainReloadAt < TimeSpan.FromSeconds(10) : DateTime.UtcNow - _lastInput < TimeSpan.FromSeconds(3))) return false;   // nhịp 5 giây sau thử lại
        if (DangGo(this)) return false;   // đang gõ dở trong một ô
        _late.Clear(); _mainReloadAt = DateTime.UtcNow;
        var f = TieuDiem(this);
        PageHost.Content = null;      // gỡ rồi gắn lại đúng trang này → trang tự đọc lại, giữ tab con / bộ lọc / vị trí cuộn
        _nenShow = true;
        try { Show(_current, null); } finally { _nenShow = false; }
        if (_roi.Count > 0) GiuTieuDiem(f, this);
        return true;
    }

    private void OnLanChanged() => Avalonia.Threading.Dispatcher.UIThread.Post(ShowLan);

    /// <summary>1.328: trạng thái đồng bộ KHÔNG còn nhãn ở thanh menu — chi tiết ở Trợ lý hệ thống › tab Đồng bộ; thanh menu chỉ có chấm / số trên nút Trợ lý (Quản trị) + thông báo khi đổi trạng thái.</summary>
    private void ShowLan()
    {
        ChayAn.Sync();   // 1.129: vừa nhận / trả vai máy chủ → thêm / bỏ biểu tượng khay
        var lan = App.Services.Lan;
        var st = lan.SyncState();
        _syncMuc = st.Muc; _syncLabel = st.Label + " — " + st.Detail;
        _syncConf = lan.Enabled ? lan.ConflictCount() : 0;
        PaintTroLyButton();
        NotifySync(st);
        BaoBangKet();
        if (lan.CanCapNhat && _daNhacBan != lan.BanMayChu)   // 1.511: mỗi bản của máy chủ nhắc 1 lần
        {
            _daNhacBan = lan.BanMayChu;
            Ui.Notify(this, "Máy này đang chạy bản cũ", $"Máy chủ đã lên {lan.BanMayChu}. Bấm vào đây để cập nhật máy này.", Avalonia.Controls.Notifications.NotificationType.Warning, () => OnCheckUpdateMenu(null, new RoutedEventArgs()), 12);
        }
    }
    private string _daNhacBan = "";

    private readonly HashSet<string> _daBaoKet = new(StringComparer.Ordinal);
    /// <summary>1.532: màn hình đang mở có bảng phải giữ bản cũ (phần sửa ở máy này trùng dòng) → báo, đừng lặng lẽ hiện số cũ. Mỗi database báo 1 lần.</summary>
    private void BaoBangKet()
    {
        var ket = App.Services.DuPhong.BangTrung;
        if (ket.Count == 0) { _daBaoKet.Clear(); return; }
        var deps = DepsOf(_current);
        foreach (var db in ket.Select(x => x.Db).Distinct().Where(d => deps.Contains(d) && _daBaoKet.Add(d)).ToList())
            Ui.Notify(this, $"«{KhoLanh.Core.TroLy.TroLyService.DbLabel(db)}» đang hiện bản cũ",
                "Máy này có phần sửa chưa gửi được vì trùng dòng với máy khác, nên chưa nhận bản mới. Máy chủ mở lại sẽ để Quản trị chọn bản giữ lại.",
                Avalonia.Controls.Notifications.NotificationType.Warning, null, 20);
    }

    private string _syncMuc = "info", _syncLabel = "";
    private int _syncConf, _tlDo, _tlVang; private DateTime _tlAt;

    /// <summary>Nút Trợ lý trên thanh menu (chỉ Quản trị): số cảnh báo nặng + số xung đột đồng bộ; hiện «!» khi mất máy chủ.</summary>
    private void PaintTroLyButton()
    {
        var admin = App.Services.TroLy.CanUse;
        var total = _tlDo + _syncConf;
        var off = _syncMuc == "bad";
        TroLyButton.IsVisible = admin && (total > 0 || off);
        if (!TroLyButton.IsVisible) return;
        TroLyButton.Content = Controls.Icon.Label(total > 0 ? $"{total}" : "!", "warn");
        var tip = "Trợ lý hệ thống";
        if (_tlAt != default) tip += $" · lần quét lúc {_tlAt:HH:mm}: {_tlDo} cảnh báo nặng, {_tlVang} cần xem";
        if (_syncConf > 0) tip += $"\n{_syncConf} xung đột đồng bộ chờ xử lý";
        if (off) tip += "\n" + _syncLabel;
        ToolTip.SetTip(TroLyButton, tip + "\nBấm để mở Trợ lý hệ thống (tab Đồng bộ = Trung tâm đồng bộ).");
    }

    private SyncStatus.State? _lastSyncState;
    /// <summary>Thông báo khi mất / có lại máy chủ hoặc có xung đột mới — chỉ khi ĐỔI trạng thái (không lặp).</summary>
    private void NotifySync(SyncStatus.Result st)
    {
        var prev = _lastSyncState; _lastSyncState = st.State;
        if (prev is null || prev == st.State) return;
        if (st.State == SyncStatus.State.NgoaiTuyen && st.Muc == "bad")
            Ui.Notify(this, "Mất kết nối máy chủ", "Vẫn làm việc bình thường; thay đổi được giữ lại và tự gửi khi có máy chủ.", Avalonia.Controls.Notifications.NotificationType.Warning, null, 8);
        else if (st.State == SyncStatus.State.XungDot)
            Ui.Notify(this, "Có xung đột đồng bộ", st.Label + " — Quản trị xử lý ở Trợ lý hệ thống › Đồng bộ.", Avalonia.Controls.Notifications.NotificationType.Error, () => Navigate("troly"), 10);
        else if (prev == SyncStatus.State.NgoaiTuyen && st.State is SyncStatus.State.DaDongBo or SyncStatus.State.ChoGui or SyncStatus.State.DangDongBo)
            Ui.Notify(this, "Đã nối lại máy chủ", "Thay đổi chờ gửi đang được gửi lên.", Avalonia.Controls.Notifications.NotificationType.Success, null, 6);
    }


    private bool _justUpdated;
    private static HashSet<string>? _notified;
    /// <summary>Mã cảnh báo đã báo (lưu settings "troly_notified", ≤ 300) — không báo lại cùng cảnh báo mỗi lần mở app; tái phát thì mã gồm số lần.</summary>
    private static HashSet<string> Notified()
    {
        if (_notified is not null) return _notified;
        try { _notified = new(App.Services.Settings.Get("troly_notified").Split('|', StringSplitOptions.RemoveEmptyEntries)); } catch { _notified = new(); }
        return _notified;
    }
    private static void SaveNotified()
    {
        try { App.Services.Settings.Set("troly_notified", string.Join("|", Notified().TakeLast(300))); } catch { }
    }

    private void OnTroLyScanned(KhoLanh.Core.TroLy.TroLyService.ScanResult r) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        _tlDo = r.Do; _tlVang = r.Vang; _tlAt = r.At;
        PaintTroLyButton();
        NotifyFindings(r);
        // 1.186: báo cáo tuần — nhắc Quản trị mỗi 7 ngày (nội dung đầy đủ ở Trợ lý › 📊 Báo cáo tuần)
        var tl = App.Services.TroLy;
        if (tl.WeeklyDue())
        {
            tl.WeeklyDone();
            _ = Task.Run(() => KhoLanh.Core.TroLy.TroLyMoRong.TuanShort(tl.WeeklyData())).ContinueWith(t =>
            {
                if (t.IsCompletedSuccessfully) Avalonia.Threading.Dispatcher.UIThread.Post(() => Ui.Notify(this, "Báo cáo tuần của Trợ lý", t.Result + "\nBấm để mở Trợ lý › Báo cáo tuần.", Avalonia.Controls.Notifications.NotificationType.Information, () => Navigate("troly"), 20));
                else _ = t.Exception;   // đánh dấu đã xem lỗi — không thành «lỗi chưa bắt» trong loi.log
            });
        }
    });

    /// <summary>
    /// 1.102: cảnh báo Nặng MỚI (Mới / Tái phát, chưa báo trong phiên này) → thông báo góc màn hình, bấm mở Trợ lý. Lượt quét đầu sau cập nhật
    /// có lỗi phần mềm mới → nhắc có thể Quay lại bản trước.
    /// </summary>
    private void NotifyFindings(KhoLanh.Core.TroLy.TroLyService.ScanResult r)
    {
        var seen = Notified(); var n0 = seen.Count;
        string Key(KhoLanh.Core.TroLy.Finding f) => f.Id + "#" + f.Recur;
        var hot = r.Findings.Where(f => f.Sev == "do" && f.Q is "moi" or "taiPhat" && seen.Add(Key(f))).ToList();
        if (_justUpdated)
        {
            _justUpdated = false;
            var upd = App.UpdatedAt();
            var news = r.Findings.Where(f => f.Sev != "xanh" && f.Q is "moi" or "taiPhat" && f.QFirstAt >= upd
                && (f.Cat == "loi-app" || f.Cat == KhoLanh.Core.TroLy.TroLyMoRong.CatCapNhat || f.Title.StartsWith("Chậm hơn sau cập nhật"))).ToList();
            if (news.Count > 0 && AppUpdater.HasPrevious)
            {
                foreach (var f in news) seen.Add(Key(f));
                Ui.Notify(this, $"Bản {KhoLanh.Core.Services.UpdateService.Current.ToString(3)} có {news.Count} lỗi mới",
                    news[0].Title + "\nBấm để xem — có nút «Quay lại bản trước» nếu bản mới lỗi.",
                    Avalonia.Controls.Notifications.NotificationType.Warning, () => Navigate("troly"), 20);
                hot.RemoveAll(f => news.Contains(f));
            }
        }
        if (seen.Count != n0) SaveNotified();
        if (hot.Count == 0) return;
        Ui.Notify(this, hot.Count == 1 ? "Trợ lý: 1 cảnh báo nặng" : $"Trợ lý: {hot.Count} cảnh báo nặng",
            string.Join("\n", hot.Take(3).Select(f => "• " + f.Title)) + (hot.Count > 3 ? $"\n… và {hot.Count - 3} cảnh báo nữa" : "") + "\nBấm để mở Trợ lý hệ thống.",
            Avalonia.Controls.Notifications.NotificationType.Error, () => Navigate("troly"), 15);
    }

    private void OnTroLyClick(object? sender, RoutedEventArgs e) => Navigate("troly");

    private int _autoN;
    /// <summary>Lịch xuất vừa tự tạo List / Phiếu → nút ⚡ trên thanh menu (bấm mở tab "Tự động đã tạo").</summary>
    private void OnAutoMade(List<string> msgs) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        var made = msgs.Count(m => m.Contains("tạo List") || m.Contains("List TRỐNG") || m.Contains("tạo phiếu"));
        if (made == 0 && !msgs.Any(m => m.StartsWith("Chưa tự tạo"))) return;
        _autoN += made;
        AutoButton.Content = Controls.Icon.Label(_autoN > 0 ? $"{_autoN}" : "!", "bolt");
        ToolTip.SetTip(AutoButton, "Lịch xuất tự tạo List / phiếu:\n" + string.Join("\n", msgs.Take(12)) + "\n\nBấm để xem ở Phiếu xuất kho › Tự động đã tạo.");
        AutoButton.IsVisible = true;
    });
    private void OnTheoTon(KhoLanh.Core.LichXuat.LichXuatService.TheoTonKq r) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        Ui.Notify(this, "List sản xuất đã theo tồn mới", r.Message, Avalonia.Controls.Notifications.NotificationType.Success, null, 8));
    private void OnAutoClick(object? sender, RoutedEventArgs e) { AutoButton.IsVisible = false; _autoN = 0; Show("m13", new Views.PhieuKhoView(3)); }

    private void OnUpdateReady(Version v) => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
    {
        PaintUpdateButton();
        ToolTip.SetTip(UpdateButton, $"Đã tải xong bản {v}. Bấm để dùng ngay (app tự mở lại, dữ liệu giữ nguyên).");
        UpdateButton.IsVisible = true;
    });

    private async void OnUpdateClick(object? sender, RoutedEventArgs e)
    {
        var v = AppUpdater.StagedVersion;
        if (v is null) { UpdateButton.IsVisible = false; return; }
        if (!await Ui.Confirm(this, $"Cập nhật lên bản {v} ngay bây giờ?\n\nTrước khi cập nhật, phần mềm kiểm tra GitHub một lần nữa: nếu đã có bản mới hơn thì tải luôn bản đó (vài chục giây) và cập nhật thẳng lên bản mới nhất; không có thì dùng bản đã tải.\n\nPhần mềm sẽ tự đóng và mở lại sau vài giây. Dữ liệu giữ nguyên. Nhớ lưu việc đang làm dở trước.", "Cập nhật phần mềm", "Cập nhật")) return;
        if (!await HoiChuaLuuAsync(null, "Cập nhật")) return;   // 1.476
        await CheckNewerThenApply();
    }

    /// <summary>1.168: kiểm tra bản mới hơn bản đã tải (có hộp tiến độ + nút "Dùng bản đã tải"), rồi áp dụng bản đang chờ.</summary>
    private async Task CheckNewerThenApply()
    {
        var cts = new CancellationTokenSource();
        var text = new TextBlock { Text = "Đang kiểm tra bản mới nhất…", TextWrapping = Avalonia.Media.TextWrapping.Wrap };
        var bar = new ProgressBar { IsIndeterminate = true, Height = 8, Margin = new Avalonia.Thickness(0, 10, 0, 0) };
        var use = new Button { Content = "Dùng bản đã tải" };
        use.Click += (_, _) => { use.IsEnabled = false; text.Text = "Đang dùng bản đã tải…"; cts.Cancel(); };
        var body = new StackPanel(); body.Children.Add(text); body.Children.Add(bar); body.Children.Add(Ui.Buttons(use));
        var w = Ui.Dialog("Cập nhật phần mềm", body, 460);
        Ui.ApplyZoom(w);
        w.Closing += (_, ev) => { if (!cts.IsCancellationRequested) { ev.Cancel = true; } };   // chỉ đóng khi xong / bấm "Dùng bản đã tải"
        var shown = w.ShowDialog(this);
        var progress = new Progress<(string Text, double? Pct)>(p => { text.Text = p.Text; if (p.Pct is double d) { bar.IsIndeterminate = false; bar.Value = d; } });
        Version? newer = null;
        try { newer = await AppUpdater.UpgradeStagedAsync(progress, cts.Token); }
        finally { cts.Cancel(); w.Close(); await shown; }
        var final = AppUpdater.StagedVersion;
        if (final is null) { UpdateButton.IsVisible = false; return; }
        if (await Ui.Run(this, () => { if (!AppUpdater.ApplyAndRestart()) throw new KhoLanh.Core.Services.BusinessException("Không áp dụng được bản mới — thử lại sau khi mở lại phần mềm."); }))
            AppUpdater.ExitForUpdate();
    }

    // ------------------------------------------------------------------ menu ngang

    /// <summary>Biểu tượng từng module (tên trong <see cref="Controls.Icon.Paths"/>).</summary>
    private static readonly Dictionary<string, string> NavIcons = new()
    {
        ["lx"] = "home", ["m6"] = "edit",
        ["m1"] = "box", ["m2"] = "warehouse", ["m7"] = "pin", ["m3sk"] = "list", ["m1vtb"] = "map", ["m8"] = "grid", ["m9vt"] = "compare",
        ["m4"] = "snow", ["m5"] = "calendar", ["m9"] = "check", ["m7ck"] = "chart", ["m3"] = "doc", ["m3dm"] = "tag", ["m24cc"] = "calendar", ["m10"] = "ok",
        ["m13"] = "truck", ["m25gc"] = "layers", ["m12"] = "print", ["m11"] = "layers",
        ["m14"] = "cube", ["m15"] = "scan", ["m19"] = "folder", ["ghichu"] = "edit", ["julian"] = "calendar", ["m21"] = "tool", ["m22"] = "compare", ["hengio"] = "history",
        ["users"] = "users", ["capnhat"] = "download", ["ketnoi"] = "network", ["dongbo"] = "cloud", ["audit"] = "history", ["napgoc"] = "folder", ["trangmau"] = "grid", ["troly"] = "assist",
    };
    /// <summary>Biểu tượng nhóm trên tầng 2 của menu.</summary>
    private static readonly Dictionary<string, string> GroupIcons = new()
    {
        ["TỒN KHO"] = "box", ["CHỨC NĂNG"] = "chart", ["CÔNG CỤ"] = "tool", ["HỆ THỐNG"] = "gear",
    };
    private sealed class NavGroup
    {
        public Button Head = null!; public TextBlock Count = null!; public Border CountBox = null!; public List<string> Keys = new();
    }
    private readonly Dictionary<string, NavGroup> _navGroups = new();          // key module → nhóm
    private readonly Dictionary<string, (TextBlock Text, Border Box)> _badges = new();
    private readonly Dictionary<string, int> _badgeN = new();
    private readonly Dictionary<string, MenuItem> _menuItems = new();

    private static Border CountBadge(out TextBlock t)
    {
        t = new TextBlock { FontSize = 11, FontWeight = Avalonia.Media.FontWeight.SemiBold, Foreground = Avalonia.Media.Brushes.White };
        return new Border { Classes = { "navbadge" }, IsVisible = false, Child = t };
    }

    // ------------------------------------------------------------------ số "Cần xử lý" Danh mục mã hàng (1.72)

    private readonly Avalonia.Threading.DispatcherTimer _dmTimer = new() { Interval = TimeSpan.FromSeconds(60) };
    private string _dmPrint = "";
    private bool _dmBusy, _dmAgain;
    /// <summary>Tính lại số "Cần xử lý" của Danh mục mã hàng (chạy ngầm). <paramref name="onlyIfChanged"/>: chỉ tính khi các bảng liên quan đã đổi phiên bản.</summary>
    public void RefreshDmBadge(bool onlyIfChanged = false)
    {
        var s = App.Services;
        if (!s.Session.Can(KhoLanh.Core.DanhMuc.DanhMucService.PermKey)) return;
        if (_dmBusy) { if (!onlyIfChanged) _dmAgain = true; return; }
        _dmBusy = true;
        Task.Run(() =>
        {
            using var _ = KhoLanh.Core.Services.LowPriority.Scope(); using var pm = KhoLanh.Core.TroLy.Perf.Measure("Nền: tính số Danh mục");
            var fp = KhoLanh.Core.DanhMuc.DanhMucService.Fingerprint(s.Modules.AllVersions());
            if (onlyIfChanged && fp == _dmPrint) return (int?)null;
            var d = new KhoLanh.Core.DanhMuc.DanhMucService(() => s.Lan, s.Session, s.Audit, () => null);
            var n = d.XlCount(); _dmPrint = fp; return n;
        }).ContinueWith(t => Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            _dmBusy = false;
            if (t.Status == TaskStatus.RanToCompletion && t.Result is { } n) SetBadge("m3dm", n);   // lỗi: chỉ là số gợi ý, bỏ qua
            else _ = t.Exception;   // đánh dấu đã xem lỗi (chạy mỗi phút — không thì mỗi lần lỗi ghi 1 «lỗi chưa bắt» vào loi.log)
            if (_dmAgain) { _dmAgain = false; RefreshDmBadge(); }
        }));
    }
    /// <summary>Báo cho cửa sổ chính (nếu có) tính lại số "Cần xử lý" của Danh mục mã hàng — gọi sau khi sửa danh mục / nạp tồn mới.</summary>
    public static void DmChanged(Control from) => Of(from)?.RefreshDmBadge();

    /// <summary>Số việc cần xử lý cạnh tên module (0 = ẩn); nhóm thả xuống hiện tổng số của các mục bên trong.</summary>
    public void SetBadge(string key, int n)
    {
        _badgeN[key] = n;
        if (!_badges.TryGetValue(key, out var x)) return;
        x.Text.Text = n > 99 ? "99+" : n.ToString(); x.Box.IsVisible = n > 0;
        if (_navGroups.TryGetValue(key, out var g))
        {
            var sum = g.Keys.Sum(k => _badgeN.GetValueOrDefault(k));
            g.Count.Text = sum > 99 ? "99+" : sum.ToString(); g.CountBox.IsVisible = sum > 0;
        }
        SyncMoreBadge();
    }

    private static string GroupLabel(string group) =>
        string.Concat(group[..1], group[1..].ToLower(System.Globalization.CultureInfo.GetCultureInfo("vi-VN")));


    public void Navigate(string key) => Show(key, null);

    /// <summary>1.199: mở module rồi chọn tab theo TÊN (so khớp chữ, bỏ biểu tượng; không thấy thì chỉ mở module). Tab con của tab chưa chọn thì chưa dựng nên chỉ chọn được tab đang hiện.</summary>
    public void OpenTab(string key, string tab)
    {
        Navigate(key);
        if (tab.Length == 0) return;
        void Try(int n) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!SelectTab(tab) && n > 0) Try(n - 1); }, Avalonia.Threading.DispatcherPriority.Background);
        Try(4);
    }
    private bool SelectTab(string tab)
    {
        static string Norm(string? t) => (t ?? "").Trim().ToLowerInvariant();
        var want = Norm(tab);
        TabItem? best = null; TabControl? owner = null;
        foreach (var tc in PageHost.GetVisualDescendants().OfType<TabControl>())
            foreach (var it in tc.Items.OfType<TabItem>())
            {
                var t = Norm(KhoLanh.App.Controls.Icon.TextOf(it.Header));
                if (t == want) { owner = tc; best = it; goto found; }
                if (best is null && t.Contains(want)) { owner = tc; best = it; }
            }
        found:
        if (best is null || owner is null) return false;
        owner.SelectedItem = best;
        return true;
    }

    /// <summary>Mở một màn hình; nếu truyền sẵn control thì dùng control đó.</summary>
    public void Show(string key, Control? page)
    {
        Controls.TextSelect.Clear();   // 1.135: chuyển trang → bỏ vùng bôi đen
        // 1.68: Mạng LAN / Đồng bộ Google Drive / sao lưu gom vào "Dữ liệu & sao lưu" — giữ khóa cũ để các nút / Trợ lý mở đúng tab
        // 1.105: Dữ liệu & sao lưu + Đồng bộ điện thoại gộp vào "Đồng bộ & sao lưu" — khóa cũ mở đúng tab
        // 1.121: 3 tab Máy chủ · Điện thoại · Sao lưu — "lan" / "drive" / "dulieu" → Máy chủ
        if (key is "lan" or "drive" or "saoluu" or "dcn" or "dulieu" or "phone") { page ??= new DongBoView(key); key = "dongbo"; }
        // 1.304: bỏ module Nhập liệu (người dùng: "có thể xóa module nhập liệu") — khóa cũ (lối tắt, ghim, Tìm nhanh) mở Kiểm kê › Nhập kiểm kê
        if (key == "backup") key = "ketnoi";   // 1.387: Cài đặt máy gộp vào Kết nối — khóa cũ (lối tắt, ghim, Trợ lý) mở Kết nối
        var toNhap = key == "m6";
        if (toNhap) { key = "m9"; if (page is not KiemKeView) page = null; }
        var item = _menu.SelectMany(m => m.items).FirstOrDefault(i => i.Key == key);
        if (item is null) return;
        if (!Allowed(item)) return;
        if (_roi.TryGetValue(key, out var rieng))   // 1.483: module đang ở cửa sổ riêng → đưa cửa sổ đó lên
        {
            if (page is not null && !ReferenceEquals(page, rieng.Trang)) MoTrongCuaSo(rieng, page);
            else if (toNhap && rieng.Trang is KiemKeView kvr) kvr.ShowNhap();
            rieng.HienLen();
            return;
        }
        if (!_nenShow) DoDuLieu();
        // 1.72 (A3): giữ màn hình đã mở trong phiên — quay lại không dựng lại nếu dữ liệu chưa đổi (mốc CurrentSeq của CSDL module)
        // 1.136: không chỉ so mốc chung — trang còn dùng được nếu MỌI database nó đã đọc chưa đổi (sửa module khác không làm trang này dựng lại)
        var seq = DataSeq();
        var vers = DbVersions();
        var reused = false;
        if (Environment.GetEnvironmentVariable("KL_DEBUG_CACHE") == "1" && _cache.TryGetValue(key, out var cd) && cd.Vers is not null && vers is not null)
            Console.WriteLine($"[CACHE] {key} seq {cd.Seq}/{seq} deps [{string.Join(",", DepsOf(key))}] đổi [{string.Join(",", DepsOf(key).Where(k => (cd.Vers.TryGetValue(k, out var a) ? a : 0) != (vers.TryGetValue(k, out var b) ? b : 0)))}]");
        var reloadHere = false;
        if (page is null && CacheEnabled && _cache.TryGetValue(key, out var c0)
            && (c0.Seq == seq || (vers is not null && c0.Vers is not null && ReadTrack.Fresh(DepsOf(key), c0.Vers, vers)) || c0.Page is IUnsaved { HasUnsaved: true }
                || ReadsNothing(key)))   // 1.388: trang công cụ không đọc database module (Scan, PDF & Excel, So sánh bảng…) → dữ liệu đổi không liên quan, giữ nguyên
        { page = c0.Page; reused = true; _cache[key] = (c0.Page, seq, vers, DateTime.Now); }
        else if (page is null && CacheEnabled && _cache.TryGetValue(key, out var c1) && c1.Page is IReloadOnShow)
        {
            // 1.388: dữ liệu trang đọc đã đổi nhưng trang tự đọc lại khi gắn → dùng lại trang, đọc lại tại chỗ (giữ thao tác đang làm)
            page = c1.Page; reloadHere = true; _cache[key] = (c1.Page, seq, vers, DateTime.Now);
        }
        else if (_cache.TryGetValue(key, out var stale)) DropPre(stale.Page);   // 1.181: bản nạp sẵn đã cũ → gỡ khỏi chỗ nạp ngầm
        if (page is not null && !reused && !reloadHere && CacheEnabled && page is not IKeepFresh
            && !(_cache.TryGetValue(key, out var c2) && c2.Page is IUnsaved { HasUnsaved: true }))
        {
            // 1.476: trang dựng sẵn từ nơi khác (mở đúng phiếu / đúng trang) là nội dung của tab → giữ lại, bấm sang tab khác rồi quay về vẫn còn.
            // Lần đọc lúc dựng không ghi được là đọc database nào → mốc rỗng + khóa "?" để lần sau luôn đọc lại dữ liệu.
            _cache[key] = (page, -2, null, DateTime.Now);
            lock (_deps) { if (!_deps.TryGetValue(key, out var ds)) _deps[key] = ds = new HashSet<string>(StringComparer.Ordinal); ds.Add("?"); }
            TrimCache();
        }
        if (page is not null) DropPre(page);   // 1.181: trang nạp sẵn còn đang gắn ở chỗ nạp ngầm → gỡ ra trước khi hiện
        if (page is null)
        {
            lock (_deps) { _deps[key] = new HashSet<string>(StringComparer.Ordinal); _building = key; }
            try { using (var m = KhoLanh.Core.TroLy.Perf.Measure("Mở module", item.Label)) page = item.Create(); }
            finally { lock (_deps) _building = null; }
            if (page is not IKeepFresh && CacheEnabled) _cache[key] = (page, seq, vers, DateTime.Now);
            TrimCache();
        }
        NoteUse(key);
        lock (_deps) _shownAt[key] = DateTime.UtcNow;
        _lastShow = (key, DateTime.UtcNow, reused);
        PageHost.IsVisible = true;
        LastShowReused = reused;
        LastShowReloaded = reloadHere;
        if (reused)
        {
            Ui.Reusing = page;   // màn hình con tự nạp lúc gắn (Ui.SkipReload) biết là không cần đọc lại
            PageHost.Content = page;
            Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (ReferenceEquals(Ui.Reusing, page)) Ui.Reusing = null; }, Avalonia.Threading.DispatcherPriority.Background);
        }
        else PageHost.Content = page;
        if (page is not null) Motion.FadeIn(page);   // 1.414: trang mới hiện dần (tắt ở Giao diện & cỡ chữ)
        if (toNhap && page is KiemKeView kvn) kvn.ShowNhap();
        // 1.62: bỏ dòng mô tả cạnh tiêu đề ở mọi module (gọn) — mô tả chuyển vào nút ⓘ Hướng dẫn
        if (page is IPage p) { PageTitle.Text = _layout.Labels.TryGetValue(key, out var customTitle) && !(key == "m7" && customTitle == "Tồn kho theo vị trí") ? customTitle : p.Title; PageSubtitle.Text = ""; }   // 1.344: tên module do người dùng đặt
        foreach (var b in _buttons.Values) b.Classes.Remove("active");
        if (_buttons.TryGetValue(key, out var act)) act.Classes.Add("active");
        MoCum(key);   // 1.537: menu dọc rộng — mở cụm chứa màn hình này
        foreach (var (k, mi) in _menuItems) mi.Classes.Set("current", k == key);
        _hiddenTabs = null; QueueAlign();
        if (!_goingBack && _current.Length > 0 && _current != key)
        {
            _back.Remove(key);                       // mở lại màn hình đã có trong lịch sử → không lặp
            _back.Add(_current);
            while (_back.Count > BackMax) _back.RemoveAt(0);
        }
        if (!_goingBack && !_tuTab) _buocLui.Remove(key);       // 1.473: mở màn hình từ menu / lối tắt → không còn bước lùi của lần trước
        _current = key;
        GhiTab(key);   // 1.476
        if (_roi.Count == 0) return;
        TenCuaSo();   // 1.483
        if (!_nenShow && !_goingBack && _roi.Values.Any(w => w.IsActive)) HienMain();   // bấm «Mở…» trong cửa sổ riêng → module khác hiện ở cửa sổ chính
    }

    // ------------------------------------------------------------------ 1.81: ESC quay lại
    private const int BackMax = 3;
    private readonly List<string> _back = new();
    private bool _goingBack;
    /// <summary>Lịch sử màn hình (mới nhất cuối) — công cụ chụp kiểm tra.</summary>
    internal IReadOnlyList<string> BackHistory => _back;
    internal string CurrentKey => _current;
    /// <summary>1.504: màn hình đang giữ của module (cửa sổ riêng / đang hiện / bộ giữ); chưa mở → null.</summary>
    internal Control? TrangCua(string key) => _roi.TryGetValue(key, out var w) ? w.Trang as Control : _current == key ? PageHost.Content as Control : _cache.TryGetValue(key, out var c) ? c.Page : null;

    // 1.473: các tab đã mở chi tiết trong từng màn hình (khóa = màn hình)
    private readonly Dictionary<string, List<(TabControl Tabs, int From, int To)>> _buocLui = new();
    private const int BuocLuiMax = 10;

    /// <summary>1.473: ghi 1 bước lùi trong màn hình đang mở — gọi qua <see cref="Ui.MoTab"/>.</summary>
    internal void GhiBuocLui(TabControl tabs, int from, int to)
    {
        var key = (TopLevel.GetTopLevel(tabs) as CuaSoRieng)?.Key ?? _current;   // 1.483
        if (!_buocLui.TryGetValue(key, out var l)) _buocLui[key] = l = new();
        l.Add((tabs, from, to));
        if (l.Count > BuocLuiMax) l.RemoveAt(0);
    }

    /// <summary>1.473: lùi về tab đã mở chi tiết. Bước không còn đúng (đã tự bấm sang tab khác, trang dựng lại) thì bỏ qua. False = không còn bước nào.</summary>
    internal bool LuiTrongTrang() => LuiTrongTrang(_current, RoiO);
    private bool LuiTrongTrang(string key, Action roiO)
    {
        if (!_buocLui.TryGetValue(key, out var l)) return false;
        while (l.Count > 0)
        {
            var (tabs, from, to) = l[^1]; l.RemoveAt(l.Count - 1);
            if (!tabs.IsEffectivelyVisible || Of(tabs) != this || tabs.SelectedIndex != to || from >= tabs.ItemCount) continue;
            tabs.SelectedIndex = from;
            roiO();   // ô đang đứng đã ẩn theo tab cũ
            return true;
        }
        return false;
    }

    /// <summary>Quay lại màn hình trước (tối đa 3 bước); hết lịch sử thì về Tổng quan. Trả false nếu đã ở Tổng quan, không còn gì để lùi.</summary>
    internal bool GoBack()
    {
        while (_back.Count > 0)
        {
            var k = _back[^1]; _back.RemoveAt(_back.Count - 1);
            if (k == _current) continue;
            var item = _menu.SelectMany(m => m.items).FirstOrDefault(i => i.Key == k);
            if (item is null || !Allowed(item)) continue;
            _goingBack = true;
            try { Show(k, null); } finally { _goingBack = false; }
            return true;
        }
        if (_current == "lx") return false;
        _goingBack = true;
        try { Show("lx", null); } finally { _goingBack = false; }
        return _current == "lx";
    }

    public void SetSubtitle(string text) => PageSubtitle.Text = text;

    // ------------------------------------------------------------------ 1.83: tab đầu trang chung hàng với tên trang
    private TabControl? _pageTabs;
    private TabControl? _hiddenTabs;
    private bool _alignQueued;
    private int _alignRetry;
    // phần đầu trang (dòng trạng thái / nút chung) đã chuyển lên hàng tên trang — trả lại chỗ cũ khi đổi trang
    private readonly List<(Panel Parent, int Index, Control Ctrl, Avalonia.Thickness Margin)> _lifted = new();
    private readonly List<(TextBlock Tb, bool Vis, Avalonia.Media.TextWrapping Wrap, Avalonia.Media.TextTrimming Trim)> _liftedText = new();
    private readonly List<string> _liftHints = new();

    private void QueueAlign()
    {
        _alignQueued = true; _alignRetry = 0;
        Avalonia.Threading.Dispatcher.UIThread.Post(AlignPageTabs, Avalonia.Threading.DispatcherPriority.Loaded);
    }

    private void RestoreLifted()
    {
        if (_pageTabs is { } old) { old.Classes.Remove("pagetabs"); if (StripOf(old) is { } op) op.Margin = default; _pageTabs = null; }
        foreach (var (tb, vis, wrap, trim) in _liftedText) { tb.IsVisible = vis; tb.TextWrapping = wrap; tb.TextTrimming = trim; }
        _liftedText.Clear(); _liftHints.Clear();
        if (PageExtra.Child is StackPanel sp0) sp0.Children.Clear();
        PageExtra.Child = null; PageExtra.MaxWidth = 620;
        foreach (var (par, idx, c, m) in _lifted) { c.Margin = m; par.Children.Insert(Math.Min(idx, par.Children.Count), c); }
        _lifted.Clear();
    }

    private void TitleOnly()
    {
        PageSep.IsVisible = false;
        PageHost.Margin = new Thickness(12, 36, 12, 8);
        InvalidateVisual();
    }

    /// <summary>TabControl nằm ở đầu trang (tab cấp 1 của module) → dải tab lên hàng tên trang (36px), bắt đầu sau tên + vạch.
    /// Phần nhỏ nằm trên tab (dòng trạng thái, nút "Tải lại"…) chuyển sang bên phải hàng đó; ghi chú dài vào nút ⓘ.
    /// Không xếp được (đầu trang có thanh công cụ lớn, tab tràn xuống 2 dòng) → hàng tên trang chỉ có tên.</summary>
    internal void AlignPageTabs()
    {
        _alignQueued = false;
        RestoreLifted();
        if (PageHost.Content is not Control root || !root.IsAttachedToVisualTree()) { TitleOnly(); return; }
        var tc = root.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t.IsEffectivelyVisible && t.ItemCount > 0);
        var pt = tc?.TranslatePoint(new Point(0, 0), root);
        if (tc is null || pt is not { } p0 || p0.X >= 10 || p0.Y > 60)
        {
            TitleOnly();
            if (tc is null && _alignRetry++ < 3)   // trang dựng nội dung sau (nạp ngầm) → thử lại
                Avalonia.Threading.DispatcherTimer.RunOnce(() => { if (_pageTabs is null && !_alignQueued) { var r = _alignRetry; AlignPageTabs(); _alignRetry = r; } }, TimeSpan.FromMilliseconds(250));
            return;
        }
        if (p0.Y >= 6)
        {
            // chỉ nhận dạng thường gặp: DockPanel { phần trên Dock=Top, TabControl } ở sát đầu trang
            if (tc.GetVisualParent() is not DockPanel par || par.TranslatePoint(new Point(0, 0), root) is not { Y: < 6 }) { TitleOnly(); return; }
            var others = par.Children.Where(c => c != tc && c.IsVisible && DockPanel.GetDock(c) != Dock.Bottom).ToList();   // 1.314: phần Dock.Bottom (vd dòng thông tin Kiểm kê) ở yên, không cản việc kéo tab lên
            if (others.Any(c => DockPanel.GetDock(c) != Dock.Top || c.Bounds.Height > 48)) { TitleOnly(); return; }
            foreach (var c in par.Children.Where(c => c != tc && DockPanel.GetDock(c) != Dock.Bottom).ToList())
            {
                _lifted.Add((par, par.Children.IndexOf(c), c, c.Margin));
                par.Children.Remove(c);
            }
            var shown = new List<Control>();
            foreach (var (_, _, c, _) in _lifted)
            {
                if (!c.IsVisible) continue;
                c.Margin = default;
                foreach (var tb in c.GetLogicalDescendants().OfType<TextBlock>().Prepend(c as TextBlock).OfType<TextBlock>())
                {
                    _liftedText.Add((tb, tb.IsVisible, tb.TextWrapping, tb.TextTrimming));
                    var text = tb.Text ?? "";
                    if (tb.Classes.Contains("muted") && text.Length >= 40 && tb.TextWrapping != Avalonia.Media.TextWrapping.NoWrap && tb.Parent is not Button)
                    { tb.IsVisible = false; _liftHints.Add(text); continue; }   // ghi chú hướng dẫn → nút ⓘ
                    tb.TextWrapping = Avalonia.Media.TextWrapping.NoWrap; tb.TextTrimming = Avalonia.Media.TextTrimming.CharacterEllipsis;
                }
                shown.Add(c);
            }
            PageExtra.Child = shown.Count == 1 ? shown[0] : new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 10 }.Also(sp => { foreach (var c in shown) sp.Children.Add(c); });
        }
        _pageTabs = tc; tc.Classes.Add("pagetabs");
        PageSep.IsVisible = true;
        PageHost.Margin = new Thickness(12, 0, 12, 8);
        PageTitle.Measure(Size.Infinity);
        var left = PageTitle.DesiredSize.Width + 29;
        if (StripOf(tc) is { } ip) ip.Margin = new Thickness(left, 0, 34, 0);
        if (PageExtra.Child is not null)
        {
            // chỗ còn lại bên phải dải tab cho phần đầu trang đã chuyển lên (chữ dài tự cắt "…")
            double tabsW = 0;
            foreach (var it in tc.Items.OfType<TabItem>()) { it.Measure(Size.Infinity); tabsW += it.DesiredSize.Width + it.Margin.Left + it.Margin.Right; }
            var room = PageHost.Bounds.Width + 24 - 12 - left - tabsW - 16 - 40;
            if (room < 160) { RestoreLifted(); TitleOnly(); return; }
            PageExtra.MaxWidth = Math.Min(room, 760);
        }
        // kiểm sau khi xếp: dải tab phải nằm gọn 1 hàng ở đầu trang
        Avalonia.Threading.Dispatcher.UIThread.Post(() =>
        {
            if (_pageTabs != tc) return;
            var strip = StripOf(tc);
            var y = tc.TranslatePoint(new Point(0, 0), PageHost)?.Y ?? 0;
            if (strip is null || strip.Bounds.Height > 40) { RestoreLifted(); TitleOnly(); return; }
            // 1.85.1: lúc xếp, phần trên TabControl chưa kịp có chiều cao (p0.Y < 6) nhưng sau khi vẽ thì cao hơn hẳn (vd Container 3D:
            // thanh công cụ 38px) → trước đây dời cả trang lên −y, thanh công cụ chui lên thanh menu. Chỉ bù lệch nhỏ (viền / lề);
            // lệch lớn → xếp lại theo vị trí thật (nhánh chuyển phần trên lên hàng tên trang), quá số lần → chỉ tên trang.
            if (y > MaxTabShift)
            {
                RestoreLifted();
                if (_alignRetry++ < 3) { var r = _alignRetry; AlignPageTabs(); _alignRetry = r; } else TitleOnly();
                return;
            }
            if (Math.Abs(y) > 0.5) PageHost.Margin = new Thickness(12, -y, 12, 8);
            InvalidateVisual();
        }, Avalonia.Threading.DispatcherPriority.Background);
    }
    /// <summary>Lệch tối đa (px) giữa dải tab và đầu trang được bù bằng lề âm — lớn hơn là có phần nội dung nằm trên tab.</summary>
    internal const double MaxTabShift = 6;
    private static Control? StripOf(TabControl tc) =>
        tc.GetVisualDescendants().OfType<ItemsPresenter>().FirstOrDefault(p => p.Name == "PART_ItemsPresenter" && p.TemplatedParent == tc);
    /// <summary>Công cụ chụp / kiểm tra: TabControl đang nằm chung hàng tên trang.</summary>
    internal TabControl? PageTabs => _pageTabs;

    // ------------------------------------------------------------------ 1.72 (A3): giữ màn hình đã mở
    private const int CacheMax = 12;
    /// <summary>Tắt giữ màn hình (công cụ chụp ảnh cần màn hình mới mỗi lần mở).</summary>
    public static bool CacheEnabled { get; set; } = true;
    private readonly Dictionary<string, (Control Page, long Seq, Dictionary<string, long>? Vers, DateTime At)> _cache = new();
    // 1.136: database mỗi màn hình đã đọc (ReadTrack). Lần đọc chạy nền nên gán cho: màn hình đang dựng, màn hình đang mở,
    // và màn hình vừa mở < 20 s (đang nạp nền). Gán thừa chỉ làm trang dựng lại nhiều hơn — không bao giờ giữ trang cũ sai.
    private readonly Dictionary<string, HashSet<string>> _deps = new();
    private readonly Dictionary<string, DateTime> _shownAt = new();
    private string? _building;
    private string? _preloading;   // 1.181: trang đang nạp sẵn ở khung ẩn
    private DateTime _lastRead;
    internal static TimeSpan DepWindow = TimeSpan.FromSeconds(20);
    private void OnModuleRead(string db)
    {
        lock (_deps)
        {
            var now = DateTime.UtcNow;
            foreach (var (k, set) in _deps)
                if (k == _building || k == _current || (_dung as CuaSoRieng)?.Key == k || k == _preloading || (_shownAt.TryGetValue(k, out var at) && now - at < DepWindow)) set.Add(db);
            _lastRead = now;
        }
    }
    /// <summary>1.388: trang đã dựng xong, đã mở ≥ 20 s (hết thời gian nạp nền) mà không đọc database module nào.</summary>
    private bool ReadsNothing(string key)
    {
        lock (_deps)
            return _deps.TryGetValue(key, out var d) && d.Count == 0 && key != _building
                && _shownAt.TryGetValue(key, out var at) && DateTime.UtcNow - at >= DepWindow;
    }
    private IReadOnlyCollection<string> DepsOf(string key) { lock (_deps) return _deps.TryGetValue(key, out var d) ? d.ToArray() : Array.Empty<string>(); }
    private static Dictionary<string, long>? DbVersions() { try { return App.Services.Modules.DbVersions(); } catch { return null; } }
    /// <summary>Mốc dữ liệu module (tăng mỗi lần có sheet đổi, kể cả nhận từ LAN / Drive) — đổi thì dựng lại màn hình khi mở.</summary>
    private static long DataSeq() { try { return App.Services.Modules.CurrentSeq(); } catch { return -1; } }
    /// <summary>Bỏ các màn hình đã giữ (đổi giao diện / cỡ chữ, đổi quyền…).</summary>
    public void ClearPageCache()
    {
        // 1.476: trang còn phần chưa lưu (có thể ở tab khác) thì giữ — trước đây Làm mới / đổi giao diện là mất, không báo
        foreach (var k in _cache.Where(x => x.Value.Page is not IUnsaved { HasUnsaved: true }).Select(x => x.Key).ToList()) _cache.Remove(k);
        _preHost.Children.Clear();
        lock (_deps) foreach (var k in _deps.Keys.Where(k => !_cache.ContainsKey(k) && !_roi.ContainsKey(k)).ToList()) _deps.Remove(k);
    }
    private void TrimCache()
    {
        while (_cache.Count > CacheMax)   // bỏ màn hình lâu không mở (trang còn phần sửa chưa lưu thì giữ)
        {
            var cand = _cache.Where(x => !_tabKeys.Contains(x.Key) && x.Value.Page is not IUnsaved { HasUnsaved: true }).OrderBy(x => x.Value.At).ToList();
            if (cand.Count == 0) break;
            var old = cand[0];
            _cache.Remove(old.Key); DropPre(old.Value.Page); lock (_deps) _deps.Remove(old.Key);
        }
    }

    // ------------------------------------------------------------------ 1.181: nạp sẵn trang lúc rảnh sau đăng nhập
    // Sau khi đăng nhập, lúc người dùng không thao tác, dựng trước các trang hay mở nhất (đếm theo tài khoản, chưa có thì Nhập liệu /
    // Phiếu xuất kho / Tồn kho An An / Tồn theo vị trí): gắn tạm vào một khung ẩn để trang tự đọc dữ liệu như khi mở, rồi gỡ ra và
    // giữ trong bộ giữ màn hình (1.72 / 1.136). Mở trang đó lần đầu = dùng lại trang đã giữ (nếu dữ liệu nó đọc chưa đổi) → gần như tức thì.
    // Mỗi lần chỉ dựng 1 trang, chỉ khi không có thao tác ≥ 2 giây và không có hộp thoại; settings ui_napsan = "0" để tắt.
    private readonly Panel _preHost = new() { IsVisible = false };
    internal static TimeSpan PreloadStart = TimeSpan.FromSeconds(45);   // 1.287: sau các việc nền đầu tiên (trước 8 s → giao diện đứng khi vừa mở)
    internal static TimeSpan PreloadIdle = TimeSpan.FromSeconds(3);
    internal static TimeSpan PreloadHold = TimeSpan.FromSeconds(5);
    internal const int PreloadMax = 2;   // 1.287: mỗi trang dựng trên luồng giao diện — chỉ 2 trang hay mở nhất
    private static readonly string[] PreloadDefaults = { "m9", "m13", "m1", "m7" };
    private static readonly HashSet<string> PreloadSkip = new(StringComparer.Ordinal) { "lx", "users", "ketnoi", "dongbo", "capnhat", "audit", "napgoc", "trangmau", "troly", "hengio" };
    private DateTime _lastInput = DateTime.UtcNow;
    private bool _closedPre;
    /// <summary>Trang đã nạp sẵn (công cụ chụp kiểm tra).</summary>
    internal readonly List<string> Preloaded = new();
    /// <summary>Trang lấy từ bộ giữ màn hình ở lần mở gần nhất (công cụ chụp kiểm tra).</summary>
    internal bool LastShowReused { get; private set; }
    /// <summary>1.388: lần mở gần nhất dùng lại trang cũ và để trang tự đọc lại dữ liệu tại chỗ (<see cref="IReloadOnShow"/>).</summary>
    internal bool LastShowReloaded { get; private set; }

    private static string UseKey => "ui_mo:" + (App.Services.Session.Username ?? "").ToLowerInvariant();
    private Dictionary<string, int>? _use;
    private Dictionary<string, int> Use()
    {
        if (_use is not null) return _use;
        try { _use = System.Text.Json.JsonSerializer.Deserialize<Dictionary<string, int>>(App.Services.Settings.Get(UseKey, "{}")); } catch { }
        return _use ??= new Dictionary<string, int>(StringComparer.Ordinal);
    }
    private void NoteUse(string key)
    {
        if (PreloadSkip.Contains(key)) return;
        var u = Use();
        u[key] = u.TryGetValue(key, out var n) ? n + 1 : 1;
        if (u.Values.Max() > 10000) foreach (var k in u.Keys.ToList()) u[k] /= 2;   // giữ số nhỏ, vẫn đúng thứ tự
        try { App.Services.Settings.Set(UseKey, System.Text.Json.JsonSerializer.Serialize(u)); } catch { }
    }

    /// <summary>Danh sách trang sẽ nạp sẵn: hay mở nhất trước, rồi trang mặc định; bỏ trang không có quyền / hệ thống.</summary>
    internal List<string> PreloadCandidates()
    {
        var items = _menu.SelectMany(m => m.items).ToDictionary(i => i.Key, StringComparer.Ordinal);
        var keys = Use().Where(x => x.Value > 0).OrderByDescending(x => x.Value).Select(x => x.Key).Concat(PreloadDefaults);
        return keys.Distinct().Where(k => !PreloadSkip.Contains(k) && items.TryGetValue(k, out var it) && Shown(it)).Take(PreloadMax).ToList();
    }

    private void StartPreload()
    {
        void Touch(object? s, RoutedEventArgs e) => _lastInput = DateTime.UtcNow;
        AddHandler(KeyDownEvent, Touch, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerPressedEvent, Touch, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerMovedEvent, Touch, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        AddHandler(PointerWheelChangedEvent, Touch, Avalonia.Interactivity.RoutingStrategies.Tunnel, handledEventsToo: true);
        if (!CacheEnabled) return;
        try { if (App.Services.Settings.Get("ui_napsan", "1") == "0") return; } catch { }
        if (!EnsurePreHost()) return;
        Closed += (_, _) => _closedPre = true;
        _ = PreloadLoopAsync();
    }
    /// <summary>Công cụ chụp: chạy vòng nạp sẵn (khi CacheEnabled bật sau lúc dựng cửa sổ).</summary>
    internal Task RunPreloadLoop() => EnsurePreHost() ? PreloadLoopAsync() : Task.CompletedTask;
    private bool EnsurePreHost()
    {
        if (_preHost.Parent is not null) return true;
        if ((Content is LayoutTransformControl { Child: var ch } ? ch : Content) is not DockPanel root) return false;
        DockPanel.SetDock(_preHost, Dock.Bottom); root.Children.Insert(0, _preHost);
        Ui.PreloadBlock = PreloadBlocked;
        Closed += (_, _) => { if (Ui.PreloadBlock == PreloadBlocked) Ui.PreloadBlock = null; };
        return true;
    }

    private bool Idle()
    {
        var now = DateTime.UtcNow;
        if (now - _lastInput < PreloadIdle || OwnedWindows.Count > 0) return false;
        lock (_deps) if (_shownAt.TryGetValue(_current, out var at) && now - at < PreloadIdle) return false;
        return true;
    }

    private async Task PreloadLoopAsync()
    {
        try
        {
            await Task.Delay(PreloadStart);
            foreach (var key in PreloadCandidates())
            {
                while (!_closedPre && !Idle()) await Task.Delay(500);
                if (_closedPre) return;
                var page = PreloadOne(key);
                if (page is null) continue;
                // trang tự đọc dữ liệu (nền) lúc gắn: chờ ít nhất PreloadHold rồi tới khi 1,5 giây không còn lần đọc nào (tối đa 20 giây)
                // — mọi lần đọc trong lúc này ghi vào database của trang (không ghi cho trang nạp sẵn trước đó)
                var t0 = DateTime.UtcNow;
                await Task.Delay(PreloadHold);
                while (!_closedPre && DateTime.UtcNow - t0 < DepWindow) { DateTime lr; lock (_deps) lr = _lastRead; if (DateTime.UtcNow - lr >= TimeSpan.FromSeconds(1.5)) break; await Task.Delay(300); }
                lock (_deps) _preloading = null;
                DropPre(page);
            }
        }
        catch (Exception ex) { try { Ui.Describe(ex); } catch { } }   // ghi logs/loi.log, không báo người dùng
    }

    /// <summary>Dựng 1 trang và gắn vào khung ẩn (trang tự nạp dữ liệu như khi mở). Trả null nếu bỏ qua.</summary>
    internal Control? PreloadOne(string key)
    {
        if (!CacheEnabled || key == _current || _roi.ContainsKey(key) || _cache.ContainsKey(key) || !EnsurePreHost()) return null;
        var item = _menu.SelectMany(m => m.items).FirstOrDefault(i => i.Key == key);
        if (item is null || !Allowed(item)) return null;
        var seq = DataSeq();
        var vers = DbVersions();
        Control page;
        lock (_deps) { _deps[key] = new HashSet<string>(StringComparer.Ordinal); _building = key; }
        using var pmeasure = KhoLanh.Core.TroLy.Perf.Measure("Nạp sẵn trang " + key);
        try { page = item.Create(); }
        catch { lock (_deps) _deps.Remove(key); return null; }
        finally { lock (_deps) _building = null; }
        if (page is IKeepFresh) { lock (_deps) _deps.Remove(key); return null; }
        _cache[key] = (page, seq, vers, DateTime.Now);
        lock (_deps) { _shownAt.Remove(key); _preloading = key; }   // lần đọc nền của trang (tới khi gỡ khỏi khung ẩn) ghi vào database của nó
        TrimCache();
        if (!_cache.ContainsKey(key)) return null;
        _preHost.Children.Add(page);
        Preloaded.Add(key);
        return page;
    }

    /// <summary>Hộp thoại từ trang đang nạp ngầm (lỗi lúc nạp…): không hiện, bỏ trang khỏi bộ giữ để lần mở thật dựng lại.</summary>
    private bool PreloadBlocked(Visual v)
    {
        Control? page = null;
        for (var e = v as StyledElement; e is not null; e = e.Parent)
            if (ReferenceEquals(e.Parent, _preHost)) { page = e as Control; break; }
        if (page is null) return false;
        var key = _cache.FirstOrDefault(x => ReferenceEquals(x.Value.Page, page)).Key;
        if (key is not null) { _cache.Remove(key); lock (_deps) _deps.Remove(key); }
        PreloadDropped.Add(key ?? "?");
        Avalonia.Threading.Dispatcher.UIThread.Post(() => DropPre(page));
        return true;
    }
    /// <summary>Trang nạp sẵn bị bỏ vì muốn hiện hộp thoại (công cụ chụp kiểm tra).</summary>
    internal readonly List<string> PreloadDropped = new();
    internal void DropPre(Control page) { if (ReferenceEquals(page.Parent, _preHost)) _preHost.Children.Remove(page); }
    /// <summary>Công cụ chụp: trang đang nạp sẵn đã đọc xong → thôi ghi lần đọc cho nó.</summary>
    internal void EndPreload() { lock (_deps) _preloading = null; }

    /// <summary>1.234: mục «Kiểm tra cập nhật phần mềm…» ở menu tài khoản — MỌI vai trò dùng được (không cần quyền Cài đặt máy). Báo rõ lý do khi không cập nhật được.</summary>
    private async void OnCheckUpdateMenu(object? sender, RoutedEventArgs e)
    {
        if (!OperatingSystem.IsWindows() || AppUpdater.ExePath is null) { await Ui.Message(this, "Chỉ cập nhật được khi chạy KhoLanh.exe trên Windows."); return; }
        if (AppUpdater.StagedVersion is not null) { OnUpdateClick(sender, e); return; }   // đã tải sẵn → hỏi + áp dụng như nút «Cập nhật»
        // 1.255: không chặn khi máy chưa có mã GitHub — kho phát hành công khai đọc được không cần mã; kho riêng tư thì hỏi GitHub sẽ báo rõ cần mã
        if (AppUpdater.Busy) { await Ui.Message(this, "Đang tải bản mới ở nền — khi xong nút «Cập nhật» màu xanh sẽ hiện trên thanh menu."); return; }
        Version? v = null;
        if (!await Ui.RunAsync(this, async () => v = await AppUpdater.CheckAndStageAsync(quiet: false)))   // lỗi mạng / thư mục không ghi được… hiện hộp báo tiếng Việt
        {
            if (!App.Services.Updates.HasToken) await Ui.Message(this, "Nếu báo cần mã truy cập GitHub: nhờ tài khoản Quản trị đăng nhập 1 lần trên máy này (máy tự nhận mã), rồi bấm lại.");
            return;
        }
        if (v is null) { await Ui.Message(this, $"Đang dùng bản mới nhất ({UpdateService.Current})."); return; }
        if (await Ui.Confirm(this, $"Đã tải xong bản {v}. Cập nhật ngay (phần mềm tự mở lại, dữ liệu giữ nguyên)?\n\nNhớ lưu việc đang làm dở trước.", "Cập nhật phần mềm", "Cập nhật ngay") && await HoiChuaLuuAsync(null, "Cập nhật"))
            if (await Ui.Run(this, () => { if (!AppUpdater.ApplyAndRestart()) throw new KhoLanh.Core.Services.BusinessException("Không áp dụng được bản mới — thử lại sau khi mở lại phần mềm."); }))
                AppUpdater.ExitForUpdate();
    }

    private async void OnChangePassword(object? sender, RoutedEventArgs e)
    {
        var oldPw = await Ui.Prompt(this, "Mật khẩu hiện tại:", "Đổi mật khẩu", password: true);
        if (oldPw is null) return;
        var newPw = await Ui.Prompt(this, "Mật khẩu mới (ít nhất 6 ký tự):", "Đổi mật khẩu", password: true);
        if (newPw is null) return;
        var again = await Ui.Prompt(this, "Nhập lại mật khẩu mới:", "Đổi mật khẩu", password: true);
        if (again is null) return;
        if (again != newPw) { await Ui.Message(this, "Hai lần nhập mật khẩu mới không khớp."); return; }
        if (await Ui.Run(this, () => App.Services.Auth.ChangeOwnPassword(oldPw, newPw)))
            await Ui.Message(this, "Đã đổi mật khẩu.");
    }

    /// <summary>Nút "Hướng dẫn": hiện các ghi chú đã thu gọn của trang đang mở (<see cref="Controls.HintTrim"/>).</summary>
    private void OnHelpClick(object? sender, Avalonia.Interactivity.RoutedEventArgs e) => ShowHelp();
    internal Flyout ShowHelp()
    {
        var hints = PageHost.Content is Avalonia.Visual v ? Controls.HintTrim.Collect(v) : new List<string>();
        hints.InsertRange(0, _liftHints);
        if (PageHost.Content is IPage { Subtitle: { Length: > 0 } sub }) hints.Insert(0, sub);
        var fl = new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = Controls.HintTrim.Panel(hints) };
        fl.ShowAt(HelpButton);
        return fl;
    }

    private Views.TimNhanhWindow? _search;
    /// <summary>Tìm nhanh toàn app (Ctrl + K).</summary>
    public Views.TimNhanhWindow OpenSearch(string text = "")
    {
        if (_search is { } open) { open.Activate(); return open; }
        var mods = _menu.SelectMany(m => m.items.Where(Allowed).Select(i => new Views.TimNhanhWindow.ModuleLink(i.Key, LabelOf(i), GroupOfKey(i.Key, m.group)))).ToList();
        var w = _search = new Views.TimNhanhWindow(mods, Navigate, text, (k, c) => Show(k, c));
        w.Closed += (_, _) => _search = null;
        Ui.ApplyZoom(w);
        w.Show(this);
        return w;
    }

    // 1.415: ngữ cảnh cho «Giao diện đứng» trong cham.log — trang nào, vừa mở / giữ sẵn, bao lâu trước; đang nạp sẵn trang nào
    private (string Key, DateTime At, bool Reused) _lastShow = ("", DateTime.MinValue, false);
    private string StallContext()
    {
        var s = _lastShow; var pre = _preloading;
        var t = s.Key.Length == 0 ? "chưa mở trang" : $"trang {s.Key} ({(s.Reused ? "giữ sẵn" : "dựng mới")}, {(DateTime.UtcNow - s.At).TotalSeconds:0} s trước)";
        return pre is null ? t : t + $" · đang nạp sẵn {pre}";
    }

    private readonly LayoutTransformControl _zoom;
    private void ApplyZoom()
    {
        _zoom.LayoutTransform = Math.Abs(AppTheme.Scale - 1) < 0.001 ? null : new Avalonia.Media.ScaleTransform(AppTheme.Scale, AppTheme.Scale);
        foreach (var w in _roi.Values) w.ApplyZoom();   // 1.483
    }

    /// <summary>Giao diện Sáng dịu / Tối + cỡ chữ 90–130 % — lưu theo tài khoản trên máy này, áp dụng ngay.</summary>
    /// <summary>Hộp "Giao diện & cỡ chữ" đang / vừa mở (công cụ chụp màn hình kiểm tra).</summary>
    internal Window? ThemeWindow;
    internal void OpenThemeForTest() => OnThemeSettings(null, new RoutedEventArgs());

    private async void OnThemeSettings(object? sender, RoutedEventArgs e)
    {
        var mode0 = AppTheme.Current; var scale0 = AppTheme.Scale; var dens0 = AppTheme.Density; var nav0 = AppTheme.NavMode; var anim0 = Motion.Enabled;
        var anim = new CheckBox { Content = "Hiệu ứng mờ dần khi đổi trang / tab / mở hộp thoại", IsChecked = anim0 };
        anim.IsCheckedChanged += (_, _) => Motion.Enabled = anim.IsChecked == true;
        var dens = new ComboBox { ItemsSource = AppTheme.Densities.Select(x => x.Label).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(AppTheme.Densities, x => x.Key == dens0)), MinWidth = 220 };
        var nav = new ComboBox { ItemsSource = AppTheme.NavModes.Select(x => x.Label).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(AppTheme.NavModes, x => x.Key == nav0)), MinWidth = 220 };   // 1.537
        nav.SelectionChanged += (_, _) => { AppTheme.SetNavMode(AppTheme.NavModes[Math.Max(0, nav.SelectedIndex)].Key); DoiKieuMenu(); };
        var light = new RadioButton { Content = "Sáng dịu — nền xám lạnh nhạt, đỡ chói", GroupName = "th", IsChecked = mode0 == AppTheme.Mode.Light };
        var dark = new RadioButton { Content = "Tối — nền xám đen", GroupName = "th", IsChecked = mode0 == AppTheme.Mode.Dark };
        var scales = new[] { 0.9, 1.0, 1.1, 1.2, 1.3 };
        var size = new ComboBox { ItemsSource = scales.Select(x => $"{x * 100:0} %" + (x == 1.0 ? " (chuẩn)" : "")).ToList(), SelectedIndex = Math.Max(0, Array.FindIndex(scales, x => Math.Abs(x - scale0) < 0.001)), MinWidth = 160 };
        // 1.74: chế độ lấy từ nút VỪA được chọn. Trước đây chỉ nghe nút Sáng rồi đọc dark.IsChecked — lúc nút Sáng vừa bật,
        // nút Tối chưa kịp tắt (nhóm RadioButton tắt nút kia SAU sự kiện) → áp lại Tối: chuyển Tối → Sáng không được.
        var pick = mode0;
        void Preview() { AppTheme.SetDensity(AppTheme.Densities[Math.Max(0, dens.SelectedIndex)].Key); AppTheme.Apply(pick, scales[Math.Max(0, size.SelectedIndex)]); ApplyZoom(); TitleBar.Apply(this); }
        light.IsCheckedChanged += (_, _) => { if (light.IsChecked == true) { pick = AppTheme.Mode.Light; Preview(); } };
        dark.IsCheckedChanged += (_, _) => { if (dark.IsChecked == true) { pick = AppTheme.Mode.Dark; Preview(); } };
        size.SelectionChanged += (_, _) => Preview(); dens.SelectionChanged += (_, _) => Preview();
        var ok = new Button { Content = "Lưu", Classes = { "primary" }, IsDefault = true }; var cancel = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = "Bộ màu", FontWeight = Avalonia.Media.FontWeight.SemiBold }); body.Children.Add(light); body.Children.Add(dark);
        body.Children.Add(new TextBlock { Text = "Cỡ chữ (thu phóng toàn bộ màn hình)", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 6, 0, 0) }); body.Children.Add(size);
        body.Children.Add(new TextBlock { Text = "Lưu riêng cho tài khoản này trên máy này. Phím tắt: Ctrl + / Ctrl − / Ctrl 0.", Classes = { "muted" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "Mật độ bảng (chiều cao dòng)", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 6, 0, 0) });
        body.Children.Add(dens);
        body.Children.Add(new TextBlock { Text = "Menu chính", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 6, 0, 0) });
        body.Children.Add(nav);
        body.Children.Add(new TextBlock { Text = "«Dọc, rộng» hợp màn hình lớn; cửa sổ hẹp thì tự thu về «Dọc, gọn».", Classes = { "muted" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        body.Children.Add(new TextBlock { Text = "Hiệu ứng", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Avalonia.Thickness(0, 6, 0, 0) });
        body.Children.Add(anim);
        body.Children.Add(Ui.Buttons(cancel, ok));
        var w = Ui.Dialog("Giao diện & cỡ chữ", body, 400); var saved = false;
        ThemeWindow = w;
        ok.Click += (_, _) => { saved = true; w.Close(); }; cancel.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!saved) { AppTheme.SetDensity(dens0); AppTheme.Apply(mode0, scale0); ApplyZoom(); Motion.Enabled = anim0; AppTheme.SetNavMode(nav0); DoiKieuMenu(); }
        else AppTheme.SaveFor(App.Services.Session.Username);
        ReloadPage();
    }

    private bool _refreshing;
    /// <summary>1.139: nút Làm mới — tải lại danh sách dùng chung (tài khoản), thử nối lại máy chủ, bỏ trang giữ sẵn rồi dựng lại trang đang mở bằng dữ liệu mới.</summary>
    private void OnSearchClick(object? sender, RoutedEventArgs e) => OpenSearch();

    private async void OnRefreshClick(object? sender, RoutedEventArgs e)
    {
        if (_refreshing) return;
        _refreshing = true; RefreshButton.IsEnabled = false;
        try
        {
            try { App.Services.Lan.RetryNow(); } catch { }
            try { if (App.Services.Accounts.Enabled) await App.Services.Accounts.PullAsync(TimeSpan.FromSeconds(8)); } catch { }
            if (!await HoiChuaLuuAsync(_current, "Làm mới")) return;   // 1.476
            BoTrang(_current);
            ClearPageCache();
            if (_current.Length > 0) Show(_current, null);
        }
        finally { _refreshing = false; RefreshButton.IsEnabled = true; }
    }

    /// <summary>Dựng lại màn hình đang mở (để các ô vẽ tay lấy màu mới).</summary>
    private void ReloadPage()
    {
        ClearPageCache();
        _nenShow = true;
        try { if (_current.Length > 0 && PageHost.Content is Control) Show(_current, null); } finally { _nenShow = false; }
        foreach (var w in _roi.Values.Where(w => w.Trang is not IUnsaved { HasUnsaved: true }).ToList()) DungLai(w);   // 1.483
    }

    // 1.326: «Màn hình kho» — chữ lớn + bảng thoáng cho màn hình gắn tường / đứng xa; nhớ theo MÁY (không theo tài khoản).
    // Không ghi đè cỡ chữ / mật độ riêng của tài khoản: tắt chế độ thì nạp lại đúng lựa chọn đã lưu.
    public const string KhoModeKey = "ui_che_do_kho";
    public const double KhoScale = 1.3;
    private bool _khoMode;
    public bool KhoMode => _khoMode;
    private void OnKhoMode(object? sender, RoutedEventArgs e) => SetKhoMode(!_khoMode);
    private void SetKhoMode(bool on, bool save = true)
    {
        _khoMode = on;
        if (on) { AppTheme.SetDensity("thoang"); AppTheme.Apply(AppTheme.Current, KhoScale); }
        else AppTheme.LoadFor(App.Services.Session.Username);
        ApplyZoom(); TitleBar.Apply(this);
        if (save) { try { App.Services.Settings.Set(KhoModeKey, on ? "1" : "0"); } catch { } ReloadPage(); }
        PaintKhoMode();
    }
    private void PaintKhoMode()
    {
        ToolTip.SetTip(KhoModeButton, _khoMode ? "Màn hình kho: ĐANG BẬT (F10 để tắt)" : "Màn hình kho: chữ lớn, bảng thoáng (F10)");
        KhoModeButton.Background = _khoMode ? AppTheme.Brush("#E6F0FC") : null;
    }

    private void Zoom(double delta)
    {
        if (_khoMode) return;   // đang ở Màn hình kho: cỡ chữ cố định, tắt chế độ trước khi chỉnh
        var sc = delta == 0 ? 1.0 : AppTheme.Scale + delta;
        AppTheme.Apply(AppTheme.Current, sc); ApplyZoom(); AppTheme.SaveFor(App.Services.Session.Username);
    }

    private async void OnBootSettings(object? sender, RoutedEventArgs e) => await BootSettings.ShowDialog(this);

    private async void OnLogout(object? sender, RoutedEventArgs e) { if (await HoiChuaLuuAsync(null, "Đăng xuất")) Logout(); }   // 1.476

    public void Logout()
    {
        IsLoggingOut = true;
        App.Services.Auth.Logout();
        LoggedOut?.Invoke();
    }

    /// <summary>Cửa sổ chính đang chứa control — kể cả khi control nằm ở cửa sổ riêng của module (1.483).</summary>
    public static MainWindow? Of(Control c) => TopLevel.GetTopLevel(c) switch { MainWindow m => m, CuaSoRieng r => r.Main, _ => null };
}
