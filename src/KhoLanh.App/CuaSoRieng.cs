using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Markup.Xaml.MarkupExtensions;
using Avalonia.Media;

namespace KhoLanh.App;

/// <summary>
/// Cửa sổ riêng của 1 module, tách từ thanh tab (người dùng duyệt 23/12/2026: chuyển nhanh bằng Alt + Tab, xếp cạnh nhau để so sánh dữ liệu).
/// KHÔNG có cửa sổ chủ (owner) → có nút riêng trên thanh tác vụ, Alt + Tab như phần mềm riêng. Vẫn cùng tiến trình, cùng phiên đăng nhập.
/// Đóng = module quay về thanh tab. Mọi việc mở / đổi / làm mới do <see cref="MainWindow"/> (MainWindow.CuaSo.cs) điều khiển.
/// </summary>
public sealed class CuaSoRieng : Window
{
    internal MainWindow Main { get; }
    internal string Key { get; }
    /// <summary>Mốc dữ liệu lúc trang ĐỌC (như bộ giữ màn hình) — về lại tab thì theo mốc này mà biết trang còn mới không.</summary>
    internal long Seq = -2;
    internal Dictionary<string, long>? Vers;
    /// <summary>Database đã đổi mà trang chưa đọc lại.</summary>
    internal readonly HashSet<string> Late = new(StringComparer.Ordinal);
    internal DateTime ReloadAt = DateTime.MinValue;

    internal readonly ContentControl Host = new() { Name = "PageHost", Margin = new Thickness(12, 6, 12, 8) };   // tên PageHost: ghi chú dài được thu vào nút ⓘ (HintTrim)
    private readonly LayoutTransformControl _zoom;
    private readonly Button _help;
    private readonly string _ten;

    internal Control? Trang => Host.Content as Control;

    internal CuaSoRieng(MainWindow main, string key, string ten, string icon)
    {
        Main = main; Key = key; _ten = ten;
        Icon = main.Icon; Width = 1100; Height = 700; MinWidth = 640; MinHeight = 420;
        WindowStartupLocation = WindowStartupLocation.CenterScreen;
        this[!BackgroundProperty] = new DynamicResourceExtension("PageBg");

        var left = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center };
        left.Children.Add(Controls.Icon.Make(icon, 15));
        left.Children.Add(new TextBlock { Text = ten, FontWeight = FontWeight.Bold, FontSize = 14, VerticalAlignment = VerticalAlignment.Center });
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, VerticalAlignment = VerticalAlignment.Center };
        Button Nut(string text, string ic, string tip, Action click)
        {
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            sp.Children.Add(Controls.Icon.Make(ic, 14));
            if (text.Length > 0) sp.Children.Add(new TextBlock { Text = text, VerticalAlignment = VerticalAlignment.Center });
            var b = new Button { Classes = { "topnav" }, Content = sp }; ToolTip.SetTip(b, tip); b.Click += (_, _) => click(); right.Children.Add(b); return b;
        }
        Nut("Cạnh nhau", "compare", "Xếp cửa sổ chính bên trái, cửa sổ này bên phải để so sánh", () => main.XepCanhNhau(this));
        Nut("Làm mới", "refresh", "Đọc lại dữ liệu của cửa sổ này", () => _ = main.LamMoiCuaSoAsync(this));
        Nut("Về thanh tab", "layers", "Đóng cửa sổ này, module quay về thanh tab (Ctrl + W)", Close);
        _help = Nut("", "info", "Hướng dẫn màn hình này", Help);
        DockPanel.SetDock(right, Dock.Right);
        var row = new DockPanel { LastChildFill = true }; row.Children.Add(right); row.Children.Add(left);
        var bar = new Border { Height = 32, Padding = new Thickness(12, 0, 6, 0), BorderThickness = new Thickness(0, 0, 0, 1), Child = row };
        bar[!Border.BackgroundProperty] = new DynamicResourceExtension("CardBg");
        bar[!Border.BorderBrushProperty] = new DynamicResourceExtension("Border");
        DockPanel.SetDock(bar, Dock.Top);
        var root = new DockPanel(); root.Children.Add(bar); root.Children.Add(new Controls.FillScroll(Host));
        Content = _zoom = new LayoutTransformControl { Child = root };
        ApplyZoom(); PaintTitle(false);
    }

    internal void ApplyZoom() => _zoom.LayoutTransform = Math.Abs(AppTheme.Scale - 1) < 0.001 ? null : new ScaleTransform(AppTheme.Scale, AppTheme.Scale);

    /// <summary>Tên module đứng TRƯỚC để thấy ngay ở Alt + Tab / thanh tác vụ; ● = còn phần chưa lưu.</summary>
    internal void PaintTitle(bool chuaLuu)
    {
        var t = (chuaLuu ? "● " : "") + _ten + " — Kho Lạnh";
        if (Title != t) Title = t;
    }

    internal void HienLen()
    {
        if (!IsVisible) Show();
        if (WindowState == WindowState.Minimized) WindowState = WindowState.Normal;
        Activate();
    }

    internal void RoiO() { Host.Focusable = true; Host.Focus(); }

    private void Help()
    {
        var hints = Trang is { } v ? Controls.HintTrim.Collect(v) : new List<string>();
        if (Trang is IPage { Subtitle: { Length: > 0 } sub }) hints.Insert(0, sub);
        new Flyout { Placement = PlacementMode.BottomEdgeAlignedRight, Content = Controls.HintTrim.Panel(hints) }.ShowAt(_help);
    }

    /// <summary>Vị trí + cỡ khung nội dung khi chiếm nửa trái / phải vùng làm việc (điểm ảnh thật <paramref name="wa"/>, tỷ lệ màn hình <paramref name="scale"/>).
    /// Windows 10/11 có viền vô hình ở trái / phải / đáy (<paramref name="vien"/> mỗi bên, tính trong cỡ khung) → nới ra để 2 cửa sổ sát nhau.</summary>
    internal static (PixelPoint Pos, Size Client) NuaManHinh(PixelRect wa, bool phai, double scale, double vien, double tieuDe)
    {
        var half = wa.Width / 2; var x = wa.X + (phai ? wa.Width - half : 0);
        return (new PixelPoint(x - (int)Math.Round(vien * scale), wa.Y), new Size(half / scale, wa.Height / scale - tieuDe));
    }

    /// <summary>Đặt cửa sổ vào nửa màn hình (gọi sau khi đã ở WindowState.Normal).</summary>
    internal static void DatNua(Window w, PixelRect wa, bool phai, double scale)
    {
        double vien = 0, tieuDe = 0;
        if (w.FrameSize is { } f)
        {
            var ngang = Math.Max(0, f.Width - w.ClientSize.Width);
            if (OperatingSystem.IsWindows()) vien = ngang / 2;
            tieuDe = Math.Max(0, f.Height - w.ClientSize.Height - vien);
        }
        var (pos, size) = NuaManHinh(wa, phai, scale, vien, tieuDe);
        w.Position = pos; w.Width = size.Width; w.Height = size.Height;
    }
}
