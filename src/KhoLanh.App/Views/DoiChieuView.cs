using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Platform.Storage;
using Avalonia.Threading;
using KhoLanh.App.Controls;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Services;
using static KhoLanh.Core.DoiChieu.DcxEngine;

namespace KhoLanh.App.Views;

/// <summary>
/// Module Đối chiếu hàng ngày (C#, viết lại theo M16 của app cũ — không dùng WebView2).
/// Liên kết 3 file Excel trên máy (Xuất thay thùng, Xuất rã đông = ghi thẳng; Xưởng = chỉ đọc) → so theo (Ngày, Mã)
/// → sửa số / chuyển mã giữa 2 file Kho / thêm dòng / nạp file gốc — ghi thẳng vào file Excel Kho, giữ nguyên mẫu, có sao lưu và hoàn tác.
/// </summary>
public sealed partial class DoiChieuView : UserControl, IPage, IReloadOnShow
{
    public string Title => "Đối chiếu hàng ngày";
    public string Subtitle => "So file Xuất của Kho với file Xưởng theo Ngày + Mã hàng; sửa / chuyển / thêm dòng ghi thẳng vào file Excel Kho (giữ nguyên mẫu, có sao lưu và hoàn tác).";

    private static DoiChieuService Svc => App.Services.DoiChieu;
    // 1.95: màu đậm hơn (người dùng: "tô màu khá nhạt nên khó nhận biết"); dòng tổng ngày = vàng + chữ đậm
    private static readonly IBrush EditedBg = AppTheme.Brush("#FFE08A");
    private static readonly IBrush LechBg = AppTheme.Brush("#FFD24D");
    private static readonly IBrush ChiKhoBg = AppTheme.Brush("#F7B98F");
    private static readonly IBrush ChiXuongBg = AppTheme.Brush("#A9CBEF");
    private static readonly IBrush KhopBg = AppTheme.Brush("#BFE3C8");
    private static readonly IBrush ZeroBg = AppTheme.Brush("#D6DCE3");
    private static readonly IBrush MoveBg = AppTheme.Brush("#B9D0F7");

    private readonly bool _edit;
    private bool _loading, _busy;
    private int _pid = 1;
    private readonly TextBlock _status = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private readonly DispatcherTimer _timer = new() { Interval = TimeSpan.FromSeconds(4) };

