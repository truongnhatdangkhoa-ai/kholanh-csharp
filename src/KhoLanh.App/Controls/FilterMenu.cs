using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Templates;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Styling;
using KhoLanh.Core.Grid;

namespace KhoLanh.App.Controls;

/// <summary>
/// Danh sách lọc phân tầng của một cột (mở từ nút ▾ ở tiêu đề bảng): ô tìm trong danh sách, Chọn tất cả,
/// mục theo tầng (Năm › Tháng › Ngày với cột ngày), số dòng mỗi giá trị; chỉ hiện giá trị còn lại sau bộ lọc các cột khác.
/// </summary>
internal static class FilterMenu
{
    private sealed class Node
    {
        public required FilterNode N;
        public Node? Parent;
        public List<Node> Kids = new();
        public bool Expanded;
        public bool Leaf => N.Value is not null;
        public bool On;                       // chỉ dùng cho mục lá
        public bool Match = true;             // khớp ô tìm (lá) / có lá con khớp (nhóm)
        public IEnumerable<Node> Leaves() => Leaf ? new[] { this } : Kids.SelectMany(k => k.Leaves());
        public bool? State()
        {
            if (Leaf) return On;
            var ls = Leaves().Where(l => l.Match).ToList();
            if (ls.Count == 0) return false;
            var n = ls.Count(l => l.On);
            return n == 0 ? false : n == ls.Count ? true : null;
        }
    }

    /// <param name="apply">(giá trị được giữ — null = mọi giá trị, có đặt lọc danh sách không)</param>
    public static Control Build(string header, List<FilterNode> tree, HashSet<string>? allowed,
        Action<HashSet<string>?, bool> apply, Action clearColumn, Action cancel, Action<bool?>? sort = null, bool? sortNow = null,
        Dictionary<string, int>? bgColors = null, Dictionary<string, int>? fgColors = null, (bool Fg, string Key)? colorNow = null, Action<bool, string?>? colorPick = null)
    {
        Node Wrap(FilterNode f, Node? parent)
        {
            var n = new Node { N = f, Parent = parent, Expanded = f.Level == 0 && tree.Count <= 6 };
            n.On = f.Value is null || allowed is null || allowed.Contains(f.Value);
            foreach (var k in f.Children) n.Kids.Add(Wrap(k, n));
            return n;
        }
        var roots = tree.Select(t => Wrap(t, null)).ToList();
        var all = roots.SelectMany(r => r.Leaves()).ToList();
        var searching = false;

        var list = new ListBox { Height = 280, Background = Brushes.Transparent, BorderThickness = new Thickness(1), BorderBrush = AppTheme.Brush("#B9C3D0") };
        list.Styles.Add(new Avalonia.Styling.Style(x => x.OfType<ListBoxItem>())
        {
            Setters = { new Avalonia.Styling.Setter(ListBoxItem.PaddingProperty, new Thickness(4, 0)), new Avalonia.Styling.Setter(Layoutable.MinHeightProperty, 0d) },
        });
        var allBox = new CheckBox { Content = "(Chọn tất cả)", IsThreeState = true, FontWeight = FontWeight.SemiBold };
        var search = new TextBox { PlaceholderText = "Tìm trong danh sách…" };
        var count = new TextBlock { FontSize = 11.5, Opacity = 0.75 };
        var okBtn = new Button { Content = "Áp dụng", IsDefault = true, MinWidth = 86, HorizontalContentAlignment = HorizontalAlignment.Center };
        okBtn.Classes.Add("primary");

        void Refresh()
        {
            var flat = new List<Node>();
            void Add(Node n)
            {
                if (!n.Match) return;
                flat.Add(n);
                if (!n.Leaf && (n.Expanded || searching)) foreach (var k in n.Kids) Add(k);
            }
            foreach (var r in roots) Add(r);
            list.ItemsSource = flat;
            var ms = all.Where(l => l.Match).ToList();
            var on = ms.Count(l => l.On);
            allBox.IsChecked = ms.Count == 0 ? false : on == 0 ? false : on == ms.Count ? true : null;
            count.Text = $"{all.Count:N0} giá trị · chọn {all.Count(l => l.On && (l.Match || !searching)):N0}";
            okBtn.IsEnabled = ms.Any(l => l.On) || !searching && all.Count == 0;
        }

        list.ItemTemplate = new FuncDataTemplate<Node>((n, _) =>
        {
            if (n is null) return new TextBlock();
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2, Margin = new Thickness(n.N.Level * 16, 0, 0, 0) };
            if (!n.Leaf)
            {
                var tg = new Button { Content = n.Expanded || searching ? "▾" : "▸", Padding = new Thickness(4, 0), MinHeight = 0, MinWidth = 0, Width = 20, Height = 20, BorderThickness = new Thickness(0), Background = Brushes.Transparent, FontSize = 12 };
                tg.Classes.Add("ghost");
                tg.Click += (_, _) => { n.Expanded = !n.Expanded; Refresh(); };
                row.Children.Add(tg);
            }
            else if (n.N.Level > 0 || roots.Any(r => !r.Leaf)) row.Children.Add(new Border { Width = 20 });
            var cb = new CheckBox { IsChecked = n.State(), IsThreeState = !n.Leaf, MinHeight = 0, Height = 26, Padding = new Thickness(4, 0), VerticalAlignment = VerticalAlignment.Center };
            cb.Content = new TextBlock
            {
                Inlines = new Avalonia.Controls.Documents.InlineCollection
                {
                    new Avalonia.Controls.Documents.Run(n.N.Label.Length > 60 ? n.N.Label[..58] + "…" : n.N.Label) { FontWeight = n.Leaf ? FontWeight.Normal : FontWeight.SemiBold },
                    new Avalonia.Controls.Documents.Run($"  ({n.N.Count:N0})") { Foreground = AppTheme.Brush("#5D6B78"), FontSize = 11.5 },
                },
            };
            cb.Click += (_, _) =>
            {
                var turnOn = n.State() != true;
                foreach (var l in n.Leaves().Where(l => l.Match || !searching)) l.On = turnOn;
                Refresh();
            };
            row.Children.Add(cb);
            return row;
        });

