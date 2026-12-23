using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.387: CẬP NHẬT PHẦN MỀM — menu riêng trong nhóm Hệ thống (người dùng: «cập nhật phần mềm tạo menu riêng»), tách từ Cài đặt máy (đã bỏ).
/// Mọi tài khoản bấm «Kiểm tra cập nhật» được (giống menu tài khoản, 1.234); Quay lại bản trước / Tự tải và cài chỉ Quản trị.
/// Kho GitHub + mã truy cập vẫn ở Hệ thống › Kết nối › Cập nhật phần mềm (GitHub).
/// </summary>
public sealed class CapNhatView : UserControl, IPage
{
    public string Title => "Cập nhật phần mềm";
    public string Subtitle => "Phiên bản đang dùng, kiểm tra / cài bản mới, quay lại bản trước. Dữ liệu giữ nguyên khi cập nhật.";

    private readonly TextBlock _version = new() { TextWrapping = TextWrapping.Wrap, Tag = "keep" };
    private readonly TextBlock _status = new() { Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Tag = "keep" };
    private readonly CheckBox _auto = new() { Content = "Tự tải và cài bản mới" };
    private readonly Button _rollback = new() { Content = "Quay lại bản trước" };
    private bool _loading;

    public CapNhatView()
    {
        var s = App.Services; var u = s.Updates;
        var admin = Roles.IsAdmin(s.Session.Role);
        var check = new Button { Content = "Kiểm tra cập nhật", Classes = { "primary" } };
        ToolTip.SetTip(check, "Phần mềm tự hỏi GitHub lúc mở và mỗi 30 phút, tải ngầm bản mới; dữ liệu giữ nguyên.");
        check.Click += OnCheck;
        _rollback.Click += OnRollback;
        _rollback.IsVisible = admin && AppUpdater.HasPrevious;
        _loading = true; _auto.IsChecked = u.Auto; _loading = false;
        _auto.IsEnabled = admin;
        if (!admin) ToolTip.SetTip(_auto, "Chỉ Quản trị đổi được.");
        _auto.IsCheckedChanged += OnAuto;
        _status.PropertyChanged += (_, e) => { if (e.Property == TextBlock.TextProperty) _status.IsVisible = !string.IsNullOrEmpty(_status.Text); };
        _status.IsVisible = false;
        PaintVersion();

        var head = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto") };
        head.Children.Add(new TextBlock { Text = "Cập nhật phần mềm", Classes = { "section" }, VerticalAlignment = VerticalAlignment.Center });
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _rollback, check } };
        Grid.SetColumn(btns, 1); head.Children.Add(btns);
        var card = new Border { Classes = { "card" }, Child = new StackPanel { Spacing = 8, Children =
        {
            head, _version, _auto, _status,
            new TextBlock { Classes = { "muted" }, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Tag = "keep",
                Text = "Kho GitHub và mã truy cập dùng để tải bản mới: Hệ thống › Kết nối." },
        } } };
        Content = new ScrollViewer { Content = new StackPanel { Spacing = 12, Width = 720, HorizontalAlignment = HorizontalAlignment.Left, Margin = new Thickness(0, 0, 6, 0), Children = { card } } };
        AttachedToVisualTree += (_, _) => { AppUpdater.Progress -= OnProgress; AppUpdater.Progress += OnProgress; PaintVersion(); };
        DetachedFromVisualTree += (_, _) => AppUpdater.Progress -= OnProgress;
    }

    private void PaintVersion()
    {
        var u = App.Services.Updates;
        _version.Text = $"Đang dùng bản {UpdateService.Current}" + (AppUpdater.StagedVersion is { } sv ? $" · đã tải sẵn bản {sv}, chờ áp dụng" : "")
                        + (u.LastCheck.Length > 0 ? $" · lần hỏi gần nhất {u.LastCheck}" : "");
    }

    private void OnProgress(string msg) => Avalonia.Threading.Dispatcher.UIThread.Post(() => _status.Text = msg);

    private async void OnAuto(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (_loading) return;
        var u = App.Services.Updates; var on = _auto.IsChecked == true;
        if (await Ui.Run(this, () => u.SaveConfig(u.Repo, null, on)))
            _status.Text = on ? "Đã bật tự cập nhật." : "Đã tắt tự cập nhật.";
    }

    private async void OnCheck(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        Version? v = null;
        if (!await Ui.RunAsync(this, async () => v = await AppUpdater.CheckAndStageAsync(quiet: false))) { PaintVersion(); return; }
        PaintVersion();
        if (v is not null && await Ui.Confirm(this, $"Đã tải xong bản {v}. Cập nhật ngay (phần mềm tự mở lại, dữ liệu giữ nguyên)?", "Cập nhật phần mềm", "Cập nhật ngay") && await MainWindow.ChoThoat(this, "Cập nhật"))
        {
            if (await Ui.Run(this, () => { if (!AppUpdater.ApplyAndRestart()) throw new BusinessException("Không áp dụng được bản mới — thử lại sau khi mở lại phần mềm."); }))
                AppUpdater.ExitForUpdate();
        }
    }

    private async void OnRollback(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        if (!await Ui.Confirm(this, "Quay lại bản phần mềm trước lần cập nhật gần nhất? Phần mềm sẽ tự mở lại. Dữ liệu giữ nguyên.", "Quay lại bản trước", "Quay lại") || !await MainWindow.ChoThoat(this, "Quay lại bản trước")) return;
        if (await Ui.Run(this, () => { if (!AppUpdater.RollbackAndRestart()) throw new BusinessException("Không còn bản trước để quay lại."); }))
            AppUpdater.ExitForUpdate();
    }
}
