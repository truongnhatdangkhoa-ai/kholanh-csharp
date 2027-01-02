using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Models;

namespace KhoLanh.App.Views;

/// <summary>
/// Hệ thống › Tài khoản. 1.437 (người dùng chọn hướng B trong 3 mẫu): MỘT màn hình — bên trái danh sách tài khoản (tìm, nhóm theo
/// vai trò), bên phải chi tiết tài khoản đang chọn với 3 tab con: Thông tin · Quyền trên máy tính · Quyền điện thoại
/// (thay cho 3 tab cũ Danh sách tài khoản / Thông tin &amp; phân quyền / Điện thoại phải chuyển qua lại).
/// 1.523 (người dùng duyệt mẫu 31/12/2026): quyền máy tính mỗi màn hình 3 nút Tắt · View · Full, «Chi tiết» để tắt riêng từng việc; mục khác mặc định vai trò có chấm vàng.
/// Không còn công tắc «quyền riêng»: đổi khác mặc định vai trò là thành quyền riêng, giống mặc định thì lưu theo vai trò.
/// </summary>
public partial class UsersView : UserControl, IPage, IUnsaved
{
    public string Title => "Tài khoản";
    public string Subtitle => App.Services.Accounts.Enabled ? "Dùng chung cho mọi máy qua Google Sheet." : "Quyền mới có hiệu lực từ lần đăng nhập sau.";
    public bool HasUnsaved => _dirty || InfoChanged || _pDirty;

    /// <summary>
    /// Ô chữ ở tab Thông tin khác giá trị đã lưu? (So trực tiếp thay vì bắt TextChanged — sự kiện đó có thể đến sau khi nạp xong
    /// nên sẽ báo "chưa lưu" nhầm.)
    /// </summary>
    private bool InfoChanged => _editing.Id == 0
        ? new[] { _userBox.Text, _nameBox.Text, _googleBox.Text, _passBox.Text }.Any(t => !string.IsNullOrWhiteSpace(t))
        : (_nameBox.Text ?? "") != _editing.FullName || (_googleBox.Text ?? "").Trim() != (_editing.GoogleEmail ?? "").Trim();

    private User _editing = new();
    private List<User> _users = new();
    private bool _loading, _dirty;
    private string _role = Roles.Staff;

    // ── bên trái ──
    private readonly TextBox _search = new() { PlaceholderText = "Tìm tài khoản…", Height = 32, VerticalContentAlignment = VerticalAlignment.Center };
    private readonly StackPanel _listPanel = new() { Spacing = 2 };
    private readonly TextBlock _countText = new() { Classes = { "muted" }, FontSize = 12, Tag = "keep" };
    /// <summary>Nút của từng tài khoản trong danh sách (công cụ chụp màn hình kiểm tra).</summary>
    internal readonly Dictionary<string, Button> ListButtons = new();

