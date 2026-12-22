using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.461: ĐỊNH DẠNG Ô dùng chung cho các trang nhập kiểu Excel (Nhập kiểm kê, Gia công, Ghi chú): đậm / nghiêng / gạch chân / gạch ngang, màu nền, màu chữ,
/// menu chuột phải «Tô màu ô», phím Ctrl+B / I / U. Tách từ <c>EntryView</c>: sửa / thêm ở đây thì mọi module cùng có; nút và bố cục do từng module tự đặt.
/// Kiểu lưu ở cột ẩn <see cref="EntryService.ColorKey"/> của bảng (xem <see cref="CellColors"/>).
/// </summary>
public sealed class DinhDangO
{
    /// <summary>Các nút của module (module tự đặt chỗ).</summary>
    public sealed record Nut(ToggleButton Bold, ToggleButton Italic, ToggleButton Under, ToggleButton Strike, Button FillQuick, Button FillMenu, Button TextQuick, Button TextMenu);

    /// <summary>Bộ nút mặc định cho module dựng giao diện bằng code.</summary>
    public static Nut TaoNut()
    {
        ToggleButton T(object content, string tip) { var b = new ToggleButton { Content = content, Padding = new Thickness(9, 0), MinWidth = 0 }; ToolTip.SetTip(b, tip); return b; }
        Button B(double pad, string? tip = null) { var b = new Button { Padding = new Thickness(pad, 0), MinWidth = 0 }; if (tip is not null) ToolTip.SetTip(b, tip); return b; }
        var bold = T("B", "In đậm (Ctrl+B)"); bold.FontWeight = FontWeight.Bold;
        var italic = T("I", "In nghiêng (Ctrl+I)"); italic.FontStyle = FontStyle.Italic;
        return new(bold, italic, T(new TextBlock { Text = "U", TextDecorations = TextDecorations.Underline }, "Gạch chân (Ctrl+U)"),
            T(new TextBlock { Text = "S", TextDecorations = TextDecorations.Strikethrough }, "Gạch ngang chữ"),
            B(8), B(3, "Chọn màu nền các ô đang chọn (cũng có ở chuột phải)"), B(8), B(3, "Chọn màu chữ các ô đang chọn (cũng có ở chuột phải)"));
    }

    private readonly Control _owner;
    private readonly SheetGrid _grid;
    private readonly GridModel _model;
    private readonly Func<bool> _canEdit;
    private readonly Nut _b;

