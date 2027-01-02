using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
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
/// 1.342 — tab «Tồn kiểm kê» (người dùng duyệt mẫu 05/12/2026): tồn theo NGÀY tính từ sổ lịch sử xuất (<see cref="EntryService.SoSheet"/>), không sửa số liệu nhập.
/// Tab «Xuất kiểm kê» giữ nguyên. Dùng chung số liệu đã gộp của tab Xuất (<c>_xtAgg</c>, <c>_xtSo</c>). Cột gọn: Vị trí · Mã hàng · Size · Trọng lượng · Số lượng · SL xuất · Còn lại · Net còn lại.
/// 1.456 (người dùng 18/12): thêm ở cuối Lô · Đặc tính · Ngày nhập · Loại nhập · Ghi chú — Lô / Ghi chú lấy ở trang; Đặc tính, Ngày nhập, Loại nhập
/// như cột đối chiếu 1.452 (<see cref="DoiChieuXuat.Maker"/>: trang trống → Tồn vị trí / số RO). Excel theo đúng các cột này.
/// Tab con «Sổ xuất» xem từng lần xuất; «Đối chiếu sổ» ghi phần lệch / số xuất cũ vào sổ; «Xuất Excel» = đúng bảng đang hiện (1 sheet phẳng + Tóm tắt).
/// </summary>
public sealed partial class KiemKeView
{
    private readonly ComboBox _tnKho = new() { MinWidth = 120, VerticalAlignment = VerticalAlignment.Center }, _tnKhu = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center }, _tnDay = new() { MinWidth = 110, VerticalAlignment = VerticalAlignment.Center }, _tnHien = new() { MinWidth = 150, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _tnDate = new() { Width = 100, FontSize = 12.5, PlaceholderText = "dd/MM/yyyy", VerticalAlignment = VerticalAlignment.Center };
    private readonly GridModel _tnm = new() { ReadOnly = true };
    private SheetGrid _tng = null!;
    private readonly TextBlock _tnCap = new() { FontWeight = Avalonia.Media.FontWeight.Bold, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBlock _tnInfo = new() { Classes = { "muted" }, Tag = "keep", FontSize = 12, TextWrapping = Avalonia.Media.TextWrapping.Wrap };
    private Button _tnSegTon = null!, _tnSegSo = null!, _tnBtnXls = null!, _tnBtnDb = null!;
    private List<EntryService.SoItem> _xtSo = new();
    /// <summary>1.508 (người dùng 28/12): ẩn dòng ĐÃ XUẤT HẾT (<see cref="XuatKk.Het(IReadOnlyList{GridColumn}, IReadOnlyList{string})"/>); xuất một phần và vị trí không có mã vẫn hiện. Nhớ theo tài khoản trên máy.</summary>
    private Button _tnAn = null!;
    private bool _tnAnOn;
    private static string TnAnKey => "ui_tonkk_an:" + (App.Services.Session.Username ?? "").ToLowerInvariant();
    private int _tnMode;                 // 0 = Tồn theo ngày · 1 = Sổ xuất
    private bool _tnBuilt, _tnSync;
    private TonKk.Result? _tnRes;
    private List<GridColumn> _tnCols = new(); private List<string[]> _tnShown = new();
    private List<(string PageId, int Row)> _tnSrc = new();   // 1.503: trang + dòng gốc của từng dòng đang hiện (Row = -1: không tìm thấy)
    private List<int> _tnIdx = new();    // dòng của _xtAgg hiện trong bảng tồn

    private Control BuildTon()
    {
        _tng = new SheetGrid(_tnm) { SpareRows = 0 };
        _tng.TotalsRowFilter = r => !(_tnMode == 0 && r >= 0 && r < _tnm.RowCount && XuatKk.Het(_tnm.Columns, c => _tnm.Get(r, c)));   // 1.355
        _tng.DoubleTapped += (_, e) => { if (_tng.IsDataCell(e)) { e.Handled = true; TonOpenSource(); } };   // 1.503
        _tnDate.Text = DateTime.Today.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);
        void Post(Action a) => Avalonia.Threading.Dispatcher.UIThread.Post(() => { if (!_tnSync) a(); });
        foreach (var b in new[] { _tnKho, _tnKhu, _tnDay, _tnHien }) b.SelectionChanged += (_, e) => { if (!_tnSync && ReferenceEquals(e.Source, b)) Post(TonShow); };
        void Commit() { if (_tnSync) return; _tnSync = true; try { _tnDate.Text = EntryRules.NormNgay(_tnDate.Text, DateTime.Today); } finally { _tnSync = false; } TonShow(); }
        _tnDate.LostFocus += (_, _) => Commit();
        _tnDate.TextChanged += (_, _) => { if (!_tnSync && _tnDate.Text is { Length: >= 8 } t && TonKk.ParseDay(t, out _)) Post(TonShow); };
        _tnDate.KeyDown += (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) Commit(); };
        _tnSegTon = Btn("Tồn theo ngày", () => { _tnMode = 0; TonShow(); });
        _tnSegSo = Btn("Sổ xuất", () => { _tnMode = 1; TonShow(); }, tip: "Từng lần xác nhận xuất / hoàn xuất — chỉ thêm dòng, không sửa");
        _tnAnOn = App.Services.Settings.Get(TnAnKey, "0") == "1";
        _tnAn = Btn("Ẩn mã đã xuất", () => { _tnAnOn = !_tnAnOn; App.Services.Settings.Set(TnAnKey, _tnAnOn ? "1" : "0"); TonShow(); }, tip: "Ẩn các dòng đã xuất hết (Còn lại = 0) đến ngày đang chọn. Dòng mới xuất một phần vẫn hiện. Bấm lần nữa để hiện lại.");
        _tnBtnXls = new Button { Content = "⤓ Xuất Excel ▾", Padding = new Thickness(10, 4), FontSize = 12.5 };   // 1.539: 2 kiểu file
        var xls = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedRight };
        void Muc(string t, string tip, Func<Task> run) { var mi = new MenuItem { Header = t, FontSize = 12.5 }; ToolTip.SetTip(mi, tip); mi.Click += async (_, _) => await run(); xls.Items.Add(mi); }
        Muc("Bảng đầy đủ", "Đúng bảng đang hiện (theo ngày + bộ lọc đã chọn), mã hàng đầy đủ + sheet Tóm tắt", TonExport);
        Muc("Bản in kiểm tra · mã rút gọn", "Ít cột, vừa giấy A4 dọc, mã viết gọn như Phiếu In vị trí (BTP 13/15), có cột trống «Kiểm lại»; theo đúng các dòng đang lọc trên bảng", TonInExport);
        _tnBtnXls.Flyout = xls;
        _tnBtnDb = Btn("Đối chiếu sổ", async () => await TonDongBo(), tip: "Ghi vào sổ phần «Số lượng xuất» trên trang chưa có trong sổ (số xuất cũ, sửa tay) — đánh dấu ⚑ nạp từ dữ liệu cũ");
        _tnBtnXls.IsVisible = _export;
        _tnBtnDb.IsVisible = App.Services.Session.Can(EntryService.PermKey, Perm.Edit);
        var bar = new ToolRow { Margin = new Thickness(0, 8, 0, 6) };
        foreach (var c in new Control[] { _tnKho, _tnKhu, _tnDay, _tnSegTon, _tnSegSo, _tnHien, _tnAn }) bar.Children.Add(c);
        bar.Children.Add(ToolRow.Gap());
        bar.Children.Add(new TextBlock { Text = "Tồn đến ngày", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center });
        bar.Children.Add(_tnDate); bar.Children.Add(_tnBtnXls); bar.Children.Add(_tnBtnDb);
        var cap = new StackPanel { Spacing = 2, Margin = new Thickness(8, 4) }; cap.Children.Add(_tnCap); cap.Children.Add(_tnTatBox); cap.Children.Add(_tnInfo);
        _tnTatBox.Children.Add(_tnTatText);
        if (_entry is not null) _tnTatBox.Children.Add(Btn("Xem trang tắt", () => { Ui.MoTab(_tabs, TNhap); _entry.MoTrangTat(); }));
        var box = new DockPanel(); DockPanel.SetDock(cap, Dock.Top); box.Children.Add(cap); box.Children.Add(_tng);
        var root = new DockPanel();
        DockPanel.SetDock(bar, Dock.Top); root.Children.Add(bar); root.Children.Add(Framed(box));
        return root;
    }

    private void RenderTon()
    {
        _tnBuilt = true;
        if (!_xtBuilt || _xtCu) RenderXuat();   // nạp số liệu dùng chung (XuatReload gọi lại TonShow khi xong)
        else TonShow();
    }

    /// <summary>1.503 (người dùng 27/12): nhấn đúp 1 dòng → mở đúng trang kiểm kê gốc, đúng dòng, đúng cột để sửa (ESC quay lại đây).</summary>
    private async void TonOpenSource()
    {
        var r = _tng.Row; if (r < 0 || r >= _tnSrc.Count) return;
        var (pid, row) = _tnSrc[r];
        if (row < 0) { await Ui.Message(this, "Không tìm thấy dòng kiểm kê của lần xuất này trên trang (vị trí hoặc mã hàng đã được sửa).", "Tồn kiểm kê"); return; }
        if (Ent.Pages(false).All(p => p.Id != pid)) { await Ui.Message(this, "Không còn trang nguồn của dòng này (đã xóa hoặc vào thùng rác).", "Tồn kiểm kê"); return; }
        var cot = _tng.Col >= 0 && _tng.Col < _tnm.ColCount ? GridFilter.Fold(_tnm.Columns[_tng.Col].Header).Trim() : "";
        OpenEntry(pid, row, cot switch { "sl xuat" => "so luong xuat", _ => cot });
    }

    /// <summary>Cùng cách so với sổ xuất (<see cref="TonKk"/>): bỏ dấu cách, không phân biệt hoa thường.</summary>
    private static string SoKey(string? x) => (x ?? "").Replace(" ", "").ToUpperInvariant();

    // 1.531: trang tắt «Tồn» ở Danh sách trang — chỉ bỏ khỏi tab này, Xuất kiểm kê vẫn dùng đủ _xtAgg / _xtPages
    private readonly WrapPanel _tnTatBox = new() { ItemSpacing = 8, IsVisible = false };
    private readonly TextBlock _tnTatText = new() { FontSize = 12.5, Tag = "keep", TextWrapping = Avalonia.Media.TextWrapping.Wrap, VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Brush("#9A5B00") };
    private HashSet<string> TonTatIds() => _xtPages.Where(p => p.TonTat).Select(p => p.Id).ToHashSet();
    private List<EntryService.PageInfo> TonPages() => _xtPages.Where(p => !p.TonTat).ToList();
    /// <summary>Như <see cref="XuatCur"/> nhưng đã bỏ dòng của trang tắt; mẫu đang chọn không còn dòng nào thì lấy mẫu khác còn hàng.</summary>
    private EntryService.Aggregated? TonCur()
    {
        var tat = TonTatIds(); if (tat.Count == 0) return XuatCur();
        if (XuatCur()?.BoTrang(tat) is { Rows.Count: > 0 } a) return a;
        return _xtAgg.Select(x => x.BoTrang(tat)).Where(x => x.Rows.Count > 0).MaxBy(x => x.Rows.Count);
    }

    private DateTime TonDay() => TonKk.ParseDay(_tnDate.Text, out var d) ? d.Date : DateTime.Today;


    private void TonShow()
    {
        if (!_tnBuilt) return;
        _tnSegTon.Classes.Set("primary", _tnMode == 0); _tnSegSo.Classes.Set("primary", _tnMode == 1);
        _tnAn.IsVisible = _tnMode == 0; _tnAn.Classes.Set("primary", _tnAnOn);
        var tatPg = _xtPages.Where(p => p.TonTat).ToList(); var tatId = tatPg.Select(p => p.Id).ToHashSet();
        var so = tatId.Count == 0 ? _xtSo : _xtSo.Where(s => !tatId.Contains(s.PageId)).ToList();
        _tnSegSo.Content = $"Sổ xuất ({so.Count})";
        _tnTatBox.IsVisible = tatPg.Count > 0;
        _tnTatText.Text = $"Không tính {tatPg.Count} trang đang tắt: " + string.Join(", ", tatPg.Take(6).Select(p => p.Name)) + (tatPg.Count > 6 ? "…" : "");
        var a = TonCur();
        _tnBtnXls.IsEnabled = _tnMode == 0 && a is not null && a.Rows.Count > 0;
        if (a is null)
        {
            _tnSrc = new(); _tnm.Load(new[] { new GridColumn("x", tatPg.Count > 0 ? "Mọi trang kiểm kê đều đang tắt «Tồn»" : "Không có trang kiểm kê nào trong đợt này", 380) }, new List<string[]>()); _tng.Refresh();
            _tnCap.Text = "Không có dữ liệu"; _tnInfo.Text = ""; return;
        }
        var cols = a.Columns;
        var vtc = EntryRules.VtCol(cols);
        string Vt(string[] r) => vtc >= 0 && vtc < r.Length ? r[vtc] : "";
        var ids = a.Origin; var day = TonDay();
        // Kho / Khu / Dãy theo dòng (tồn) hoặc theo dòng sổ
        var pool = _tnMode == 0 ? a.Rows.Select(r => SoDoCore.Parse(Vt(r))).ToList() : so.Select(s => SoDoCore.Parse(s.Vt)).ToList();
        var kho = Tag(_tnKho); var khu = Tag(_tnKhu); var dy = Tag(_tnDay); var hien = Tag(_tnHien);
        _tnSync = true;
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
            var ps = pool.Where(x => x is not null).Select(x => x!).ToList();
            Fill(_tnKho, "Kho: tất cả", ps.Select(x => x.Kho), k => SoDoCore.KhoLabel(k), ref kho);
            var inKho = ps.Where(x => kho.Length == 0 || x.Kho == kho).ToList();
            Fill(_tnKhu, "Khu: tất cả", inKho.Select(x => x.Khu), k => k == "Z" ? "Chưa có vị trí" : "Khu " + k, ref khu);
            var inKhu = inKho.Where(x => khu.Length == 0 || x.Khu == khu).ToList();
            Fill(_tnDay, "Dãy: tất cả", inKhu.Select(x => SoDoCore.Two(x.D)), k => "Dãy " + k, ref dy);
            if (_tnHien.Items.Count == 0)
            {
                foreach (var (k, t) in new[] { ("", "Hiện: tất cả"), ("xuat", "Chỉ dòng đã xuất"), ("con", "Chỉ còn hàng") }) _tnHien.Items.Add(new ComboBoxItem { Tag = k, Content = t });
                _tnHien.SelectedIndex = 0;
            }
        }
        finally { _tnSync = false; }
        bool Loc(SoDoCore.VtParts? p) => p is { } q ? (kho.Length == 0 || q.Kho == kho) && (khu.Length == 0 || q.Khu == khu) && (dy.Length == 0 || SoDoCore.Two(q.D) == dy) : kho.Length == 0 && khu.Length == 0 && dy.Length == 0;
        if (_tnMode == 1)
        {
            var pg = TonPages().ToDictionary(p => p.Id, p => p.Name);
            var list = _xtSo.Where(s => pg.ContainsKey(s.PageId) && Loc(SoDoCore.Parse(s.Vt)))
                .OrderByDescending(s => TonKk.ParseDay(s.Ngay, out var d) ? d : DateTime.MinValue).ThenByDescending(s => s.At, StringComparer.Ordinal).ToList();
            var sc = new List<GridColumn> { new("n", "Ngày", 100) { ReadOnly = true }, new("v", "Vị trí", 130) { ReadOnly = true }, new("m", "Mã hàng", 240) { ReadOnly = true }, new("s", "SL (+xuất / −hoàn)", 130, "number") { ReadOnly = true },
                new("g", "Nguồn", 170) { ReadOnly = true }, new("b", "Người", 90) { ReadOnly = true }, new("t", "Trang kiểm kê", 190) { ReadOnly = true }, new("c", "Ghi chú", 300) { ReadOnly = true } };
            _tnm.Load(sc, list.Select(s => new[] { s.Ngay, s.Vt, s.Ma, (s.Sl > 0 ? "+" : "") + FmtNum(s.Sl), EntryService.SoNguonText(s.Nguon), s.By, pg[s.PageId], s.Ghi }).ToList());
            _tng.CellBackground = (r, c) => r >= 0 && r < list.Count && list[r].Nguon == EntryService.NguonNapCu ? AppTheme.Brush("#E6F0FC") : null;
            _tng.Refresh(); _tnIdx = new();
            var src = new Dictionary<(string, string, string), int>();
            foreach (var g in _xtAgg)
            {
                int gv = EntryRules.VtCol(g.Columns), gm = XuatKk.MaCol(g.Columns);
                for (var i = 0; i < g.Rows.Count && i < g.Origin.Count; i++)
                    if (gv >= 0 && gm >= 0) src.TryAdd((g.Origin[i].PageId, SoKey(g.Rows[i][gv]), SoKey(g.Rows[i][gm])), g.Origin[i].Row);
            }
            _tnSrc = list.Select(s => (s.PageId, src.TryGetValue((s.PageId, SoKey(s.Vt), SoKey(s.Ma)), out var ri) ? ri : -1)).ToList();
            _tnCap.Text = $"Sổ xuất  ·  {list.Count:#,0} dòng sổ  ·  chỉ thêm dòng, không sửa / xóa";
            _tnInfo.Text = "⚑ Dòng xanh = nạp từ dữ liệu cũ (chỉ có Ngày xuất cuối). Nếu dòng đó đã xuất nhiều ngày thì toàn bộ tính vào ngày cuối nên tồn các ngày trước đó bị cao hơn thực tế.";
            return;
        }
        var res = TonKk.AsOf(cols, a.Rows, ids, _xtSo, day); _tnRes = res;
        int cMa = XuatKk.MaCol(cols), cSz = ColBy(cols, h => h == "size"), cTl = ColBy(cols, h => h == "trong luong"), cSl = ColBy(cols, h => h == "so luong"), cX = EntryRules.XuatQtyCol(cols);
        int cNg = XuatKk.NgayCol(cols), cCl = ColBy(cols, h => h == "so luong con lai"), cNet = ColBy(cols, h => h.StartsWith("tong net") && h.Contains("con lai"));
        var an = _tnAnOn; var soAn = 0;
        _tnIdx = Enumerable.Range(0, res.Rows.Count).Where(i =>
        {
            if (!Loc(SoDoCore.Parse(Vt(res.Rows[i])))) return false;
            var r = res.Rows[i]; var xq = cX >= 0 && cX < r.Length && Ui.TryParseNumber(r[cX], out var v) ? v : 0; var cl = cCl >= 0 && Ui.TryParseNumber(r[cCl], out var w) ? w : 0;
            if (!(hien == "xuat" ? xq > 0 : hien == "con" ? cl > 0 : true)) return false;
            if (!an || !XuatKk.Het(cols, r)) return true;
            soAn++; return false;
        }).ToList();
        string G(string[] r, int c) => c >= 0 && c < r.Length ? r[c] ?? "" : "";
        var dcOf = DoiChieuXuat.Maker(cols.Select(c => c.Header), _xtRo);   // 1.456: Lô · Đặc tính · Ngày nhập · Loại nhập (trang trống → Tồn vị trí / số RO)
        int cGc = ColBy(cols, h => h == "ghi chu");
        var tcols = new List<GridColumn> { new("v", "Vị trí", 130) { ReadOnly = true }, new("m", "Mã hàng", 240) { ReadOnly = true }, new("z", "Size", 70) { ReadOnly = true, Center = true }, new("t", "Trọng lượng", 100, "number") { ReadOnly = true },
            new("s", "Số lượng", 100, "number") { ReadOnly = true }, new("x", "SL xuất", 100, "number") { ReadOnly = true }, new("d", "Ngày xuất", 100) { ReadOnly = true, Center = true }, new("c", "Còn lại", 100, "number") { ReadOnly = true }, new("n", "Net còn lại (kg)", 130, "number") { ReadOnly = true },
            new("lo", "Lô", 120) { ReadOnly = true }, new("dt", "Đặc tính", 110) { ReadOnly = true }, new("nn", "Ngày nhập", 95) { ReadOnly = true, Center = true }, new("ln", "Loại nhập", 120) { ReadOnly = true },
            new("g", "Ghi chú", 220) { ReadOnly = true } };
        var shown = _tnIdx; _tnSrc = shown.Select(i => i < ids.Count ? ids[i] : ("", -1)).ToList();
        _tnCols = tcols; _tnShown = shown.Select(i => { var r = res.Rows[i]; var dc = dcOf(r);
            return new[] { G(r, vtc), G(r, cMa), G(r, cSz), G(r, cTl), G(r, cSl), G(r, cX), G(r, cNg), G(r, cCl), G(r, cNet), dc.Lo, dc.Dt, dc.NgayNhap, dc.LoaiNhap, G(r, cGc).Trim() }; }).ToList();
        _tnm.Load(tcols, _tnShown);
        _tng.CellBackground = (r, c) => r >= 0 && r < shown.Count && cX >= 0 && Ui.TryParseNumber(G(res.Rows[shown[r]], cX), out var v) && v > 0 ? AppTheme.Brush("#E6F0FC") : null;
        _tng.Refresh();
        _tnCap.Text = $"Tồn kiểm kê đến hết ngày {day:dd/MM/yyyy}  ·  {shown.Count:#,0} dòng  ·  {TonPages().Count} trang kiểm kê" + (soAn > 0 ? $"  ·  đang ẩn {soAn:#,0} dòng đã xuất hết" : "");
        _tnInfo.Text = res.FallbackRows > 0 ? $"⚠ {res.FallbackRows} dòng đã xuất nhưng chưa có trong sổ — tạm tính theo Ngày xuất trên trang. Bấm «Đối chiếu sổ» để ghi vào sổ." : "Tồn = Số lượng trên trang − số đã xuất đến hết ngày chọn. Hàng chờ xử lý (tạm gửi) vẫn nằm trong tồn. Nhấn đúp 1 dòng = mở trang gốc để sửa.";
    }

    private async Task TonDongBo()
    {
        if (_xtPages.Count == 0) { await Ui.Message(this, "Chưa có trang kiểm kê nào trong đợt.", "Đối chiếu sổ"); return; }
        if (_entry is { IsDirty: true } && !await _entry.FlushAsync()) return;
        var ids = _xtPages.Select(p => p.Id).ToList();
        List<EntryService.SoDiff> diffs;
        try { diffs = await Task.Run(() => Ent.SoLech(ids)); }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Đối chiếu sổ"); return; }
        if (diffs.Count == 0) { await Ui.Message(this, "Sổ xuất đã khớp «Số lượng xuất» trên mọi trang kiểm kê.", "Đối chiếu sổ"); return; }
        var more = diffs.Where(d => d.Xuat > d.So).ToList(); var less = diffs.Where(d => d.Xuat < d.So).ToList();
        var txt = $"{diffs.Count} dòng kiểm kê lệch giữa «Số lượng xuất» trên trang và sổ xuất:\n"
            + (more.Count > 0 ? $"• {more.Count} dòng trang xuất nhiều hơn sổ (+{FmtNum(more.Sum(d => d.Xuat - d.So))} kiện) → ghi thêm vào sổ, ngày = Ngày xuất trên trang (⚑ nạp từ dữ liệu cũ nếu sổ chưa có gì)\n" : "")
            + (less.Count > 0 ? $"• {less.Count} dòng trang xuất ít hơn sổ (−{FmtNum(less.Sum(d => d.So - d.Xuat))} kiện) → ghi dòng âm triệt tiêu\n" : "")
            + "\nSố liệu trên trang kiểm kê không bị đổi. Ghi vào sổ?";
        if (!await Ui.Confirm(this, txt, "Đối chiếu sổ", "Ghi vào sổ")) return;
        int n;
        try { n = await Task.Run(() => Ent.SoDongBo(ids)); }
        catch (SheetConflictException) { await Ui.Message(this, "Dữ liệu vừa đổi ở máy khác. Bấm «Tải lại» rồi thử lại.", "Đối chiếu sổ"); return; }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Đối chiếu sổ"); return; }
        await XuatReload();
        _tnCap.Text = $"Đã ghi {n} dòng vào sổ";
    }

    private string TonLoc() => string.Join(" · ", new[] { Tag(_tnKho).Length > 0 ? SoDoCore.KhoLabel(Tag(_tnKho)) : "", Tag(_tnKhu).Length > 0 ? "Khu " + Tag(_tnKhu) : "", Tag(_tnDay).Length > 0 ? "Dãy " + Tag(_tnDay) : "" }.Where(x => x.Length > 0));

    /// <summary>1.539: các dòng ĐANG THẤY trên bảng (kể cả lọc theo cột), kèm Tên hàng ở trang để ra mã rút gọn.</summary>
    private List<TonKkIn.Dong> TonInDong()
    {
        var res = _tnRes; var a = TonCur(); if (_tnMode != 0 || res is null || a is null) return new();
        var cT = ColBy(a.Columns, h => h == "ten hang");
        return Enumerable.Range(0, _tng.VCount).Select(_tng.ToModel).Where(m => m >= 0 && m < _tnShown.Count).Select(m =>
        {
            var r = _tnShown[m]; var g = res.Rows[_tnIdx[m]];
            return new TonKkIn.Dong(r[0], r[1], cT >= 0 && cT < g.Length ? g[cT] ?? "" : "", r[3], r[7], r[9], r[10], r[13]);
        }).ToList();
    }

    private async Task TonInExport()
    {
        var rows = TonInDong();
        if (rows.Count == 0) { await Ui.Message(this, "Không có dòng nào đang hiện để xuất."); return; }
        var day = TonDay(); var loc = TonLoc();
        var path = await Ui.SaveFile(this, "Bản in kiểm tra (mã rút gọn)", Ui.SafeFileName($"Kiem tra ton {day:dd.MM.yyyy}" + (loc.Length > 0 ? " " + loc.Replace(" · ", " ") : "")) + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.RunAsync(this, TonInGhi(path, rows, day, loc))) Ui.Exported(this, path);
    }
    private Func<Task> TonInGhi(string path, List<TonKkIn.Dong> rows, DateTime day, string loc)
    {
        var so = App.Services.SoDo; var title = "TỒN KIỂM KÊ" + (loc.Length > 0 ? " — " + loc : ""); var sub = $"Tồn đến hết ngày {day:dd/MM/yyyy} · In ngày {DateTime.Today:dd/MM/yyyy}";
        return () => Task.Run(() => Ent.ExportTonIn(path, title, sub, rows, (m, t) => { try { return so.LabelPartsKk(m, t).Tag; } catch { return ""; } }));
    }

    private async Task TonExport()
    {
        var a = TonCur(); var tatId = TonTatIds();
        if (a is null || a.Rows.Count == 0 || _xtRange is null) { await Ui.Message(this, "Chưa có dữ liệu để xuất."); return; }
        var day = TonDay(); var res = TonKk.AsOf(a.Columns, a.Rows, a.Origin, _xtSo, day);
        var loc = TonLoc();
        var path = await Ui.SaveFile(this, "Tồn kiểm kê theo ngày", Ui.SafeFileName($"Ton kiem ke den {day:dd.MM.yyyy}" + (loc.Length > 0 ? " " + loc.Replace(" · ", " ") : "")) + ".xlsx", "xlsx", "Excel");
        if (path is null) return;
        var cols = a.Columns;
        int cX = EntryRules.XuatQtyCol(cols);
        var later = 0; double laterQ = 0;
        for (var i = 0; i < a.Rows.Count; i++)
        {
            var q0 = cX >= 0 && cX < a.Rows[i].Length && Ui.TryParseNumber(a.Rows[i][cX], out var v0) ? v0 : 0;
            var q1 = cX >= 0 && cX < res.Rows[i].Length && Ui.TryParseNumber(res.Rows[i][cX], out var v1) ? v1 : 0;
            if (q0 - q1 > 1e-9) { later++; laterQ += q0 - q1; }
        }
        var choQ = _xtCho.Where(c => !tatId.Contains(c.Item.PageId) && (!TonKk.ParseDay(c.Item.NgayHa, out var d) || d.Date <= day)).ToList();
        var sumRows = new List<(string, string)>
        {
            ("Tồn đến hết ngày", day.ToString("dd/MM/yyyy")), ("Đợt kiểm kê", _xtRange.Chot ? $"Đã chốt bản v{_xtRange.Ver}" : $"Đang kiểm kê (từ {_xtRange.From:dd/MM/yyyy})"),
            ("Phạm vi", (loc.Length > 0 ? loc : "Tất cả") + (_tnAnOn ? " · đã ẩn dòng xuất hết" : "")), ("Số trang kiểm kê", TonPages().Count.ToString(CultureInfo.InvariantCulture)),
            ("Trang tắt «Tồn» (không tính)", tatId.Count == 0 ? "không có" : string.Join(", ", _xtPages.Where(p => p.TonTat).Select(p => p.Name))),
            ("Tổng Số lượng (kiểm kê, không tính dòng đã xuất hết)", FmtNum(ColSumRows(a, res, h => h == "so luong", false))), ("Tổng SL xuất (đến hết ngày)", FmtNum(res.Xuat)), ("Tổng Còn lại", FmtNum(res.ConLai)),
            ("Tổng Net còn lại (kg)", res.Net.ToString("#,0.00", CultureInfo.InvariantCulture)),
            ("Đang chờ xử lý (tạm gửi)", $"{choQ.Count} khoản · {FmtNum(choQ.Sum(c => c.Item.Sl))} kiện (vẫn tính trong tồn)"),
            ("Xuất SAU ngày chốt (không trừ)", $"{later} dòng · {FmtNum(laterQ)} kiện"),
            ("Dòng chưa có trong sổ", res.FallbackRows > 0 ? $"{res.FallbackRows} dòng — tính theo Ngày xuất trên trang" : "không có"),
            ("Lưu ý", "Số xuất nạp từ dữ liệu cũ (⚑) chỉ có Ngày xuất cuối; dòng xuất nhiều ngày tính toàn bộ vào ngày cuối."),
            ("Xuất bởi", App.Services.Session.Username + " · " + DateTime.Now.ToString("dd/MM/yyyy HH:mm")),
        };
        var extra = new List<(string, IReadOnlyList<GridColumn>, IReadOnlyList<IReadOnlyList<string>>)> { ("Tóm tắt", new List<GridColumn> { new("m", "Mục", 220), new("g", "Giá trị", 460) }, sumRows.Select(x => (IReadOnlyList<string>)new[] { x.Item1, x.Item2 }).ToList()) };
        var tonRows = _tnShown.Select(r => (IReadOnlyList<string>)r).ToList();
        if (tonRows.Count > 0)
        {   // 1.347: dòng Tổng cuối sheet (cộng đúng các dòng đang hiện, cùng cột với dòng Tổng trên bảng)
            var tot = new string[_tnCols.Count]; tot[0] = $"Tổng ({tonRows.Count} dòng)";
            for (var c = 0; c < _tnCols.Count; c++)
            {
                if (!GridTotals.DefaultSum(_tnCols[c].Header)) continue;
                double sum = 0; var any = false;
                foreach (var r in tonRows) if (!XuatKk.Het(_tnCols, r) && c < r.Count && double.TryParse(r[c], NumberStyles.Any, CultureInfo.InvariantCulture, out var d)) { sum += d; any = true; }
                if (any) tot[c] = sum.ToString("0.##", CultureInfo.InvariantCulture);
            }
            tonRows.Add(tot.Select(x => x ?? "").ToArray());
        }
        var tmp = new List<(string, IReadOnlyList<GridColumn>, IReadOnlyList<IReadOnlyList<string>>)> { ("Tồn kiểm kê", _tnCols, tonRows) };
        tmp.AddRange(extra);
        if (await Ui.RunAsync(this, () => Task.Run(() => Ent.ExportSheets(path, tmp)))) Ui.Exported(this, path);
    }

    private static double ColSumRows(EntryService.Aggregated a, TonKk.Result res, Func<string, bool> head, bool useRes)
    {
        var c = ColBy(a.Columns, head); if (c < 0) return 0;
        double s = 0; foreach (var r in useRes ? res.Rows : a.Rows) if (!XuatKk.Het(a.Columns, r) && c < r.Length && Ui.TryParseNumber(r[c], out var v)) s += v;
        return s;
    }
}