    // ---------- tab Đối chiếu
    private readonly RadioButton _p1 = new() { Content = "Xuất thay thùng", GroupName = "dcxpair", IsChecked = true }, _p2 = new() { Content = "Xuất rã đông", GroupName = "dcxpair" };
    private readonly ComboBox _day = new() { MinWidth = 150 }, _filter = new() { MinWidth = 150 };
    private readonly TextBox _q = new() { PlaceholderText = "Tìm mã / tên hàng…", Width = 200 };
    private readonly CheckBox _hideZero = new() { Content = "Ẩn dòng 0", FontSize = 12.5 };
    private readonly TextBlock _summary = new() { FontSize = 12, TextWrapping = TextWrapping.NoWrap, TextTrimming = TextTrimming.CharacterEllipsis, Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _note = new() { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
    private readonly GridModel _gm = new();
    private readonly SheetGrid _grid;
    private List<Item?> _rowItem = new();              // dòng lưới → mục (null = dòng tổng ngày)
    private List<Day?> _rowDay = new();
    private List<string[]> _snap = new();
    private static readonly string[] Cols = { "ngay", "ma", "ten", "ksl", "knet", "xsl", "xnet", "dsl", "dnet", "tt", "gc" };
    private static readonly (string Key, string Text)[] Filters =
    {
        ("can", "Cần xem (chưa khớp)"), ("all", "Tất cả"), ("lech", "Lệch"), ("chi_kho", "Chỉ có ở Kho"), ("chi_xuong", "Chỉ có ở Xưởng"), ("xk", "Xuất kiểm"), ("zero", "Ghi 0"), ("khop", "Khớp"),
    };

    // ---------- tab Liên kết file
    private readonly StackPanel _linkPanel = new() { Spacing = 10, Margin = new Thickness(0, 8, 0, 8) };
    // ---------- tab Lịch sử
    private readonly StackPanel _histPanel = new() { Spacing = 6, Margin = new Thickness(0, 8, 0, 8) };
    private readonly TabControl _tabs;

    public DoiChieuView()
    {
        _edit = Svc.CanEdit;
        _grid = new SheetGrid(_gm) { SpareRows = 0, Display = Disp, CellBackground = Bg, CellForeground = Fg, RowBold = r => r < _rowItem.Count && _rowItem[r] is null };
        _gm.Changed += () => { if (!_loading) OnGridChanged(); };
        _grid.SelectionChanged += ShowRowNote;
        _tabs = new TabControl
        {
            Items =
            {
                new TabItem { Header = "Đối chiếu", Content = BuildCompare() },
                new TabItem { Header = "Xuất kiểm", Content = BuildXuatKiem() },
                new TabItem { Header = "Liên kết file", Content = new ScrollViewer { Content = _linkPanel } },
                new TabItem { Header = "Lịch sử ghi file", Content = new ScrollViewer { Content = _histPanel } },
            },
        };
        var top = new DockPanel { Margin = new Thickness(0, 0, 0, 6) };
        DockPanel.SetDock(_status, Dock.Right);
        top.Children.Add(_status);
        top.Children.Add(new TextBlock
        {
            Text = _edit ? "Liên kết file trên máy này (lưu theo tài khoản). File Xưởng chỉ đọc; sửa ở bảng ghi thẳng vào file Excel Kho — mỗi ngày sao lưu 1 bản, giữ 7 ngày."
                         : "Chỉ xem: tài khoản không có quyền ghi vào file Excel Kho (vẫn liên kết, so và sửa tay số Xưởng để đối chiếu được).",
            Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        });
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top);
        root.Children.Add(top);
        root.Children.Add(_tabs);
        Content = root;
        _timer.Tick += (_, _) => AutoSync();
        AttachedToVisualTree += async (_, _) => { if (!Ui.SkipReload(this)) await LoadAsync(); _timer.Start(); };   // 1.136: quay lại trang dữ liệu chưa đổi → không đọc lại
        DetachedFromVisualTree += (_, _) => _timer.Stop();
    }

    private static Button Btn(string text, Action click, bool primary = false, bool danger = false, string? tip = null)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 2), FontSize = 12.5 };
        if (primary) b.Classes.Add("primary");
        if (danger) b.Classes.Add("danger");
        if (tip is not null) ToolTip.SetTip(b, tip);
        b.Click += (_, _) => click();
        return b;
    }
    /// <summary>Nút sổ xuống gọn: mục "-" = vạch ngăn, mục nguy hiểm chữ đỏ.</summary>
    private static Button Menu(string text, (string Text, Func<Task>? Run, bool Danger)[] items)
    {
        var b = new Button { Content = text + " ▾", Padding = new Thickness(10, 2), FontSize = 12.5 };
        var fl = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        foreach (var (t, run, danger) in items)
        {
            if (t == "-") { fl.Items.Add(new Separator()); continue; }
            var mi = new MenuItem { Header = t, FontSize = 12.5 };
            if (danger) mi.Foreground = AppTheme.Brush("#B42318");
            var r = run; mi.Click += async (_, _) => { if (r is not null) await r(); };
            fl.Items.Add(mi);
        }
        b.Flyout = fl;
        return b;
    }
    private static TextBlock Label(string t, bool bold = false, double size = 12.5) => new() { Text = t, FontSize = size, FontWeight = bold ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap };
    private static string N(double? d) => d is null ? "" : d.Value.ToString("#,0.###", Ui.Vi);
    private static string Kg(double? d) => d is null ? "" : d.Value.ToString("#,0.00", Ui.Vi);
    private static string SgnN(double d) => d == 0 ? "0" : (d > 0 ? "+" : "") + d.ToString("#,0.###", Ui.Vi);
    private static string SgnKg(double d) => Math.Abs(d) < 0.005 ? "0,00" : (d > 0 ? "+" : "") + d.ToString("#,0.00", Ui.Vi);
    private static string Inv(double? d) => d is null ? "" : Math.Round(d.Value, 6).ToString(CultureInfo.InvariantCulture);

    private async Task LoadAsync()
    {
        _status.Text = "Đang đọc các file đã liên kết…";
        _busy = true;
        try { await Task.Run(Svc.Load); }
        catch (Exception ex) { _status.Text = ""; await Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex)); }
        finally { _busy = false; }
        _status.Text = "";
        _loading = true; _hideZero.IsChecked = Svc.St.HideZero; _loading = false;
        RenderAll();
        if (Svc.St.Links.Count == 0) _tabs.SelectedIndex = 2;   // tab Liên kết file
        await AskNeeds();
    }

    private void RenderAll() { RenderCompare(); RenderLinks(); RenderHistory(); XkRender(); }

    /// <summary>File Excel đã đổi bên ngoài (Excel vừa lưu) → tự đọc lại.</summary>
    private void AutoSync()
    {
        if (_busy || !Svc.Loaded || Svc.St.Links.Count == 0) return;
        try
        {
            var ch = Svc.SyncLinks();
            if (ch.Count == 0) return;
            _status.Text = "Đã đọc lại file vừa thay đổi: " + string.Join(", ", ch.Select(DoiChieuService.SlotLabel)) + " (" + DateTime.Now.ToString("HH:mm:ss") + ")";
            RenderAll();
        }
        catch { /* thử lại lần sau */ }
    }

    /// <summary>Chạy thao tác (có thể ghi file) → vẽ lại.</summary>
    private async Task<bool> Act(Func<string?> a)
    {
        _busy = true;
        try
        {
            string? msg = null;
            await Task.Run(() => msg = a());
            if (!string.IsNullOrEmpty(msg)) _status.Text = msg;
            return true;
        }
        catch (DoiChieuService.CommitException e) { await Ui.Message(this, e.Message, e.Code == "LOCKED" ? "File đang mở" : "Chưa ghi được"); }
        catch (BusinessException e) { await Ui.Message(this, e.Message, "Không thực hiện được"); }
        catch (Exception e) { await Ui.Message(this, Ui.Describe(e), "Lỗi"); }
        finally { _busy = false; RenderAll(); }
        return false;
    }

    // =====================================================================================
    // Tab Đối chiếu
    // =====================================================================================

    private Control BuildCompare()
    {
        var bar = new ToolRow { Margin = new Thickness(0, 8, 0, 6) };
        bar.Children.Add(_p1); bar.Children.Add(_p2);
        _p1.IsCheckedChanged += (_, _) => { if (_p1.IsChecked == true && _pid != 1) { _pid = 1; RenderCompare(); } };
        _p2.IsCheckedChanged += (_, _) => { if (_p2.IsChecked == true && _pid != 2) { _pid = 2; RenderCompare(); } };
        bar.Children.Add(new Border { Width = 8 });
        bar.Children.Add(Label("Ngày:")); bar.Children.Add(_day);
        bar.Children.Add(Label("Hiện:")); bar.Children.Add(_filter);
        _filter.ItemsSource = Filters.Select(f => f.Text).ToList(); _filter.SelectedIndex = 0;
        bar.Children.Add(_q); bar.Children.Add(_hideZero);
        _day.SelectionChanged += (_, _) => { if (!_loading) RenderGrid(); };
        _filter.SelectionChanged += (_, _) => { if (!_loading) RenderGrid(); };
        _q.TextChanged += (_, _) => { if (!_loading) RenderGrid(); };
        _hideZero.IsCheckedChanged += (_, _) => { if (_loading) return; Svc.St.HideZero = _hideZero.IsChecked == true; try { Svc.Persist(); } catch { } RenderGrid(); };

        // 1.372: 1 hàng nút gọn — lọc bên trái; bên phải: «Sửa file Kho ▾», «⋯ ▾», nút chính
        bar.Children.Add(ToolRow.Gap());
        if (_edit)
        {
            bar.Children.Add(Menu("✎ Sửa file Kho", new (string, Func<Task>?, bool)[]
            {
                ("＋ Thêm dòng vào file Kho…", AddRow, false), ("✎ Sửa mã / ngày…", Retag, false), ("🔠 Thêm cột Size…", AddSizeCol, false),
                ("Cập nhật tên hàng…", UpdateNames, false), ("-", null, false), ("🗑 Xóa khỏi file Kho", DeleteSelected, true),
            }));
        }
        var more = new List<(string, Func<Task>?, bool)>();
        if (_edit) more.Add(("↶ Hoàn tác lần ghi cuối", UndoLast, false));
        more.Add(("⟳ Đọc lại file", async () => { await Act(() => { Svc.SyncLinks(true); return "Đã đọc lại các file đã liên kết."; }); }, false));
        if (Svc.CanExport) more.Add(("Xuất Excel kết quả…", Export, false));
        bar.Children.Add(Menu("⋯", more.ToArray()));
        if (_edit)
            bar.Children.Add(Btn("⇄ Chuyển sang file kia", async () => await MoveSelected(), primary: true,
                tip: "Chuyển số lượng Kho của các dòng đã tích (hoặc bôi đen) sang file Kho còn lại (dòng có gợi ý “⇄” chuyển đúng số gợi ý)."));

        var hint = new TextBlock
        {
            Text = "Sửa thẳng ô SL Kho (ghi vào file Excel Kho) hoặc SL / Net Xưởng (sửa tay chỉ để đối chiếu, ô vàng — file Xưởng không bị đụng). Dán nhiều ô một lúc như Excel. Chọn dòng để xem ghi chú bên dưới.",
            Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 6),
        };
        var head = new StackPanel();
        head.Children.Add(bar); head.Children.Add(_summary); head.Children.Add(hint);
        var dock = new DockPanel();
        DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(_note, Dock.Bottom);
        dock.Children.Add(head); dock.Children.Add(_note);
        dock.Children.Add(new Border { BorderBrush = AppTheme.Brush("#D0D7E2"), BorderThickness = new Thickness(1), Child = _grid });
        return dock;
    }

    private DoiChieuService.Pair P => Svc.PairOf(_pid);
    private readonly StackPanel _colsBar = new() { Spacing = 4, Margin = new Thickness(0, 0, 0, 6) };

    // ---- 1.362: cột đã nhận (Kho / Xưởng) + đề xuất khi file đổi tên cột + Sửa cột
    private static string FieldName(string f) => DcxEngine.Label.GetValueOrDefault(f, f);
    private static Border Pill(string text, string kind, string? tip = null)
    {
        var b = new Border { Classes = { "pill", kind }, Child = new TextBlock { Text = text, FontSize = 12 } };
        if (tip is not null) ToolTip.SetTip(b, tip);
        return b;
    }
    private void RenderColsBar()
    {
        _colsBar.Children.Clear();
        var p = P;
        foreach (var (who, side) in new[] { ("Kho", p.Kho), ("Xưởng", p.Xuong) })
        {
            if (side is null || side.Cols.Count == 0) continue;
            var row = new WrapPanel { ItemSpacing = 6, LineSpacing = 4 };
            row.Children.Add(Label($"Cột đã nhận — {who} · {side.Sheet}:", true));
            string[] show = { "ngay", "ma", "sl", "net" };
            foreach (var c in side.Cols.Where(c => show.Contains(c.Field)))
            {
                var kind = c.Level == 0 ? "ok" : c.Level == 1 ? "warn" : "bad";
                var tip = (c.Samples.Count > 0 ? "Mẫu: " + string.Join(" · ", c.Samples) + "\n" : "") + c.Check;
                row.Children.Add(Pill($"{FieldName(c.Field)} = {DcxXlsx.ColName(c.J + 1)} “{c.Name}”" + (c.Level > 0 ? " ⚠" : ""), kind, tip));
            }
            var net = side.Cols.FirstOrDefault(c => c.Field == "net");
            if (net is { Check.Length: > 0 }) row.Children.Add(Pill(net.Check, net.Level == 0 ? "ok" : net.Level == 1 ? "warn" : "bad"));
            foreach (var c in side.Cols.Where(c => c.Level > 0 && c.Field != "net")) row.Children.Add(Pill(FieldName(c.Field) + ": " + c.Check, c.Level == 1 ? "warn" : "bad"));
            var s = side;
            row.Children.Add(Btn("Sửa cột…", async () => await EditCols(s), tip: "Chọn lại cột Ngày / Mã hàng / Số lượng / Net của file này, kèm kiểm tra bằng dữ liệu thật"));
            _colsBar.Children.Add(row);
            if (side.Props.Count > 0)
            {
                var box = new StackPanel { Spacing = 4 };
                box.Children.Add(Label($"⚠ File {who} vừa đổi tên cột — app đã đoán theo dữ liệu, bạn xác nhận giúp:", true));
                foreach (var pr in side.Props)
                    box.Children.Add(Label($"• {FieldName(pr.Field)}: “{pr.OldName}” → “{pr.NewName}” (cột {DcxXlsx.ColName(pr.J + 1)}) — {pr.Reason}" + (pr.Sure ? " · chắc chắn" : " · nên xem lại")));
                var bt = new WrapPanel { ItemSpacing = 6 };
                bt.Children.Add(Btn("Đồng ý", async () => await Act(() => { Svc.ConfirmProps(s.Key); return $"Đã nhớ tên cột mới của file {who}."; }), primary: true));
                bt.Children.Add(Btn("Chọn cột khác…", async () => await EditCols(s)));
                box.Children.Add(bt);
                _colsBar.Children.Add(Card(box, "#FFF2D6"));
            }
        }
    }
    private async Task EditCols(DoiChieuService.SideData side)
    {
        var dlg = new ColsDialog(Svc, side);
        await Ui.Show(this, dlg);
        if (dlg.Reset) await Act(() => { Svc.ResetCols(side); return "Đã bỏ cột chọn tay — app tự nhận lại."; });
        else if (dlg.Map is not null) await Act(() => { Svc.SaveCols(side, dlg.Map, null); return "Đã lưu cột đã chọn (nhớ theo tên cột)."; });
    }

    private void RenderCompare()
    {
        var p = P;
        _p1.Content = "Xuất thay thùng" + Badge(Svc.P1); _p2.Content = "Xuất rã đông" + Badge(Svc.P2);
        var r = p.Result;
        if (r is null)
        {
            var why = !Svc.St.Links.ContainsKey(DoiChieuService.SlotOf(_pid)) ? $"Chưa liên kết file {DoiChieuService.KN(_pid)}."
                : p.LinkErr.Length > 0 ? p.LinkErr
                : Svc.Xuong is null ? (Svc.XErr.Length > 0 ? Svc.XErr : "Chưa liên kết file Xưởng.")
                : p.XuongSheet.Length == 0 ? $"Chưa chọn sheet Xưởng cho {DoiChieuService.KN(_pid)}." : "Chưa đọc được dữ liệu (chưa chọn đủ cột).";
            _summary.Text = why + " → mở tab “Liên kết file”.";
        }
        else
        {
            var s = r.Summary;
            _summary.Text = $"{p.Kho!.File} ↔ Xưởng “{p.XuongSheet}” · {s.NNgay} ngày ({s.NNgayLech} ngày có lệch) · {s.NMuc} mục: " +
                $"{s.NKhop} khớp · {s.NLech} lệch · {s.NChiKho} chỉ có ở Kho · {s.NChiXuong} chỉ có ở Xưởng" + (s.NZero > 0 ? $" · {s.NZero} ghi 0" : "") + (s.NXk > 0 ? $" · {s.NXk} xuất kiểm" : "") +
                $"  |  Kho {N(s.KSl)} · {Kg(s.KNet)} kg — Xưởng {N(s.XSl)} · {Kg(s.XNet)} kg — Δ {SgnN(s.DSl)} · {SgnKg(s.DNet)} kg" +
                (r.NNhanh > 0 ? $"  |  {r.NNhanh} mục BTP / NL so nhanh theo Size + kg/thùng" : "");
        }
        if (new[] { p.Kho, p.Xuong }.Any(x => x is { Props.Count: > 0 })) _summary.Text += "  ⚠ File đổi tên cột — xác nhận ở tab “Liên kết file”.";
        _loading = true;
        var keep = _day.SelectedItem as string;
        var days = new List<string> { "Toàn file" };
        if (r is not null) days.AddRange(r.Days.Select(d => Dmy(d.Ngay) + " " + DoiChieuService.Weekday(d.Ngay) + (d.Attn ? " ⚠" : "")));
        _day.ItemsSource = days;
        _day.SelectedIndex = keep is not null && days.IndexOf(keep) is var i and >= 0 ? i : 0;
        _loading = false;
        RenderGrid();
    }
    private static string Badge(DoiChieuService.Pair p) => p.Result is { } r && (r.Summary.NLech + r.Summary.NChiKho + r.Summary.NChiXuong) > 0 ? $" ({r.Summary.NLech + r.Summary.NChiKho + r.Summary.NChiXuong})" : "";

    private bool Pass(Item it)
    {
        var f = Filters[Math.Max(0, _filter.SelectedIndex)].Key;
        if (f == "can" && it.Status is "khop" or "xk") return false;   // 1.170: Xuất kiểm không cần xem
        if (f is not ("can" or "all") && it.Status != f) return false;
        if (_hideZero.IsChecked == true && (it.KSl ?? 0) == 0 && (it.XSl ?? 0) == 0 && (it.KNet ?? 0) == 0 && (it.XNet ?? 0) == 0) return false;
        var q = (_q.Text ?? "").Trim();
        if (q.Length > 0 && it.Ma.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0 && it.Ten.IndexOf(q, StringComparison.OrdinalIgnoreCase) < 0) return false;
        return true;
    }

    private void RenderGrid()
    {
        var p = P; var r = p.Result;
        var cols = new List<GridColumn>
        {
            new("ngay", "Ngày", 92) { ReadOnly = true }, new("ma", "Mã hàng", 200) { ReadOnly = true }, new("ten", "Tên hàng", 0) { ReadOnly = true },   // 1.95: ẩn cột Tên hàng (rộng 0) — giữ chỉ số cột
            new("ksl", "SL Kho", 80, "number") { ReadOnly = !_edit && !(p.Result is not null && !Svc.IsLinked(p)) }, new("knet", "Net Kho", 95, "number") { ReadOnly = Svc.IsLinked(p) },
            new("xsl", "SL Xưởng", 80, "number"), new("xnet", "Net Xưởng", 95, "number"),
            new("dsl", "Δ SL", 70, "number") { ReadOnly = true }, new("dnet", "Δ Net", 85, "number") { ReadOnly = true },
            new("tt", "Trạng thái", 115) { ReadOnly = true }, new("gc", "Ghi chú", 330) { ReadOnly = true },
        };
        var rows = new List<string[]>(); _rowItem = new(); _rowDay = new();
        if (r is not null)
        {
            var sel = _day.SelectedIndex > 0 && _day.SelectedIndex - 1 < r.Days.Count ? r.Days[_day.SelectedIndex - 1] : null;
            foreach (var d in sel is not null ? new List<Day> { sel } : r.Days)
            {
                var items = d.Items.Where(Pass).OrderBy(i => StatusRank(i.Status)).ThenBy(i => i.Ma, StringComparer.Ordinal).ToList();
                if (items.Count == 0 && sel is null) continue;
                var warn = new List<string>();
                if (d.CheckKho is { Khop: false } ck) warn.Add($"dòng tổng Kho ghi {N(ck.Sl)} · {Kg(ck.Net)} kg ≠ cộng chi tiết");
                if (d.CheckXuong is { Khop: false } cx) warn.Add($"dòng tổng Xưởng ghi {N(cx.Sl)} · {Kg(cx.Net)} kg ≠ cộng chi tiết");
                if (d.NcKho is { } nk) warn.Add($"Kho có {nk.N} dòng chưa mã ({N(nk.Sl)})");
                if (d.NcXuong is { } nx) warn.Add($"Xưởng có {nx.N} dòng chưa mã ({N(nx.Sl)})");
                var sum = $"{d.Items.Count} mục · {d.NLech} lệch · {d.NChiKho + d.NChiXuong} chỉ 1 bên" + (d.NXk > 0 ? $" · {d.NXk} xuất kiểm" : "");
                foreach (var it in items)
                {
                    var note = Svc.NoteOf(_pid, it);
                    rows.Add(new[] { Dmy(it.Ngay), it.Ma, it.TheoSize ? (it.Ten.Length > 0 ? it.Ten : it.Size) : it.Ten, Inv(it.KSl), Inv(it.KNet), Inv(it.XSl), Inv(it.XNet),
                        it.Status is "khop" or "xk" ? "" : Inv(it.DSl), it.Status is "khop" or "xk" ? "" : Inv(it.DNet), StatusText.GetValueOrDefault(it.Status, it.Status), note.Line });
                    _rowItem.Add(it); _rowDay.Add(d);
                }
                // 1.166: dòng TỔNG nằm DƯỚI khối chi tiết của ngày (như file Excel Kho / Xưởng)
                rows.Add(new[] { Dmy(d.Ngay), "TỔNG", sum,
                    Inv(d.Kho.Sl - d.XkSl), Inv(d.Kho.Net - d.XkNet), Inv(d.Xuong.Sl), Inv(d.Xuong.Net), Inv(d.DSl), Inv(d.DNet), d.CoLech ? "Có lệch" : "Khớp", sum + (warn.Count > 0 ? " · ⚠ " + string.Join(" · ", warn) : "") });
                _rowItem.Add(null); _rowDay.Add(d);
            }
        }
        _loading = true;
        _gm.ReadOnly = r is null;
        _gm.Load(cols, rows);
        _snap = _gm.Snapshot();
        _loading = false;
        _grid.Refresh();
        ShowRowNote();
    }

    private string Disp(int r, int c, string raw)
    {
        if (raw.Length == 0 || c < 3 || c > 8) return raw;
        if (!double.TryParse(raw, NumberStyles.Float, CultureInfo.InvariantCulture, out var d)) return raw;
        return c is 7 or 8 ? (c == 7 ? SgnN(d) : SgnKg(d)) : c is 4 or 6 ? Kg(d) : N(d);
    }

    private static readonly IBrush XkBg = AppTheme.Brush("#EEEBFC");
    private static readonly IBrush TotOk = AppTheme.Brush("#1E7B4A"), TotBad = AppTheme.Brush("#B42318");
    /// <summary>1.166: dòng TỔNG — số màu xanh lá, lệch (Δ, "Có lệch") màu đỏ; chữ còn lại giữ màu đen.</summary>
    private IBrush? Fg(int r, int c)
    {
        if (r >= _rowItem.Count || _rowItem[r] is not null || _rowDay[r] is not { } d) return null;
        if (c is 7 or 8) return d.CoLech ? TotBad : TotOk;
        if (c == 9) return d.CoLech ? TotBad : null;
        return c is >= 3 and <= 6 ? TotOk : null;
    }

    private IBrush? Bg(int r, int c)
    {
        if (r >= _rowItem.Count) return null;
        var it = _rowItem[r];
        if (it is null) return null;   // 1.166: dòng TỔNG không tô nền ô — chỉ đổi màu chữ số (CellFg)
        if (c is 5 or 6 && Svc.EditOf(_pid, "xuong", it.Ngay, it.Ma, c == 5 ? "sl" : "net") is not null) return EditedBg;
        if (c is 3 or 4 && Svc.EditOf(_pid, "kho", it.Ngay, it.Ma, c == 3 ? "sl" : "net") is not null) return EditedBg;
        if (c == 9) return it.Status switch { "lech" => LechBg, "chi_kho" => ChiKhoBg, "chi_xuong" => ChiXuongBg, "khop" => KhopBg, "xk" => XkBg, "zero" => ZeroBg, _ => null };
        if (c == 10 && _gm.Get(r, 10).StartsWith('⇄')) return MoveBg;
        if (c is 7 or 8 && it.Status == "lech") return LechBg;
        return null;
    }

    private void ShowRowNote()
    {
        var r = _grid.Row;
        if (r < 0 || r >= _rowItem.Count || _rowItem[r] is not { } it) { _note.Text = ""; return; }
        var n = Svc.NoteOf(_pid, it);
        var rows = new List<string>();
        if (it.KRows.Count > 0) rows.Add("Kho: dòng " + string.Join(", ", it.KRows.Take(12)));
        if (it.XRows.Count > 0) rows.Add("Xưởng: dòng " + string.Join(", ", it.XRows.Take(12)));
        _note.Text = $"{it.Ma} · {Dmy(it.Ngay)} — " + (n.Tip.Length > 0 ? n.Tip : StatusText.GetValueOrDefault(it.Status, "")) + (rows.Count > 0 ? "   (" + string.Join(" · ", rows) + ")" : "");
    }

    private List<Item> SelectedItems()
    {
        var l = new List<Item>();
        foreach (var r in _grid.PickedRows) if (r < _rowItem.Count && _rowItem[r] is { } it && !l.Contains(it)) l.Add(it);
        return l;
    }

    private async void OnGridChanged()
    {
        var now = _gm.Snapshot();
        var ops = new List<Op>(); var edits = new List<(string side, Item it, string field, double v)>(); var bad = 0;
        for (var r = 0; r < Math.Min(now.Count, _rowItem.Count); r++)
            for (var c = 0; c < now[r].Length; c++)
            {
                var before = r < _snap.Count && c < _snap[r].Length ? _snap[r][c] : "";
                if (now[r][c] == before) continue;
                var it = _rowItem[r];
                if (it is null || it.TheoSize || c is not (3 or 4 or 5 or 6)) { bad++; continue; }
                if (!Ui.TryParseNumber(now[r][c], out var v) || v < 0) { bad++; continue; }
                v = R6(v);
                var linked = Svc.IsLinked(P);
                if (c == 3 && linked)
                {
                    if (!_edit) { bad++; continue; }
                    var cur = Svc.Movable(P, it.Ngay, it.Ma);
                    if (Math.Abs(cur - v) < 1e-9) continue;
                    if (cur <= 0)
                    {
                        var lk = Svc.LookupMa(_pid, it.Ma);
                        var tl = lk.Tl ?? (it.XSl is > 0 && it.XNet is > 0 ? R6(it.XNet!.Value / it.XSl!.Value) : null);
                        ops.Add(new Op { Type = "add", Slot = _pid, Ngay = it.Ngay, Ma = it.Ma, Ten = lk.Ten.Length > 0 ? lk.Ten : it.Ten, Sl = v, Tl = tl });
                    }
                    else if (v == 0) ops.Add(new Op { Type = "delete", Slot = _pid, Ngay = it.Ngay, Ma = it.Ma });
                    else ops.Add(new Op { Type = "setsl", Slot = _pid, Ngay = it.Ngay, Ma = it.Ma, Target = v });
                }
                else if (c == 4 && linked) bad++;
                else edits.Add((c <= 4 ? "kho" : "xuong", it, c is 3 or 5 ? "sl" : "net", v));
            }
        if (ops.Count == 0 && edits.Count == 0) { RenderGrid(); if (bad > 0) _status.Text = "Ô này không sửa được (dòng tổng, cột tính sẵn, Net Kho của file đã liên kết, hoặc không phải số) — đã bỏ qua."; return; }
        if (ops.Count > 0)
        {
            var desc = ops.Count == 1 ? Describe(ops[0]) : $"Sửa số lượng {ops.Count} dòng ở {DoiChieuService.KN(_pid)}";
            if (!await Ui.Confirm(this, desc + "\n\nGhi thẳng vào file Excel " + DoiChieuService.KN(_pid) + " (đã sao lưu, hoàn tác được ở tab Lịch sử).", "Ghi vào file Excel", "Ghi"))
            { RenderGrid(); return; }
            await Act(() => Svc.ApplyOps(ops, desc).Message);
        }
        if (edits.Count > 0) await Act(() => string.Join("  ", edits.Select(e => Svc.ApplyEdit(_pid, e.side, e.it.Ngay, e.it.Ma, e.field, e.v)).Where(m => m.Length > 0)));
        if (bad > 0) _status.Text += "  (Có ô không sửa được — đã bỏ qua.)";
    }

    private static string Describe(Op o) => o.Type switch
    {
        "setsl" => $"Đổi SL {o.Ma} ngày {Dmy(o.Ngay)} ở {DoiChieuService.KN(o.Slot)} thành {N(o.Target)}",
        "delete" => $"Xóa {o.Ma} ngày {Dmy(o.Ngay)} khỏi {DoiChieuService.KN(o.Slot)}" + (o.Sl is not null ? $" ({N(o.Sl)})" : ""),
        "add" => $"Thêm {o.Ma} ngày {Dmy(o.Ngay)} vào {DoiChieuService.KN(o.Slot)}: SL {N(o.Sl)}" + (o.Tl is > 0 ? $" × {N(o.Tl)} kg" : ""),
        "move" => $"Chuyển {N(o.Sl)} {o.Ma} ngày {Dmy(o.Ngay)} từ {DoiChieuService.KN(o.From)} sang {DoiChieuService.KN(o.To)}",
        "retag" => $"Sửa {o.Ma} ngày {Dmy(o.Ngay)} ở {DoiChieuService.KN(o.Slot)} → " + string.Join(", ", new[] { o.NewMa is not null ? "mã " + o.NewMa : null, o.NewNgay is not null ? "ngày " + Dmy(o.NewNgay) : null }.Where(x => x is not null)),
        _ => o.Type,
    };

    private bool NeedLinked(out string why)
    {
        why = !Svc.IsLinked(P) ? $"Cần liên kết file Excel {DoiChieuService.KN(_pid)} (đọc được đủ cột) mới ghi được." : "";
        return why.Length == 0;
    }

    private async Task AddSizeCol()
    {
        string msg;
        try { msg = Svc.AddSizeColumn(_pid, false, true).Message; } catch (Exception e) { await Ui.Message(this, e.Message); return; }
        if (!await Ui.Confirm(this, DoiChieuService.KN(_pid) + ": " + msg + "\n\nGhi vào file Excel đã liên kết? (file gốc được sao lưu trước khi ghi; cột chỉ chứa chữ, không đổi công thức.)", "Thêm cột Size", "Ghi file")) return;
        await Act(() => Svc.AddSizeColumn(_pid, true).Message);
    }
    /// <summary>1.95: cập nhật tên hàng vào file Kho đã liên kết — xem trước các dòng khác tên, bỏ chữ x dòng không muốn đổi, rồi ghi file.</summary>
    private async Task UpdateNames()
    {
        DoiChieuService.NameReportResult pv;
        var look = XkLookup();
        try { pv = await Task.Run(() => { Svc.LoadDictionaries(); var (rep, msg) = Svc.UpdateNames(_pid, look, null, true); return new DoiChieuService.NameReportResult(rep, msg); }); }
        catch (Exception e) { await Ui.Message(this, Ui.Describe(e)); return; }
        if (pv.Report.Changes.Count == 0) { await Ui.Message(this, DoiChieuService.KN(_pid) + ": " + pv.Message, "Tên hàng đã khớp"); return; }
        var gm = new GridModel();
        gm.Load(new[]
        {
            new GridColumn("do", "Đổi (x)", 60), new GridColumn("dong", "Dòng", 60, "number") { ReadOnly = true }, new GridColumn("ma", "Mã hàng", 190) { ReadOnly = true },
            new GridColumn("cu", "Tên trong file", 330) { ReadOnly = true }, new GridColumn("moi", "Tên mới", 330) { ReadOnly = true }, new GridColumn("src", "Nguồn", 130) { ReadOnly = true },
        }, pv.Report.Changes.Select(x => new[] { "x", x.Row.ToString(), x.Ma, x.Cu.Length > 0 ? x.Cu : "(trống)", x.Moi, x.Src }));
        var grid = new SheetGrid(gm) { SpareRows = 0, Height = 360, RowChecks = false };
        var ok = new Button { Content = "Ghi vào file", Classes = { "primary" } }; var close = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = DoiChieuService.KN(_pid) + ": " + pv.Message + " Tên mới tra theo MÃ HÀNG (Danh sách mã hàng, rồi Mã hóa sản phẩm). Xóa chữ x ở cột “Đổi” của dòng không muốn đổi. File gốc được sao lưu trước khi ghi; chỉ đổi ô Tên hàng.", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
        body.Children.Add(new Border { BorderBrush = AppTheme.Brush("#D0D7E2"), BorderThickness = new Thickness(1), Child = grid });
        body.Children.Add(Ui.Buttons(close, ok));
        var w = Ui.Dialog("Cập nhật tên hàng — file " + DoiChieuService.KN(_pid), body, 1180); var apply = false;
        ok.Click += (_, _) => { apply = true; w.Close(); }; close.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (!apply) return;
        var pick = Enumerable.Range(0, gm.RowCount).Where(i => gm.Get(i, 0).Trim().Length > 0).Select(i => pv.Report.Changes[i].Row).ToHashSet();
        if (pick.Count == 0) { _status.Text = "Chưa chọn dòng nào."; return; }
        await Act(() => Svc.UpdateNames(_pid, look, pick, false).Message);
    }

    private async Task MoveSelected()
    {
        var items = SelectedItems().Where(i => !i.TheoSize && Svc.Movable(P, i.Ngay, i.Ma) > 0).ToList();
        if (items.Count == 0) { await Ui.Message(this, "Tích ô đầu dòng (hoặc bôi đen) các dòng có số lượng ở file Kho đang xem rồi bấm lại."); return; }
        var to = DoiChieuService.OtherId(_pid);
        if (!Svc.IsLinked(P) || !Svc.IsLinked(Svc.PairOf(to))) { await Ui.Message(this, "Cần liên kết đủ 2 file Kho (Xuất thay thùng và Xuất rã đông) mới chuyển được."); return; }
        var ops = items.Select(it =>
        {
            var vt = Svc.ViTri(_pid, it);
            var sl = vt is { Kind: "chuyen" } && vt.To == to && vt.Qty > 0 ? vt.Qty : Svc.Movable(P, it.Ngay, it.Ma);
            return new Op { Type = "move", From = _pid, To = to, Ngay = it.Ngay, Ma = it.Ma, Sl = sl };
        }).ToList();
        var txt = string.Join("\n", ops.Take(15).Select(Describe)) + (ops.Count > 15 ? $"\n… và {ops.Count - 15} dòng nữa" : "");
        if (!await Ui.Confirm(this, txt + "\n\nGhi vào cả 2 file Excel (ghi cả hai hoặc không file nào).", "Chuyển mã", "Chuyển")) return;
        await Act(() => Svc.ApplyOps(ops, ops.Count == 1 ? Describe(ops[0]) : $"Chuyển {ops.Count} mã từ {DoiChieuService.KN(_pid)} sang {DoiChieuService.KN(to)}").Message);
    }

    private async Task DeleteSelected()
    {
        if (!NeedLinked(out var why)) { await Ui.Message(this, why); return; }
        var items = SelectedItems().Where(i => !i.TheoSize && Svc.Movable(P, i.Ngay, i.Ma) > 0).ToList();
        if (items.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) các dòng có số lượng ở file Kho rồi bấm lại."); return; }
        var ops = items.Select(i => new Op { Type = "delete", Slot = _pid, Ngay = i.Ngay, Ma = i.Ma }).ToList();
        if (!await Ui.Confirm(this, string.Join("\n", ops.Take(15).Select(Describe)) + "\n\nXóa các dòng này khỏi file Excel " + DoiChieuService.KN(_pid) + "? (Hoàn tác được.)", "Xóa khỏi file Kho", "Xóa")) return;
        await Act(() => Svc.ApplyOps(ops, ops.Count == 1 ? Describe(ops[0]) : $"Xóa {ops.Count} mã khỏi {DoiChieuService.KN(_pid)}").Message);
    }

    private async Task Retag()
    {
        if (!NeedLinked(out var why)) { await Ui.Message(this, why); return; }
        var it = SelectedItems().FirstOrDefault(i => !i.TheoSize && Svc.Movable(P, i.Ngay, i.Ma) > 0);
        if (it is null) { await Ui.Message(this, "Chọn 1 dòng có số lượng ở file Kho (mã sai / ngày sai) rồi bấm lại."); return; }
        var guess = it.GoiY is { Count: > 0 } ? it.GoiY[0].Ma : it.Ma;
        var ma = await Ui.Prompt(this, $"Mã đúng cho {it.Ma} (ngày {Dmy(it.Ngay)}, SL {N(Svc.Movable(P, it.Ngay, it.Ma))}):", "Sửa mã / ngày", guess);
        if (ma is null) return;
        var ngayTxt = await Ui.Prompt(this, "Ngày đúng (dd/mm/yyyy):", "Sửa mã / ngày", Dmy(it.Ngay));
        if (ngayTxt is null) return;
        var ngay = ParseDate(ngayTxt.Trim());
        if (ngay is null) { await Ui.Message(this, $"“{ngayTxt}” không phải ngày hợp lệ."); return; }
        var newMa = NormMa(ma) == it.Ma ? null : ma.Trim();
        var newNgay = ngay == it.Ngay ? null : ngay;
        if (newMa is null && newNgay is null) return;
        var op = new Op { Type = "retag", Slot = _pid, Ngay = it.Ngay, Ma = it.Ma, NewMa = newMa, NewNgay = newNgay };
        await Act(() => Svc.ApplyOps(new() { op }, Describe(op)).Message);
    }

    private async Task AddRow()
    {
        if (!NeedLinked(out var why)) { await Ui.Message(this, why); return; }
        var src = SelectedItems().FirstOrDefault();
        var dlg = new AddRowDialog(_pid, src);
        await Ui.Show(this, dlg);
        if (dlg.Result is not { } op) return;
        await Act(() => Svc.ApplyOps(new() { op }, Describe(op)).Message);
    }

    private async Task UndoLast()
    {
        var e = Svc.St.Log.LastOrDefault();
        if (e is null) { await Ui.Message(this, "Chưa có lần ghi file nào để hoàn tác."); return; }
        if (!await Ui.Confirm(this, $"Hoàn tác: {e.Desc}\n({e.At} · {e.By})", "Hoàn tác", "Hoàn tác")) return;
        await Act(() => Svc.UndoLog(e.Id).Message);
    }

    private async Task Export()
    {
        var path = await Ui.SaveFile(this, "Xuất Excel kết quả đối chiếu", $"Doi chieu hang ngay {DateTime.Now:yyyy-MM-dd}.xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Act(() => { Svc.Export(path, new[] { 1, 2 }); return "Đã xuất " + Path.GetFileName(path); })) Ui.Exported(this, path);
    }

    // =====================================================================================
    // Tab Liên kết file
    // =====================================================================================

    private void RenderLinks()
    {
        _linkPanel.Children.Clear();
        if (_edit)            // 1.466: việc làm thường xuyên nhất ở tab này → đặt đầu trang
        {
            var g = new StackPanel { Spacing = 6 };
            g.Children.Add(Label("Nạp file gốc của phần mềm kho", true, 13.5));
            g.Children.Add(Label("Mọi cách nạp đều xem trước từng ngày × từng loại rồi mới ghi; loại không có trong file thì giữ nguyên, không bị xóa."));
            g.Children.Add(new WrapPanel
            {
                ItemSpacing = 6,
                Children =
                {
                    Btn("Nạp file gốc (có các loại)…", async () => await LoadGoc(0), primary: true),
                    Btn("Nạp riêng Xuất thay bao bì…", async () => await LoadGoc(1)),
                    Btn("Nạp riêng Xuất xả…", async () => await LoadGoc(2)),
                    Btn("Nạp riêng Xuất kiểm…", async () => await LoadKiem(), tip: "Lấy các dòng «Xuất kiểm hàng» của file gốc, gộp theo Ngày + Mã hàng rồi ghi vào file Excel Xuất kiểm đã liên kết"),
                },
            });
            g.Children.Add(Label("• «Nạp riêng»: file chỉ cần Ngày · Mã hàng · Số lượng · Net (không cần cột Loại chứng từ), chỉ ghi vào 1 file Excel.\n• «Nạp file gốc»: app tách theo cột Loại chứng từ (“Xuất thay bao bì” / “Xuất xả”; có liên kết file Xuất kiểm thì thêm “Xuất kiểm hàng”)."));
            _linkPanel.Children.Add(Card(g));
        }
        if (Svc.Needs.Count > 0)
        {
            var warn = new StackPanel { Spacing = 4 };
            warn.Children.Add(Label("⚠ Có file chưa nhận ra cột — chọn cột để app đọc được:", true));
            foreach (var n in Svc.Needs.ToList())
            {
                var row = new WrapPanel { ItemSpacing = 6 };
                row.Children.Add(Label("• " + n.Label + ": " + n.Map.Reason));
                row.Children.Add(Btn("Chọn cột…", async () => await AskNeed(n), primary: true));
                warn.Children.Add(row);
            }
            _linkPanel.Children.Add(Card(warn, "#FFF4E5"));
        }
        foreach (var slot in DoiChieuService.Slots) _linkPanel.Children.Add(LinkCard(slot));

        RenderColsBar();      // 1.371: «Cột đã nhận» + «Sửa cột…» nằm ở tab này
        if (_colsBar.Children.Count > 0)
        {
            var cc = new StackPanel { Spacing = 6 };
            cc.Children.Add(Label("Cột đã nhận (file đang xem ở tab Đối chiếu)", true, 13.5));
            cc.Children.Add(Label("Cột không có tiêu đề (vd cột E của file Xưởng) vẫn chọn được ở «Sửa cột…» — app nhớ theo chữ cái cột."));
            _colsBar.Margin = new Thickness(0);
            (_colsBar.Parent as Panel)?.Children.Remove(_colsBar);
            cc.Children.Add(_colsBar);
            _linkPanel.Children.Add(Card(cc));
        }

        var bk = new StackPanel { Spacing = 6 };
        bk.Children.Add(Label("Sao lưu trước khi ghi", true, 13.5));
        bk.Children.Add(Label($"Mỗi ngày, lần ghi đầu tiên vào mỗi file Kho được sao lưu 1 bản (giữ {DoiChieuService.KeepDays} ngày) tại: {Svc.BackupDir}"));
        var bb = new WrapPanel { ItemSpacing = 6 };
        bb.Children.Add(Btn("Mở thư mục sao lưu", () => { try { Directory.CreateDirectory(Svc.BackupDir); } catch { } Ui.OpenExternal(Svc.BackupDir); }));
        bb.Children.Add(Btn("Đổi thư mục…", async () =>
        {
            var top = TopLevel.GetTopLevel(this); if (top is null) return;
            var f = await top.StorageProvider.OpenFolderPickerAsync(new FolderPickerOpenOptions { Title = "Chọn thư mục sao lưu", AllowMultiple = false });
            var p = f.Count > 0 ? f[0].TryGetLocalPath() : null;
            if (p is not null) await Act(() => { Svc.SetBackupDir(p); return "Đã đổi thư mục sao lưu."; });
        }));
        bk.Children.Add(bb);
        _linkPanel.Children.Add(Card(bk));

        if (Svc.St.Links.Count > 0)
            _linkPanel.Children.Add(new WrapPanel
            {
                Children =
                {
                    Btn("Ngắt liên kết tất cả", async () =>
                    {
                        if (!await Ui.Confirm(this, "Ngắt liên kết tất cả các file, bỏ cột đã chọn, số sửa tay và lịch sử ghi file trên máy này? (Các file Excel KHÔNG bị xóa.)", "Ngắt liên kết", "Ngắt")) return;
                        await Act(() => { Svc.UnlinkAll(); return "Đã ngắt liên kết tất cả."; });
                    }, danger: true),
                },
            });
    }

    private static Border Card(Control child, string bg = "#FFFFFF") => new()
    {
        Background = AppTheme.Brush(bg), BorderBrush = AppTheme.Brush("#D0D7E2"), BorderThickness = new Thickness(1),
        CornerRadius = new CornerRadius(6), Padding = new Thickness(14, 10), Child = child,
    };

    private Control LinkCard(string slot)
    {
        var st = new StackPanel { Spacing = 6 };
        var lk = Svc.LinkOf(slot);
        st.Children.Add(Label(DoiChieuService.SlotLabel(slot) + (slot == "xuong" ? "  (chỉ đọc)" : "  (app ghi thẳng vào file này)"), true, 13.5));
        if (lk is null) st.Children.Add(Label(slot == "kho3" ? "Chưa liên kết. Chưa có file thì mở tab Xuất kiểm › chọn file gốc › «Xuất file rút gọn», rồi chọn file đó ở đây." : "Chưa liên kết."));
        else
        {
            st.Children.Add(Label($"{lk.Name}  —  {lk.Path}  (liên kết {lk.At})"));
            string? err = slot == "xuong" ? Svc.XErr : Svc.PairOf(DoiChieuService.IdOf(slot)).LinkErr;
            if (!string.IsNullOrEmpty(err)) st.Children.Add(new TextBlock { Text = "⚠ " + err, Foreground = AppTheme.Danger, FontSize = 12.5, TextWrapping = TextWrapping.Wrap });
            else if (slot != "xuong" && Svc.PairOf(DoiChieuService.IdOf(slot)) is { Kho: { } k } kp)
            {
                var res = k.Res;
                st.Children.Add(Label($"Sheet “{k.Sheet}”: {res.Rows.Count:#,0} dòng có mã · {res.Totals.Count} dòng tổng ngày · đọc lúc {k.LoadedAt}" + (Svc.IsLinked(kp) ? "" : " · CHƯA ghi được")));
                if (kp.KhoSheets.Count > 1)
                {
                    var cb = new ComboBox { ItemsSource = kp.KhoSheets, SelectedItem = k.Sheet, MinWidth = 180 };
                    cb.SelectionChanged += async (_, _) => { if (cb.SelectedItem is string s && s != k.Sheet) await Act(() => { Svc.St.KhoSheet[slot] = s; Svc.Reload(slot); return ""; }); };
                    st.Children.Add(new WrapPanel { ItemSpacing = 6, Children = { Label("Sheet dữ liệu:"), cb } });
                }
                Issues(st, res, slot == "kho3" ? "file Xuất kiểm" : "Kho");
            }
            else if (slot == "xuong" && Svc.Xuong is { } x)
            {
                st.Children.Add(Label($"{x.Names.Count} sheet: {string.Join(", ", x.Names)}"));
                foreach (var p in Svc.Pairs)
                {
                    var items = new List<string> { "(chưa chọn)" };
                    items.AddRange(x.Names.Select(n => { var s = p.Sug.FirstOrDefault(o => o.Sheet == n); return s.Sheet is null ? n : $"{n}  — trùng {s.Chung} mã"; }));
                    var cb = new ComboBox { ItemsSource = items, MinWidth = 260, SelectedIndex = p.XuongSheet.Length == 0 ? 0 : x.Names.IndexOf(p.XuongSheet) + 1 };
                    var pid = p.Id;
                    cb.SelectionChanged += async (_, _) =>
                    {
                        if (_loading) return;
                        var name = cb.SelectedIndex <= 0 ? "" : x.Names[cb.SelectedIndex - 1];
                        if (name == Svc.PairOf(pid).XuongSheet) return;
                        await Act(() => { Svc.SetXuongSheet(pid, name); return ""; });
                        await AskNeeds();
                    };
                    st.Children.Add(new WrapPanel { ItemSpacing = 6, Children = { Label($"Sheet đối chiếu với {DoiChieuService.KN(pid)}:"), cb } });
                    if (p.Xuong is { } xs) Issues(st, xs.Res, "Xưởng “" + xs.Sheet + "”");
                }
            }
        }
        var bar = new ToolRow { };
        bar.Children.Add(Btn(lk is null ? "Chọn file…" : "Đổi file…", async () => await PickLink(slot), primary: lk is null));
        if (lk is not null)
        {
            bar.Children.Add(Btn("Nạp lại", async () => { await Act(() => { Svc.Reload(slot); return "Đã đọc lại " + lk.Name; }); await AskNeeds(); }));
            if (slot == "kho3") bar.Children.Add(Btn("Xem danh sách", () => { _xkGoc = false; XkRender(); Ui.MoTab(_tabs, 1); }, tip: "Mở danh sách trong file này ở tab Xuất kiểm"));
            bar.Children.Add(Btn("Mở file", () => Ui.OpenExternal(lk.Path)));
            if (slot == "kho3" && Svc.P3.Kho is { } k3) bar.Children.Add(Btn("Sửa cột…", async () => await EditCols(k3), tip: "Chọn lại cột Ngày / Mã hàng / Số lượng / Net của file này"));
            bar.Children.Add(Btn("Ngắt", async () => await Act(() => { Svc.Unlink(slot); return "Đã ngắt liên kết " + DoiChieuService.SlotLabel(slot); })));
        }
        st.Children.Add(bar);
        return Card(st);
    }

    private static void Issues(StackPanel st, ParseResult res, string who)
    {
        var lines = new List<string>();
        foreach (var e in res.Errors.Take(8)) lines.Add($"Dòng {e.Row} ({e.Ma}): {e.Why}");
        if (res.Errors.Count > 8) lines.Add($"… và {res.Errors.Count - 8} dòng lỗi nữa");
        foreach (var c in res.Conflicts.Take(5)) lines.Add($"Dòng {c.Row}: cột Mã ghi {c.Ma} nhưng cột Size ghi {c.MaSize}");
        if (res.NoCode.Count > 0) lines.Add($"{res.NoCode.Count} dòng có số nhưng chưa có mã (SL {N(res.NoCode.Sum(x => x.Sl))})");
        if (lines.Count == 0) return;
        st.Children.Add(new TextBlock { Text = $"Cần xem ở {who}:\n• " + string.Join("\n• ", lines), FontSize = 12, Foreground = AppTheme.Brush("#8A4B00"), TextWrapping = TextWrapping.Wrap });
    }

    private async Task PickLink(string slot)
    {
        var path = await Ui.OpenFile(this, "Chọn file Excel " + DoiChieuService.SlotLabel(slot), "xlsx", "Excel");
        if (path is null) return;
        string warn = "";
        if (await Act(() => { warn = Svc.LinkFile(slot, path); return "Đã liên kết " + Path.GetFileName(path); }))
        {
            if (warn.Length > 0) await Ui.Message(this, warn, "Lưu ý");
            await AskNeeds();
        }
    }

    private async Task AskNeeds()
    {
        foreach (var n in Svc.Needs.ToList())
            if (!await AskNeed(n)) break;
    }

    /// <summary>Hộp "Chọn cột": file có cột trùng / thiếu tên → người dùng chỉ cột (hoặc dòng tiêu đề).</summary>
    private async Task<bool> AskNeed(DoiChieuService.Need need)
    {
        var dlg = new MapDialog(need);
        await Ui.Show(this, dlg);
        if (dlg.Map is null && dlg.HeaderRow is null) { RenderLinks(); return false; }
        await Act(() => { Svc.AnswerNeed(need, dlg.Map ?? new(), dlg.HeaderRow); return "Đã chọn cột cho " + need.Label; });
        return true;
    }

    private async Task LoadGoc(int slotOnly)
    {
        var path = await Ui.OpenFile(this, slotOnly == 1 ? "Chọn file Xuất thay bao bì (xlsx / csv)" : slotOnly == 2 ? "Chọn file Xuất xả (xlsx / csv)" : "Chọn file gốc của phần mềm kho (xlsx / csv)", "xlsx;csv", "Excel / CSV");
        if (path is null) return;
        DoiChieuService.Goc? g = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => g = Svc.ReadGoc(path, slotOnly)))) return;
        var dlg = new GocDialog(g!);
        await Ui.Show(this, dlg);
        if (dlg.Picks is not { Count: > 0 } picks) return;
        if (await Act(() => Svc.ApplyGoc(g!, picks, dlg.AllowDelete).Message)) KhoLanh.Core.NapGoc.NapGocService.Luu(path, "doi-chieu", "Đối chiếu · file gốc phần mềm kho", DoiChieuService.PermKey);   // 1.436
    }

    // =====================================================================================
    // Tab Lịch sử
    // =====================================================================================

    private void RenderHistory()
    {
        _histPanel.Children.Clear();
        _histPanel.Children.Add(Label("Các lần ghi vào file Excel Kho (mới nhất trên cùng). Hoàn tác = ghi thao tác ngược lại vào file.", true));
        if (Svc.St.Log.Count == 0) _histPanel.Children.Add(Label("Chưa có lần ghi nào."));
        foreach (var e in Enumerable.Reverse(Svc.St.Log).Take(100).ToList())
        {
            var row = new DockPanel();
            var b = Btn("↶ Hoàn tác", async () =>
            {
                if (!await Ui.Confirm(this, "Hoàn tác: " + e.Desc + "?", "Hoàn tác", "Hoàn tác")) return;
                await Act(() => Svc.UndoLog(e.Id).Message);
            });
            b.IsEnabled = _edit;
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            row.Children.Add(Label($"{e.At} · {e.By} — {e.Desc}"));
            _histPanel.Children.Add(Card(row));
        }
        _histPanel.Children.Add(new Border { Height = 8 });
        _histPanel.Children.Add(Label("Số đã sửa tay (chỉ để đối chiếu, file Excel không bị đổi)", true));
        if (Svc.St.Edits.Count == 0) _histPanel.Children.Add(Label("Không có."));
        foreach (var e in Svc.St.Edits.OrderByDescending(x => x.At).ToList())
        {
            var row = new DockPanel();
            var b = Btn("↶ Bỏ sửa tay", async () => await Act(() => { Svc.UndoEdit(e.Id); return "Đã bỏ số sửa tay."; }));
            DockPanel.SetDock(b, Dock.Right);
            row.Children.Add(b);
            row.Children.Add(Label($"{DoiChieuService.KN(e.Pair)} · {(e.Side == "kho" ? "Kho" : "Xưởng")} · {e.Ma} {Dmy(e.Ngay)}: {(e.Field == "sl" ? "SL" : "Net")} {N(e.Before)} → {N(e.After)}  ({e.By})"));
            _histPanel.Children.Add(Card(row));
        }
    }

    // =====================================================================================
    // Hộp thoại
    // =====================================================================================

    /// <summary>1.362: hộp "Sửa cột" — mỗi trường 1 ô chọn cột + giá trị mẫu + kiểm tra bằng dữ liệu thật.</summary>
    private sealed class ColsDialog : Window
    {
        public Dictionary<string, int>? Map; public bool Reset;
        public ColsDialog(DoiChieuService svc, DoiChieuService.SideData side)
        {
            Title = "Sửa cột — " + side.File + " · sheet “" + side.Sheet + "”"; Width = 920; SizeToContent = SizeToContent.Height; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Background = AppTheme.Card;
            var heads = side.Res.Headers.ToList();   // 1.371: gồm cả cột không có tiêu đề
            var fields = new[] { "ngay", "ma", "sl", "net", "tl", "size", "ghichu", "ten" };
            var grid = new Grid { RowSpacing = 6, ColumnSpacing = 10 };
            grid.ColumnDefinitions.Add(new ColumnDefinition(150, GridUnitType.Pixel)); grid.ColumnDefinitions.Add(new ColumnDefinition(270, GridUnitType.Pixel));
            grid.ColumnDefinitions.Add(new ColumnDefinition(1, GridUnitType.Star)); grid.ColumnDefinitions.Add(new ColumnDefinition(260, GridUnitType.Pixel));
            var boxes = new Dictionary<string, ComboBox>(); var samples = new Dictionary<string, TextBlock>(); var checks = new Dictionary<string, ContentControl>();
            var err = new TextBlock { Foreground = AppTheme.Danger, TextWrapping = TextWrapping.Wrap };
            bool busy = true;
            Dictionary<string, int> Current() => boxes.Where(kv => kv.Value.SelectedIndex > 0).ToDictionary(kv => kv.Key, kv => heads[kv.Value.SelectedIndex - 1].J);
            void Refresh()
            {
                if (busy) return;
                var (res, cols) = svc.PreviewCols(side, Current(), null);
                err.Text = res.Ok ? "" : (res.Need?.Reason ?? "Chưa đọc được.");
                foreach (var f in fields)
                {
                    var c = cols.FirstOrDefault(x => x.Field == f);
                    samples[f].Text = c is null ? "" : string.Join(" · ", c.Samples);
                    checks[f].Content = c is null ? null : Pill(c.Check.Length > 0 ? c.Check : "Đã nhận", c.Level == 0 ? "ok" : c.Level == 1 ? "warn" : "bad");
                    if (c is not null && boxes[f].SelectedIndex <= 0) { /* tự nhận: chỉ hiện kết quả */ }
                }
            }
            for (var i = 0; i < fields.Length; i++)
            {
                var f = fields[i]; var req = DcxEngine.Required.Contains(f);
                var items = new List<string> { req ? "(chọn cột)" : "(tự nhận)" };
                items.AddRange(heads.Select(h => $"{DcxXlsx.ColName(h.J + 1)} — {h.Name}"));
                var cb = new ComboBox { ItemsSource = items, HorizontalAlignment = HorizontalAlignment.Stretch };
                boxes[f] = cb; samples[f] = new TextBlock { FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center }; checks[f] = new ContentControl();
                var lab = new TextBlock { Text = DcxEngine.Label.GetValueOrDefault(f, f), FontWeight = req ? FontWeight.SemiBold : FontWeight.Normal, VerticalAlignment = VerticalAlignment.Center };
                grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Grid.SetRow(lab, i); Grid.SetRow(cb, i); Grid.SetColumn(cb, 1); Grid.SetRow(samples[f], i); Grid.SetColumn(samples[f], 2); Grid.SetRow(checks[f], i); Grid.SetColumn(checks[f], 3);
                grid.Children.Add(lab); grid.Children.Add(cb); grid.Children.Add(samples[f]); grid.Children.Add(checks[f]);
                var cur = side.Res.Map.TryGetValue(f, out var j) ? heads.FindIndex(h => h.J == j) : -1;
                cb.SelectedIndex = cur >= 0 && (req || svc.St.Maps.GetValueOrDefault(side.Key)?.ContainsKey(f) == true) ? cur + 1 : 0;
                if (cb.SelectedIndex == 0 && !req && cur >= 0) cb.SelectedIndex = 0;
                cb.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, cb)) Refresh(); };
            }
            busy = false; Refresh();
            var ok = new Button { Content = "Lưu & đọc lại", IsDefault = true, Classes = { "primary" } };
            var no = new Button { Content = "Đóng", IsCancel = true }; no.Click += (_, _) => Close();
            var reset = new Button { Content = "Bỏ cột chọn tay (tự nhận lại)" }; reset.Click += (_, _) => { Reset = true; Close(); };
            ok.Click += (_, _) =>
            {
                if (DcxEngine.Required.Any(f => boxes[f].SelectedIndex <= 0)) { err.Text = "Còn cột bắt buộc chưa chọn (Ngày, Mã hàng, Số lượng, Net)."; return; }
                var m = Current();
                if (m.Values.Distinct().Count() < m.Count) { err.Text = "Hai trường đang chọn cùng 1 cột — hãy chọn lại."; return; }
                Map = m; Close();
            };
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(new TextBlock { Text = "Chọn cột của file ứng với từng trường. “Tự nhận” = app tự dò theo tên cột. Lựa chọn được nhớ theo TÊN cột nên file chèn thêm cột vẫn đúng; file đổi tên cột thì app sẽ đề xuất lại.", TextWrapping = TextWrapping.Wrap, Classes = { "muted" } });
            body.Children.Add(grid); body.Children.Add(err); body.Children.Add(Ui.Buttons(reset, no, ok));
            Content = new Border { Padding = new Thickness(22, 18), Child = body };
        }
    }

    private sealed class MapDialog : Window
    {
        public Dictionary<string, int>? Map;
        public int? HeaderRow;
        public MapDialog(DoiChieuService.Need need)
        {
            Title = "Chọn cột — " + need.Label; Width = 560; SizeToContent = SizeToContent.Height; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Background = AppTheme.Card;
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(new TextBlock { Text = need.Map.Reason, TextWrapping = TextWrapping.Wrap });
            var ok = new Button { Content = "Đồng ý", IsDefault = true, Classes = { "primary" } };
            var no = new Button { Content = "Để sau", IsCancel = true };
            no.Click += (_, _) => Close();
            if (need.Map.HeaderRow is null)
            {
                var opts = need.Aoa.Take(30).Select((r, i) => $"Dòng {i + 1}: " + string.Join(" | ", (r ?? Array.Empty<object?>()).Select(Str).Where(s => s.Trim().Length > 0).Take(8))).ToList();
                var cb = new ComboBox { ItemsSource = opts, SelectedIndex = 0, HorizontalAlignment = HorizontalAlignment.Stretch };
                body.Children.Add(new TextBlock { Text = "Dòng tiêu đề (dòng có tên các cột):", FontWeight = FontWeight.SemiBold });
                body.Children.Add(cb);
                ok.Click += (_, _) => { if (cb.SelectedIndex < 0) return; HeaderRow = cb.SelectedIndex; Close(); };
                ok.IsEnabled = opts.Count > 0;
                if (opts.Count == 0) body.Children.Add(new TextBlock { Text = "Sheet này không có dữ liệu — hãy chọn sheet khác.", Foreground = AppTheme.Brush("#B42318") });
            }
            else
            {
                var boxes = new Dictionary<string, ComboBox>();
                var heads = need.Map.Headers;
                foreach (var f in need.Map.Fields)
                {
                    var choices = need.Map.Choices.GetValueOrDefault(f);
                    var list = heads.Select(h => $"{ColName(h.J)} — {h.Name}" + (choices?.Contains(h.J) == true ? "  ★" : "")).ToList();
                    var cb = new ComboBox { ItemsSource = list, MinWidth = 300, SelectedIndex = choices is { Count: > 0 } ? heads.FindIndex(h => h.J == choices[0]) : -1 };
                    boxes[f] = cb;
                    body.Children.Add(new WrapPanel { ItemSpacing = 8, Children = { new TextBlock { Text = DcxEngine.Label.GetValueOrDefault(f, f) + ":", Width = 110, VerticalAlignment = VerticalAlignment.Center }, cb } });
                }
                var err = new TextBlock { Foreground = AppTheme.Danger, TextWrapping = TextWrapping.Wrap };
                body.Children.Add(err);
                ok.Click += (_, _) =>
                {
                    if (boxes.Values.Any(b => b.SelectedIndex < 0)) { err.Text = "Còn cột chưa chọn."; return; }
                    Map = boxes.ToDictionary(kv => kv.Key, kv => heads[kv.Value.SelectedIndex].J);
                    Close();
                };
            }
            body.Children.Add(Ui.Buttons(no, ok));
            Content = new Border { Padding = new Thickness(22, 18), Child = body };
        }
        private static string ColName(int j) => DcxXlsx.ColName(j + 1);
    }

    private sealed class AddRowDialog : Window
    {
        public Op? Result;
        public AddRowDialog(int pid, Item? src)
        {
            Title = "Thêm dòng vào " + DoiChieuService.KN(pid); Width = 520; SizeToContent = SizeToContent.Height; CanResize = false;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Background = AppTheme.Card;
            var ngay = new TextBox { Text = src is not null ? Dmy(src.Ngay) : DateTime.Today.ToString("dd/MM/yyyy"), Width = 120 };
            var ma = new AutoCompleteBox { Text = src is { TheoSize: false } ? src.Ma : "", Width = 300, FilterMode = AutoCompleteFilterMode.ContainsOrdinal, ItemsSource = Svc.CodeCandidates(), MinimumPrefixLength = 2 };
            var ten = new TextBox { Width = 300 };
            var sl = new TextBox { Text = src?.XSl is > 0 && src.Status == "chi_xuong" ? Inv(src.XSl) : "", Width = 120 };
            var tl = new TextBox { Width = 120, PlaceholderText = "kg / đơn vị" };
            var info = new TextBlock { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap };
            var err = new TextBlock { Foreground = AppTheme.Danger, TextWrapping = TextWrapping.Wrap };
            void Lookup()
            {
                var m = (ma.Text ?? "").Trim(); if (m.Length == 0) { info.Text = ""; return; }
                var lk = Svc.LookupMa(pid, m);
                if (string.IsNullOrWhiteSpace(ten.Text) && lk.Ten.Length > 0) ten.Text = lk.Ten;
                if (string.IsNullOrWhiteSpace(tl.Text) && lk.Tl is > 0) tl.Text = Inv(lk.Tl);
                info.Text = (lk.InList ? "Mã có trong Danh sách mã." : "⚠ Mã chưa có trong Danh sách mã (kiểm tra lại cho đúng).")
                    + (lk.SrcTen.Length > 0 ? $" Tên lấy từ {lk.SrcTen}." : "") + (lk.SrcTl.Length > 0 ? $" Trọng lượng lấy từ {lk.SrcTl}." : " Chưa có trọng lượng — Net để trống.");
            }
            ma.LostFocus += (_, _) => Lookup();
            ma.SelectionChanged += (_, _) => Lookup();
            if (src is { TheoSize: false }) Lookup();
            if (string.IsNullOrWhiteSpace(tl.Text) && src?.XSl is > 0 && src.XNet is > 0) tl.Text = Inv(R6(src.XNet!.Value / src.XSl!.Value));
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("120,*"), RowDefinitions = new RowDefinitions("Auto,Auto,Auto,Auto,Auto"), RowSpacing = 6 };
            void Row(int r, string l, Control c) { var t = new TextBlock { Text = l, VerticalAlignment = VerticalAlignment.Center }; Grid.SetRow(t, r); Grid.SetRow(c, r); Grid.SetColumn(c, 1); grid.Children.Add(t); grid.Children.Add(c); }
            Row(0, "Ngày", ngay); Row(1, "Mã hàng", ma); Row(2, "Tên hàng", ten); Row(3, "Số lượng", sl); Row(4, "Trọng lượng", tl);
            var ok = new Button { Content = "Ghi vào file", IsDefault = true, Classes = { "primary" } };
            var no = new Button { Content = "Đóng", IsCancel = true };
            no.Click += (_, _) => Close();
            ok.Click += (_, _) =>
            {
                var d = ParseDate((ngay.Text ?? "").Trim());
                if (d is null) { err.Text = "Ngày không hợp lệ (dd/mm/yyyy)."; return; }
                var m = (ma.Text ?? "").Trim(); if (NormMa(m).Length == 0) { err.Text = "Chưa nhập mã hàng."; return; }
                if (!Ui.TryParseNumber(sl.Text, out var s) || !(s > 0)) { err.Text = "Số lượng phải lớn hơn 0."; return; }
                if (!Ui.TryParseNumber(tl.Text, out var w) || w < 0) { err.Text = "Trọng lượng không phải số."; return; }
                Result = new Op { Type = "add", Slot = pid, Ngay = d, Ma = CleanMa(m), Ten = (ten.Text ?? "").Trim(), Sl = R6(s), Tl = w > 0 ? R6(w) : null };
                Close();
            };
            var body = new StackPanel { Spacing = 8 };
            body.Children.Add(new TextBlock { Text = "Dòng mới được thêm vào đúng khối ngày (chưa có ngày đó → tạo khối mới + dòng tổng ngày). Net = Số lượng × Trọng lượng.", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
            body.Children.Add(grid); body.Children.Add(info); body.Children.Add(err);
            body.Children.Add(Ui.Buttons(no, ok));
            Content = new Border { Padding = new Thickness(22, 18), Child = body };
        }
    }

    /// <summary>1.374: bảng ngày × loại; mỗi ô có ô tích riêng. «Mới» tích sẵn, «Khác số» người dùng tự tích; loại vắng trong file không đụng tới.</summary>
    private sealed class GocDialog : Window
    {
        public List<(string Ngay, int Slot)>? Picks; public bool AllowDelete;
        public GocDialog(DoiChieuService.Goc g)
        {
            Title = "Nạp file gốc — " + g.FileName; Width = 1000; Height = 620; CanResize = true;
            WindowStartupLocation = WindowStartupLocation.CenterOwner; ShowInTaskbar = false; Background = AppTheme.Card;
            var p = g.Plan;
            int[] slots = g.SlotOnly == 3 ? new[] { 3 } : g.CoKiem ? new[] { 1, 2, 3 } : new[] { 1, 2 };   // 1.509: thêm cột Xuất kiểm khi đã liên kết file đó
            if (slots.Length == 3) Width = 1300;
            var kinds = new List<string>(); if (g.Split.Thay.Count > 0) kinds.Add("Xuất thay bao bì"); if (g.Split.RaDong.Count > 0) kinds.Add("Xuất xả"); if (g.NKiem > 0) kinds.Add("Xuất kiểm");
            var head = new StackPanel { Spacing = 4 };
            head.Children.Add(new TextBlock { Text = g.SlotOnly == 3 ? $"{g.NRows:#,0} dòng trong file · {g.NKiem:#,0} mã Xuất kiểm (đã gộp theo Ngày + Mã hàng)" : $"{g.NRows:#,0} dòng · Xuất thay bao bì {g.Split.Thay.Count:#,0} dòng · Xuất xả {g.Split.RaDong.Count:#,0} dòng" + (g.Split.KhongLoai > 0 ? $" · {g.Split.KhongLoai} dòng không rõ loại (bỏ qua)" : "") + (g.CoKiem ? $" · Xuất kiểm {g.NKiem:#,0} mã (đã gộp)" : ""), TextWrapping = TextWrapping.Wrap });
            if (g.SlotOnly != 3) head.Children.Add(new TextBlock { Text = kinds.Count == slots.Length ? $"File có cả {slots.Length} loại." : "File chỉ có loại: " + string.Join(", ", kinds) + " — loại còn lại app KHÔNG đụng tới.", FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap });
            head.Children.Add(new TextBlock { Text = "Mỗi ô = 1 ngày × 1 loại; chỉ ô được tích mới ghi vào file Excel tương ứng. «Mới» tích sẵn, «Khác số» bạn tự tích sau khi xem.", Foreground = AppTheme.Muted, FontSize = 12, TextWrapping = TextWrapping.Wrap });
            if (g.Wrong.Count > 0) head.Children.Add(new TextBlock { Text = $"⚠ Bỏ qua {g.Wrong.Count} ngày không thuộc {MonthLabel(g.LinkedMonth)}: " + string.Join(", ", g.Wrong.Select(Dmy)), Foreground = AppTheme.Danger, TextWrapping = TextWrapping.Wrap });

            if (g.DaChuyen > 0) head.Children.Add(new TextBlock { Text = $"{g.DaChuyen} mã Xuất kiểm đã chuyển sang file Xuất thay thùng / Xuất rã đông nên không ghi vào file Xuất kiểm (tránh ghi trùng).", TextWrapping = TextWrapping.Wrap });
            if (g.KiemSaiThang.Count > 0) head.Children.Add(new TextBlock { Text = $"⚠ File Xuất kiểm đang liên kết là tháng khác — bỏ qua phần Xuất kiểm của {g.KiemSaiThang.Count} ngày: " + string.Join(", ", g.KiemSaiThang.Select(Dmy)), Foreground = AppTheme.Danger, TextWrapping = TextWrapping.Wrap });
            if (g.KiemLoi.Length > 0) head.Children.Add(new TextBlock { Text = "⚠ Chưa đọc được phần Xuất kiểm: " + g.KiemLoi + " Dùng «Nạp riêng Xuất kiểm…» để chọn cột.", Foreground = AppTheme.Danger, TextWrapping = TextWrapping.Wrap });

            var checks = new List<(CheckBox cb, string ngay, int slot, DcxEngine.GocCell cell)>();
            var allowDel = new CheckBox { Content = "Cho phép xóa mã đang có trong file Excel mà file gốc không còn (chỉ trong ô đã tích, mặc định tắt)" };
            var ok = new Button { Content = "Ghi", Classes = { "primary" } };
            var no = new Button { Content = "Đóng", IsCancel = true };
            void Refresh()
            {
                var n = checks.Count(x => x.cb.IsChecked == true);
                var lines = checks.Where(x => x.cb.IsChecked == true).Sum(x => x.cell.State == "moi" ? x.cell.AddOps.Count : x.cell.ReplaceOps.Count + (allowDel.IsChecked == true ? x.cell.MissOps.Count : 0));
                ok.Content = n == 0 ? "Ghi" : $"Ghi {n} ô đã tích ({lines:#,0} dòng)"; ok.IsEnabled = n > 0;
            }
            Control Cell(string ngay, DcxEngine.GocCell c)
            {
                var st = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Margin = new Thickness(0, 2) };
                var kind = c.State switch { "moi" => "info", "khac" => "warn", "giong" => "ok", _ => "accent" };
                var label = c.State switch { "moi" => "MỚI", "khac" => "KHÁC SỐ", "giong" => "giống", _ => "không có trong file — giữ nguyên" };
                if (c.Actionable)
                {
                    var cb = new CheckBox { IsChecked = c.State == "moi", MinWidth = 0, VerticalAlignment = VerticalAlignment.Center };
                    cb.IsCheckedChanged += (_, _) => Refresh();
                    checks.Add((cb, ngay, c.Slot, c)); st.Children.Add(cb);
                }
                st.Children.Add(new Border { Classes = { "pill", kind }, Padding = new Thickness(7, 1), CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center, Child = new TextBlock { Text = label, FontSize = 12 } });
                var t = c.State switch
                {
                    "moi" => $"thêm {c.File.N} mã · SL {N(c.File.Sl)} · {Kg(c.File.Net)} kg",
                    "giong" => c.Cur.N > 0 ? $"{c.Cur.N} mã · SL {N(c.Cur.Sl)} — không cần ghi" : "",
                    "khac" => $"hiện {c.Cur.N} mã · {N(c.Cur.Sl)} → file {c.File.N} mã · {N(c.File.Sl)}" + (c.Diffs.Count > 0 ? "  (" + string.Join("; ", c.Diffs.Take(3).Select(x => $"{x.Ma}: {N(x.CurSl)} → {N(x.NewSl)}")) + (c.Diffs.Count > 3 ? $"; … +{c.Diffs.Count - 3}" : "") + ")" : "")
                        + (c.NMiss > 0 ? $"  · thừa {c.NMiss} mã (SL {N(c.MissSl)}) không có trong file" : ""),
                    _ => c.Cur.N > 0 ? $"(đang có {c.Cur.N} mã · {N(c.Cur.Sl)})" : "",
                };
                if (t.Length > 0) st.Children.Add(new TextBlock { Text = t, FontSize = 12, Foreground = AppTheme.Muted, VerticalAlignment = VerticalAlignment.Center, TextWrapping = TextWrapping.Wrap, MaxWidth = slots.Length == 3 ? 215 : 330 });
                return st;
            }
            var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("90" + string.Concat(slots.Select(_ => ",*"))), Margin = new Thickness(0, 8, 0, 0) };
            var row = 0; grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            void Put(Control c, int col, int r) { Grid.SetColumn(c, col); Grid.SetRow(c, r); grid.Children.Add(c); }
            Put(new TextBlock { Text = "Ngày", FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 4) }, 0, 0);
            for (var i = 0; i < slots.Length; i++) Put(new TextBlock { Text = $"{DoiChieuService.KN(slots[i])} (file Excel {slots[i]})", FontWeight = FontWeight.SemiBold, Margin = new Thickness(4, 4) }, i + 1, 0);
            foreach (var d in p.Days)
            {
                row++; grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
                Put(new TextBlock { Text = Dmy(d.Ngay), Margin = new Thickness(4, 4), VerticalAlignment = VerticalAlignment.Center }, 0, row);
                if (d.Sai) { var w = new TextBlock { Text = "sai tháng — bỏ qua", Foreground = AppTheme.Danger, Margin = new Thickness(4, 4) }; Put(w, 1, row); Grid.SetColumnSpan(w, slots.Length); }
                else for (var i = 0; i < slots.Length; i++) Put(Cell(d.Ngay, d.Of(slots[i])), i + 1, row);
            }
            allowDel.IsCheckedChanged += (_, _) => { AllowDelete = allowDel.IsChecked == true; Refresh(); };
            ok.Click += (_, _) => { Picks = checks.Where(x => x.cb.IsChecked == true).Select(x => (x.ngay, x.slot)).ToList(); AllowDelete = allowDel.IsChecked == true; Close(); };
            no.Click += (_, _) => Close();
            Refresh();
            var dock = new DockPanel();
            var btns = Ui.Buttons(no, ok);
            var foot = new StackPanel { Spacing = 6 };
            if (checks.Any(x => x.cell.NMiss > 0)) foot.Children.Add(allowDel);
            foot.Children.Add(btns);
            DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
            dock.Children.Add(head); dock.Children.Add(foot);
            dock.Children.Add(new ScrollViewer { Content = grid, Margin = new Thickness(0, 8, 0, 0) });
            Content = new Border { Padding = new Thickness(22, 18), Child = dock };
        }
    }
}
