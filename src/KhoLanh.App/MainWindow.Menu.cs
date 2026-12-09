using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.App.Views;
using KhoLanh.Core.Services;
using static KhoLanh.Core.Services.MenuPlan;

namespace KhoLanh.App;

/// <summary>
/// 1.344: thanh menu theo bố cục của tài khoản (<see cref="MenuPlan"/>) — module ra thanh chính / sang cụm khác / đổi thứ tự / cụm tự tạo / đổi tên; hộp «Sắp xếp menu…» kéo thả.
/// Không ẩn / xóa module (ẩn là chức năng «Ẩn / hiện module…»), quyền vẫn theo phân quyền; thanh hết chỗ thì nút cuối vào «⋯ Thêm».
/// </summary>
public partial class MainWindow
{
    private Layout _layout = new();

    /// <summary>Bố cục mặc định của phần mềm: nhóm gốc ≥ 2 module = cụm, nhóm 1 module = nút.</summary>
    private Layout DefaultLayout() => new()
    {
        Tops = _menu.Select(m => m.items.Length == 1 ? (Top)new ModTop(m.items[0].Key) : new GrpTop(m.group, "", m.items.Select(i => i.Key).ToList())).ToList()
    };
    private void LoadLayout()
    {
        try { var s = App.Services; _layout = s.BoCuc.EffectiveMenu(s.Session.Username, s.Session.Role, DefaultLayout()); }
        catch { _layout = DefaultLayout(); }
    }
    // 1.390: «Tồn kho theo vị trí» đổi tên thành «Tồn vị trí» — bố cục đã lưu còn tên mặc định cũ thì dùng tên mới (tên tự đặt khác vẫn giữ).
    private string LabelOf(NavItem i) => _layout.Labels.TryGetValue(i.Key, out var l) && !(i.Key == "m7" && l == "Tồn kho theo vị trí") ? l : i.Label;
    private static string GroupName(GrpTop g) => g.Name.Length > 0 ? g.Name : GroupLabel(g.Id);
    /// <summary>Tên cụm đang chứa module (theo bố cục của tài khoản); nút trên thanh chính / không thấy → <paramref name="fallback"/>.</summary>
    private string GroupOfKey(string key, string fallback) => _layout.Tops.OfType<GrpTop>().FirstOrDefault(g => g.Keys.Contains(key)) is { } g ? GroupName(g) : GroupLabel(fallback);

    // ------------------------------------------------------------------ dựng thanh menu

    private sealed record NavEntry(Button Btn, string[] Keys, Func<MenuItem> Overflow);
    private readonly List<NavEntry> _navEntries = new();
    private Button? _more; private TextBlock? _moreCnt; private Border? _moreBox;
    private bool _relaying;

