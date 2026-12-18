using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Controls.Primitives;
using Avalonia.Media;
using Avalonia.Threading;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>Module Nhập liệu: các trang dạng lưới Excel, tự lưu, nhập / xuất Excel, mẫu cột.</summary>
public partial class EntryView : UserControl, IPage
{
    public string Title => "Nhập liệu";
    public string Subtitle => "Bảng nhập kiểu Excel: chép / dán thẳng từ Excel, tự lưu, dùng chung qua mạng LAN.";

    private readonly EntryService _svc;
    private EntryService Svc => _svc;
    private readonly GridModel _model = new();
    private readonly SheetGrid _grid;
    private EntryService.PageInfo? _page;
    private bool _dirty, _loading, _saving;
    private readonly DispatcherTimer _autosave = new() { Interval = TimeSpan.FromSeconds(2) };
    private List<Item> _items = new();
    // 1.309: Danh sách trang = SheetGrid chỉ xem (hàng thấp, dòng tìm theo cột, sắp xếp ở tiêu đề, ô tích đầu dòng)
    private readonly GridModel _pgModel = new() { ReadOnly = true };
    private SheetGrid _pg = null!;
    private List<Item> _shown = new();
    private bool _pgSync;
    private Item? CurItem => _pg.Selection.R1 is var r && r >= 0 && r < _shown.Count ? _shown[r] : null;
    /// <summary>1.288: id mẫu → tên mẫu (nạp lại mỗi lần tải danh sách trang).</summary>
    internal static Dictionary<string, string> TplNames = new();
    private bool _loaiSync;

    public sealed class Item(EntryService.PageInfo page) : System.ComponentModel.INotifyPropertyChanged
    {
        public EntryService.PageInfo Page { get; } = page;
        /// <summary>1.289: các trang đã tích — giữ THEO MÃ TRANG (không theo đối tượng dòng) nên dòng dựng lại / thay thế (tự lưu, tải lại danh sách) không làm số trang tích lệch với dấu tích đang thấy.</summary>
        internal static readonly HashSet<string> TickIds = new();
        /// <summary>1.117: ô tích đầu dòng ở Danh sách trang (Xóa / Khôi phục nhiều trang một lần).</summary>
        public bool Checked
        {
            get => TickIds.Contains(Page.Id);
            set { if (TickIds.Contains(Page.Id) == value) return; if (value) TickIds.Add(Page.Id); else TickIds.Remove(Page.Id); PropertyChanged?.Invoke(this, new(nameof(Checked))); }
        }
        public event System.ComponentModel.PropertyChangedEventHandler? PropertyChanged;
        public string Name => Page.Name;
        /// <summary>1.288: tên mẫu của trang (phân loại file) — tra từ <see cref="TplNames"/>; trang nạp từ Excel không có mẫu → «Excel».</summary>
        public string Loai => TplNames.TryGetValue(Page.Template, out var n) ? n : Page.Template == "excel" ? "Excel (nạp file)" : Page.Template.Length > 0 ? Page.Template : "Trống";
        public string Line => $"{Page.Rows:#,0} dòng · {Short(Page.UpdatedAt)}" + (Page.UpdatedBy.Length > 0 ? " · " + Page.UpdatedBy : "");
        public string RowsText => Page.Rows.ToString("#,0", CultureInfo.InvariantCulture);
        public string When => DateTime.TryParse(Page.UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yy HH:mm") : Page.UpdatedAt;
        public string By => Page.UpdatedBy;
        public override string ToString() => Name;
        internal static string Short(string at) => DateTime.TryParse(at, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM HH:mm") : at;
    }

    public EntryView() : this(false) { }

    /// <summary>1.423: chế độ GIA CÔNG (nhúng trong Gia công › Nhập) — dùng lõi riêng <see cref="KhoLanh.Core.AppServices.GiaCongNhap"/> (database «gia-cong-nxt»), mẫu Gia công, trang mới tên «Gia công …».</summary>
    public bool GcMode { get; }
    /// <summary>Lõi trang đang dùng (Nhập liệu / Kiểm kê: <c>App.Services.Entry</c>; Gia công: <c>App.Services.GiaCongNhap</c>).</summary>
    public EntryService Service => _svc;
    public static EntryView GiaCong() => new(true, App.Services.GiaCongNhap, gc: true);

    /// <summary>1.302: chế độ CHỈ KIỂM KÊ (nhúng trong Kiểm kê › Nhập kiểm kê) — danh sách chỉ trang kiểm kê, trang mới / bảng trống theo mẫu Kiểm kê, bỏ tab Bảng dữ liệu (tổng hợp ở tab Số liệu tổng hợp của Kiểm kê).</summary>
    public bool KkOnly { get; }
    /// <summary>Trang đang sửa chưa lưu (Kiểm kê hỏi khi rời trang).</summary>
    public bool IsDirty => _dirty;
    /// <summary>Có lưu trang nào từ lần gọi <see cref="TakeSaved"/> trước (Kiểm kê biết để đọc lại số liệu).</summary>
    private bool _savedAny;
    public bool TakeSaved() { var x = _savedAny; _savedAny = false; return x; }
    /// <summary>1.331: trang đang mở đã bị đổi từ nơi khác (Xuất kiểm kê ghi SL xuất / hoàn xuất) → đọc lại trang (không làm khi còn sửa dở).</summary>
    public void ReopenCurrent()
    {
        if (_page is null || _dirty) return;
        var id = _page.Id; ReloadList(id);
        if (_items.FirstOrDefault(i => i.Page.Id == id) is { } it) Open(it.Page);
    }
    /// <summary>Lưu trang đang sửa dở (nếu có).</summary>
    public async Task<bool> FlushAsync() => !_dirty || _model.ReadOnly || await SaveAsync(quiet: true);
    private EntryService.Template KkTpl() => GcMode ? Svc.Templates().FirstOrDefault(t => t.Id == "gia-cong") ?? EntryService.GiaCongTpl : Svc.Templates().FirstOrDefault(t => t.Id == "kiem-ke") ?? EntryService.BuiltIn[1];
    private EntryService.Template DraftTpl() => KkOnly ? KkTpl() : Svc.Templates().FirstOrDefault(t => t.Id == "trong") ?? EntryService.BuiltIn[0];
    private List<EntryService.PageInfo> ListPages(bool trash) => Svc.Pages(trash).Where(p => !KkOnly || KhoLanh.Core.KiemKe.KiemKeService.IsKkPage(p)).ToList();

    public EntryView(bool kkOnly) : this(kkOnly, App.Services.Entry, false) { }

    private EntryView(bool kkOnly, EntryService svc, bool gc)
    {
        _svc = svc; GcMode = gc;
        KkOnly = kkOnly;
        InitializeComponent();
        _grid = new SheetGrid(_model) { IsVisible = false, RowChecks = false };   // 1.94: bảng Nhập liệu không cần ô tích
        _grid.Display = FormatCell;
        if (kkOnly) _grid.TotalsRowFilter = r => !(r >= 0 && r < _model.RowCount && XuatKk.Het(_model.Columns, c => _model.Get(r, c)));   // 1.355: dòng đã xuất hết không cộng vào Tổng
        _grid.Suggest = SuggestFor;
        _grid.SuggestionPicked += OnSuggestionPicked;
        _grid.CellBackground = CellBg;
        _grid.FillSeries = c => c == EntryRules.VtCol(PageCols);   // 1.247: kéo ô vuông góc ở cột Vị trí → tăng số cuối như Excel
        // 1.116: ô đã tự điền (Tên / Size / Trọng lượng / Ngày / Đặc tính…) khóa tạm — nhấn đúp mới sửa, chữ xám nhạt để nhận ra
        _grid.SoftLock = (r, c) => c < _model.ColCount && !(c == XuatKk.NhapCol(PageCols) && XuatRow(r)) && IsAutoCol(_model.Columns[c]) && _model.Get(r, c).Trim().Length > 0;
        _grid.CellForeground = CellFg;
        _grid.SoftLockHit += () => { StatusText.Text = XuatRow(_grid.Row) ? "Dòng đã xuất bị khóa — bấm «Hoàn xuất» để sửa." : "Ô tự điền đang khóa — nhấn đúp để sửa."; StatusText.Foreground = AppTheme.Brush("#9A5B00"); };
        _model.Derive = DeriveCells;
        InitXuat();
        InitKkCheck();
        InitSoDoPick();
        _grid.AddMenuItems(ColorMenu());
        BuildExtraMenu();
        ColorButton.Flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ((Flyout)ColorButton.Flyout).Content = ColorPalette(false);
        TextColorButton.Flyout = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        ((Flyout)TextColorButton.Flyout).Content = ColorPalette(true);
        ColorQuick.Click += (_, _) => { if (LastColor(false) is { } c) PaintSelection(c, false); };
        TextQuick.Click += (_, _) => { if (LastColor(true) is { } c) PaintSelection(c, true); };
        ColorButton.Content = Icon.Make("chevron-down", 12); TextColorButton.Content = Icon.Make("chevron-down", 12);
        _grid.CellStyle = (r, c) => c < _model.ColCount && r < _model.RowCount ? CellColors.StyleFlags(_model.Get(r, ColorCol), _model.Columns[c].Key) : 0;
        BoldBtn.Click += (_, _) => ToggleStyle(CellColors.Bold, BoldBtn);
        ItalicBtn.Click += (_, _) => ToggleStyle(CellColors.Italic, ItalicBtn);
        UnderBtn.Click += (_, _) => ToggleStyle(CellColors.Underline, UnderBtn);
        StrikeBtn.Click += (_, _) => ToggleStyle(CellColors.Strike, StrikeBtn);
        _grid.SelectionChanged += SyncStyleButtons;
        AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Control || _page is null || _model.ReadOnly || !FormatBar.IsVisible) return;
            ToggleButton? b = e.Key == Key.B ? BoldBtn : e.Key == Key.I ? ItalicBtn : e.Key == Key.U ? UnderBtn : null;
            if (b is null) return;
            b.IsChecked = b.IsChecked != true; b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); e.Handled = true;
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        RefreshQuick();
        BuildMauTab();
        BuildBangDuLieuTab();   // 1.304: Kiểm kê cũng có tab Bảng dữ liệu (chỉ gộp trang kiểm kê)
        LoaiFilter.IsVisible = !KkOnly;
        if (KkOnly) { BottomBar.MinHeight = 0; BottomBar.Margin = new Thickness(0, 2, 0, 0); BottomBar.Padding = new Thickness(8, 2); }   // 1.316: bớt khoảng trống dưới bảng
        BuildPageGrid();
        AttachedToVisualTree += (_, _) => LoadSuggestions();
        GridHost.Children.Add(_grid);
        _grid.SortChanged += () => { if (_page is null || _model.ReadOnly) return; _dirty = true; SaveState.Text = "Chưa lưu…"; RestartAutosave(); };
        _model.Changed += () =>
        {
            if (_loading) return;
            if (_draft && !MaterializeDraft()) return;
            _dirty = true; SaveState.Text = "Chưa lưu…";
            RestartAutosave();
            UpdateStatus();
        };
        _grid.SelectionChanged += UpdateStatus;
        _autosave.Tick += async (_, _) => { _autosave.Stop(); await SaveAsync(quiet: true); };
        SearchBox.TextChanged += (_, _) => FillList();
        LoaiFilter.SelectionChanged += (_, e) => { if (_loaiSync || !ReferenceEquals(e.Source, LoaiFilter)) return; FillList(); };
        KeyDown += async (_, e) =>
        {
            if (e.Key == Key.S && e.KeyModifiers.HasFlag(KeyModifiers.Control)) { e.Handled = true; if (await KkConfirmSave()) await SaveAsync(quiet: false); }
        };
        DetachedFromVisualTree += async (_, _) => { if (_dirty) await SaveAsync(quiet: true); };
        var edit = Svc.CanEdit;
        NewButton.IsEnabled = RenameButton.IsEnabled = DeleteButton.IsEnabled = RestoreButton.IsEnabled = edit;
        SaveButton.IsVisible = ImportButton.IsVisible = FormatBar.IsVisible = ColorButton.IsVisible = TextColorButton.IsVisible = ColorQuick.IsVisible = TextQuick.IsVisible = edit;
        ExportButton.IsVisible = ExportPagesButton.IsVisible = Svc.CanExport;
        LuuTruButton.IsVisible = !GcMode && Svc.CanExport && App.Services.LuuTru.CanUse;   // 1.423: Gia công không cất vào ngăn «Nhập liệu»
        MergeButton.IsEnabled = SplitButton.IsEnabled = OrderButton.IsEnabled = edit;
        _model.ReadOnly = !edit;
        _closed = true;   // 1.256: mở module KHÔNG tự mở trang cũ — hiện bảng trống như Excel (tránh nhập nhầm vào trang đã nhập)
        ReloadList(selectId: null);
        if (_page is null) OpenDraft();
    }

