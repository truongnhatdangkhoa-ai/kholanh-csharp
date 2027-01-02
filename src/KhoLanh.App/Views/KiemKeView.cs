using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;
using static KhoLanh.Core.KiemKe.KiemKeCore;

namespace KhoLanh.App.Views;

/// <summary>
/// Module Đối chiếu kiểm kê (C#, nghiệp vụ theo "Số liệu kiểm kê" của app cũ — không dùng WebView2).
/// Số liệu kiểm kê = các trang Nhập liệu (mẫu Kiểm kê); đối chiếu với Tồn kho An An theo mã, với Kế toán theo kg, với Tồn theo vị trí trên sơ đồ; lệnh đếm; chốt kỳ.
/// </summary>
public sealed partial class KiemKeView : UserControl, IPage, IUnsaved, IReloadOnShow
{
    public string Title => "Kiểm kê";
    public string Subtitle => "1.302: nhập số liệu kiểm kê (từng trang) · số liệu tổng hợp ↔ Tồn kho An An, Kế toán (+ Tồn kho gửi) — nguồn số liệu nạp riêng ở tab Nguồn dữ liệu; gợi ý nguyên nhân lệch, chốt kỳ kiểm kê.";

    private static KiemKeService Svc => App.Services.KiemKe;
    private static readonly IBrush Line_ = AppTheme.Brush("#D0D7E2");
    private static readonly IBrush Warn = AppTheme.Brush("#B23B00");
    private static readonly IBrush Dark = AppTheme.Brush("#0B2A45");
    private static readonly IBrush Accent = AppTheme.Brush("#1F8FD1");
    private static readonly IBrush OkBg = AppTheme.Brush("#E2EFDA");
    private static readonly IBrush BadBg = AppTheme.Brush("#F8CBAD");
    private static readonly IBrush WarnBg = AppTheme.Brush("#FFE699");
    private static readonly IBrush PurpleBg = AppTheme.Brush("#D9C6F0");
    private static readonly IBrush GrayBg = AppTheme.Brush("#EDEDED");
    private static readonly IBrush TodoBg = AppTheme.Brush("#DCE6F0");

