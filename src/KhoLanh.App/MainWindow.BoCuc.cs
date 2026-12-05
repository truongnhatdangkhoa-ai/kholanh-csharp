using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using KhoLanh.App.Controls;
using KhoLanh.App.Views;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.App;

/// <summary>
/// 1.329: «Sắp xếp bố cục…» — thứ tự thẻ Tổng quan + nhóm / module trong menu của tài khoản (đi theo tài khoản sang mọi máy), mẫu theo vai.
/// CHỈ ĐỔI CHỖ: không xóa / ẩn thẻ hay module, không đổi quyền; mục mới của bản cập nhật tự thêm vào cuối (<see cref="BoCucList.Merge"/>).
/// </summary>
public partial class MainWindow
{
    /// <summary>Menu theo bố cục của tài khoản (hoặc mẫu của vai); lỗi / chưa có → thứ tự gốc.</summary>
    private List<(string group, NavItem[] items)> OrderedMenu()
    {
        try
        {
            var s = App.Services;
            var lay = BoCucList.ParseMenu(s.BoCuc.Get(s.Session.Username, s.Session.Role, BoCuc.KMenu));
            if (lay.IsEmpty) return _menu;
            var by = _menu.SelectMany(g => g.items).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First());
            var ord = BoCucList.ApplyMenu(_menu.Select(m => (m.group, m.items.Select(i => i.Key).ToList())).ToList(), lay);
            return ord.Select(o => (o.Group, o.Keys.Select(k => by[k]).ToArray())).ToList();
        }
        catch { return _menu; }
    }

    private async void OnBoCuc(object? sender, RoutedEventArgs e)
    {
        var s = App.Services; var user = s.Session.Username; var role = s.Session.Role; var bc = s.BoCuc;
        var isAdmin = Roles.IsAdmin(role);
        // trạng thái đang sửa (khởi tạo từ bố cục hiệu lực = của tôi hoặc mẫu)
        var tq = BoCucList.Merge(BoCucList.ParseList(bc.Get(user, role, BoCuc.KTq)), TongQuanView.CardDefs.Select(c => c.Id));
        var menuNow = _menu.Select(m => (m.group, m.items.Where(Allowed).Select(i => i.Key).ToList())).Where(m => m.Item2.Count > 0).ToList();
        var lay = BoCucList.ApplyMenu(menuNow.Select(m => (m.group, m.Item2)).ToList(), BoCucList.ParseMenu(bc.Get(user, role, BoCuc.KMenu)));
        var groups = lay.Select(l => l.Group).ToList(); var items = lay.ToDictionary(l => l.Group, l => l.Keys.ToList());
        var label = _menu.SelectMany(g => g.items).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First().Label);
        bool dTq = false, dMenu = false, reset = false;

        Button Mv<T>(List<T> l, int i, int d, Action after)
        {
            var b = new Button { Content = Controls.Icon.Make(d < 0 ? "chevron-up" : "chevron-down", 13), Padding = new Thickness(6, 2), Margin = new Thickness(4, 0, 0, 0), IsEnabled = i + d >= 0 && i + d < l.Count };
            b.Click += (_, _) => { (l[i], l[i + d]) = (l[i + d], l[i]); after(); };
            return b;
        }
        Grid Row(string text, bool bold, double indent, Button up, Button dn)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,Auto"), Margin = new Thickness(indent, 1, 0, 1) };
            g.Children.Add(new TextBlock { Text = text, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center, FontWeight = bold ? Avalonia.Media.FontWeight.SemiBold : Avalonia.Media.FontWeight.Normal });
            Grid.SetColumn(up, 1); Grid.SetColumn(dn, 2); g.Children.Add(up); g.Children.Add(dn); return g;
        }

        var tqBody = new StackPanel { Spacing = 2 };
        void PaintTq()
        {
            tqBody.Children.Clear();
            for (var i = 0; i < tq.Count; i++) tqBody.Children.Add(Row(TongQuanView.CardDefs.First(c => c.Id == tq[i]).Label, false, 0, Mv(tq, i, -1, () => { dTq = true; PaintTq(); }), Mv(tq, i, 1, () => { dTq = true; PaintTq(); })));
        }
        var menuBody = new StackPanel { Spacing = 0 };
        void PaintMenu()
        {
            menuBody.Children.Clear();
            for (var gi = 0; gi < groups.Count; gi++)
            {
                var g = groups[gi];
                menuBody.Children.Add(Row(GroupLabel(g), true, 0, Mv(groups, gi, -1, () => { dMenu = true; PaintMenu(); }), Mv(groups, gi, 1, () => { dMenu = true; PaintMenu(); })));
                var l = items[g];
                for (var i = 0; i < l.Count; i++) menuBody.Children.Add(Row(label.GetValueOrDefault(l[i], l[i]), false, 22, Mv(l, i, -1, () => { dMenu = true; PaintMenu(); }), Mv(l, i, 1, () => { dMenu = true; PaintMenu(); })));
            }
        }
        PaintTq(); PaintMenu();

        var mauNow = bc.MauOf(user, role);
        var info = new TextBlock { Classes = { "muted" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
            Text = $"Chỉ đổi chỗ — không ẩn hay xóa gì, quyền không đổi. Đi theo tài khoản «{user}» sang mọi máy. " + (bc.HasOwn(user, BoCuc.KTq) || bc.HasOwn(user, BoCuc.KMenu) ? "Đang dùng bố cục riêng của bạn." : $"Đang dùng mẫu «{mauNow}» (chưa tự sắp xếp). ") + "Thứ tự cột bảng: chuột phải tiêu đề cột › Thứ tự cột…" };
        var tabs = new TabControl();
        tabs.Items.Add(new TabItem { Header = "Thẻ Tổng quan", Content = new ScrollViewer { MaxHeight = 380, Content = tqBody, Margin = new Thickness(0, 6, 0, 0) } });
        tabs.Items.Add(new TabItem { Header = "Menu", Content = new ScrollViewer { MaxHeight = 380, Content = menuBody, Margin = new Thickness(0, 6, 0, 0) } });
        if (isAdmin) tabs.Items.Add(new TabItem { Header = "Mẫu theo vai", Content = new ScrollViewer { MaxHeight = 380, Content = BuildMauPanel(bc, user) } });

        var back = new Button { Content = "Về mẫu của vai trò" }; back.Click += (_, _) => { reset = true; dTq = dMenu = false; info.Text = "Sẽ xóa bố cục riêng và dùng mẫu của vai trò khi bấm Lưu."; };
        var ok = new Button { Content = "Lưu", Classes = { "primary" }, IsDefault = true }; var cancel = new Button { Content = "Đóng", IsCancel = true };
        var root = new DockPanel { LastChildFill = true };
        var bar = Ui.Buttons(back, cancel, ok); DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        DockPanel.SetDock(info, Dock.Top); root.Children.Add(info); root.Children.Add(tabs);
        var w = Ui.Dialog("Sắp xếp bố cục", root, 520); var saved = false;
        ok.Click += (_, _) => { saved = true; w.Close(); }; cancel.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!saved) return;
        try
        {
            if (reset) bc.ResetOwn(user);
            if (dTq) bc.SetOwn(user, BoCuc.KTq, BoCucList.ToJson(tq));
            if (dMenu) bc.SetOwn(user, BoCuc.KMenu, BoCucList.ToJson(new BoCucList.MenuLayout(groups, items)));
        }
        catch (Exception ex) { await Ui.Message(this, "Chưa lưu được bố cục: " + ex.Message, "Sắp xếp bố cục"); return; }
        RefreshBoCuc();
    }
    internal void RefreshBoCuc() { BuildNav(); ReloadPage(); }

    /// <summary>Quản trị: tạo / cập nhật / xóa mẫu từ bố cục riêng của mình, và gán mẫu cho từng tài khoản.</summary>
    private Control BuildMauPanel(BoCuc bc, string me)
    {
        var s = App.Services;
        var p = new StackPanel { Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        p.Children.Add(new TextBlock { Classes = { "muted" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap,
            Text = "Mẫu = bố cục sẵn cho một vai / nhóm công việc. Sắp xếp theo ý ở hai tab trước (và thứ tự cột các bảng), Lưu, rồi bấm «Lưu bố cục của tôi làm mẫu». Tài khoản chưa tự sắp xếp dùng mẫu trùng tên vai (Quản trị / Quản lý / Nhân viên) hoặc mẫu bạn gán." });
        var names = new ComboBox { MinWidth = 200 }; var newName = new TextBox { Watermark = "Tên mẫu mới (vd Kho đêm)", MinWidth = 200 };
        void Fill() { var sel = names.SelectedItem as string; names.ItemsSource = bc.MauNames(); names.SelectedItem = sel ?? names.Items.Cast<string>().FirstOrDefault(); }
        Fill();
        var save = new Button { Content = "Lưu bố cục của tôi làm mẫu" };
        save.Click += async (_, _) =>
        {
            var name = newName.Text?.Trim() is { Length: > 0 } n ? n : names.SelectedItem as string ?? "";
            if (name.Length == 0) return;
            try { var c = bc.SaveAsMau(me, name); newName.Text = ""; Fill(); names.SelectedItem = name; await Ui.Message(this, c == 0 ? $"Mẫu «{name}» để trống (bố cục riêng của bạn chưa sắp xếp gì)." : $"Đã lưu mẫu «{name}» ({c} mục bố cục).", "Mẫu theo vai"); }
            catch (Exception ex) { await Ui.Message(this, "Chưa lưu được mẫu: " + ex.Message, "Mẫu theo vai"); }
        };
        var del = new Button { Content = "Xóa mẫu", Classes = { "danger" } };
        del.Click += async (_, _) => { if (names.SelectedItem is string n && await Ui.Confirm(this, $"Xóa mẫu «{n}»? Tài khoản đang dùng mẫu này quay về mặc định (bố cục riêng của họ giữ nguyên).", "Xóa mẫu")) { bc.DeleteMau(n); Fill(); } };
        p.Children.Add(new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { names, newName } });
        p.Children.Add(new StackPanel { Orientation = Avalonia.Layout.Orientation.Horizontal, Spacing = 6, Children = { save, del } });
        p.Children.Add(new TextBlock { Text = "Gán mẫu cho tài khoản", FontWeight = Avalonia.Media.FontWeight.SemiBold, Margin = new Thickness(0, 8, 0, 0) });
        foreach (var u in s.Auth.ListUsers().Where(x => x.IsActive))
        {
            var cb = new ComboBox { MinWidth = 170, ItemsSource = bc.MauNames(), SelectedItem = bc.MauOf(u.Username, u.Role) };
            var user = u.Username;
            cb.SelectionChanged += (_, _) => { if (cb.SelectedItem is string m) { try { bc.AssignMau(user, m); } catch { } } };
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
            g.Children.Add(new TextBlock { Text = $"{u.Username}  ·  {Roles.Label(u.Role)}", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center });
            Grid.SetColumn(cb, 1); g.Children.Add(cb); p.Children.Add(g);
        }
        return p;
    }
}