    // ------------------------------------------------------------------ 1.256: bảng trống khi mở module (như mở Excel)

    /// <summary>Đang hiện bảng trống chưa thành trang: gõ / dán vào ô đầu tiên thì mới tạo trang (mẫu Trống) và lưu.</summary>
    private bool _draft;

    private void OpenDraft()
    {
        if (!Svc.CanEdit || TrashToggle.IsChecked == true) return;
        var tpl = DraftTpl();
        _loading = true;
        _page = null; _draft = true; _closed = true;
        LoadModel(tpl.Columns, Array.Empty<string[]>());
        _model.ReadOnly = false;
        _loading = false;
        _dirty = false;
        _grid.IsVisible = true; EmptyText.IsVisible = false;
        _grid.Refresh(); _grid.Select(0, 0);
        SyncCombo();
        PageCombo.PlaceholderText = "Trang mới (chưa lưu)";
        SaveState.Text = "";
        StatusText.Text = ""; RecheckKk();
        Dispatcher.UIThread.Post(() => _grid.Focus());
    }

    /// <summary>Lần sửa đầu tiên trên bảng trống → tạo trang thật (tên theo ngày giờ, đổi tên sau) rồi lưu như thường.</summary>
    private bool MaterializeDraft()
    {
        _draft = false;
        try
        {
            var tpl = DraftTpl();
            var p = Svc.Create($"{(GcMode ? "Gia công" : KkOnly ? "Kiểm kê" : "Trang")} {DateTime.Now:dd/MM/yyyy HH:mm}", tpl with { Columns = PageCols });
            _page = p; _closed = false;
            var ticked = _items.Where(i => i.Checked).Select(i => i.Page.Id).ToHashSet();
            RefreshTplNames();
            _items = ListPages(false).Select(x => new Item(x) { Checked = ticked.Contains(x.Id) }).ToList();
            _syncing = true;
            try { FillGrid(p.Id); CountText.Text = $"{_items.Count} trang"; }
            finally { _syncing = false; }
            SyncCombo();
            return true;
        }
        catch (Exception e)
        {
            _draft = true;
            SaveState.Text = "Chưa tạo được trang: " + (e is BusinessException ? e.Message : Ui.Describe(e));
            return false;
        }
    }

    // ------------------------------------------------------------------ danh sách

    private void ReloadList(string? selectId)
    {
        var ticked = _items.Where(i => i.Checked).Select(i => i.Page.Id).ToHashSet();
        RefreshTplNames();
        try { _items = ListPages(TrashToggle.IsChecked == true).Select(p => new Item(p) { Checked = ticked.Contains(p.Id) }).ToList(); }
        catch (BusinessException ex) { _items = new(); CountText.Text = ex.Message; }
        FillList(selectId ?? _page?.Id);
    }

    private void RefreshTplNames()
    {
        try { TplNames = Svc.Templates().GroupBy(t => t.Id).ToDictionary(g => g.Key, g => g.First().Name); } catch { }
        // ô lọc theo mẫu: «Mọi mẫu» + các mẫu đang có trang
        var used = _items.Select(i => i.Loai).Distinct().OrderBy(s => s, StringComparer.CurrentCulture).ToList();
        var cur = LoaiFilter.SelectedItem as string;
        _loaiSync = true;
        try { LoaiFilter.ItemsSource = new[] { "Mọi mẫu" }.Concat(used).ToList(); LoaiFilter.SelectedItem = cur is not null && used.Contains(cur) ? cur : "Mọi mẫu"; }
        finally { _loaiSync = false; }
    }

    private void FillList(string? selectId = null)
    {
        var q = (SearchBox.Text ?? "").Trim();
        var shown = q.Length == 0 ? _items : _items.Where(i => i.Name.Contains(q, StringComparison.CurrentCultureIgnoreCase)).ToList();
        if (LoaiFilter.SelectedItem is string lf && lf != "Mọi mẫu") shown = shown.Where(i => i.Loai == lf).ToList();
        _shown = shown.ToList();
        FillGrid(selectId ?? _page?.Id);
        CountText.Text = $"{shown.Count} trang";
        SyncChecks();
        var trash = TrashToggle.IsChecked == true;
        RestoreButton.IsVisible = trash; RenameButton.IsVisible = MergeButton.IsVisible = SplitButton.IsVisible = OrderButton.IsVisible = !trash;
        var target = shown.FirstOrDefault(i => i.Page.Id == selectId) ?? (_page is null && !trash && !_closed ? shown.FirstOrDefault() : null);
        if (target is not null && !ReferenceEquals(target, CurItem)) SelectItem(target);
        SyncCombo();
        EmptyText.IsVisible = _page is null && !_draft;
        EmptyText.Text = trash ? "Chọn một trang trong thùng rác để xem hoặc khôi phục."
            : _closed && _items.Count > 0 ? "Đã đóng trang. Chọn trang ở ô “Trang” phía trên (hoặc tab Danh sách trang), hoặc bấm “+ Trang mới”."
            : "Chưa có trang nào. Bấm “+ Trang mới” để bắt đầu nhập (chọn mẫu có sẵn hoặc bảng trống).";
    }

    private bool _syncing;
    /// <summary>Ô chọn trang trên đầu bảng: các trang đang dùng (không gồm thùng rác), chọn đúng trang đang mở.</summary>
    private void SyncCombo()
    {
        _syncing = true;
        try
        {
            var trash = TrashToggle.IsChecked == true;
            var list = trash ? new List<Item>() : _items;
            PageCombo.ItemsSource = list;
            PageCombo.SelectedItem = list.FirstOrDefault(i => i.Page.Id == _page?.Id);
            PageCombo.PlaceholderText = trash ? "(đang xem thùng rác)" : _draft ? "Trang mới (chưa lưu)" : list.Count == 0 ? "(chưa có trang)" : "Chọn trang…";
            CloseButton.IsVisible = _page is not null;
        }
        finally { _syncing = false; }
    }

    // 1.115: đóng trang đang mở (trước đây chỉ thoát được bằng cách mở trang khác)
    private bool _closed;
    private async void OnClosePage(object? sender, RoutedEventArgs e)
    {
        if (_page is null) return;
        if (_dirty && !_model.ReadOnly && !await SaveAsync(quiet: true)) return;
        _autosave.Stop();
        _closed = true; _dirty = false; _page = null;
        _grid.IsVisible = false; SaveState.Text = ""; StatusText.Text = ""; RecheckKk();
        FillList(null);
        OpenDraft();   // 1.256: đóng trang → về bảng trống như Excel
    }

    private async void OnComboSelected(object? sender, SelectionChangedEventArgs e)
    {
        if (_syncing || PageCombo.SelectedItem is not Item it || it.Page.Id == _page?.Id) return;
        if (_dirty && !await SaveAsync(quiet: true)) { SyncCombo(); return; }
        if (_items.FirstOrDefault(i => i.Page.Id == it.Page.Id) is { } cur) SelectItem(cur);
        if (_page?.Id != it.Page.Id) Open(it.Page);
    }

    // ------------------------------------------------------------------ 1.117: ô tích danh sách trang

    private List<Item> Shown() => _shown;
    private List<Item> Ticked() => _pg.ShownRows.Where(r => r < _shown.Count && _pg.IsChecked(r)).Select(r => _shown[r]).ToList();