    // ── đầu khung chi tiết ──
    private readonly ContentControl _hAvatar = new() { VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hName = new() { FontSize = 17, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly StackPanel _hPills = new() { Orientation = Orientation.Horizontal, Spacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _hSub = new() { Classes = { "muted" }, FontSize = 12.5, Tag = "keep" };
    private readonly Button _resetBtn = Icon.Button("Đặt lại mật khẩu", "refresh");
    private readonly Button _lockBtn = Icon.Button("Khóa", "lock", "danger");
    internal readonly Button SaveButton = Icon.Button("Lưu", "save", "primary");
    internal readonly TabControl DetailTabs = new();

    // ── tab Thông tin ──
    private readonly TextBox _userBox = new();
    private readonly TextBox _nameBox = new();
    private readonly TextBox _googleBox = new() { PlaceholderText = "ten@gmail.com" };
    private readonly TextBox _passBox = new() { PasswordChar = '•' };
    private readonly StackPanel _passPanel = new() { Spacing = 4 };
    private readonly Dictionary<string, ToggleButton> _roleBtns = new();

    // ── tab Quyền trên máy tính ──
    private readonly TextBlock _permHint = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, Tag = "keep" };
    private readonly Button _defaultBtn = Icon.Button("Về mặc định vai trò", "undo");
    internal readonly TextBox PermSearch = new() { PlaceholderText = "Tìm màn hình…", Width = 190, Height = 30, VerticalContentAlignment = VerticalAlignment.Center };
    internal readonly Dictionary<string, LevelPicker> Pickers = new();
    /// <summary>Việc tắt riêng («m7.nap», «m7.file») → nút Tắt / Full trong «Chi tiết».</summary>
    internal readonly Dictionary<string, LevelPicker> Viecs = new();
    /// <summary>Nút «Chi tiết» của từng màn hình (mở / thu các việc).</summary>
    internal readonly Dictionary<string, Button> MoreButtons = new();
    private readonly Dictionary<string, MucQuyen> _muc = new();
    private readonly Dictionary<string, Control> _chiTiet = new(), _diffDots = new(), _hang = new();
    private readonly List<(Border Card, List<string> Keys)> _nhom = new();
    private readonly List<Border> _permCards = new();
    private readonly StackPanel _col1 = new() { Spacing = 12 }, _col2 = new() { Spacing = 12 };
    private readonly Grid _permCols = new() { ColumnDefinitions = new ColumnDefinitions("*,14,*") };
    private readonly List<LevelPicker> _caNhom = new();
    private bool _twoCols = true;

    public UsersView()
    {
        var root = new DockPanel();
        var left = BuildLeft();
        DockPanel.SetDock(left, Dock.Left);
        root.Children.Add(left);
        root.Children.Add(BuildRight());
        Content = root;

        // 1.110: tài khoản có quyền "Tạo / sửa tài khoản" (không phải Quản trị) không chọn được vai trò Quản trị.
        if (!Roles.IsAdmin(App.Services.Session.Role))
        {
            _roleBtns[Roles.Admin].IsEnabled = false;
            _googleBox.IsReadOnly = true; ToolTip.SetTip(_googleBox, "Chỉ Quản trị gán được email Google");   // 1.482
        }
        Load();
        Edit(_users.FirstOrDefault() ?? new User());
        if (App.Services.Accounts.Enabled) _ = Refresh();
    }

    // ───────────────────────── bên trái: danh sách ─────────────────────────

    private Control BuildLeft()
    {
        var add = new Button { Content = Icon.Make("plus", 17), Classes = { "primary" }, Width = 34, Height = 32, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center };
        ToolTip.SetTip(add, "Tài khoản mới");
        add.Click += async (_, _) => { if (await ConfirmLeave()) { Edit(new User()); DetailTabs.SelectedIndex = 0; _userBox.Focus(); } };
        _search.TextChanged += (_, _) => PaintList();
        var top = new Grid { ColumnDefinitions = new ColumnDefinitions("*,8,Auto") };
        top.Children.Add(_search);
        Grid.SetColumn(add, 2); top.Children.Add(add);
        var head = new StackPanel { Spacing = 8, Margin = new Thickness(10, 12, 10, 6) };
        head.Children.Add(top);
        head.Children.Add(new Border { Padding = new Thickness(2, 0), Child = _countText });
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(8, 0, 8, 12), Child = _listPanel }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        return new Border
        {
            Width = 290, Background = AppTheme.Card, BorderBrush = AppTheme.Brush("#E3E8EF"), BorderThickness = new Thickness(0, 0, 1, 0), Child = dock,
        };
    }

    private void PaintList()
    {
        _listPanel.Children.Clear(); ListButtons.Clear();
        var q = (_search.Text ?? "").Trim().ToLowerInvariant();
        foreach (var role in new[] { Roles.Admin, Roles.Manager, Roles.Staff })
        {
            var group = _users.Where(u => u.Role == role && (q.Length == 0 || u.Username.ToLowerInvariant().Contains(q) || u.FullName.ToLowerInvariant().Contains(q))).ToList();
            if (group.Count == 0) continue;
            var gh = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(10, 10, 10, 4) };
            gh.Children.Add(new TextBlock { Text = Roles.Label(role).ToUpper(), FontSize = 11.5, FontWeight = FontWeight.Bold, Foreground = AppTheme.Muted, Tag = "keep" });
            var n = new TextBlock { Text = group.Count.ToString(), FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = AppTheme.Muted, Tag = "keep" };
            Grid.SetColumn(n, 1); gh.Children.Add(n);
            _listPanel.Children.Add(gh);
            foreach (var u in group) _listPanel.Children.Add(ListItem(u));
        }
        if (_listPanel.Children.Count == 0)
            _listPanel.Children.Add(new TextBlock { Text = "Không có tài khoản nào khớp.", Classes = { "muted" }, Margin = new Thickness(10, 12), Tag = "keep" });
    }

