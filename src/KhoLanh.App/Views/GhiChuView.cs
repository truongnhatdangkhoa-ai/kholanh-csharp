using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.461 (người dùng duyệt mẫu «Ghi chú kiểu Excel», chốt «chỉ lấy khung nhập và các tính năng chung, giao diện mỗi module riêng»): CÔNG CỤ › Ghi chú.
/// Trái = danh sách trang + ô tìm (tên, nội dung) + thùng rác; phải = tên trang, ai xem / ai sửa, bảng trống A–Z gõ tự do, tự lưu.
/// Dùng chung với Nhập kiểm kê: bảng <see cref="SheetGrid"/>, định dạng ô <see cref="DinhDangO"/>, lõi trang <see cref="EntryService"/> (database «ghi-chu»).
/// </summary>
public sealed class GhiChuView : UserControl, IPage, IUnsaved, IReloadOnShow
{
    public string Title => "Ghi chú";
    public string Subtitle => "Trang ghi chú kiểu Excel, gõ tự do, tự lưu. Mỗi trang chọn được ai xem, ai sửa.";
    public bool HasUnsaved => _dirty;
    public Task TuLuuAsync() => FlushAsync();

    private static EntryService Svc => App.Services.GhiChu;
    private static readonly string[] ShareKeys = { EntryService.ShareAll, EntryService.ShareXem, EntryService.ShareRieng };
    private static readonly string[] ShareLabels = { "Mọi người xem và sửa", "Mọi người xem, chỉ tôi sửa", "Chỉ mình tôi" };
    private const string LastKey = "ui_ghi_chu_trang";

