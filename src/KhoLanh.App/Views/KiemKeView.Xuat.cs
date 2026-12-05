using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.327 — tab «Xuất kiểm kê» (người dùng duyệt mẫu ở anh-giao-dien/mau-xuat-kiem-ke): lấy số liệu «Bảng dữ liệu» của các trang kiểm kê trong khoảng
/// từ lúc bắt đầu kiểm kê tới lúc chốt (hoặc tới bây giờ khi chưa chốt), lọc Kho / Khu / Dãy, xuất Excel (Bảng dữ liệu · Tóm tắt đợt · Đã xuất).
/// Chỉ xem — sửa ở tab Nhập kiểm kê. Dòng đã xuất khóa + mờ (xem <see cref="XuatKk"/>).
/// </summary>
public sealed partial class KiemKeView
{
    private static EntryService Ent => App.Services.Entry;
    private readonly ComboBox _xtDot = new() { MinWidth = 230, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _xtFrom = new() { Width = 150, FontSize = 12.5, Watermark = "dd/MM/yyyy HH:mm" }, _xtTo = new() { Width = 150, FontSize = 12.5, Watermark = "dd/MM/yyyy HH:mm" };
    private readonly ComboBox _xtTpl = new() { MinWidth = 180, IsVisible = false, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _xtKho = new() { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center }, _xtKhu = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center }, _xtDay = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center };
    private readonly GridModel _xtm = new() { ReadOnly = true };
    private SheetGrid _xtg = null!;
    private readonly Border _xtBanner = new() { CornerRadius = new CornerRadius(6), Padding = new Thickness(10, 5), Margin = new Thickness(0, 0, 0, 6), IsVisible = false };
    private readonly TextBlock _xtBannerText = new() { FontWeight = FontWeight.SemiBold, FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly StackPanel _xtSide = new() { Spacing = 5, Margin = new Thickness(10, 8) };
    private readonly TextBlock _xtCap = new() { FontWeight = FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    private Button _xtBtnExport = null!, _xtBtnSplit = null!;
    private List<EntryService.Aggregated> _xtAgg = new();
    private List<XuatKk.Row> _xtXuat = new();
    private List<EntryService.PageInfo> _xtPages = new();
    private List<string[]> _xtShown = new();
    private KiemKeXuat.Range? _xtRange;
    private List<KiemKeService.Chot> _xtChots = new();
    private bool _xtSync, _xtBuilt;
    private int _xtSeq;

    private Control BuildXuat()
    {
        _xtg = new SheetGrid(_xtm) { SpareRows = 0 };
        _xtg.CellForeground = (r, c) => r >= 0 && r < _xtShown.Count && XuatRowAt(r) ? AppTheme.Brush("#9AA5B1") : null;
        _xtg.CellBackground = (r, c) => r >= 0 && r < _xtShown.Count && XuatRowAt(r) ? AppTheme.Brush("#F1F3F6") : null;
        _xtg.RowMarkTip = r => r >= 0 && r < _xtShown.Count && XuatRowAt(r) ? "Dòng đã xuất — khóa" : null;
        _xtg.DoubleTapped += (_, _) => XuatOpenSource();
        void Post(Action a) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_xtSync) a(); });
        _xtDot.SelectionChanged += (_, e) => { if (!_xtSync && ReferenceEquals(e.Source, _xtDot)) Post(() => { XuatPickRange(); _ = XuatReload(); }); };
        foreach (var t in new[] { _xtFrom, _xtTo }) t.LostFocus += (_, _) => { if (!_xtSync) XuatRangeEdited(); };
        foreach (var b in new[] { _xtTpl, _xtKho, _xtKhu, _xtDay }) b.SelectionChanged += (_, e) => { if (!_xtSync && ReferenceEquals(e.Source, b)) Post(XuatShow); };
        _xtBtnExport = Btn("⤓ Xuất Excel", async () => await XuatExport(-1), primary: true, tip: "Xuất đúng các dòng đang hiện: Bảng dữ liệu · Tóm tắt đợt · Đã xuất");
        _xtBtnSplit = Btn("Xuất tách Kho / Khu / Dãy", async () => await XuatExportSplit(), tip: "1 file, mỗi Kho / Khu / Dãy 1 sheet (kèm Tóm tắt đợt và Đã xuất)");
        _xtBtnExport.IsVisible = _xtBtnSplit.IsVisible = _export;
        var bar = new ToolRow { Margin = new Thickness(0, 8, 0, 6) };
        TextBlock L(string t) => new() { Text = t, Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center };
        foreach (var c in new Control[] { L("Đợt"), _xtDot, L("Từ"), _xtFrom, L("đến"), _xtTo, _xtTpl, _xtKho, _xtKhu, _xtDay }) bar.Children.Add(c);
        bar.Children.Add(ToolRow.Gap());
        bar.Children.Add(_xtBtnSplit); bar.Children.Add(_xtBtnExport);
        var gridBox = new DockPanel();
        var cap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8, 4) };
        cap.Children.Add(_xtCap); cap.Children.Add(Muted("Chỉ xem — sửa ở tab Nhập kiểm kê. Bấm đúp dòng để mở trang nguồn."));
        DockPanel.SetDock(cap, Dock.Top); gridBox.Children.Add(cap); gridBox.Children.Add(_xtg);
        var side = new Border { BorderBrush = Line_, BorderThickness = new Thickness(1), Child = new ScrollViewer { Content = _xtSide } };
        var body = Split(Framed(gridBox), side, "*,10,300");
        _xtBanner.Child = _xtBannerText;
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        DockPanel.SetDock(_xtBanner, Dock.Top); root.Children.Add(_xtBanner);
        root.Children.Add(body);
        return root;
    }

    private bool XuatRowAt(int r)
    {
        var a = XuatCur(); if (a is null || r >= _xtShown.Count) return false;
        return XuatKk.IsXuat(a.Columns, _xtShown[r]);
    }
    private EntryService.Aggregated? XuatCur() => _xtAgg.Count == 0 ? null : (_xtTpl.SelectedItem as ComboBoxItem)?.Tag is string id ? _xtAgg.FirstOrDefault(a => a.TemplateId == id) ?? _xtAgg[0] : _xtAgg[0];

    private void RenderXuat()
    {
        _xtBuilt = true;
        var kk = new List<EntryService.PageInfo>();
        try { kk = Ent.Pages(false).Where(KiemKeService.IsKkPage).ToList(); }
        catch (Exception ex) { _xtBannerText.Text = ex.Message; _xtBanner.IsVisible = true; return; }
        _xtChots = Svc.EffectiveChots().OrderByDescending(c => c.At, StringComparer.Ordinal).ToList();
        var cur = (_xtDot.SelectedItem as ComboBoxItem)?.Tag as string;
        _xtSync = true;
        try
        {
            _xtDot.Items.Clear();
            _xtDot.Items.Add(new ComboBoxItem { Tag = "", Content = "Đang kiểm kê (chưa chốt)" });
            foreach (var c in _xtChots) _xtDot.Items.Add(new ComboBoxItem { Tag = "v" + c.Ver, Content = $"Chốt v{c.Ver} · {KiemKeXuat.ChotLocal(c):dd/MM/yyyy}" });
            // lần đầu: kỳ đã chốt thì chọn bản chốt mới nhất, chưa chốt thì «Đang kiểm kê»
            var want = cur ?? (Svc.Locked && Svc.CurrentChot is { } cc ? "v" + cc.Ver : "");
            _xtDot.SelectedItem = _xtDot.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == want) ?? _xtDot.Items[0];
        }
        finally { _xtSync = false; }
        XuatPickRange();
        _ = XuatReload();
    }

    private KiemKeService.Chot? XuatSelChot() => (_xtDot.SelectedItem as ComboBoxItem)?.Tag is string t && t.StartsWith('v') ? _xtChots.FirstOrDefault(c => "v" + c.Ver == t) : null;

    /// <summary>Đặt lại Từ / Đến theo đợt đang chọn.</summary>
    private void XuatPickRange()
    {
        List<EntryService.PageInfo> kk;
        try { kk = Ent.Pages(false).Where(KiemKeService.IsKkPage).ToList(); } catch { kk = new(); }
        var r = KiemKeXuat.RangeFor(_xtChots, kk, XuatSelChot(), DateTime.Now);
        _xtRange = r;
        _xtSync = true;
        try { _xtFrom.Text = r.From.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture); _xtTo.Text = r.Chot ? r.To.ToString("dd/MM/yyyy HH:mm", CultureInfo.InvariantCulture) : "Bây giờ"; }
        finally { _xtSync = false; }
    }

    private static bool TryDt(string? s, out DateTime d) =>
        DateTime.TryParseExact((s ?? "").Trim(), new[] { "dd/MM/yyyy HH:mm", "dd/MM/yyyy HH:mm:ss", "dd/MM/yyyy" }, CultureInfo.InvariantCulture, DateTimeStyles.None, out d);

    private void XuatRangeEdited()
    {
        if (_xtRange is null) return;
        var from = _xtRange.From; var to = _xtRange.To;
        if (TryDt(_xtFrom.Text, out var f)) from = f;
        if (!string.Equals((_xtTo.Text ?? "").Trim(), "Bây giờ", StringComparison.OrdinalIgnoreCase) && TryDt(_xtTo.Text, out var t)) to = t;
        else if (!_xtRange.Chot) to = DateTime.Now;
        if (to < from) { _ = Ui.Message(this, "«Đến» phải sau «Từ»."); XuatPickRange(); return; }
        _xtRange = _xtRange with { From = from, To = to };
        _ = XuatReload();
    }

    private async Task XuatReload()
    {
        if (_xtRange is null) return;
        var seq = ++_xtSeq; var r = _xtRange;
        _xtCap.Text = "Đang gộp số liệu…";
        if (_entry is { IsDirty: true }) await _entry.FlushAsync();
        List<EntryService.Aggregated> agg; List<XuatKk.Row> xuat; List<EntryService.PageInfo> pages;
        try
        {
            (agg, xuat, pages) = await Task.Run(() =>
            {
                bool Pick(EntryService.PageInfo p) => KiemKeService.IsKkPage(p) && KiemKeXuat.InRange(p, r.From, r.To.AddSeconds(1));
                return (Ent.AggregateByTemplate(Pick), Ent.XuatList(Pick), Ent.Pages(false).Where(Pick).ToList());
            });
        }
        catch (Exception ex) { if (seq == _xtSeq) { _xtCap.Text = ex.Message; } return; }
        if (seq != _xtSeq) return;
        _xtAgg = agg.OrderByDescending(a => a.Rows.Count).ToList(); _xtXuat = xuat; _xtPages = pages;
        _xtSync = true;
        try
        {
            var cur = (_xtTpl.SelectedItem as ComboBoxItem)?.Tag as string;
            _xtTpl.Items.Clear();
            foreach (var a in _xtAgg) _xtTpl.Items.Add(new ComboBoxItem { Tag = a.TemplateId, Content = $"Mẫu {TplLabel(a.TemplateId)} ({a.Rows.Count})" });
            _xtTpl.SelectedItem = _xtTpl.Items.OfType<ComboBoxItem>().FirstOrDefault(i => (i.Tag as string) == cur) ?? _xtTpl.Items.OfType<ComboBoxItem>().FirstOrDefault();
            _xtTpl.IsVisible = _xtAgg.Count > 1;
        }
        finally { _xtSync = false; }
        XuatShow();
    }
    private static string TplLabel(string id) { try { return Ent.Templates().FirstOrDefault(t => t.Id == id)?.Name ?? (id is "" or "excel" ? "Excel" : id); } catch { return id; } }

    private (string Kho, string Khu, string Day) XuatSelLoc() => (Tag(_xtKho), Tag(_xtKhu), Tag(_xtDay));
    private static string Tag(ComboBox b) => (b.SelectedItem as ComboBoxItem)?.Tag as string ?? "";

    private void XuatShow()
    {
        var a = XuatCur();
        var r = _xtRange;
        // dải trạng thái
        if (r is not null)
        {
            _xtBanner.IsVisible = true;
            if (r.Chot) { _xtBanner.Background = AppTheme.Brush("#E3F4EA"); _xtBannerText.Foreground = AppTheme.Brush("#1E7B4A"); _xtBannerText.Text = $"🔒 Kỳ kiểm kê đã chốt bản v{r.Ver} lúc {r.To:dd/MM/yyyy HH:mm} ({r.ChotBy}) — số liệu xuất là bản cuối."; }
            else { _xtBanner.Background = AppTheme.Brush("#FFF2D6"); _xtBannerText.Foreground = AppTheme.Brush("#9A5B00"); _xtBannerText.Text = "⚠ Kỳ chưa chốt — file xuất là BẢN TẠM TÍNH (tên file và sheet «Tóm tắt đợt» ghi «chưa chốt»). Số liệu có thể đổi khi còn nhập tiếp."; }
        }
        if (a is null)
        {
            _xtShown = new(); _xtm.Load(new[] { new GridColumn("x", "Không có trang kiểm kê nào trong khoảng này", 380) }, new List<string[]>());
            _xtCap.Text = "Không có dữ liệu"; XuatSide(null, 0); _xtBtnExport.IsEnabled = _xtBtnSplit.IsEnabled = false; return;
        }
        var vt = KiemKeCore.PageCols(a.Columns.Select(c => c.Header)).GetValueOrDefault("vt", -1);
        var parts = a.Rows.Select(row => vt >= 0 && vt < row.Length ? SoDoCore.Parse(row[vt]) : null).ToList();
        var (kho, khu, day) = XuatSelLoc();
        _xtSync = true;
        try
        {
            void Fill(ComboBox b, string all, IEnumerable<string> keys, Func<string, string> label, ref string cur)
            {
                var list = keys.Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
                if (cur.Length > 0 && !list.Contains(cur)) cur = "";
                b.Items.Clear(); b.Items.Add(new ComboBoxItem { Tag = "", Content = all });
                foreach (var k in list) b.Items.Add(new ComboBoxItem { Tag = k, Content = label(k) });
                b.SelectedIndex = cur.Length == 0 ? 0 : list.IndexOf(cur) + 1;
            }
            var ps = parts.Where(x => x is not null).Select(x => x!).ToList();
            Fill(_xtKho, "Kho: Tất cả", ps.Select(x => x.Kho), k => SoDoCore.KhoLabel(k), ref kho);
            var inKho = ps.Where(x => kho.Length == 0 || x.Kho == kho).ToList();
            Fill(_xtKhu, "Khu: Tất cả", inKho.Select(x => x.Khu), k => k == "Z" ? "Chưa có vị trí" : "Khu " + k, ref khu);
            var inKhu = inKho.Where(x => khu.Length == 0 || x.Khu == khu).ToList();
            Fill(_xtDay, "Dãy: Tất cả", inKhu.Select(x => SoDoCore.Two(x.D)), k => "Dãy " + k, ref day);
        }
        finally { _xtSync = false; }
        bool Keep(int i) => parts[i] is { } p ? (kho.Length == 0 || p.Kho == kho) && (khu.Length == 0 || p.Khu == khu) && (day.Length == 0 || SoDoCore.Two(p.D) == day) : kho.Length == 0 && khu.Length == 0 && day.Length == 0;
        var idx = Enumerable.Range(0, a.Rows.Count).Where(Keep).ToList();
        _xtShown = idx.Select(i => a.Rows[i]).ToList();
        _xtOrigin = idx.Select(i => i < a.Origin.Count ? a.Origin[i] : ("", 0)).ToList();
        var cols = a.Columns.Select(c => { var x = c.Clone(); x.ReadOnly = true; if (x.Auto == "size" || x.Header.Trim().Equals("Size", StringComparison.OrdinalIgnoreCase)) x.Center = true; return x; }).ToList();
        _xtm.Load(cols, _xtShown.Select(row => (string[])row.Clone()).ToList());
        _xtg.Refresh();
        var nx = _xtShown.Count(row => XuatKk.IsXuat(a.Columns, row));
        _xtCap.Text = $"Bảng dữ liệu kiểm kê  ·  {_xtPages.Count} trang  ·  {_xtShown.Count:#,0} dòng" + (nx > 0 ? $"  ·  🔒 {nx} đã xuất" : "");
        _xtBtnExport.IsEnabled = _xtBtnSplit.IsEnabled = _xtShown.Count > 0;
        XuatSide(a, nx);
    }
    private List<(string PageId, int Row)> _xtOrigin = new();

    private double ColSum(EntryService.Aggregated a, Func<string, bool> head)
    {
        var c = a.Columns.FindIndex(x => head(GridFilter.Fold(x.Header).Trim())); if (c < 0) return 0;
        double s = 0; foreach (var r in _xtShown) if (c < r.Length && Ui.TryParseNumber(r[c], out var v)) s += v;
        return s;
    }
    private void XuatSide(EntryService.Aggregated? a, int nx)
    {
        _xtSide.Children.Clear();
        _xtSide.Children.Add(Label("Khoảng xuất", true, 13));
        if (_xtRange is { } r)
        {
            _xtSide.Children.Add(Label("Bắt đầu: " + r.From.ToString("dd/MM/yyyy HH:mm"), size: 12.5));
            _xtSide.Children.Add(Muted("giờ tạo trang kiểm kê đầu tiên của đợt"));
            _xtSide.Children.Add(Label((r.Chot ? $"Kết thúc: chốt v{r.Ver} · " : "Kết thúc: hiện tại · ") + r.To.ToString("dd/MM/yyyy HH:mm"), size: 12.5));
            if (r.Chot) _xtSide.Children.Add(Muted($"{r.ChotBy} — lý do: «{r.LyDo}»"));
        }
        if (a is null) return;
        _xtSide.Children.Add(Label("Tổng", true, 13));
        _xtSide.Children.Add(Label($"{_xtPages.Count} trang · {_xtShown.Count:#,0} dòng", size: 12.5));
        _xtSide.Children.Add(Label($"Số lượng: {ColSum(a, h => h == "so luong"):#,0}    Net(kg): {ColSum(a, h => h.Contains("net")):#,0.00}", size: 12.5));
        _xtSide.Children.Add(Label($"🔒 Đã xuất: {nx} dòng · SL xuất {ColSum(a, h => h == "so luong xuat"):#,0}", size: 12.5));
        _xtSide.Children.Add(Label("Kiểm tra trước khi xuất", true, 13));
        void Chk(bool ok, string t) => _xtSide.Children.Add(Label((ok ? "✔ " : "⚠ ") + t, size: 12.5, fg: ok ? AppTheme.Brush("#2E7D32") : AppTheme.Brush("#9A6700")));
        var notDone = _xtPages.Count(p => !p.Done);
        Chk(notDone == 0, notDone == 0 ? "Mọi trang đã tích «Đã nhập»" : $"{notDone} trang chưa tích «Đã nhập»");
        Chk(a.DupPositions == 0, a.DupPositions == 0 ? "Không có vị trí trùng giữa các trang" : $"{a.DupPositions} vị trí trùng giữa các trang");
        if (_xtRange is { Chot: true }) Chk(Svc.Summary.Open == 0 || true, $"Bản chốt v{_xtRange.Ver}");
        else Chk(!Svc.Loaded || Svc.Summary.Open == 0, !Svc.Loaded ? "Chưa nạp đối chiếu" : Svc.Summary.Open == 0 ? "Không còn mã lệch" : $"Chưa chốt kỳ — còn {Svc.Summary.Open} mã lệch");
        _xtSide.Children.Add(Label("Tệp Excel gồm", true, 13));
        _xtSide.Children.Add(Muted("«Bảng dữ liệu» (đủ cột theo mẫu) · «Tóm tắt đợt» (từ, đến, bản chốt, người chốt, lý do) · «Đã xuất» (mã hàng, vị trí, SL xuất, ngày xuất, trang nguồn" + (_xtRange is { Chot: true } ? "; lấy theo bản lưu lúc chốt nếu có" : "") + ")."));
    }

    private async void XuatOpenSource()
    {
        var r = _xtg.Row;
        if (r < 0 || r >= _xtOrigin.Count || _xtOrigin[r].PageId.Length == 0) return;
        OpenEntry(_xtOrigin[r].PageId, _xtOrigin[r].Row);
        await Task.CompletedTask;
    }

    private (List<GridColumn> Cols, List<IReadOnlyList<string>> Rows) XuatSheetXuat()
    {
        var cols = new List<GridColumn> { new("t", "Trang nguồn", 200), new("d", "Dòng", 60), new("v", "Vị trí", 120), new("m", "Mã hàng", 230), new("s", "Số lượng xuất", 100), new("n", "Ngày xuất", 100) };
        var rows = new List<IReadOnlyList<string>>();
        if (_xtRange is { Chot: true } r && Svc.ChotXuat(r.Ver) is { Count: > 0 } snap)
            rows.AddRange(snap.Select(x => (IReadOnlyList<string>)new[] { x.Trang, x.Dong.ToString(CultureInfo.InvariantCulture), x.Vt, x.Ma, x.Sl, x.Ngay }));
        else rows.AddRange(_xtXuat.Select(x => (IReadOnlyList<string>)new[] { x.PageName, x.RowNo.ToString(CultureInfo.InvariantCulture), x.Vt, x.Ma, x.Sl, x.NgayXuat }));
        return (cols, rows);
    }
    private (List<GridColumn> Cols, List<IReadOnlyList<string>> Rows) XuatSheetTomTat(int nRows, string loc)
    {
        var r = _xtRange!;
        var cols = new List<GridColumn> { new("m", "Mục", 190), new("g", "Giá trị", 420) };
        var l = new List<(string, string)>
        {
            ("Trạng thái", r.Chot ? $"Đã chốt bản v{r.Ver}" : "CHƯA CHỐT — bản tạm tính"),
            ("Từ", r.From.ToString("dd/MM/yyyy HH:mm")), ("Đến", r.Chot ? r.To.ToString("dd/MM/yyyy HH:mm") + " (giờ chốt)" : r.To.ToString("dd/MM/yyyy HH:mm") + " (lúc xuất)"),
        };
        if (r.Chot) { l.Add(("Người chốt", r.ChotBy)); l.Add(("Lý do chốt", r.LyDo)); }
        else l.Add(("Mã còn lệch (đối chiếu)", Svc.Loaded ? Svc.Summary.Open.ToString(CultureInfo.InvariantCulture) : "chưa nạp"));
        if (loc.Length > 0) l.Add(("Bộ lọc", loc));
        l.Add(("Số trang", _xtPages.Count.ToString(CultureInfo.InvariantCulture))); l.Add(("Số dòng xuất ra", nRows.ToString("#,0", CultureInfo.InvariantCulture)));
        if (XuatCur() is { } a) { l.Add(("Tổng số lượng", ColSum(a, h => h == "so luong").ToString("#,0", CultureInfo.InvariantCulture))); l.Add(("Tổng Net(kg)", ColSum(a, h => h.Contains("net")).ToString("#,0.00", CultureInfo.InvariantCulture))); }
        l.Add(("Dòng đã xuất", _xtXuat.Count.ToString(CultureInfo.InvariantCulture)));
        l.Add(("Xuất bởi", App.Services.Session.Username + " · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm")));
        return (cols, l.Select(x => (IReadOnlyList<string>)new[] { x.Item1, x.Item2 }).ToList());
    }
    private string XuatLocLabel() { var (k, u, d) = XuatSelLoc(); return string.Join(" · ", new[] { k.Length > 0 ? SoDoCore.KhoLabel(k) : "", u.Length > 0 ? "Khu " + u : "", d.Length > 0 ? "Dãy " + d : "" }.Where(x => x.Length > 0)); }
    private string XuatFileName(string extra) =>
        Ui.SafeFileName("Xuat kiem ke " + (_xtRange is { Chot: true } r ? $"v{r.Ver}" : "CHUA CHOT") + $" {_xtRange!.From:dd.MM}-{_xtRange.To:dd.MM}" + extra) + ".xlsx";

    private async Task XuatExport(int level)
    {
        var a = XuatCur();
        if (a is null || _xtShown.Count == 0 || _xtRange is null) { await Ui.Message(this, "Chưa có dữ liệu để xuất."); return; }
        var loc = XuatLocLabel();
        var path = await Ui.SaveFile(this, "Xuất kiểm kê", XuatFileName(loc.Length > 0 ? " " + loc.Replace(" · ", " ") : ""), "xlsx", "Excel");
        if (path is null) return;
        var sheets = new List<(string, IReadOnlyList<GridColumn>, IReadOnlyList<IReadOnlyList<string>>)>();
        var vt = KiemKeCore.PageCols(a.Columns.Select(c => c.Header)).GetValueOrDefault("vt", -1);
        string Key(string[] row)
        {
            var p = vt >= 0 && vt < row.Length ? SoDoCore.Parse(row[vt]) : null;
            if (p is null) return "Chua co vi tri";
            var kho = SoDoCore.KhoLabel(p.Kho);
            return level == 0 ? kho : level == 1 ? $"{kho} Khu {p.Khu}" : $"{kho} Khu {p.Khu} Day {SoDoCore.Two(p.D)}";
        }
        if (level < 0) sheets.Add(("Bảng dữ liệu", a.Columns, _xtShown.Select(r => (IReadOnlyList<string>)r).ToList()));
        else foreach (var g in _xtShown.GroupBy(Key).OrderBy(g => g.Key, StringComparer.Ordinal)) sheets.Add((g.Key, a.Columns, g.Select(r => (IReadOnlyList<string>)r).ToList()));
        var tt = XuatSheetTomTat(_xtShown.Count, loc); sheets.Add(("Tóm tắt đợt", tt.Cols, tt.Rows));
        var xx = XuatSheetXuat(); sheets.Add(("Đã xuất", xx.Cols, xx.Rows));
        if (await Ui.RunAsync(this, () => Task.Run(() => Ent.ExportSheets(path, sheets)))) Ui.Exported(this, path);
    }
    private async Task XuatExportSplit()
    {
        var lv = await Ui.Pick(this, "Tách thành từng sheet theo:", "Xuất kiểm kê tách theo vị trí", new[] { "Mỗi Kho một sheet", "Mỗi Khu một sheet", "Mỗi Dãy một sheet" });
        if (lv < 0) return;
        await XuatExport(lv);
    }
}