        allBox.Click += (_, _) =>
        {
            var turnOn = allBox.IsChecked != false;   // sau khi bấm: từ "một phần / bỏ" → chọn hết
            var ms = all.Where(l => l.Match).ToList();
            turnOn = !ms.All(l => l.On);
            foreach (var l in ms) l.On = turnOn;
            Refresh();
        };
        search.TextChanged += (_, _) =>
        {
            var q = GridFilter.Fold((search.Text ?? "").Trim());
            searching = q.Length > 0;
            foreach (var l in all) l.Match = !searching || GridFilter.Fold(l.N.Label).Contains(q, StringComparison.Ordinal);
            void Up(Node n) { if (!n.Leaf) { foreach (var k in n.Kids) Up(k); n.Match = n.Kids.Any(k => k.Match); } }
            foreach (var r in roots) Up(r);
            // Excel: khi đang tìm, mặc định chọn hết các mục khớp
            if (searching) foreach (var l in all.Where(l => l.Match)) l.On = true;
            Refresh();
        };
        okBtn.Click += (_, _) =>
        {
            var keep = all.Where(l => l.On && (l.Match || !searching)).Select(l => l.N.Value!).ToHashSet();
            if (!searching && keep.Count == all.Count) apply(null, true);   // chọn hết = bỏ lọc danh sách
            else apply(keep, true);
        };
        var clr = new Button { Content = "Bỏ lọc cột" }; clr.Classes.Add("ghost"); clr.Click += (_, _) => clearColumn();
        var cnc = new Button { Content = "Hủy" }; cnc.Click += (_, _) => cancel();