    private readonly GridModel _model = new() { AllowAddColumns = true };
    private readonly SheetGrid _grid;
    private readonly DinhDangO _fmt;
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromSeconds(2) };
    private readonly DispatcherTimer _searchTimer = new() { Interval = TimeSpan.FromMilliseconds(300) };
    private readonly DispatcherTimer _poll = new() { Interval = TimeSpan.FromSeconds(20) };

    // ── trái ──
    private readonly Button _newBtn = Icon.Button("Trang mới", "plus", "primary");
    private readonly TextBox _search = new() { PlaceholderText = "Tìm tên trang, nội dung" };
    private readonly StackPanel _list = new() { Spacing = 2 };
    private readonly Button _trashBtn = new() { Classes = { "ghost" }, HorizontalAlignment = HorizontalAlignment.Stretch };
    /// <summary>Nút từng trang trong danh sách (công cụ chụp màn hình kiểm tra).</summary>
    internal readonly Dictionary<string, Button> ListButtons = new();

    // ── phải ──
    internal readonly TextBox NameBox = new() { FontSize = 16, FontWeight = FontWeight.SemiBold, MinWidth = 220, MaxLength = 120 };
    internal readonly ComboBox ShareBox = new() { MinWidth = 215 };
    private readonly TextBlock _shareText = new() { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _import = new() { Content = "Nhập Excel…" }, _export = new() { Content = "Xuất Excel…" };
    private readonly Button _delete = new() { Content = "Xóa trang", Classes = { "danger" } };
    private readonly Button _restore = new() { Content = "Khôi phục", Classes = { "primary" } }, _purge = new() { Content = "Xóa hẳn", Classes = { "danger" } };
    private readonly Button _undo = new() { Padding = new Thickness(8, 0), MinWidth = 0 }, _redo = new() { Padding = new Thickness(8, 0), MinWidth = 0 };
    private readonly ToolRow _fmtRow = new() { Margin = new Thickness(0, 0, 0, 6) };
    private readonly TextBlock _info = new() { Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _cell = new() { FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(12, 0, 0, 0) };
    private readonly DockPanel _right = new();
    private readonly TextBlock _empty = new() { Classes = { "muted" }, HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center, TextAlignment = TextAlignment.Center };

    private List<EntryService.PageInfo> _pages = new();
    private EntryService.PageInfo? _page;
    private bool _trash, _loading, _sync, _dirty;
    private string _state = "";

    public GhiChuView()
    {
        _grid = new SheetGrid(_model) { RowChecks = false, ShowTotals = false, AutoNumberFormat = false, Filterable = false, SpareRows = 60, EmptyText = "Trang trống." };
        var nut = DinhDangO.TaoNut();
        _fmt = new DinhDangO(this, _grid, () => _page is not null && !_model.ReadOnly, () => _grid.IsKeyboardFocusWithin, nut);
        _grid.CellBackground = _fmt.Nen;
        _grid.CellForeground = _fmt.Chu;
        _model.Derive = TinhCongThuc;
        _grid.AddMenuItems(ColumnMenu());

        // trái
        var left = new DockPanel { Width = 216, Margin = new Thickness(0, 0, 10, 0) };
        _newBtn.HorizontalAlignment = HorizontalAlignment.Stretch; _newBtn.HorizontalContentAlignment = HorizontalAlignment.Center;
        _search.Margin = new Thickness(0, 8, 0, 6);
        _trashBtn.Margin = new Thickness(0, 6, 0, 0);
        DockPanel.SetDock(_newBtn, Dock.Top); DockPanel.SetDock(_search, Dock.Top); DockPanel.SetDock(_trashBtn, Dock.Bottom);
        left.Children.Add(_newBtn); left.Children.Add(_search); left.Children.Add(_trashBtn);
        left.Children.Add(new ScrollViewer { Content = _list, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled });

        // phải: hàng 1 tên trang + chia sẻ + Excel + xóa, hàng 2 định dạng, bảng, chân trang
        ShareBox.ItemsSource = ShareLabels;
        ToolTip.SetTip(ShareBox, "Ai xem và sửa được trang này (chỉ người tạo trang đổi được)");
        ToolTip.SetTip(NameBox, "Tên trang: sửa rồi bấm Enter");
        var top = new ToolRow { Margin = new Thickness(0, 0, 0, 6) };
        top.Children.Add(ToolRow.Pin(NameBox)); top.Children.Add(ToolRow.Pin(ShareBox)); top.Children.Add(ToolRow.Pin(_shareText));
        top.Children.Add(ToolRow.Gap());
        foreach (var b in new[] { _import, _export, _delete, _restore, _purge }) top.Children.Add(ToolRow.Right(b));

        _undo.Content = Icon.Make("undo", 16);
        var re = Icon.Make("undo", 16); re.RenderTransform = new ScaleTransform(-1, 1); _redo.Content = re;
        ToolTip.SetTip(_undo, "Hoàn tác (Ctrl+Z)"); ToolTip.SetTip(_redo, "Làm lại (Ctrl+Y)");
        StackPanel Nhom(params Control[] c) { var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = c.Length > 2 ? 2 : 0 }; foreach (var x in c) s.Children.Add(x); return s; }
        foreach (var n in new[] { Nhom(_undo, _redo), Nhom(nut.Bold, nut.Italic, nut.Under, nut.Strike), Nhom(nut.FillQuick, nut.FillMenu), Nhom(nut.TextQuick, nut.TextMenu) })
            _fmtRow.Children.Add(ToolRow.Pin(n));

        var foot = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto"), Margin = new Thickness(2, 6, 2, 0) };
        Grid.SetColumn(_cell, 1); foot.Children.Add(_info); foot.Children.Add(_cell);
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(_fmtRow, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        _right.Children.Add(top); _right.Children.Add(_fmtRow); _right.Children.Add(foot);
        _right.Children.Add(new Border { BorderBrush = AppTheme.Brush("#D0D7E2"), BorderThickness = new Thickness(1), Child = _grid });

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(left, Dock.Left); root.Children.Add(left);
        root.Children.Add(new Panel { Children = { _right, _empty } });
        Content = root;

        // sự kiện
        _newBtn.IsVisible = _import.IsVisible = Svc.CanEdit;
        _newBtn.Click += async (_, _) => await NewPage();
        _trashBtn.Click += async (_, _) => { if (await FlushAsync()) { _trash = !_trash; _search.Text = ""; Close(); ReloadList(null); OpenFirst(); } };
        _search.TextChanged += (_, _) => { _searchTimer.Stop(); _searchTimer.Start(); };
        _searchTimer.Tick += async (_, _) => { _searchTimer.Stop(); await SearchAsync(); };
        NameBox.KeyDown += (_, e) => { if (e.Key == Key.Enter) { e.Handled = true; _grid.Focus(); } else if (e.Key == Key.Escape && _page is not null) { NameBox.Text = _page.Name; e.Handled = true; _grid.Focus(); } };
        NameBox.LostFocus += async (_, _) => await RenameAsync();
        ShareBox.SelectionChanged += async (_, e) => { if (!_sync && ReferenceEquals(e.Source, ShareBox)) await ShareAsync(); };
        _import.Click += async (_, _) => await ImportAsync();
        _export.Click += async (_, _) => await ExportAsync();
        _delete.Click += async (_, _) => await DeleteAsync();
        _restore.Click += async (_, _) => await RestoreAsync();
        _purge.Click += async (_, _) => await PurgeAsync();
        _undo.Click += (_, _) => { if (!_model.ReadOnly) { _model.Undo(); _grid.Refresh(); _grid.Focus(); } };
        _redo.Click += (_, _) => { if (!_model.ReadOnly) { _model.Redo(); _grid.Refresh(); _grid.Focus(); } };
        _model.Changed += () => { if (!_loading) MarkDirty(); };
        _grid.SortChanged += () => { if (!_loading && _page is not null && !_model.ReadOnly) MarkDirty(); };
        _grid.SelectionChanged += PaintCell;
        // kéo rộng cột không đi qua GridModel.Changed → so độ rộng sau khi thả chuột
        _grid.AddHandler(PointerReleasedEvent, (_, _) => Dispatcher.UIThread.Post(() => { if (_page is not null && !_model.ReadOnly && !_loading && WidthSig() != _widths) MarkDirty(); }), RoutingStrategies.Bubble, handledEventsToo: true);
        _autosave.Tick += async (_, _) => { _autosave.Stop(); await SaveAsync(); };
        _poll.Tick += async (_, _) => await PollAsync();
        KeyDown += async (_, e) => { if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; _autosave.Stop(); await SaveAsync(); } };
        AttachedToVisualTree += (_, _) => { if (!Ui.SkipReload(this) && !_dirty) RefreshAll(); _poll.Start(); };
        DetachedFromVisualTree += async (_, _) => { _poll.Stop(); _autosave.Stop(); if (_dirty) await SaveAsync(); };
        Close();
    }

    // ------------------------------------------------------------------ danh sách trang

    private static string Short(string at) => DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM HH:mm") : at;
    private static string ShareTag(EntryService.PageInfo p) => p.Share switch
    {
        EntryService.ShareRieng => "Chỉ mình tôi",
        EntryService.ShareXem => Svc.IsOwner(p) ? "Chỉ tôi sửa" : "Chỉ xem",
        _ => "Dùng chung",
    };

    private void RefreshAll()
    {
        var id = _page?.Id;
        ReloadList(null);
        if (id is not null && _pages.FirstOrDefault(p => p.Id == id) is { } cur) { if (_page is null || cur.UpdatedAt != _page.UpdatedAt || cur.Share != _page.Share || cur.Name != _page.Name) Open(cur, keep: true); }
        else { Close(); OpenFirst(); }
    }

    private void ReloadList(string? _)
    {
        try { _pages = Svc.Pages(_trash).OrderByDescending(p => p.UpdatedAt, StringComparer.Ordinal).ToList(); }
        catch (BusinessException ex) { _pages = new(); _empty.Text = ex.Message; }
        _hits = null;
        PaintList();
        if ((_search.Text ?? "").Trim().Length > 0) { _searchTimer.Stop(); _searchTimer.Start(); }
        var n = 0; try { n = _trash ? 0 : Svc.Pages(true).Count; } catch (BusinessException) { }
        _trashBtn.Content = _trash ? "‹ Về danh sách trang" : n > 0 ? $"Thùng rác ({n})" : "Thùng rác";
    }

    private HashSet<string>? _hits;   // null = không lọc
    private int _searchSeq;
    private async Task SearchAsync()
    {
        var q = (_search.Text ?? "").Trim(); var seq = ++_searchSeq;
        if (q.Length == 0) { _hits = null; PaintList(); return; }
        // trang đang mở tìm trên bảng (KHÔNG đọc lại từ dữ liệu: đọc lại sẽ làm mất dấu «máy khác vừa sửa» của phần đang gõ dở)
        var open = _page?.Id; var pages = _pages.Where(p => p.Id != open).ToList();
        var f = GridFilter.Fold(q);
        var here = _page is not null && (GridFilter.Fold(_page.Name).Contains(f) || _model.Snapshot().Any(r => Enumerable.Range(0, Math.Min(r.Length, _model.ColCount)).Any(c => _model.Columns[c].Key != EntryService.ColorKey && GridFilter.Fold(r[c]).Contains(f))));
        List<EntryService.PageInfo> found;
        try { found = await Task.Run(() => Svc.TimTrang(pages, q)); }
        catch (Exception ex) { _state = "Tìm lỗi: " + ex.Message; PaintInfo(); return; }
        if (seq != _searchSeq) return;
        _hits = found.Select(p => p.Id).ToHashSet();
        if (here) _hits.Add(open!);
        PaintList();
    }

    private void PaintList()
    {
        _list.Children.Clear(); ListButtons.Clear();
        foreach (var p in _pages.Where(p => _hits is null || _hits.Contains(p.Id)))
        {
            var sp = new StackPanel { Spacing = 1 };
            sp.Children.Add(new TextBlock { Text = p.Name, FontWeight = FontWeight.SemiBold, FontSize = 13.5, TextTrimming = TextTrimming.CharacterEllipsis });
            sp.Children.Add(new TextBlock { Text = $"{ShareTag(p)} · {Short(p.UpdatedAt)}", FontSize = 12, Foreground = AppTheme.Muted, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "keep" });
            var b = new Button { Classes = { "uitem" }, Content = sp };
            if (p.Id == _page?.Id) b.Classes.Add("sel");
            ToolTip.SetTip(b, p.Name + (p.Owner.Length > 0 ? $"\n{p.Owner} tạo {Short(p.CreatedAt)}" : ""));
            var id = p.Id;
            b.Click += async (_, _) => { if (id != _page?.Id && await FlushAsync() && _pages.FirstOrDefault(x => x.Id == id) is { } it) Open(it); };
            ListButtons[id] = b; _list.Children.Add(b);
        }
        if (_list.Children.Count == 0)
            _list.Children.Add(new TextBlock { Text = _hits is not null ? "Không có trang nào khớp." : _trash ? "Thùng rác trống." : "Chưa có trang nào.", Classes = { "muted" }, Margin = new Thickness(8, 8), TextWrapping = TextWrapping.Wrap });
    }

    // ------------------------------------------------------------------ mở / đóng trang

    private void Close()
    {
        _autosave.Stop();
        _page = null; _dirty = false; _state = "";
        _right.IsVisible = false; _empty.IsVisible = true;
        _empty.Text = _trash ? "Thùng rác: chọn một trang bên trái để xem, khôi phục hoặc xóa hẳn."
            : Svc.CanEdit ? "Chưa mở trang nào. Bấm «Trang mới» để bắt đầu ghi." : "Chưa có trang ghi chú nào được chia sẻ.";
    }

    private void OpenFirst()
    {
        if (_trash || _pages.Count == 0) return;
        var last = ""; try { last = App.Services.Settings.Get(LastKey); } catch { }
        Open(_pages.FirstOrDefault(p => p.Id == last) ?? _pages[0]);
    }

    private void Open(EntryService.PageInfo p, bool keep = false)
    {
        List<string[]> rows;
        try { rows = Svc.LoadWithColors(p); }
        catch (Exception ex) { _ = Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex)); Close(); ReloadList(null); return; }
        var (r, c) = keep ? (_grid.Row, _grid.Col) : (0, 0);
        _page = p;
        LoadModel(p.Columns, rows);
        _dirty = false; _state = "";
        _right.IsVisible = true; _empty.IsVisible = false;
        PaintHead();
        _grid.Refresh(); _grid.Select(Math.Max(0, r), Math.Max(0, c));
        if (!p.Deleted) try { App.Services.Settings.Set(LastKey, p.Id); } catch { }
        PaintList(); PaintInfo(); PaintCell();
    }

    private void PaintHead()
    {
        if (_page is not { } p) return;
        var edit = Svc.CanEditPage(p) && !p.Deleted; var owner = Svc.IsOwner(p);
        _model.ReadOnly = !edit;
        _sync = true;
        NameBox.Text = p.Name; NameBox.IsReadOnly = !edit;
        ShareBox.SelectedIndex = Math.Max(0, Array.IndexOf(ShareKeys, p.Share));
        _sync = false;
        ShareBox.IsVisible = owner && edit;
        _shareText.IsVisible = !ShareBox.IsVisible;
        _shareText.Text = p.Deleted ? "Trong thùng rác, chỉ xem" : p.Share == EntryService.ShareXem && !owner ? $"{p.Owner} chia sẻ, chỉ xem" : !Svc.CanEdit ? "Chỉ xem" : $"{p.Owner} chia sẻ, mọi người cùng sửa";
        _fmtRow.IsVisible = edit;
        _import.IsVisible = Svc.CanEdit && !_trash;
        _export.IsVisible = Svc.CanExport;
        _delete.IsVisible = !p.Deleted && Svc.CanDeletePage(p);
        _restore.IsVisible = p.Deleted && Svc.CanDeletePage(p);
        _purge.IsVisible = p.Deleted && Svc.CanPurgePage(p);
    }

    /// <summary>Nạp cột + cột ẩn màu ô (cuối, rộng 0); cột có công thức chỉ đọc.</summary>
    private void LoadModel(IEnumerable<GridColumn> cols, IEnumerable<string[]> rows)
    {
        _loading = true;
        var list = cols.Select(c => { var x = c.Clone(); x.ReadOnly = c.Formula.Length > 0; return x; }).ToList();
        list.Add(new GridColumn(EntryService.ColorKey, "", 0) { ReadOnly = true });
        _model.Load(list, rows);
        _loading = false;
        _widths = WidthSig();
    }

    private string _widths = "";
    private string WidthSig() => string.Join(",", _model.Columns.Select(c => Math.Round(c.Width)));

    /// <summary>Cột và dòng của trang theo dạng lõi lưu: màu ô ở cuối; cột đang ẩn giữ độ rộng cũ.</summary>
    private (List<GridColumn> Cols, List<string[]> Rows) Chup()
    {
        var idx = Enumerable.Range(0, _model.ColCount).Where(i => _model.Columns[i].Key != EntryService.ColorKey).ToList();
        var cc = _model.Columns.FindIndex(c => c.Key == EntryService.ColorKey);
        var cols = idx.Select(i =>
        {
            var c = _model.Columns[i].Clone();
            if (c.Width < 4) c.Width = _page?.Columns.FirstOrDefault(x => x.Key == c.Key) is { Width: >= 4 } o ? o.Width : 100;
            return c;
        }).ToList();
        var rows = _model.Snapshot().Select(r => idx.Append(cc).Select(i => i >= 0 && i < r.Length ? r[i] : "").ToArray()).ToList();
        return (cols, rows);
    }

    // ------------------------------------------------------------------ chân trang

    private void PaintInfo()
    {
        if (_page is not { } p) return;
        var t = p.Owner.Length > 0 ? $"{p.Owner} tạo · " : "";
        _info.Text = $"{t}sửa lần cuối {Short(p.UpdatedAt)}" + (p.UpdatedBy.Length > 0 && p.UpdatedBy != p.Owner ? $" ({p.UpdatedBy})" : "") + (_state.Length > 0 ? " · " + _state : "");
    }

    private void PaintCell()
    {
        if (_page is null) { _cell.Text = ""; return; }
        var s = _grid.Selection;
        _cell.Text = s.Single ? $"Ô {GridModel.ColumnName(Math.Max(0, s.C1))}{s.R1 + 1}" : $"Chọn {_grid.VSel.Rows:#,0} × {s.Cols} ô";
    }

    // ------------------------------------------------------------------ lưu (tự lưu sau 2 giây ngừng gõ)

    private void MarkDirty()
    {
        if (_page is null) return;
        _dirty = true; _state = "chưa lưu…"; PaintInfo();
        _autosave.Stop(); _autosave.Interval = TimeSpan.FromSeconds(_model.RowCount > 10000 ? 10 : 2); _autosave.Start();
    }

    /// <summary>Lưu phần đang sửa trước khi rời trang; false = chưa lưu được, ở lại trang.</summary>
    private async Task<bool> FlushAsync() { _autosave.Stop(); await RenameAsync(); return !_dirty || await SaveAsync(); }

    private Task<bool>? _saveTask;
    private async Task<bool> SaveAsync()
    {
        while (_saveTask is { IsCompleted: false } running) { try { await running; } catch { } }
        var t = SaveCoreAsync(); _saveTask = t; return await t;
    }

    private async Task<bool> SaveCoreAsync()
    {
        if (_page is not { } page || !_dirty || _model.ReadOnly) return true;
        _grid.ApplySortToData();
        var (cols, rows) = Chup();
        var version = _model.Version; var widths = WidthSig();
        _state = "đang lưu…"; PaintInfo();
        try
        {
            var saved = await Task.Run(() => Svc.Save(page, cols, rows));
            _widths = widths;
            var i = _pages.FindIndex(p => p.Id == saved.Id); if (i >= 0) _pages[i] = saved;
            if (_page?.Id == saved.Id)
            {
                _page = saved;
                if (_model.Version == version && WidthSig() == widths) _dirty = false;
                _state = _dirty ? "chưa lưu…" : "đã tự lưu";
                PaintInfo();
            }
            PaintList();
            return true;
        }
        catch (SheetConflictException)
        {
            await _grid.CopyAllAsync();
            await Ui.Message(this, "Trang này vừa được máy khác sửa nên phần bạn vừa ghi CHƯA được lưu (để không ghi đè dữ liệu của họ).\n\n" +
                                   "Toàn bộ bảng của bạn đã được chép vào bộ nhớ. Bấm Đồng ý để tải bản mới nhất, rồi Ctrl+V vào chỗ cần nếu muốn đưa lại phần của mình.", "Trang vừa được sửa ở máy khác");
            _dirty = false; ReloadList(null);
            if (_pages.FirstOrDefault(p => p.Id == page.Id) is { } p2) Open(p2, keep: true); else { Close(); OpenFirst(); }
            return false;
        }
        catch (Exception ex)
        {
            _state = "lưu lỗi"; PaintInfo();
            await Ui.Message(this, ex is BusinessException ? ex.Message + "\n\nPhần vừa ghi vẫn còn trên màn hình, chép ra chỗ khác nếu cần giữ." : Ui.Describe(ex), "Chưa lưu được");
            return false;
        }
    }

    /// <summary>Máy khác tạo / sửa / đổi chia sẻ trang → danh sách tự cập nhật; trang đang mở đọc lại khi mình không sửa dở.</summary>
    private async Task PollAsync()
    {
        if (_dirty || _trash) return;
        List<EntryService.PageInfo> now;
        try { now = await Task.Run(() => Svc.Pages()); } catch { return; }
        if (_dirty || _trash || _grid.Editing || NameBox.IsFocused || ShareBox.IsDropDownOpen) return;
        string Sig(IEnumerable<EntryService.PageInfo> l) => string.Join("\n", l.OrderBy(p => p.Id, StringComparer.Ordinal).Select(p => $"{p.Id}|{p.UpdatedAt}|{p.Share}|{p.Name}"));
        if (Sig(now) == Sig(_pages)) return;
        RefreshAll();
    }

    // ------------------------------------------------------------------ việc với trang

    private string TenMoi()
    {
        var b = "Ghi chú " + DateTime.Now.ToString("dd/MM"); var n = b; var k = 2;
        while (_pages.Any(p => p.Name.Equals(n, StringComparison.OrdinalIgnoreCase))) n = $"{b} ({k++})";
        return n;
    }

    private async Task NewPage()
    {
        if (!await FlushAsync()) return;
        if (_trash) { _trash = false; ReloadList(null); }
        EntryService.PageInfo? p = null; var name = TenMoi();
        if (!await Ui.Run(this, () => p = Svc.Create(name, EntryService.GhiChuTpl))) return;
        _search.Text = ""; ReloadList(null); Open(_pages.FirstOrDefault(x => x.Id == p!.Id) ?? p!);
        Dispatcher.UIThread.Post(() => { NameBox.Focus(); NameBox.SelectAll(); });
    }

    private async Task RenameAsync()
    {
        if (_page is not { } p || NameBox.IsReadOnly || _sync) return;
        var n = (NameBox.Text ?? "").Trim();
        if (n == p.Name) return;
        if (n.Length == 0) { NameBox.Text = p.Name; return; }
        _page = p with { Name = n };   // ghi nhận trước để LostFocus + chuyển trang không đổi tên 2 lần
        if (!await Ui.Run(this, () => Svc.Rename(p.Id, n))) { if (_page?.Id == p.Id) { _page = _page with { Name = p.Name }; NameBox.Text = p.Name; } return; }
        var i = _pages.FindIndex(x => x.Id == p.Id); if (i >= 0) _pages[i] = _pages[i] with { Name = n };
        PaintList();
    }

    private async Task ShareAsync()
    {
        if (_page is not { } p || ShareBox.SelectedIndex < 0) return;
        var share = ShareKeys[ShareBox.SelectedIndex];
        if (share == p.Share) return;
        if (await Ui.Run(this, () => Svc.SetShare(p.Id, share)) && _page?.Id == p.Id)
        {
            _page = _page with { Share = share };
            var i = _pages.FindIndex(x => x.Id == p.Id); if (i >= 0) _pages[i] = _pages[i] with { Share = share };
            PaintList();
        }
        PaintHead();
    }

    private async Task DeleteAsync()
    {
        if (_page is not { } p || !await FlushAsync()) return;
        if (!await Ui.Confirm(this, $"Đưa trang «{p.Name}» vào Thùng rác? Vẫn khôi phục lại được.", "Xóa trang", "Xóa trang")) return;
        if (!await Ui.Run(this, () => Svc.Delete(p.Id))) return;
        Close(); ReloadList(null); OpenFirst();
    }

    private async Task RestoreAsync()
    {
        if (_page is not { } p || !await Ui.Run(this, () => Svc.Restore(p.Id))) return;
        _trash = false; Close(); ReloadList(null);
        if (_pages.FirstOrDefault(x => x.Id == p.Id) is { } it) Open(it);
    }

    private async Task PurgeAsync()
    {
        if (_page is not { } p || !await Ui.Confirm(this, $"Xóa hẳn trang «{p.Name}»? Không lấy lại được.", "Xóa hẳn", "Xóa hẳn")) return;
        if (!await Ui.Run(this, () => Svc.Delete(p.Id, forever: true))) return;
        Close(); ReloadList(null);
    }

    // ------------------------------------------------------------------ Excel

    private async Task ImportAsync()
    {
        var path = await Ui.OpenFile(this, "Chọn file Excel", "xlsx;xlsm;xls;csv", "Excel / CSV");
        if (path is null || !await FlushAsync()) return;
        EntryService.ExcelDoc d = null!;
        if (!await Ui.RunAsync(this, async () => d = await Task.Run(() => EntryService.ReadGhiChu(path)))) return;
        var name = Path.GetFileNameWithoutExtension(path);
        if (d.Sheets.Count > 1)
        {
            if (await Ui.Choose(this, "File có nhiều trang tính. Chọn trang cần nhập thành trang ghi chú mới:", "Nhập Excel", d.Sheets) is not { } pick) return;
            var sheet = d.Sheets[pick.Index]; name += " - " + sheet;
            if (pick.Index > 0 && !await Ui.RunAsync(this, async () => d = await Task.Run(() => EntryService.ReadGhiChu(path, sheet)))) return;
        }
        EntryService.PageInfo? p = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => { p = Svc.Create(name, EntryService.GhiChuTpl); p = Svc.Save(p, d.Cols, d.Rows); }))) return;
        _trash = false; _search.Text = ""; ReloadList(null); Open(_pages.FirstOrDefault(x => x.Id == p!.Id) ?? p!);
    }

    private async Task ExportAsync()
    {
        if (_page is not { } p) return;
        var path = await Ui.SaveFile(this, "Xuất Excel", Ui.SafeFileName(p.Name) + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        _grid.ApplySortToData();
        var (cols, rows) = Chup();
        if (await Ui.RunAsync(this, () => Task.Run(() => Svc.ExportExcel(path, p.Name, cols, rows)))) Ui.Exported(this, path);
    }

    // ------------------------------------------------------------------ cột: chèn / xóa / đặt tên / công thức (chuột phải)

    private MenuItem ColumnMenu()
    {
        var m = new MenuItem { Header = "Cột" };
        MenuItem I(string h, Func<Task> a) { var x = new MenuItem { Header = h }; x.Click += async (_, _) => { if (_page is not null && !_model.ReadOnly) await a(); }; m.Items.Add(x); return x; }
        I("Chèn cột bên trái", () => DoiCot((c, r) => GhiChuCot.Chen(c, r, Cot1, SoCot)));
        I("Chèn cột bên phải", () => DoiCot((c, r) => GhiChuCot.Chen(c, r, Cot2 + 1, SoCot), SoCot));
        I("Xóa cột", XoaCot);
        m.Items.Add(new Separator());
        I("Đặt tên cột…", DatTen);
        I("Công thức cả cột…", CongThucCot);
        _grid.MenuOpening += () => m.IsVisible = _page is not null && !_model.ReadOnly;
        return m;
    }

    /// <summary>Vị trí cột đang chọn trong bộ cột của trang (không đếm cột ẩn màu ô).</summary>
    private int Trang(int modelCol) => Math.Clamp(Enumerable.Range(0, Math.Min(modelCol, _model.ColCount)).Count(i => _model.Columns[i].Key != EntryService.ColorKey), 0, _model.ColCount - 2);
    private int Cot1 => Trang(_grid.Selection.C1);
    private int Cot2 => Trang(_grid.Selection.C2);
    private int SoCot => Cot2 - Cot1 + 1;

    private async Task DoiCot(Func<List<GridColumn>, List<string[]>, (List<GridColumn>, List<string[]>)> f, int sang = 0)
    {
        _grid.ApplySortToData();
        var (cols, rows) = Chup(); var row = _grid.Row; var col = Cot1 + sang;
        (List<GridColumn> C, List<string[]> R) kq;
        try { kq = f(cols, rows); }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message); return; }
        foreach (var (r, c, v) in EntryRules.RecomputeAll(kq.C, kq.R)) if (c < kq.C.Count) kq.R[r][c] = v;
        LoadModel(kq.C, kq.R);
        MarkDirty();
        _grid.Refresh(); _grid.Select(Math.Max(0, row), Math.Clamp(col, 0, kq.C.Count - 1)); _grid.Focus();
    }

    private async Task XoaCot()
    {
        int a = Cot1, b = Cot2; var (_, rows) = Chup();
        var n = rows.Sum(r => Enumerable.Range(a, b - a + 1).Count(c => r[c].Length > 0));
        var ten = a == b ? "cột " + GridModel.ColumnName(a) : $"các cột {GridModel.ColumnName(a)} đến {GridModel.ColumnName(b)}";
        if (n > 0 && !await Ui.Confirm(this, $"Xóa {ten} ({n:#,0} ô có chữ)? Việc này không hoàn tác bằng Ctrl+Z được.", "Xóa cột", "Xóa cột")) return;
        await DoiCot((c, r) => GhiChuCot.Xoa(c, r, a, b));
    }

    private async Task DatTen()
    {
        var i = Cot1; var (cols, _) = Chup(); var chu = GridModel.ColumnName(i);
        var t = await Ui.Prompt(this, $"Tên hiện ở đầu cột {chu}. Để trống thì về chữ {chu}.", "Đặt tên cột", GhiChuCot.TenMacDinh(cols, i) ? "" : cols[i].Header);
        if (t is null) return;
        t = t.Trim(); if (t.Length == 0) t = chu;
        if (cols.Where((_, k) => k != i).Any(c => c.Header.Equals(t, StringComparison.OrdinalIgnoreCase))) { await Ui.Message(this, $"Đã có cột tên «{t}»."); return; }
        await DoiCot((c, r) => { var res = c.Select(x => x.Clone()).ToList(); res[i].Header = t; return (EntryService.RenameRefs(c, res), r); });
    }

    private async Task CongThucCot()
    {
        var i = Cot1; var (cols, rows) = Chup();
        var t = await Ui.Prompt(this, $"Công thức cho cả cột {cols[i].Header}, tính theo từng dòng. Ví dụ: =B*C hoặc =ROUND(B/C,2). Để trống thì bỏ công thức, số đã tính giữ lại.", "Công thức cả cột", cols[i].Formula);
        if (t is null) return;
        t = t.Trim(); if (t.Length > 0 && !t.StartsWith('=')) t = "=" + t;
        if (t.Length > 0)
        {
            if (CongThuc.Check(t) is { } err) { await Ui.Message(this, err); return; }
            if (GhiChuCot.Goi(t, cols).Contains(i)) { await Ui.Message(this, "Công thức không được dùng chính cột này."); return; }
            var n = rows.Count(r => r[i].Length > 0);
            if (cols[i].Formula.Length == 0 && n > 0 && !await Ui.Confirm(this, $"Cột {cols[i].Header} đang có {n:#,0} ô có chữ, công thức sẽ thay hết các ô đó. Tiếp tục?", "Công thức cả cột", "Thay bằng công thức")) return;
        }
        await DoiCot((c, r) => { var res = c.Select(x => x.Clone()).ToList(); res[i].Formula = t; return (res, r); });
    }

    /// <summary>Sửa ô → tính lại các cột có công thức ở đúng những dòng vừa đổi.</summary>
    private IEnumerable<(int r, int c, string v)> TinhCongThuc(IReadOnlyList<(int r, int c, string before, string after)> changed)
    {
        if (_model.Columns.All(c => c.Formula.Length == 0)) return Array.Empty<(int, int, string)>();
        var cc = _model.Columns.FindIndex(c => c.Key == EntryService.ColorKey);
        var idx = Enumerable.Range(0, _model.ColCount).Where(i => i != cc).ToList();
        var cols = idx.Select(i => _model.Columns[i]).ToList();
        var rs = changed.Where(x => x.c != cc).Select(x => x.r).Distinct().Where(r => r < _model.RowCount).ToList();
        var rows = rs.Select(r => (IReadOnlyList<string>)idx.Select(i => _model.Get(r, i)).ToArray()).ToList();
        return EntryRules.RecomputeAll(cols, rows).Select(x => (rs[x.r], idx[x.c], x.v)).ToList();
    }
}