    private void BuildPageGrid()
    {
        _pg = new SheetGrid(_pgModel) { SpareRows = 0, RowChecks = true, MinRows = 8, AutoGrow = false };
        _pg.Display = (r, c, t) => t;
        _pg.ChecksChanged += () =>
        {
            if (_pgSync) return;
            for (var r = 0; r < _shown.Count; r++) _shown[r].Checked = _pg.IsChecked(r);
            SyncChecks();
        };
        _pg.SelectionChanged += () => { if (!_pgSync) OnPageSelected(); };
        _pg.DoubleTapped += (_, _) => { if (_page is not null) Tabs.SelectedIndex = 0; };
        PageGridHost.Children.Add(_pg);
        // 1.448: thứ tự trang tự xếp — kéo số dòng, Alt+↑ / Alt+↓, menu «Thứ tự»
        _pg.RowMoveHandler = (from, to) => SaveOrder(TrangThuTu.MoveTo(_shown.Select(i => i.Page.Id).ToList(), from, to), _shown[from].Page.Id);
        _pg.AddHandler(KeyDownEvent, (_, e) =>
        {
            if (e.KeyModifiers != KeyModifiers.Alt || e.Key is not (Key.Up or Key.Down)) return;
            e.Handled = true; MovePages(e.Key == Key.Up ? -1 : 1);
        }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        var up = new MenuItem { Header = "Lên trên  (Alt+↑)", InputGesture = new KeyGesture(Key.Up, KeyModifiers.Alt) };
        var down = new MenuItem { Header = "Xuống dưới  (Alt+↓)", InputGesture = new KeyGesture(Key.Down, KeyModifiers.Alt) };
        var reset = new MenuItem { Header = "Xếp lại theo tên" };
        up.Click += (_, _) => MovePages(-1);
        down.Click += (_, _) => MovePages(1);
        reset.Click += async (_, _) =>
        {
            if (!await Ui.Confirm(this, "Bỏ thứ tự đã xếp tay, xếp lại mọi trang theo tên (phần số theo giá trị: NSX 4/12 trước NSX 10/12)?\nÁp dụng cho mọi máy.", "Thứ tự trang", "Xếp theo tên")) return;
            if (!await Ui.Run(this, () => Svc.ResetOrder())) return;
            _pg.ClearSort(); ReloadList(CurItem?.Page.Id);
        };
        var menu = new MenuFlyout();
        menu.Items.Add(up); menu.Items.Add(down); menu.Items.Add(new Separator()); menu.Items.Add(reset);
        OrderButton.Flyout = menu;
    }

    /// <summary>1.448: đưa các trang đang chọn (bôi đen) lên / xuống 1 bậc trong danh sách đang thấy rồi lưu thứ tự chung.</summary>
    private void MovePages(int delta)
    {
        if (TrashToggle.IsChecked == true || !Svc.CanEdit) return;
        if (_pg.IsSorted) _pg.ClearSort();   // đang sắp theo cột → về thứ tự trang rồi mới xếp
        var ids = _pg.SelectedRows.Where(r => r >= 0 && r < _shown.Count).Select(r => _shown[r].Page.Id).ToList();
        if (ids.Count == 0 && CurItem is { } cur) ids.Add(cur.Page.Id);
        var list = TrangThuTu.Move(_shown.Select(i => i.Page.Id).ToList(), ids, delta);
        if (list is null) return;
        if (!SaveOrder(list, ids[0])) return;
        var rows = ids.Select(id => _shown.FindIndex(i => i.Page.Id == id)).Where(r => r >= 0).ToList();
        if (rows.Count > 0) { _pgSync = true; try { _pg.Select(rows.Min(), 0); if (rows.Max() > rows.Min()) _pg.Select(rows.Max(), 0, true); } finally { _pgSync = false; } }
    }

    private bool SaveOrder(List<string> ids, string selectId)
    {
        try { Svc.SetOrder(ids); }
        catch (Exception ex) { _ = Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex), "Thứ tự trang"); return false; }
        ReloadList(selectId);
        return true;
    }

    /// <summary>Đổ <see cref="_shown"/> vào lưới (giữ lọc / sắp xếp theo cột), tích lại theo mã trang, chọn đúng trang đang mở.</summary>
    private void FillGrid(string? selectId)
    {
        _pgSync = true;
        try
        {
            var cols = new[]
            {
                new GridColumn("name", "Tên trang", 480) { ReadOnly = true },
                new GridColumn("loai", "Phân loại (mẫu)", 190) { ReadOnly = true },
                new GridColumn("rows", "Số dòng", 80, "number") { ReadOnly = true },
                new GridColumn("kien", "Số kiện", 90, "number") { ReadOnly = true },
                new GridColumn("net", "Tổng Net (kg)", 120, "number") { ReadOnly = true },
                new GridColumn("when", "Cập nhật", 140, "date") { ReadOnly = true },
                new GridColumn("by", "Người sửa", 160) { ReadOnly = true },
            };
            _pgModel.Load(cols, _shown.Select(i => (IEnumerable<string?>)new[]
            {
                i.Name, i.Loai, i.Page.Rows.ToString(CultureInfo.InvariantCulture), SumOf(i.Page).Kien, SumOf(i.Page).Net,
                DateTime.TryParse(i.Page.UpdatedAt, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d.ToString("dd/MM/yyyy HH:mm") : i.Page.UpdatedAt, i.By,
            }));
            _pg.SetChecked(Enumerable.Range(0, _shown.Count).Where(r => _shown[r].Checked), true);
            var sel = selectId is null ? -1 : _shown.FindIndex(i => i.Page.Id == selectId);
            if (sel >= 0) _pg.Select(sel, 0);
            _pg.Refresh();
        }
        finally { _pgSync = false; }
        StartSums();
    }

    // 1.379: cột «Số kiện» (tổng Số lượng) · «Tổng Net (kg)» của từng trang — tính nền từ dữ liệu trang, nhớ theo (mã trang, giờ sửa, số dòng)
    // nên chỉ đọc lại trang vừa được lưu. Không ghi gì thêm vào danh sách trang dùng chung (máy LAN bản cũ không bị ảnh hưởng).
    private static readonly Dictionary<string, (string Key, string Kien, string Net)> SumCache = new();
    private bool _sumBusy;
    private static string SumKey(EntryService.PageInfo p) => p.UpdatedAt + "|" + p.Rows.ToString(CultureInfo.InvariantCulture);
    private static (string Kien, string Net) SumOf(EntryService.PageInfo p)
    {
        lock (SumCache) return SumCache.TryGetValue(p.Id, out var s) && s.Key == SumKey(p) ? (s.Kien, s.Net) : ("", "");
    }
    private void StartSums()
    {
        if (_sumBusy) return;
        List<EntryService.PageInfo> need;
        lock (SumCache) need = _shown.Select(i => i.Page).Where(p => !(SumCache.TryGetValue(p.Id, out var s) && s.Key == SumKey(p))).ToList();
        if (need.Count == 0) return;
        _sumBusy = true;
        Task.Run(() =>
        {
            foreach (var p in need)
            {
                string k = "", n = "";
                try
                {
                    var (kien, net) = EntryRules.PageTotals(p.Columns, Svc.Load(p));
                    k = kien is { } a ? a.ToString("0.####", CultureInfo.InvariantCulture) : "";
                    n = net is { } b ? b.ToString("0.00", CultureInfo.InvariantCulture) : "";
                }
                catch { /* trang lỗi đọc → để trống, không thử lại tới lần sửa sau */ }
                lock (SumCache) SumCache[p.Id] = (SumKey(p), k, n);
            }
        }).ContinueWith(_ => Dispatcher.UIThread.Post(() => { _sumBusy = false; FillGrid(CurItem?.Page.Id ?? _page?.Id); }));
    }

    private void SelectItem(Item it)
    {
        var r = _shown.FindIndex(i => i.Page.Id == it.Page.Id);
        if (r < 0) return;
        _pgSync = true;
        try { _pg.Select(r, 0); } finally { _pgSync = false; }
    }

    /// <summary>Ô tích đổi từ nơi khác (Xóa / Đã nhập xong bỏ tích…) → vẽ lại ô tích trong lưới.</summary>
    private void ApplyTicks()
    {
        var want = Enumerable.Range(0, _shown.Count).Where(r => _shown[r].Checked).ToHashSet();
        var have = Enumerable.Range(0, _shown.Count).Where(r => _pg.IsChecked(r)).ToHashSet();
        if (want.SetEquals(have)) return;
        _pgSync = true;
        try { _pg.SetChecked(have.Except(want), false); _pg.SetChecked(want.Except(have), true); }
        finally { _pgSync = false; }
    }

    /// <summary>Ô tiêu đề: nút Xóa / Khôi phục ghi số trang đã tích.</summary>
    private void SyncChecks()
    {
        ApplyTicks();
        var shown = _shown; var tk = Ticked(); var n = tk.Count;
        var trash = TrashToggle.IsChecked == true;
        var del = trash ? "Xóa hẳn" : "Xóa";
        DeleteButton.Content = n > 0 ? $"{del} {n} trang" : del;
        RestoreButton.Content = n > 0 ? $"Khôi phục {n} trang" : "Khôi phục";
        MergeButton.Content = n >= 2 ? $"Gộp {n} trang" : "Gộp trang";
        ExportPagesButton.Content = n > 0 ? $"Xuất Excel {n} trang" : "Xuất Excel";
        CountText.Text = n > 0 ? $"{shown.Count} trang · đã tích {n}" : $"{shown.Count} trang";
    }

    private void OnOpenPage(object? sender, RoutedEventArgs e) { if (_page is not null) Tabs.SelectedIndex = 0; }

    /// <summary>1.423: thêm nút vào thanh Danh sách trang (Gia công: «Lấy từ Tồn kho An An…»), đứng trước «Mở trang».</summary>
    public void AddListButton(Button b)
    {
        if (OpenButton.Parent is Panel wp) wp.Children.Insert(Math.Max(0, wp.Children.IndexOf(OpenButton) - 1), b);
    }
    /// <summary>1.423: đọc lại danh sách trang rồi mở trang <paramref name="id"/> ở tab bảng nhập (trang vừa tạo từ nơi khác).</summary>
    public async Task OpenPageById(string id)
    {
        if (_dirty && !await SaveAsync(quiet: true)) return;
        ReloadList(id);
        if (_items.FirstOrDefault(i => i.Page.Id == id) is { } it) { Open(it.Page); Tabs.SelectedIndex = 0; }
    }

    private async void OnPageSelected()
    {
        if (_pg.Selection.Rows != 1 || CurItem is not { } it || it.Page.Id == _page?.Id) return;
        if (_dirty && !await SaveAsync(quiet: true)) { if (_items.FirstOrDefault(i => i.Page.Id == _page?.Id) is { } cur) SelectItem(cur); return; }
        Open(it.Page);
    }

    // D (1.300): trang lớn (≥ 20.000 dòng) đọc dữ liệu ở luồng nền (50.000 dòng ≈ 2 s) — giao diện không đứng; trong lúc đọc
    // bảng đang mở chỉ xem được. Mở trang khác giữa chừng → bỏ kết quả cũ (_openSeq).
    private int _openSeq;
    private string? _openingId;
    private Action? _afterOpen;
    private const int OpenAsyncRows = 20000;

    private void Open(EntryService.PageInfo p)
    {
        var seq = ++_openSeq;
        _afterOpen = null;
        if (p.Rows < OpenAsyncRows)
        {
            _openingId = null;
            List<string[]> rows0;
            try { rows0 = Svc.LoadWithColors(p); }
            catch (BusinessException ex) { _ = Ui.Message(this, ex.Message); return; }
            OpenLoaded(p, rows0);
            return;
        }
        _openingId = p.Id;
        _autosave.Stop();
        _model.ReadOnly = true;
        SaveState.Text = $"Đang mở trang {p.Name} ({p.Rows:#,0} dòng)…";
        _ = OpenBackground(p, seq);
    }

    private async Task OpenBackground(EntryService.PageInfo p, int seq)
    {
        List<string[]> rows;
        try { rows = await Task.Run(() => Svc.LoadWithColors(p)); }
        catch (Exception ex)
        {
            if (seq != _openSeq) return;
            _openingId = null;
            if (_page is not null) _model.ReadOnly = !Svc.CanEdit || _page.Deleted;
            SaveState.Text = "Mở trang lỗi";
            await Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex));
            return;
        }
        if (seq != _openSeq) return;
        _openingId = null;
        OpenLoaded(p, rows);
        var after = _afterOpen; _afterOpen = null;
        after?.Invoke();
    }

    private void OpenLoaded(EntryService.PageInfo p, List<string[]> rows)
    {
        _loading = true;
        _closed = false; _draft = false;
        _page = p;
        LoadModel(p.Columns, rows);
        _model.ReadOnly = !Svc.CanEdit || p.Deleted;
        _loading = false;
        _dirty = false;
        _grid.IsVisible = true; EmptyText.IsVisible = false;
        _grid.Refresh();
        _grid.Select(0, 0);
        SyncCombo();
        SaveState.Text = p.Deleted ? "Trong thùng rác (chỉ xem)" : $"Đã lưu {p.UpdatedAt}";
        RecheckKk();   // 1.73 K2
        UpdateStatus();
        SuaTlCu();     // 1.442
        Dispatcher.UIThread.Post(() => _grid.Focus());
    }

    private void OnTrashToggle(object? sender, RoutedEventArgs e)
    {
        _page = null; _draft = false; _grid.IsVisible = false; SaveState.Text = ""; StatusText.Text = ""; RecheckKk();
        ReloadList(null);
        if (_page is null && TrashToggle.IsChecked != true) OpenDraft();
    }

    private async void OnNew(object? sender, RoutedEventArgs e)
    {
        var tpls = Svc.Templates();
        if (GcMode) tpls = tpls.Where(t => t.Id == "gia-cong" || (!t.BuiltIn && KhoLanh.Core.KiemKe.KiemKeCore.IsKiemKe(t.Columns.Select(c => c.Header)))).ToList();
        else if (KkOnly) tpls = tpls.Where(t => t.Id == "kiem-ke" || (t.Id is not ("trong" or "nhap-kho" or "xuat-kho") && KhoLanh.Core.KiemKe.KiemKeCore.IsKiemKe(t.Columns.Select(c => c.Header)))).ToList();
        if (tpls.Count == 0) tpls = new() { KkTpl() };
        var r = await Ui.Choose(this, "Chọn mẫu cột cho trang mới (đổi cột được sau, ở tab Mẫu › Cột của trang đang mở).", "Trang mới",
            tpls.Select(t => t.BuiltIn ? t.Name + (t.Edited ? " (đã sửa)" : "") : t.Name + " (mẫu tự tạo)").ToList(), 0, "Tên trang", "", "Tạo trang");
        if (r is not { } pick || pick.Index < 0) return;
        if (_dirty && !await SaveAsync(quiet: true)) return;
        EntryService.PageInfo? p = null;
        if (!await Ui.Run(this, () => p = Svc.Create(pick.Text, tpls[pick.Index]))) return;
        if (TrashToggle.IsChecked == true) TrashToggle.IsChecked = false;
        ReloadList(p!.Id);
        Open(p);
        Tabs.SelectedIndex = 0;
    }

    private async void OnRename(object? sender, RoutedEventArgs e)
    {
        if (_page is null) return;
        var name = await Ui.Prompt(this, "Tên mới của trang:", "Đổi tên trang", _page.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (!await Ui.Run(this, () => Svc.Rename(_page.Id, name))) return;
        _page = _page with { Name = name.Trim() };
        ReloadList(_page.Id);
    }

    private async void OnDelete(object? sender, RoutedEventArgs e)
    {
        var forever = TrashToggle.IsChecked == true;
        if (Ticked() is { Count: > 0 } many)
        {   // 1.117: xóa / xóa hẳn các trang đã tích
            var names = string.Join(", ", many.Take(5).Select(i => "“" + i.Name + "”")) + (many.Count > 5 ? $" và {many.Count - 5} trang khác" : "");
            var m = forever ? $"Xóa hẳn {many.Count} trang: {names}? Không khôi phục được (trừ từ file sao lưu)." : $"Đưa {many.Count} trang vào thùng rác: {names}? Khôi phục lại được.";
            m += await XuatWarnAsync(many.Select(i => i.Page.Id));   // 1.327
            if (!await Ui.Confirm(this, m, "Xóa trang", forever ? "Xóa hẳn" : "Xóa")) return;
            var ids = many.Select(i => i.Page.Id).ToList();
            if (!forever && _dirty && _page is not null && ids.Contains(_page.Id)) await SaveAsync(quiet: true);
            if (!await Ui.Run(this, () => { foreach (var id in ids) Svc.Delete(id, forever); })) { ReloadList(null); return; }
            foreach (var i in many) i.Checked = false;
            if (_page is not null && ids.Contains(_page.Id)) { _dirty = false; _page = null; _grid.IsVisible = false; SaveState.Text = ""; StatusText.Text = ""; RecheckKk(); }
            ReloadList(null);
            return;
        }
        if (_page is null) return;
        var msg = forever ? $"Xóa hẳn trang “{_page.Name}”? Không khôi phục được (trừ từ file sao lưu)." : $"Đưa trang “{_page.Name}” vào thùng rác? Khôi phục lại được.";
        msg += await XuatWarnAsync(new[] { _page.Id });   // 1.327
        if (!await Ui.Confirm(this, msg, "Xóa trang", forever ? "Xóa hẳn" : "Xóa")) return;
        if (!forever && _dirty) await SaveAsync(quiet: true);
        if (!await Ui.Run(this, () => Svc.Delete(_page.Id, forever))) return;
        _dirty = false; _page = null; _grid.IsVisible = false; SaveState.Text = ""; StatusText.Text = ""; RecheckKk();
        ReloadList(null);
    }

    /// <summary>1.248: các trang đã tích theo thứ tự tạo (cũ → mới) — bản mới nhất trong máy (đã lưu trang đang sửa dở).</summary>
    private async Task<List<EntryService.PageInfo>?> TickedPagesAsync(bool fallbackCurrent, bool listOrder = false)
    {
        var ids = Ticked().Select(i => i.Page.Id).ToList();
        if (ids.Count == 0 && fallbackCurrent && CurItem is { } it) ids.Add(it.Page.Id);
        if (ids.Count == 0) return new();
        if (_dirty && _page is not null && ids.Contains(_page.Id) && !await SaveAsync(quiet: true)) return null;
        var all = Svc.Pages(TrashToggle.IsChecked == true);
        if (listOrder) return all.Where(p => ids.Contains(p.Id)).ToList();   // 1.448: Xuất Excel theo thứ tự trang đang xếp
        return all.Where(p => ids.Contains(p.Id)).OrderBy(p => p.CreatedAt, StringComparer.Ordinal).ThenBy(p => p.Id, StringComparer.Ordinal).ToList();
    }

    private async void OnMerge(object? sender, RoutedEventArgs e)
    {
        var pages = await TickedPagesAsync(false);
        if (pages is null) return;
        if (pages.Count < 2) { await Ui.Message(this, "Tích ô đầu dòng của 2 trang trở lên rồi bấm Gộp trang.", "Gộp trang"); return; }
        var rows = pages.Sum(p => p.Rows);
        var name = await Ui.Prompt(this, $"Gộp {pages.Count} trang ({string.Join(", ", pages.Select(p => p.Name))}) · {rows:#,0} dòng thành 1 trang MỚI theo thứ tự tạo trang.\nCác trang cũ giữ nguyên.\n\nTên trang mới:", "Gộp trang", pages[0].Name + " (gộp)");
        if (string.IsNullOrWhiteSpace(name)) return;
        EntryService.PageInfo? merged = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => merged = Svc.Merge(pages, name)))) return;
        foreach (var i in _items) i.Checked = false;
        if (await Ui.Confirm(this, $"Đã gộp thành trang “{merged!.Name}” ({merged.Rows:#,0} dòng).\n\nĐưa {pages.Count} trang cũ vào thùng rác? (Khôi phục lại được — bấm Đóng để giữ.)", "Gộp trang", "Đưa vào thùng rác"))
            await Ui.Run(this, () => { foreach (var p in pages) Svc.Delete(p.Id); });
        _page = null;
        ReloadList(merged.Id);
        Tabs.SelectedIndex = 0;
    }

    /// <summary>1.256: tách trang đã gộp về các trang theo trang gốc.</summary>
    private async void OnSplit(object? sender, RoutedEventArgs e)
    {
        var pages = await TickedPagesAsync(true);
        if (pages is null) return;
        var merged = pages.Where(EntryService.IsMerged).ToList();
        if (merged.Count == 0) { await Ui.Message(this, "Chọn (hoặc tích) 1 trang đã gộp bằng «Gộp trang» rồi bấm Tách trang.\n\nTrang gộp từ bản trước 1.256 không ghi nguồn từng dòng nên không tách được.", "Tách trang"); return; }
        var m = merged[0];
        if (!await Ui.Confirm(this, $"Tách trang “{m.Name}” ({m.Rows:#,0} dòng) lại thành các trang theo trang gốc?\nDòng thêm sau khi gộp đi theo dòng phía trên. Trang gộp giữ nguyên (hỏi đưa vào thùng rác ở bước sau).", "Tách trang", "Tách")) return;
        List<EntryService.PageInfo>? parts = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => parts = Svc.Split(m)))) return;
        foreach (var i in _items) i.Checked = false;
        if (await Ui.Confirm(this, $"Đã tách thành {parts!.Count} trang: {string.Join(", ", parts.Select(p => $"“{p.Name}” ({p.Rows:#,0} dòng)"))}.\n\nĐưa trang gộp “{m.Name}” vào thùng rác? (Khôi phục lại được — bấm Đóng để giữ.)", "Tách trang", "Đưa vào thùng rác"))
            await Ui.Run(this, () => Svc.Delete(m.Id));
        _page = null;
        ReloadList(parts[0].Id);
        Tabs.SelectedIndex = 0;
    }

    private async void OnExportPages(object? sender, RoutedEventArgs e)
    {
        var pages = await TickedPagesAsync(true, listOrder: true);
        if (pages is null) return;
        if (pages.Count == 0) { await Ui.Message(this, "Tích ô đầu dòng các trang cần xuất (hoặc chọn 1 trang).", "Xuất Excel"); return; }
        var file = pages.Count == 1 ? pages[0].Name : $"Nhap lieu {pages.Count} trang {DateTime.Now:dd-MM-yyyy}";
        var path = await Ui.SaveFile(this, "Xuất Excel", Ui.SafeFileName(file) + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.RunAsync(this, () => Task.Run(() => Svc.ExportPages(path, pages)))) Ui.Exported(this, path);
    }

    /// <summary>1.248: chuyển file sang Lưu trữ cá nhân — xuất Excel ra file tạm (tên theo trang) rồi chép vào ngăn «Nhập liệu».</summary>
    private async void OnToLuuTru(object? sender, RoutedEventArgs e)
    {
        var pages = await TickedPagesAsync(true, listOrder: true);
        if (pages is null) return;
        if (pages.Count == 0) { await Ui.Message(this, "Tích ô đầu dòng các trang cần lưu (hoặc chọn 1 trang).", "Lưu trữ cá nhân"); return; }
        // 1.256: MỖI TRANG 1 FILE Excel riêng (trước: nhiều trang gộp vào 1 file nhiều sheet → Lưu trữ cá nhân chỉ thấy 1 file)
        var stamp = $" {DateTime.Now:dd-MM-yyyy HHmm}";
        var dir = Path.Combine(Path.GetTempPath(), "KhoLanh-nhap-lieu-" + Guid.NewGuid().ToString("N")[..8]);
        (string Sync, string Note) r = ("err", "");
        var ok = await Ui.RunAsync(this, async () =>
        {
            Directory.CreateDirectory(dir);
            await Task.Run(() =>
            {
                var used = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var pg in pages)
                {
                    var baseName = Ui.SafeFileName(pg.Name + stamp); var fn = baseName; var k = 2;
                    while (!used.Add(fn)) fn = $"{baseName} ({k++})";
                    Svc.ExportPages(Path.Combine(dir, fn + ".xlsx"), new[] { pg });
                }
            });
            r = await App.Services.CongCuFiles.SendAsync(pages.Count == 1 ? Directory.GetFiles(dir)[0] : dir, "Nhập liệu", "Nhập liệu");
        });
        try { Directory.Delete(dir, true); } catch { }
        if (!ok) return;
        if (r.Sync == "err") await Ui.Message(this, r.Note, "Chưa lưu được");
        else Ui.Notify(this, "Lưu trữ cá nhân", r.Note, r.Sync == "ok" ? Avalonia.Controls.Notifications.NotificationType.Success : Avalonia.Controls.Notifications.NotificationType.Information);
    }

    private async void OnRestore(object? sender, RoutedEventArgs e)
    {
        if (Ticked() is { Count: > 0 } many)
        {   // 1.117: khôi phục các trang đã tích
            var ids = many.Select(i => i.Page.Id).ToList();
            if (!await Ui.Run(this, () => { foreach (var x in ids) Svc.Restore(x); })) { ReloadList(null); return; }
            foreach (var i in many) i.Checked = false;
            TrashToggle.IsChecked = false;
            _page = null;
            ReloadList(ids[0]);
            return;
        }
        if (_page is null) return;
        var id = _page.Id;
        if (!await Ui.Run(this, () => Svc.Restore(id))) return;
        TrashToggle.IsChecked = false;
        _page = null;
        ReloadList(id);
    }

    // ------------------------------------------------------------------ lưu

    // F (1.300): trang lớn (> 10.000 dòng) tự lưu sau 10 giây ngừng gõ (lưu 1 lần ~3 s); trang thường 2 giây. Ctrl+S vẫn lưu ngay.
    private void RestartAutosave()
    {
        _autosave.Stop();
        _autosave.Interval = TimeSpan.FromSeconds(_model.RowCount > 10000 ? 10 : 2);
        _autosave.Start();
    }

    // A (1.300): đang có 1 lượt lưu chạy dở thì CHỜ nó xong rồi lưu tiếp phần vừa sửa — trước đây trả "đã lưu" ngay
    // khi lượt kia chưa xong → chuyển / đóng trang có thể mất phần gõ trong vài giây đó.
    private Task<bool>? _saveTask;
    private async Task<bool> SaveAsync(bool quiet)
    {
        while (_saveTask is { IsCompleted: false } running) { try { await running; } catch { } }
        var t = SaveCoreAsync(quiet);
        _saveTask = t;
        return await t;
    }

    private async Task<bool> SaveCoreAsync(bool quiet)
    {
        if (_page is null || _saving || !_dirty || _model.ReadOnly) { if (!quiet && _page is not null && !_dirty) SaveState.Text = $"Đã lưu {_page.UpdatedAt}"; return true; }
        _saving = true;
        _grid.ApplySortToData();   // 1.292: đang sắp xếp (vd theo Vị trí) → ghi đúng thứ tự đang thấy vào trang
        var page = _page;
        var cols = PageCols.Select(c => c.Clone()).ToList();
        var rows = _model.Snapshot();
        var version = _model.Version;
        SaveState.Text = "Đang lưu…";
        try
        {
            var saved = await Task.Run(() => Svc.Save(page, cols, rows));
            if (_page?.Id == saved.Id) _page = saved;
            _savedAny = true;
            if (_model.Version == version) _dirty = false;
            SaveState.Text = _dirty ? "Chưa lưu…" : $"Đã lưu {DateTime.Now:HH:mm:ss}";
            var idx = _items.FindIndex(i => i.Page.Id == saved.Id);
            if (idx >= 0) { _items[idx] = new Item(saved) { Checked = _items[idx].Checked }; FillList(saved.Id); }
            return true;
        }
        catch (SheetConflictException)
        {
            // Máy khác vừa sửa trang này: không ghi đè. Chép phần mình đang có vào bộ nhớ rồi tải bản mới.
            await _grid.CopyAllAsync();
            await Ui.Message(this, "Trang này vừa được máy khác sửa nên phần bạn vừa nhập CHƯA được lưu (để không ghi đè dữ liệu của họ).\n\n" +
                                   "Toàn bộ bảng của bạn đã được chép vào bộ nhớ. Bấm Đồng ý để tải bản mới nhất, rồi Ctrl+V vào chỗ cần nếu muốn đưa lại phần của mình.", "Trang vừa được sửa ở máy khác");
            _dirty = false;
            Reload();
            return false;
        }
        catch (Exception ex)
        {
            SaveState.Text = "Lưu lỗi";
            if (!quiet || ex is not BusinessException) await Ui.Message(this, Ui.Describe(ex), "Lỗi lưu");
            else await Ui.Message(this, ex.Message, "Chưa lưu được");
            return false;
        }
        finally { _saving = false; }
    }

    private async void OnSave(object? sender, RoutedEventArgs e) { _autosave.Stop(); if (!await KkConfirmSave()) { if (_dirty) _autosave.Start(); return; } await SaveAsync(quiet: false); }

    private void Reload()
    {
        var id = _page?.Id;
        _page = null;
        ReloadList(id);
        if (_page is null && _items.FirstOrDefault(i => i.Page.Id == id) is { } it) Open(it.Page);
    }

    private async void OnReload(object? sender, RoutedEventArgs e)
    {
        if (_dirty && !await Ui.Confirm(this, "Bỏ phần chưa lưu và tải lại trang từ dữ liệu đã lưu?", "Tải lại", "Tải lại")) return;
        _dirty = false;
        Reload();
    }

    // ------------------------------------------------------------------ Excel

    private async void OnImport(object? sender, RoutedEventArgs e)
    {
        var path = await Ui.OpenFile(this, "Chọn file Excel", "xlsx;xlsm;xls;csv", "Excel / CSV");
        if (path is null) return;
        // 1.430: có trang đang mở → tìm dòng tiêu đề theo cột của trang (dòng khớp nhiều cột nhất), ô gộp điền xuống mọi dòng
        var canAppend = _page is not null && !_model.ReadOnly;
        var defs = canAppend ? EntryService.CotNapCua(PageCols) : null;
        Dictionary<string, List<string>>? alias = null;
        EntryService.ExcelDoc data = null!;
        if (!await Ui.RunAsync(this, async () => data = await Task.Run(() => { alias = canAppend ? Svc.TenCotDaNho() : null; return EntryService.ReadExcelDoc(path, null, true, defs, alias); }))) return;
        var sheet = data.Sheets.FirstOrDefault();
        if (data.Sheets.Count > 1)
        {
            var pick = await Ui.Choose(this, "File có nhiều trang tính. Chọn trang cần nhập:", "Nhập Excel", data.Sheets);
            if (pick is not { } p) return;
            sheet = data.Sheets[p.Index];
            if (!await Ui.RunAsync(this, async () => data = await Task.Run(() => EntryService.ReadExcelDoc(path, sheet, true, defs, alias)))) return;
        }
        var options = new List<string> { "Tạo trang mới từ file (dòng tiêu đề làm tên cột)" };
        if (canAppend) options.Add($"Thêm vào cuối trang “{_page!.Name}” (chọn cột ở bước sau)");
        var info = $"Đọc được {data.Rows.Count:#,0} dòng, {data.Cols.Count} cột · dòng tiêu đề: dòng {data.HeaderRow} của file"
                 + (data.MergedCells > 0 ? $" · {data.MergedCells:#,0} ô gộp đã điền cùng giá trị cho mọi dòng của ô gộp" : "") + ".";
        var how = await Ui.Choose(this, info, "Nhập Excel", options, canAppend ? 1 : 0, null, "", "Tiếp");
        if (how is not { } h) return;
        if (h.Index == 0)
        {
            if (_dirty && !await SaveAsync(quiet: true)) return;
            EntryService.PageInfo? page = null;
            var name = Path.GetFileNameWithoutExtension(path) + (data.Sheets.Count > 1 ? " - " + sheet : "");
            if (!await Ui.RunAsync(this, () => Task.Run(() =>
            {
                page = Svc.Create(name, new EntryService.Template("excel", "Excel", data.Cols, false));
                page = Svc.Save(page, data.Cols, data.Rows);
            }))) return;
            KhoLanh.Core.NapGoc.NapGocService.Luu(path, Svc.Db, Svc.TenModule, Svc.Quyen);   // 1.436
            TrashToggle.IsChecked = false;
            ReloadList(page!.Id);
            Open(page);
            Tabs.SelectedIndex = 0;
            return;
        }
        // thêm vào cuối: hộp «Cột đã nhận» — mỗi cột của trang chọn 1 cột của file (đã chọn sẵn theo tên / tên đồng nghĩa / đã nhớ)
        var pageCols = PageCols;
        var heads = data.Cols.Select(c => c.Header).ToList();
        var auto = EntryService.KhopCot(heads, defs!, alias);
        var chon = await EntryNapCot.Ask(this, defs!, heads, data.Rows, auto);
        if (chon is null) return;
        var map = new List<(int File, int Page)>();
        for (var i = 0; i < defs!.Count; i++)
        {
            if (chon[i] < 0) continue;
            var pi = pageCols.FindIndex(c => c.Header.Trim() == defs[i].Label);
            if (pi >= 0) map.Add((chon[i], pi));
        }
        if (map.Count == 0) { await Ui.Message(this, "Chưa chọn cột nào để thêm."); return; }
        // nhớ cột người dùng tự chọn (khác tên cột của trang) cho lần sau
        var nho = new List<(string, string)>();
        for (var i = 0; i < defs.Count; i++)
            if (chon[i] >= 0 && chon[i] != auto[i] && KhoLanh.Core.TonKho.MauFile.Key(heads[chon[i]]) != KhoLanh.Core.TonKho.MauFile.Key(defs[i].Label)) nho.Add((defs[i].Label, heads[chon[i]]));
        if (nho.Count > 0) _ = Task.Run(() => { foreach (var (lab, f) in nho) Svc.NhoTenCot(lab, f); });
        var start = _model.UsedRows();
        var cells = new List<(int, int, string)>();
        var added = 0;
        foreach (var row in data.Rows)
        {
            if (map.All(m => row[m.File].Trim().Length == 0)) continue;   // dòng trống / dòng chỉ có cột không nhận
            foreach (var (f, pc) in map) if (row[f].Length > 0) cells.Add((start + added, pc, row[f]));
            added++;
        }
        _model.SetCells(cells);
        _grid.Select(start, 0);
        KhoLanh.Core.NapGoc.NapGocService.Luu(path, Svc.Db, Svc.TenModule, Svc.Quyen);   // 1.436
        await Ui.Message(this, $"Đã thêm {added:#,0} dòng ({map.Count} cột). Ctrl+Z để hoàn tác.");
    }

    private async void OnExport(object? sender, RoutedEventArgs e)
    {
        if (_page is null) return;
        var path = await Ui.SaveFile(this, "Xuất Excel", Ui.SafeFileName(_page.Name) + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        var cols = PageCols.ToList(); var rows = _model.Snapshot();
        var title = _page.Name;
        if (await Ui.RunAsync(this, () => Task.Run(() => Svc.ExportExcel(path, title, cols, rows)))) Ui.Exported(this, path);
    }

    // ------------------------------------------------------------------ cột / mẫu

    private async void OnColumns(object? sender, RoutedEventArgs e)
    {
        if (_page is null || _model.ReadOnly) return;
        var cur = PageCols;
        var result = await ColumnsDialog.Edit(this, cur);
        if (result is null) return;
        var removed = cur.Where(c => result.All(n => n.Key != c.Key)).ToList();
        var lost = removed.Count(c => Enumerable.Range(0, _model.RowCount).Any(r => _model.Get(r, cur.IndexOf(c)).Length > 0));
        if (lost > 0 && !await Ui.Confirm(this, $"Bỏ {lost} cột đang có dữ liệu? Dữ liệu các cột đó sẽ mất khi lưu.", "Bỏ cột", "Bỏ cột")) return;
        var rows = _model.Snapshot();
        var idx = result.Select(c => cur.FindIndex(o => o.Key == c.Key)).Append(cur.Count).ToList();   // + cột màu ô
        LoadModel(result, rows.Select(r => idx.Select(i => i >= 0 && i < r.Length ? r[i] : "").ToArray()).ToList());
        var fx = EntryRules.RecomputeAll(PageCols, _model.Snapshot());
        if (fx.Count > 0) _model.SetCells(fx, force: true);
        _dirty = true; SaveState.Text = "Chưa lưu…"; RestartAutosave();
        _grid.Refresh();
    }

    /// <summary>Nạp cột trang + cột ẩn màu ô (cuối, rộng 0); cột công thức chỉ đọc (tự tính).</summary>
    private void LoadModel(IEnumerable<GridColumn> cols, IEnumerable<string[]> rows)
    {
        var list = cols.Select(c => { var x = c.Clone(); x.ReadOnly = c.Formula.Length > 0 || c.Key == EntryService.GopKey; if (x.Auto == "size" || x.Header.Trim().Equals("Size", StringComparison.OrdinalIgnoreCase)) x.Center = true; return x; }).ToList();
        list.Add(new GridColumn(EntryService.ColorKey, "", 0) { ReadOnly = true });
        _xX = -2;
        _model.Load(list, rows);
        HoanXuatButton.IsVisible = TachButton.IsVisible = GopButton.IsVisible = Svc.CanEdit && EntryRules.XuatQtyCol(list) >= 0 && XuatKk.MaCol(list) >= 0;
        SyncSoDoButton(list);
    }

    /// <summary>Cột của trang (không gồm cột ẩn màu ô).</summary>
    private List<GridColumn> PageCols => _model.Columns.Where(c => c.Key != EntryService.ColorKey).ToList();
    private int ColorCol => _model.Columns.FindIndex(c => c.Key == EntryService.ColorKey);

    private async void OnSaveTemplate(object? sender, RoutedEventArgs e)
    {
        if (_page is null) return;
        var name = await Ui.Prompt(this, "Tên mẫu (lưu bộ cột của trang này để tạo trang mới sau). Trùng tên mẫu cũ thì thay mẫu cũ.", "Lưu thành mẫu", _page.Name);
        if (string.IsNullOrWhiteSpace(name)) return;
        if (await Ui.Run(this, () => Svc.SaveTemplate(name, PageCols))) { SaveState.Text = $"Đã lưu mẫu “{name.Trim()}”"; ReloadMau(null); }
    }

    // ------------------------------------------------------------------ gợi ý mã hàng (1.54)

    private static List<MaGoiY.Sug>? _sugs;          // dùng chung giữa các lần mở trang; làm mới sau 5 phút
    private static HashSet<string> _known = new();
    private static Dictionary<string, EntryRules.Info>? _lookup;
    // 1.71: trang KIỂM KÊ tự điền / nhận mã theo Tồn kho An An (ưu tiên) rồi Danh mục mã hàng — không lấy Tồn kho gửi hay module khác.
    // 1.89: DANH SÁCH GỢI Ý mọi trang chỉ lấy mã còn tồn ở Tồn kho An An (kể cả mã đã có ở Tồn vị trí); Danh mục mã hàng chỉ để tự điền / nhận mã.
    private static List<MaGoiY.Sug>? _sugsKk;
    private static HashSet<string> _knownKk = new();
    private static Dictionary<string, EntryRules.Info>? _lookupKk;
    // 1.300: nhớ theo trang (hàm này được gọi khi vẽ từng ô — trước đây mỗi lần dò lại tên cột)
    private EntryService.PageInfo? _kkOf;
    private bool _kkIs;
    private bool IsKk
    {
        get
        {
            if (!ReferenceEquals(_kkOf, _page)) { _kkOf = _page; _kkIs = _page is not null && (_page.Template is "kiem-ke" or "gia-cong" || KhoLanh.Core.KiemKe.KiemKeCore.IsKiemKe(_page.Columns.Select(c => c.Header))); }
            return _kkIs;
        }
    }
    private List<MaGoiY.Sug>? Sugs => _sugsKk;
    private HashSet<string> Known => IsKk ? _knownKk : _known;
    private Dictionary<string, EntryRules.Info>? Look => IsKk ? _lookupKk : _lookup;
    private static DateTime _sugAt;
    private static KhoLanh.Core.PhieuKho.CargoCore.KsIndex? _ks;   // 1.115: kết quả kháng sinh (Đặc tính theo lô)
    private static string? LoLookup(string lo) => KhoLanh.Core.PhieuKho.CargoCore.DacTinhOfLo(_ks, lo);
    private static readonly IBrush UnknownBg = AppTheme.Brush("#FFF2D6");

    /// <summary>Nạp ngầm: gợi ý = mã còn tồn ở Tồn kho An An; tự điền / nhận mã = tồn mọi module (theo quyền xem) + Danh mục mã hàng.</summary>
    private void LoadSuggestions()
    {
        if (_sugs is not null && (DateTime.Now - _sugAt).TotalMinutes < 5) return;
        _sugAt = DateTime.Now;
        var s = App.Services;
        Task.Run(() =>
        {
            try
            {
                var data = new KhoLanh.Core.TimNhanh.GsService(s).Build();
                var list = MaGoiY.Build(data.Rows, MaGoiY.ReadCatalog(s.Lan), data.Seg);
                var look = MaGoiY.Lookup(list);
                var kk = MaGoiY.Build(data.AnAn, MaGoiY.ReadCatalog(s.Lan), data.Seg);   // Tồn kho An An (mọi dòng còn tồn) → Danh mục
                var lookKk = MaGoiY.Lookup(kk);
                KhoLanh.Core.PhieuKho.CargoCore.KsIndex? ks = null;
                try { ks = KhoLanh.Core.PhieuKho.CargoCore.KsFromRows(System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read(KhoLanh.Core.KhangSinh.KhangSinhService.Db, KhoLanh.Core.KhangSinh.KhangSinhService.Sheet)) as System.Text.Json.Nodes.JsonArray ?? new()); } catch { }
                Dispatcher.UIThread.Post(() =>
                {
                    _sugs = list; _known = MaGoiY.Known(list); _lookup = look;
                    _sugsKk = kk; _knownKk = MaGoiY.Known(kk); _lookupKk = lookKk;
                    if (ks is not null) _ks = ks;
                    FillPending(); FillPendingLo(); SuaTlCu(); _grid.Refresh(); RecheckKk();
                });
            }
            catch { /* gợi ý chỉ để tiện, lỗi thì thôi */ }
        });
    }

    private static bool IsCodeCol(GridColumn c) => EntryRules.IsCodeCol(c);
    private int ColBy(params string[] names)
    {
        for (var i = 0; i < _model.ColCount; i++) if (names.Contains(KhoLanh.Core.Grid.GridFilter.Fold(_model.Columns[i].Header).Trim())) return i;
        return -1;
    }

    private IReadOnlyList<SheetGrid.GridSuggestion> SuggestFor(int col, string text)
    {
        if (Sugs is not { } sugs || col >= _model.ColCount || !IsCodeCol(_model.Columns[col])) return Array.Empty<SheetGrid.GridSuggestion>();
        return MaGoiY.Search(sugs, text).Select(x => new SheetGrid.GridSuggestion(x.Ma, x.Ma,
            string.Join(" · ", new[] { x.Tag, x.Ten, x.Size, x.Dt, x.Ton > 0 ? "tồn " + x.Ton.ToString("#,0.###", Ui.Vi) : "", x.Nguon }.Where(t => t.Length > 0)), x)).ToList();
    }

    /// <summary>1.268: chọn gợi ý chỉ lấy MÃ HÀNG (ô đã được lưới điền) — không điền thêm Tên / Size / Đặc tính từ gợi ý (người dùng: "chỉ lấy mã hàng, không lấy các gợi ý khác"; đặc tính gộp nhiều lô trong tồn dễ sai). Size / Trọng lượng / Đặc tính theo Lô vẫn do quy tắc tự điền của cột (`EntryRules.Derive`).</summary>
    private void OnSuggestionPicked(int row, int col, SheetGrid.GridSuggestion it) { }

    /// <summary>Nền ô: màu người dùng tô → cột công thức (xám rất nhạt) → mã gõ tay không có trong tồn lẫn danh mục (vàng nhạt).</summary>
    private IBrush? CellBg(int r, int c)
    {
        if (c >= _model.ColCount) return null;
        if (XuatRow(r) && c != XuatKk.NhapCol(PageCols)) return XuatBg;   // 1.327
        var col = _model.Columns[c];
        var bg = _model.Get(r, ColorCol);
        if (bg.Length > 0 && CellColors.Codes(bg).TryGetValue(col.Key, out var code) && CellColors.Hex(code) is { } hex) return AppTheme.Brush(hex);
        if (col.Formula.Length > 0) return FormulaBg;
        if (IsKk) return KkBg(r, c);   // 1.73 K2: trang kiểm kê — trùng / vị trí lạ / mã lạ (vàng), số lỗi (đỏ)
        if (Sugs is null || !IsCodeCol(col)) return null;
        var v = _model.Get(r, c).Trim();
        return v.Length > 0 && !Known.Contains(KhoLanh.Core.TimNhanh.Gs.MaKey(v)) ? UnknownBg : null;
    }
    /// <summary>Chữ ô: màu chữ người dùng tô (1.290) → chữ xám của ô tự điền đang khóa.</summary>
    private IBrush? CellFg(int r, int c)
    {
        if (c >= _model.ColCount || r >= _model.RowCount) return null;
        if (XuatRow(r) && c != XuatKk.NhapCol(PageCols)) return XuatFg;   // 1.327
        var col = _model.Columns[c];
        var bg = _model.Get(r, ColorCol);
        if (bg.Length > 0 && CellColors.FgHex(bg, col.Key) is { } hex) return AppTheme.Brush(hex);
        return IsAutoCol(col) && _model.Get(r, c).Trim().Length > 0 ? AutoFg : null;
    }
    private static readonly IBrush FormulaBg = AppTheme.Brush("#F3F5F8");

    // ------------------------------------------------------------------ tự điền theo mã / ngày / công thức (1.62)

    private readonly HashSet<int> _pending = new();   // dòng đổi mã khi bảng tra chưa nạp xong

    private EntryRules.Info? Lookup(string ma) =>
        Look is { } lk && lk.TryGetValue(KhoLanh.Core.TimNhanh.Gs.MaKey(ma), out var i) ? i : null;

    private IEnumerable<(int r, int c, string v)> DeriveCells(IReadOnlyList<(int r, int c, string before, string after)> changed)
    {
        var cols = PageCols;
        var ch = changed.Where(x => x.c < cols.Count).ToList();
        if (ch.Count == 0) return Array.Empty<(int, int, string)>();
        if (Look is null)
        {
            var code = EntryRules.CodeCol(cols);
            foreach (var x in ch) if (x.c == code) _pending.Add(x.r);
        }
        return EntryRules.Derive(cols, _model.Get, ch, Lookup, DateTime.Today, LoLookup, _vtCodes);
    }

    /// <summary>1.115: kết quả kháng sinh vừa nạp → điền Đặc tính cho các dòng đã có lô mà Đặc tính còn trống.</summary>
    private void FillPendingLo()
    {
        if (_ks is null || _model.ReadOnly || _page is null || !_dirty) return;   // E (1.300): chỉ điền khi người dùng đã sửa — mở trang không tự sửa trang (không đánh dấu chưa lưu, không thêm bước Ctrl+Z)
        var cols = PageCols; var lo = EntryRules.LoCol(cols);
        var dt = Enumerable.Range(0, cols.Count).Where(c => cols[c].Auto == EntryRules.Dt).ToList();
        if (lo < 0 || dt.Count == 0) return;
        var rows = Enumerable.Range(0, _model.RowCount).Where(r => _model.Get(r, lo).Trim().Length > 0 && dt.Any(c => _model.Get(r, c).Trim().Length == 0)).ToList();
        if (rows.Count == 0) return;
        var cells = EntryRules.Derive(cols, _model.Get, rows.Select(r => (r, lo, "", _model.Get(r, lo))), Lookup, DateTime.Today, LoLookup);
        if (cells.Count > 0) _model.SetCells(cells, force: true);
    }

    /// <summary>Bảng tra vừa nạp xong → điền các dòng đã đổi mã trong lúc chờ.</summary>
    /// <summary>1.442: trang đang mở có ô Trọng lượng bản cũ tự điền sai (kg của 1 gói) → thay bằng kg / thùng đúng, báo ở dòng trạng thái.</summary>
    private void SuaTlCu()
    {
        if (_page is null || _model.ReadOnly || Look is null) return;
        var cells = EntryRules.SuaTlCu(PageCols, _model.Get, _model.RowCount, Lookup);
        if (cells.Count == 0) return;
        var n = cells.Select(x => x.r).Distinct().Count();
        _model.SetCells(cells, force: true);
        var msg = $"Đã sửa Trọng lượng của {n} dòng: bản trước tự điền kg của 1 gói, nay là kg / thùng (kg/gói × số gói/thùng theo mã).";
        Dispatcher.UIThread.Post(() => StatusText.Text = msg, DispatcherPriority.Background);
        _grid.Refresh();
    }

    private void FillPending()
    {
        if (_pending.Count == 0 || _model.ReadOnly) { _pending.Clear(); return; }
        var cols = PageCols; var code = EntryRules.CodeCol(cols);
        var rows = _pending.Where(r => r < _model.RowCount).ToList(); _pending.Clear();
        if (code < 0 || rows.Count == 0) return;
        var cells = EntryRules.Derive(cols, _model.Get, rows.Select(r => (r, code, "", _model.Get(r, code))), Lookup, DateTime.Today, LoLookup);
        if (cells.Count > 0) _model.SetCells(cells, force: true);
    }

    // ------------------------------------------------------------------ tô màu ô (1.62)

    private void PaintSelection(string code, bool fg = false)
    {
        if (_page is null || _model.ReadOnly) return;
        var cols = PageCols; var cc = ColorCol;
        if (cc < 0) return;
        var cells = new List<(int, int, string)>();
        var limit = Math.Max(_model.RowCount, _model.UsedRows()) + 50;
        var cur = new Dictionary<int, string>();
        foreach (var vs in _grid.AllSel())   // 1.272: nhiều vùng rời nhau (Ctrl + bấm) — theo dòng ĐANG HIỆN, bảng đang sắp xếp / lọc thì dòng chọn không liền nhau trong dữ liệu
        {
            var keys = Enumerable.Range(vs.C1, vs.Cols).Where(c => c < cols.Count).Select(c => cols[c].Key).ToList();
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
        if (_page is null || _model.ReadOnly) { btn.IsChecked = false; return; }
        var cols = PageCols; var cc = ColorCol;
        if (cc < 0) return;
        var on = btn.IsChecked == true;
        var cur = new Dictionary<int, string>();
        var limit = Math.Max(_model.RowCount, _model.UsedRows()) + 50;
        foreach (var vs in _grid.AllSel())
        {
            var keys = Enumerable.Range(vs.C1, vs.Cols).Where(c => c < cols.Count).Select(c => cols[c].Key).ToList();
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
        if (_page is null) return;
        var cc = ColorCol; var r = _grid.Row; var c = _grid.Col;
        var f = cc >= 0 && r >= 0 && r < _model.RowCount && c >= 0 && c < PageCols.Count ? CellColors.StyleFlags(_model.Get(r, cc), PageCols[c].Key) : 0;
        BoldBtn.IsChecked = (f & 1) != 0; ItalicBtn.IsChecked = (f & 2) != 0; UnderBtn.IsChecked = (f & 4) != 0; StrikeBtn.IsChecked = (f & 8) != 0;
    }

    /// <summary>1.285: bảng màu chi tiết như Excel — màu nhanh, 10 màu chủ đề × 5 sắc độ, màu chuẩn, màu gần đây, "Màu khác…" (hộp trộn màu), "Bỏ màu".</summary>
    private Control ColorPalette(bool fg)
    {
        var btn = fg ? TextColorButton : ColorButton;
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
        One(ColorQuick, false); One(TextQuick, true);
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
        await Ui.Show(this, w);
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
        var fullT = new MenuItem { Header = "Bảng màu chữ chi tiết…" }; fullT.Click += (_, _) => TextColorButton.Flyout?.ShowAt(TextColorButton); mt.Items.Add(fullT);
        var clrT = new MenuItem { Header = "Bỏ màu chữ" }; clrT.Click += (_, _) => PaintSelection("", true); mt.Items.Add(clrT);
        foreach (var (code, name, hex) in CellColors.Palette)
        {
            var c0 = code;
            var it = new MenuItem { Header = name, Icon = new Border { Width = 14, Height = 14, CornerRadius = new CornerRadius(3), Background = AppTheme.Brush(hex), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1) } };
            it.Click += (_, _) => { NoteLast(false, c0); PaintSelection(c0); };
            m.Items.Add(it);
        }
        m.Items.Add(new Separator());
        var full = new MenuItem { Header = "Bảng màu chi tiết…" }; full.Click += (_, _) => ColorButton.Flyout?.ShowAt(ColorButton); m.Items.Add(full);
        var clr = new MenuItem { Header = "Bỏ màu" }; clr.Click += (_, _) => PaintSelection(""); m.Items.Add(clr);
        m.Items.Add(new Separator()); m.Items.Add(mt);
        return m;
    }

    // ------------------------------------------------------------------ 1.72: chuột phải — thêm mã lạ vào Danh mục · xem vị trí trên Sơ đồ kho

    private readonly MenuItem _miDm = new() { Header = "Thêm vào danh mục mã hàng" };
    private readonly MenuItem _miMap = new() { Header = "Xem kết quả trên sơ đồ kho" };
    private readonly MenuItem _miTach = new() { Header = "⇲ Tách phần còn lại" };
    private readonly MenuItem _miGop = new() { Header = "⇱ Gộp lại" };
    private Separator? _miSep;

    private void BuildExtraMenu()
    {
        _miDm.Click += async (_, _) => await AddToDanhMuc();
        _miMap.Click += async (_, _) => await ShowOnMap();
        _miTach.Click += (_, _) => OnTachConLai(null, new RoutedEventArgs());
        _miGop.Click += (_, _) => OnGopTach(null, new RoutedEventArgs());
        _miSep = _grid.AddMenuItems(_miDm, _miMap, _miTach, _miGop);
        _grid.MenuOpening += () =>
        {
            _miTach.IsVisible = _miGop.IsVisible = TachButton.IsVisible;
            var codes = UnknownCodes();
            _miDm.IsVisible = codes.Count > 0 && CanEditDm;
            // chữ mục menu giữ ngắn (Avalonia không nới cột chữ của menu khi đổi chữ lúc mở) — mã cụ thể ở chú thích
            if (_miDm.IsVisible)
            {
                _miDm.Header = codes.Count == 1 ? "Thêm vào danh mục mã hàng" : $"Thêm {codes.Count} mã vào danh mục";
                ToolTip.SetTip(_miDm, "Mã lạ (nền vàng) sẽ thêm vào Danh mục mã hàng, diễn giải tự dựng từ Mã hóa sản phẩm:\n" + string.Join("\n", codes.Take(15)) + (codes.Count > 15 ? "\n…" : ""));
            }
            var code = CurPos();
            _miMap.IsVisible = IsKk && _page is { Deleted: false } && App.Services.SoDo.CanView && ColBy("vi tri") >= 0;
            if (_miMap.IsVisible)
            {
                _miMap.Header = code.Length > 0 ? "Xem vị trí trên sơ đồ kho" : "Xem kết quả trên sơ đồ kho";
                ToolTip.SetTip(_miMap, (code.Length > 0 ? $"Mở Sơ đồ kho, chọn ô {code}" : "Mở Sơ đồ kho") + " — tô từng ô theo kết quả kiểm kê của trang này (khớp / lệch / thiếu / thừa / chưa đếm).");
            }
            if (_miSep is not null) _miSep.IsVisible = _miDm.IsVisible || _miMap.IsVisible || _miTach.IsVisible;
        };
    }

    private static bool CanEditDm => App.Services.Session.Can(KhoLanh.Core.DanhMuc.DanhMucService.PermKey, KhoLanh.Core.Models.Perm.Edit);

    /// <summary>Mã hàng (21 ký tự) nền vàng — không có trong tồn lẫn danh mục — ở các dòng đang chọn.</summary>
    private List<string> UnknownCodes()
    {
        if (_page is null || Sugs is null) return new();
        var o = new List<string>(); var seen = new HashSet<string>();
        foreach (var r in _grid.SelectedRows)
            for (var c = 0; c < _model.ColCount; c++)
            {
                if (!IsCodeCol(_model.Columns[c])) continue;
                var k = KhoLanh.Core.TimNhanh.Gs.MaKey(_model.Get(r, c));
                if (k.Length == KhoLanh.Core.DanhMuc.DanhMucMa.Len && !Known.Contains(k) && seen.Add(k)) o.Add(k);
            }
        return o;
    }

    private async Task AddToDanhMuc()
    {
        var codes = UnknownCodes(); if (codes.Count == 0) return;
        var s = App.Services; var n = 0;
        if (!await Ui.RunAsync(this, () => Task.Run(() =>
        {
            var dm = new KhoLanh.Core.DanhMuc.DanhMucService(() => s.Lan, s.Session, s.Audit, () => s.TongHop);
            dm.Load(); n = dm.AddMissing(codes);
        }))) return;
        // ô hết vàng ngay; gợi ý mã nạp lại (có diễn giải từ danh mục) ở lần gõ tới
        foreach (var c in codes) { _known.Add(c); _knownKk.Add(c); }
        _sugAt = DateTime.MinValue; LoadSuggestions();
        _grid.Refresh();
        MainWindow.DmChanged(this);
        SaveState.Text = n > 0 ? $"Đã thêm {n} mã vào Danh mục" : "Mã đã có trong Danh mục";
    }

    /// <summary>Vị trí (mã chuẩn Kho.Khu.Dãy.Tầng.Khoang) của dòng đang chọn; "" nếu không đọc được.</summary>
    private string CurPos()
    {
        var c = ColBy("vi tri"); var r = _grid.Row;
        if (c < 0 || r < 0 || r >= _model.RowCount) return "";
        return KhoLanh.Core.SoDo.SoDoCore.Parse(_model.Get(r, c)) is { Z: false } p ? p.Code : "";
    }

    private async Task ShowOnMap()
    {
        if (_page is null) return;
        if (_dirty && !await SaveAsync(quiet: true)) return;
        var code = CurPos();
        MainWindow.Of(this)?.Show("m8", new SoDoView(_page.Id, code.Length > 0 ? code : null));
    }

    /// <summary>Mở trang <paramref name="pageId"/> và chọn dòng <paramref name="row"/> (cột Vị trí nếu có) — Sơ đồ kho › kết quả kiểm kê gọi.</summary>
    public void OpenAt(string pageId, int row)
    {
        if (TrashToggle.IsChecked == true) TrashToggle.IsChecked = false;
        if (_page?.Id != pageId)
        {
            ReloadList(pageId);
            if (_page?.Id != pageId && _items.FirstOrDefault(i => i.Page.Id == pageId) is { } it) Open(it.Page);
        }
        void Go()
        {
            Tabs.SelectedIndex = 0;
            var c = Math.Max(0, ColBy("vi tri"));
            Dispatcher.UIThread.Post(() => { _grid.Select(Math.Max(0, row), c); _grid.Focus(); });
        }
        if (_page?.Id != pageId) { if (_openingId == pageId) { Tabs.SelectedIndex = 0; _afterOpen = Go; } return; }
        Go();
    }

    // ------------------------------------------------------------------ hiển thị

    private string FormatCell(int r, int c, string raw)
    {
        if (c < _model.ColCount && _model.Columns[c].Type == "number" && !CongThuc.IsError(raw) && EntryService.TryNumber(raw, out var d))
            return d.ToString("#,0.###", Ui.Vi);
        return raw;
    }

    private static bool IsAutoCol(GridColumn c) => c.Formula.Length == 0 && (c.Auto.Length > 0 || EntryRules.ImplicitAuto(c).Length > 0);
    private static readonly IBrush AutoFg = AppTheme.Brush("#5D6B78");

    private void UpdateStatus()
    {
        StatusText.ClearValue(TextBlock.ForegroundProperty);
        if (_page is null) { StatusText.Text = ""; return; }
        var sel = _grid.Selection;
        var used = _model.UsedRows();
        var text = $"{used:#,0} dòng";
        if (!sel.Single) text += $"   ·   Chọn {_grid.VSel.Rows:#,0} × {sel.Cols} ô";   // 1.245: số dòng theo dòng ĐANG HIỆN (có sắp xếp / lọc thì dòng chọn không liền nhau trong dữ liệu); tổng của vùng bôi đen xem ở ô đen nổi của bảng
        else text += $"   ·   Ô {GridModel.ColumnName(sel.C1)}{sel.R1 + 1}";
        if (KkSelTip() is { } kt) text += "   ·   " + kt;
        StatusText.Text = text;
    }
}

/// <summary>
/// Bảng sửa bộ cột (dùng ở hộp "Cột…" của trang và tab Mẫu): mỗi dòng một cột — Tên cột, Kiểu, Rộng, Tự điền, Công thức.
/// Dán được danh sách tên cột từ Excel; ô Kiểu / Tự điền gợi ý lựa chọn khi gõ; ô Công thức gõ "[" để chọn tên cột.
/// </summary>
internal static class ColumnTable
{
    private static readonly string[] Types = { "Chữ", "Số", "Ngày" };
    public static string TypeLabel(string t) => t switch { "number" => "Số", "date" => "Ngày", _ => "Chữ" };
    public static string TypeKey(string l) => KhoLanh.Core.Grid.GridFilter.Fold(l).Trim() switch { "so" or "number" => "number", "ngay" or "date" => "date", _ => "text" };

    public static GridModel Model(IReadOnlyList<GridColumn> cols)
    {
        var m = new GridModel();
        Load(m, cols);
        return m;
    }

    public static void Load(GridModel m, IReadOnlyList<GridColumn> cols) =>
        m.Load(new[]
        {
            new GridColumn("h", "Tên cột", 200), new GridColumn("t", "Kiểu", 80), new GridColumn("w", "Rộng", 64, "number"),
            new GridColumn("a", "Tự điền", 170), new GridColumn("f", "Công thức", 280), new GridColumn("k", "", 0) { ReadOnly = true },
        }, cols.Select(c => new[] { c.Header, TypeLabel(c.Type), Math.Round(c.Width).ToString(CultureInfo.InvariantCulture), c.Auto.Length > 0 ? EntryRules.AutoLabel(c.Auto) : "", c.Formula, c.Key }));

    public static SheetGrid Grid(GridModel m)
    {
        var g = new SheetGrid(m) { SpareRows = 10, ShowTotals = false, Filterable = false, CanEnlarge = false, RowChecks = false, AllowRowMove = true };   // 1.275: kéo số dòng = đổi chỗ cột
        g.Suggest = (col, text) =>
        {
            var q = KhoLanh.Core.Grid.GridFilter.Fold(text ?? "").Trim();
            IEnumerable<string> opts = col switch
            {
                1 => Types,
                3 => EntryRules.AutoKinds.Select(a => a.Label),
                _ => Array.Empty<string>(),
            };
            if (col == 4)
            {
                // gõ "[" → chọn tên cột
                var t = text ?? ""; var open = t.LastIndexOf('[');
                if (open < 0 || t.IndexOf(']', open) >= 0) return Array.Empty<SheetGrid.GridSuggestion>();
                var part = KhoLanh.Core.Grid.GridFilter.Fold(t[(open + 1)..]).Trim();
                return Enumerable.Range(0, m.RowCount).Select(r => m.Get(r, 0).Trim()).Where(h => h.Length > 0 && KhoLanh.Core.Grid.GridFilter.Fold(h).Contains(part))
                    .Distinct().Take(10).Select(h => new SheetGrid.GridSuggestion((t.Length == 0 ? "=" : t[..open]) + "[" + h + "]", h, "tên cột")).ToList();
            }
            return opts.Where(o => q.Length == 0 || KhoLanh.Core.Grid.GridFilter.Fold(o).Contains(q)).Select(o => new SheetGrid.GridSuggestion(o, o, "")).ToList();
        };
        return g;
    }

    /// <summary>Đọc lại bộ cột; giữ mã cột cũ (dữ liệu đi theo), cột mới cấp mã chưa dùng. Lỗi (công thức sai, trùng tên) → thông báo.</summary>
    public static List<GridColumn> Read(GridModel m, IEnumerable<string> usedKeys, out string? error)
    {
        error = null;
        var cols = new List<GridColumn>();
        var used = new HashSet<string>(usedKeys);
        for (var r = 0; r < m.RowCount; r++) used.Add(m.Get(r, 5));
        var next = 0;
        string NewKey() { string k; do k = "c" + next++; while (used.Contains(k)); used.Add(k); return k; }
        for (var r = 0; r < m.RowCount; r++)
        {
            var h = m.Get(r, 0).Trim();
            if (h.Length == 0) continue;
            var key = m.Get(r, 5);
            if (key.Length == 0 || cols.Any(c => c.Key == key)) key = NewKey();
            var width = double.TryParse(m.Get(r, 2), NumberStyles.Float, CultureInfo.InvariantCulture, out var wd) ? Math.Clamp(wd, 30, 800) : 110;
            var fx = m.Get(r, 4).Trim();
            if (fx.Length > 0 && !fx.StartsWith('=')) fx = "=" + fx;
            if (fx.Length > 0 && CongThuc.Check(fx) is { } err) { error ??= $"Cột “{h}”: {err}"; }
            cols.Add(new GridColumn(key, h, width, TypeKey(m.Get(r, 1))) { Auto = fx.Length > 0 ? "" : EntryRules.AutoKey(m.Get(r, 3)), Formula = fx });
        }
        var dup = cols.GroupBy(c => c.Header, StringComparer.CurrentCultureIgnoreCase).FirstOrDefault(g => g.Count() > 1);
        if (dup is not null) error ??= $"Có 2 cột cùng tên “{dup.Key}”.";
        if (cols.Count == 0) error ??= "Cần ít nhất một cột.";
        return cols;
    }

    /// <summary>Nút "Công thức…": danh sách hàm hỗ trợ.</summary>
    public static Button HelpButton()
    {
        var sp = new StackPanel { Spacing = 3, Width = 400 };
        sp.Children.Add(new TextBlock { Text = "Công thức tính cho từng dòng", FontWeight = FontWeight.Bold, FontSize = 14, Margin = new Thickness(0, 0, 0, 4) });
        foreach (var t in new[]
        {
            "=[Số lượng]*[Trọng lượng]  — gọi cột bằng tên trong [ ]",
            "=E*D hoặc =E2*D2  — gọi cột bằng chữ cột như Excel",
            "Toán tử: + - * / ^ %  ·  nối chữ &  ·  so sánh = <> < > <= >=",
        }) sp.Children.Add(new SelectableTextBlock { Text = t, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
        sp.Children.Add(new TextBlock { Text = "Hàm", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 6, 0, 0) });
        foreach (var (_, help) in CongThuc.Functions) sp.Children.Add(new SelectableTextBlock { Text = help, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
        var sv = new ScrollViewer { MaxHeight = 480, Content = sp };
        return new Button { Content = "Công thức…", Classes = { "ghost" }, Flyout = new Flyout { Content = sv, Placement = PlacementMode.BottomEdgeAlignedRight } };
    }
}

/// <summary>Hộp "Cột…" của trang đang mở.</summary>
internal static class ColumnsDialog
{
    public static async Task<List<GridColumn>?> Edit(Visual owner, IReadOnlyList<GridColumn> current)
    {
        var model = ColumnTable.Model(current);
        var grid = ColumnTable.Grid(model); grid.Height = 340;
        List<GridColumn>? result = null;
        var ok = new Button { Content = "Áp dụng", Classes = { "primary" }, IsDefault = false };
        var cancel = new Button { Content = "Đóng" };
        var body = new DockPanel { Margin = new Thickness(18) };
        var buttons = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, HorizontalAlignment = HorizontalAlignment.Right, Margin = new Thickness(0, 12, 0, 0) };
        buttons.Children.Add(ColumnTable.HelpButton()); buttons.Children.Add(cancel); buttons.Children.Add(ok);
        DockPanel.SetDock(buttons, Dock.Bottom); body.Children.Add(buttons);
        body.Children.Add(grid);
        var w = new Window
        {
            Title = "Cột của trang", Width = 900, SizeToContent = SizeToContent.Height, CanResize = false,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, Content = body, ShowInTaskbar = false,
        };
        ok.Click += async (_, _) =>
        {
            var cols = ColumnTable.Read(model, current.Select(c => c.Key), out var err);
            if (err is not null) { await Ui.Message(w, err); return; }
            result = EntryService.RenameRefs(current, cols); w.Close();   // 1.117: đổi tên cột → công thức đổi theo
        };
        cancel.Click += (_, _) => w.Close();
        w.Opened += (_, _) => grid.Focus();
        await Ui.Show(owner, w);
        return result;
    }
}
