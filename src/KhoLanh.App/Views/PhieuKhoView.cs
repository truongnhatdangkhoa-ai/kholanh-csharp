using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.PhieuKho;
using KhoLanh.Core.Services;
using KhoLanh.Core.Modules;
using static KhoLanh.Core.PhieuKho.PhieuKhoCore;

namespace KhoLanh.App.Views;

/// <summary>
/// Module Phiếu xuất kho (C#, theo "Phiếu nhập/xuất kho" của app cũ — không dùng WebView2). Giai đoạn 1: Phiếu XUẤT KHẨU.
/// Soạn phiếu (mặt hàng × dòng DATE · size · kiện · MKS), dán email "Thông tin xe", nội dung email gửi kèm, xuất Excel điền thẳng vào file mẫu .xlsm.
/// </summary>
public sealed class PhieuKhoView : UserControl, IPage, IReloadOnShow, IUnsaved
{
    public string Title => "Phiếu xuất kho";
    public string Subtitle => "Phiếu xuất khẩu theo LSX (List sản xuất, email thông tin xe, xuất .xlsm) và Phiếu xuất nội địa (Cargo list) cho Thuận Phước · Gia công · Gửi kho (tra kháng sinh, phiếu theo thị trường, xuất Excel).";

    private static PhieuKhoService Svc => App.Services.PhieuKho;
    private static readonly IBrush Line_ = AppTheme.Brush("#D0D7E2");
    private static readonly IBrush Dark = AppTheme.Brush("#0B2A45");
    private static readonly IBrush Warn = AppTheme.Brush("#B23B00");
    private static readonly IBrush CardBg = AppTheme.Brush("#F6F9FC");

    private readonly bool _edit, _export;
    private bool _loading, _dirty;
    /// <summary>1.388: phiếu đang soạn chưa lưu → chuyển module rồi quay lại vẫn giữ nguyên trang (không đọc lại đè phiếu đang soạn).</summary>
    public bool HasUnsaved => _dirty && _cur is not null;
    private Phieu? _cur;
    private List<Phieu> _shown = new();
    // 1.82: danh sách nhóm theo tháng; mở phiếu → khung soạn phiếu chiếm cả trang (phương án B), "← Danh sách" / ESC để về.
    private readonly GridModel _lm = new() { ReadOnly = true };
    private readonly SheetGrid _lg;
    private readonly MonthGroups _groups = new("xk");
    private readonly TextBlock _listInfo = new() { Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _curTitle = new() { FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Dark };
    private readonly TextBlock _status = new() { Classes = { "muted" }, FontSize = 12, TextTrimming = TextTrimming.CharacterEllipsis, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _savedText = new();
    private readonly Border _savedPill;
    private readonly TextBlock _errText = new();
    private readonly Border _errPill;
    private readonly TextBlock _err = new() { FontSize = 12, Foreground = Warn, TextWrapping = TextWrapping.Wrap, IsVisible = false };
    private readonly TextBlock _totals = new() { FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Dark, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _side = new() { Spacing = 0 };
    private readonly Border _main = new();
    // 1.188: mọi mặt hàng mở sẵn trên 1 trang cuộn dọc như tờ Excel (người dùng duyệt mẫu A); bấm "▾ Mặt hàng n" để thu gọn từng cái
    private readonly HashSet<int> _collapsed = new();
    private readonly TextBlock _footText = new() { FontSize = 13, FontWeight = FontWeight.SemiBold, Foreground = Dark };
    private readonly Border _foot;
    private TextBox? _soBox, _o40Box;
    private readonly List<(MatHang M, GridModel Gm)> _blocks = new();
    private readonly Button _save, _exp, _copy;

    private string? _openId;
    private readonly ListSxView _lsxView;
    private readonly PnxAutoView _autoView;
    private readonly TabItem _autoTab = new() { Header = "⚡ Tự động đã tạo" };
    private readonly TabControl _outer;
    private readonly Border _full = new() { IsVisible = false };
    private readonly Control _editPage;

    /// <summary>Đang mở khung soạn phiếu (xuất khẩu hoặc nội địa) chiếm cả trang.</summary>
    internal bool EditorOpen => _full.IsVisible;
    internal Control? FullContent => _full.Child;

    /// <summary>Mở module: <paramref name="tab"/> 0 = Phiếu xuất khẩu · 1 = List sản xuất · 2 = Cargo list; <paramref name="openPhieuId"/> / <paramref name="openListLsx"/> = mở thẳng phiếu / List đó.</summary>
    /// <summary>Số tab dùng khi mở từ nơi khác (giữ như cũ): 0 = Phiếu xuất khẩu, 1 = List sản xuất, 2 = Phiếu xuất nội địa, 3 = Tự động đã tạo.</summary>
    public const int TabXk = 0, TabLsx = 1, TabNd = 2, TabAuto = 3;
    /// <summary>1.96: thứ tự hiện = Phiếu xuất khẩu · Phiếu xuất nội địa · List sản xuất · Tự động đã tạo.</summary>
    private static int TabIndex(int tab) => tab switch { TabLsx => 2, TabNd => 1, TabAuto => 3, _ => 0 };

    public PhieuKhoView(int tab = 0, string? openPhieuId = null, string? openListLsx = null)
    {
        _openId = openPhieuId;
        _edit = Svc.CanEdit; _export = Svc.CanExport;
        _lg = new SheetGrid(_lm) { SpareRows = 0 };
        _lg.DoubleTapped += async (_, _) => await OpenSelected();
        _lg.AddHandler(KeyDownEvent, async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; await OpenSelected(); } }, Avalonia.Interactivity.RoutingStrategies.Tunnel);
        _groups.Attach(_lg, () => RenderList());
        _savedPill = PhieuShell.Pill(_savedText, "ok");
        _errPill = PhieuShell.Pill(_errText, "bad");
        _foot = new Border { Background = AppTheme.Brush("#FFF4C2"), BorderBrush = AppTheme.Brush("#B9C3D0"), BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(10, 6), Margin = new Thickness(0, 8, 0, 0), Child = _footText };

        _save = PhieuShell.Btn("Lưu phiếu", async () => await DoSave(), primary: true); _save.IsEnabled = _edit;
        _exp = PhieuShell.Btn("Xuất Excel", async () => await DoExport()); _exp.IsEnabled = _export; ToolTip.SetTip(_exp, "Xuất Excel (.xlsm) điền vào file mẫu");
        _copy = PhieuShell.Btn("Copy email", async () => await CopyMail());
        var moreItems = new List<(string, Func<Task>, bool)> { ("Dán email thông tin xe…", PasteXe, false) };
        if (_edit) moreItems.Add(("Nạp List sản xuất…", ListDialog, false));
        moreItems.Add(("Xem nội dung email…", ShowMail, false));
        if (_edit && App.Services.Session.CanViec("m13.xoa")) { moreItems.Add(("-", () => Task.CompletedTask, false)); moreItems.Add(("Xóa phiếu", DoDelete, true)); }

        // Danh sách phiếu xuất khẩu nhóm theo tháng (lọc / tìm theo từng cột của lưới), bấm đúp / Enter / "Mở phiếu" → khung soạn phiếu.
        var listTools = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(0, 0, 0, 6) };
        var cargo = new CargoView { FullHost = ShowFull, VeXuatKhau = () => _outer!.SelectedIndex = TabIndex(TabXk) };
        // 1.513: menu sổ chọn loại phiếu — chọn loại nội địa thì nạp loại đó xong mới sang tab (không hiện thoáng danh sách loại cũ)
        listTools.Children.Add(new LoaiPhieuMenu(LoaiPhieuMenu.XuatKhau, async k => { if (await cargo.ChonLoai(k)) _outer!.SelectedIndex = TabIndex(TabNd); }));
        if (_edit) listTools.Children.Add(Btn("➕ Phiếu xuất khẩu mới", async () => await NewPhieu(), primary: true));
        listTools.Children.Add(Btn("Mở phiếu đang chọn", async () => await OpenSelected()));
        if (_export) listTools.Children.Add(Btn("📊 Thống kê xuất khẩu theo tháng…", async () => await DoThongKe()));
        foreach (var b in _groups.ToolButtons(() => RenderList())) listTools.Children.Add(b);
        listTools.Children.Add(_listInfo);
        var listPage = new DockPanel { Margin = new Thickness(0, 6, 0, 0) };
        DockPanel.SetDock(listTools, Dock.Top); listPage.Children.Add(listTools); listPage.Children.Add(Framed(_lg));

        // Khung soạn phiếu: thanh trên · bên trái mặt hàng (mặt hàng đang sửa mở to) · bên phải thông tin phiếu / xe / cuối phiếu.
        var status = new StackPanel { Orientation = Orientation.Horizontal, ClipToBounds = true };
        status.Children.Add(_savedPill); status.Children.Add(_errPill); status.Children.Add(_status);
        var bar = PhieuShell.TopBar(CloseEditor, _curTitle, status, new Control[] { _save, _exp, _copy, PhieuShell.More(moreItems.ToArray()), PhieuShell.CloseButton(CloseEditor) });
        var page = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); page.Children.Add(bar);
        page.Children.Add(PhieuShell.Body(_main, "Thông tin phiếu", _side, "xk"));
        PhieuShell.HandleEsc(page, CloseEditor);
        _editPage = page;

