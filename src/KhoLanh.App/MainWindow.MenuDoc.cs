using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;

namespace KhoLanh.App;

/// <summary>
/// 1.537: menu chính nằm ngang / dọc gọn / dọc rộng (người dùng duyệt mẫu 02/01/2027, mặc định vẫn ngang) — chọn ở «Giao diện &amp; cỡ chữ», lưu theo tài khoản trên từng máy
/// (<see cref="AppTheme.NavMode"/>). Cùng một bố cục «Sắp xếp menu…», cùng số việc cần xử lý; chỉ khác chỗ đặt và cách mở cụm:
/// ngang / dọc gọn = bấm cụm thả danh sách; dọc rộng = cụm mở ra tại chỗ, mỗi lúc một cụm.
/// </summary>
public partial class MainWindow
{
    /// <summary>Kiểu đang hiện (có thể khác kiểu đã chọn khi cửa sổ hẹp).</summary>
    internal string KieuNav { get; private set; } = "ngang";
    private const double RongGon = 64, RongRong = 208, RongToiThieu = 1100;
    private string _navVai = "", _navTen = "", _cumMo = "";
    private PlacementMode ChoThaXuong => KieuNav == "ngang" ? PlacementMode.BottomEdgeAlignedLeft : PlacementMode.RightEdgeAlignedTop;

    private string KieuMenuDung() =>
        AppTheme.NavMode == "rong" && RootDock.Bounds.Width is > 0 and < RongToiThieu ? "gon" : AppTheme.NavMode;

    /// <summary>Đổi kiểu menu ngay (hộp Giao diện, cửa sổ hẹp lại): đặt lại khung rồi dựng lại các nút; trang đang mở giữ nguyên.</summary>
    private void DoiKieuMenu()
    {
        if (KieuMenuDung() == KieuNav) return;
        BuildNav(); PaintNavRight();
        Avalonia.Threading.Dispatcher.UIThread.Post(RelayoutNav, Avalonia.Threading.DispatcherPriority.Loaded);   // khung mới có kích thước thật sau khi xếp
    }

    /// <summary>Đặt thanh menu lên trên hay sang trái + xếp 3 phần (logo · nút menu · tìm / tài khoản) theo chiều tương ứng.</summary>
    private void DatKieuMenu()
    {
        KieuNav = KieuMenuDung();
        var ngang = KieuNav == "ngang"; var rong = KieuNav == "rong";
        DockPanel.SetDock(NavBar, ngang ? Dock.Top : Dock.Left);
        NavBar.Height = ngang ? 36 : double.NaN; NavBar.Width = ngang ? double.NaN : rong ? RongRong : RongGon;
        NavBar.BorderThickness = ngang ? new Thickness(0, 0, 0, 1) : new Thickness(0, 0, 1, 0);
        NavBar.Padding = ngang ? new Thickness(10, 0, 8, 0) : default;
        NavGrid.ColumnDefinitions = ngang ? new ColumnDefinitions("Auto,*,Auto") : new ColumnDefinitions();
        NavGrid.RowDefinitions = ngang ? new RowDefinitions() : new RowDefinitions("Auto,*,Auto");
        Control[] phan = { LogoBox, NavScroll, NavRight };
        for (var i = 0; i < phan.Length; i++) { Grid.SetColumn(phan[i], ngang ? i : 0); Grid.SetRow(phan[i], ngang ? 0 : i); }
        LogoBox.Margin = ngang ? new Thickness(0, 0, 6, 0) : rong ? new Thickness(13, 10, 0, 8) : new Thickness(0, 9, 0, 5);
        LogoBox.HorizontalAlignment = KieuNav == "gon" ? HorizontalAlignment.Center : HorizontalAlignment.Left;
        LogoText.IsVisible = rong;
        NavScroll.HorizontalScrollBarVisibility = ngang ? ScrollBarVisibility.Hidden : ScrollBarVisibility.Disabled;
        NavScroll.VerticalScrollBarVisibility = rong ? ScrollBarVisibility.Auto : ScrollBarVisibility.Disabled;
        NavScroll.Offset = default;
        NavPanel.Orientation = ngang ? Orientation.Horizontal : Orientation.Vertical;
        NavPanel.VerticalAlignment = ngang ? VerticalAlignment.Stretch : VerticalAlignment.Top;
        NavRight.Orientation = ngang ? Orientation.Horizontal : Orientation.Vertical;
        NavRight.VerticalAlignment = ngang ? VerticalAlignment.Center : VerticalAlignment.Bottom;
        NavRight.Margin = ngang ? new Thickness(8, 0, 0, 0) : new Thickness(4, 4, 4, 6);
        foreach (var b in NavRight.Children.OfType<Button>())
        {
            b.HorizontalAlignment = ngang ? HorizontalAlignment.Left : HorizontalAlignment.Stretch;
            b.HorizontalContentAlignment = rong ? HorizontalAlignment.Left : HorizontalAlignment.Center;
        }
        if (UserButton.Flyout is PopupFlyoutBase f) f.Placement = ngang ? PlacementMode.BottomEdgeAlignedRight : PlacementMode.RightEdgeAlignedBottom;
    }