    private Button ListItem(User u)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto"), ColumnSpacing = 10 };
        g.Children.Add(RoleBadge.Avatar(u.Role, 30));
        var names = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Spacing = 1 };
        names.Children.Add(new TextBlock { Text = u.FullName.Length > 0 ? u.FullName : u.Username, FontWeight = FontWeight.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
        names.Children.Add(new TextBlock { Text = "@" + u.Username, FontSize = 12, Foreground = AppTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "keep" });
        Grid.SetColumn(names, 1); g.Children.Add(names);
        if (QuyenRieng(u))
        {
            var tag = Pill("quyền riêng", "warn", 11);
            ToolTip.SetTip(tag, $"Quyền chỉnh riêng cho người này, khác mặc định của vai trò {Roles.Label(u.Role)}");
            Grid.SetColumn(tag, 2); g.Children.Add(tag);
        }
        var dot = new Border { Width = 8, Height = 8, CornerRadius = new CornerRadius(4), VerticalAlignment = VerticalAlignment.Center, Background = AppTheme.Brush(u.IsActive ? "#1E7B4A" : "#B42318") };
        ToolTip.SetTip(dot, u.StatusLabel);
        Grid.SetColumn(dot, 3); g.Children.Add(dot);
        var b = new Button { Content = g, Classes = { "uitem" } };
        if (u.Id == _editing.Id && u.Id != 0) b.Classes.Add("sel");
        b.Click += async (_, _) => { if (u.Id != _editing.Id && await ConfirmLeave()) Edit(u); };
        ListButtons[u.Username] = b;
        return b;
    }

    /// <summary>Quyền đang có hiệu lực khác mặc định của vai trò?</summary>
    private static bool QuyenRieng(User u)
    {
        if (u.Role == Roles.Admin || u.Permissions.Length == 0) return false;
        var a = Perm.Effective(u); var d = Perm.Defaults(u.Role);
        return Perm.Items.Any(i => !i.LaViec && !MucQuyen.Doc(i, a).Giong(MucQuyen.Doc(i, d)));
    }

    private static Border Pill(string text, string kind, double size = 11.5) =>
        new() { Classes = { "pill", kind }, Child = new TextBlock { Text = text, FontSize = size, Tag = "keep" }, VerticalAlignment = VerticalAlignment.Center };

    // ───────────────────────── bên phải: chi tiết ─────────────────────────

    private Control BuildRight()
    {
        var names = new StackPanel { Spacing = 4, VerticalAlignment = VerticalAlignment.Center };
        var line1 = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        line1.Children.Add(_hName); line1.Children.Add(_hPills);
        names.Children.Add(line1); names.Children.Add(_hSub);
        var actions = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        actions.Children.Add(_resetBtn); actions.Children.Add(_lockBtn); actions.Children.Add(SaveButton);
        _resetBtn.Click += OnReset; _lockBtn.Click += OnLock; SaveButton.Click += OnSave;
        var headGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 14 };
        headGrid.Children.Add(_hAvatar);
        Grid.SetColumn(names, 1); headGrid.Children.Add(names);
        Grid.SetColumn(actions, 2); headGrid.Children.Add(actions);

        DetailTabs.Items.Add(new TabItem { Header = Icon.Label("Thông tin", "user"), Content = BuildInfoTab() });
        DetailTabs.Items.Add(new TabItem { Header = Icon.Label("Quyền trên máy tính", "network"), Content = BuildPermTab() });
        DetailTabs.Items.Add(new TabItem { Header = Icon.Label("Quyền điện thoại", "phone"), Content = BuildPhoneTab() });
        // 1.172: SelectionChanged nổi bọt từ control con — chỉ nhận khi đổi chính tab này.
        DetailTabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, DetailTabs)) SaveButton.IsVisible = DetailTabs.SelectedIndex != 2; };

        var head = new Border
        {
            Background = AppTheme.Card, BorderBrush = AppTheme.Brush("#E3E8EF"), BorderThickness = new Thickness(0, 0, 0, 1),
            Padding = new Thickness(20, 14, 20, 12), Child = headGrid,
        };
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top);
        dock.Children.Add(head);
        dock.Children.Add(new Border { Padding = new Thickness(12, 6, 12, 0), Child = DetailTabs });
        return dock;
    }

    private void PaintHeader()
    {
        var u = _editing; var isNew = u.Id == 0;
        _hAvatar.Content = RoleBadge.Avatar(_role, 44);
        _hName.Text = isNew ? "Tài khoản mới" : (u.FullName.Length > 0 ? u.FullName : u.Username);
        _hPills.Children.Clear();
        _hPills.Children.Add(RoleBadge.Pill(_role));
        if (!isNew)
        {
            _hPills.Children.Add(Pill(u.IsActive ? "Đang dùng" : "Đã khóa", u.IsActive ? "ok" : "bad"));
            if (QuyenRieng(u)) _hPills.Children.Add(Pill("Quyền riêng", "warn"));
        }
        _hSub.Text = isNew ? "Điền thông tin, chọn quyền rồi bấm Lưu."
            : $"@{u.Username} · Email Google: {(string.IsNullOrWhiteSpace(u.GoogleEmail) ? "chưa gán" : u.GoogleEmail)}";
        _resetBtn.IsVisible = !isNew;
        var self = u.Id == App.Services.Session.CurrentUser?.Id;
        _lockBtn.IsVisible = !isNew && !self;
        _lockBtn.Content = Icon.Label(u.IsActive ? "Khóa" : "Mở khóa", u.IsActive ? "lock" : "ok");
        _lockBtn.Classes.Set("danger", u.IsActive);
        if (DetailTabs.Items.Count > 2 && DetailTabs.Items[2] is TabItem phone)
        {
            phone.IsEnabled = !isNew;
            if (isNew && DetailTabs.SelectedIndex == 2) DetailTabs.SelectedIndex = 0;
        }
    }

    // ───────────────────────── tab Thông tin ─────────────────────────

    private Control BuildInfoTab()
    {
        StackPanel Field(string label, Control box, string? tip = null)
        {
            var p = new StackPanel { Spacing = 4 };
            p.Children.Add(new TextBlock { Text = label, Classes = { "label" } });
            p.Children.Add(box);
            if (tip is not null) p.Children.Add(new TextBlock { Text = tip, Classes = { "muted" }, FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Tag = "keep" });
            return p;
        }
        var seg = new StackPanel { Orientation = Orientation.Horizontal };
        foreach (var r in new[] { Roles.Staff, Roles.Manager, Roles.Admin })
        {
            var t = new ToggleButton { Content = Roles.Label(r), Classes = { "segitem" }, MinWidth = 104, HorizontalContentAlignment = HorizontalAlignment.Center };
            t.Click += (_, _) => SetRole(r);
            _roleBtns[r] = t; seg.Children.Add(t);
        }
        _passPanel.Children.Add(new TextBlock { Text = "Mật khẩu * (ít nhất 6 ký tự)", Classes = { "label" } });
        _passPanel.Children.Add(_passBox);
        _nameBox.TextChanged += (_, _) => { if (!_loading && _editing.Id != 0) _hName.Text = (_nameBox.Text ?? "").Length > 0 ? _nameBox.Text : _editing.Username; };

        var form = new StackPanel { Spacing = 14, MaxWidth = 560, HorizontalAlignment = HorizontalAlignment.Left };
        form.Children.Add(new TextBlock { Text = "Thông tin tài khoản", Classes = { "section" } });
        var row = new Grid { ColumnDefinitions = new ColumnDefinitions("*,14,*") };
        row.Children.Add(Field("Tên đăng nhập *", _userBox));
        var nf = Field("Họ tên", _nameBox); Grid.SetColumn(nf, 2); row.Children.Add(nf);
        form.Children.Add(row);
        form.Children.Add(Field("Vai trò", new Border { Classes = { "seg" }, Height = 32, HorizontalAlignment = HorizontalAlignment.Left, Child = seg },
            "Quản trị luôn có toàn quyền. Nhân viên và Quản lý dùng quyền mặc định của vai trò, hoặc quyền chỉnh riêng ở tab Quyền trên máy tính."));
        form.Children.Add(Field("Email Google", _googleBox, "Gmail đưa lên Google Sheet chung và app điện thoại. Để trống nếu không dùng."));
        form.Children.Add(_passPanel);
        foreach (var r in _roleBtns.Values) r.Height = 30;
        return new ScrollViewer { Content = new Border { Classes = { "card" }, Margin = new Thickness(0, 10, 0, 12), Padding = new Thickness(20, 16), Child = form, VerticalAlignment = VerticalAlignment.Top } };
    }

    private void SetRole(string role)
    {
        foreach (var (k, t) in _roleBtns) t.IsChecked = k == role;
        if (_loading || role == _role) return;
        _role = role;
        MarkDirty(); PaintHeader(); ShowPerms();
    }

    // ───────────────────────── tab Quyền trên máy tính ─────────────────────────

    private Control BuildPermTab()
    {
        _defaultBtn.Classes.Add("ghost");
        _defaultBtn.Click += (_, _) => { GanMuc(Perm.Defaults(_role)); MarkDirty(); };
        TextBlock Chu(string dam, string mau, string moTa) => new()
        {
            FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Tag = "keep",
            Inlines = new Avalonia.Controls.Documents.InlineCollection { new Avalonia.Controls.Documents.Run(dam) { FontWeight = FontWeight.Bold, Foreground = AppTheme.Brush(mau) }, new Avalonia.Controls.Documents.Run(" " + moTa) },
        };
        var chuThich = new WrapPanel { ItemSpacing = 20, LineSpacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { Chu("Tắt", "#5D6B78", "không thấy màn hình"), Chu("View", "#1F6FD6", "chỉ xem, có xuất file"), Chu("Full", "#1E7B4A", "làm được mọi việc") } };
        var dong1 = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12 };
        dong1.Children.Add(chuThich); Grid.SetColumn(PermSearch, 1); dong1.Children.Add(PermSearch);
        var dong2 = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), ColumnSpacing = 12, MinHeight = 30 };
        dong2.Children.Add(_permHint); Grid.SetColumn(_defaultBtn, 1); dong2.Children.Add(_defaultBtn);
        PermSearch.TextChanged += (_, _) => LocManHinh();

        // 1.482: quyền nhạy cảm chỉ Quản trị thấy (người khác lưu thì AuthService giữ nguyên phần này)
        var laQuanTri = Roles.IsAdmin(App.Services.Session.Role);
        foreach (var grp in Perm.Items.Where(i => !i.LaViec && (laQuanTri || !i.NhayCam)).GroupBy(i => i.Group))
        {
            var ds = grp.ToList(); var nhay = ds[0].NhayCam;
            var rows = new StackPanel();
            var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 8 };
            head.Children.Add(new TextBlock { Text = grp.Key, FontSize = 13.5, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Foreground = nhay ? AppTheme.Brush("#9A5B00") : AppTheme.Text });
            var ca = new TextBlock { Text = "Cả nhóm", FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Muted, Tag = "keep" };
            Grid.SetColumn(ca, 1); head.Children.Add(ca);
            var caNhom = new LevelPicker(true, true) { Background = Brushes.Transparent };
            ToolTip.SetTip(caNhom, "Đặt mọi màn hình của nhóm về một mức");
            caNhom.Chon += m => { foreach (var i in ds) _muc[i.Key].Chon(i, m); caNhom.Muc = -1; MarkDirty(); PaintPerms(); };
            caNhom.Muc = -1; _caNhom.Add(caNhom);
            Grid.SetColumn(caNhom, 2); head.Children.Add(caNhom);
            rows.Children.Add(new Border { Background = AppTheme.Brush(nhay ? "#FFF2D6" : "#F8FAFC"), Padding = new Thickness(18, 5, 12, 5), CornerRadius = new CornerRadius(9, 9, 0, 0), Child = head });
            foreach (var item in ds) rows.Children.Add(Hang(item));
            var card = new Border { Classes = { "card" }, Padding = new Thickness(0, 0, 0, 2), Child = rows, Tag = ds.Count + 1 };
            _permCards.Add(card); _nhom.Add((card, ds.Select(i => i.Key).ToList()));
        }
        LayoutCards(true);
        _permCols.SizeChanged += (_, e) => { var two = e.NewSize.Width >= 860; if (two != _twoCols) LayoutCards(two); };
        Grid.SetColumn(_col2, 2);
        _permCols.Children.Add(_col1); _permCols.Children.Add(_col2);

        var dock = new DockPanel { Margin = new Thickness(0, 10, 0, 0) };
        var bannerWrap = new Border { Classes = { "card" }, Padding = new Thickness(16, 8, 12, 6), Child = new StackPanel { Spacing = 4, Children = { dong1, dong2 } }, Margin = new Thickness(0, 0, 0, 12) };
        DockPanel.SetDock(bannerWrap, Dock.Top);
        dock.Children.Add(bannerWrap);
        dock.Children.Add(new ScrollViewer { Content = new Border { Padding = new Thickness(0, 0, 14, 12), Child = _permCols }, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled });
        return dock;
    }

    /// <summary>Xếp các nhóm quyền vào 2 cột cân nhau (giữ thứ tự trong từng cột), màn hẹp thì 1 cột.</summary>
    private void LayoutCards(bool two)
    {
        _twoCols = two;
        _col1.Children.Clear(); _col2.Children.Clear();
        _permCols.ColumnDefinitions = two ? new ColumnDefinitions("*,14,*") : new ColumnDefinitions("*,0,0");
        int h1 = 0, h2 = 0;
        foreach (var c in _permCards)
        {
            var w = (int)c.Tag!;
            if (!two || h1 <= h2) { _col1.Children.Add(c); h1 += w; }
            else { _col2.Children.Add(c); h2 += w; }
        }
    }

    /// <summary>Một màn hình: tên + 3 nút, dưới tên là «Chi tiết» mở các việc tắt riêng được.</summary>
    private Control Hang(Perm.Item item)
    {
        _muc[item.Key] = new MucQuyen();
        // chấm vàng đứng trước tên (cột cố định) để tên dài xuống dòng được, không đè lên ô chọn mức
        var label = new Grid { ColumnDefinitions = new ColumnDefinitions("11,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(-11, 0, 10, 0) };
        var text = new TextBlock { Text = item.Label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap };
        Grid.SetColumn(text, 1);
        if (item.Hint.Length > 0) ToolTip.SetTip(text, item.Hint);
        var dot = new Border { Width = 7, Height = 7, CornerRadius = new CornerRadius(4), Background = AppTheme.Brush("#9A5B00"), VerticalAlignment = VerticalAlignment.Center, IsVisible = false };
        ToolTip.SetTip(dot, "Khác mặc định của vai trò");
        label.Children.Add(dot); label.Children.Add(text); _diffDots[item.Key] = dot;
        var picker = new LevelPicker(MucQuyen.CoView(item), MucQuyen.CoFull(item));
        picker.Chon += m => { _muc[item.Key].Chon(item, m); MarkDirty(); PaintPerms(); };
        Pickers[item.Key] = picker;
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        g.Children.Add(label); Grid.SetColumn(picker, 1); g.Children.Add(picker);
        var o = new StackPanel { Children = { new Border { Padding = new Thickness(18, 5, 12, 5), Child = g } } };
        var viec = MucQuyen.ChiTiet(item);
        if (viec.Count > 0)
        {
            var box = new StackPanel { Spacing = 3 };
            foreach (var (key, ten, hint) in viec)
            {
                var vg = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
                var t = new TextBlock { Text = ten, FontSize = 13, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
                if (hint.Length > 0) ToolTip.SetTip(t, hint);
                var vp = new LevelPicker(false, true, key == Perm.KhoaFile(item.Key) ? "Bật" : "Full");
                vp.Chon += m => { if (m == MucQuyen.Tat) _muc[item.Key].TatRieng.Add(key); else _muc[item.Key].TatRieng.Remove(key); MarkDirty(); PaintPerms(); };
                vg.Children.Add(t); Grid.SetColumn(vp, 1); vg.Children.Add(vp);
                box.Children.Add(vg); Viecs[key] = vp;
            }
            var wrap = new Border { Background = AppTheme.Brush("#F8FAFC"), Padding = new Thickness(32, 4, 12, 6), Child = box, IsVisible = false };
            _chiTiet[item.Key] = wrap;
            var more = new Button { Classes = { "chitiet" }, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
            more.Click += (_, _) => { wrap.IsVisible = !wrap.IsVisible; PaintPerms(); };
            Grid.SetColumn(more, 1); Grid.SetRow(more, 1); label.Children.Add(more); MoreButtons[item.Key] = more;
            o.Children.Add(wrap);
        }
        var hang = new Border { BorderBrush = AppTheme.Brush("#EDF1F6"), BorderThickness = new Thickness(0, 1, 0, 0), Child = o };
        _hang[item.Key] = hang;
        return hang;
    }

    /// <summary>Tìm màn hình: ẩn dòng không khớp, nhóm không còn dòng nào thì ẩn cả nhóm.</summary>
    private void LocManHinh()
    {
        var q = KhoLanh.Core.Grid.GridFilter.Fold(PermSearch.Text ?? "").Trim();
        foreach (var (k, h) in _hang) { var i = Perm.Find(k)!; h.IsVisible = q.Length == 0 || KhoLanh.Core.Grid.GridFilter.Fold(i.Label).Contains(q) || MucQuyen.ChiTiet(i).Any(v => KhoLanh.Core.Grid.GridFilter.Fold(v.Ten).Contains(q)); }
        foreach (var (card, keys) in _nhom) card.IsVisible = keys.Any(k => _hang[k].IsVisible);
    }

    private bool LaAdmin => _role == Roles.Admin;

    /// <summary>Nạp mức quyền của tài khoản đang chọn (quyền riêng nếu có, không thì mặc định vai trò).</summary>
    private void ShowPerms() =>
        GanMuc(LaAdmin ? Perm.Effective(new User { Role = Roles.Admin }) : _editing.Permissions.Length > 0 && _editing.Role == _role ? Perm.Effective(_editing) : Perm.Defaults(_role));

    private void GanMuc(Dictionary<string, string> map)
    {
        foreach (var k in _muc.Keys.ToList()) _muc[k] = MucQuyen.Doc(Perm.Find(k)!, map);
        PaintPerms();
    }

    /// <summary>Số màn hình khác mặc định vai trò (0 = lưu theo vai trò, không phải quyền riêng).</summary>
    private int DemKhac() { var def = Perm.Defaults(_role); return LaAdmin ? 0 : _muc.Count(m => !m.Value.Giong(MucQuyen.Doc(Perm.Find(m.Key)!, def))); }

    private void PaintPerms()
    {
        var def = Perm.Defaults(_role); var dem = new int[3];
        foreach (var (key, m) in _muc)
        {
            var i = Perm.Find(key)!; dem[m.Muc]++;
            Pickers[key].Muc = m.Muc; Pickers[key].Editable = !LaAdmin;
            _diffDots[key].IsVisible = !LaAdmin && !m.Giong(MucQuyen.Doc(i, def));
            if (!MoreButtons.TryGetValue(key, out var more)) continue;
            var viec = MucQuyen.ChiTiet(i);
            foreach (var (k, _, _) in viec) { var co = m.DatDuoc(i, k); Viecs[k].Muc = co && !m.TatRieng.Contains(k) ? MucQuyen.Full : MucQuyen.Tat; Viecs[k].Editable = co && !LaAdmin; }
            var tat = viec.Where(v => m.TatRieng.Contains(v.Key)).Select(v => v.Ten).ToList();
            more.Content = new TextBlock { Text = (_chiTiet[key].IsVisible ? "Thu gọn" : "Chi tiết") + (tat.Count > 0 ? " · đang tắt: " + string.Join(", ", tat) : ""), FontSize = 12, Foreground = AppTheme.Accent, Tag = "keep", TextWrapping = TextWrapping.Wrap };
        }
        foreach (var c in _caNhom) c.IsEnabled = !LaAdmin;
        var khac = DemKhac();
        _defaultBtn.IsVisible = khac > 0;
        _permHint.Text = LaAdmin ? "Quản trị luôn Full mọi màn hình, không chỉnh được."
            : $"{dem[2]} Full · {dem[1]} View · {dem[0]} Tắt · " + (khac == 0 ? $"đúng mặc định {Roles.Label(_role)}" : $"{khac} mục khác mặc định {Roles.Label(_role)} (chấm vàng)");
        _permHint.Foreground = khac > 0 ? AppTheme.Brush("#9A5B00") : AppTheme.Muted;
    }

    /// <summary>Bảng quyền sẽ lưu; rỗng = theo vai trò.</summary>
    private string PermissionsToSave()
    {
        if (LaAdmin || DemKhac() == 0) return "";
        var d = new Dictionary<string, string>();
        foreach (var (k, m) in _muc) m.Ghi(Perm.Find(k)!, d);
        return Perm.Serialize(d);
    }

    // ───────────────────────── nạp / chọn tài khoản ─────────────────────────

    /// <summary>Lấy danh sách mới nhất từ Google Sheet (lỗi mạng: giữ danh sách trong máy).</summary>
    private async Task Refresh()
    {
        try
        {
            await App.Services.Accounts.PullAsync();
            Load();
            if (!_dirty && _users.FirstOrDefault(u => u.Id == _editing.Id) is { } same) Edit(same);
        }
        catch { /* mất mạng: dùng bản lưu trong máy */ }
    }

    private void Load()
    {
        _users = App.Services.Auth.ListUsers();
        var locked = _users.Count(u => !u.IsActive);
        _countText.Text = $"{_users.Count} tài khoản · {_users.Count - locked} đang dùng · {locked} đã khóa";
        PaintList();
        LoadPhone();
    }

    private void Edit(User u)
    {
        var prevKey = _editing.Id == 0 ? "" : PKey(_editing);
        _editing = u;
        var isNew = u.Id == 0;
        _loading = true;
        _role = Roles.All.Contains(u.Role) ? u.Role : Roles.Staff;
        foreach (var (k, t) in _roleBtns) t.IsChecked = k == _role;
        _userBox.Text = u.Username; _userBox.IsReadOnly = !isNew;
        _nameBox.Text = u.FullName;
        _googleBox.Text = u.GoogleEmail ?? "";
        _passPanel.IsVisible = isNew; _passBox.Text = "";
        _loading = false;
        ShowPerms();
        PaintHeader();
        foreach (var (name, b) in ListButtons) b.Classes.Set("sel", !isNew && name == u.Username);
        ShowPhoneUser(prevKey);
        _dirty = false;
    }

    private void MarkDirty() => _dirty = true;

    /// <summary>Đang sửa dở → hỏi trước khi chuyển sang tài khoản khác.</summary>
    private async Task<bool> ConfirmLeave()
    {
        if (!_dirty && !InfoChanged) return true;
        var who = _editing.Id == 0 ? "tài khoản mới" : _editing.Username;
        if (!await Ui.Confirm(this, $"Thay đổi của {who} chưa lưu. Bỏ các thay đổi này?", "Chưa lưu", "Bỏ thay đổi")) return false;
        _dirty = false;
        return true;
    }

    /// <summary>
    /// Dùng chung tài khoản mà máy chưa mở khóa ghi → hỏi mật khẩu Quản trị (hoặc mã cho máy quản trị) để mở ngay, thay vì chỉ báo lỗi.
    /// </summary>
    private async Task<bool> EnsureWrite()
    {
        var a = App.Services.Accounts;
        if (!a.Enabled || a.CanWrite) return true;
        while (true)
        {
            var input = await Ui.Prompt(this,
                "Máy này chưa mở khóa ghi tài khoản lên Google Sheet. Nhập lại MẬT KHẨU QUẢN TRỊ để mở khóa (hoặc dán \"mã cho máy quản trị\" KLKN1-… chép từ máy đã thiết lập Google Sheet).",
                "Mở khóa ghi tài khoản", password: true);
            if (string.IsNullOrWhiteSpace(input)) return false;
            if (await Ui.RunAsync(this, () => a.UnlockAsync(input))) return true;
        }
    }

    private void Reselect(string username)
    {
        Load();
        Edit(_users.FirstOrDefault(x => x.Username.Equals(username, StringComparison.OrdinalIgnoreCase)) ?? _users.FirstOrDefault() ?? new User());
    }

    private async void OnSave(object? sender, RoutedEventArgs e)
    {
        if (!await EnsureWrite()) return;
        var role = _role;
        var perms = PermissionsToSave();
        var editing = _editing; var user = (_userBox.Text ?? "").Trim(); var name = _nameBox.Text ?? ""; var pass = _passBox.Text ?? ""; var gmail = _googleBox.Text ?? "";
        var quanTri = Roles.IsAdmin(App.Services.Session.Role);   // 1.482: email Google chỉ Quản trị gán (trước: người khác lưu xong vẫn báo lỗi)
        // Chạy nền: khi dùng chung tài khoản, mỗi thay đổi được ghi lên Google Sheet (vài giây) — không làm đơ cửa sổ.
        var ok = await Ui.RunAsync(this, () => Task.Run(() =>
        {
            if (editing.Id == 0)
            {
                var u = App.Services.Auth.CreateUser(user, name, pass, role, perms);
                if (quanTri) App.Services.Auth.SetGoogleEmail(u.Id, gmail);
            }
            else
            {
                App.Services.Auth.UpdateUser(editing.Id, name, role, editing.IsActive, perms);
                if (quanTri) App.Services.Auth.SetGoogleEmail(editing.Id, gmail);
            }
        }));
        if (!ok) return;
        _dirty = false;
        Reselect(editing.Id == 0 ? user : editing.Username);
    }

    private async void OnLock(object? sender, RoutedEventArgs e)
    {
        var u = _editing;
        if (u.Id == 0) return;
        var locking = u.IsActive;
        if (locking && !await Ui.Confirm(this, $"Khóa tài khoản {u.Username}? Người này sẽ không đăng nhập được cho tới khi mở khóa.", "Khóa tài khoản", "Khóa")) return;
        if (!await EnsureWrite()) return;
        if (!await Ui.RunAsync(this, () => Task.Run(() => App.Services.Auth.UpdateUser(u.Id, u.FullName, u.Role, !locking)))) return;
        _dirty = false;
        Reselect(u.Username);
    }

    private async void OnReset(object? sender, RoutedEventArgs e)
    {
        if (!await EnsureWrite()) return;
        var pw = await Ui.Prompt(this, $"Mật khẩu mới cho {_editing.Username} (ít nhất 6 ký tự):", "Đặt lại mật khẩu", password: true);
        if (pw is null) return;
        var id = _editing.Id;
        if (await Ui.RunAsync(this, () => Task.Run(() => App.Services.Auth.ResetPassword(id, pw))))
            await Ui.Message(this, $"Đã đặt lại mật khẩu cho {_editing.Username}.");
    }

    /// <summary>
    /// Ô 3 nút Tắt · View · Full (mức không có thì để trống cho thẳng cột). Mức đang chọn tô đậm: xám / xanh dương / xanh lá.
    /// Chỉ hiện và báo bấm (<see cref="Chon"/>); mức do màn hình giữ.
    /// </summary>
    internal sealed class LevelPicker : Border
    {
        private readonly ToggleButton?[] _nut = new ToggleButton?[3];
        private int _muc;
        public event Action<int>? Chon;

        public LevelPicker(bool coView, bool coFull, string tenFull = "Full")
        {
            Classes.Add("lvbox");
            VerticalAlignment = VerticalAlignment.Center;
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("52,52,52"), ColumnSpacing = 2 };
            for (var i = 0; i < 3; i++)
            {
                if (i == 1 && !coView || i == 2 && !coFull) continue;
                var m = i;
                var t = new ToggleButton { Content = i switch { 0 => "Tắt", 1 => "View", _ => tenFull }, Classes = { "lv", i switch { 0 => "tat", 1 => "view", _ => "full" } } };
                t.Click += (_, _) => { Muc = _muc; if (m != _muc) Chon?.Invoke(m); };
                Grid.SetColumn(t, i); g.Children.Add(t); _nut[i] = t;
            }
            Child = g;
            Muc = 0;
        }

        /// <summary>0 Tắt · 1 View · 2 Full · -1 không chọn nút nào.</summary>
        public int Muc { get => _muc; set { _muc = value; for (var i = 0; i < 3; i++) if (_nut[i] is { } b) b.IsChecked = i == value; } }
        public Button Nut(int muc) => _nut[muc]!;

        /// <summary>Không sửa được → vẫn thấy mức (mờ đi) nhưng không bấm được.</summary>
        public bool Editable { get => IsHitTestVisible; set { IsHitTestVisible = value; Opacity = value ? 1 : 0.55; foreach (var b in _nut) if (b is not null) b.Focusable = value; } }
    }
}
