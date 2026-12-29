using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.327 — tab «Xuất kiểm kê» (người dùng duyệt mẫu ở anh-giao-dien/mau-xuat-kiem-ke): lấy số liệu «Bảng dữ liệu» của các trang kiểm kê trong khoảng
/// từ lúc bắt đầu kiểm kê tới lúc chốt (hoặc tới bây giờ khi chưa chốt), lọc Kho / Khu / Dãy, xuất Excel (Bảng dữ liệu · Tóm tắt đợt · Đã xuất).
/// 1.331 (người dùng chốt mẫu 05/12): MỘT bảng duy nhất chỉ hiện các dòng ĐÃ XUẤT; nút «Chọn dòng xuất…» mở Bảng dữ liệu (cửa sổ lớn) để tích dòng / gõ SL xuất → ghi ngay
/// vào trang kiểm kê (<see cref="EntryService.XuatDong"/>) và hiện ở bảng; «Hoàn xuất» (lý do + nhật ký) mở khóa. Không đụng Tồn kho An An. Dòng đã xuất khóa (xem <see cref="XuatKk"/>).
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
    private Button _xtBtnExport = null!, _xtBtnSplit = null!, _xtBtnPick = null!, _xtBtnHoan = null!, _xtBtnLuu = null!;
    private CheckBox _xtEdit = null!;                                  // 1.370: «Cho phép sửa» SL xuất / Ngày xuất ở tab Đã xuất
    private List<string[]> _xtBase = new();                            // bản gốc từng dòng đang hiện (cột theo thứ tự hiển thị) — so để biết ô nào đã sửa
    private int _xtColSl = -1, _xtColNgay = -1;                        // chỉ số cột SL xuất / Ngày xuất trong bảng đang hiện
    private List<EntryService.Aggregated> _xtAgg = new();
    private List<XuatKk.Row> _xtXuat = new();
    private List<EntryService.PageInfo> _xtPages = new();
    private List<string[]> _xtShown = new();
    private KiemKeXuat.Range? _xtRange;
    private List<KiemKeService.Chot> _xtChots = new();
    private bool _xtSync, _xtBuilt, _xtCu;   // _xtCu: số đã gộp cũ hơn số liệu kiểm kê (vừa sửa trang)
    private int _xtSeq;

    private Control BuildXuat()
    {
        _xtg = new SheetGrid(_xtm) { SpareRows = 0 };
        _xtg.RowMarkTip = r => r >= 0 && r < _xtShown.Count ? "Dòng đã xuất — khóa (chọn dòng › «Hoàn xuất» để mở)" : null;
        _xtg.DoubleTapped += (_, _) => { if (_xtg.Col >= 0 && _xtg.Col < _xtm.ColCount && !_xtm.Columns[_xtg.Col].ReadOnly) return; XuatOpenSource(); };   // 1.357: ô sửa được thì nhấn đúp = mở ô sửa
        void Post(Action a) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_xtSync) a(); });
        _xtDot.SelectionChanged += (_, e) => { if (!_xtSync && ReferenceEquals(e.Source, _xtDot)) Post(() => { XuatPickRange(); _ = XuatReload(); }); };
        foreach (var t in new[] { _xtFrom, _xtTo }) t.LostFocus += (_, _) => { if (!_xtSync) XuatRangeEdited(); };
        foreach (var b in new[] { _xtTpl, _xtKho, _xtKhu, _xtDay }) b.SelectionChanged += (_, e) => { if (!_xtSync && ReferenceEquals(e.Source, b)) Post(XuatShow); };
        _xtBtnExport = Btn("⤓ Xuất Excel", async () => await XuatExport(-1), tip: "Xuất đúng các dòng đang hiện: Bảng dữ liệu · Tóm tắt đợt · Đã xuất");
        _xtBtnSplit = Btn("Xuất tách Kho / Khu / Dãy", async () => await XuatExportSplit(), tip: "1 file, mỗi Kho / Khu / Dãy 1 sheet (kèm Tóm tắt đợt và Đã xuất)");
        _xtBtnExport.IsVisible = _xtBtnSplit.IsVisible = _export;
        var canEntry = App.Services.Session.Can(EntryService.PermKey, Perm.Edit);
        _xtBtnPick = Btn("➕ Chọn dòng xuất…", async () => await XuatPick(), tip: "Mở Bảng dữ liệu để tích dòng hạ khỏi kệ — dòng vào tab «Chờ xử lý» (chưa trừ vào kiểm kê)").Viec("m6.xuat");
        _xtBtnHoan = Btn("↩ Hoàn xuất…", async () => await XuatHoan(), danger: true, tip: "Chọn (bôi đen) các dòng rồi bấm — xóa SL xuất + Ngày xuất, bắt buộc nhập lý do").Viec("m6.xuat");
        _xtBtnPick.IsVisible = _xtBtnHoan.IsVisible = canEntry;
        _xtEdit = new CheckBox { Content = "Cho phép sửa", VerticalAlignment = VerticalAlignment.Center, IsVisible = canEntry };
        ToolTip.SetTip(_xtEdit, "Tích để sửa thẳng «Số lượng xuất» và «Ngày xuất» của dòng đã xuất (không cần Hoàn xuất rồi xuất lại). Ô đã sửa tô xanh; bấm «Lưu» và nhập lý do.");
        _xtEdit.IsCheckedChanged += (_, _) => { if (!_xtSync) XuatEditState(); };
        _xtBtnLuu = Btn("Lưu", async () => await XuatLuuSua(), tip: "Ghi các ô đã sửa về trang kiểm kê nguồn (bắt buộc lý do, ghi nhật ký + sổ xuất)");
        _xtBtnLuu.Classes.Add("primary"); _xtBtnLuu.IsVisible = false;
        _xtg.CellBackground = (r, c) => XuatCellDirty(r, c) ? AppTheme.Brush(XuatVuot(r) ? "#FDE8E6" : "#DCEAFB") : null;
        _xtm.Changed += () => { if (!_xtSync) XuatEditState(); };
        var bar = new ToolRow { Margin = new Thickness(0, 8, 0, 6) };
        foreach (var c in new Control[] { _xtTpl, _xtKho, _xtKhu, _xtDay }) bar.Children.Add(c);
        BuildChoUi(canEntry);
        bar.Children.Add(_xtSegDone); bar.Children.Add(_xtSegCho);
        bar.Children.Add(ToolRow.Gap());
        bar.Children.Add(_xtEdit); bar.Children.Add(_xtBtnLuu); bar.Children.Add(_xtBtnPick); bar.Children.Add(_xtBtnXn); bar.Children.Add(_xtBtnTra); bar.Children.Add(_xtBtnChoXls); bar.Children.Add(_xtBtnHuy); bar.Children.Add(_xtBtnHoan); bar.Children.Add(_xtBtnSplit); bar.Children.Add(_xtBtnExport);
        var gridBox = new DockPanel();
        var cap = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 10, Margin = new Thickness(8, 4) };
        cap.Children.Add(_xtCap); cap.Children.Add(Muted("Bấm đúp dòng để mở trang nguồn."));
        DockPanel.SetDock(cap, Dock.Top); gridBox.Children.Add(cap);
        var stack = new Grid(); stack.Children.Add(_xtg); stack.Children.Add(_chg); gridBox.Children.Add(stack);
        var side = new Border { BorderBrush = Line_, BorderThickness = new Thickness(1), Child = new ScrollViewer { Content = _xtSide } };
        var body = Split(Framed(gridBox), side, "*,10,300");
        _xtBanner.Child = _xtBannerText;
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar);
        DockPanel.SetDock(_xtBanner, Dock.Top); root.Children.Add(_xtBanner);
        root.Children.Add(body);
        return root;
    }

    private EntryService.Aggregated? XuatCur() => _xtAgg.Count == 0 ? null : (_xtTpl.SelectedItem as ComboBoxItem)?.Tag is string id ? _xtAgg.FirstOrDefault(a => a.TemplateId == id) ?? _xtAgg[0] : _xtAgg[0];

    private void RenderXuat()
    {
        _xtBuilt = true; _xtCu = false;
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
        List<EntryService.Aggregated> agg; List<XuatKk.Row> xuat; List<EntryService.PageInfo> pages; List<EntryService.ChoRow> cho; List<EntryService.SoItem> so; DoiChieuXuat.Nguon ro;
        try
        {
            (agg, xuat, pages, cho, so, ro) = await Task.Run(() =>
            {
                bool Pick(EntryService.PageInfo p) => KiemKeService.IsKkPage(p) && KiemKeXuat.InRange(p, r.From, r.To.AddSeconds(1));
                return (Ent.AggregateByTemplate(Pick), Ent.XuatList(Pick), Ent.Pages(false).Where(Pick).ToList(), Ent.ChoList(Pick), Ent.SoList(), Ent.DcNguon());
            });
        }
        catch (Exception ex) { if (seq == _xtSeq) { _xtCap.Text = ex.Message; } return; }
        if (seq != _xtSeq) return;
        _xtAgg = agg.OrderByDescending(a => a.Rows.Count).ToList(); _xtXuat = xuat; _xtPages = pages; _xtCho = cho; _xtSo = so; _xtRo = ro;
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
        TonShow();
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
            _xtBanner.IsVisible = false; // 1.341: bỏ dải «Kỳ chưa chốt» / «đã chốt» (người dùng)
            if (r.Chot) { _xtBanner.Background = AppTheme.Brush("#E3F4EA"); _xtBannerText.Foreground = AppTheme.Brush("#1E7B4A"); _xtBannerText.Text = $"🔒 Kỳ kiểm kê đã chốt bản v{r.Ver} lúc {r.To:dd/MM/yyyy HH:mm} ({r.ChotBy}) — số liệu xuất là bản cuối."; }
            else { _xtBanner.Background = AppTheme.Brush("#FFF2D6"); _xtBannerText.Foreground = AppTheme.Brush("#9A5B00"); _xtBannerText.Text = "⚠ Kỳ chưa chốt — file xuất là BẢN TẠM TÍNH (tên file và sheet «Tóm tắt đợt» ghi «chưa chốt»). Số liệu có thể đổi khi còn nhập tiếp."; }
        }
        if (a is null)
        {
            _xtShown = new(); _xtOrigin = new(); _xtm.Load(new[] { new GridColumn("x", "Không có trang kiểm kê nào trong khoảng này", 380) }, new List<string[]>());
            _xtCap.Text = _xtCapDone = "Không có dữ liệu"; XuatSide(null, 0); _xtBtnExport.IsEnabled = _xtBtnSplit.IsEnabled = _xtBtnPick.IsEnabled = _xtBtnHoan.IsEnabled = false; ChoShow(); return;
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
        bool Keep(int i) => XuatKk.IsXuat(a.Columns, a.Rows[i]) && (parts[i] is { } p ? (kho.Length == 0 || p.Kho == kho) && (khu.Length == 0 || p.Khu == khu) && (day.Length == 0 || SoDoCore.Two(p.D) == day) : kho.Length == 0 && khu.Length == 0 && day.Length == 0);
        var idx = Enumerable.Range(0, a.Rows.Count).Where(Keep).ToList();
        _xtShown = idx.Select(i => a.Rows[i]).ToList();
        _xtOrigin = idx.Select(i => i < a.Origin.Count ? a.Origin[i] : ("", 0)).ToList();
        var ord = XuatOrder(a.Columns, ngayFirst: true);   // 1.379: màn hình Đã xuất — Ngày xuất là cột đầu (file Excel giữ thứ tự mẫu)
        var cols = ord.Select(i => { var x = a.Columns[i].Clone(); x.ReadOnly = true; if (x.Auto == "size" || x.Header.Trim().Equals("Size", StringComparison.OrdinalIgnoreCase)) x.Center = true; return x; }).ToList();
        _xtColSl = Array.IndexOf(ord, EntryRules.XuatQtyCol(a.Columns)); _xtColNgay = Array.IndexOf(ord, XuatKk.NgayCol(a.Columns));
        var canEdit = _xtEdit.IsChecked == true && _xtRange is { Chot: false } && _xtColSl >= 0 && _xtColNgay >= 0;
        if (canEdit) { cols[_xtColSl].ReadOnly = false; cols[_xtColNgay].ReadOnly = false; }
        _xtm.ReadOnly = !canEdit;
        // 1.452: cột đối chiếu Ngày nhập / Loại nhập (theo số RO đầu Lô) ở cuối bảng; trang đã có cột «Ngày nhập» thì ô trống lấy theo RO
        var dcOf = DoiChieuXuat.Maker(a.Columns.Select(c => c.Header), _xtRo);
        var ndPos = KiemKeCore.PageCols(a.Columns.Select(c => c.Header)).TryGetValue("nd", out var ndc) ? Array.IndexOf(ord, ndc) : -1;
        if (ndPos < 0) cols.Add(new GridColumn("dc_nn", "Ngày nhập", 95) { ReadOnly = true, Center = true });
        cols.Add(new GridColumn("dc_ln", "Loại nhập", 120) { ReadOnly = true });
        string[] Shown(string[] row)
        {
            var v = ord.Select(i => i < row.Length ? row[i] : "").ToList(); var dc = dcOf(row);
            if (ndPos >= 0) { if (v[ndPos].Trim().Length == 0) v[ndPos] = dc.NgayNhap; } else v.Add(dc.NgayNhap);
            v.Add(dc.LoaiNhap);
            return v.ToArray();
        }
        _xtSync = true;
        try { _xtm.Load(cols, _xtShown.Select(Shown).ToList()); }
        finally { _xtSync = false; }
        _xtBase = Enumerable.Range(0, _xtm.RowCount).Select(r => Enumerable.Range(0, _xtm.ColCount).Select(c => _xtm.Get(r, c) ?? "").ToArray()).ToList();
        _xtg.Refresh();
        var nx = _xtShown.Count(row => XuatKk.IsXuat(a.Columns, row));
        _xtCap.Text = _xtCapDone = $"Bảng dữ liệu xuất  ·  {_xtShown.Count:#,0} dòng đã xuất  ·  {_xtPages.Count} trang kiểm kê";
        _xtBtnExport.IsEnabled = _xtBtnSplit.IsEnabled = _xtShown.Count > 0;
        var open = r is { Chot: false };
        _xtBtnPick.IsEnabled = open && a.Rows.Count > nx; _xtBtnHoan.IsEnabled = open && _xtShown.Count > 0;
        XuatSide(a, nx);
        XuatEditState();
        ChoShow();
    }
    private List<(string PageId, int Row)> _xtOrigin = new();
    private DoiChieuXuat.Nguon _xtRo = DoiChieuXuat.Nguon.Empty;   // 1.452: số RO → Ngày nhập / Loại nhập · Tồn vị trí → Đặc tính / Hợp đồng

    /// <summary>1.370: ô đã sửa so với bản gốc (chỉ cột SL xuất / Ngày xuất).</summary>
    private List<int> XuatDirtyRows()
    {
        var l = new List<int>();
        if (_xtColSl < 0 || _xtColNgay < 0 || _xtm.RowCount != _xtBase.Count) return l;
        for (var r = 0; r < _xtBase.Count; r++)
            if ((_xtm.Get(r, _xtColSl) ?? "") != _xtBase[r][_xtColSl] || (_xtm.Get(r, _xtColNgay) ?? "") != _xtBase[r][_xtColNgay]) l.Add(r);
        return l;
    }
    /// <summary>SL xuất đang sửa lớn hơn Số lượng của dòng (sẽ bị từ chối khi lưu) → ô tô đỏ nhạt.</summary>
    private bool XuatVuot(int r)
    {
        var c = _xtm.Columns.ToList().FindIndex(x => KhoLanh.Core.Grid.GridFilter.Fold(x.Header).Trim() == "so luong");
        return c >= 0 && r >= 0 && r < _xtm.RowCount && Ui.TryParseNumber(_xtm.Get(r, _xtColSl) ?? "", out var q) && Ui.TryParseNumber(_xtm.Get(r, c) ?? "", out var have) && q > have + 1e-9;
    }
    private bool XuatCellDirty(int r, int c) => (c == _xtColSl || c == _xtColNgay) && c >= 0 && r >= 0 && r < _xtBase.Count && r < _xtm.RowCount && c < _xtBase[r].Length && (_xtm.Get(r, c) ?? "") != _xtBase[r][c];

    /// <summary>1.370: bật / tắt ô tích + nút Lưu; đang có ô sửa dở thì khóa bộ lọc / đổi tab để khỏi mất.</summary>
    private void XuatEditState()
    {
        if (_xtEdit is null || _xtBtnLuu is null) return;
        var n = XuatDirtyRows().Count; var open = _xtRange is { Chot: false };
        _xtEdit.IsEnabled = open && _xtMode == 0 && n == 0; _xtEdit.IsVisible = _xtCanEntry && _xtMode == 0;
        if (!open && _xtEdit.IsChecked == true) { _xtSync = true; try { _xtEdit.IsChecked = false; } finally { _xtSync = false; } }
        _xtBtnLuu.IsVisible = _xtEdit.IsChecked == true && n > 0 && _xtMode == 0;
        if (n > 0) _xtBtnLuu.Content = $"Lưu ({n} dòng)";
        foreach (var b in new[] { _xtTpl, _xtKho, _xtKhu, _xtDay }) b.IsEnabled = n == 0;
        _xtBtnHoan.IsEnabled = n == 0 && open && _xtShown.Count > 0;
        _xtg.Refresh();
        if (_xtEditModeApplied != (_xtEdit.IsChecked == true)) { _xtEditModeApplied = _xtEdit.IsChecked == true; XuatShow(); }
    }
    private bool _xtEditModeApplied;

    private async Task XuatLuuSua()
    {
        var rows = XuatDirtyRows();
        if (rows.Count == 0) return;
        if (_xtm.RowCount != _xtBase.Count) { await Ui.Message(this, "Bảng này không thêm / xóa dòng được. Bấm «Tải lại» để bỏ thay đổi.", "Sửa số xuất"); return; }
        var edits = rows.Where(r => r < _xtOrigin.Count && _xtOrigin[r].PageId.Length > 0)
            .Select(r => new EntryService.XuatEdit(_xtOrigin[r].PageId, _xtOrigin[r].Row, _xtBase[r][_xtColSl], _xtBase[r][_xtColNgay], _xtm.Get(r, _xtColSl) ?? "", _xtm.Get(r, _xtColNgay) ?? "")).ToList();
        var why = await Ui.Prompt(this, $"Sửa số xuất / ngày xuất của {edits.Count} dòng về trang kiểm kê nguồn.\nSổ xuất và Tồn kiểm kê theo ngày tự điều chỉnh theo.\nNhập lý do (ghi vào nhật ký):", "Sửa số xuất");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do sửa số xuất.", "Sửa số xuất"); return; }
        if (_entry is { IsDirty: true } && !await _entry.FlushAsync()) return;
        EntryService.SuaXuatResult res;
        try { res = await Task.Run(() => Ent.SuaXuat(edits, why)); }
        catch (SheetConflictException) { await Ui.Message(this, "Có trang vừa bị máy khác sửa. Bấm «Tải lại» rồi sửa lại.", "Sửa số xuất"); return; }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Sửa số xuất"); return; }
        var msg = $"Đã sửa {res.Rows} dòng ({string.Join(", ", res.Pages)}).";
        if (res.Conflicts.Count > 0) msg += $"\n\nKhông ghi được {res.Conflicts.Count} dòng:\n" + string.Join("\n", res.Conflicts.Take(15)) + (res.Conflicts.Count > 15 ? "\n…" : "");
        await Ui.Message(this, msg, "Sửa số xuất");
        _entry?.ReopenCurrent();
        await LoadAsync();
    }

    /// <summary>Thứ tự cột hiển thị / xuất Excel: «Số lượng xuất», «Số lượng còn lại», «Tổng Net(kg) còn lại» nằm ngay trước cột «Lô» (chỉ đổi chỗ, giá trị giữ nguyên).</summary>
    internal static int[] XuatOrder(IReadOnlyList<GridColumn> cols, bool ngayFirst = false)
    {
        var o = XuatOrderMau(cols);
        var ng = XuatKk.NgayCol(cols);
        if (!ngayFirst || ng < 0) return o;
        return new[] { ng }.Concat(o.Where(i => i != ng)).ToArray();
    }
    private static int[] XuatOrderMau(IReadOnlyList<GridColumn> cols)
    {
        string F(int i) => GridFilter.Fold(cols[i].Header).Trim();
        var all = Enumerable.Range(0, cols.Count).ToList();
        int lo = all.FindIndex(i => F(i) == "lo");
        var mv = new List<int>();
        foreach (var pred in new Func<string, bool>[] { h => h == "so luong xuat", h => h == "so luong con lai", h => h.StartsWith("tong net") && h.Contains("con lai") })
        { int i = all.FindIndex(x => pred(F(x))); if (i >= 0) mv.Add(i); }
        if (lo < 0 || mv.Count == 0) return all.ToArray();
        var rest = all.Where(i => !mv.Contains(i)).ToList();
        rest.InsertRange(rest.IndexOf(lo), mv);
        return rest.ToArray();
    }
    private static List<GridColumn> XuatPermute(IReadOnlyList<GridColumn> cols, int[] ord) => ord.Select(i => cols[i]).ToList();
    private static IReadOnlyList<string> XuatPermute(string[] row, int[] ord) => ord.Select(i => i < row.Length ? row[i] : "").ToList();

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
        _xtSide.Children.Add(Label("Đã xuất", true, 13));
        _xtSide.Children.Add(Label($"{_xtShown.Count:#,0} dòng · {_xtPages.Count} trang", size: 12.5));
        _xtSide.Children.Add(Label($"SL xuất: {ColSum(a, h => h == "so luong xuat"):#,0}    Net(kg): {ColSum(a, h => h.Contains("net")):#,0.00}", size: 12.5));
        var nc = a.Columns.FindIndex(x => GridFilter.Fold(x.Header).Trim().StartsWith("ngay xuat")); var xc = EntryRules.XuatQtyCol(a.Columns);
        if (nc >= 0 && xc >= 0)
        {
            _xtSide.Children.Add(Label("Theo ngày xuất", true, 13));
            foreach (var g in _xtShown.GroupBy(r => nc < r.Length ? r[nc].Trim() : "").OrderByDescending(g => g.Key, StringComparer.Ordinal).Take(8))
            {
                double q = 0; foreach (var rw in g) if (xc < rw.Length && Ui.TryParseNumber(rw[xc], out var v)) q += v;
                _xtSide.Children.Add(Label($"{(g.Key.Length == 0 ? "(chưa ghi ngày)" : g.Key)}: {q:#,0} · {g.Count()} dòng", size: 12.5));
            }
        }
        _xtSide.Children.Add(Label("Kiểm tra trước khi xuất", true, 13));
        void Chk(bool ok, string t) => _xtSide.Children.Add(Label((ok ? "✔ " : "⚠ ") + t, size: 12.5, fg: ok ? AppTheme.Brush("#2E7D32") : AppTheme.Brush("#9A6700")));
        Chk(a.DupPositions == 0, a.DupPositions == 0 ? "Không có vị trí trùng giữa các trang" : $"{a.DupPositions} vị trí trùng giữa các trang");
        if (_xtRange is { Chot: true }) Chk(Svc.Summary.Open == 0 || true, $"Bản chốt v{_xtRange.Ver}");
        else Chk(!Svc.Loaded || Svc.Summary.Open == 0, !Svc.Loaded ? "Chưa nạp đối chiếu" : Svc.Summary.Open == 0 ? "Không còn mã lệch" : $"Chưa chốt kỳ — còn {Svc.Summary.Open} mã lệch");
        _xtSide.Children.Add(Label("Tệp Excel gồm", true, 13));
        _xtSide.Children.Add(Muted("«Bảng dữ liệu» (đủ cột theo mẫu) · «Tóm tắt đợt» (từ, đến, bản chốt, người chốt, lý do) · «Đã xuất» (mã hàng, vị trí, SL xuất, ngày xuất, trang nguồn" + (_xtRange is { Chot: true } ? "; lấy theo bản lưu lúc chốt nếu có" : "") + ")."));
    }

    private static int ColBy(IReadOnlyList<GridColumn> cols, Func<string, bool> f) => cols.ToList().FindIndex(c => f(GridFilter.Fold(c.Header).Trim()));

    /// <summary>1.331: cửa sổ lớn «Chọn dòng xuất» — Bảng dữ liệu của đợt; tích ô đầu dòng (xuất hết) hoặc gõ SL xuất; Xuất → ghi vào trang kiểm kê.</summary>
    internal Window? XuatPickerWindow { get; private set; }
    internal Task XuatPickForTest() => XuatPick();
    private async Task XuatPick()
    {
        var a = XuatCur();
        if (a is null || _xtRange is not { Chot: false } || TopLevel.GetTopLevel(this) is not Window owner) return;
        if (_entry is { IsDirty: true }) await _entry.FlushAsync();
        var cols = a.Columns;
        int cVt = EntryRules.VtCol(cols), cMa = XuatKk.MaCol(cols), cSl = ColBy(cols, h => h == "so luong"), cNet = ColBy(cols, h => h.StartsWith("net"));
        int cSz = cols.ToList().FindIndex(c => c.Auto == "size" || c.Header.Trim().Equals("Size", StringComparison.OrdinalIgnoreCase));   // 1.379: cột Size
        const int CX = 11;   // cột «SL hạ chờ» trong lưới (sau Vị trí · Mã hàng · Size · Ngày xuất · 5 cột đối chiếu · Số lượng · Net)
        var dcOf = DoiChieuXuat.Maker(cols.Select(c => c.Header), _xtRo);   // 1.452: Đặc tính · Hợp đồng · Lô · Ngày nhập · Loại nhập để đối chiếu
        var dcs = a.Rows.Select(r => dcOf(r)).ToList();
        string G(string[] r, int c) => c >= 0 && c < r.Length ? r[c] ?? "" : "";
        var parts = a.Rows.Select(r => cVt >= 0 ? SoDoCore.Parse(G(r, cVt)) : null).ToList();
        double Num(int i, int c) => c >= 0 && Ui.TryParseNumber(G(a.Rows[i], c), out var v) ? v : 0;
        var cXq = EntryRules.XuatQtyCol(cols); var cNx = XuatKk.NgayCol(cols);
        string NgayDaXuat(int i) => XuatKk.IsXuat(cols, a.Rows[i]) ? G(a.Rows[i], cNx).Trim() : "";   // 1.518: chỉ dòng đã xuất (chờ xử lý thì để trống)
        double Avail(int i) => Num(i, cSl) - Num(i, cXq) - (i < a.Cho.Count ? a.Cho[i] : 0);   // 1.339: chưa xuất, chưa chờ
        var done = a.Rows.Select((r, i) => Avail(i) <= 1e-9).ToList();
        var sx = new Dictionary<int, string>();     // dòng của a → SL xuất đang gõ
        var shown = new List<int>();
        var m = new GridModel();
        var mcols = new List<GridColumn> { new("vt", "Vị trí", 130) { ReadOnly = true }, new("ma", "Mã hàng", 220) { ReadOnly = true }, new("sz", "Size", 70) { ReadOnly = true, Center = true }, new("nx", "Ngày xuất", 95) { ReadOnly = true, Center = true },
            new("dt", "Đặc tính", 100) { ReadOnly = true }, new("hd", "Hợp đồng", 110) { ReadOnly = true }, new("lo", "Lô", 120) { ReadOnly = true }, new("nn", "Ngày nhập", 95) { ReadOnly = true, Center = true }, new("ln", "Loại nhập", 120) { ReadOnly = true },
            new("sl", "Số lượng", 85, "number") { ReadOnly = true }, new("net", "Net(kg)", 85, "number") { ReadOnly = true }, new("sx", "SL hạ chờ", 95, "number") };
        var grid = new SheetGrid(m) { SpareRows = 0, CheckCol = CX, ShowTotals = true };
        grid.TotalsRowFilter = r => !(r >= 0 && r < shown.Count && done[shown[r]]);   // 1.355: Tổng chỉ cộng dòng còn hạ được
        grid.CheckFill = r => r >= 0 && r < shown.Count ? FmtNum(Math.Max(0, Avail(shown[r]))) : "";
        grid.RowLocked = r => r >= 0 && r < shown.Count && done[shown[r]];
        grid.CellForeground = (r, c) => r >= 0 && r < shown.Count && done[shown[r]] ? AppTheme.Brush("#9AA5B1") : null;
        grid.CellBackground = (r, c) => r >= 0 && r < shown.Count && done[shown[r]] ? AppTheme.Brush("#F1F3F6") : null;
        var kho = new ComboBox { MinWidth = 110 }; var khu = new ComboBox { MinWidth = 100 }; var day = new ComboBox { MinWidth = 100 };
        var info = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var go = new Button { Content = "Đưa vào Chờ xử lý", Classes = { "primary" }, MinWidth = 190, HorizontalContentAlignment = HorizontalAlignment.Center };
        var ngayX = new TextBox { Width = 110, Text = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture) };   // 1.353: ngày xuất chọn ngay lúc chọn dòng
        var sync = false;
        var anDa = new CheckBox { Content = "Ẩn vị trí đã xuất", VerticalAlignment = VerticalAlignment.Center };
        void Harvest() { for (var r = 0; r < shown.Count && r < m.RowCount; r++) { var v = m.Get(r, CX).Trim(); if (v.Length > 0) sx[shown[r]] = v; else sx.Remove(shown[r]); } }
        void Info()
        {
            double q = 0; var n = 0;
            for (var r = 0; r < shown.Count && r < m.RowCount; r++) if (!done[shown[r]] && Ui.TryParseNumber(m.Get(r, CX), out var v) && v > 0) { n++; q += v; }
            foreach (var kv in sx) if (!shown.Contains(kv.Key) && !done[kv.Key] && Ui.TryParseNumber(kv.Value, out var v2) && v2 > 0) { n++; q += v2; }
            info.Text = n == 0 ? "Chưa chọn dòng nào." : $"Đã chọn {n} dòng · {q:#,0} kiện";
            go.Content = n == 0 ? "Đưa vào Chờ xử lý" : $"Đưa {n} dòng vào Chờ xử lý"; go.IsEnabled = n > 0;
        }
        void Fill(ComboBox b, string all, IEnumerable<string> keys, Func<string, string> label, string cur)
        {
            var list = keys.Distinct().OrderBy(k => k, StringComparer.Ordinal).ToList();
            b.Items.Clear(); b.Items.Add(new ComboBoxItem { Tag = "", Content = all });
            foreach (var k in list) b.Items.Add(new ComboBoxItem { Tag = k, Content = label(k) });
            b.SelectedIndex = cur.Length == 0 || !list.Contains(cur) ? 0 : list.IndexOf(cur) + 1;
        }
        void Rebuild(bool refill)
        {
            if (m.RowCount > 0) Harvest();
            string kk = Tag(kho), ku = Tag(khu), dd = Tag(day);
            sync = true;
            try
            {
                if (refill)
                {
                    var ps = parts.Where(x => x is not null).Select(x => x!).ToList();
                    Fill(kho, "Kho: Tất cả", ps.Select(x => x.Kho), k => SoDoCore.KhoLabel(k), kk);
                    var inKho = ps.Where(x => Tag(kho).Length == 0 || x.Kho == Tag(kho)).ToList();
                    Fill(khu, "Khu: Tất cả", inKho.Select(x => x.Khu), k => k == "Z" ? "Chưa có vị trí" : "Khu " + k, ku);
                    var inKhu = inKho.Where(x => Tag(khu).Length == 0 || x.Khu == Tag(khu)).ToList();
                    Fill(day, "Dãy: Tất cả", inKhu.Select(x => SoDoCore.Two(x.D)), k => "Dãy " + k, dd);
                    kk = Tag(kho); ku = Tag(khu); dd = Tag(day);
                }
            }
            finally { sync = false; }
            shown = Enumerable.Range(0, a.Rows.Count).Where(i => parts[i] is { } p ? (kk.Length == 0 || p.Kho == kk) && (ku.Length == 0 || p.Khu == ku) && (dd.Length == 0 || SoDoCore.Two(p.D) == dd) : kk.Length == 0 && ku.Length == 0 && dd.Length == 0).Where(i => anDa.IsChecked != true || !done[i]).ToList();
            m.Load(mcols.Select(c => c.Clone()).ToList(), shown.Select(i => new[] { G(a.Rows[i], cVt), G(a.Rows[i], cMa), G(a.Rows[i], cSz), NgayDaXuat(i), dcs[i].Dt, dcs[i].Hd, dcs[i].Lo, dcs[i].NgayNhap, dcs[i].LoaiNhap, G(a.Rows[i], cSl), G(a.Rows[i], cNet), done[i] ? (i < a.Cho.Count && a.Cho[i] > 0 ? "chờ " + FmtNum(a.Cho[i]) : G(a.Rows[i], EntryRules.XuatQtyCol(cols))) : sx.GetValueOrDefault(i, "") }).ToArray().ToList());
            grid.Refresh(); Info();
        }
        kho.SelectionChanged += (_, e) => { if (!sync && ReferenceEquals(e.Source, kho)) Avalonia.Threading.Dispatcher.UIThread.Post(() => Rebuild(true)); };
        khu.SelectionChanged += (_, e) => { if (!sync && ReferenceEquals(e.Source, khu)) Avalonia.Threading.Dispatcher.UIThread.Post(() => Rebuild(true)); };
        day.SelectionChanged += (_, e) => { if (!sync && ReferenceEquals(e.Source, day)) Avalonia.Threading.Dispatcher.UIThread.Post(() => Rebuild(false)); };
        anDa.IsCheckedChanged += (_, _) => { if (!sync) Rebuild(false); };
        m.Changed += () => Info();
        Rebuild(true);
        var top = new ToolRow { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(kho); top.Children.Add(khu); top.Children.Add(day);
        top.Children.Add(new TextBlock { Text = "Ngày xuất", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center }); top.Children.Add(ngayX); top.Children.Add(anDa);
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(go, Dock.Right); foot.Children.Add(go);
        // 1.518: chú thích tự xuống dòng — cửa sổ hẹp không đè lên nút
        var note = Muted("Dòng mờ đã xuất / đã chờ hết — không chọn được. Tích ô đầu dòng = hạ hết, hoặc gõ số kiện. Dòng vào tab «Chờ xử lý», CHƯA trừ vào kiểm kê.");
        note.TextWrapping = TextWrapping.Wrap; note.VerticalAlignment = VerticalAlignment.Center; note.Margin = new Thickness(14, 0);
        DockPanel.SetDock(info, Dock.Left); foot.Children.Add(info); foot.Children.Add(note);
        var root = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(foot); root.Children.Add(grid);
        var scr = owner.Screens.ScreenFromWindow(owner)?.WorkingArea; var sc = owner.RenderScaling <= 0 ? 1 : owner.RenderScaling;
        var w = new Window
        {
            Title = "Chọn dòng xuất — tích ô đầu dòng (hạ hết) hoặc gõ số kiện, dòng vào Chờ xử lý",
            Width = Math.Max(900, (scr?.Width ?? 1400) / sc * 0.92), Height = Math.Max(560, (scr?.Height ?? 860) / sc * 0.88),
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = AppTheme.Card, MinWidth = 700, MinHeight = 420,
            Content = new Border { Padding = new Thickness(14, 12), Child = root },
        };
        string? error = null; EntryService.XuatResult? res = null;
        go.Click += async (_, _) =>
        {
            Harvest();
            if (!TryDt(ngayX.Text, out var dX)) { await Ui.Message(w, "Ngày xuất dạng dd/MM/yyyy.", "Chọn dòng xuất"); return; }
            var items = sx.Where(kv => !done[kv.Key] && Ui.TryParseNumber(kv.Value, out var v) && v > 0 && kv.Key < a.Origin.Count && a.Origin[kv.Key].PageId.Length > 0)
                .Select(kv => new EntryService.ChoReq(a.Origin[kv.Key].PageId, a.Origin[kv.Key].Row, kv.Value)).ToList();
            go.IsEnabled = false;
            try { res = await Task.Run(() => Ent.HaCho(items, dX.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture))); w.Close(); }
            catch (SheetConflictException) { error = "Có trang vừa bị máy khác sửa. Mở lại «Chọn dòng xuất» rồi thử lại."; w.Close(); }
            catch (BusinessException ex) { await Ui.Message(w, ex.Message, "Chọn dòng xuất"); go.IsEnabled = true; }
        };
        XuatPickerWindow = w; w.Closed += (_, _) => XuatPickerWindow = null;
        await Ui.Show(this, w);
        if (error is not null) { await Ui.Message(this, error, "Chọn dòng xuất"); return; }
        if (res is null) return;
        _xtMode = 1;   // hiện ngay tab Chờ xử lý
        _entry?.ReopenCurrent();
        await LoadAsync();
        if (res.Skipped.Count > 0) await Ui.Message(this, $"Đã đưa {res.Rows} dòng vào Chờ xử lý. Bỏ qua {res.Skipped.Count} dòng:\n" + string.Join("\n", res.Skipped.Take(15)) + (res.Skipped.Count > 15 ? "\n…" : ""), "Chọn dòng xuất");
    }

    /// <summary>1.331: «Hoàn xuất» các dòng đang chọn ở bảng xuất (bắt buộc lý do, ghi nhật ký).</summary>
    private async Task XuatHoan()
    {
        var sel = _xtg.PickedRows.Where(r => r < _xtOrigin.Count && _xtOrigin[r].PageId.Length > 0).Distinct().ToList();
        if (sel.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) các dòng cần hoàn xuất rồi bấm «Hoàn xuất».", "Hoàn xuất"); return; }
        var why = await Ui.Prompt(this, $"Hoàn xuất {sel.Count} dòng: xóa Số lượng xuất và Ngày xuất ở trang nguồn, dòng được mở khóa.\nNhập lý do (ghi vào nhật ký):", "Hoàn xuất");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do hoàn xuất.", "Hoàn xuất"); return; }
        if (_entry is { IsDirty: true } && !await _entry.FlushAsync()) return;
        int n;
        try { n = await Task.Run(() => Ent.HoanXuat(sel.Select(r => _xtOrigin[r]), why)); }
        catch (SheetConflictException) { await Ui.Message(this, "Có trang vừa bị máy khác sửa. Bấm «Tải lại» rồi thử lại.", "Hoàn xuất"); return; }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Hoàn xuất"); return; }
        _entry?.ReopenCurrent();
        await LoadAsync();
        _xtCap.Text = $"Đã hoàn xuất {n} dòng";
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

    private async Task XuatExport(int level, XuatTheoSoDo.Options? opt = null)
    {
        var a = XuatCur();
        if (a is null || _xtShown.Count == 0 || _xtRange is null) { await Ui.Message(this, "Chưa có dữ liệu để xuất."); return; }
        var loc = XuatLocLabel();
        var path = await Ui.SaveFile(this, "Xuất kiểm kê", XuatFileName(loc.Length > 0 ? " " + loc.Replace(" · ", " ") : ""), "xlsx", "Excel");
        if (path is null) return;
        var ord = XuatOrder(a.Columns); var ocols = XuatPermute(a.Columns, ord);
        var tt = XuatSheetTomTat(_xtShown.Count, loc); var xx = XuatSheetXuat();
        var extra = new List<(string, IReadOnlyList<GridColumn>, IReadOnlyList<IReadOnlyList<string>>)> { ("Tóm tắt đợt", tt.Cols, tt.Rows), ("Đã xuất", xx.Cols, xx.Rows) };
        if (_chShown.Count > 0)   // 1.339: hàng đã hạ khỏi kệ, chưa xuất
        {
            var cc = new List<GridColumn> { new("t", "Trang kiểm kê", 190), new("v", "Vị trí kệ cũ", 130), new("m", "Mã hàng", 230), new("z", "Size", 70), new("s", "SL chờ (kiện)", 100), new("n", "Net (kg)", 100), new("g", "Ngày xuất", 100), new("d", "Số ngày chờ", 90) };
            extra.Add(("Hàng chờ xử lý", cc, _chShown.Select(r => (IReadOnlyList<string>)new[] { r.PageName, r.Item.Vt, r.Item.Ma, r.Size, FmtNum(r.Item.Sl), r.Valid ? r.Net.ToString("0.##", CultureInfo.InvariantCulture) : "", r.Item.NgayHa, ChoDays(r.Item.NgayHa).ToString(CultureInfo.InvariantCulture) }).ToList()));
        }
        if (level < 0)
        {
            var sheets = new List<(string, IReadOnlyList<GridColumn>, IReadOnlyList<IReadOnlyList<string>>)> { ("Dòng đã xuất", ocols, _xtShown.Select(r => XuatPermute(r, ord)).ToList()) };
            sheets.AddRange(extra);
            if (await Ui.RunAsync(this, () => Task.Run(() => Ent.ExportSheets(path, sheets)))) Ui.Exported(this, path);
            return;
        }
        // 1.334: theo mẫu Phiếu in vị trí, mỗi dãy 1 sheet, Số lượng = còn lại, chỉ trong bộ lọc Kho / Khu / Dãy đang chọn
        var so = App.Services.SoDo; var prow = _xtShown.Select(r => XuatPermute(r, ord).ToArray()).ToList();
        var (fKho, fKhu, fDay) = XuatSelLoc();
        var o = opt ?? new XuatTheoSoDo.Options(false, false, false);
        var pages = await Task.Run(() =>
        {
            HashSet<string> codes; try { codes = XuatTheoSoDo.FilterCodes(so.AllCodes(), fKho, fKhu, fDay); } catch { codes = new(); }
            return XuatPhieuViTri.Build(ocols, prow, codes, o, (m, t) => { try { return so.LabelPartsKk(m, t); } catch { return ("", ""); } });
        });
        if (await Ui.RunAsync(this, () => Task.Run(() => Ent.ExportPhieuViTri(path, pages, extra)))) Ui.Exported(this, path);
    }
    private async Task XuatExportSplit()
    {
        var ask = await XuatTachDialog.Ask(this);
        if (ask is null) return;
        await XuatExport(ask.Value.Level, ask.Value.Opt);
    }
}