        var buttons = new DockPanel { LastChildFill = false, Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(clr, Dock.Left); buttons.Children.Add(clr);
        var rightBtns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        rightBtns.Children.Add(cnc); rightBtns.Children.Add(okBtn);
        DockPanel.SetDock(rightBtns, Dock.Right); buttons.Children.Add(rightBtns);

        var root = new StackPanel { Spacing = 6, Width = 360 };
        root.Children.Add(new TextBlock { Text = "Lọc: " + (string.IsNullOrWhiteSpace(header) ? "cột" : header), FontWeight = FontWeight.Bold, FontSize = 14 });
        if (sort is not null)
        {   // 1.94: sắp xếp nằm ở đây (bấm tiêu đề cột = bôi đen cả cột như Excel)
            Button S(string t, bool? d)
            {
                var b = new Button { Content = t, Padding = new Thickness(8, 3) };
                if (sortNow == d && d is not null) b.Classes.Add("primary"); else b.Classes.Add("ghost");
                b.Click += (_, _) => sort(d); return b;
            }
            var sp = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
            sp.Children.Add(S("↑ Sắp xếp A → Z", false)); sp.Children.Add(S("↓ Z → A", true));
            if (sortNow is not null) sp.Children.Add(S("Bỏ sắp xếp", null));
            root.Children.Add(sp);
        }
        if (colorPick is not null)
        {   // 1.293: lọc theo màu nền / màu chữ như Excel — bấm 1 màu = chỉ giữ các dòng có ô màu đó
            void Swatches(string title, Dictionary<string, int>? cols, bool fg)
            {
                if (cols is null) return;
                var wrap = new WrapPanel { Orientation = Orientation.Horizontal };
                foreach (var (key, n) in cols.OrderBy(k => k.Key == "" ? 1 : 0).ThenByDescending(k => k.Value))
                {
                    var on = colorNow is { } cn && cn.Fg == fg && cn.Key == key;
                    var box = new Border
                    {
                        Width = 24, Height = 24, Margin = new Thickness(0, 0, 5, 5), CornerRadius = new CornerRadius(4),
                        BorderThickness = new Thickness(on ? 2.5 : 1), BorderBrush = on ? AppTheme.Brush("#1F6FD6") : AppTheme.Brush("#B9C3D0"),
                        Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand),
                        Background = key == "" ? Brushes.Transparent : AppTheme.Brush(key),
                    };
                    if (key == "") box.Child = new TextBlock { Text = fg ? "A" : "∅", FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, Opacity = 0.6 };
                    else if (fg) box.Child = new TextBlock { Text = "A", FontSize = 13, FontWeight = FontWeight.Bold, Foreground = AppTheme.Brush(key), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
                    ToolTip.SetTip(box, (key == "" ? (fg ? "Màu chữ mặc định" : "Không tô màu") : key) + $"  ({n:N0} ô)");
                    box.PointerPressed += (_, e) => { if (e.GetCurrentPoint(box).Properties.IsLeftButtonPressed) colorPick(fg, key); };
                    wrap.Children.Add(box);
                }
                root.Children.Add(new TextBlock { Text = title, FontWeight = FontWeight.SemiBold, FontSize = 12.5 });
                root.Children.Add(wrap);
            }
            Swatches("Lọc theo màu nền ô", bgColors, false);
            Swatches("Lọc theo màu chữ", fgColors, true);
            if (colorNow is not null)
            {
                var off = new Button { Content = "Bỏ lọc màu", Padding = new Thickness(8, 3) }; off.Classes.Add("ghost");
                off.Click += (_, _) => colorPick(false, null);
                root.Children.Add(off);
            }
        }
        var listPart = new StackPanel { Spacing = 6 };
        listPart.Children.Add(search); listPart.Children.Add(allBox); listPart.Children.Add(list); listPart.Children.Add(count);
        // 1.379: cột ngày → lịch tháng gọn (người dùng duyệt mẫu https://claude.ai/artifact/7MphbmV1piUMx9CccCZDad, bỏ số dòng); vẫn chuyển được về danh sách cũ
        var cal = roots.Any(r => !r.Leaf && r.N.Label.StartsWith("Năm ", StringComparison.Ordinal)) ? Calendar(all, () => Refresh(), okBtn) : null;
        if (cal is not null)
        {
            var swap = new Button { Content = "Dạng danh sách", Padding = new Thickness(6, 2), FontSize = 12 }; swap.Classes.Add("ghost");
            var calOn = CalMode;
            void Mode() { cal.View.IsVisible = calOn; listPart.IsVisible = !calOn; swap.Content = calOn ? "Dạng danh sách" : "Dạng lịch"; if (calOn) cal.Redraw(); }
            swap.Click += (_, _) => { calOn = !calOn; CalMode = calOn; if (calOn) search.Text = ""; Refresh(); Mode(); };
            root.Children.Add(cal.View); root.Children.Add(listPart);
            DockPanel.SetDock(swap, Dock.Left); buttons.Children.Insert(1, swap);
            Mode();
        }
        else root.Children.Add(listPart);
        root.Children.Add(buttons);
        Refresh();
        return root;
    }

    /// <summary>Lần mở sau nhớ dạng đang dùng (lịch / danh sách) trong phiên.</summary>
    private static bool CalMode = true;

    private sealed record Cal(Control View, Action Redraw);