    /// <summary>Chữ / biểu tượng phần tìm nhanh · làm mới · màn hình kho · cập nhật · tài khoản theo kiểu menu.</summary>
    private void PaintNavRight()
    {
        object Nut(string icon, string ten) => KieuNav == "rong" ? Controls.Icon.Label(ten, icon, 16) : Controls.Icon.Make(icon, 16);
        SearchButton.Content = Nut("search", "Tìm nhanh");        // 1.161: Alt + H / Ctrl + K
        RefreshButton.Content = Nut("refresh", "Làm mới");        // 1.139: làm mới trang đang mở
        KhoModeButton.Content = Nut("expand", "Màn hình kho");
        PaintUpdateButton();
        // 1.97: biểu tượng tài khoản theo quyền (phương án B): ô màu + hình khiên / cặp / người, tên, nhãn quyền
        UserButton.Content = KieuNav switch
        {
            "gon" => RoleBadge.Avatar(_navVai, 28),
            "rong" => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children =
            {
                RoleBadge.Avatar(_navVai, 28),
                new TextBlock { Text = _navTen, FontSize = 13, FontWeight = FontWeight.SemiBold, MaxWidth = 125, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center },
            } },
            _ => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { RoleBadge.Line(_navVai, _navTen, 26, 13), Controls.Icon.Make("chevron-down", 13) } },
        };
    }
    private void PaintUpdateButton() => UpdateButton.Content = KieuNav == "gon" ? Controls.Icon.Make("download", 16) : Controls.Icon.Label("Cập nhật", "download");

    /// <summary>Nút trên thanh menu chính (1 module hoặc đầu cụm) theo kiểu đang hiện.</summary>
    private Button NutMenu(string ten, string icon, Border so, bool cum = false)
    {
        var chu = new TextBlock { Text = ten, VerticalAlignment = VerticalAlignment.Center };
        if (KieuNav == "ngang")
        {
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5, Children = { chu, so } };
            if (cum) row.Children.Add(Controls.Icon.Make("chevron-down", 12));
            return new Button { Classes = { "navtab" }, Content = row };
        }
        if (KieuNav == "gon")
        {
            chu.Text = ten.TrimStart('⋯', ' '); chu.TextAlignment = TextAlignment.Center; chu.TextWrapping = TextWrapping.Wrap; chu.MaxLines = 2; chu.TextTrimming = TextTrimming.CharacterEllipsis; chu.HorizontalAlignment = HorizontalAlignment.Center;
            so.HorizontalAlignment = HorizontalAlignment.Right; so.VerticalAlignment = VerticalAlignment.Top; so.Margin = new Thickness(0, -5, -2, 0); so.Padding = new Thickness(4, 0); so.MinHeight = 15; ((TextBlock)so.Child!).FontSize = 9.5;
            var hinh = Controls.Icon.Make(icon, 20); hinh.HorizontalAlignment = HorizontalAlignment.Center;
            var b = new Button { Classes = { "navtab", "navdoc", "navgon" }, Content = new StackPanel { Spacing = 3, Children = { new Panel { Children = { hinh, so } }, chu } } };
            ToolTip.SetTip(b, chu.Text); ToolTip.SetPlacement(b, PlacementMode.Right);
            return b;
        }
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto,Auto") };
        chu.Margin = new Thickness(10, 0, 6, 0); chu.TextTrimming = TextTrimming.CharacterEllipsis;
        Grid.SetColumn(chu, 1); Grid.SetColumn(so, 2);
        g.Children.Add(Controls.Icon.Make(icon, 17)); g.Children.Add(chu); g.Children.Add(so);
        return new Button { Classes = { "navtab", "navdoc", "navrong" }, Content = g };
    }

    /// <summary>Dọc rộng: đầu cụm + các module bên dưới, bấm đầu cụm để mở / gập.</summary>
    private void AddCumRong(string ten, Button head, NavGroup grp, List<NavItem> items)
    {
        var con = new StackPanel { IsVisible = false };
        foreach (var item in items)
        {
            var so = CountBadge(out var soChu);
            var chu = new TextBlock { Text = LabelOf(item), VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Children = { chu, so } }; Grid.SetColumn(so, 1);
            var b = new Button { Classes = { "navtab", "navdoc", "navcon" }, Content = g };
            var key = item.Key; b.Click += (_, _) => Navigate(key);
            con.Children.Add(b);
            _buttons[key] = b; _badges[key] = (soChu, so); _navGroups[key] = grp;
        }
        head.Click += (_, _) => { _cumMo = con.IsVisible ? "" : items[0].Key; VeCum(_current); };
        var keys = items.Select(i => i.Key).ToArray();
        _navEntries.Add(new NavEntry(head, keys, () => new MenuItem { Header = ten }, con));
    }

    /// <summary>Dọc rộng: mở cụm chứa màn hình vừa mở, các cụm khác gập lại.</summary>
    private void MoCum(string key)
    {
        if (KieuNav != "rong") return;
        if (_navGroups.ContainsKey(key)) _cumMo = key;
        VeCum(key);
    }
    private void VeCum(string dang)   // dang = màn hình đang mở (lúc Show gọi thì _current chưa đổi)
    {
        foreach (var en in _navEntries)
        {
            if (en.Con is null) continue;
            var mo = en.Keys.Contains(_cumMo);
            en.Con.IsVisible = mo;
            en.Btn.Classes.Set("active", !mo && en.Keys.Contains(dang));   // cụm đang gập mà chứa màn hình đang mở → sáng đầu cụm
            var g = (Grid)en.Btn.Content!;
            if (g.Children.Count > 3) g.Children.RemoveAt(3);
            var mui = Controls.Icon.Make(mo ? "chevron-down" : "chevron-right", 12); mui.Margin = new Thickness(6, 0, 0, 0); Grid.SetColumn(mui, 3); g.Children.Add(mui);
        }
    }
}
