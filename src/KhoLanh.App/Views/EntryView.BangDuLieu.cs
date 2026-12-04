using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;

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
    private bool _bdlSync;
    private CheckBox _bdlOnly = null!;
    private List<(string PageId, int Row)> _bdlOrigin = new();   // 1.310: nguồn của từng dòng đang hiện
    private List<string[]> _bdlShown = new();
    private static readonly Avalonia.Media.IBrush BdlWarnBg = AppTheme.Brush("#FFF2D6");

    private void BuildBangDuLieuTab()
    {
        _bdlTpl = new ComboBox { MinWidth = 260, VerticalAlignment = VerticalAlignment.Center };
        _bdlTpl.SelectionChanged += (_, e) => { if (!_bdlSync && ReferenceEquals(e.Source, _bdlTpl)) BdlShow(); };
        var refresh = new Button { Content = "Làm mới" };
        refresh.Click += (_, _) => BdlReload();
        _bdlExport = new Button { Content = "Xuất Excel" };
        _bdlExport.IsVisible = Svc.CanExport;
        _bdlExport.Click += OnBdlExport;
        _bdlOnly = new CheckBox { Content = "Chỉ dòng trùng vị trí", VerticalAlignment = VerticalAlignment.Center };
        _bdlOnly.IsCheckedChanged += (_, _) => { if (!_bdlSync) BdlShow(); };
        var open = new Button { Content = "Mở trang nguồn" };
        open.Click += (_, _) => BdlOpenSource();
        _bdlInfo = new TextBlock { Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(10, 0, 0, 0) };
        var bar = new StackPanel
        {
            Orientation = Orientation.Horizontal, Spacing = 8, Margin = new Thickness(0, 0, 0, 8),
            Children = { new TextBlock { Text = "Loại mẫu", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center }, _bdlTpl, refresh, open, _bdlOnly, _bdlExport, _bdlInfo },
        };
        DockPanel.SetDock(bar, Dock.Top);
        _bdlModel.ReadOnly = true;
        _bdlGrid = new SheetGrid(_bdlModel);
        _bdlGrid.DoubleTapped += (_, _) => BdlOpenSource();
        _bdlGrid.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter && !e.Handled) { e.Handled = true; BdlOpenSource(); } };
        _bdlGrid.CellBackground = (r, c) =>
        {
            if (r < 0 || r >= _bdlShown.Count || c >= _bdlModel.ColCount) return null;
            var row = _bdlShown[r]; var w = _bdlModel.Columns.FindIndex(x => x.Key == EntryService.WarnCol);
            return w >= 0 && w < row.Length && row[w].Length > 0 && (c == w || _bdlModel.Columns[c].Header.Trim().Equals("Vị trí", StringComparison.CurrentCultureIgnoreCase)) ? BdlWarnBg : null;
        };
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
        var idx = Enumerable.Range(0, a.Rows.Count).Where(i => _bdlOnly.IsChecked != true || w < 0 || a.Rows[i][w].Length > 0).ToList();
        _bdlShown = idx.Select(i => a.Rows[i]).ToList();
        _bdlOrigin = idx.Select(i => i < a.Origin.Count ? a.Origin[i] : ("", 0)).ToList();
        _bdlOnly.IsEnabled = w >= 0;
        _bdlModel.Load(cols, _bdlShown);
        var warn = a.DupPositions > 0 ? $" · ⚠ {a.DupPositions} vị trí trùng giữa các trang (dòng vàng)" : "";
        _bdlInfo.Text = $"{_bdlShown.Count} dòng từ {a.PageCount} trang{warn} · bấm đúp dòng để mở đúng chỗ ở trang nguồn";
    }

    /// <summary>1.310: mở trang nguồn của dòng đang chọn và nhảy tới đúng dòng (Bảng nhập liệu).</summary>
    private async void BdlOpenSource()
    {
        var r = _bdlGrid.Row;
        if (r < 0 || r >= _bdlOrigin.Count || _bdlOrigin[r].PageId.Length == 0) return;
        var (pid, row) = _bdlOrigin[r];
        if (Svc.Pages(false).All(p => p.Id != pid)) { await Ui.Message(this, "Không còn trang nguồn của dòng này (đã xóa hoặc vào thùng rác).", "Bảng dữ liệu"); return; }
        OpenAt(pid, row);
    }

    private async void OnBdlExport(object? sender, Avalonia.Interactivity.RoutedEventArgs e)
    {
        var a = BdlCurrent();
        if (a is null) { await Ui.Message(this, "Chưa có dữ liệu để xuất.", "Bảng dữ liệu"); return; }
        var title = BdlName(a.TemplateId);
        var path = await Ui.SaveFile(this, "Xuất Excel", Ui.SafeFileName("Bang du lieu " + title + $" {DateTime.Now:dd-MM-yyyy}") + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        var rows = a.Rows.Select(r => (IReadOnlyList<string>)r).ToList();
        if (await Ui.RunAsync(this, () => Task.Run(() => Svc.ExportExcel(path, title, a.Columns, rows)))) Ui.Exported(this, path);
    }
}