    /// <summary>
    /// 1.379: bộ lọc cột ngày dạng lịch tháng — bấm ngày = chọn / bỏ, kéo qua nhiều ngày = chọn khoảng, Shift + bấm = nối khoảng từ ngày bấm trước;
    /// nút nhanh Hôm nay … Tháng trước · Tất cả. Ngày không có dữ liệu mờ, không bấm được. Chọn ngày = bật / tắt các giá trị lá của ngày đó
    /// (ô có giờ gộp theo ngày) nên «Áp dụng», lọc đã lưu, «Dạng danh sách» dùng chung đúng một trạng thái.
    /// </summary>
    private static Cal Calendar(List<Node> all, Action refreshList, Button okBtn)
    {
        var byDay = new Dictionary<DateTime, List<Node>>();
        var other = new List<Node>(); var otherBoxes = new List<(Node N, CheckBox Box)>();
        foreach (var l in all)
        {
            if (l.N.Value is { } v && GridFilter.TryDate(v, out var d)) { if (!byDay.TryGetValue(d.Date, out var ls)) byDay[d.Date] = ls = new(); ls.Add(l); }
            else other.Add(l);
        }
        bool DayOn(DateTime d) => byDay.TryGetValue(d, out var ls) && ls.All(x => x.On);
        void SetDay(DateTime d, bool on) { if (byDay.TryGetValue(d, out var ls)) foreach (var x in ls) x.On = on; }
        var sel = byDay.Keys.Where(DayOn).ToList();
        var month = sel.Count > 0 && sel.Count < byDay.Count ? sel.Max() : byDay.Count > 0 ? byDay.Keys.Max() : DateTime.Today;
        month = new DateTime(month.Year, month.Month, 1);
        DateTime? anchor = null, dragFrom = null;
        HashSet<DateTime>? dragBase = null;

        var accent = AppTheme.Brush("#1F6FD6");
        var title = new TextBlock { FontWeight = FontWeight.SemiBold, FontSize = 13, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
        var grid = new Avalonia.Controls.Primitives.UniformGrid { Columns = 7, Background = Brushes.Transparent };
        var info = new TextBlock { FontSize = 11.5, Opacity = 0.8, TextWrapping = TextWrapping.Wrap };
        Button Nav(string t, int dm)
        {
            var b = new Button { Content = t, Width = 30, Height = 26, Padding = new Thickness(0), HorizontalContentAlignment = HorizontalAlignment.Center, VerticalContentAlignment = VerticalAlignment.Center };
            b.Classes.Add("ghost"); b.Click += (_, _) => { month = month.AddMonths(dm); Redraw(); }; return b;
        }
        var head = new DockPanel();
        var prev = Nav("‹", -1); var next = Nav("›", 1);
        DockPanel.SetDock(prev, Dock.Left); DockPanel.SetDock(next, Dock.Right);
        head.Children.Add(prev); head.Children.Add(next); head.Children.Add(title);
        var quick = new WrapPanel { Orientation = Orientation.Horizontal };
        void Range(DateTime a, DateTime b, bool keep)
        {
            if (a > b) (a, b) = (b, a);
            foreach (var d in byDay.Keys) SetDay(d, (keep && dragBase is not null && dragBase.Contains(d)) || (d >= a && d <= b));
        }
        foreach (var (key, label) in GridFilter.QuickKeys.Append(("all", "Tất cả")))
        {
            var b = new Button { Content = label, Padding = new Thickness(7, 1), Margin = new Thickness(0, 0, 4, 4), FontSize = 12, MinHeight = 0 };
            b.Click += (_, _) =>
            {
                if (key == "all") foreach (var d in byDay.Keys) SetDay(d, true);
                else { var (f, t) = GridFilter.QuickRange(key, DateTime.Today); dragBase = null; Range(f, t, false); month = new DateTime(f.Year, f.Month, 1); }
                foreach (var o in other) o.On = key == "all";
                anchor = null; Redraw(); refreshList();
            };
            quick.Children.Add(b);
        }
        // giá trị không phải ngày ((Trống), chữ lẫn trong cột ngày) — tích riêng bên dưới lịch
        var otherPanel = new StackPanel { Spacing = 0 };
        foreach (var o in other)
        {
            var cb = new CheckBox { Content = o.N.Label.Length > 40 ? o.N.Label[..38] + "…" : o.N.Label, IsChecked = o.On, MinHeight = 0, Height = 24, FontSize = 12 };
            cb.Click += (_, _) => { o.On = cb.IsChecked == true; Redraw(); refreshList(); };
            otherPanel.Children.Add(cb); otherBoxes.Add((o, cb));
        }

        DateTime? DayAt(Point p) => grid.InputHitTest(p) is Border { Tag: DateTime d } ? d : null;
        grid.PointerPressed += (_, e) =>
        {
            if (!e.GetCurrentPoint(grid).Properties.IsLeftButtonPressed || DayAt(e.GetPosition(grid)) is not { } d || !byDay.ContainsKey(d)) return;
            if ((e.KeyModifiers & KeyModifiers.Shift) != 0 && anchor is { } a) { dragBase = null; Range(a, d, false); }
            else
            {
                var allOn = byDay.Keys.All(DayOn);
                if (allOn) { foreach (var k in byDay.Keys) SetDay(k, false); SetDay(d, true); foreach (var o in other) o.On = false; }   // đang «tất cả» → bấm 1 ngày = chỉ ngày đó (1.495: bỏ cả «(Trống)»; muốn xem thì tích lại)
                else SetDay(d, !DayOn(d));
                dragFrom = d; dragBase = byDay.Keys.Where(DayOn).ToHashSet(); dragBase.Remove(d); anchor = d;
                e.Pointer.Capture(grid);
            }
            e.Handled = true; Redraw(); refreshList();
        };
        grid.PointerMoved += (_, e) =>
        {
            if (dragFrom is not { } f || DayAt(e.GetPosition(grid)) is not { } d || d == f && anchor == f) return;
            if (anchor == d) return;
            Range(f, d, true); anchor = d; Redraw(); refreshList();
        };
        grid.PointerReleased += (_, e) => { if (dragFrom is not null) { dragFrom = null; e.Pointer.Capture(null); } };

        void Redraw()
        {
            title.Text = $"Tháng {month.Month:00}/{month.Year}";
            foreach (var (o, box) in otherBoxes) box.IsChecked = o.On;   // 1.495: nút nhanh / bấm ngày đổi o.On thì ô tích phải theo
            grid.Children.Clear();
            foreach (var w in new[] { "T2", "T3", "T4", "T5", "T6", "T7", "CN" })
                grid.Children.Add(new TextBlock { Text = w, FontSize = 11, Opacity = 0.65, HorizontalAlignment = HorizontalAlignment.Center, Margin = new Thickness(0, 0, 0, 2) });
            var off = ((int)month.DayOfWeek + 6) % 7;
            for (var i = 0; i < off; i++) grid.Children.Add(new Border());
            var n = DateTime.DaysInMonth(month.Year, month.Month);
            for (var day = 1; day <= n; day++)
            {
                var d = new DateTime(month.Year, month.Month, day);
                var has = byDay.ContainsKey(d); var on = has && DayOn(d);
                var cell = new Border
                {
                    Tag = d, Height = 28, Margin = new Thickness(1), CornerRadius = new CornerRadius(5),
                    Background = on ? accent : has ? AppTheme.Brush("#EEF2F7") : Brushes.Transparent,
                    BorderBrush = d == DateTime.Today ? accent : null, BorderThickness = new Thickness(d == DateTime.Today ? 1.5 : 0),
                    Cursor = has ? new Cursor(StandardCursorType.Hand) : null,
                    Child = new TextBlock
                    {
                        Text = day.ToString(System.Globalization.CultureInfo.InvariantCulture), FontSize = 12.5, IsHitTestVisible = false,
                        HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center,
                        FontWeight = has ? FontWeight.SemiBold : FontWeight.Normal, Opacity = has ? 1 : 0.35,
                    },
                };
                if (on) ((TextBlock)cell.Child).Foreground = Brushes.White;   // KHÔNG gán null (mất màu chữ kế thừa)
                grid.Children.Add(cell);
            }
            var s = byDay.Keys.Where(DayOn).OrderBy(x => x).ToList();
            info.Text = s.Count == 0 ? "Chưa chọn ngày nào."
                : s.Count == byDay.Count ? $"Đang chọn tất cả {s.Count} ngày."
                : $"Đang chọn {s.Count} ngày" + (s.Count > 1 ? $": {s[0]:dd/MM} – {s[^1]:dd/MM}" : $": {s[0]:dd/MM/yyyy}");
            if (s.Count == 0 && !other.Any(o => o.On)) okBtn.IsEnabled = false;
        }
        var view = new StackPanel { Spacing = 4 };
        view.Children.Add(quick); view.Children.Add(head); view.Children.Add(grid); view.Children.Add(info);
        if (other.Count > 0) view.Children.Add(otherPanel);
        Redraw();
        return new Cal(view, Redraw);
    }
}
