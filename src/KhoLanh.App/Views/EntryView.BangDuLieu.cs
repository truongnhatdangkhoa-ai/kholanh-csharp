using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>1.299: tab «Bảng dữ liệu» — số liệu của mọi trang đã nhập, gộp theo từng loại mẫu (chỉ xem + xuất Excel).</summary>
public partial class EntryView
{
    private readonly GridModel _bdlModel = new();
    private SheetGrid _bdlGrid = null!;
    private ComboBox _bdlTpl = null!;
    private TextBlock _bdlInfo = null!;
    private Button _bdlExport = null!;
    private List<EntryService.Aggregated> _bdl = new();
    private List<double> _bdlCho = new();
    private static readonly Avalonia.Media.IBrush BdlChoBg = AppTheme.Brush("#EEEBFC");
    private bool _bdlSync;
    private CheckBox _bdlOnly = null!, _bdlEdit = null!;
    private ComboBox _bdlKho = null!, _bdlKhu = null!, _bdlDay = null!;   // 1.312: lọc theo Kho / Khu / Dãy của Sơ đồ kho
    private Button _bdlSave = null!, _bdlExportSplit = null!, _bdlHoan = null!;
    private List<string[]> _bdlBase = new();   // 1.311: bản gốc từng dòng đang hiện — so với bảng để biết ô nào đã sửa
    private List<(string PageId, int Row)> _bdlOrigin = new();   // 1.310: nguồn của từng dòng đang hiện
    private List<string[]> _bdlShown = new();
    private static readonly Avalonia.Media.IBrush BdlEditBg = AppTheme.Brush("#E3F4EA");
    private static readonly Avalonia.Media.IBrush BdlWarnBg = AppTheme.Brush("#FFF2D6");

    // 1.323: dòng đã xuất = có mã hàng và Số lượng xuất > 0 (nhập tay) → biểu tượng «hộp mũi tên ra» cạnh số dòng, không tô đỏ nữa
    private bool BdlXuatRow(int r) => r >= 0 && r < _bdlModel.RowCount && XuatKk.IsXuat(_bdlModel.Columns, c => _bdlModel.Get(r, c));

    private async void OnBdlHoanXuat(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var sel = _bdlGrid.PickedRows.Where(r => BdlXuatRow(r) && r < _bdlOrigin.Count && _bdlOrigin[r].PageId.Length > 0).Distinct().ToList();
        if (sel.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) các dòng đã xuất (dòng mờ) rồi bấm «Hoàn xuất».", "Hoàn xuất"); return; }
        var why = await Ui.Prompt(this, $"Hoàn xuất {sel.Count} dòng: xóa Số lượng xuất và Ngày xuất ở trang nguồn, dòng được mở khóa.\nNhập lý do (ghi vào nhật ký):", "Hoàn xuất");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do hoàn xuất.", "Hoàn xuất"); return; }
        if (_dirty && !await SaveAsync(quiet: true)) return;
        int n;
        try { n = await Task.Run(() => Svc.HoanXuat(sel.Select(r => _bdlOrigin[r]), why)); }
        catch (SheetConflictException) { await Ui.Message(this, "Có trang vừa bị máy khác sửa. Bấm «Làm mới» rồi thử lại.", "Hoàn xuất"); return; }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Hoàn xuất"); return; }
        _bdlInfo.Text = $"Đã hoàn xuất {n} dòng";
        if (_page is not null) ReloadList(_page.Id);
        BdlReload();
    }

    private string? BdlExportedTip(string[] row)
    {
        int Col(Func<string, bool> f) => _bdlModel.Columns.FindIndex(x => f((x.Header ?? "").Trim().ToLowerInvariant()));
        var ma = Col(h => h == "mã hàng"); var xu = Col(h => h.StartsWith("số lượng xuất"));
        if (ma < 0 || xu < 0 || Math.Max(ma, xu) >= row.Length || string.IsNullOrWhiteSpace(row[ma])) return null;
        if (!(Ui.TryParseNumber(row[xu], out var x) && x > 0)) return null;
        var nx = Col(h => h.StartsWith("ngày xuất"));
        return nx >= 0 && nx < row.Length && row[nx].Trim().Length > 0 ? "Đã xuất ngày " + row[nx].Trim() : "Đã xuất";
    }

