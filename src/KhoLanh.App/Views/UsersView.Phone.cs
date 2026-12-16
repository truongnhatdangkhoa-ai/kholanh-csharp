using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Models;
using KhoLanh.Core.PhoneSync;

namespace KhoLanh.App.Views;

/// <summary>
/// Tab "Quyền điện thoại" (1.76, 1.437 gắn vào tài khoản đang chọn bên trái): tài khoản PC dùng chung trên app điện thoại
/// (cùng tên + mật khẩu) — quyền điện thoại RIÊNG: bật / tắt, vai trò (Chỉ xem · Tạo phiếu · Quản lý · Quản trị), kho được dùng.
/// Lưu dùng chung mọi máy PC, đẩy lên tab PhanQuyen của Google Sheet điện thoại (gộp với tài khoản tạo trên điện thoại).
/// Sửa của nhiều tài khoản được giữ nháp khi chuyển qua lại, bấm "Lưu và đẩy lên điện thoại" là lưu hết một lần.
/// </summary>
public partial class UsersView
{
    private readonly TextBlock _pStatus = new() { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Tag = "keep" };
    private readonly Dictionary<string, PhoneAccounts.Entry> _pEntries = new();
    private string _pCurKey = "";
    private bool _pLoading, _pDirty;

    internal readonly ToggleSwitch PhoneOnSwitch = new() { OnContent = "", OffContent = "", VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(0, -6, 0, -6) };
    private readonly TextBlock _pOnHint = new() { FontSize = 12.5, Foreground = AppTheme.Muted, TextWrapping = TextWrapping.Wrap, Tag = "keep" };
    private readonly Dictionary<string, RadioButton> _pRoles = new();
    internal readonly Dictionary<string, CheckBox> PhoneKho = new();
    private readonly StackPanel _pRightsPanel = new() { Spacing = 12 };
    private readonly Border _pPass = new() { CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 9) };
    private readonly TextBlock _pPassText = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Tag = "keep" };
    private readonly ContentControl _pPassIcon = new() { VerticalAlignment = VerticalAlignment.Center };
    /// <summary>Lần đẩy gần nhất (công cụ chụp màn hình kiểm tra).</summary>
    internal Task? PhonePushTask;

    private static string PKey(User u) => u.Username.Trim().ToLowerInvariant();

    private Control BuildPhoneTab()
    {
        // ── bật / tắt ──
        var onGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        onGrid.Children.Add(PhoneOnSwitch);
        var onText = new StackPanel { Spacing = 2 };
        onText.Children.Add(new TextBlock { Text = "Dùng trên app điện thoại", FontWeight = FontWeight.SemiBold });
        onText.Children.Add(_pOnHint);
        Grid.SetColumn(onText, 1); onGrid.Children.Add(onText);
        PhoneOnSwitch.IsCheckedChanged += (_, _) => { if (!_pLoading) { _pDirty = true; CommitPhoneCur(); } PaintPhoneEnabled(); };

        // ── vai trò ──
        var roleGrid = new UniformGrid { Columns = 4, Margin = new Thickness(0, 2, 0, 0) };
        foreach (var (key, label) in PhoneAccounts.Roles)
        {
            var rb = new RadioButton { GroupName = "phoneRole", Content = new TextBlock { Text = label, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap } };
            rb.IsCheckedChanged += (_, _) => { if (!_pLoading && rb.IsChecked == true) { _pDirty = true; CommitPhoneCur(); } };
            _pRoles[key] = rb;
            roleGrid.Children.Add(new Border { Classes = { "card" }, Padding = new Thickness(12, 6), Margin = new Thickness(0, 0, 8, 0), Child = rb });
        }

        // ── kho ──
        var khoGrid = new UniformGrid { Columns = 3 };
        foreach (var (key, label) in PhoneAccounts.Kho)
        {
            var cb = new CheckBox { Content = label, FontSize = 13, Tag = key, Margin = new Thickness(0, 0, 8, 0) };
            cb.IsCheckedChanged += (_, _) => { if (!_pLoading) { _pDirty = true; CommitPhoneCur(); } };
            PhoneKho[key] = cb; khoGrid.Children.Add(cb);
        }
        void SetAll(bool v) { _pLoading = true; foreach (var c in PhoneKho.Values) c.IsChecked = v; _pLoading = false; _pDirty = true; CommitPhoneCur(); }
        var all = new Button { Content = "Chọn tất cả", Classes = { "ghost" } }; all.Click += (_, _) => SetAll(true);
        var none = new Button { Content = "Bỏ chọn", Classes = { "ghost" } }; none.Click += (_, _) => SetAll(false);
        var khoHead = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), ColumnSpacing = 6 };
        khoHead.Children.Add(new TextBlock { Text = "Kho được dùng", Classes = { "section" }, VerticalAlignment = VerticalAlignment.Center });
        Grid.SetColumn(all, 1); khoHead.Children.Add(all);
        Grid.SetColumn(none, 2); khoHead.Children.Add(none);
        var khoCard = new StackPanel { Spacing = 8 };
        khoCard.Children.Add(khoHead); khoCard.Children.Add(khoGrid);

        _pRightsPanel.Children.Add(new TextBlock { Text = "Vai trò trên điện thoại", Classes = { "section" } });
        _pRightsPanel.Children.Add(roleGrid);
        _pRightsPanel.Children.Add(new Border { Classes = { "card" }, Padding = new Thickness(16, 12), Child = khoCard });

        // ── mật khẩu ──
        var passGrid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        passGrid.Children.Add(_pPassIcon);
        Grid.SetColumn(_pPassText, 1); passGrid.Children.Add(_pPassText);
        _pPass.Child = passGrid;

        // ── lưu ──
        var save = Icon.Button("Lưu và đẩy lên điện thoại", "upload", "primary");
        save.Click += async (_, _) => { PhonePushTask = SavePhoneAsync(); await PhonePushTask; };
        var bar = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 12 };
        bar.Children.Add(save);
        Grid.SetColumn(_pStatus, 1); bar.Children.Add(_pStatus);

        var body = new StackPanel { Spacing = 12, MaxWidth = 900, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 10, 0, 12) };
        body.Children.Add(new Border { Classes = { "card" }, Padding = new Thickness(16, 12), Child = onGrid });
        body.Children.Add(_pRightsPanel);
        body.Children.Add(_pPass);
        body.Children.Add(new TextBlock
        {
            Text = "Đăng nhập app điện thoại bằng đúng tên đăng nhập và mật khẩu PC. Quyền điện thoại đặt riêng ở đây, không theo quyền PC. "
                   + "Mật khẩu điện thoại tự cập nhật khi người đó đăng nhập PC hoặc đổi mật khẩu.",
            TextWrapping = TextWrapping.Wrap, FontSize = 12, Foreground = AppTheme.Muted, Tag = "keep",
        });
        body.Children.Add(bar);
        return new ScrollViewer { Content = body, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled };
    }

    /// <summary>Nạp quyền điện thoại của mọi tài khoản (đang sửa dở thì giữ bản nháp, chỉ thêm tài khoản mới).</summary>
    private void LoadPhone()
    {
        List<PhoneAccounts.Entry> rights;
        try { rights = App.Services.PhoneAccounts.List(); }
        catch (Exception e) { _pStatus.Text = e.Message; return; }
        var byTen = rights.GroupBy(r => r.Ten).ToDictionary(g => g.Key, g => g.First());
        if (!_pDirty) _pEntries.Clear();
        foreach (var u in _users)
            if (!_pEntries.ContainsKey(PKey(u)))
                _pEntries[PKey(u)] = byTen.GetValueOrDefault(PKey(u)) ?? new PhoneAccounts.Entry { Ten = PKey(u) };
    }

    /// <summary>Ghi các ô đang hiện về bản nháp của tài khoản đang chọn (chưa lưu).</summary>
    private void CommitPhoneCur()
    {
        if (_pCurKey.Length == 0 || !_pEntries.TryGetValue(_pCurKey, out var e)) return;
        e.Bat = PhoneOnSwitch.IsChecked == true;
        e.VaiTro = _pRoles.FirstOrDefault(r => r.Value.IsChecked == true).Key ?? PhoneAccounts.Roles[0].Key;
        e.Kho = PhoneKho.Where(k => k.Value.IsChecked == true).Select(k => k.Key).ToList();
    }

    /// <summary>Hiện quyền điện thoại của tài khoản đang chọn bên trái (giữ nháp của tài khoản trước).</summary>
    private void ShowPhoneUser(string prevKey)
    {
        if (prevKey.Length > 0 && prevKey == _pCurKey) CommitPhoneCur();
        var u = _editing;
        _pCurKey = u.Id == 0 ? "" : PKey(u);
        if (_pCurKey.Length == 0 || !_pEntries.TryGetValue(_pCurKey, out var e)) return;
        _pLoading = true;
        PhoneOnSwitch.IsChecked = e.Bat;
        PhoneOnSwitch.IsEnabled = u.IsActive;
        var role = PhoneAccounts.Roles.Any(r => r.Key == e.VaiTro) ? e.VaiTro : PhoneAccounts.Roles[0].Key;
        foreach (var (k, rb) in _pRoles) rb.IsChecked = k == role;
        foreach (var (k, cb) in PhoneKho) cb.IsChecked = e.Kho.Contains(k);
        _pLoading = false;
        _pOnHint.Text = !u.IsActive ? "Tài khoản đang khóa nên không dùng được trên điện thoại."
            : "Cho phép người này đăng nhập app điện thoại bằng tài khoản PC.";
        var has = e.Hash.Length > 0;
        _pPass.Background = AppTheme.Brush(has ? "#E3F4EA" : "#FFF2D6");
        _pPassText.Foreground = AppTheme.Brush(has ? "#1E7B4A" : "#9A5B00");
        _pPassIcon.Content = Icon.Make(has ? "ok" : "warn", 16, AppTheme.Brush(has ? "#1E7B4A" : "#9A5B00"));
        _pPassText.Text = has
            ? "Đã có mật khẩu điện thoại" + (e.HashLuc.Length >= 10 ? $" (cập nhật {e.HashLuc[8..10]}/{e.HashLuc[5..7]})" : "") + ". Mật khẩu giống mật khẩu PC."
            : "Chưa có mật khẩu điện thoại. Người này cần đăng nhập PC 1 lần (hoặc Quản trị đặt lại mật khẩu).";
        PaintPhoneEnabled();
    }

    private void PaintPhoneEnabled()
    {
        var on = PhoneOnSwitch.IsChecked == true;
        _pRightsPanel.IsHitTestVisible = on;
        _pRightsPanel.Opacity = on ? 1 : 0.5;
    }

    private async Task SavePhoneAsync()
    {
        CommitPhoneCur();
        var rights = _users.Select(u =>
        {
            var x = _pEntries.GetValueOrDefault(PKey(u)) ?? new PhoneAccounts.Entry { Ten = PKey(u) };
            return new PhoneAccounts.Entry { Ten = PKey(u), Bat = x.Bat, VaiTro = x.VaiTro, Kho = x.Kho.ToList() };
        }).ToList();
        if (!await Ui.Run(this, () => App.Services.PhoneAccounts.SaveRights(rights))) return;
        _pDirty = false;
        _pStatus.Foreground = AppTheme.Muted;
        _pStatus.Text = "Đã lưu. Đang đẩy lên điện thoại…";
        try
        {
            var plan = await App.Services.PhoneSync.PushAccountsAsync();
            var on = plan.Info.Count(i => i.FromPc && i.Note == "dùng mật khẩu PC");
            _pStatus.Foreground = AppTheme.Brush("#1E7B4A");
            _pStatus.Text = $"✓ Đã đẩy: {on} tài khoản PC dùng được trên điện thoại · {plan.Info.Count(i => !i.FromPc)} tài khoản tạo riêng trên điện thoại giữ nguyên."
                            + (plan.Warnings.Count > 0 ? "\n⚠ " + string.Join("\n⚠ ", plan.Warnings) : "");
        }
        catch (Exception e)
        {
            _pStatus.Foreground = AppTheme.Brush("#9A5B00");
            _pStatus.Text = "Đã lưu trên PC nhưng chưa đẩy được lên điện thoại: " + e.Message
                            + " — kiểm tra Hệ thống › Đồng bộ điện thoại (đường dẫn Web App + mã PC). Lần đồng bộ điện thoại sau sẽ tự đẩy.";
        }
        LoadPhone();
        ShowPhoneUser("");
    }
}
