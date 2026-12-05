using System.Text.Json;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.199 (người dùng duyệt mẫu https://claude.ai/artifact/QYCQUxj6mkuJx44iaFkQfs, bố cục A): thẻ "Thao tác nhanh" = các lối tắt vào thẳng 1 tab của 1 module,
/// người dùng tự thêm / sửa / xóa (lưu riêng từng tài khoản, settings <c>home_loitat|&lt;tk&gt;</c> = JSON). Mặc định: Tồn kho An An · Tồn kho gửi · Phiếu xuất kho · Kết quả kháng sinh.
/// Tab chọn theo TÊN (không theo số thứ tự) → <see cref="MainWindow.OpenTab"/>; tab đổi tên / không tìm thấy thì chỉ mở module.
/// </summary>
public sealed partial class TongQuanView
{
    internal sealed record LoiTat(string Ten, string Key, string Tab);
    private sealed record ModTab(string Key, string Label, string Icon, string[] Tabs);

    private static readonly ModTab[] LtMods =
    {
        new("m1", "Tồn kho An An", "box", new[] { "Load Data", "Báo Cáo", "Phân Loại", "Theo Dõi Tồn", "Đặc Tính", "Tổng Hợp" }),
        new("m2", "Tồn kho gửi", "warehouse", new[] { "Load Data", "Báo Cáo", "Phiếu Xuất", "Phân Loại", "Đặc Tính", "Đối Soát", "Chuyển sang An An" }),
        new("m13", "Phiếu xuất kho", "truck", new[] { "Phiếu xuất khẩu", "Phiếu xuất nội địa", "List sản xuất" }),
        new("m10", "Kết quả kháng sinh", "check", new[] { "Dữ liệu", "Tra cứu nhanh", "Nhập theo lô", "Nhập từ Excel", "Nạp PDF phiếu", "Quy định kháng sinh", "Tôm nhập khẩu" }),
        new("m7", "Tồn kho theo vị trí", "pin", new[] { "Phiếu xuất", "Lưu trữ theo ngày", "Thống kê Size", "Nạp file", "Tra cứu đã xuất", "Chuyển sang An An" }),
        new("m8", "Sơ đồ kho", "map", Array.Empty<string>()),
        new("m4", "Báo cáo rã đông", "snow", new[] { "Số liệu nạp", "Số liệu đã lưu" }),
        new("m5", "Đối chiếu hàng ngày", "compare", new[] { "Đối chiếu", "Xuất kiểm", "Liên kết file", "Lịch sử ghi file" }),
        new("m9", "Kiểm kê", "chart", new[] { "Nhập kiểm kê", "Số liệu tổng hợp", "Nguồn dữ liệu", "Đối chiếu An An", "Đối chiếu kế toán", "Chốt kỳ" }),
        new("m24cc", "Chấm công", "calendar", new[] { "Bảng công", "Chi tiết ngày", "Nhân viên", "Cấu hình" }),
        new("m3", "Tổng hợp", "layers", new[] { "Mã hóa sản phẩm", "Dữ liệu tổng hợp", "Ánh xạ tên hàng" }),
        new("m14", "Container 3D", "cube", Array.Empty<string>()),
        new("m15", "Scan tài liệu", "scan", Array.Empty<string>()),
    };
    private static readonly LoiTat[] LtDefault =
    {
        new("Tồn kho An An", "m1", ""), new("Tồn kho gửi", "m2", ""), new("Phiếu xuất kho", "m13", ""), new("Kết quả kháng sinh", "m10", ""),
    };
    private bool _ltEdit;
    private static string LtKey => "home_loitat|" + App.Services.Session.Username;

    private static List<LoiTat> LtLoad()
    {
        try
        {
            // 1.329: lối tắt đi theo tài khoản sang mọi máy (UserPrefs); chưa có thì lấy bản cũ của máy (settings «home_loitat|tk») và đưa lên bảng chung
            var user = App.Services.Session.Username;
            var s = App.Services.UserPrefs.Get(user, "home_loitat");
            if (s.Length == 0) { s = App.Services.Settings.Get(LtKey); if (s.Length > 0) { try { App.Services.UserPrefs.Set(user, "home_loitat", s); } catch { } } }
            if (s.Length > 0 && JsonSerializer.Deserialize<List<LoiTat>>(s) is { } l) return l.Where(x => x.Key.Length > 0).ToList();
        }
        catch { /* dữ liệu hỏng → mặc định */ }
        return LtDefault.ToList();
    }
    private static void LtSave(List<LoiTat> l) { var j = JsonSerializer.Serialize(l); App.Services.Settings.Set(LtKey, j); try { App.Services.UserPrefs.Set(App.Services.Session.Username, "home_loitat", j); } catch { } }

    private Control QuickCard()
    {
        var head = new DockPanel();
        var edit = new Button { Content = _ltEdit ? "✓ Xong" : "✎ Sửa lối tắt", FontSize = 11.5, Padding = new Thickness(8, 2) };
        edit.Click += (_, _) => { _ltEdit = !_ltEdit; PaintKpi(); };
        DockPanel.SetDock(edit, Dock.Right); head.Children.Add(edit);
        head.Children.Add(new TextBlock { Text = _ltEdit ? "SỬA LỐI TẮT · ‹ › ĐỔI VỊ TRÍ · ✕ XÓA (RIÊNG TÀI KHOẢN NÀY)" : "THAO TÁC NHANH · BẤM ĐỂ MỞ THẲNG TAB", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Muted, VerticalAlignment = VerticalAlignment.Center });

        var list = LtLoad();
        var wrap = new WrapPanel { ItemSpacing = 8, LineSpacing = 8 };
        var nav = MainWindow.Of(this);
        for (var i = 0; i < list.Count; i++)
        {
            var x = list[i]; var idx = i;
            if (!App.Services.Session.Can(x.Key)) continue;
            var m = LtMods.FirstOrDefault(q => q.Key == x.Key);
            var tx = new StackPanel { Spacing = 0 };
            tx.Children.Add(new TextBlock { Text = x.Ten, FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Dark, TextTrimming = TextTrimming.CharacterEllipsis });
            tx.Children.Add(new TextBlock { Text = x.Tab.Length > 0 ? "› " + x.Tab : (m?.Label ?? x.Key), FontSize = 11, Foreground = Muted, TextTrimming = TextTrimming.CharacterEllipsis });
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
            row.Children.Add(Icon.Make(m?.Icon ?? "grid", 17));
            row.Children.Add(tx);
            if (_ltEdit) row.Children.Add(new TextBlock { Text = "✕", Foreground = B("#B42318"), FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Content = row, Padding = new Thickness(9, 6), MinWidth = 150, MaxWidth = 230, HorizontalContentAlignment = HorizontalAlignment.Left };
            if (x.Tab.Length > 0) ToolTip.SetTip(b, $"{m?.Label ?? x.Key} › {x.Tab}");
            b.Click += (_, _) =>
            {
                if (_ltEdit) { var l = LtLoad(); if (idx < l.Count) l.RemoveAt(idx); LtSave(l); PaintKpi(); }
                else nav?.OpenTab(x.Key, x.Tab);
            };
            if (!_ltEdit) { wrap.Children.Add(b); continue; }
            // 1.202: chế độ sửa — mũi tên ‹ › đổi vị trí lối tắt (thứ tự lưu riêng từng tài khoản)
            Button Arrow(string t, int to, bool on, string tip)
            {
                var a = new Button { Content = t, Padding = new Thickness(7, 0), MinWidth = 26, IsEnabled = on, FontWeight = FontWeight.Bold };
                ToolTip.SetTip(a, tip);
                a.Click += (_, _) => { var l = LtLoad(); if (idx < l.Count && to >= 0 && to < l.Count) { (l[idx], l[to]) = (l[to], l[idx]); LtSave(l); PaintKpi(); } };
                return a;
            }
            var grp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
            grp.Children.Add(Arrow("‹", idx - 1, idx > 0, "Chuyển lên trước"));
            grp.Children.Add(b);
            grp.Children.Add(Arrow("›", idx + 1, idx < list.Count - 1, "Chuyển ra sau"));
            wrap.Children.Add(grp);
        }
        if (_ltEdit)
        {
            var add = new Button { Content = "＋ Thêm lối tắt", Padding = new Thickness(9, 6), MinHeight = 44 };
            add.Click += async (_, _) => await LtAdd();
            var reset = new Button { Content = "Mặc định", Padding = new Thickness(9, 6), MinHeight = 44 };
            reset.Click += (_, _) => { App.Services.Settings.Set(LtKey, ""); PaintKpi(); };
            wrap.Children.Add(add); wrap.Children.Add(reset);
        }
        else if (wrap.Children.Count == 0) wrap.Children.Add(new TextBlock { Text = "Chưa có lối tắt — bấm ✎ Sửa lối tắt để thêm.", Foreground = Muted, FontSize = 12.5 });
        var s = new StackPanel { Spacing = 8 };
        s.Children.Add(head); s.Children.Add(wrap);
        return s;
    }

    private async Task LtAdd()
    {
        var mods = LtMods.Where(m => App.Services.Session.Can(m.Key)).ToList();
        if (mods.Count == 0) return;
        var cm = new ComboBox { ItemsSource = mods.Select(m => m.Label).ToList(), SelectedIndex = 0, MinWidth = 260 };
        var ct = new ComboBox { MinWidth = 260 };
        var name = new TextBox { Watermark = "Tên hiển thị (để trống = tên module / tab)", MinWidth = 260 };
        void Tabs() { var m = mods[Math.Max(0, cm.SelectedIndex)]; ct.ItemsSource = new[] { "(Mở tab mặc định)" }.Concat(m.Tabs).ToList(); ct.SelectedIndex = 0; }
        cm.SelectionChanged += (_, _) => Tabs(); Tabs();
        var ok = new Button { Content = "Thêm", Classes = { "primary" }, IsDefault = true }; var no = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = "Module" }); body.Children.Add(cm);
        body.Children.Add(new TextBlock { Text = "Tab trong module" }); body.Children.Add(ct);
        body.Children.Add(new TextBlock { Text = "Tên hiển thị" }); body.Children.Add(name);
        body.Children.Add(Ui.Buttons(no, ok));
        var w = Ui.Dialog("Thêm lối tắt", body, 400);
        ok.Click += (_, _) =>
        {
            var m = mods[Math.Max(0, cm.SelectedIndex)]; var tab = ct.SelectedIndex > 0 ? m.Tabs[ct.SelectedIndex - 1] : "";
            var ten = name.Text?.Trim() is { Length: > 0 } t ? t : tab.Length > 0 ? tab : m.Label;
            var l = LtLoad(); l.Add(new LoiTat(ten, m.Key, tab)); LtSave(l); w.Close();
        };
        no.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        PaintKpi();
    }
}
