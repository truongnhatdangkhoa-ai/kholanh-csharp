using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.465 (người dùng duyệt mẫu https://claude.ai/artifact/7amJe7VoAMLV8MRf8mGKMw): danh sách bên TRÁI, chi tiết bên PHẢI, cả hai cao hết trang
/// nên không phải kéo trang (trước 1.465 xếp trên – dưới, màn hình 1366 không đủ chỗ cho 2 bảng). <see cref="Mode"/> đặt lên thanh công cụ:
/// Danh sách (đủ cột) · Cả hai · Chi tiết. Bấm đúp 1 dòng = mở rộng chi tiết; ▲ ▼ đổi dòng ngay trên bảng chi tiết.
/// Chế độ và bề rộng nhớ theo khóa trong phiên.
/// </summary>
public sealed class DanhSachChiTiet : Grid
{
    public const int DanhSach = 0, CaHai = 1, ChiTiet = 2;
    /// <summary>Danh sách rộng từ mức này trở lên thì hiện đủ cột.</summary>
    private const double DuCot = 640;
    private static readonly Dictionary<string, (int Mode, double Width)> Mem = new();

    private readonly string _key;
    private readonly double _defWidth;
    private readonly SheetGrid _list;
    private readonly Control _left, _right;
    private readonly GridSplitter _split;
    private readonly TextBlock _title = new() { FontSize = 14.5, FontWeight = FontWeight.SemiBold, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _sub = new() { FontSize = 12, Classes = { "muted" }, TextTrimming = TextTrimming.CharacterEllipsis };
    private readonly TextBlock _sum = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _pillText = new();
    private readonly Border _pill;
    private readonly Button _up, _down;
    private bool? _full;

    /// <summary>Nút gạt Danh sách | Cả hai | Chi tiết — View đặt lên thanh công cụ.</summary>
    public Seg Mode { get; } = new("Danh sách", "Cả hai", "Chi tiết");
    /// <summary>Danh sách đang đủ rộng để hiện mọi cột.</summary>
    public bool Full => _full == true;
    /// <summary>Đổi giữa gọn / đủ cột → View đặt lại bề rộng cột danh sách.</summary>
    public event Action? FullChanged;
    internal Button Up => _up;
    internal Button Down => _down;
    internal string TitleText => _title.Text ?? "";
    internal string SumText => _sum.Text ?? "";

    public DanhSachChiTiet(string key, SheetGrid list, SheetGrid detail, double listWidth)
    {
        _key = key; _list = list; _defWidth = listWidth;
        ColumnDefinitions = new ColumnDefinitions("*,Auto,*");
        _left = Frame(list);
        _split = new GridSplitter { ResizeDirection = GridResizeDirection.Columns, Width = 8, Background = Brushes.Transparent, Cursor = new Cursor(StandardCursorType.SizeWestEast) };
        ToolTip.SetTip(_split, "Kéo để đổi chiều rộng 2 bảng");
        _split.DragCompleted += (_, _) => { Remember(CaHai, ColumnDefinitions[0].ActualWidth); UpdateFull(); };

        _up = Arrow("▲", "Dòng trên trong danh sách", -1); _down = Arrow("▼", "Dòng dưới trong danh sách", 1);
        _pill = new Border { Classes = { "pill" }, Child = _pillText, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
        var arrows = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, VerticalAlignment = VerticalAlignment.Center, Children = { _up, _down } };
        var text = new StackPanel { VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0), Children = { _title, _sub } };
        var right = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, Children = { _pill, _sum } };
        var head = new DockPanel { Height = 42, Margin = new Thickness(8, 0) };
        SetDock(arrows, Dock.Left); SetDock(right, Dock.Right);
        head.Children.Add(arrows); head.Children.Add(right); head.Children.Add(text);
        var headBox = new Border { BorderBrush = AppTheme.Brush("#D5DEE8"), BorderThickness = new Thickness(0, 0, 0, 1), Background = AppTheme.Card, Child = head };
        var box = new DockPanel(); SetDock(headBox, Dock.Top);
        box.Children.Add(headBox); box.Children.Add(detail);
        _right = Frame(box);

        SetColumn(_left, 0); SetColumn(_split, 1); SetColumn(_right, 2);
        Children.Add(_left); Children.Add(_split); Children.Add(_right);

        Mode.SetTip(DanhSach, "Chỉ danh sách, đủ cột"); Mode.SetTip(CaHai, "Danh sách bên trái, chi tiết bên phải"); Mode.SetTip(ChiTiet, "Chi tiết chiếm cả màn hình (hoặc bấm đúp 1 dòng)");
        Mode.Changed += m => { Remember(m, null); Apply(); };
        list.DoubleTapped += (_, e) =>
        {
            if (!list.IsDataCell(e)) return;
            var r = list.Row;
            list.SetChecked(list.CheckedRows, false); list.Select(r, list.Col);
            SetMode(ChiTiet);
        };
        list.FillLast = 60; detail.FillLast = 130;
        Apply();
    }

    private static void SetDock(Control c, Dock d) => DockPanel.SetDock(c, d);
    private static Border Frame(Control c) => new() { BorderBrush = AppTheme.Brush("#D5DEE8"), BorderThickness = new Thickness(1), Child = c };
    private Button Arrow(string text, string tip, int d)
    {
        var b = new Button { Content = text, Padding = new Thickness(8, 3), FontSize = 11 };
        ToolTip.SetTip(b, tip);
        b.Click += (_, _) => { _list.SetChecked(_list.CheckedRows, false); _list.Step(d); };
        return b;
    }

    private (int Mode, double Width) Cur => Mem.TryGetValue(_key, out var m) ? m : (CaHai, _defWidth);
    private void Remember(int mode, double? width) { var c = Cur; Mem[_key] = (mode, width ?? c.Width); }
    public void SetMode(int mode) { Remember(mode, null); Apply(); }

    private void Apply()
    {
        var (mode, width) = Cur;
        Mode.Selected = mode;
        _left.IsVisible = mode != ChiTiet; _right.IsVisible = mode != DanhSach; _split.IsVisible = mode == CaHai;
        var (a, b) = (ColumnDefinitions[0], ColumnDefinitions[2]);
        a.MinWidth = mode == CaHai ? 260 : 0; b.MinWidth = mode == CaHai ? 360 : 0;
        a.Width = mode == CaHai ? new GridLength(width) : mode == DanhSach ? new GridLength(1, GridUnitType.Star) : new GridLength(0);
        b.Width = mode == DanhSach ? new GridLength(0) : new GridLength(1, GridUnitType.Star);
        UpdateFull();
    }
    private void UpdateFull()
    {
        var (mode, width) = Cur;
        var full = mode == DanhSach || (mode == CaHai && width >= DuCot);
        if (full == _full) return;
        _full = full; FullChanged?.Invoke();
    }

    /// <summary>Dòng đầu bảng chi tiết. <paramref name="many"/> = đang gộp nhiều dòng đã tích (khóa nút ▲ ▼).</summary>
    public void SetHead(string title, string sub, string sum, bool many = false, string pill = "", string pillKind = "ok")
    {
        _title.Text = title; _sub.Text = sub; _sub.IsVisible = sub.Length > 0; _sum.Text = sum;
        ToolTip.SetTip(_sub, sub.Length > 0 ? sub : null);
        _pill.IsVisible = pill.Length > 0; _pillText.Text = pill;
        foreach (var k in new[] { "ok", "warn", "info" }) _pill.Classes.Set(k, k == pillKind);
        _up.IsEnabled = !many && _list.CanStep(-1); _down.IsEnabled = !many && _list.CanStep(1);
    }
}