    private void BuildNav()
    {
        LoadLayout();
        NavPanel.Children.Clear(); _navEntries.Clear(); _buttons.Clear(); _navGroups.Clear(); _badges.Clear(); _menuItems.Clear();
        var byKey = _menu.SelectMany(g => g.items).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First());
        foreach (var top in _layout.Tops)
        {
            if (top is ModTop m) { if (byKey.TryGetValue(m.Key, out var it) && Shown(it)) AddSingle(it); continue; }
            var g = (GrpTop)top;
            var visible = g.Keys.Select(k => byKey.GetValueOrDefault(k)).OfType<NavItem>().Where(Shown).ToList();
            if (visible.Count == 0) continue;
            if (visible.Count == 1) { AddSingle(visible[0]); continue; }
            var name = GroupName(g);
            var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
            var cnt = CountBadge(out var cntText);
            row.Children.Add(new TextBlock { Text = name, VerticalAlignment = VerticalAlignment.Center });
            row.Children.Add(cnt);
            row.Children.Add(Controls.Icon.Make("chevron-down", 12));
            var head = new Button { Classes = { "navtab" }, Content = row };
            var grp = new NavGroup { Head = head, Count = cntText, CountBox = cnt, Keys = visible.Select(i => i.Key).ToList() };
            var fl = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var item in visible)
            {
                var ib = CountBadge(out var it2);
                var ig = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), MinWidth = 210 };
                ig.Children.Add(Controls.Icon.Make(NavIcons.GetValueOrDefault(item.Key, "doc"), 16));
                ig.Children.Add(new TextBlock { Text = LabelOf(item), Margin = new Thickness(10, 0, 12, 0), VerticalAlignment = VerticalAlignment.Center }.Also(t => Grid.SetColumn(t, 1)));
                Grid.SetColumn(ib, 2); ig.Children.Add(ib);
                var mi = new MenuItem { Header = ig, Classes = { "navitem" } };
                var key = item.Key; mi.Click += (_, _) => Navigate(key);
                fl.Items.Add(mi);
                _menuItems[item.Key] = mi; _badges[item.Key] = (it2, ib);
                _navGroups[item.Key] = grp;
            }
            head.Flyout = fl;
            var keys = visible.Select(i => i.Key).ToArray(); var labels = visible.Select(i => (i.Key, LabelOf(i))).ToList();
            _navEntries.Add(new NavEntry(head, keys, () =>
            {
                var sub = new MenuItem { Header = name };
                foreach (var (k, l) in labels) { var kk = k; var c = new MenuItem { Header = l }; c.Click += (_, _) => Navigate(kk); sub.Items.Add(c); }
                return sub;
            }));
        }
        RelayoutNav();
        if (_current.Length > 0 && _buttons.TryGetValue(_current, out var cur)) cur.Classes.Add("active");
        foreach (var (k, n) in _badgeN.ToList()) SetBadge(k, n);
    }

    /// <summary>Nút 1 module trên thanh menu (module đứng riêng, hoặc cụm chỉ còn 1 module hiện).</summary>
    private void AddSingle(NavItem item)
    {
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
        var cnt = CountBadge(out var cntText);
        var label = LabelOf(item);
        row.Children.Add(new TextBlock { Text = label, VerticalAlignment = VerticalAlignment.Center });
        row.Children.Add(cnt);
        var b = new Button { Classes = { "navtab" }, Content = row };
        var key = item.Key; b.Click += (_, _) => Navigate(key);
        _badges[item.Key] = (cntText, cnt);
        _navEntries.Add(new NavEntry(b, new[] { item.Key }, () => { var mi = new MenuItem { Header = label }; mi.Click += (_, _) => Navigate(key); return mi; }));
    }

    /// <summary>Xếp các nút vào thanh; hết chỗ thì nút cuối vào «⋯ Thêm» (không bao giờ tràn / phải cuộn ngang).</summary>
    private void RelayoutNav()
    {
        if (_relaying) return; _relaying = true;
        try
        {
            NavPanel.Children.Clear();
            foreach (var en in _navEntries) { NavPanel.Children.Add(en.Btn); foreach (var k in en.Keys) _buttons[k] = en.Btn; }
            var avail = NavScroll.Bounds.Width;
            if (avail < 60 || _navEntries.Count == 0) return;
            NavPanel.UpdateLayout();
            var w = _navEntries.Select(en => en.Btn.Bounds.Width + en.Btn.Margin.Left + en.Btn.Margin.Right).ToList();
            if (w.Sum() <= avail) { SyncMoreBadge(); return; }
            const double moreW = 92;
            var n = 0; double sum = 0;
            while (n < w.Count && sum + w[n] + moreW <= avail) { sum += w[n]; n++; }
            var rest = _navEntries.Skip(n).ToList();
            if (_more is null)
            {
                var cnt = CountBadge(out var ct); _moreCnt = ct; _moreBox = cnt;
                var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 5 };
                row.Children.Add(new TextBlock { Text = "⋯ Thêm", VerticalAlignment = VerticalAlignment.Center }); row.Children.Add(cnt);
                _more = new Button { Classes = { "navtab" }, Content = row };
            }
            var fl = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
            foreach (var en in rest) { NavPanel.Children.Remove(en.Btn); fl.Items.Add(en.Overflow()); foreach (var k in en.Keys) _buttons[k] = _more; }
            _more.Flyout = fl; NavPanel.Children.Add(_more);
            SyncMoreBadge();
        }
        finally { _relaying = false; }
    }
    /// <summary>Số việc cần xử lý của các mục nằm trong «⋯ Thêm».</summary>
    private void SyncMoreBadge()
    {
        if (_moreCnt is null || _moreBox is null) return;
        var sum = _navEntries.Where(en => ReferenceEquals(_buttons.GetValueOrDefault(en.Keys[0]), _more)).Sum(en => en.Keys.Sum(k => _badgeN.GetValueOrDefault(k)));
        _moreCnt.Text = sum > 99 ? "99+" : sum.ToString(); _moreBox.IsVisible = sum > 0;
    }

    // ------------------------------------------------------------------ hộp «Sắp xếp menu…»

    private enum DropMode { None, Before, After, Into }
    private sealed class MRow { public Border B = null!; public string Kind = ""; public string Key = ""; public string Gid = ""; public Thickness Border0; public IBrush? Bg0; }

    private async void OnSapXepMenu(object? sender, RoutedEventArgs e)
    {
        var s = App.Services; var user = s.Session.Username; var role = s.Session.Role; var bc = s.BoCuc; var def = DefaultLayout();
        var byKey = _menu.SelectMany(g => g.items).GroupBy(i => i.Key).ToDictionary(g => g.Key, g => g.First());
        var defGroups = def.Tops.OfType<GrpTop>().Select(g => g.Id).ToHashSet();
        var work = _layout.Clone(); var collapsed = new HashSet<string>();
        Window? w = null;
        string LabelW(string k) => work.Labels.TryGetValue(k, out var l) ? l : byKey[k].Label;
        bool Vis(string k) => byKey.TryGetValue(k, out var it) && Allowed(it);
        string GName(GrpTop g) => g.Name.Length > 0 ? g.Name : GroupLabel(g.Id);

        var list = new StackPanel { Spacing = 0 };
        var scroll = new ScrollViewer { Content = list, Height = 470, VerticalScrollBarVisibility = ScrollBarVisibility.Auto, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(0, 0, 8, 0) };
        var preview = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 2 };
        var rows = new List<MRow>(); Border? _end = null;
        var accent = AppTheme.Brush("#1F6FD6"); var accentSoft = AppTheme.Brush("#E6F0FC"); var grpBg = AppTheme.Brush("#EDF1F6"); var line = AppTheme.Brush("#DDE3EA");

        // thứ tự đang thấy (chỉ mục đủ quyền) — để Lên / Xuống đúng với cái người dùng nhìn
        List<(bool grp, string id)> barSeq = new(); Dictionary<string, List<string>> kids = new();

        void Paint()
        {
            list.Children.Clear(); rows.Clear(); barSeq.Clear(); kids.Clear(); preview.Children.Clear();
            foreach (var top in work.Tops)
            {
                if (top is ModTop m)
                {
                    if (!Vis(m.Key)) continue;
                    barSeq.Add((false, m.Key)); AddRow("bar", m.Key, "", 0, LabelW(m.Key), false);
                    if (!_hid.Contains(m.Key)) preview.Children.Add(PvText(LabelW(m.Key)));
                    continue;
                }
                var g = (GrpTop)top; var ks = g.Keys.Where(Vis).ToList();
                if (ks.Count == 0 && defGroups.Contains(g.Id)) continue;
                barSeq.Add((true, g.Id)); kids[g.Id] = ks;
                AddRow("group", "", g.Id, 0, GName(g), true, ks.Count, collapsed.Contains(g.Id));
                var shown = ks.Where(k => !_hid.Contains(k)).ToList();
                if (shown.Count == 1) preview.Children.Add(PvText(LabelW(shown[0])));
                else if (shown.Count > 1) preview.Children.Add(PvText(GName(g) + " ▾"));
                if (!collapsed.Contains(g.Id)) foreach (var k in ks) AddRow("child", k, g.Id, 26, LabelW(k), false);
            }
            // vùng thả cuối: đưa ra thanh chính, cuối cùng
            var end = new Border { Height = 30, Margin = new Thickness(0, 4, 0, 0), BorderBrush = line, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Child = new TextBlock { Text = "Thả vào đây: đưa ra thanh menu chính, ở cuối", Classes = { "muted" }, FontSize = 12, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center } };
            list.Children.Add(end); _end = end;
        }
        TextBlock PvText(string t) => new() { Text = t, Padding = new Thickness(8, 5), FontSize = 12.5, FontWeight = FontWeight.SemiBold };

        void Apply(Layout n) { work = n; Paint(); }

        void AddRow(string kind, string key, string gid, double indent, string text, bool isGroup, int count = 0, bool coll = false)
        {
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto") };
            // tay kéo = Border trong suốt (nhận chuột) chứa chữ KHÔNG nhận chuột → không bị bôi đen chữ (TextSelect) khi kéo
            var handle = new Border { Background = Brushes.Transparent, Padding = new Thickness(2, 2, 8, 2), Cursor = new Cursor(StandardCursorType.SizeAll), Child = new TextBlock { Text = "⠿", FontSize = 15, Foreground = AppTheme.Brush("#9AA5B1"), IsHitTestVisible = false, VerticalAlignment = VerticalAlignment.Center } };
            ToolTip.SetTip(handle, "Giữ và kéo để đổi chỗ");
            grid.Children.Add(handle);
            if (isGroup)
            {
                var car = new Button { Classes = { "ghost" }, Content = coll ? "▸" : "▾", Padding = new Thickness(4, 0), MinHeight = 22, MinWidth = 22 };
                var g0 = gid; car.Click += (_, _) => { if (!collapsed.Remove(g0)) collapsed.Add(g0); Paint(); };
                Grid.SetColumn(car, 1); grid.Children.Add(car);
            }
            var label = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, VerticalAlignment = VerticalAlignment.Center, IsHitTestVisible = false };
            label.Children.Add(new TextBlock { Text = text, FontWeight = isGroup ? FontWeight.Bold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center });
            if (isGroup) label.Children.Add(new Border { Classes = { "pill", "info" }, Child = new TextBlock { Text = $"cụm · {count} mục", FontSize = 11 } });
            else if (kind == "bar") label.Children.Add(new Border { Classes = { "pill", "ok" }, Child = new TextBlock { Text = "nút trên thanh", FontSize = 11 } });
            if (!isGroup && work.Labels.ContainsKey(key)) label.Children.Add(new TextBlock { Text = "(gốc: " + byKey[key].Label + ")", Classes = { "muted" }, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
            if (!isGroup && _hid.Contains(key)) label.Children.Add(new TextBlock { Text = "đang ẩn khỏi menu", Classes = { "muted" }, FontSize = 11.5, VerticalAlignment = VerticalAlignment.Center });
            Grid.SetColumn(label, 2); grid.Children.Add(label);
            var more = new Button { Classes = { "ghost" }, Content = "⋮", Padding = new Thickness(8, 0), MinHeight = 24 };
            ToolTip.SetTip(more, "Lên / xuống · đưa ra thanh chính · chuyển tới cụm · đổi tên");
            more.Flyout = BuildRowMenu(kind, key, gid);
            Grid.SetColumn(more, 3); grid.Children.Add(more);
            var b = new Border { Child = grid, Padding = new Thickness(6, 3), Margin = new Thickness(indent, 0, 0, 3), CornerRadius = new CornerRadius(6), BorderBrush = line, BorderThickness = new Thickness(1), Background = isGroup ? grpBg : AppTheme.Card, MinHeight = 32 };
            var r = new MRow { B = b, Kind = kind, Key = key, Gid = gid, Border0 = b.BorderThickness, Bg0 = b.Background };
            rows.Add(r); list.Children.Add(b);
            handle.PointerPressed += (_, ev) => { if (ev.GetCurrentPoint(handle).Properties.IsLeftButtonPressed) { StartDrag(r, handle, ev); } };
            handle.PointerMoved += (_, ev) => MoveDrag(r, ev);
            handle.PointerReleased += (_, ev) => EndDrag(r, handle, ev);
            handle.PointerCaptureLost += (_, _) => CancelDrag();
        }

        // ---- menu ⋮ của từng dòng (cách khác ngoài kéo thả)
        FlyoutBase BuildRowMenu(string kind, string key, string gid)
        {
            var fl = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
            MenuItem Mi(string text, Action act, bool on = true) { var m = new MenuItem { Header = text, IsEnabled = on }; m.Click += (_, _) => act(); return m; }
            if (kind == "group")
            {
                var i = barSeq.FindIndex(x => x.grp && x.id == gid);
                string T(int j) => barSeq[j].grp ? "g:" + barSeq[j].id : barSeq[j].id;
                fl.Items.Add(Mi("Lên một bước", () => Apply(PlaceGroupNear(work, gid, T(i - 1), false)), i > 0));
                fl.Items.Add(Mi("Xuống một bước", () => Apply(PlaceGroupNear(work, gid, T(i + 1), true)), i >= 0 && i < barSeq.Count - 1));
                fl.Items.Add(new Separator());
                fl.Items.Add(Mi("Đổi tên cụm…", async () =>
                {
                    var cur = (work.Tops.OfType<GrpTop>().First(g => g.Id == gid) is var gg) ? GName(gg) : "";
                    var n = await Ui.Prompt(w!, "Tên cụm (để trống = tên gốc):", "Đổi tên cụm", cur); if (n is null) return;
                    Apply(RenameGroup(work, gid, n));
                }));
                fl.Items.Add(Mi("Xóa cụm (module trong cụm không bị mất)", () => Apply(RemoveGroup(work, gid, def))));
                return fl;
            }
            if (kind == "bar")
            {
                var i = barSeq.FindIndex(x => !x.grp && x.id == key);
                void Go(int j, bool after) { var t = barSeq[j]; Apply(t.grp ? PlaceNearGroup(work, key, t.id, after) : PlaceNear(work, key, t.id, after)); }
                fl.Items.Add(Mi("Lên một bước", () => Go(i - 1, false), i > 0));
                fl.Items.Add(Mi("Xuống một bước", () => Go(i + 1, true), i >= 0 && i < barSeq.Count - 1));
            }
            else
            {
                var ks = kids.GetValueOrDefault(gid) ?? new(); var j = ks.IndexOf(key);
                fl.Items.Add(Mi("Lên một bước", () => Apply(PlaceNear(work, key, ks[j - 1], false)), j > 0));
                fl.Items.Add(Mi("Xuống một bước", () => Apply(PlaceNear(work, key, ks[j + 1], true)), j >= 0 && j < ks.Count - 1));
                fl.Items.Add(Mi("Đưa ra thanh menu chính", () => Apply(PlaceNearGroup(work, key, gid, true))));
            }
            var targets = work.Tops.OfType<GrpTop>().Where(g => g.Id != gid && (g.Keys.Any(Vis) || !defGroups.Contains(g.Id))).ToList();
            var sub = new MenuItem { Header = "Chuyển tới cụm", IsEnabled = targets.Count > 0 };
            foreach (var g in targets) { var id = g.Id; var mi = new MenuItem { Header = GName(g) }; mi.Click += (_, _) => Apply(MoveToGroup(work, key, id)); sub.Items.Add(mi); }
            var newG = new MenuItem { Header = "＋ Cụm mới…" };
            newG.Click += async (_, _) =>
            {
                var n = await Ui.Prompt(w!, "Tên cụm mới:", "Thêm cụm", ""); if (n is null) return;
                var (l2, id) = AddGroup(work, n); Apply(MoveToGroup(l2, key, id));
            };
            sub.Items.Add(new Separator()); sub.Items.Add(newG);
            fl.Items.Add(sub); fl.Items.Add(new Separator());
            fl.Items.Add(Mi("Đổi tên module…", async () =>
            {
                var n = await Ui.Prompt(w!, "Tên hiện trên menu (để trống = tên gốc «" + byKey[key].Label + "»):", "Đổi tên module", LabelW(key)); if (n is null) return;
                Apply(RenameModule(work, key, n));
            }));
            return fl;
        }

        // ---- kéo thả
        MRow? drag = null; var dropMode = DropMode.None; MRow? dropRow = null; var dropEnd = false;
        void Reset() { foreach (var r in rows) { r.B.BorderThickness = r.Border0; r.B.Background = r.Bg0; r.B.BorderBrush = line; } if (_end is not null) { _end.Background = null; _end.BorderBrush = line; } }
        void StartDrag(MRow r, Control h, PointerPressedEventArgs ev) { drag = r; ev.Pointer.Capture(h); r.B.Opacity = 0.5; dropRow = null; dropMode = DropMode.None; dropEnd = false; ev.Handled = true; }
        void CancelDrag() { if (drag is null) return; drag.B.Opacity = 1; drag = null; Reset(); }
        void MoveDrag(MRow r, PointerEventArgs ev)
        {
            if (drag is null) return;
            var p = ev.GetPosition(list);
            // cuộn khi kéo sát mép
            var vp = ev.GetPosition(scroll);
            if (vp.Y < 26) scroll.Offset = new Vector(0, Math.Max(0, scroll.Offset.Y - 16));
            else if (vp.Y > scroll.Bounds.Height - 26) scroll.Offset = new Vector(0, Math.Min(Math.Max(0, scroll.Extent.Height - scroll.Viewport.Height), scroll.Offset.Y + 16));
            Reset(); dropRow = null; dropMode = DropMode.None; dropEnd = false;
            if (_end is not null && p.Y >= _end.Bounds.Top) { dropEnd = true; _end.Background = accentSoft; _end.BorderBrush = accent; return; }
            var t = rows.FirstOrDefault(x => p.Y >= x.B.Bounds.Top - 1.5 && p.Y <= x.B.Bounds.Bottom + 1.5) ?? rows.LastOrDefault(x => x.B.Bounds.Top <= p.Y);
            if (t is null || ReferenceEquals(t, drag)) return;
            var frac = Math.Clamp((p.Y - t.B.Bounds.Top) / Math.Max(1, t.B.Bounds.Height), 0, 1);
            var isGroupDrag = drag.Kind == "group";
            if (t.Kind == "group" && !isGroupDrag) dropMode = frac < 0.3 ? DropMode.Before : DropMode.Into;
            else dropMode = frac < 0.5 ? DropMode.Before : DropMode.After;
            if (isGroupDrag && t.Kind != "group" && t.Kind == "child" && t.Gid == drag.Gid) { dropMode = DropMode.None; return; }
            dropRow = t;
            if (dropMode == DropMode.Into) { t.B.Background = accentSoft; t.B.BorderBrush = accent; t.B.BorderThickness = new Thickness(2); }
            else t.B.BorderThickness = dropMode == DropMode.Before ? new Thickness(1, 3, 1, 1) : new Thickness(1, 1, 1, 3);
            if (dropMode != DropMode.Into) t.B.BorderBrush = accent;
        }
        void EndDrag(MRow r, Control h, PointerReleasedEventArgs ev)
        {
            if (drag is null) return;
            var d = drag; var t = dropRow; var mode = dropMode; var toEnd = dropEnd;
            d.B.Opacity = 1; drag = null; ev.Pointer.Capture(null); Reset();
            try
            {
                Layout? n = null;
                if (d.Kind == "group")
                {
                    if (toEnd) { var last = barSeq.LastOrDefault(); if (barSeq.Count > 0 && !(last.grp && last.id == d.Gid)) n = PlaceGroupNear(work, d.Gid, last.grp ? "g:" + last.id : last.id, true); }
                    else if (t is not null && mode is DropMode.Before or DropMode.After)
                        n = PlaceGroupNear(work, d.Gid, t.Kind == "group" ? "g:" + t.Gid : t.Kind == "child" ? "g:" + t.Gid : t.Key, mode == DropMode.After);
                }
                else
                {
                    if (toEnd) n = MoveToBar(work, d.Key, -1);
                    else if (t is not null)
                    {
                        if (t.Kind == "group") n = mode == DropMode.Before ? PlaceNearGroup(work, d.Key, t.Gid, false)
                            : collapsed.Contains(t.Gid) ? MoveToGroup(work, d.Key, t.Gid, -1) : MoveToGroup(work, d.Key, t.Gid, 0);
                        else if (mode is DropMode.Before or DropMode.After) n = PlaceNear(work, d.Key, t.Key, mode == DropMode.After);
                    }
                }
                if (n is not null && !ReferenceEquals(n, work)) Apply(n); else Paint();
            }
            catch { Paint(); }
        }

        Paint();

        // ---- khung phải: xem trước + quy tắc
        var right = new StackPanel { Spacing = 8 };
        right.Children.Add(new TextBlock { Text = "XEM TRƯỚC THANH MENU", FontWeight = FontWeight.SemiBold, FontSize = 11.5, Classes = { "muted" } });
        right.Children.Add(new Border { BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(4, 0), Height = 38, ClipToBounds = true, Child = preview });
        right.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Classes = { "muted" }, Text = "Thanh hết chỗ thì các nút cuối tự vào «⋯ Thêm» — không bao giờ tràn." });
        right.Children.Add(new Border { Background = AppTheme.Brush("#EEEBFC"), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 8), Child = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Foreground = AppTheme.Brush("#5B4BC4"), Text = "Kéo ⠿ để đổi chỗ: thả lên một cụm = chuyển module vào cụm đó; thả giữa các nút = đưa ra thanh chính. Không muốn kéo: bấm ⋮ ở cuối dòng (Lên / Xuống / Đưa ra thanh chính / Chuyển tới cụm / Đổi tên)." } });
        right.Children.Add(new TextBlock { Text = "QUY TẮC", FontWeight = FontWeight.SemiBold, FontSize = 11.5, Classes = { "muted" }, Margin = new Thickness(0, 8, 0, 0) });
        right.Children.Add(new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Text = "• Chỉ đổi chỗ và đặt tên — không xóa, không ẩn module (ẩn: «Ẩn / hiện module…»).\n• Quyền vẫn theo phân quyền: module chưa được cấp không hiện dù đã xếp.\n• Cụm trống tự biến mất; cụm chỉ còn 1 module hiện như nút.\n• Xóa cụm: module về cụm gốc (hoặc thành nút) — không mất module nào.\n• Module mới của bản cập nhật tự vào cụm gốc của nó (cuối cụm).\n• Đi theo tài khoản sang mọi máy; thay cho «Ghim module»." });

        var add = new Button { Content = "＋ Thêm cụm" };
        add.Click += async (_, _) => { var n = await Ui.Prompt(w!, "Tên cụm mới:", "Thêm cụm", ""); if (n is null) return; Apply(AddGroup(work, n).Item1); scroll.ScrollToEnd(); };
        var back = new Button { Content = "Đặt lại mặc định" };
        back.Click += async (_, _) => { if (await Ui.Confirm(w!, "Đưa menu về như mặc định của phần mềm? (Chỉ có hiệu lực khi bấm Lưu.)", "Đặt lại mặc định", "Đặt lại")) { work = def.Clone(); collapsed.Clear(); Paint(); } };
        var ok = new Button { Content = "Lưu", Classes = { "primary" }, IsDefault = true }; var cancel = new Button { Content = "Đóng", IsCancel = true };
        var bar = Ui.Buttons(cancel, ok); bar.Margin = new Thickness(0);
        var left = new StackPanel { Spacing = 6 };
        left.Children.Add(new TextBlock { Text = "THANH MENU CHÍNH (từ trái sang phải) VÀ CÁC CỤM", FontWeight = FontWeight.SemiBold, FontSize = 11.5, Classes = { "muted" } });
        left.Children.Add(scroll);
        var body = new Grid { ColumnDefinitions = new ColumnDefinitions("540,*"), RowDefinitions = new RowDefinitions("Auto,Auto"), ColumnSpacing = 18 };
        body.Children.Add(left); right.SetValue(Grid.ColumnProperty, 1); body.Children.Add(right);
        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,Auto,*,Auto"), Margin = new Thickness(0, 12, 0, 0), ColumnSpacing = 8 };
        foot.Children.Add(add); Grid.SetColumn(back, 1); foot.Children.Add(back); Grid.SetColumn(bar, 3); foot.Children.Add(bar);
        Grid.SetRow(foot, 1); Grid.SetColumnSpan(foot, 2); body.Children.Add(foot);
        w = Ui.Dialog("Sắp xếp menu", body, 1040); var saved = false;
        ok.Click += (_, _) => { saved = true; w.Close(); }; cancel.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!saved) return;
        try
        {
            // bằng mặc định → bỏ bố cục riêng (theo mẫu của vai nếu có); mẫu của vai có menu thì lưu rõ để không bị mẫu đè
            if (ToJson(work) == ToJson(def))
            {
                var mau = bc.MauOf(user, role);
                if (bc.MauValue(mau, BoCuc.KMenu2).Length > 0 || bc.MauValue(mau, BoCuc.KMenu).Length > 0) bc.SaveMenu(user, work); else bc.ResetMenu(user);
            }
            else bc.SaveMenu(user, work);
        }
        catch (Exception ex) { await Ui.Message(this, "Chưa lưu được menu: " + ex.Message, "Sắp xếp menu"); return; }
        BuildNav();
        if (_hid.Contains(_current) || (_current.Length > 0 && !_buttons.ContainsKey(_current) && _current != "lx")) { /* đang ở module không có nút (đã ẩn) — giữ nguyên trang */ }
    }
}