    private void BuildBangDuLieuTab()
    {
        _bdlTpl = new ComboBox { MinWidth = 260, VerticalAlignment = VerticalAlignment.Center };
        _bdlTpl.SelectionChanged += (_, e) => { if (!_bdlSync && ReferenceEquals(e.Source, _bdlTpl)) BdlShow(); };
        var refresh = new Button { Content = "Làm mới" };
        refresh.Click += async (_, _) => { if (BdlChanges().Count > 0 && !await Ui.Confirm(this, "Bỏ các ô đã sửa chưa lưu và tải lại?", "Làm mới", "Bỏ và tải lại")) return; BdlReload(); };
        _bdlExport = new Button { Content = "Xuất Excel" };
        _bdlExport.IsVisible = Svc.CanExport;
        _bdlExport.Click += OnBdlExport;
        _bdlExportSplit = new Button { Content = "Xuất tách theo Kho / Khu / Dãy", IsVisible = Svc.CanExport };
        _bdlExportSplit.Click += OnBdlExportSplit;
        _bdlOnly = new CheckBox { Content = "Chỉ dòng trùng vị trí", VerticalAlignment = VerticalAlignment.Center };
        _bdlOnly.IsCheckedChanged += (_, _) => { if (!_bdlSync) BdlShow(); };
        _bdlEdit = new CheckBox { Content = "Cho phép sửa", VerticalAlignment = VerticalAlignment.Center, IsVisible = Svc.CanEdit };
        _bdlEdit.IsCheckedChanged += (_, _) => { _bdlModel.ReadOnly = _bdlEdit.IsChecked != true; _bdlGrid.Refresh(); BdlRefreshState(); };
        _bdlSave = new Button { Content = "Lưu về các trang", IsVisible = false };
        _bdlSave.Classes.Add("primary");
        _bdlSave.Click += OnBdlSave;
        _bdlHoan = new Button { Content = "↩ Hoàn xuất…", IsVisible = false };
        _bdlHoan.Click += OnBdlHoanXuat;
        ComboBox LocBox() { var c = new ComboBox { MinWidth = 150, VerticalAlignment = VerticalAlignment.Center }; c.SelectionChanged += (_, e) => { if (!_bdlSync && ReferenceEquals(e.Source, c)) Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_bdlSync) BdlShow(); }); }; return c; }   // 1.319: dựng lại ô đang đổi lựa chọn NGAY trong SelectionChanged → «Index was out of range»; hoãn sang lượt sau
        _bdlKho = LocBox(); _bdlKhu = LocBox(); _bdlDay = LocBox();
        var open = new Button { Content = "Mở trang nguồn" };
        open.Click += (_, _) => BdlOpenSource();
        _bdlInfo = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        TextBlock Lbl(string t) => new() { Text = t, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
        var locBar = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8),
            Children = { Lbl("Phân loại theo Sơ đồ kho:"), Lbl("Kho"), _bdlKho, Lbl("Khu"), _bdlKhu, Lbl("Dãy"), _bdlDay } };
        var bar1 = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8),
            Children = { new TextBlock { Text = "Loại mẫu", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center }, _bdlTpl, refresh, open, _bdlOnly, _bdlEdit, _bdlHoan, _bdlSave, _bdlExport, _bdlExportSplit, _bdlInfo },
        };
        var bar = new StackPanel { Children = { bar1, locBar } };
        DockPanel.SetDock(bar, Dock.Top);
        _bdlModel.ReadOnly = true;
        _bdlModel.RowFrozen = BdlXuatRow;   // 1.327: dòng đã xuất khóa
        _bdlModel.Changed += () => BdlRefreshState();
        _bdlGrid = new SheetGrid(_bdlModel);
        _bdlGrid.TotalsRowFilter = r => !(r >= 0 && r < _bdlModel.RowCount && XuatKk.Het(_bdlModel.Columns, c => _bdlModel.Get(r, c)));   // 1.355
        _bdlGrid.DoubleTapped += (_, _) => BdlOpenSource();
        _bdlGrid.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && !e.Handled) { e.Handled = true; BdlOpenSource(); } };
        _bdlGrid.CellForeground = (r, c) => BdlXuatRow(r) ? XuatFg : null;
        _bdlGrid.CellBackground = (r, c) =>
        {
            if (r < 0 || r >= _bdlShown.Count || c >= _bdlModel.ColCount) return null;
            if (BdlXuatRow(r)) return XuatBg;
            if (r < _bdlCho.Count && _bdlCho[r] > 0) return BdlChoBg;   // 1.339: hàng đã hạ khỏi kệ, chờ xử lý
            if (r < _bdlBase.Count && c < _bdlBase[r].Length && _bdlModel.Get(r, c) != _bdlBase[r][c]) return BdlEditBg;
            var row = _bdlShown[r]; var w = _bdlModel.Columns.FindIndex(x => x.Key == EntryService.WarnCol);
            return w >= 0 && w < row.Length && row[w].Length > 0 && (c == w || _bdlModel.Columns[c].Header.Trim().Equals("Vị trí", StringComparison.CurrentCultureIgnoreCase)) ? BdlWarnBg : null;
        };
        _bdlGrid.RowMarkTip = r => r >= 0 && r < _bdlShown.Count ? BdlExportedTip(_bdlShown[r]) : null;
        var body = new DockPanel { Margin = new Thickness(0, 8, 0, 0), Children = { bar, _bdlGrid } };
        var item = new TabItem { Header = "Bảng dữ liệu", Content = body };
        Tabs.Items.Insert(Math.Min(2, Tabs.Items.Count), item);   // sau «Danh sách trang», trước «Mẫu»
        Tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, Tabs) && ReferenceEquals(Tabs.SelectedItem, item)) BdlReload(); };
    }

    // D (1.300): gộp chạy ở luồng nền (2 trang × 50.000 dòng ≈ 7 s) — trước đây đứng màn hình khi mở tab
    private int _bdlSeq;
    private async void BdlReload()
    {
        var seq = ++_bdlSeq;
        _bdlInfo.Text = "Đang gộp số liệu các trang…";
        if (_dirty) await FlushAsync();   // 1.304: trang đang sửa dở cũng vào bảng gộp
        if (seq != _bdlSeq) return;
        List<EntryService.Aggregated> got;
        try { got = await Task.Run(() => KkOnly ? Svc.AggregateByTemplate(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage) : Svc.AggregateByTemplate()); }
        catch (Exception ex) { got = new(); if (seq == _bdlSeq) _bdlInfo.Text = ex.Message; }
        if (seq != _bdlSeq) return;
        _bdl = got;
        var cur = (_bdlTpl.SelectedItem as ComboBoxItem)?.Tag as string;
        _bdlSync = true;
        try
        {
            _bdlTpl.Items.Clear();
            foreach (var a in _bdl.OrderBy(a => BdlName(a.TemplateId), StringComparer.CurrentCulture))
                _bdlTpl.Items.Add(new ComboBoxItem { Tag = a.TemplateId, Content = $"{BdlName(a.TemplateId)} ({a.Rows.Count} dòng · {a.PageCount} trang)" });
            var sel = _bdlTpl.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == cur) ?? _bdlTpl.Items.OfType<ComboBoxItem>().FirstOrDefault();
            _bdlTpl.SelectedItem = sel;
        }
        finally { _bdlSync = false; }
        BdlShow();
    }

    private string BdlName(string id) => TplNames.TryGetValue(id, out var n) ? n : id is "" or "excel" ? "Excel (nạp file)" : id;

    private EntryService.Aggregated? BdlCurrent() =>
        (_bdlTpl.SelectedItem as ComboBoxItem)?.Tag is string id ? _bdl.FirstOrDefault(a => a.TemplateId == id) : null;

    private void BdlShow()
    {
        var a = BdlCurrent();
        if (a is null) { _bdlOrigin = new(); _bdlShown = new(); _bdlModel.Load(new[] { new GridColumn("x", "Chưa có dữ liệu", 300) }, new List<string[]>()); _bdlInfo.Text = "Chưa có trang nào có dữ liệu."; return; }
        // 1.309: cột Size canh giữa như Bảng nhập liệu (trước: số «50» canh phải, chữ «41/50» canh trái → nhìn lộn xộn)
        var cols = a.Columns.Select(c => { var x = c.Clone(); if (x.Auto == "size" || x.Header.Trim().Equals("Size", StringComparison.OrdinalIgnoreCase)) x.Center = true; return x; }).ToList();
        var w = cols.FindIndex(x => x.Key == EntryService.WarnCol);
        var loc = BdlLoc(a);
        var idx = Enumerable.Range(0, a.Rows.Count).Where(i => (_bdlOnly.IsChecked != true || w < 0 || a.Rows[i][w].Length > 0) && loc(i)).ToList();
        _bdlShown = idx.Select(i => a.Rows[i]).ToList();
        _bdlOrigin = idx.Select(i => i < a.Origin.Count ? a.Origin[i] : ("", 0)).ToList();
        _bdlCho = idx.Select(i => i < a.Cho.Count ? a.Cho[i] : 0).ToList();
        _bdlOnly.IsEnabled = w >= 0;
        foreach (var c in cols) if (c.Key is EntryService.SrcCol or EntryService.WarnCol || c.Formula.Length > 0) c.ReadOnly = true;
        _bdlBase = _bdlShown.Select(r => (string[])r.Clone()).ToList();
        _bdlModel.Load(cols, _bdlShown.Select(r => (string[])r.Clone()).ToList());
        // 1.320: sửa ô ở Bảng dữ liệu cũng tự điền / chuẩn hóa như Bảng nhập liệu (vị trí gõ tắt «E.09.2.2» → «TG2.E.09.2.2», mã → Size / TL, ngày, công thức)
        _bdlModel.Derive = ch => EntryRules.Derive(cols, _bdlModel.Get, ch.Where(x => x.c < cols.Count).ToList(), Lookup, DateTime.Today, LoLookup, _vtCodes);
        _bdlGrid.SpareRows = 0;
        // 1.321: mã dạng gói (Quy cách ở Sơ đồ kho) ghi thêm số kiện sau Số lượng — «144 (24 kiện)»; chỉ HIỂN THỊ, giá trị lưu / cộng tổng vẫn là số gói
        var cSl = cols.FindIndex(x => x.Header.Trim().Equals("Số lượng", StringComparison.OrdinalIgnoreCase));
        var cMa = cols.FindIndex(x => x.Header.Trim().Equals("Mã hàng", StringComparison.OrdinalIgnoreCase));
        // 1.338: ô Số lượng giữ SỐ THUẦN (bôi đen tính tổng nhanh được); chữ kiện chỉ ở chú thích khi rê chuột, và chỉ cho mã gói (Thành phẩm tạm)
        _bdlGrid.Display = null;
        _bdlGrid.CellTip = (r, c) =>
        {
            if (r >= 0 && r < _bdlCho.Count && _bdlCho[r] > 0 && (cSl < 0 || c != cSl)) return $"⏳ Chờ xử lý (tạm gửi): {_bdlCho[r]:#,0.##} kiện đã hạ khỏi kệ, chưa xuất — kệ này coi như trống (xem Kiểm kê › Xuất kiểm kê › Chờ xử lý)";
            if (cSl < 0 || cMa < 0 || c != cSl) return null;
            try
            {
                if (!double.TryParse(_bdlModel.Get(r, cSl)?.Trim().Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var n)) return null;
                var t = App.Services.SoDo.KienText(_bdlModel.Get(r, cMa) ?? "", n);
                return t.Length == 0 ? null : $"{n:N0} gói {t}";
            }
            catch { return null; }
        };
        BdlRefreshState();
        var warn = a.DupPositions > 0 ? $" · ⚠ {a.DupPositions} vị trí trùng giữa các trang (dòng vàng)" : "";
        _bdlInfo.Text = $"{_bdlShown.Count} dòng từ {a.PageCount} trang{warn} · bấm đúp dòng để mở đúng chỗ ở trang nguồn";
    }

    /// <summary>
    /// 1.312: dựng 3 ô lọc Kho › Khu › Dãy (danh sách = Sơ đồ kho + vị trí có trong dữ liệu, kèm số dòng) giữ lựa chọn đang có,
    /// trả hàm cho biết dòng dữ liệu i có thuộc lựa chọn không. Vị trí không đọc được (sai dạng) chỉ hiện khi để «Tất cả».
    /// </summary>
    private Func<int, bool> BdlLoc(EntryService.Aggregated a)
    {
        var vt = KhoLanh.Core.KiemKe.KiemKeCore.PageCols(a.Columns.Select(c => c.Header)).GetValueOrDefault("vt", -1);
        var parts = Enumerable.Range(0, a.Rows.Count).Select(i => vt >= 0 ? KhoLanh.Core.SoDo.SoDoCore.Parse(a.Rows[i][vt]) : null).ToList();
        HashSet<string> codes;
        try { codes = App.Services.SoDo.AllCodes(); } catch { codes = new(); }
        var all = codes.Select(c => KhoLanh.Core.SoDo.SoDoCore.Parse(c)).Where(x => x is not null).Select(x => x!).ToList();
        string Sel(ComboBox b) => (b.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        string kho = Sel(_bdlKho), khu = Sel(_bdlKhu), day = Sel(_bdlDay);
        void Fill(ComboBox b, string all0, IEnumerable<string> keys, Func<string, string> label, Func<string, int> count, ref string cur)
        {
            var list = keys.Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
            if (cur.Length > 0 && !list.Contains(cur)) cur = "";
            b.Items.Clear();
            b.Items.Add(new ComboBoxItem { Tag = "", Content = all0 });
            foreach (var k in list) b.Items.Add(new ComboBoxItem { Tag = k, Content = $"{label(k)} ({count(k):#,0})" });
            b.SelectedIndex = cur.Length == 0 ? 0 : list.IndexOf(cur) + 1;
        }
        _bdlSync = true;
        try
        {
            var vtAll = parts.Where(x => x is not null).Select(x => x!).Concat(all).ToList();
            Fill(_bdlKho, "Tất cả kho", vtAll.Select(x => x.Kho), k => KhoLanh.Core.SoDo.SoDoCore.KhoLabel(k), k => parts.Count(x => x?.Kho == k), ref kho);
            var inKho = vtAll.Where(x => kho.Length == 0 || x.Kho == kho).ToList();
            Fill(_bdlKhu, "Tất cả khu", inKho.Select(x => x.Khu), k => k == "Z" ? "Chưa có vị trí" : "Khu " + k, k => parts.Count(x => x is not null && (kho.Length == 0 || x.Kho == kho) && x.Khu == k), ref khu);
            var inKhu = inKho.Where(x => khu.Length == 0 || x.Khu == khu).ToList();
            Fill(_bdlDay, "Tất cả dãy", inKhu.Select(x => KhoLanh.Core.SoDo.SoDoCore.Two(x.D)), k => "Dãy " + k, k => parts.Count(x => x is not null && (kho.Length == 0 || x.Kho == kho) && (khu.Length == 0 || x.Khu == khu) && KhoLanh.Core.SoDo.SoDoCore.Two(x.D) == k), ref day);
        }
        finally { _bdlSync = false; }
        return i => parts[i] is { } p ? (kho.Length == 0 || p.Kho == kho) && (khu.Length == 0 || p.Khu == khu) && (day.Length == 0 || KhoLanh.Core.SoDo.SoDoCore.Two(p.D) == day) : kho.Length == 0 && khu.Length == 0 && day.Length == 0;
    }

    /// <summary>Các ô đã sửa so với bản gốc: (dòng đang hiện, cột).</summary>
    private List<(int Row, int Col)> BdlChanges()
    {
        var l = new List<(int, int)>();
        for (var r = 0; r < _bdlBase.Count && r < _bdlModel.RowCount; r++)
            for (var c = 0; c < _bdlBase[r].Length && c < _bdlModel.ColCount; c++)
                if (_bdlModel.Get(r, c) != _bdlBase[r][c]) l.Add((r, c));
        return l;
    }

    private void BdlRefreshState()
    {
        var n = BdlChanges().Count;
        _bdlKho.IsEnabled = _bdlKhu.IsEnabled = _bdlDay.IsEnabled = n == 0;
        _bdlSave.IsVisible = _bdlEdit.IsChecked == true && n > 0;
        _bdlHoan.IsVisible = Svc.CanEdit && n == 0 && _bdlShown.Any(r => XuatKk.IsXuat(_bdlModel.Columns, r));
        if (n > 0) _bdlSave.Content = $"Lưu về các trang ({n} ô)";
        _bdlTpl.IsEnabled = n == 0;   // đang có ô sửa dở thì khóa đổi mẫu / bộ lọc
        _bdlOnly.IsEnabled = n == 0 && BdlCurrent()?.Columns.Any(c => c.Key == EntryService.WarnCol) == true;
        _bdlGrid.Refresh();
    }

    private async void OnBdlSave(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var a = BdlCurrent();
        if (a is null) return;
        if (_bdlModel.RowCount != _bdlBase.Count) { await Ui.Message(this, "Bảng dữ liệu không thêm / xóa dòng được — hãy thêm / xóa dòng ở trang nguồn. Bấm «Làm mới» để bỏ thay đổi dòng.", "Bảng dữ liệu"); return; }
        var ch = BdlChanges();
        var edits = ch.Where(x => x.Row < _bdlOrigin.Count && _bdlOrigin[x.Row].PageId.Length > 0)
            .Select(x => new EntryService.CellEdit(_bdlOrigin[x.Row].PageId, _bdlOrigin[x.Row].Row, x.Col, _bdlBase[x.Row][x.Col], _bdlModel.Get(x.Row, x.Col))).ToList();
        var pages = edits.Select(x => x.PageId).Distinct().Count();
        if (!await Ui.Confirm(this, $"Ghi {edits.Count} ô đã sửa về {pages} trang nguồn?\nMã hàng sửa ở đây không tự điền lại Size / Trọng lượng — muốn tự điền thì sửa ở trang nguồn.", "Lưu về các trang", "Lưu")) return;
        EntryService.ApplyResult? res = null;
        if (_dirty && !await SaveAsync(quiet: true)) return;
        try { res = await Task.Run(() => Svc.ApplyEdits(a, edits)); }
        catch (SheetConflictException) { await Ui.Message(this, "Có trang vừa bị máy khác sửa. Bấm «Làm mới» rồi sửa lại.", "Bảng dữ liệu"); return; }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Bảng dữ liệu"); return; }
        var msg = $"Đã ghi {res.Cells} ô vào {res.Pages.Count} trang.";
        if (res.Conflicts.Count > 0) msg += $"\n\nKhông ghi được {res.Conflicts.Count} ô:\n" + string.Join("\n", res.Conflicts.Take(15)) + (res.Conflicts.Count > 15 ? "\n…" : "");
        await Ui.Message(this, msg, "Bảng dữ liệu");
        if (_page is not null && res.Pages.Contains(_page.Name)) ReloadList(_page.Id);
        BdlReload();
    }

    /// <summary>1.310: mở trang nguồn của dòng đang chọn và nhảy tới đúng dòng (Bảng nhập liệu).</summary>
    private async void BdlOpenSource()
    {
        var r = _bdlGrid.Row;
        if (r < 0 || r >= _bdlOrigin.Count || _bdlOrigin[r].PageId.Length == 0) return;
        var (pid, row) = _bdlOrigin[r];
        if (Svc.Pages(false).All(p => p.Id != pid)) { await Ui.Message(this, "Không còn trang nguồn của dòng này (đã xóa hoặc vào thùng rác).", "Bảng dữ liệu"); return; }
        OpenAt(pid, row, tuTrong: true);
    }

    /// <summary>1.324: nhãn bộ lọc Kho / Khu / Dãy đang chọn — đưa vào tên file / sheet khi xuất.</summary>
    private string BdlLocLabel()
    {
        var l = new List<string>();
        foreach (var b in new[] { _bdlKho, _bdlKhu, _bdlDay })
            if (b.SelectedItem is ComboBoxItem { Tag: string t } it && t.Length > 0) l.Add(t == "Z" ? "chua co vi tri" : (b == _bdlDay ? "Day " : b == _bdlKhu ? "Khu " : "") + t);
        return string.Join(" ", l);
    }

    // 1.324: «Xuất Excel» = đúng các dòng đang hiện (theo Kho / Khu / Dãy + «chỉ dòng trùng vị trí» đã chọn), tên file ghi kho / khu / dãy
    private async void OnBdlExport(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var a = BdlCurrent();
        if (a is null || _bdlShown.Count == 0) { await Ui.Message(this, "Chưa có dữ liệu để xuất.", "Bảng dữ liệu"); return; }
        var title = BdlName(a.TemplateId);
        var loc = BdlLocLabel();
        var path = await Ui.SaveFile(this, "Xuất Excel", Ui.SafeFileName("Bang du lieu " + title + (loc.Length > 0 ? " " + loc : "") + $" {DateTime.Now:dd-MM-yyyy}") + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        var rows = _bdlShown.Select(r => (IReadOnlyList<string>)r).ToList();
        if (await Ui.RunAsync(this, () => Task.Run(() => Svc.ExportExcel(path, loc.Length > 0 ? title + " " + loc : title, a.Columns, rows)))) Ui.Exported(this, path);
    }

    // 1.324: «Xuất tách…» = 1 file Excel, mỗi Kho / Khu / Dãy 1 sheet (trong phạm vi bộ lọc đang chọn)
    private async void OnBdlExportSplit(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var a = BdlCurrent();
        if (a is null || _bdlShown.Count == 0) { await Ui.Message(this, "Chưa có dữ liệu để xuất.", "Bảng dữ liệu"); return; }
        var ask = await XuatTachDialog.Ask(this);
        if (ask is null) return;
        var (lv, opt) = ask.Value;
        var vt = KhoLanh.Core.KiemKe.KiemKeCore.PageCols(a.Columns.Select(c => c.Header)).GetValueOrDefault("vt", -1);
        if (vt < 0) { await Ui.Message(this, "Bảng này không có cột Vị trí nên không tách được.", "Bảng dữ liệu"); return; }
        var title = BdlName(a.TemplateId); var loc = BdlLocLabel();
        var path = await Ui.SaveFile(this, "Xuất Excel tách", Ui.SafeFileName("Bang du lieu " + title + (loc.Length > 0 ? " " + loc : "") + $" tach {DateTime.Now:dd-MM-yyyy}") + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        var cols = a.Columns; var so = App.Services.SoDo;
        // 1.339: hàng đã hạ khỏi kệ (Chờ xử lý) — kệ cũ ghi như vị trí trống, dòng chuyển sang sheet «Hàng chờ xử lý»
        var data = _bdlShown.Where((r, i) => i >= _bdlCho.Count || _bdlCho[i] <= 0).ToList();
        var choRows = _bdlShown.Where((r, i) => i < _bdlCho.Count && _bdlCho[i] > 0).Select(r => (IReadOnlyList<string>)r).ToList();
        string fKho = (_bdlKho.SelectedItem as ComboBoxItem)?.Tag as string ?? "", fKhu = (_bdlKhu.SelectedItem as ComboBoxItem)?.Tag as string ?? "", fDay = (_bdlDay.SelectedItem as ComboBoxItem)?.Tag as string ?? "";
        var sheets = await Task.Run(() =>
        {
            HashSet<string> codes; try { codes = XuatTheoSoDo.FilterCodes(so.AllCodes(), fKho, fKhu, fDay); } catch { codes = new(); }
            return XuatPhieuViTri.Build(cols, data, codes, opt, (m, t) => { try { return so.LabelPartsKk(m, t); } catch { return ("", ""); } });
        });
        if (await Ui.RunAsync(this, () => Task.Run(() => Svc.ExportPhieuViTri(path, sheets, choRows.Count == 0 ? null : new[] { ("Hàng chờ xử lý", (IReadOnlyList<GridColumn>)cols, (IReadOnlyList<IReadOnlyList<string>>)choRows) })))) Ui.Exported(this, path);
    }
}
