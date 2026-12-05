using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KhoLanh.App.Controls;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.328: Trung tâm đồng bộ (trước là khung bật ra khi bấm nhãn trạng thái ở thanh menu trên cùng) — nay là tab «Đồng bộ» của Trợ lý hệ thống.
/// Hiện từng kênh: dữ liệu (5 mức, <see cref="SyncStatus"/>), sổ chờ gửi, xung đột, điện thoại, sao lưu Drive + nút Gửi ngay / Xử lý / Đồng bộ ngay.
/// Tự cập nhật mỗi 5 giây và khi LAN đổi trạng thái (chỉ khi đang gắn vào màn hình).
/// </summary>
public sealed class TrungTamDongBoView : UserControl
{
    private readonly StackPanel _panel = new() { Spacing = 10, Margin = new Thickness(14, 12, 16, 12), MaxWidth = 640, HorizontalAlignment = HorizontalAlignment.Left };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(5) };

    public TrungTamDongBoView()
    {
        Content = new ScrollViewer { Content = _panel, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
        _timer.Tick += (_, _) => Paint();
        AttachedToVisualTree += (_, _) => { App.Services.Lan.Changed -= OnChanged; App.Services.Lan.Changed += OnChanged; _timer.Start(); Paint(); };
        DetachedFromVisualTree += (_, _) => { App.Services.Lan.Changed -= OnChanged; _timer.Stop(); };
    }

    private void OnChanged() => Dispatcher.UIThread.Post(Paint);

    private static string Color(string muc) => muc switch { "ok" => "#1E7B4A", "warn" => "#9A5B00", "bad" => "#B42318", _ => "#8A97A6" };

    private void Paint()
    {
        var sv = App.Services;
        var lan = sv.Lan;
        var st = lan.SyncState();
        _panel.Children.Clear();
        _panel.Children.Add(new TextBlock { Text = "Trung tâm đồng bộ", FontSize = 15, FontWeight = FontWeight.Bold });
        Control Row(string name, string value, string muc, Control? action = null)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto") };
            g.Children.Add(new Avalonia.Controls.Shapes.Ellipse { Width = 9, Height = 9, Margin = new Thickness(0, 0, 8, 0), VerticalAlignment = VerticalAlignment.Center, Fill = AppTheme.Brush(Color(muc)) });
            var t = new StackPanel { Spacing = 1 };
            t.Children.Add(new TextBlock { Text = name, FontWeight = FontWeight.SemiBold });
            t.Children.Add(new TextBlock { Text = value, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, MaxWidth = 420, Tag = "keep" });
            Grid.SetColumn(t, 1); g.Children.Add(t);
            if (action is not null) { Grid.SetColumn(action, 2); g.Children.Add(action); }
            return g;
        }
        _panel.Children.Add(Row("Dữ liệu", st.Label + " — " + st.Detail, st.Muc));
        if (lan.Enabled)
        {
            var pend = lan.PendingCount();
            var send = new Button { Content = "Gửi ngay", Classes = { "ghost" } };
            send.Click += (_, _) => { lan.RetryNow(); Paint(); };
            _panel.Children.Add(Row("Sổ chờ gửi", pend == 0 ? "Không có thay đổi chờ gửi." : $"{pend} bảng đang chờ gửi lên máy chủ.", pend == 0 ? "ok" : "warn", pend > 0 || !lan.Online ? send : null));
            var cf = lan.ConflictCount();
            var go = new Button { Content = "Xử lý →", Classes = { "ghost" } };
            go.Click += (_, _) => MainWindow.Of(this)?.Navigate("lan");
            _panel.Children.Add(Row("Xung đột", cf == 0 ? (lan.MergedCount() > 0 ? $"Không có mục cần chọn ({lan.MergedCount()} mục đã tự gộp xong, chỉ để xem lại)." : "Không có.") : Roles.IsAdmin(sv.Session.Role) ? $"{cf} mục cần chọn bản đúng (2 máy cùng sửa hoặc nạp lại cả bảng) — mở xem có gợi ý." : $"{cf} mục — đã báo Quản trị xử lý.", cf == 0 ? "ok" : "bad", cf > 0 && Roles.IsAdmin(sv.Session.Role) ? go : null));
        }
        try
        {
            var t = sv.HeThong.Build();
            _panel.Children.Add(Row("Điện thoại", !t.DtNoi ? "Chưa bật đồng bộ." : t.DtLoi.Length > 0 ? "Lỗi: " + t.DtLoi : "Tự đồng bộ: " + t.DtAuto + (t.DtLan.Length > 0 ? " · " + t.DtLan : ""), !t.DtNoi ? "info" : t.DtLoi.Length > 0 ? "bad" : "ok"));
            _panel.Children.Add(Row("Sao lưu Drive", !t.DriveDn ? "Chưa đăng nhập Gmail sao lưu." : t.DriveLoi.Length > 0 ? "Lỗi: " + t.DriveLoi : "Sao lưu mỗi " + t.DriveGio + " giờ" + (t.DriveLan.Length > 0 ? " · lần cuối " + (HtTrangThai.Parse(t.DriveLan)?.ToLocalTime().ToString("dd/MM HH:mm") ?? "") : ""),
                !t.DriveDn ? "info" : t.DriveLoi.Length > 0 ? "bad" : "ok"));
        }
        catch { }
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 6, 0, 0) };
        var sync = new Button { Content = "↻ Đồng bộ ngay", Classes = { "primary" } };
        sync.Click += (_, _) => { lan.RetryNow(); Paint(); };
        var open = new Button { Content = "Mở Đồng bộ & sao lưu" };
        open.Click += (_, _) => MainWindow.Of(this)?.Navigate("lan");
        bar.Children.Add(sync); bar.Children.Add(open);
        _panel.Children.Add(bar);
    }
}