    private readonly bool _edit, _export;
    private bool _loading;
    private readonly TextBlock _status = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _info = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Tag = "keep" };
    private readonly Border _lockBar = new() { Background = AppTheme.Brush("#FFF4CC"), BorderBrush = AppTheme.Brush("#E8C766"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 6), Margin = new Thickness(0, 6, 0, 0), IsVisible = false };
    internal readonly TabControl _tabs;

    // ---------- tab Số liệu kiểm kê
    private readonly CheckBox _latest = new() { Content = "Chỉ lấy lần đếm mới nhất", FontSize = 12.5 };
    private readonly TextBlock _pageInfo = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center, Tag = "keep" };
    private readonly StackPanel _exInfo = new() { Spacing = 4 };
    private readonly CheckBox _gop = new() { Content = "Gộp theo mã", FontSize = 12.5, IsChecked = true };
    private readonly GridModel _xm = new() { ReadOnly = true };
    private readonly SheetGrid _xg;

    // ---------- tab Đối chiếu An An
    private readonly TextBlock _srcInfo = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly WrapPanel _kpi = new() { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 6, 0, 0) };
    private readonly WrapPanel _todo = new() { ItemSpacing = 6, LineSpacing = 6, Margin = new Thickness(0, 0, 0, 4) };
    private readonly ComboBox _flt = new() { MinWidth = 170 };
    private readonly ComboBox _grp = new() { MinWidth = 160 };
    private string _grpKey = "";
    private readonly TextBox _chot = new() { PlaceholderText = "yyyy-mm-dd", Width = 110, FontSize = 12 };
    private readonly TextBox _q = new() { PlaceholderText = "Tìm mã, tên…", Width = 240 };
    private readonly TextBlock _gridInfo = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly GridModel _am = new() { ReadOnly = true };
    internal readonly SheetGrid _ag;
    internal List<Row> _aRows = new();
    internal readonly StackPanel _det = new() { Spacing = 6 };
    private string _fltKey = "LECH";
    private static readonly (string Key, string Text)[] Flts =
        { ("LECH", "Đang lệch (cần xử lý)"), ("ALL", "Tất cả mã"), ("LSX", "Lệch theo LSX"), (Khop, Khop), (Thua, Thua), (Thieu, Thieu), (LechKg, LechKg), (ChiKK, ChiKK), (ChuaKK, ChuaKK) };

    // ---------- tab Kế toán
    private readonly GridModel _km = new();
    private readonly SheetGrid _kg;
    private readonly GridModel _krm = new() { ReadOnly = true };
    private readonly SheetGrid _krg;
    private readonly TextBlock _ktInfo = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly CheckBox _ktOnlyLech = new() { Content = "Chỉ dòng lệch", IsChecked = true, FontSize = 12.5 };
    private List<Row> _kRows = new();
    private bool _ktDirty;
    public bool HasUnsaved => _ktDirty || _entry?.IsDirty == true;
    public Task TuLuuAsync() => _entry is { IsDirty: true } e ? e.FlushAsync() : Task.CompletedTask;

    // ---------- 1.302: tab Nhập kiểm kê = bảng Nhập liệu chế độ chỉ kiểm kê (từng trang để sửa)
    private readonly EntryView? _entry;
    private int _prevTab = -1;

    // ---------- tab Chốt kỳ
    private readonly StackPanel _ready = new() { Spacing = 4 };
    private readonly GridModel _hm = new() { ReadOnly = true };
    private readonly SheetGrid _hg;
    private List<KiemKeService.Chot> _hRows = new();
    private readonly GridModel _bm = new() { ReadOnly = true };
    private readonly TextBlock _banInfo = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold };
    private readonly Button _bChot, _bMo;

    public KiemKeView()
    {
        _edit = Svc.CanEdit; _export = Svc.CanExport;
        _xg = new SheetGrid(_xm) { SpareRows = 0 };
        _ag = new SheetGrid(_am) { SpareRows = 0, CellBackground = ABg };
        _ag.SelectionChanged += () => { if (_ag.Row >= 0 && _ag.Row < _aRows.Count) ShowDetail(_aRows[_ag.Row]); };
        _kg = new SheetGrid(_km) { SpareRows = 30 };
        _km.Changed += () => { if (!_loading) { _ktDirty = true; KtInfo(); } };
        _krg = new SheetGrid(_krm) { SpareRows = 0, CellBackground = KBg };
        _hg = new SheetGrid(_hm) { SpareRows = 0 };
        _hg.SelectionChanged += ShowBan;
        _bChot = Btn("🔒 Chốt kỳ kiểm kê…", async () => await DoChot(), primary: true).Viec("m9.chot");
        _bMo = Btn("Hủy chốt…", async () => await MoChot(), danger: true);

        if (App.Services.Session.Can(KhoLanh.Core.Entry.EntryService.PermKey)) _entry = new EntryView(kkOnly: true);
        _tabs = new TabControl
        {
            Items =
            {
                // 1.302: gộp Nhập liệu (mẫu Kiểm kê) vào đây — tab đầu nhập từng trang, tab 2 tổng hợp số liệu các trang để đối chiếu
                new TabItem { Header = "Nhập kiểm kê", Content = _entry is not null ? _entry : Muted("Tài khoản chưa được phân quyền nhập số liệu kiểm kê (quyền «Nhập liệu»). Nhờ Quản trị bật ở Tài khoản › Phân quyền.") },
                new TabItem { Header = "Xuất kiểm kê", Content = BuildXuat() },   // 1.327: sát tab Nhập kiểm kê
                new TabItem { Header = "Tồn kiểm kê", Content = BuildTon() },   // 1.342: tồn theo ngày từ sổ lịch sử xuất
                new TabItem { Header = "Số liệu tổng hợp", Content = BuildPages() },
                // 1.256: tab Nguồn dữ liệu (nguồn riêng + ghép mã); bỏ Tồn kho gửi (gộp vào Nguồn), Theo vị trí, Lệnh đếm
                new TabItem { Header = "Nguồn dữ liệu", Content = BuildNguon() },
                new TabItem { Header = "Đối chiếu An An", Content = BuildAn() },
                new TabItem { Header = "Đối chiếu kế toán", Content = BuildKt() },
                new TabItem { Header = "Chốt kỳ", Content = BuildChot() },
            },
        };
        _tabs.SelectionChanged += async (_, e) =>
        {
            if (!ReferenceEquals(e.Source, _tabs)) return;   // 1.172
            var prev = _prevTab; _prevTab = _tabs.SelectedIndex;
            // 1.302: rời tab Nhập kiểm kê → lưu trang đang sửa, có lưu thì đọc lại số liệu kiểm kê
            if (prev == TNhap && _entry is not null && _tabs.SelectedIndex != TNhap)
            {
                await _entry.FlushAsync();
                if (_entry.TakeSaved()) { await LoadAsync(); return; }
            }
            if (!_loading && Svc.Loaded) RenderTab();
        };
        var tools = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, HorizontalAlignment = HorizontalAlignment.Right };
        tools.Children.Add(Btn("⟳ Tải lại", async () => await LoadAsync()));
        if (_export) tools.Children.Add(Btn("Xuất báo cáo Excel", async () => await ExportReport(), tip: "Đối chiếu An An, kế toán, chi tiết kiểm kê, theo vị trí — mỗi phần 1 sheet"));
        var row = new DockPanel(); DockPanel.SetDock(tools, Dock.Right); row.Children.Add(tools);
        var left = new StackPanel(); left.Children.Add(_status); row.Children.Add(left);
        var top = new StackPanel { Spacing = 2 }; top.Children.Add(row); top.Children.Add(_lockBar);
        // 1.313: dòng thông tin xuống đáy trang (ở thanh đầu bị nút Tải lại / Xuất báo cáo chiếm chỗ nên cắt «chưa…»)
        var infoBar = new Border { Padding = new Thickness(10, 4), Child = _info };
        infoBar.Classes.Add("muted");
        DockPanel.SetDock(infoBar, Dock.Bottom);
        var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top); root.Children.Add(infoBar); root.Children.Add(_tabs);
        Content = root;
        _tabs.SelectedIndex = _entry is not null ? TNhap : TSo; _prevTab = _tabs.SelectedIndex;
        AttachedToVisualTree += async (_, _) => { if (!Ui.SkipReload(this)) await LoadAsync(); };   // 1.136: quay lại trang dữ liệu chưa đổi → không đọc lại
    }

    // =====================================================================================
    // Chung
    // =====================================================================================

    private static Button Btn(string text, Action click, bool primary = false, bool danger = false, string? tip = null)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 4), FontSize = 12.5 };
        if (primary) b.Classes.Add("primary");
        if (danger) b.Classes.Add("danger");
        if (tip is not null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }
    private static Button Btn(string text, Func<Task> click, bool primary = false, bool danger = false, string? tip = null) => Btn(text, () => { _ = click(); }, primary, danger, tip);
    private static TextBlock Label(string t, bool bold = false, double size = 12.5, IBrush? fg = null)
    {
        var l = new TextBlock { Text = t, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
        if (fg is not null) l.Foreground = fg;
        return l;
    }
    private static TextBlock Muted(string t) => new() { Text = t, Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private static string Q(double v) => v.ToString("#,0.##", Ui.Vi);
    private static string Q(double? v) => v is { } x ? Q(x) : "";
    private static string Kg(double? v) => v is { } x ? x.ToString("#,0.00", Ui.Vi) : "";
    private static string D(double? v, bool kg = false) => v is { } x ? (x > 0 ? "+" : "") + (kg ? Kg(x) : Q(x)) : "";
    private static Border Framed(Control c) => new() { BorderBrush = Line_, BorderThickness = new Thickness(1), Child = c };
    private static Control Split(Control left, Control right, string cols = "*,10,380")
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions(cols) };
        g.Children.Add(left); Grid.SetColumn(right, 2); g.Children.Add(right);
        return g;
    }
    private static Border Kpi(string label, string value, IBrush? fg = null, Action? click = null, bool active = false)
    {
        // 1.84 (mẫu chuẩn kiểu 4): thẻ số thành nút lọc gọn 1 hàng "Nhãn  số" (cao 28px) thay thẻ 2 dòng.
        var s = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        s.Children.Add(new TextBlock { Text = label, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Foreground = active ? Accent : AppTheme.Brush("#5D6B78") });
        s.Children.Add(new TextBlock { Text = value, FontSize = 13, FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center, Foreground = fg ?? Dark });
        var b = new Border { Background = active ? AppTheme.Brush("#E3F2FB") : AppTheme.Card, BorderBrush = active ? Accent : Line_, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(14), Padding = new Thickness(10, 0), Height = 28, Child = s };
        if (click is not null) { b.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand); b.PointerPressed += (_, _) => click(); }
        return b;
    }
    private static IBrush? StBrush(string st) => st switch { Khop => OkBg, Thua or Thieu => BadBg, LechKg => WarnBg, ChiKK => PurpleBg, ChuaKK => TodoBg, _ => null };

    private async Task LoadAsync()
    {
        _status.Text = "Đang tải…";
        try { await Task.Run(Svc.Load); }
        catch (Exception ex) { _status.Text = ""; await Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex)); return; }
        _status.Text = "";
        _ktDirty = false;
        _loading = true;
        _latest.IsChecked = Svc.LatestOnly;
        _loading = false;
        RenderAll();
    }
    private static void Combo(ComboBox c, IEnumerable<string> items, int sel = 0) { var l = items.ToList(); c.ItemsSource = l; c.SelectedIndex = l.Count == 0 ? -1 : Math.Clamp(sel, 0, l.Count - 1); }

    private async Task<bool> Act(Action a, string? ok = null)
    {
        try
        {
            await Task.Run(a);
            if (ok is not null) _status.Text = ok + " (" + DateTime.Now.ToString("HH:mm:ss") + ")";
            RenderAll();
            return true;
        }
        catch (SheetConflictException)
        {
            await Ui.Message(this, "Dữ liệu vừa được máy khác sửa nên thao tác này CHƯA được lưu (để không ghi đè). Bấm Đóng để tải bản mới nhất rồi làm lại.", "Máy khác vừa sửa");
            await LoadAsync();
        }
        catch (BusinessException e) { await Ui.Message(this, e.Message, "Không thực hiện được"); }
        catch (Exception e) { await Ui.Message(this, Ui.Describe(e), "Lỗi"); }
        return false;
    }

    private void RenderAll()
    {
        _xtCu = true;   // 1.503: số liệu vừa đọc lại → Tồn kiểm kê gộp lại khi hiện
        SyncTonNgay();
        var s = Svc.Summary;
        _info.Text = $"{Svc.Pages.Count} trang kiểm kê · {Svc.Lines.Count:#,0} dòng · "
            + (Svc.Stock.Count == 0 ? "chưa nạp Tồn kho An An" : $"Tồn kho An An: {Svc.StockFile} (ngày {Svc.StockDate})")
            + (Svc.Kt.Map.Count > 0 ? $" · Kế toán {Svc.Kt.Map.Count:#,0} mã" : "")
            + (s.Total > 0 ? $" · {s.Open} mã lệch" : "");
        var cur = Svc.CurrentChot;
        _lockBar.IsVisible = cur is not null;
        if (cur is not null)
        {
            var p = new WrapPanel { ItemSpacing = 8 };
            p.Children.Add(Label($"🔒 Kỳ kiểm kê đã chốt — bản v{cur.Ver} lúc {KiemKeService.AtText(cur.At)} ({cur.By}). Lý do: {cur.LyDo}. Không đổi được ngày tồn, số kế toán, nguồn tồn cho tới khi hủy chốt.", fg: AppTheme.Brush("#7A5200")));
            if (_edit && App.Services.Session.CanXoaHet) p.Children.Add(Btn("Hủy chốt…", async () => await MoChot()));
            _lockBar.Child = p;
        }
        RenderTab();
    }
    /// <summary>Chỉ số tab (1.256) — dùng hằng, không viết số thẳng.</summary>
    internal const int TNhap = 0, TXuat = 1, TTon = 2, TSo = 3, TNguon = 4, TAn = 5, TKt = 6, TChot = 7;
    private void RenderTab()
    {
        switch (_tabs.SelectedIndex)
        {
            case TNhap: break;
            case TXuat: RenderXuat(); break;
            case TTon: RenderTon(); break;
            case TNguon: RenderNguon(); break;
            case TSo: RenderPages(); break;
            case TAn: RenderAn(); break;
            case TKt: RenderKtResult(); break;
            case TChot: RenderChot(); break;
        }
    }

    /// <summary>1.302: mở trang kiểm kê <paramref name="pageId"/> ở tab Nhập kiểm kê, chọn dòng <paramref name="row"/>.</summary>
    public void OpenEntry(string pageId, int row, string cot = "")
    {
        if (_entry is null) { _ = Ui.Message(this, "Tài khoản chưa được phân quyền nhập số liệu kiểm kê."); return; }
        Ui.MoTab(_tabs, TNhap);
        _entry.OpenAt(pageId, row, cot: cot);
    }
    /// <summary>1.504: mở trang vừa tạo từ Hệ thống › Trang mẫu.</summary>
    internal async Task MoTrangMoi(string id) { if (_entry is null) return; ShowNhap(); await _entry.OpenPageById(id); }
    /// <summary>1.304: mở thẳng tab Nhập kiểm kê (khóa cũ "m6" của module Nhập liệu đã bỏ).</summary>
    public void ShowNhap() { if (_tabs.Items.Count > TNhap) _tabs.SelectedIndex = TNhap; }
    /// <summary>1.302: module khác (Sơ đồ kho…) mở 1 trang kiểm kê → Kiểm kê › Nhập kiểm kê; không có quyền Kiểm kê thì mở Nhập liệu như cũ.</summary>
    public static async Task OpenPage(Control from, string pageId, int row)
    {
        var s = App.Services.Session;
        if (!s.Can(KhoLanh.Core.Entry.EntryService.PermKey)) { await Ui.Message(from, "Tài khoản không có quyền nhập số liệu kiểm kê (quyền Nhập liệu)."); return; }
        if (!s.Can(KiemKeService.PermKey)) { await Ui.Message(from, "Tài khoản chưa có quyền xem module Kiểm kê — nhờ Quản trị bật quyền Kiểm kê (Xem) để nhập số liệu kiểm kê."); return; }
        var kv = new KiemKeView(); MainWindow.Of(from)?.Show("m9", kv); kv.OpenEntry(pageId, row);
    }

    /// <summary>1.228: nguồn tồn = file người dùng nạp (mẫu file Tồn kho An An) — chuyển từ chế độ Kiểm kê nhanh đã bỏ.</summary>
    private async Task PickStockFile()
    {
        var top = TopLevel.GetTopLevel(this); if (top is null) return;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = "Chọn file tồn kho (mẫu Tồn kho An An)", AllowMultiple = false,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Excel / CSV") { Patterns = new[] { "*.xlsx", "*.xlsm", "*.xls", "*.csv" } } },
        });
        var path = files.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).FirstOrDefault(p => p is not null);
        if (path is null) return;
        var name = System.IO.Path.GetFileName(path);
        (List<string> Headers, List<string[]> Rows) pr;
        try { pr = await Task.Run(() => { var bk = Core.TonKho.SheetText.Read(path); var r = Core.TonKho.AnAnData.Prepare(bk.SheetNames.Count > 0 ? bk.Sheets[bk.SheetNames[0]] : new List<string[]>()); return (r.Headers, r.Rows); }); }
        catch (Exception e) { await Ui.Message(this, "Không đọc được " + name + ": " + Ui.Describe(e)); return; }
        var dd = Core.TonKho.DataDate.Guess(name);
        if (await Act(() => Svc.LoadStockFile(pr.Headers, pr.Rows, name, dd), "Đã nạp tồn kho từ " + name)) KhoLanh.Core.NapGoc.NapGocService.Luu(path, KiemKeService.Db, "Kiểm kê · file tồn kho", KiemKeService.PermKey);   // 1.436
    }

    // =====================================================================================
    // Tab Số liệu kiểm kê
    // =====================================================================================

    // 1.304 (người dùng duyệt mẫu B https://claude.ai/artifact/3GyzyxoUsKBEjLHV81ABrJ): danh sách trang gói vào nút «Trang: n/m ▾» trên thanh công cụ
    // (Flyout có ô tích + Chọn tất cả / Bỏ chọn), bảng số liệu rộng hết trang — trước cột trái 380 px.
    private Control BuildPages()
    {
        ToolTip.SetTip(_latest, "Cùng vị trí · mã · lô đếm ở 2 ngày thì chỉ lấy lần đếm mới nhất");
        _latest.IsCheckedChanged += async (_, _) => { if (_loading || !_edit) return; var v = _latest.IsChecked == true; if (v == Svc.LatestOnly) return; if (!await Act(() => Svc.SetLatestOnly(v), "Đã đổi cách lấy lần đếm")) { _loading = true; _latest.IsChecked = Svc.LatestOnly; _loading = false; } };

        var bar = new ToolRow { Margin = new Thickness(0, 8, 0, 6) };
        bar.Children.Add(ToolRow.Pin(TonNgayBox()));
        bar.Children.Add(ToolRow.Pin(_gop));   // 1.379: bỏ ô «Chỉ lấy lần đếm mới nhất» khỏi thanh — chỉ hiện thành nút ở dòng cảnh báo khi có nhóm đếm lại
        bar.Children.Add(ToolRow.Gap()); bar.Children.Add(ToolRow.Pin(_pageInfo));
        _gop.IsCheckedChanged += (_, _) => { if (!_loading) RenderLines(); };
        var rhead = new StackPanel(); rhead.Children.Add(bar); rhead.Children.Add(_exInfo);
        var root = new DockPanel(); DockPanel.SetDock(rhead, Dock.Top); root.Children.Add(rhead); root.Children.Add(Framed(_xg));
        return root;
    }
    /// <summary>1.379: cùng Vị trí · Mã · Hợp đồng · Lô · Đặc tính đếm ở ≥ 2 ngày → dòng cảnh báo + nút «Chỉ lấy lần đếm mới nhất» (bật rồi: «Hoàn tác»).
    /// Không có nhóm đếm lại thì không hiện gì (trước là ô tích luôn hiện, bấm thường không đổi số nên người dùng tưởng vô tác dụng).</summary>
    private void RecountRow()
    {
        if (Svc.Recounts.Count == 0 && !Svc.LatestOnly) return;
        var on = Svc.LatestOnly;
        var row = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 2, 0, 2) };
        row.Children.Add(Label(on
            ? $"✔ Đang chỉ lấy lần đếm mới nhất — đã bỏ {Svc.Dropped.Count} dòng của lần đếm cũ ({Svc.Recounts.Count} nhóm vị trí · mã đếm ở ≥ 2 ngày)"
            : $"⚠ {Svc.Recounts.Count} nhóm vị trí · mã · lô đếm ở ≥ 2 ngày khác nhau — có thể cộng trùng", fg: on ? AppTheme.Brush("#1E7B4A") : Warn, size: 12));
        if (_edit && (Svc.Recounts.Count > 0 || on))
        {
            var b = Btn(on ? "Hoàn tác" : "Chỉ lấy lần đếm mới nhất", async () =>
            {
                var v = !Svc.LatestOnly;
                await Act(() => Svc.SetLatestOnly(v), v ? "Đã chỉ lấy lần đếm mới nhất" : "Đã lấy lại mọi lần đếm");
            }, primary: !on, tip: "Cùng Vị trí · Mã · Hợp đồng · Lô · Đặc tính đếm ở 2 trang khác ngày (ngày theo tên trang, không có thì ngày tạo) → bỏ dòng của lần đếm cũ.");
            b.VerticalAlignment = VerticalAlignment.Center; row.Children.Add(b);
        }
        _exInfo.Children.Add(row);
    }
    private void RenderPages() { SyncTonNgay(); RenderLines(); }
    // 1.350: ô «Tồn đến ngày» dùng chung (Số liệu tổng hợp · Đối chiếu An An · Đối chiếu kế toán · Chốt kỳ); số CÒN LẠI tính đến hết ngày này (TonKk.AsOf), mặc định hôm nay
    private readonly List<TextBox> _ngayBoxes = new();
    private Control TonNgayBox()
    {
        var tb = new TextBox { Width = 100, FontSize = 12.5, PlaceholderText = "dd/MM/yyyy", VerticalAlignment = VerticalAlignment.Center, Text = Svc.TonNgay.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) };
        ToolTip.SetTip(tb, "Số còn lại của các trang kiểm kê tính đến hết ngày này (Số lượng − số đã xuất đến ngày đó). Mặc định hôm nay; chỉ để đối chiếu, không đổi dữ liệu trang.");
        _ngayBoxes.Add(tb);
        async Task Commit()
        {
            if (_loading) return;
            var txt = EntryRules.NormNgay(tb.Text, DateTime.Today);
            if (!TonKk.ParseDay(txt, out var d)) { SyncTonNgay(); return; }
            if (d.Date == Svc.TonNgay.Date) { SyncTonNgay(); return; }
            if (!await Act(() => Svc.SetTonNgay(d), "Đã đổi ngày tồn đối chiếu")) SyncTonNgay(); else SyncTonNgay();
        }
        tb.LostFocus += async (_, _) => await Commit();
        tb.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) await Commit(); };
        var p = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6 };
        p.Children.Add(new TextBlock { Text = "Tồn đến ngày:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }); p.Children.Add(tb);
        return p;
    }
    private void SyncTonNgay()
    {
        var t = Svc.TonNgay.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        foreach (var b in _ngayBoxes) { b.Text = t; b.IsEnabled = _edit && !Svc.Locked; }
        _pageInfo.Text = ""; _pageInfo.IsVisible = false;
    }
    private void RenderLines()
    {
        _exInfo.Children.Clear();
        var ex = Svc.Ex;
        var w = new List<string>();
        if (ex.KhongMa > 0) w.Add($"{ex.KhongMa} dòng có số nhưng không có mã (không tính)");
        if (ex.TrungGop > 0) w.Add($"{ex.TrungGop} dòng của trang đã gộp bỏ qua vì trang gốc cũng đang được chọn (tránh đếm đôi)");
        if (ex.SoLoi > 0) w.Add($"{ex.SoLoi} dòng có số không đọc được");
        if (ex.ThieuKien > 0) w.Add($"{ex.ThieuKien} dòng thiếu số kiện");
        if (ex.ThieuKg > 0) w.Add($"{ex.ThieuKg} dòng chưa tính được kg (thiếu Kg / Net)");
        foreach (var s in ex.Skipped) w.Add($"Bỏ qua trang “{s.Name}”: {s.Why}");
        _exInfo.Children.Add(Label($"{Svc.Lines.Count:#,0} dòng kiểm kê · {Q(Svc.Lines.Sum(l => l.Kien))} kiện · {Kg(Svc.Lines.Sum(l => l.Kg ?? 0))} kg", true));
        foreach (var s in w) _exInfo.Children.Add(Label("⚠ " + s, fg: Warn, size: 12));
        RecountRow();
        if (ex.Samples.Count > 0) _exInfo.Children.Add(Muted("Ví dụ: " + string.Join(" · ", ex.Samples.Take(4))));
        if (_gop.IsChecked == true)
        {
            var g = Svc.Lines.GroupBy(l => l.Key).OrderBy(x => x.Key, StringComparer.Ordinal)
                .Select(x => new[] { x.First().Ma, Svc.T.Rows.FirstOrDefault(r => r.Key == x.Key)?.Ten ?? x.First().Ten, x.Count().ToString(CultureInfo.InvariantCulture), Q(x.Sum(l => l.Kien)), Kg(x.Sum(l => l.Kg ?? 0)), string.Join(", ", x.Select(l => l.Page).Distinct()) });
            _xm.Load(new[] { new GridColumn("ma", "Mã hàng", 235), new GridColumn("ten", "Tên hàng", 320), new GridColumn("n", "Số dòng", 70, "number"), new GridColumn("k", "Số kiện", 90, "number"), new GridColumn("kg", "Kg", 100, "number"), new GridColumn("p", "Trang", 260) }, g);
        }
        else
            _xm.Load(new[]
            {
                new GridColumn("ng", "Ngày", 85), new GridColumn("p", "Trang", 200), new GridColumn("r", "Dòng", 50, "number"), new GridColumn("vt", "Vị trí", 110), new GridColumn("ma", "Mã hàng", 235),
                new GridColumn("hd", "Hợp đồng", 90), new GridColumn("lo", "Lô", 90), new GridColumn("k", "Số kiện", 75, "number"), new GridColumn("kg", "Kg", 90, "number"), new GridColumn("gc", "Ghi chú", 160),
            }, Svc.Lines.Select(l => new[] { l.Ngay.Length > 0 ? l.Ngay[8..] + "/" + l.Ngay[5..7] : "", l.Page, l.Row.ToString(CultureInfo.InvariantCulture), l.Vt, l.Ma, l.Hd, l.Lo, Q(l.Kien), Kg(l.Kg), l.Gc }));
        _xg.Refresh();
    }

    // =====================================================================================
    // Tab Đối chiếu An An
    // =====================================================================================

    private Control BuildAn()
    {
        var srcRow = new ToolRow { Margin = new Thickness(0, 4, 0, 0) };
        srcRow.Children.Add(Btn("Nguồn: Tồn kho An An ›", () => { _nSrc = KiemKeService.NguonAn; Ui.MoTab(_tabs, TNguon); }, tip: "Nạp / đổi file tồn An An và ghép mã ở tab Nguồn dữ liệu"));
        _chot.LostFocus += async (_, _) => { var v = (_chot.Text ?? "").Trim(); if (_loading || v == Svc.ChotDate || !_edit) return; if (!await Act(() => Svc.SetChotDate(v), "Đã đặt ngày chốt tồn")) { _loading = true; _chot.Text = Svc.ChotDate; _loading = false; } };
        srcRow.Children.Add(new TextBlock { Text = "Ngày chốt tồn:", FontSize = 12, VerticalAlignment = VerticalAlignment.Center }); srcRow.Children.Add(_chot);
        srcRow.Children.Add(TonNgayBox());
        srcRow.Children.Add(_srcInfo);
        var bar = new ToolRow { Margin = new Thickness(0, 2, 0, 6) };
        Combo(_flt, Flts.Select(f => f.Text));
        _flt.SelectionChanged += (_, _) => { if (_loading) return; _fltKey = Flts[Math.Max(0, _flt.SelectedIndex)].Key; RenderAnGrid(); RenderKpi(); };
        _q.TextChanged += (_, _) => { if (!_loading) RenderAnGrid(); };
        Combo(_grp, new[] { "Mọi nhóm tồn" }.Concat(PhanLoaiM1.Order.Select(PhanLoaiM1.LabelOf)));
        _grp.SelectionChanged += (_, _) => { if (_loading) return; _grpKey = _grp.SelectedIndex <= 0 ? "" : PhanLoaiM1.Order[_grp.SelectedIndex - 1]; RenderAnGrid(); };
        
        bar.Children.Add(_flt); bar.Children.Add(_grp); bar.Children.Add(_q); bar.Children.Add(_gridInfo);
        var head = new StackPanel(); head.Children.Add(srcRow); head.Children.Add(_kpi); head.Children.Add(_todo); head.Children.Add(bar);
        var left = new DockPanel(); DockPanel.SetDock(head, Dock.Top); left.Children.Add(head); left.Children.Add(Framed(_ag));
        var det = new Border { Child = new ScrollViewer { Content = _det, Padding = new Thickness(0, 0, 8, 0) }, Margin = new Thickness(0, 8, 0, 0) };
        return Split(left, det);
    }
    private void RenderAn()
    {
        _loading = true; _chot.Text = Svc.ChotDate; _loading = false;
        _srcInfo.Text = Svc.SnapInfo.Length > 0 ? Svc.SnapInfo : "Chưa nạp file Tồn kho An An";
        RenderKpi(); RenderTodo(); RenderAnGrid();
    }
    private void SetFlt(string key) { _fltKey = key; _loading = true; _flt.SelectedIndex = Math.Max(0, Array.FindIndex(Flts, f => f.Key == key)); _loading = false; RenderKpi(); RenderAnGrid(); }
    private void RenderKpi()
    {
        var s = Svc.Summary; _kpi.Children.Clear();
        _kpi.Children.Add(Kpi("Mã đối chiếu", s.Total.ToString("#,0", Ui.Vi), null, () => SetFlt("ALL"), _fltKey == "ALL"));
        _kpi.Children.Add(Kpi("Khớp", s.Khop.ToString("#,0", Ui.Vi), AppTheme.Brush("#2E7D32"), () => SetFlt(Khop), _fltKey == Khop));
        _kpi.Children.Add(Kpi("Đang lệch", s.Open.ToString("#,0", Ui.Vi), s.Open > 0 ? Warn : null, () => SetFlt("LECH"), _fltKey == "LECH"));
        _kpi.Children.Add(Kpi("Thừa", s.Thua.ToString(Ui.Vi), null, () => SetFlt(Thua), _fltKey == Thua));
        _kpi.Children.Add(Kpi("Thiếu", s.Thieu.ToString(Ui.Vi), null, () => SetFlt(Thieu), _fltKey == Thieu));
        _kpi.Children.Add(Kpi("Lệch kg", s.LechKg.ToString(Ui.Vi), null, () => SetFlt(LechKg), _fltKey == LechKg));
        _kpi.Children.Add(Kpi("Chỉ có ở kiểm kê", s.ChiKK.ToString(Ui.Vi), null, () => SetFlt(ChiKK), _fltKey == ChiKK));
        _kpi.Children.Add(Kpi("Chưa kiểm kê", s.ChuaKK.ToString(Ui.Vi), null, () => SetFlt(ChuaKK), _fltKey == ChuaKK));
        _ag.Status = "tổng kg lệch " + s.KgLech.ToString("#,0.##", Ui.Vi);   // 1.84: vào dòng Tổng thay thẻ số riêng
    }
    private void RenderTodo()
    {
        _todo.Children.Clear(); var s = Svc.Summary;
        if (Svc.Lines.Count == 0) { _todo.Children.Add(Label("📝 Chưa có số liệu kiểm kê — nhập kiểm kê ở tab “Nhập kiểm kê”.", fg: Warn)); _todo.Children.Add(Btn("Mở Số liệu tổng hợp", () => Ui.MoTab(_tabs, TSo))); }
        if (Svc.Stock.Count == 0) _todo.Children.Add(Label("📦 Chưa có Tồn kho An An — nạp file ở module Tồn kho An An.", fg: Warn));
        if (s.Auto > 0 && _edit && !Svc.Locked)
            _todo.Children.Add(Btn($"🪄 Sửa {s.Auto} mã kiểm kê gõ sai theo mã An An", async () => await FixAll(), tip: "Cặp mã chỉ khác 1–2 ký tự và cùng số kg — đổi mã ở trang Nhập liệu nguồn"));
        if (Svc.Adj.NReview > 0) _todo.Children.Add(Label($"⚠ {Svc.Adj.NReview} phát sinh nhập / xuất cần rà (ngày trống / trước ngày đếm / xuất quá số có) — chọn mã để xem.", fg: Warn));
        if (Svc.Recounts.Count > 0 && !Svc.LatestOnly) _todo.Children.Add(Btn($"⚠ {Svc.Recounts.Count} nhóm đếm ở 2 ngày — xem", () => Ui.MoTab(_tabs, TSo)));
    }
    private List<Row> AnFiltered()
    {
        var q = (_q.Text ?? "").Trim().ToLowerInvariant();
        return Svc.T.Rows.Where(r => r.Status is not (ChiKT or ChiGui))
            .Where(r => _fltKey == "ALL" || (_fltKey == "LSX" ? r.LsxStatus is "Lệch" or "Thiếu thông tin" : _fltKey == "LECH" ? KiemKeCore.Lech.Contains(r.Status) : r.Status == _fltKey))
            .Where(r => _grpKey.Length == 0 || r.NhomAll.Contains(_grpKey))
            .Where(r => q.Length == 0 || (r.Ma + " " + r.Ten).ToLowerInvariant().Contains(q))
            .OrderByDescending(r => _fltKey is "ALL" or Khop ? 0 : Math.Abs(r.DKg ?? 0)).ThenBy(r => r.Ma, StringComparer.Ordinal).ToList();
    }
    private void RenderAnGrid()
    {
        _aRows = AnFiltered();
        _am.Load(new[]
        {
            new GridColumn("ma", "Mã hàng", 235), new GridColumn("ten", "Tên hàng", 190), new GridColumn("nhom", "Nhóm tồn", 120), new GridColumn("kk", "Kiểm kê (kiện)", 90, "number"), new GridColumn("ton", "Tồn kho (kiện)", 90, "number"),
            new GridColumn("dk", "Chênh (kiện)", 85, "number"), new GridColumn("kkg", "Kiểm kê (kg)", 95, "number"), new GridColumn("tkg", "Tồn kho (kg)", 95, "number"), new GridColumn("dkg", "Chênh (kg)", 90, "number"),
            new GridColumn("st", "Kết quả", 110), new GridColumn("nn", "Nguyên nhân (gợi ý)", 200),
        }, _aRows.Select(r => new[] { r.Ma, r.Ten, r.Nhom.Length > 0 ? PhanLoaiM1.LabelOf(r.Nhom) : "", Q(r.KkKien), Q(r.TonKien), D(r.DKien), Kg(r.KkKg), Kg(r.TonKg), D(r.DKg, true), r.Status, r.Nn?.Label ?? "" }));
        _ag.Refresh();
        _gridInfo.Text = $"{_aRows.Count:#,0} mã";
        if (_aRows.Count > 0) { _ag.Select(0, 0); ShowDetail(_aRows[0]); } else ShowDetail(null);
    }
    private IBrush? ABg(int r, int c)
    {
        if (r < 0 || r >= _aRows.Count) return null;
        var x = _aRows[r];
        if (c == 9) return StBrush(x.Status);
        if ((c == 5 && (x.DKien ?? 0) != 0) || (c == 8 && Math.Abs(x.DKg ?? 0) > KgTol)) return BadBg;
        if (c == 10 && x.Nn is { Level: "xd" }) return OkBg;
        return null;
    }
    private void ShowDetail(Row? r)
    {
        _det.Children.Clear();
        if (r is null) { _det.Children.Add(Muted("Bấm một dòng để xem chi tiết: dòng kiểm kê ở trang nào, tồn theo hợp đồng, gợi ý nguyên nhân.")); return; }
        _det.Children.Add(new SelectableTextBlock { Text = r.Ma, FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Dark });
        if (r.Ten.Length > 0) _det.Children.Add(Muted(r.Ten));
        _det.Children.Add(new Border { Background = StBrush(r.Status) ?? GrayBg, CornerRadius = new CornerRadius(10), Padding = new Thickness(8, 2), HorizontalAlignment = HorizontalAlignment.Left, Child = new TextBlock { Text = r.Status, FontSize = 12 } });
        _det.Children.Add(Label($"Kiểm kê: {Q(r.KkKien ?? 0)} kiện · {Kg(r.KkKg ?? 0)} kg ({r.KkRows} dòng, {r.KkDays} ngày)"));
        _det.Children.Add(Label($"Tồn kho: {Q(r.TonKien ?? 0)} kiện · {Kg(r.TonKg ?? 0)} kg"));
        foreach (var it in Svc.Adj.Of(r.Key))
            _det.Children.Add(Label($"{(it.M.Type == "x" ? "Xuất" : "Nhập")} {Q(it.M.Kien)} kiện" + (it.M.NgayRaw.Length > 0 ? $" ngày {it.M.NgayRaw}" : "") + (it.M.Vt.Length > 0 ? $" · {it.M.Vt}" : "") + $" ({it.M.Page}, dòng {it.M.Dong}) → {it.Label}" + (it.Note.Length > 0 ? " — " + it.Note.Trim() : ""), fg: it.Review ? Warn : null));
        if (r.Nhom.Length > 0) _det.Children.Add(Muted("Nhóm tồn: " + string.Join(", ", r.NhomAll.Select(PhanLoaiM1.LabelOf)) + (r.NhomAll.Count > 1 ? " (chính: " + PhanLoaiM1.LabelOf(r.Nhom) + ")" : "")));
        if (r.LsxStatus.Length > 0)
        {
            _det.Children.Add(Label("So theo LSX: " + r.LsxStatus, true, fg: r.LsxStatus == "Khớp" ? null : Warn));
            if (r.LsxStatus == "Thiếu thông tin") _det.Children.Add(Muted("Có dòng kiểm kê chưa ghi Hợp đồng/LSX nên chưa so được theo LSX."));
            foreach (var l in r.Lsx) _det.Children.Add(Muted($"{(l.Lech ? "✗" : "✓")} {l.Lsx}: kiểm kê {Q(l.KkKien)} kiện / {Kg(l.KkKg)} kg · tồn {Q(l.TonKien)} kiện / {Kg(l.TonKg)} kg"));
        }
        if (r.DKien is not null || r.DKg is not null) _det.Children.Add(Label($"Chênh: {D(r.DKien)} kiện · {D(r.DKg, true)} kg", true, fg: KiemKeCore.Lech.Contains(r.Status) ? Warn : null));
        ShowViTri(r);
        if (r.Nn is { } n)
        {
            _det.Children.Add(Label((n.Level == "xd" ? "✔ " : n.Level == "ng" ? "? " : "") + n.Label + (n.Level == "xd" ? " (xác định)" : n.Level == "ng" ? " (nghi ngờ — cần xác nhận)" : ""), true, 13.5));
            foreach (var e in n.Evidence) _det.Children.Add(Muted("• " + e));
            if (n is { Code: "sai-ma", Side: "kk", FixTo: { } to } && _edit && !Svc.Locked)
                _det.Children.Add(Btn($"Sửa mã kiểm kê thành {to}", async () => { if (await Ui.Confirm(this, $"Đổi mã {r.Ma} → {to} ở mọi dòng kiểm kê (ghi vào trang Nhập liệu nguồn)?", "Sửa mã", "Đổi mã")) await Act(() => Svc.FixMa(new[] { (r.Key, to) }), "Đã sửa mã"); }, primary: true));
            if (n.PartnerMa is { } pm) _det.Children.Add(Btn("Xem mã " + pm, () => { _q.Text = ""; SetFlt("ALL"); var i = _aRows.FindIndex(x => x.Ma == pm); if (i >= 0) { _ag.Select(i, 0); ShowDetail(_aRows[i]); } }));
            if (n.Sug.Count > 0) _det.Children.Add(Muted("Mã gần giống: " + string.Join(", ", n.Sug.Select(s => $"{s.Ma} (khác {s.Dist} ký tự)"))));
        }
        foreach (var note in r.Notes) _det.Children.Add(Label("⚠ " + note, fg: Warn, size: 12));
        var lines = Svc.Lines.Where(l => l.Key == r.Key).ToList();
        if (lines.Count > 0)
        {
            _det.Children.Add(Label("Dòng kiểm kê", true, 13.5));
            foreach (var l in lines.Take(40)) _det.Children.Add(Muted($"{l.Page} · dòng {l.Row}" + (l.Vt.Length > 0 ? " · " + l.Vt : "") + (l.Lo.Length > 0 ? " · lô " + l.Lo : "") + (l.Hd.Length > 0 ? " · HĐ " + l.Hd : "") + $" · {Q(l.Kien)} kiện · {Kg(l.Kg)} kg"));
            if (lines.Count > 40) _det.Children.Add(Muted($"… và {lines.Count - 40} dòng nữa"));
        }
        var hd = DrillHd(r.Key, Svc.Lines, Svc.Stock);
        if (hd.Count > 1)
        {
            _det.Children.Add(Label("Theo hợp đồng (kiểm kê ↔ tồn)", true, 13.5));
            foreach (var h in hd) _det.Children.Add(Label($"{h.Hd}: {Q(h.Kk)} ↔ {Q(h.Ton)} kiện" + (Math.Abs(h.D) > 1e-9 ? $" (chênh {D(h.D)})" : ""), size: 12, fg: Math.Abs(h.D) > 1e-9 ? Warn : null));
        }
    }
    /// <summary>1.130 (người dùng duyệt "Chỉ ra lệch ở vị trí nào"): mã đang xem ở từng ô vị trí — sổ (Tồn theo vị trí) · đếm · chênh,
    /// nghi để nhầm chỗ (ô thiếu đúng bằng ô thừa); bấm vị trí có dòng kiểm kê → mở đúng dòng ở Nhập liệu.</summary>
    private void ShowViTri(Row r)
    {
        var list = KiemKeCore.ViTriCuaMa(Svc.Vt, r.Ma);
        if (list.Count == 0) return;
        var lech = list.Count(x => x.Lech); var chua = list.Where(x => x.ChuaDem).ToList();
        _det.Children.Add(Label(lech > 0 ? $"Lệch ở {lech} vị trí (sổ theo vị trí ↔ đếm)" : list.Count > chua.Count ? "Theo vị trí: các ô đã đếm đều khớp" : "Theo vị trí: chưa đếm ô nào có mã này", true, 13.5, fg: lech > 0 ? Warn : null));
        foreach (var (t, h, k) in KiemKeCore.NhamCho(list))
            _det.Children.Add(Label($"⇄ Nghi để nhầm chỗ: thiếu {Q(k)} kiện ở {t.Code}, thừa {Q(k)} kiện ở {h.Code}", size: 12, fg: Warn));
        foreach (var x in list.Where(x => !x.ChuaDem).Take(30))
        {
            var text = $"{x.Code} · sổ {Q(x.Exp)} · đếm {Q(x.Cnt)}" + (x.Lech ? (x.Diff < 0 ? $" · thiếu {Q(-x.Diff)}" : $" · thừa {Q(x.Diff)}") : " · khớp")
                + (x.Lines.Count == 0 ? " (chưa có dòng kiểm kê)" : "");
            var line = x.Lines.FirstOrDefault();
            if (line is null || !App.Services.Session.Can("m6")) { _det.Children.Add(Label(text, size: 12, fg: x.Lech ? Warn : null)); continue; }
            var b = new Button { Content = text + " ↗", Classes = { "ghost" }, Padding = new Thickness(4, 1), FontSize = 12, HorizontalAlignment = HorizontalAlignment.Left };
            if (x.Lech) b.Foreground = Warn;
            ToolTip.SetTip(b, $"Mở Nhập liệu › {line.Page}, dòng {line.Row}");
            b.Click += (_, _) => OpenEntry(line.PageId, Math.Max(0, line.Row - 1));
            _det.Children.Add(b);
        }
        if (list.Count - chua.Count > 30) _det.Children.Add(Muted($"… và {list.Count - chua.Count - 30} vị trí nữa"));
        if (chua.Count > 0)
            _det.Children.Add(Muted($"Chưa đếm {chua.Count} ô có mã này theo sổ ({Q(chua.Sum(x => x.Exp))} kiện): " + string.Join(", ", chua.Take(12).Select(x => x.Code)) + (chua.Count > 12 ? "…" : "")));
    }

    private async Task FixAll()
    {
        var list = Svc.T.Rows.Where(r => r.Nn is { Code: "sai-ma", Side: "kk", Strong: true, FixTo: not null }).Select(r => (r.Key, To: r.Nn!.FixTo!, r.Ma)).ToList();
        if (list.Count == 0) return;
        var msg = $"Đổi mã kiểm kê theo mã An An cho {list.Count} mã?\n\n" + string.Join("\n", list.Take(8).Select(x => x.Ma + " → " + x.To)) + (list.Count > 8 ? $"\n… và {list.Count - 8} mã nữa" : "")
            + "\n\nMỗi cặp chỉ khác 1–2 ký tự và cùng số kg. Mã được sửa thẳng trong trang Nhập liệu nguồn (ghi nhật ký).";
        if (!await Ui.Confirm(this, msg, "Sửa mã gõ sai", $"Đổi {list.Count} mã")) return;
        await Act(() => Svc.FixMa(list.Select(x => (x.Key, x.To))), $"Đã sửa {list.Count} mã");
    }

    // =====================================================================================
    // Tab Đối chiếu kế toán
    // =====================================================================================

    private static readonly GridColumn[] KtCols = { new("ma", "Mã hàng", 235), new("ten", "Tên hàng", 180), new("tl", "Trọng lượng", 85, "number"), new("sl", "Số lượng", 80, "number"), new("net", "Net (kg)", 95, "number") };
    private Control BuildKt()
    {
        var rh = new WrapPanel { ItemSpacing = 8, Margin = new Thickness(0, 0, 0, 6) };
        rh.Children.Add(TonNgayBox());
        rh.Children.Add(_ktOnlyLech);
        _ktOnlyLech.IsCheckedChanged += (_, _) => { if (!_loading) RenderKtResult(); };
        var right = new DockPanel(); DockPanel.SetDock(rh, Dock.Top); right.Children.Add(rh); right.Children.Add(Framed(_krg));
        // 1.256: bảng số kế toán (dán / nạp) chuyển sang tab Nguồn dữ liệu › Kế toán; ở đây chỉ còn kết quả đối chiếu
        rh.Children.Add(Btn("Nguồn: Kế toán ›", () => { _nSrc = KiemKeService.NguonKt; Ui.MoTab(_tabs, TNguon); }));
        rh.Children.Add(Btn("Nguồn: Tồn kho gửi ›", () => { _nSrc = KiemKeService.NguonGui; Ui.MoTab(_tabs, TNguon); }));
        _ktHead = Framed(_kg);   // nguồn Kế toán ở tab Nguồn dữ liệu hiện bảng này
        return new Border { Margin = new Thickness(0, 8, 0, 0), Child = right };
    }
    private void RenderKt()
    {
        if (!_ktDirty)
        {
            _loading = true;
            _km.Load(KtCols, Svc.KtRows.Select(r => new[] { r.Ma, r.Ten, r.Tl, r.Sl, r.Net }));
            _km.ReadOnly = !_edit || Svc.Locked;
            _loading = false;
            _kg.Refresh();
        }
        KtInfo(); RenderKtResult();
    }
    private void KtInfo()
    {
        var k = Svc.Kt;
        _ktInfo.Text = (Svc.KtRows.Count == 0 ? "Chưa có số kế toán." : $"Đã lưu {k.N:#,0} dòng / {k.Map.Count:#,0} mã · {Svc.KtInfo}"
            + (k.KhongMa + k.ThieuNet + k.SoLoi > 0 ? $" · ⚠ {k.KhongMa} dòng thiếu mã, {k.ThieuNet} dòng thiếu Net, {k.SoLoi} số lỗi" : ""))
            + (_ktDirty ? " — có thay đổi chưa lưu" : "");
        _ktInfo.Foreground = _ktDirty ? Warn : null;
    }
    private List<KtRow> KtFromGrid() => _km.Snapshot().Select(r => new KtRow(At(r, 0), At(r, 1), At(r, 2), At(r, 3), At(r, 4))).Where(r => (r.Ma + r.Tl + r.Sl + r.Net).Trim().Length > 0).ToList();
    private static string At(string[] r, int i) => i < r.Length ? r[i] ?? "" : "";
    private async Task KtSave() { var kt = KtFromGrid(); if (await Act(() => Svc.SaveKeToan(kt, "Dán / gõ tay"), "Đã lưu số kế toán")) { _ktDirty = false; RenderKt(); } }
    private async Task KtFile(string? known = null)
    {
        var path = known ?? await Ui.OpenFile(this, "Chọn file Excel kế toán", "xlsx", "Excel");
        if (path is null) return;
        List<KtRow> rows;
        try { rows = Svc.ReadKeToan(path); }
        catch (KhoLanh.Core.TonKho.CotThieuException ct)
        {
            await Ui.Message(this, ct.Message, "Không đọc được file");
            if (await CotNapBox.Ask(Ui.Owner(this)!, "Nhận cột cho file kế toán", KiemKeService.Db, ct.Headers, KiemKeService.BatBuocKeToan)) await KtFile(path);
            return;
        }
        catch (Exception e) { await Ui.Message(this, e is BusinessException ? e.Message : Ui.Describe(e), "Không đọc được file"); return; }
        if (await Act(() => Svc.SaveKeToan(rows, "File " + Path.GetFileName(path)), $"Đã nạp {rows.Count} dòng kế toán")) { _ktDirty = false; RenderKt(); KhoLanh.Core.NapGoc.NapGocService.Luu(path, KiemKeService.Db, "Kiểm kê · file kế toán", KiemKeService.PermKey); }
    }
    private void RenderKtResult()
    {
        _kRows = Svc.T.Rows.Where(r => Svc.T.HasKT && (r.KtStatus.Length > 0 || r.KtKg is not null)).Where(r => _ktOnlyLech.IsChecked != true || r.KtStatus is "Lệch" or "Chưa tính được")
            .OrderByDescending(r => Math.Abs(r.TongKt ?? r.ChotKg ?? 0)).ThenBy(r => r.Ma, StringComparer.Ordinal).ToList();
        _krm.Load(new[] { new GridColumn("ma", "Mã hàng", 235), new GridColumn("ten", "Tên hàng", 200), new GridColumn("kk", "Kiểm kê (kg)", 95, "number"), new GridColumn("gui", "Kho gửi (kg)", 95, "number"), new GridColumn("tong", "Tổng (kg)", 95, "number"), new GridColumn("kt", "Kế toán (kg)", 95, "number"), new GridColumn("d", "Tổng − KT (kg)", 95, "number"), new GridColumn("st", "Kết quả", 95), new GridColumn("gc", "Ghi chú", 200) },
            _kRows.Select(r => new[] { r.Ma, r.Ten, Kg(r.ChotKg), Kg(r.GuiKg), Kg(r.TongKg), Kg(r.KtKg), D(r.TongKt, true), r.KtStatus, string.Join("; ", r.Notes.Where(n => n.Contains("Kế toán"))) }));
        _krg.Refresh();
    }
    private IBrush? KBg(int r, int c) => r >= 0 && r < _kRows.Count && c == 7 ? (_kRows[r].KtStatus == "Khớp" ? OkBg : _kRows[r].KtStatus == "Lệch" ? BadBg : WarnBg) : null;

    // =====================================================================================
    // Tab Chốt kỳ
    // =====================================================================================

    private Control BuildChot()
    {
        var left = new StackPanel { Spacing = 8, Margin = new Thickness(0, 8, 12, 0) };
        left.Children.Add(Label("Kiểm tra trước khi chốt", true, 14));
        left.Children.Add(TonNgayBox());
        left.Children.Add(_ready);
        var b = new WrapPanel { ItemSpacing = 6, LineSpacing = 6 };
        if (_edit) { b.Children.Add(_bChot); if (App.Services.Session.CanXoaHet) b.Children.Add(_bMo); }
        left.Children.Add(b);
        left.Children.Add(Muted("Chốt lưu lại bảng đối chiếu hiện tại (số kiểm kê, tồn, kế toán theo mã) thành một bản có số phiên bản, kèm lý do. Chốt lấy số theo «Tồn đến ngày» đang chọn (ghi trong lịch sử). Khi đã chốt, không đổi được ngày tồn, số kế toán và nguồn tồn cho tới khi hủy chốt (cũng phải ghi lý do)."));
        var right = new DockPanel();
        var rh = new StackPanel { Margin = new Thickness(0, 8, 0, 6) }; rh.Children.Add(Label("Lịch sử chốt", true, 14));
        DockPanel.SetDock(rh, Dock.Top); right.Children.Add(rh);
        var g = new Grid { RowDefinitions = new RowDefinitions("200,Auto,*") };
        g.Children.Add(Framed(_hg));
        _banInfo.Margin = new Thickness(0, 8, 0, 4); Grid.SetRow(_banInfo, 1); g.Children.Add(_banInfo);
        var bg = Framed(new SheetGrid(_bm) { SpareRows = 0 }); Grid.SetRow(bg, 2); g.Children.Add(bg);
        right.Children.Add(g);
        return Split(new ScrollViewer { Content = left }, right, "420,10,*");
    }
    private void RenderChot()
    {
        _ready.Children.Clear();
        foreach (var c in Svc.Readiness())
            _ready.Children.Add(Label((c.Ok == "ok" ? "✔ " : c.Ok == "warn" ? "⚠ " : "✖ ") + c.Text, fg: c.Ok == "ok" ? AppTheme.Brush("#2E7D32") : c.Ok == "warn" ? AppTheme.Brush("#9A6700") : Warn));
        _bChot.IsEnabled = !Svc.Locked && Svc.Lines.Count > 0; _bMo.IsEnabled = Svc.Locked;
        _hRows = Svc.Chots.OrderByDescending(c => c.At, StringComparer.Ordinal).ToList();
        _hm.Load(new[] { new GridColumn("v", "Bản", 50), new GridColumn("k", "Thao tác", 80), new GridColumn("at", "Lúc", 125), new GridColumn("by", "Người", 120), new GridColumn("n", "Số mã", 65, "number"), new GridColumn("l", "Còn lệch", 70, "number"), new GridColumn("ly", "Lý do", 320) },
            _hRows.Select(c => new[] { "v" + c.Ver, c.Kind == "chot" ? "Chốt" : "Hủy chốt", KiemKeService.AtText(c.At), c.By, c.Kind == "chot" ? c.NMa.ToString(CultureInfo.InvariantCulture) : "", c.Kind == "chot" ? c.NChenh.ToString(CultureInfo.InvariantCulture) : "", c.LyDo }));
        _hg.Refresh();
        if (_hRows.Count > 0) _hg.Select(0, 0); else ShowBan();
    }
    private void ShowBan()
    {
        var c = _hg.Row >= 0 && _hg.Row < _hRows.Count ? _hRows[_hg.Row] : null;
        if (c is null) { _banInfo.Text = "Chưa có bản chốt."; _bm.Load(Array.Empty<GridColumn>(), Array.Empty<string[]>()); return; }
        var rows = Svc.ChotBan(c.Ver);
        _banInfo.Text = $"Bản chốt v{c.Ver} — {rows.Count:#,0} mã";
        _bm.Load(new[] { new GridColumn("ma", "Mã hàng", 235), new GridColumn("ten", "Tên hàng", 220), new GridColumn("kk", "Kiểm kê (kiện)", 90, "number"), new GridColumn("kkg", "Kiểm kê (kg)", 95, "number"), new GridColumn("t", "Tồn (kiện)", 80, "number"), new GridColumn("tg", "Tồn (kg)", 90, "number"), new GridColumn("kt", "Kế toán (kg)", 95, "number"), new GridColumn("st", "Kết quả", 110) },
            rows.Select(r => new[] { r.Ma, r.Ten, Q(r.KkKien), Kg(r.KkKg), Q(r.TonKien), Kg(r.TonKg), Kg(r.KtKg), r.Status }));
    }
    private async Task DoChot()
    {
        var s = Svc.Summary;
        var why = await Ui.Prompt(this, (s.Open > 0 ? $"Còn {s.Open} mã lệch ({s.KgLech:#,0.00} kg) — bản chốt sẽ ghi rõ “chốt còn chênh”.\n\n" : "") + "Nhập lý do chốt:", "Chốt kỳ kiểm kê");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do chốt."); return; }
        await Act(() => Svc.DoChot(why), "Đã chốt kỳ kiểm kê");
    }
    private async Task MoChot()
    {
        var why = await Ui.Prompt(this, $"Hủy chốt bản v{Svc.CurrentChot?.Ver}? Bản chốt vẫn được giữ trong lịch sử. Nhập lý do hủy chốt:", "Hủy chốt kỳ kiểm kê");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do hủy chốt."); return; }
        await Act(() => Svc.MoChot(why), "Đã hủy chốt");
    }

    private async Task ExportReport()
    {
        var path = await Ui.SaveFile(this, "Xuất báo cáo đối chiếu kiểm kê", Ui.SafeFileName($"Doi chieu kiem ke {DateTime.Today:dd.MM.yyyy}") + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.Run(this, () => Svc.ExportReport(path))) Ui.Exported(this, path);
    }
}
