using Avalonia;
using Avalonia.Controls;
using Avalonia.Interactivity;
using KhoLanh.App.Controls;
using KhoLanh.App.Views;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.App;

/// <summary>
/// 1.329: mẫu bố cục theo vai (1.346 bỏ phần thẻ Tổng quan) — nhóm / module trong menu của tài khoản (đi theo tài khoản sang mọi máy), mẫu theo vai.
/// CHỈ ĐỔI CHỖ: không xóa / ẩn thẻ hay module, không đổi quyền; mục mới của bản cập nhật tự thêm vào cuối (<see cref="BoCucList.Merge"/>).
/// </summary>
public partial class MainWindow
{
    private async void OnBoCuc(object? sender, RoutedEventArgs e)
    {
        var s = App.Services; var user = s.Session.Username; var role = s.Session.Role; var bc = s.BoCuc;
        var isAdmin = Roles.IsAdmin(role);
        bool reset = false;

        var mauNow = bc.MauOf(user, role);
        var info = new TextBlock { Classes = { "muted" }, FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
            Text = $"Mẫu bố cục theo vai (menu: «Sắp xếp menu…»). Đi theo tài khoản «{user}» sang mọi máy. " + (bc.HasOwn(user, BoCuc.KMenu2) || bc.HasOwn(user, BoCuc.KMenu) ? "Đang dùng bố cục riêng của bạn." : $"Đang dùng mẫu «{mauNow}» (chưa tự sắp xếp). ") + "Thứ tự cột bảng: chuột phải tiêu đề cột › Thứ tự cột…" };
        Control tabs = isAdmin ? new ScrollViewer { MaxHeight = 380, Content = BuildMauPanel(bc, user) } : new TextBlock { Text = "Chỉ Quản trị tạo mẫu theo vai.", Classes = { "muted" } };

        var back = new Button { Content = "Về mẫu của vai trò" }; back.Click += (_, _) => { reset = true; info.Text = "Sẽ xóa bố cục riêng và dùng mẫu của vai trò khi bấm Lưu."; };
        var ok = new Button { Content = "Lưu", Classes = { "primary" }, IsDefault = true }; var cancel = new Button { Content = "Đóng", IsCancel = true };
        var root = new DockPanel { LastChildFill = true };
        var bar = Ui.Buttons(back, cancel, ok); DockPanel.SetDock(bar, Dock.Bottom); root.Children.Add(bar);
        DockPanel.SetDock(info, Dock.Top); root.Children.Add(info); root.Children.Add(tabs);
        var w = Ui.Dialog("Mẫu bố cục theo vai", root, 520); var saved = false;
        ok.Click += (_, _) => { saved = true; w.Close(); }; cancel.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!saved) return;
        try
        {
            if (reset) bc.ResetOwn(user);   // gồm cả menu riêng + ghim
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
            Text = "Mẫu = bố cục sẵn cho một vai / nhóm công việc. Sắp xếp theo ý ở «Sắp xếp menu…» (và thứ tự cột các bảng), Lưu, rồi bấm «Lưu bố cục của tôi làm mẫu». Tài khoản chưa tự sắp xếp dùng mẫu trùng tên vai (Quản trị / Quản lý / Nhân viên) hoặc mẫu bạn gán." });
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