        _lsxView = new ListSxView(openListLsx, OpenFromList);
        _lsxView.DaTai += HienLai;
        _autoView = new PnxAutoView(OpenFromList, lsx => { _outer!.SelectedIndex = TabIndex(TabLsx); _lsxView.SelectLsx(lsx); });
        _autoView.UnseenChanged += n => _autoTab.Header = n > 0 ? $"⚡ Tự động đã tạo ({n} mới)" : "⚡ Tự động đã tạo";
        _autoTab.Content = _autoView;
        _outer = new TabControl
        {
            Items =
            {
                new TabItem { Header = "Phiếu xuất khẩu (theo LSX)", Content = listPage },
                new TabItem { Header = "Phiếu xuất nội địa", Content = cargo },   // 1.96: lên thứ 2 (người dùng), trước là thứ 3
                new TabItem { Header = "List sản xuất", Content = _lsxView },
                _autoTab,
            },
            SelectedIndex = TabIndex(tab),
        };
        var root = new Panel(); root.Children.Add(_outer); root.Children.Add(_full);
        Content = root;
        ShowEditor();
        AttachedToVisualTree += async (_, _) => { if (!Ui.SkipReload(this)) await LoadAsync(); };   // 1.136: quay lại trang dữ liệu chưa đổi → không đọc lại
    }

    /// <summary>Hiện khung soạn phiếu chiếm cả trang (null = về các tab danh sách).</summary>
    private void ShowFull(Control? c)
    {
        _full.Child = c; _full.IsVisible = c is not null; _outer.IsVisible = c is null;
        // 1.88: đổi danh sách ↔ khung soạn = đổi "trang" → vùng cuộn trang về đầu, tính lại chiều cao (không còn khung soạn nằm khuất dưới tên trang)
        if (this.FindAncestorOfType<FillScroll>() is { } fs) { fs.Reset(); fs.Offset = default; }
        if (c is not null) Dispatcher.UIThread.Post(() => c.Focus());
        else Dispatcher.UIThread.Post(() => (_outer.SelectedIndex == 0 ? _lg : (Control?)null)?.Focus());
    }

    // ------------------------------------------------------------------ chung

    private static Button Btn(string text, Func<Task> click, bool primary = false, bool danger = false)
    {
        var b = new Button { Content = text, Padding = new Thickness(10, 4), FontSize = 12.5 };
        if (primary) b.Classes.Add("primary");
        if (danger) b.Classes.Add("danger");
        b.Click += (_, _) => { _ = click(); };
        return b;
    }
    private static Border Framed(Control c) => new() { BorderBrush = Line_, BorderThickness = new Thickness(1), Child = c };
    private void Dirty() { if (_loading) return; _dirty = true; RefreshAll(); }

    private TextBox Tb(string value, Action<string> set, double w = 150, string? watermark = null)
    {
        var tb = new TextBox { Text = value, Width = w, FontSize = 12.5, IsReadOnly = !_edit, PlaceholderText = watermark };
        var last = value;   // Avalonia bắn TextChanged trễ kể cả cho giá trị khởi tạo → chỉ tính khi chữ thật sự đổi
        tb.TextChanged += (_, _) => { var t = tb.Text ?? ""; if (_loading || t == last) return; last = t; set(t); Dirty(); };
        return tb;
    }
    private ComboBox Cb(IEnumerable<string> items, string value, Action<string> set, double w = 140)
    {
        var list = items.ToList();
        var cb = new ComboBox { ItemsSource = list, SelectedIndex = Math.Max(0, list.IndexOf(value)), Width = w, FontSize = 12.5, IsEnabled = _edit };
        var cur = value;
        cb.SelectionChanged += (_, _) => { if (_loading || cb.SelectedItem is not string s || s == cur) return; cur = s; set(s); Dirty(); };   // bỏ qua sự kiện lúc khởi tạo (không đổi giá trị)
        return cb;
    }

    private async Task LoadAsync()
    {
        _status.Text = "Đang tải…";
        try { await Task.Run(() => { try { App.Services.LichXuat.TheoTonMoi(); App.Services.LichXuat.BuXePhieu(); } catch { } Svc.Load(); try { Svc.LoadAutoLog(); } catch { } }); }
        catch (Exception ex) { _status.Text = ""; await Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex)); return; }
        _status.Text = "";
        HienLai();
        if (_openId is not null && Svc.List.FirstOrDefault(p => p.Id == _openId) is { } op) { _openId = null; await OpenPhieu(op); }
    }

    private void HienLai()
    {
        // 1.520: phiếu đang mở (chưa sửa gì) vừa được điền thêm thông tin xe / máy khác sửa → hiện bản mới
        if (!_dirty && _cur is { Id.Length: > 0 } cu && Svc.List.FirstOrDefault(p => p.Id == cu.Id) is { } moi && moi.CapNhat != cu.CapNhat) { _cur = Clone(moi); ShowEditor(); }
        RenderList();
    }

    /// <summary>List sản xuất → phiếu vừa tạo / phiếu đã có: chuyển sang tab phiếu và mở phiếu đó.</summary>
    private async void OpenFromList(string phieuId)
    {
        await LoadAsync();
        _outer.SelectedIndex = 0;
        if (_shown.Find(p => p.Id == phieuId) is { } op) await OpenPhieu(op);
    }

    private void RenderList(string? keepId = null)
    {
        var force = keepId ?? _cur?.Id;   // phiếu vừa lưu / đang mở → mở tháng của nó
        keepId = force ?? (_groups.ItemAt(_lg.Row) is var ki && ki >= 0 && ki < _shown.Count ? _shown[ki].Id : null);
        _shown = Svc.List.Where(p => p.Loai == "xuat_khau").ToList();
        if (force is { Length: > 0 } && _shown.Find(p => p.Id == force) is { } kp) _groups.Open(MonthGroups.KeyOf(kp.Ngay));
        var rows = _groups.Build(_shown, p => p.Ngay, p => p.SoPhieu, p =>
        {
            var t = TotalsOf(p);
            var tt = string.Join(" · ", new[] { PhieuKhoService.TagOf(p) is null ? "" : Svc.IsNew(p) ? "⚡ Tự động (mới)" : "⚡ Tự động", p.XuatLuc.Length > 0 ? "✓ Đã xuất Excel" : "" }.Where(x => x.Length > 0));
            return new[] { "   " + (p.SoPhieu.Length > 0 ? p.SoPhieu : "(chưa có số)"), p.Ngay.Length >= 10 ? $"{p.Ngay[8..10]}/{p.Ngay[5..7]}/{p.Ngay[..4]}" : p.Ngay, p.Lsx, p.Khach, ContHien(p), Fmt(t.Kien), Fmt(t.Kg), tt };
        }, (key, list, open) =>
        {
            double k = 0, kg = 0; foreach (var p in list) { var t = TotalsOf(p); k += t.Kien; kg += t.Kg; }
            return new[] { (open ? "▾ " : "▸ ") + MonthGroups.Label(key), $"{list.Count:#,0} phiếu", "", "", "", Fmt(k), Fmt(kg), "" };
        });
        _lm.Load(new[]
        {
            new GridColumn("so", "Số phiếu", 140), new GridColumn("ngay", "Ngày xuất", 95), new GridColumn("lsx", "LSX", 110), new GridColumn("khach", "Khách hàng", 190),
            new GridColumn("cont", "Số cont", 130), new GridColumn("kien", "Tổng kiện", 90, "number"), new GridColumn("kg", "Tổng kg", 110, "number"),
            new GridColumn("tt", "Trạng thái", 170),
        }, rows);
        _lg.Refresh();
        var i = keepId is null ? -1 : _shown.FindIndex(p => p.Id == keepId);
        var r = i >= 0 ? _groups.RowOf(i) : -1;
        if (r >= 0) _lg.Select(r, 0);
        var months = _groups.RowKey.Distinct().Count();
        _listInfo.Text = $"{_shown.Count:#,0} phiếu · {months} tháng";   // 1.513: cách mở để ở chú thích — thêm menu loại phiếu thì màn 1366 vẫn đủ 1 hàng
        ToolTip.SetTip(_listInfo, "Bấm dòng tháng để mở / thu · bấm đúp phiếu để mở");
    }

    private async Task OpenSelected()
    {
        var r = _lg.Row;
        if (_groups.IsHeader(r)) { _groups.Toggle(_groups.RowKey[r]); RenderList(); return; }
        var i = _groups.ItemAt(r);
        if (i < 0 || i >= _shown.Count) return;
        await OpenPhieu(_shown[i]);
    }

    /// <summary>Mở phiếu trong khung soạn phiếu (phiếu đang mở có thay đổi chưa lưu thì hỏi trước).</summary>
    private async Task OpenPhieu(Phieu p)
    {
        if (_dirty && _cur is not null && _cur.Id == p.Id) { ShowFull(_editPage); return; }   // đang soạn đúng phiếu này → giữ thay đổi
        if (_dirty && _cur is not null && !await Ui.Confirm(this, "Phiếu đang soạn chưa lưu. Bỏ thay đổi và mở phiếu khác?", "Chưa lưu", "Bỏ thay đổi")) return;
        _cur = Clone(p); _dirty = false; _collapsed.Clear();
        ShowEditor();
        ShowFull(_editPage);
        if (PhieuKhoService.TagOf(p) is { } tag)
        {
            var ng = tag.NgayLich.Length >= 10 ? $" từ lịch xuất ngày {tag.NgayLich[8..10]}/{tag.NgayLich[5..7]}/{tag.NgayLich[..4]}" : "";
            _status.Text = "⚡ Phiếu do hệ thống tự tạo" + ng + " — kiểm tra lại Tên hàng, Mã hàng, số kiện, Theo hợp đồng… rồi mới xuất Excel.";
            ToolTip.SetTip(_status, _status.Text);
            if (Svc.IsNew(p)) { var id = p.Id; _ = Task.Run(() => { try { Svc.MarkSeen('p', id); } catch { } }); }
        }
    }

    private async Task NewPhieu()
    {
        if (_dirty && !await Ui.Confirm(this, "Phiếu đang soạn chưa lưu. Bỏ thay đổi và tạo phiếu mới?", "Chưa lưu", "Bỏ thay đổi")) return;
        _cur = Svc.NewPhieu(); _dirty = true; _collapsed.Clear();
        ShowEditor();
        ShowFull(_editPage);
    }

    /// <summary>"← Danh sách" / "✕ Đóng phiếu" / ESC: chưa lưu thì hỏi Lưu rồi đóng · Bỏ thay đổi · Ở lại.</summary>
    private async Task CloseEditor()
    {
        if (_dirty && _cur is not null && _edit)
        {
            var a = await PhieuShell.AskClose(this, "Phiếu " + (_cur.SoPhieu.Trim().Length > 0 ? _cur.SoPhieu.Trim() : "mới"));
            if (a == 2) return;
            if (a == 0) { await DoSave(); if (_dirty) return; }
        }
        var keep = _cur?.Id;
        _cur = null; _dirty = false;
        ShowEditor(); ShowFull(null);
        RenderList(keep is { Length: > 0 } ? keep : null);
    }

    // ------------------------------------------------------------------ form soạn phiếu (phương án B)

    private void ShowEditor()
    {
        _side.Children.Clear(); _blocks.Clear(); _soBox = null; _o40Box = null; _main.Child = null;
        if (_cur is null) { RefreshAll(); return; }
        _loading = true;
        var p = _cur;
        _collapsed.RemoveWhere(i => i >= p.Mh.Count);
        var F = PhieuShell.Field; var P = PhieuShell.Pair;
        // --- khung phải: thông tin phiếu
        var date = new CalendarDatePicker { SelectedDateFormat = CalendarDatePickerFormat.Custom, CustomDateFormatString = "dd/MM/yyyy", IsEnabled = _edit };
        if (DateTime.TryParse(p.Ngay, out var dt)) date.SelectedDate = dt;
        date.SelectedDateChanged += (_, _) => { if (_loading || date.SelectedDate is not { } d || d.ToString("yyyy-MM-dd") == p.Ngay) return; p.Ngay = d.ToString("yyyy-MM-dd"); AutoNumber(); Dirty(); };
        _soBox = Tb(p.SoPhieu, v => p.SoPhieu = v);
        var so = new DockPanel();
        if (_edit) { var re = new Button { Content = "↻", Padding = new Thickness(7, 3), Margin = new Thickness(4, 0, 0, 0) }; ToolTip.SetTip(re, "Cấp lại số phiếu tự động theo tháng / hàng"); re.Click += (_, _) => { p.SoPhieuTuCap = ""; p.SoPhieu = NextNumbers(Svc.List, p).SoPhieu; _soBox.Text = p.SoPhieu; Dirty(); }; DockPanel.SetDock(re, Dock.Right); so.Children.Add(re); }
        _soBox.Width = double.NaN; so.Children.Add(_soBox);
        _side.Children.Add(P(F("Ngày xuất", date), F("Số phiếu", so)));
        _side.Children.Add(P(F("Kho xuất", Cb(new[] { "An An", "Thuận Phước" }, p.Kho, v => p.Kho = v)), F("LSX (nhiều: cách bằng +)", Tb(p.Lsx, v => { p.Lsx = v; }))));
        _side.Children.Add(F("Khách hàng", Tb(p.Khach, v => p.Khach = v)));
        _side.Children.Add(P(F("Theo hợp đồng số", Tb(p.HopDong, v => p.HopDong = v)), F("Kiểu xuất", Tb(p.KieuXuat, v => p.KieuXuat = v))));
        _o40Box = Tb(p.O40, v => p.O40 = v);
        var xeBox = new StackPanel();   // 1.384: khối «Thông tin xe» dựng lại khi đổi Loại cont (loại Xe bỏ Số cont / Số booking)
        var o40Field = F(IsXe(p) ? "Mã sau nhãn" : "Mã sau nhãn 40RF", _o40Box);
        StackPanel? denField = null, diField = null;
        void LoaiChanged()
        {
            var xeOnly = IsXe(p);
            if (o40Field.Children[0] is TextBlock l40) l40.Text = xeOnly ? "Mã sau nhãn" : "Mã sau nhãn 40RF";
            if (denField?.Children[0] is TextBlock lden) lden.Text = xeOnly ? "Xe đến" : "Cont đến";
            if (diField?.Children[0] is TextBlock ldi) ldi.Text = xeOnly ? "Xe đi" : "Cont đi";
            BuildXe();
        }
        void BuildXe()
        {
            var was = _loading; _loading = true;
            xeBox.Children.Clear();
            var xe = XeFieldsOf(p);
            for (var i = 0; i < xe.Count; i += 2)
            {
                var (k1, _, _, l1) = xe[i];
                var a = F(l1, Tb(p.Xe.Get(k1), v => p.Xe.Set(k1, v)));
                Control? b = null;
                if (i + 1 < xe.Count) { var (k2, _, _, l2) = xe[i + 1]; b = F(l2, Tb(p.Xe.Get(k2), v => p.Xe.Set(k2, v))); }
                xeBox.Children.Add(P(a, b));
            }
            if (IsXe(p) && (p.Xe.Cont.Trim().Length > 0 || p.Xe.Booking.Trim().Length > 0))
                xeBox.Children.Add(new TextBlock { Text = "Phiếu xuất bằng xe: Số cont / Số booking đang có (" + string.Join(" · ", new[] { p.Xe.Cont, p.Xe.Booking }.Where(v => v.Trim().Length > 0)) + ") không in lên phiếu.", FontSize = 11.5, TextWrapping = TextWrapping.Wrap, Classes = { "muted" }, Margin = new Thickness(0, 0, 0, 5) });
            _loading = was;
        }
        _side.Children.Add(P(F("Loại cont", Cb(new[] { "40RF", "20RF", "Xe" }, p.LoaiCont, v => { p.LoaiCont = v; Dispatcher.UIThread.Post(LoaiChanged); })), o40Field));
        _side.Children.Add(P(F("Đơn vị", Cb(new[] { "kiện", "bdl" }, p.DonVi, v => p.DonVi = v)), null));
        var lyBox = Tb(LyDoOf(p), v => { if (p.LyDoTay) p.LyDo = v; });
        lyBox.IsEnabled = _edit && p.LyDoTay; lyBox.TextWrapping = TextWrapping.Wrap;
        var lyTay = new CheckBox { Content = "Gõ tay lý do", IsChecked = p.LyDoTay, FontSize = 12, IsEnabled = _edit, Margin = new Thickness(0, -2, 0, 4) };
        lyTay.IsCheckedChanged += (_, _) => { if (_loading) return; p.LyDoTay = lyTay.IsChecked == true; if (p.LyDoTay && p.LyDo.Length == 0) p.LyDo = LyDoAuto(p); lyBox.IsEnabled = _edit && p.LyDoTay; _loading = true; lyBox.Text = LyDoOf(p); _loading = false; Dirty(); };
        _side.Children.Add(F("Lý do xuất (tự ghép từ LSX + khách)", lyBox)); _side.Children.Add(lyTay);
        // --- thông tin xe
        _side.Children.Add(SideHead("Thông tin xe"));
        BuildXe(); _side.Children.Add(xeBox);
        // --- cuối phiếu
        var gc = p.Gc;
        _side.Children.Add(SideHead("Cuối phiếu"));
        if (HinhAnhTach(gc.HinhAnh) is { } ha)
        {   // 1.462: chỉ nhập số dãy vào ô, phần chữ cố định; để trống thì Excel vẫn in dấu …
            var soDay = Tb(ha.So, v => gc.HinhAnh = HinhAnhGhi(gc.HinhAnh, v)); soDay.Width = 64;
            ToolTip.SetTip(soDay, "Nhập số dãy đã kiểm tra hình ảnh. Để trống thì file Excel in dấu … để ghi tay.");
            var sau = new TextBlock { Text = ha.Sau, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(8, 0, 0, 0), TextWrapping = TextWrapping.Wrap };
            var hang = new DockPanel(); DockPanel.SetDock(soDay, Dock.Left); hang.Children.Add(soDay); hang.Children.Add(sau);
            _side.Children.Add(F("Đã kiểm tra hình ảnh", hang));
        }
        else _side.Children.Add(F("Kiểm tra hình ảnh", Tb(gc.HinhAnh, v => gc.HinhAnh = v)));   // câu cũ đã gõ khác mẫu → giữ nguyên cả câu
        _side.Children.Add(P(F("Nhiệt độ bắt đầu xuất", Tb(gc.NdBatDau, v => gc.NdBatDau = v)), F("Nhiệt độ rời nhà máy", Tb(gc.NdRoi, v => gc.NdRoi = v))));
        _side.Children.Add(P(F("Đóng sole", Cb(new[] { "", "co", "khong" }, gc.Sole, v => gc.Sole = v)), F("Nhiệt kế", Cb(new[] { "", "co", "khong" }, gc.NhietKe, v => gc.NhietKe = v))));
        _side.Children.Add(P(F("Mã số nhiệt kế", Tb(gc.MaNhietKe, v => gc.MaNhietKe = v)), F("Cửa XH", Tb(gc.CuaXH, v => gc.CuaXH = v))));
        denField = F(IsXe(p) ? "Xe đến" : "Cont đến", Tb(gc.ContDen, v => gc.ContDen = v)); diField = F(IsXe(p) ? "Xe đi" : "Cont đi", Tb(gc.ContDi, v => gc.ContDi = v));
        _side.Children.Add(P(denField, diField));
        _side.Children.Add(F("Người báo", Tb(gc.NguoiBao, v => gc.NguoiBao = v)));
        // --- tổng + lỗi
        _side.Children.Add(SideHead("Tổng"));
        _side.Children.Add(_totals);
        _err.Margin = new Thickness(0, 6, 0, 0); _side.Children.Add(_err);
        // --- bên trái (1.190): MỘT lưới duy nhất như trang Excel — mọi mặt hàng nối tiếp nhau, dòng tổng vàng sau mỗi mặt hàng
        var bar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 6) };
        if (_edit)
        {
            if (p.Mh.Count < XuatKhauLayout.NB)
                bar.Children.Add(Btn("➕ Thêm mặt hàng", async () => { p.Mh.Add(new MatHang()); _dirty = true; ShowEditor(); await Task.CompletedTask; }));
            var del = new Button { Content = "Xóa mặt hàng ▾", Padding = new Thickness(10, 4) }; del.Classes.Add("danger");
            var menu = new ContextMenu();
            for (var i = 0; i < p.Mh.Count; i++)
            {
                var bi = i; var mi = new MenuItem { Header = $"Mặt hàng {bi + 1}" + (p.Mh[bi].Ten.Length > 0 ? " · " + p.Mh[bi].Ten : "") };
                mi.Click += async (_, _) =>
                {
                    var m = p.Mh[bi];
                    if (UsedBlock(m) && !await Ui.Confirm(this, $"Xóa mặt hàng {bi + 1}" + (m.Ten.Length > 0 ? $" ({m.Ten})" : "") + "?", "Xóa mặt hàng", "Xóa")) return;
                    p.Mh.Remove(m); if (p.Mh.Count == 0) p.Mh.Add(new MatHang()); _dirty = true; ShowEditor();
                };
                menu.Items.Add(mi);
            }
            del.Click += (_, _) => menu.Open(del);
            bar.Children.Add(del);
        }
        var sheet = BuildSheet(p);
        if (_foot.Parent is Panel old) old.Children.Remove(_foot);   // dựng lại khung soạn: thanh tổng dùng lại, gỡ khỏi khung cũ trước
        var dock = new DockPanel();
        DockPanel.SetDock(_foot, Dock.Bottom); dock.Children.Add(_foot);
        DockPanel.SetDock(bar, Dock.Top); dock.Children.Add(bar);
        dock.Children.Add(sheet);
        _main.Child = dock;
        _loading = false;
        RefreshAll();
    }

    private static TextBlock SideHead(string t) => new() { Text = t, FontWeight = FontWeight.Bold, FontSize = 13, Foreground = Dark, Margin = new Thickness(0, 8, 0, 4) };

    // ---- 1.190: một lưới chung. Cột 0 = loại dòng ("S" = dòng tổng của mặt hàng, còn lại = dòng dữ liệu); mỗi mặt hàng = các dòng dữ liệu + 1 dòng trống cuối + dòng tổng.
    // Tên / Mã / Lô / LSX / Sản xuất của mặt hàng nằm ở dòng ĐẦU của nhóm (các dòng sau khóa, tô xám).
    private const int CK = 0, CTen = 1, CMa = 2, CLo = 3, CLsx = 4, CSx = 5, CDate = 6, CSize = 7, CPack = 8, CKien = 9, CMks = 10, CNt = 11, CNet = 12, CKg = 13, CMr = 14, CLast = 14;   // 1.222: Mã riêng đứng cuối
    private int[] _gIdx = Array.Empty<int>();   // dòng → số thứ tự mặt hàng
    private bool _syncing;

    private static GridColumn[] SheetCols() => new[]
    {
        new GridColumn("k", "", 0) { ReadOnly = true },
        new GridColumn("ten", "Tên hàng", 96), new GridColumn("ma", "Mã hàng", 136), new GridColumn("lo", "Mã lô hàng", 92), new GridColumn("lsx", "LSX", 64), new GridColumn("sx", "SX", 36),
        new GridColumn("date", "DATE", 84), new GridColumn("size", "Size", 48),
        new GridColumn("packing", "Packing", 98), new GridColumn("kien", "Kiện", 48, "number"), new GridColumn("mks", "MKS", 44),
        new GridColumn("nettay", "NET tay", 52, "number"), new GridColumn("net", "NET/kiện", 52, "number") { ReadOnly = true }, new GridColumn("kg", "Kg", 68, "number") { ReadOnly = true },
        new GridColumn("mr", "Mã riêng", 62),
    };

    private static bool BlankRow(string[] r) { for (var c = CDate; c <= CNt; c++) if (!string.IsNullOrWhiteSpace(r[c])) return false; return string.IsNullOrWhiteSpace(r[CMr]); }

    private static List<string[]> SheetRows(Phieu p)
    {
        var rows = new List<string[]>();
        foreach (var m in p.Mh)
        {
            var start = rows.Count;
            foreach (var d in m.DongList) rows.Add(new[] { "", "", "", "", "", "", d.Date, d.Size, d.Packing, d.Kien, d.Mks, d.NetTay, "", "", d.Ma });
            if (rows.Count == start || !BlankRow(rows[^1])) rows.Add(new string[CLast + 1]);
            var f = rows[start]; f[CTen] = m.Ten; f[CMa] = m.Ma; f[CLo] = m.Lo; f[CLsx] = m.Lsx; f[CSx] = m.Sx;
            var tong = new string[CLast + 1]; tong[CK] = "S"; rows.Add(tong);
        }
        foreach (var r in rows) for (var c = 0; c < r.Length; c++) r[c] ??= "";
        return rows;
    }

    private void Reindex(GridModel gm)
    {
        _gIdx = new int[gm.RowCount]; var g = 0;
        for (var r = 0; r < gm.RowCount; r++) { _gIdx[r] = g; if (gm.Get(r, CK) == "S") g++; }
    }
    private static bool IsFirst(GridModel gm, int r) => r == 0 || gm.Get(r - 1, CK) == "S";

    private Control BuildSheet(Phieu p)
    {
        var gm = new GridModel { ReadOnly = !_edit };
        gm.Load(SheetCols(), SheetRows(p));
        Reindex(gm);
        var yellow = AppTheme.Brush("#FFF4C2"); var tint = AppTheme.Brush("#E6F0FC"); var grey = AppTheme.Brush("#F1F3F6");
        var grid = new SheetGrid(gm) { SpareRows = 0, MinRows = 0, Filterable = false, ShowTotals = false, Sortable = false, CanEnlarge = false, RowChecks = false };
        gm.CellLocked = (r, c) => c == CK || gm.Get(r, CK) == "S" || (c is >= CTen and <= CSx && !IsFirst(gm, r));
        grid.CellBackground = (r, c) =>
        {
            if (r < 0 || r >= gm.RowCount) return null;
            if (gm.Get(r, CK) == "S") return yellow;
            if (c is >= CTen and <= CSx) return IsFirst(gm, r) ? tint : grey;
            return null;
        };
        grid.RowBold = r => r >= 0 && r < gm.RowCount && gm.Get(r, CK) == "S";
        grid.Display = (r, c, raw) =>
        {
            if (r < 0 || r >= gm.RowCount) return raw;
            if (gm.Get(r, CK) == "S")
            {
                var gi = r < _gIdx.Length ? _gIdx[r] : -1;
                if (_cur is null || gi < 0 || gi >= _cur.Mh.Count) return "";
                var rows = _cur.Mh[gi].DongList.Where(UsedRow).ToList();
                return c switch
                {
                    CTen => $"Tổng MH {gi + 1}",
                    CMa => $"{rows.Count} dòng",
                    CKien => Fmt(rows.Sum(d => N0(d.Kien))),
                    CKg => Fmt(rows.Sum(d => RowNet(d) is { } n ? n * N0(d.Kien) : 0)),
                    _ => "",
                };
            }
            if (c is not (CNet or CKg)) return raw;
            var dg = RowOf(gm, r);
            if (!UsedRow(dg)) return "";
            var net = RowNet(dg);
            if (net is null) return c == CNet ? "?" : "";
            return c == CNet ? Fmt(net.Value) : Fmt(net.Value * N0(dg.Kien));
        };
        gm.Changed += () =>
        {
            if (_loading || _syncing) return;
            _syncing = true;
            try { SyncSheet(p, gm); } finally { _syncing = false; }
            Dirty();
        };
        _blocks.Clear(); foreach (var m in p.Mh) _blocks.Add((m, gm));
        return grid;
    }

    /// <summary>Chép lưới → phiếu (giữ NET từ tồn kho + trường lạ của dòng cũ theo vị trí trong mặt hàng), rồi bảo đảm mỗi mặt hàng còn 1 dòng trống cuối.</summary>
    /// <summary>
    /// 1.217: dòng trống GIỮA mặt hàng (vd sau khi bấm Delete xóa nội dung 1 dòng) bị gỡ hẳn — chỉ giữ 1 dòng trống cuối mỗi mặt hàng để gõ tiếp.
    /// Dòng đầu mặt hàng mang Tên / Mã / Lô / LSX / SX: nếu bị xóa trống thì các ô đó dời sang dòng kế tiếp.
    /// </summary>
    private static void CompactBlankRows(GridModel gm)
    {
        var start = 0;
        for (var r = 0; r <= gm.RowCount; r++)
        {
            if (r < gm.RowCount && gm.Get(r, CK) != "S") continue;
            // khối dữ liệu [start, r): dòng cuối là dòng trống để gõ tiếp, các dòng trước đó mà trống hết thì gỡ
            var n = r - start;
            if (n >= 2)
            {
                var drop = new List<int>();
                for (var i = start; i < r - 1; i++)
                {
                    var row = new string[CLast + 1]; for (var c = 0; c < row.Length; c++) row[c] = gm.Get(i, c);
                    if (BlankRow(row)) drop.Add(i);
                }
                if (drop.Count > 0)
                {
                    var head = new string[CSx - CTen + 1]; for (var c = CTen; c <= CSx; c++) head[c - CTen] = gm.Get(start, c);
                    var lock0 = gm.CellLocked; gm.CellLocked = null;   // dòng nào cũng có ô khóa (cột loại dòng) nên DeleteRows thường không gỡ được
                    try
                    {
                        for (var k = drop.Count - 1; k >= 0; k--) gm.DeleteRows(drop[k], drop[k]);
                        if (drop.Contains(start)) gm.SetCells(Enumerable.Range(CTen, CSx - CTen + 1).Select(c => (start, c, head[c - CTen])), force: true);
                    }
                    finally { gm.CellLocked = lock0; }
                    r -= drop.Count;
                }
            }
            start = r + 1;
        }
    }

    private void SyncSheet(Phieu p, GridModel gm)
    {
        CompactBlankRows(gm);
        var g = -1; var j = 0; MatHang? cur = null; List<Dong> old = new(), res = new();
        void Close() { if (cur is not null) cur.DongList = res.Count > 0 ? res : new List<Dong> { new() }; cur = null; }
        var lastData = new List<int>();   // dòng dữ liệu cuối của từng mặt hàng
        for (var r = 0; r < gm.RowCount; r++)
        {
            if (gm.Get(r, CK) == "S") { Close(); continue; }
            if (cur is null)
            {
                g++; if (g >= p.Mh.Count) break;
                cur = p.Mh[g]; old = cur.DongList; res = new List<Dong>(); j = 0; lastData.Add(r);
                cur.Ten = gm.Get(r, CTen); cur.Ma = gm.Get(r, CMa); cur.Lo = gm.Get(r, CLo); cur.Lsx = gm.Get(r, CLsx);
                var sx = gm.Get(r, CSx).Trim().ToUpperInvariant(); cur.Sx = sx is "AA" or "TP" ? sx : "";
            }
            else lastData[^1] = r;
            var d = RowOf(gm, r);
            var used = UsedRow(d) || d.Ma.Trim().Length > 0 || d.NetTay.Trim().Length > 0;
            if (used)
            {
                if (j < old.Count) { d.NetTon = old[j].NetTon; d.NetPk = old[j].NetPk; d.NoSize = old[j].NoSize; d.Extra = old[j].Extra; }
                res.Add(d);
            }
            j++;
        }
        Close();
        // mỗi mặt hàng luôn còn 1 dòng trống cuối: chèn từ dưới lên để chỉ số không lệch
        for (var i = lastData.Count - 1; i >= 0; i--)
        {
            var r = lastData[i]; var row = new string[CLast + 1]; for (var c = 0; c < row.Length; c++) row[c] = gm.Get(r, c);
            if (!BlankRow(row)) gm.InsertRows(r + 1, 1);
        }
        Reindex(gm);
        RefreshAll();
    }

    private static string Fmt(double d) => d.ToString("#,0.###", Ui.Vi);
    private static double N0(string? s) => Num(s) is { } d && !double.IsNaN(d) ? d : 0;
    private static Dong RowOf(GridModel gm, int r) => new()
    {
        Date = gm.Get(r, CDate), Size = gm.Get(r, CSize), Ma = gm.Get(r, CMr), Packing = gm.Get(r, CPack), Kien = gm.Get(r, CKien), Mks = gm.Get(r, CMks), NetTay = gm.Get(r, CNt),
    };

    // ------------------------------------------------------------------ cập nhật số / email

    private void AutoNumber()
    {
        if (_cur is null || _soBox is null) return;
        if (RefreshNumbers(Svc.List, _cur)) { _loading = true; _soBox.Text = _cur.SoPhieu; if (_o40Box is not null) _o40Box.Text = _cur.O40; _loading = false; }
    }

    private void RefreshTitle()
    {
        var so = _cur is null ? "" : _cur.SoPhieu.Trim().Length > 0 ? _cur.SoPhieu.Trim() : "(chưa có số)";
        _curTitle.Text = _cur is null ? "" : (_cur.Id.Length == 0 ? "Phiếu xuất khẩu mới · " : "Phiếu xuất khẩu · ") + so + (_cur.Lsx.Length > 0 ? " · LSX " + _cur.Lsx : "");
    }

    private void RefreshAll()
    {
        RefreshTitle();
        if (_cur is null) { _totals.Text = ""; _err.IsVisible = false; _errPill.IsVisible = false; _savedPill.IsVisible = false; _save.IsEnabled = false; _exp.IsEnabled = false; _copy.IsEnabled = false; return; }
        _save.IsEnabled = _edit; _exp.IsEnabled = _export; _copy.IsEnabled = true;
        var t = TotalsOf(_cur); var unit = _cur.DonVi == "bdl" ? "bdl" : "kiện";
        var nDong = _cur.Mh.Sum(mh => mh.DongList.Count(UsedRow));
        _footText.Text = $"Tổng cả phiếu · {_cur.Mh.Count} mặt hàng · {nDong} dòng · {t.Kien:#,0.##} {unit} · {t.Kg:#,0.00} kg";
        _totals.Text = $"{t.Kien:#,0.##} {unit} · {t.Kg:#,0.00} kg\nAn An {t.Aa:#,0.##} · Thuận Phước {t.Tp:#,0.##}" + (t.Kien > 0 ? "\n" + DocSo(t.Kien) + " " + unit : "");
        var errs = Validate(Clone(_cur));
        _err.IsVisible = errs.Count > 0;
        _err.Text = errs.Count == 0 ? "" : "Cần sửa trước khi xuất file:\n• " + string.Join("\n• ", errs.Take(8)) + (errs.Count > 8 ? $"\n(+{errs.Count - 8} lỗi nữa)" : "");
        _errPill.IsVisible = errs.Count > 0;
        _errText.Text = $"⚠ {errs.Count} lỗi cần sửa";
        ToolTip.SetTip(_errPill, _err.Text);
        _savedPill.IsVisible = true;
        if (_dirty) { _savedText.Text = "● Chưa lưu"; PhieuShell.SetPill(_savedPill, "warn"); }
        else if (_cur.Id.Length > 0) { _savedText.Text = "Đã lưu"; PhieuShell.SetPill(_savedPill, "ok"); }
        else { _savedText.Text = "Phiếu mới"; PhieuShell.SetPill(_savedPill, "info"); }
        if (_dirty && _status.Text?.StartsWith("Đã ") == true) _status.Text = "";
    }

    private async Task ShowMail()
    {
        if (_cur is null) return;
        var box = new TextBox { Text = EmailText(_cur), IsReadOnly = true, AcceptsReturn = true, FontFamily = new FontFamily("Consolas, Cascadia Mono, monospace"), FontSize = 12.5, TextWrapping = TextWrapping.NoWrap, Height = 420 };
        var copy = new Button { Content = "Copy email", Classes = { "primary" } };
        var close = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel(); body.Children.Add(box); body.Children.Add(Ui.Buttons(close, copy));
        var w = Ui.Dialog("Nội dung email", body, 760);
        copy.Click += async (_, _) => { await CopyMail(); w.Close(); };
        close.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
    }


    // ------------------------------------------------------------------ thao tác

    private async Task DoSave()
    {
        if (_cur is null) return;
        try
        {
            if (_cur.SoPhieu.Trim().Length == 0) { await Ui.Message(this, "Chưa nhập Số phiếu."); return; }
            var saved = await Task.Run(() => Svc.Save(_cur));
            _cur = Clone(saved); _dirty = false;
            RenderList(saved.Id);
            ShowEditor();
            _status.Text = "Đã lưu phiếu " + saved.SoPhieu + " (" + DateTime.Now.ToString("HH:mm:ss") + ")";
            var nhac = NhacCuoiPhieu(saved);   // 1.462: lưu xong mới nhắc — không chặn
            if (nhac.Count > 0) await Ui.Message(this, "Phiếu đã được lưu. Phần Cuối phiếu còn chưa nhập:\n• " + string.Join("\n• ", nhac), "Nhắc nhở");
        }
        catch (SheetConflictException)
        {
            await Ui.Message(this, "Dữ liệu vừa được máy khác sửa nên phiếu CHƯA được lưu (để không ghi đè). Bấm Đóng để tải bản mới nhất rồi lưu lại.", "Máy khác vừa sửa");
            await LoadAsync();
        }
        catch (BusinessException e) { await Ui.Message(this, e.Message, "Không thực hiện được"); }
        catch (Exception e) { await Ui.Message(this, Ui.Describe(e), "Lỗi"); }
    }

    private async Task DoDelete()
    {
        if (_cur is null || _cur.Id.Length == 0) return;
        if (!await Ui.Confirm(this, $"Xóa phiếu {_cur.SoPhieu}? Không khôi phục được.", "Xóa phiếu", "Xóa")) return;
        var id = _cur.Id;
        if (await Ui.Run(this, () => Svc.Delete(id))) { _cur = null; _dirty = false; RenderList(""); ShowEditor(); ShowFull(null); _listInfo.Text = "Đã xóa phiếu · " + _listInfo.Text; }
    }

    private async Task DoExport()
    {
        if (_cur is null) return;
        var errs = Validate(Clone(_cur));
        if (errs.Count > 0) { await Ui.Message(this, string.Join("\n", errs.Take(6)) + (errs.Count > 6 ? $"\n(+{errs.Count - 6} lỗi nữa)" : ""), "Phiếu chưa đủ để xuất"); return; }
        if (IsXe(_cur))
        {   // 1.384: phiếu xuất bằng xe — không cần số cont, chỉ nhắc khi thiếu số xe
            if (_cur.Xe.SoXe.Trim().Length == 0 && !await Ui.Confirm(this, "Phiếu xuất bằng XE nhưng chưa có SỐ XE.\n\nXuất file vẫn được; bấm “Vẫn xuất” để tiếp tục, “Đóng” để quay lại nhập.", "Thiếu số xe", "Vẫn xuất")) return;
        }
        else if (_cur.Xe.Cont.Trim().Length == 0 && !await Ui.Confirm(this, "Phiếu chưa có SỐ CONT.\n\nNếu xuất bằng xe (không có cont), chọn Loại cont = «Xe».\nXuất file vẫn được; bấm “Vẫn xuất” để tiếp tục, “Đóng” để quay lại nhập.", "Thiếu số cont", "Vẫn xuất")) return;
        var cur = Clone(_cur);
        var path = await Ui.SaveFile(this, "Xuất Phiếu xuất kho", FileName(cur), "xlsm", "Excel có macro (.xlsm)");
        if (path is null) return;
        if (await Ui.Run(this, () => Svc.Export(cur, path)))
        {
            _status.Text = "Đã xuất " + Path.GetFileName(path);
            if (cur.Id.Length > 0) RenderList(cur.Id);
            Ui.Exported(this, path);
        }
    }

    // ------------------------------------------------------------------ List sản xuất (PDF / Excel / kho theo LSX)

    private async Task ListDialog()
    {
        if (_cur is null || !_edit) return;
        var p = _cur;
        ListData? data = null; var fileName = "";
        var info = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, FontWeight = FontWeight.SemiBold, Foreground = Dark };
        var warn = new TextBlock { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = Warn, MaxHeight = 130 };
        var gm = new GridModel();
        var grid = new SheetGrid(gm) { SpareRows = 0, Height = 230 };
        var chkAppend = new CheckBox { Content = "THÊM vào phiếu (giữ mặt hàng của LSX khác — cont ghép nhiều LSX); bỏ tích = thay toàn bộ mặt hàng", FontSize = 12.5, IsChecked = p.Mh.Any(UsedBlock) };
        var chkSave = new CheckBox { Content = "Lưu List vào kho theo số LSX (lần sau gõ LSX là điền lại, khỏi nạp PDF)", FontSize = 12.5, IsChecked = true };
        var go = new Button { Content = "Đưa vào phiếu", Classes = { "primary" }, IsEnabled = false };
        var close = new Button { Content = "Đóng", IsCancel = true };
        var savedBox = new ComboBox { Width = 380, FontSize = 12.5, ItemsSource = Svc.Lists.Select(x => $"LSX {x.Lsx} · {x.Khach} · {x.Data.Rows.Count} ngày × {x.Data.Sizes.Count} size").ToList(), PlaceholderText = Svc.Lists.Count == 0 ? "(kho List đang trống)" : "Dùng List đã lưu…" };

        void Show(ListData d, string src, ListData? prefill)
        {
            data = d; fileName = src;
            if (prefill is not null)   // giữ Tên hàng / Mã hàng / Mã lô đã gán ở bản lưu cũ cho size trùng tên
                foreach (var z in d.Sizes) if (prefill.Sizes.FirstOrDefault(o => o.Size == z.Size) is { } o) { if (z.Ten.Length == 0) z.Ten = o.Ten; if (z.Ma.Length == 0) z.Ma = o.Ma; if (z.Lo.Length == 0) z.Lo = o.Lo; }
            info.Text = d.Ok
                ? $"LSX {(d.Lsx.Length > 0 ? d.Lsx : "(không thấy)")} · khách {(d.Khach.Length > 0 ? d.Khach : "(không thấy)")} · {d.Rows.Count} ngày × {d.Sizes.Count} size · tổng {d.Rows.Sum(r => r.Qty.Values.Sum()):#,0.##} {(d.DonVi.Length > 0 ? d.DonVi : "kiện")}" + (d.Layout == "product" ? " · bố cục sản phẩm theo cột" : " · bố cục bảng ngày × size")
                : "Chưa đọc được List.";
            warn.Text = d.Warnings.Count > 0 ? string.Join("\n", d.Warnings.Select(w => "⚠ " + w)) : "";
            gm.Load(new[]
            {
                new GridColumn("size", "Size", 90) { ReadOnly = true }, new GridColumn("ten", "Tên hàng (gom các size cùng tên thành 1 mặt hàng)", 290), new GridColumn("ma", "Mã hàng", 190), new GridColumn("lo", "Mã số lô", 100),
                new GridColumn("kien", "Tổng kiện", 80, "number") { ReadOnly = true }, new GridColumn("pack", "Packing (từ List)", 130) { ReadOnly = true }, new GridColumn("code", "Code mã hoá của khách", 170) { ReadOnly = true },
            }, d.Sizes.Select(z => new[] { z.Size, z.Ten, z.Ma, z.Lo, d.Rows.Sum(r => r.Qty.GetValueOrDefault(z.Size)).ToString("0.###", Ui.Vi), d.PackingBy.GetValueOrDefault(z.Size) ?? d.Packing, z.CodeMaHoa }));
            grid.Refresh();
            go.IsEnabled = d.Ok;
        }
        string? srcPath = null;
        async Task PickFile()
        {
            var top = TopLevel.GetTopLevel(this); if (top is null) return;
            var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
            {
                Title = "Chọn List sản xuất của khách (PDF hoặc Excel)", AllowMultiple = false,
                FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("List sản xuất (PDF, Excel)") { Patterns = new[] { "*.pdf", "*.xlsx", "*.xlsm" } } },
            });
            if (files.Count == 0 || Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is not { } path) return;
            info.Text = "Đang đọc…";
            ListData? d = null;
            try { d = await Task.Run(() => Svc.ReadList(path)); }
            catch (BusinessException e) { info.Text = ""; warn.Text = e.Message; return; }
            catch (Exception e) { info.Text = ""; warn.Text = Ui.Describe(e); return; }
            Show(d, Path.GetFileName(path), Svc.FindList(d.Lsx)?.Data);
            srcPath = path.EndsWith(".pdf", StringComparison.OrdinalIgnoreCase) ? null : path;   // 1.436: file Excel gốc lưu khi đưa List vào phiếu
        }
        savedBox.SelectionChanged += (_, _) =>
        {
            if (savedBox.SelectedIndex < 0 || savedBox.SelectedIndex >= Svc.Lists.Count) return;
            var rec = Svc.Lists[savedBox.SelectedIndex];
            Show(ListSx.FromJson(ListSx.ToJson(rec.Data))!, rec.File, null);
            chkSave.IsChecked = false; srcPath = null;
        };
        var pick = new Button { Content = "📂 Chọn file PDF / Excel…", Classes = { "primary" } }; pick.Click += async (_, _) => await PickFile();
        var top1 = new WrapPanel { ItemSpacing = 8, LineSpacing = 4 }; top1.Children.Add(pick); top1.Children.Add(new TextBlock { Text = "hoặc", VerticalAlignment = VerticalAlignment.Center }); top1.Children.Add(savedBox);
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = "Đọc List sản xuất của khách → các dòng DATE × size × số kiện của phiếu. Cột size được nhận theo vị trí trong file; điều gì không chắc thì báo cảnh báo, không đoán. Điền Tên hàng / Mã hàng / Mã lô cho từng size (Packing tự lấy từ List hoặc từ mã hàng 21 ký tự).", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
        body.Children.Add(top1); body.Children.Add(info); body.Children.Add(warn); body.Children.Add(Framed(grid));
        body.Children.Add(chkAppend); body.Children.Add(chkSave); body.Children.Add(Ui.Buttons(close, go));
        var w = Ui.Dialog("Nạp List sản xuất vào phiếu", body, 980);
        var doIt = false;
        go.Click += (_, _) => { doIt = true; w.Close(); };
        close.Click += (_, _) => w.Close();
        if (Svc.FindList(p.Lsx) is { } pre) { var ix = Svc.Lists.IndexOf(pre); savedBox.SelectedIndex = ix; }
        await Ui.Show(this, w);
        if (!doIt || data is null) return;
        for (var i = 0; i < data.Sizes.Count; i++) { data.Sizes[i].Ten = gm.Get(i, 1).Trim(); data.Sizes[i].Ma = gm.Get(i, 2).Trim(); data.Sizes[i].Lo = gm.Get(i, 3).Trim(); }
        var d2 = data; var app = chkAppend.IsChecked == true; var save = chkSave.IsChecked == true; var fn = fileName;
        ListSxApply.ApplyResult res = new(false, new());
        try
        {
            res = await Task.Run(() => Svc.ApplyList(p, d2, app));
            if (res.Ok && save)
            {
                try { await Task.Run(() => Svc.SaveListData(d2, fn)); }
                catch (BusinessException e) { res.Notes.Add("⚠ Chưa lưu List vào kho: " + e.Message); }
            }
        }
        catch (BusinessException e) { await Ui.Message(this, e.Message, "Không thực hiện được"); return; }
        catch (Exception e) { await Ui.Message(this, Ui.Describe(e), "Lỗi"); return; }
        if (!res.Ok) { await Ui.Message(this, string.Join("\n", res.Notes), "Chưa đưa được List vào phiếu"); return; }
        KhoLanh.Core.NapGoc.NapGocService.Luu(srcPath, PhieuKhoService.Db, "Phiếu kho · List sản xuất", PhieuKhoService.PermKey);   // 1.436
        RefreshNumbers(Svc.List, p);
        _dirty = true; ShowEditor();
        _status.Text = $"Đã đưa List vào phiếu: {res.SoMatHang} mặt hàng, {res.SoDong} dòng DATE, {res.TongKien:#,0.##} {(p.DonVi == "bdl" ? "bdl" : "kiện")}.";
        if (res.Notes.Count > 0) await Ui.Message(this, string.Join("\n\n", res.Notes), "Lưu ý khi nạp List");
    }

    private async Task DoThongKe()
    {
        var def = _cur is { Ngay.Length: >= 7 } ? _cur.Ngay[..7] : DateTime.Today.ToString("yyyy-MM");
        var ans = await Ui.Prompt(this, "Tháng cần thống kê (yyyy-mm). Tính theo ngày xuất của các phiếu xuất khẩu ĐÃ LƯU:", "Thống kê xuất khẩu theo tháng", def);
        if (ans is null) return;
        var mk = ans.Trim();
        var path = await Ui.SaveFile(this, "Xuất thống kê tháng", ThongKeThang.FileName(System.Text.RegularExpressions.Regex.IsMatch(mk, @"^\d{4}-\d{2}$") ? mk : def), "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.Run(this, () => Svc.ExportThongKe(mk, path)))
        {
            var d = Svc.ThongKe(mk);
            _status.Text = $"Đã xuất {Path.GetFileName(path)} — {d.Groups.Count} phiếu, {d.TongThang:#,0.##} kiện.";
            Ui.Exported(this, path);
        }
    }

    private async Task CopyMail()
    {
        if (_cur is null) return;
        var text = EmailText(_cur);
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) { await cb.SetTextAsync(text); _status.Text = "Đã copy nội dung email — dán vào thư (Ctrl+V)."; }
    }

    private async Task PasteXe()
    {
        if (_cur is null) return;
        var box = new TextBox { AcceptsReturn = true, TextWrapping = TextWrapping.Wrap, Height = 240, PlaceholderText = "Dán email có các dòng: Họ tên tài xế: … / Số điện thoại: … / Số xe: … / Số cont: … / Số seal: … / Số booking: … / Nhiệt độ cài đặt cont: …" };
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) { try { var t = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(cb); if (!string.IsNullOrWhiteSpace(t) && t.Contains(':')) box.Text = t; } catch { } }
        var msg = new TextBlock { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 6, 0, 0) };
        var ok = new Button { Content = "Nhận thông tin xe", Classes = { "primary" }, IsDefault = false };
        var close = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel();
        body.Children.Add(new TextBlock { Text = "Dán nội dung email “Thông tin xe” — app tách 7 mục (tài xế, SĐT, số xe, cont, seal, booking, nhiệt độ). Thư viết khác mẫu (Xe:, Cont:, Seal:, TX…) cũng đọc được; mục nào không thấy thì báo THIẾU.", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
        body.Children.Add(box); body.Children.Add(msg); body.Children.Add(Ui.Buttons(close, ok));
        var w = Ui.Dialog("Dán email thông tin xe", body, 640);
        var applied = false;
        ok.Click += (_, _) =>
        {
            var r = ApplyXeEmail(_cur, box.Text);
            msg.Text = r.Found.Count > 0 ? $"Đã nhận {r.Found.Count}/7 mục" + (r.Missing.Count > 0 ? " — thiếu: " + string.Join(", ", r.Missing) : " ✓") : "Không thấy mục nào — kiểm tra nội dung email.";
            if (r.Found.Count > 0) applied = true;
        };
        close.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        if (applied) { _dirty = true; ShowEditor(); }
    }
}