    /// <param name="owner">Màn hình chứa bảng (nhận phím tắt, chủ hộp thoại).</param>
    /// <param name="canEdit">Đang có trang và được sửa.</param>
    /// <param name="keysOn">Có nhận Ctrl+B / I / U không.</param>
    public DinhDangO(Control owner, SheetGrid grid, Func<bool> canEdit, Func<bool> keysOn, Nut nut)
    {
        _owner = owner; _grid = grid; _model = grid.Model; _canEdit = canEdit; _b = nut;
        _grid.AddMenuItems(ColorMenu());
        _b.FillMenu.Flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ((Flyout)_b.FillMenu.Flyout).Content = ColorPalette(false);
        _b.TextMenu.Flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ((Flyout)_b.TextMenu.Flyout).Content = ColorPalette(true);
        _b.FillQuick.Click += (_, _) => { if (LastColor(false) is { } c) PaintSelection(c, false); };
        _b.TextQuick.Click += (_, _) => { if (LastColor(true) is { } c) PaintSelection(c, true); };
        _b.FillMenu.Content = Icon.Make("chevron-down", 12); _b.TextMenu.Content = Icon.Make("chevron-down", 12);
        _grid.CellStyle = (r, c) => c < _model.ColCount && r < _model.RowCount ? CellColors.StyleFlags(_model.Get(r, ColorCol), _model.Columns[c].Key) : 0;
        _b.Bold.Click += (_, _) => ToggleStyle(CellColors.Bold, _b.Bold);
        _b.Italic.Click += (_, _) => ToggleStyle(CellColors.Italic, _b.Italic);
        _b.Under.Click += (_, _) => ToggleStyle(CellColors.Underline, _b.Under);
        _b.Strike.Click += (_, _) => ToggleStyle(CellColors.Strike, _b.Strike);
        _grid.SelectionChanged += SyncStyleButtons;
        owner.AddHandler(InputElement.KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Control || !_canEdit() || !keysOn()) return;
            ToggleButton? b = e.Key == Key.B ? _b.Bold : e.Key == Key.I ? _b.Italic : e.Key == Key.U ? _b.Under : null;
            if (b is null) return;
            b.IsChecked = b.IsChecked != true; b.RaiseEvent(new RoutedEventArgs(Button.ClickEvent)); e.Handled = true;
        }, RoutingStrategies.Tunnel);
        RefreshQuick();
    }

    private int ColorCol => _model.Columns.FindIndex(c => c.Key == EntryService.ColorKey);

    /// <summary>Màu nền người dùng tô cho ô (null = không tô).</summary>
    public IBrush? Nen(int r, int c)
    {
        if (c < 0 || c >= _model.ColCount || r < 0 || r >= _model.RowCount) return null;
        var bg = _model.Get(r, ColorCol);
        return bg.Length > 0 && CellColors.Codes(bg).TryGetValue(_model.Columns[c].Key, out var code) && CellColors.Hex(code) is { } hex ? AppTheme.Brush(hex) : null;
    }
    /// <summary>Màu chữ người dùng chọn cho ô (null = mặc định).</summary>
    public IBrush? Chu(int r, int c)
    {
        if (c < 0 || c >= _model.ColCount || r < 0 || r >= _model.RowCount) return null;
        var bg = _model.Get(r, ColorCol);
        return bg.Length > 0 && CellColors.FgHex(bg, _model.Columns[c].Key) is { } hex ? AppTheme.Brush(hex) : null;
    }

    public void PaintSelection(string code, bool fg = false)
    {
        if (!_canEdit()) return;
        var cc = ColorCol;
        if (cc < 0) return;
        var cells = new List<(int, int, string)>();
        var limit = Math.Max(_model.RowCount, _model.UsedRows()) + 50;
        var cur = new Dictionary<int, string>();
        foreach (var vs in _grid.AllSel())   // 1.272: nhiều vùng rời nhau (Ctrl + bấm) — theo dòng ĐANG HIỆN, bảng đang sắp xếp / lọc thì dòng chọn không liền nhau trong dữ liệu
        {
            var keys = Enumerable.Range(vs.C1, vs.Cols).Where(c => c < _model.ColCount && c != cc).Select(c => _model.Columns[c].Key).ToList();
            if (keys.Count == 0) continue;
            foreach (var r in Enumerable.Range(Math.Max(0, vs.R1), Math.Max(0, vs.Rows)).Select(_grid.ToModel).Where(r => r >= 0 && r <= limit))
            {
                var old = cur.TryGetValue(r, out var o) ? o : _model.Get(r, cc);
                cur[r] = fg ? CellColors.SetFg(old, keys, code) : CellColors.Set(old, keys, code);
            }
        }
        foreach (var (r, nv) in cur) if (nv != _model.Get(r, cc) && (r < _model.RowCount || nv.Length > 0)) cells.Add((r, cc, nv));
        _model.SetCells(cells, force: true);
        _grid.Focus();
    }

    /// <summary>1.291: bật / tắt kiểu chữ (đậm / nghiêng / gạch chân / gạch ngang) cho các ô đang chọn — như Excel: nếu ô đầu đã có kiểu thì tắt cho tất cả.</summary>
    private void ToggleStyle(string prefix, ToggleButton btn)
    {
        if (!_canEdit()) { btn.IsChecked = false; return; }
        var cc = ColorCol;
        if (cc < 0) return;
        var on = btn.IsChecked == true;
        var cur = new Dictionary<int, string>();
        var limit = Math.Max(_model.RowCount, _model.UsedRows()) + 50;
        foreach (var vs in _grid.AllSel())
        {
            var keys = Enumerable.Range(vs.C1, vs.Cols).Where(c => c < _model.ColCount && c != cc).Select(c => _model.Columns[c].Key).ToList();
            foreach (var r in Enumerable.Range(Math.Max(0, vs.R1), Math.Max(0, vs.Rows)).Select(_grid.ToModel).Where(r => r >= 0 && r <= limit))
            {
                var old = cur.TryGetValue(r, out var o) ? o : _model.Get(r, cc);
                cur[r] = CellColors.SetStyle(old, keys, prefix, on);
            }
        }
        var cells = new List<(int, int, string)>();
        foreach (var (r, nv) in cur) if (nv != _model.Get(r, cc) && (r < _model.RowCount || nv.Length > 0)) cells.Add((r, cc, nv));
        _model.SetCells(cells, force: true);
        _grid.Focus();
    }

    /// <summary>Nút B / I / U / S phản ánh kiểu chữ của ô đang đứng (như Excel).</summary>
    private void SyncStyleButtons()
    {
        var cc = ColorCol; var r = _grid.Row; var c = _grid.Col;
        var f = cc >= 0 && r >= 0 && r < _model.RowCount && c >= 0 && c < _model.ColCount ? CellColors.StyleFlags(_model.Get(r, cc), _model.Columns[c].Key) : 0;
        _b.Bold.IsChecked = (f & 1) != 0; _b.Italic.IsChecked = (f & 2) != 0; _b.Under.IsChecked = (f & 4) != 0; _b.Strike.IsChecked = (f & 8) != 0;
    }

    /// <summary>1.285: bảng màu chi tiết như Excel — màu nhanh, 10 màu chủ đề × 5 sắc độ, màu chuẩn, màu gần đây, "Màu khác…" (hộp trộn màu), "Bỏ màu".</summary>
    private Control ColorPalette(bool fg)
    {
        var btn = fg ? _b.TextMenu : _b.FillMenu;
        var root = new StackPanel { Width = 258, Spacing = 2 };
        Button Swatch(string hex, string tip, Action click)
        {
            var b = new Button { Width = 22, Height = 22, Margin = new Thickness(1), Padding = new Thickness(0), MinHeight = 0, MinWidth = 0, Background = AppTheme.Brush(hex), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1) };
            ToolTip.SetTip(b, tip);
            b.Click += (_, _) => click();
            return b;
        }
        void Pick(string code) { btn.Flyout?.Hide(); if (CellColors.IsCustom(code)) NoteRecentColor(code); NoteLast(fg, code); PaintSelection(code, fg); }
        TextBlock Title(string t) => new() { Text = t, FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = AppTheme.Brush("#5D6B78"), Margin = new Thickness(2, 6, 0, 2) };

        root.Children.Add(Title("Màu nhanh"));
        var quick = new WrapPanel();
        foreach (var (code, name, hex) in CellColors.Palette) { var c0 = code; quick.Children.Add(Swatch(hex, name, () => Pick(c0))); }
        root.Children.Add(quick);

        root.Children.Add(Title("Màu chủ đề"));
        var theme = new UniformGrid { Columns = 10 };
        foreach (var (name, hex) in CellColors.ThemeColors) { var h0 = hex; theme.Children.Add(Swatch(hex, name + " " + hex, () => Pick(h0))); }
        root.Children.Add(theme);
        var shades = new UniformGrid { Columns = 10 };
        for (var row = 0; row < 5; row++)
            foreach (var (name, hex) in CellColors.ThemeColors) { var h = CellColors.Shades(hex)[row]; shades.Children.Add(Swatch(h, name + " " + h, () => Pick(h))); }
        root.Children.Add(shades);

        root.Children.Add(Title("Màu chuẩn"));
        var std = new UniformGrid { Columns = 10 };
        foreach (var (name, hex) in CellColors.StandardColors) { var h0 = hex; std.Children.Add(Swatch(hex, name + " " + hex, () => Pick(h0))); }
        root.Children.Add(std);

        var recentTitle = Title("Màu gần đây"); var recent = new WrapPanel();
        void FillRecent()
        {
            recent.Children.Clear();
            var list = RecentColors();
            recentTitle.IsVisible = recent.IsVisible = list.Count > 0;
            foreach (var h in list) { var h0 = h; recent.Children.Add(Swatch(h, h, () => Pick(h0))); }
        }
        root.Children.Add(recentTitle); root.Children.Add(recent);
        btn.Flyout!.Opened += (_, _) => FillRecent();
        FillRecent();

        var more = new Button { Content = "Màu khác…", Classes = { "ghost" }, Margin = new Thickness(0, 8, 0, 0), HorizontalAlignment = HorizontalAlignment.Stretch };
        more.Click += async (_, _) =>
        {
            btn.Flyout?.Hide();
            if (await MixColorDialog() is { } hex) { NoteRecentColor(hex); NoteLast(fg, hex); PaintSelection(hex, fg); }
        };
        var clear = new Button { Content = fg ? "Bỏ màu chữ" : "Bỏ màu", Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Stretch };
        clear.Click += (_, _) => { btn.Flyout?.Hide(); PaintSelection("", fg); };
        root.Children.Add(more); root.Children.Add(clear);
        return root;
    }

    // 1.290: màu vừa dùng (nền / chữ) hiện thành ô nhỏ ngoài thanh công cụ — bấm 1 lần để tô lại ngay
    private static string LastKey(bool fg) => fg ? "ui_mau_chu_cuoi" : "ui_mau_nen_cuoi";
    private static string? LastColor(bool fg)
    {
        try { var v = App.Services.Settings.Get(LastKey(fg)); return CellColors.Hex(v) is null ? null : v; } catch { return null; }
    }
    private void NoteLast(bool fg, string code)
    {
        if (string.IsNullOrEmpty(code)) return;
        try { App.Services.Settings.Set(LastKey(fg), code); } catch { }
        RefreshQuick();
    }
    private void RefreshQuick()
    {
        void One(Button b, bool fg)
        {
            var c = LastColor(fg); var hex = c is null ? null : CellColors.Hex(c);
            var bar = new Border { Height = 4, Width = 18, Background = AppTheme.Brush(hex ?? (fg ? "#E02020" : "#FFEB9C")), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(hex is null && !fg ? 1 : 0) };
            Control glyph = fg ? new TextBlock { Text = "A", FontWeight = FontWeight.Bold, FontSize = 15, HorizontalAlignment = HorizontalAlignment.Center } : Icon.Make("paint", 16);
            var sp = new StackPanel { Spacing = 1, VerticalAlignment = VerticalAlignment.Center };
            sp.Children.Add(glyph); sp.Children.Add(bar); b.Content = sp;
            ToolTip.SetTip(b, (fg ? "Màu chữ" : "Màu nền") + ": bấm để dùng màu vừa chọn" + (hex is null ? " (chưa chọn — bấm mũi tên bên cạnh)" : " " + hex));
        }
        One(_b.FillQuick, false); One(_b.TextQuick, true);
    }

    private const string RecentKey = "ui_mau_gan_day";
    private static List<string> RecentColors()
    {
        try { return App.Services.Settings.Get(RecentKey).Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries).Where(CellColors.IsCustom).Take(10).ToList(); }
        catch { return new(); }
    }
    private static void NoteRecentColor(string hex)
    {
        try
        {
            var l = RecentColors(); l.RemoveAll(x => x.Equals(hex, StringComparison.OrdinalIgnoreCase)); l.Insert(0, hex.ToUpperInvariant());
            App.Services.Settings.Set(RecentKey, string.Join(",", l.Take(10)));
        }
        catch { /* chỉ là tiện ích */ }
    }

    /// <summary>Hộp "Màu khác": gõ mã #RRGGBB hoặc kéo 3 thanh Đỏ / Xanh lá / Xanh dương; trả "#RRGGBB" hoặc null.</summary>
    private async Task<string?> MixColorDialog()
    {
        string? result = null;
        var cur = CellColors.NormHex(RecentColors().FirstOrDefault()) ?? "#FFEB9C";
        var hexBox = new TextBox { Text = cur, Width = 110 };
        var prev = new Border { Width = 70, Height = 32, CornerRadius = new CornerRadius(4), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1) };
        Slider Sl(string name, out TextBlock lab)
        {
            var l = new TextBlock { Text = name, Width = 70, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center };
            lab = l;
            return new Slider { Minimum = 0, Maximum = 255, Width = 230, SmallChange = 1, LargeChange = 16 };
        }
        var sr = Sl("Đỏ", out _); var sg = Sl("Xanh lá", out _); var sb = Sl("Xanh dương", out _);
        var busy = false;
        void FromHex()
        {
            if (busy) return; busy = true;
            if (CellColors.NormHex(hexBox.Text) is { } h)
            {
                sr.Value = Convert.ToInt32(h.Substring(1, 2), 16); sg.Value = Convert.ToInt32(h.Substring(3, 2), 16); sb.Value = Convert.ToInt32(h.Substring(5, 2), 16);
                prev.Background = AppTheme.Brush(h);
            }
            busy = false;
        }
        void FromSliders()
        {
            if (busy) return; busy = true;
            var h = $"#{(int)sr.Value:X2}{(int)sg.Value:X2}{(int)sb.Value:X2}";
            hexBox.Text = h; prev.Background = AppTheme.Brush(h);
            busy = false;
        }
        hexBox.TextChanged += (_, _) => FromHex();
        foreach (var s in new[] { sr, sg, sb }) s.PropertyChanged += (_, e) => { if (e.Property == Slider.ValueProperty) FromSliders(); };
        Control Line(string t, Slider s) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = t, Width = 74, VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, s } };
        var ok = new Button { Content = "Tô màu", IsDefault = true, Classes = { "primary" } };
        var no = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = "Chọn màu nền cho các ô đang chọn", TextWrapping = TextWrapping.Wrap },
            new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = "Mã màu", VerticalAlignment = Avalonia.Layout.VerticalAlignment.Center }, hexBox, prev } },
            Line("Đỏ", sr), Line("Xanh lá", sg), Line("Xanh dương", sb),
            Ui.Buttons(no, ok),
        } };
        var w = Ui.Dialog("Màu khác", body, 400);
        ok.Click += (_, _) => { result = CellColors.NormHex(hexBox.Text); if (result is not null) w.Close(); };
        no.Click += (_, _) => w.Close();
        FromHex();
        await Ui.Show(_owner, w);
        return result;
    }

    private MenuItem ColorMenu()
    {
        var m = new MenuItem { Header = "Tô màu ô" };
        var mt = new MenuItem { Header = "Tô màu chữ" };
        foreach (var (code, name, hex) in CellColors.StandardColors.Select(x => (x.Hex, x.Name, x.Hex)))
        {
            var c0 = code;
            var it2 = new MenuItem { Header = name, Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = AppTheme.Brush(hex), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1) } };
            it2.Click += (_, _) => { NoteLast(true, c0); PaintSelection(c0, true); };
            mt.Items.Add(it2);
        }
        mt.Items.Add(new Separator());
        var fullT = new MenuItem { Header = "Bảng màu chữ chi tiết…" }; fullT.Click += (_, _) => _b.TextMenu.Flyout?.ShowAt(_b.TextMenu); mt.Items.Add(fullT);
        var clrT = new MenuItem { Header = "Bỏ màu chữ" }; clrT.Click += (_, _) => PaintSelection("", true); mt.Items.Add(clrT);
        foreach (var (code, name, hex) in CellColors.Palette)
        {
            var c0 = code;
            var it = new MenuItem { Header = name, Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = AppTheme.Brush(hex), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1) } };
            it.Click += (_, _) => { NoteLast(false, c0); PaintSelection(c0); };
            m.Items.Add(it);
        }
        m.Items.Add(new Separator());
        var full = new MenuItem { Header = "Bảng màu chi tiết…" }; full.Click += (_, _) => _b.FillMenu.Flyout?.ShowAt(_b.FillMenu); m.Items.Add(full);
        var clr = new MenuItem { Header = "Bỏ màu" }; clr.Click += (_, _) => PaintSelection(""); m.Items.Add(clr);
        m.Items.Add(new Separator()); m.Items.Add(mt);
        return m;
    }
}
