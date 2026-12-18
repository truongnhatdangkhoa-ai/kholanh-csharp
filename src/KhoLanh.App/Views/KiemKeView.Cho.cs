using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.339 — tab «⏳ Chờ xử lý» của Xuất kiểm kê (người dùng duyệt mẫu 05/12/2026): hàng đã hạ khỏi kệ nhưng chưa xuất ra khỏi kho (tạm gửi).
/// «Chọn dòng xuất…» đưa dòng vào đây (chưa trừ kiểm kê); từ đây: «✓ Xác nhận xuất…» (nhập số thực xuất, phần còn lại ở lại chờ),
/// «↩ Trả về kệ…» (chia số kiện ra nhiều vị trí đích), «Hủy chờ». Lõi: <see cref="EntryService.HaCho"/> / <see cref="EntryService.XacNhanXuat"/> /
/// <see cref="EntryService.TraVeKe"/> / <see cref="EntryService.HuyCho"/>.
/// </summary>
public sealed partial class KiemKeView
{
    private int _xtMode;                       // 0 = Đã xuất · 1 = Chờ xử lý
    private readonly GridModel _chm = new();
    private bool _chLoading;
    private Button _xtBtnChoXls = null!;
    private SheetGrid _chg = null!;
    private Button _xtSegDone = null!, _xtSegCho = null!, _xtBtnXn = null!, _xtBtnTra = null!, _xtBtnHuy = null!;
    private List<EntryService.ChoRow> _xtCho = new(), _chShown = new();
    private bool _xtCanEntry;
    private string _xtCapDone = "";
    internal const int ChoWarnDays = 3;

    private void BuildChoUi(bool canEntry)
    {
        _xtCanEntry = canEntry;
        _chg = new SheetGrid(_chm) { SpareRows = 0, RowChecks = true, EmptyText = "Không có hàng nào đang chờ xử lý." };
        _chm.Changed += ChoGhiChanged;
        _chg.DoubleTapped += (_, _) => ChoOpenSource();
        _chg.CellBackground = (r, c) => r >= 0 && r < _chShown.Count ? ChoBg(_chShown[r]) : null;
        _chg.CellTip = (r, c) => r >= 0 && r < _chShown.Count ? ChoTip(_chShown[r]) : null;
        _xtSegDone = Btn("Đã xuất", () => { _xtMode = 0; ApplyMode(); }, tip: "Dòng đã xuất ra khỏi kho");
        _xtSegCho = Btn("⏳ Chờ xử lý", () => { _xtMode = 1; ApplyMode(); }, tip: "Hàng đã hạ khỏi kệ nhưng chưa xuất ra khỏi kho (tạm gửi) — chưa trừ vào kiểm kê");
        _xtBtnXn = Btn("✓ Xác nhận xuất…", async () => await ChoXacNhan(), primary: true, tip: "Tích các dòng chờ rồi bấm — nhập số thực xuất; phần còn lại ở lại Chờ xử lý");
        _xtBtnChoXls = Btn("⤓ Xuất Excel", async () => await ChoExport(), tip: "Xuất danh sách chờ theo khuôn phiếu xuất của Tồn theo vị trí (kèm Ghi chú)");
        _xtBtnTra = Btn("↩ Trả về kệ…", async () => await ChoTra(), tip: "Chọn 1 dòng chờ — chia số kiện ra một hoặc nhiều vị trí đích (đổi vị trí)");
        _xtBtnHuy = Btn("Hủy chờ", async () => await ChoHuy(), danger: true, tip: "Hàng quay lại kệ cũ — bỏ khỏi Chờ xử lý, số liệu kiểm kê không đổi");
    }

    private static IBrush? ChoBg(EntryService.ChoRow r) => !r.Valid ? AppTheme.Brush("#FDE8E6") : ChoDays(r.Item.NgayHa) > ChoWarnDays ? AppTheme.Brush("#FFF2D6") : null;
    private static string? ChoTip(EntryService.ChoRow r) => !r.Valid ? "Không còn dòng này trong trang kiểm kê — bấm «Hủy chờ»"
        : ChoDays(r.Item.NgayHa) > ChoWarnDays ? $"Đã chờ {ChoDays(r.Item.NgayHa)} ngày — nên xác nhận xuất hoặc trả về kệ" : $"Hạ ngày {r.Item.NgayHa} · {r.Item.By}";
    private static int ChoDays(string ngay) => DateTime.TryParseExact(ngay, "dd/MM/yyyy", CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? Math.Max(0, (DateTime.Today - d).Days) : 0;

    /// <summary>Đổ bảng Chờ xử lý theo bộ lọc Kho / Khu / Dãy đang chọn.</summary>
    private void ChoShow()
    {
        var (kho, khu, day) = XuatSelLoc();
        bool Keep(EntryService.ChoRow r)
        {
            var p = SoDoCore.Parse(r.Item.Vt);
            return p is { } q ? (kho.Length == 0 || q.Kho == kho) && (khu.Length == 0 || q.Khu == khu) && (day.Length == 0 || SoDoCore.Two(q.D) == day) : kho.Length == 0 && khu.Length == 0 && day.Length == 0;
        }
        _chShown = _xtCho.Where(Keep).ToList();
        var cols = new List<GridColumn>
        {
            new("vt", "Vị trí kệ cũ", 140), new("ma", "Mã hàng", 240), new("sz", "Size", 80) { Center = true },
            new("dt", "Đặc tính", 100), new("hd", "Hợp đồng", 110), new("lo", "Lô", 120), new("nn", "Ngày nhập", 95) { Center = true }, new("ln", "Loại nhập", 120),   // 1.452: đối chiếu
            new("sl", "SL chờ (kiện)", 110, "number"), new("net", "Net (kg)", 100, "number"), new("ng", "Ngày xuất", 100), new("cho", "Chờ", 110), new("ghi", "Ghi chú", 260), new("t", "Trang kiểm kê", 190),
        };
        foreach (var c in cols) c.ReadOnly = c.Key != "ghi" && c.Key != "sl" && c.Key != "ng";
        _chLoading = true;
        _chm.Load(cols, _chShown.Select(r => new[]
        {
            r.Item.Vt, r.Item.Ma, r.Size, r.Dt, r.Dc.Hd, r.Dc.Lo, r.Dc.NgayNhap, r.Dc.LoaiNhap, Q(r.Item.Sl), r.Valid ? Kg(r.Net) : "", r.Item.NgayHa,
            !r.Valid ? "⚠ không còn dòng" : ChoDays(r.Item.NgayHa) is var n && n <= 0 ? "hôm nay" : n + " ngày", r.Item.Ghi, r.PageName,
        }).ToList());
        _chLoading = false;
        _chg.Refresh();
        ApplyMode();
    }

    /// <summary>Ghi chú nhập trực tiếp ở bảng Chờ xử lý: lưu ngay vào khoản chờ, không đụng số liệu kiểm kê.</summary>
    private void ChoGhiChanged()
    {
        if (_chLoading || _chm.RowCount != _chShown.Count) return;
        int Ci(string k) => _chm.Columns.ToList().FindIndex(c => c.Key == k);
        var gc = Ci("ghi"); var sc = Ci("sl"); var nc = Ci("ng"); var any = false; var redo = false;
        if (gc < 0 || sc < 0 || nc < 0) return;
        for (var i = 0; i < _chShown.Count; i++)
        {
            var cur = _chShown[i];
            var q = (_chm.Row(i)[sc] ?? "").Trim();
            if (q != Q(cur.Item.Sl))
            {
                try
                {
                    if (!double.TryParse(q.Replace(",", ""), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var nq)) throw new Exception("Số lượng chờ không hợp lệ.");
                    var got = Ent.SetChoSl(cur.Item.Id, nq);
                    cur = cur with { Item = cur.Item with { Sl = got }, Net = got * cur.Tl }; _chShown[i] = cur; any = true; redo = true;
                }
                catch (Exception ex) { _ = Ui.Message(this, ex.Message); redo = true; }
            }
            var ng = (_chm.Row(i)[nc] ?? "").Trim();
            if (ng != cur.Item.NgayHa)
            {
                try { var got = Ent.SetChoNgay(cur.Item.Id, ng); cur = cur with { Item = cur.Item with { NgayHa = got } }; _chShown[i] = cur; any = true; redo = true; }
                catch (Exception ex) { _ = Ui.Message(this, ex.Message); redo = true; }
            }
            var v = (_chm.Row(i)[gc] ?? "").Trim();
            if (v == cur.Item.Ghi) continue;
            try { Ent.SetChoGhi(cur.Item.Id, v); _chShown[i] = _chShown[i] with { Item = _chShown[i].Item with { Ghi = v } }; any = true; }
            catch (Exception ex) { _ = Ui.Message(this, ex.Message); }
        }
        if (any) { var map = _chShown.GroupBy(r => r.Item.Id).ToDictionary(g => g.Key, g => g.First()); _xtCho = _xtCho.Select(r => map.TryGetValue(r.Item.Id, out var g) ? r with { Item = g.Item, Net = g.Net } : r).ToList(); }
        if (redo) Avalonia.Threading.Dispatcher.UIThread.Post(() => ChoShow());
    }

    private async Task ChoExport()
    {
        if (_chShown.Count == 0) { await Ui.Message(this, "Chưa có hàng chờ để xuất."); return; }
        var path = await Ui.SaveFile(this, "Xuất hàng chờ xử lý", $"Hang cho xu ly {DateTime.Today:dd-MM-yyyy}", "xlsx", "Excel");
        if (path is null) return;
        var rows = _chShown.ToList();
        if (await Ui.RunAsync(this, () => Task.Run(() => Ent.ExportCho(path, rows, DateTime.Today)))) Ui.Exported(this, path);
    }

    private void ApplyMode()
    {
        if (_xtSegDone is null) return;
        var cho = _xtMode == 1; var open = _xtRange is { Chot: false };
        _xtg.IsVisible = !cho; _chg.IsVisible = cho;
        _xtSegDone.Content = $"Đã xuất ({_xtShown.Count})"; _xtSegCho.Content = $"⏳ Chờ xử lý ({_xtCho.Count})";
        _xtSegDone.Classes.Set("primary", !cho); _xtSegCho.Classes.Set("primary", cho);
        _xtBtnHoan.IsVisible = _xtCanEntry && !cho;
        XuatEditState();
        _xtBtnExport.IsVisible = _xtBtnSplit.IsVisible = _export && !cho;
        _xtBtnXn.IsVisible = _xtBtnTra.IsVisible = _xtBtnHuy.IsVisible = _xtCanEntry && cho;
        _xtBtnChoXls.IsVisible = cho;
        _xtBtnXn.IsEnabled = _xtBtnTra.IsEnabled = open && _chShown.Any(r => r.Valid); _xtBtnHuy.IsEnabled = open && _chShown.Count > 0;
        _xtCap.Text = cho ? $"Chờ xử lý  ·  {_chShown.Count:#,0} khoản  ·  {Q(_chShown.Sum(r => r.Item.Sl))} kiện  ·  hàng đã hạ khỏi kệ, chưa xuất — chưa trừ vào kiểm kê" : _xtCapDone;
    }

    private void ChoOpenSource()
    {
        var r = _chg.Row; if (r < 0 || r >= _chShown.Count || !_chShown[r].Valid) return;
        if (_chg.Col >= 0 && _chg.Col < _chm.ColCount && !_chm.Columns[_chg.Col].ReadOnly) return;   // 1.357: nhấn đúp ô sửa được (SL chờ / Ngày xuất / Ghi chú) = mở ô sửa, KHÔNG nhảy sang trang nguồn
        OpenEntry(_chShown[r].Item.PageId, _chShown[r].RowNow);
    }

    private Window ChoWindow(Window owner, string title, Control content, double w, double h) => new()
    {
        Title = title, Width = w, Height = h, WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = AppTheme.Card, MinWidth = 560, MinHeight = 340,
        Content = new Border { Padding = new Thickness(14, 12), Child = content },
    };
    private static string Today => DateTime.Now.ToString("dd/MM/yyyy", CultureInfo.InvariantCulture);

    private async Task ChoRefreshAfter() { _entry?.ReopenCurrent(); await LoadAsync(); }
    private async Task ChoReport(string what, EntryService.XuatResult res)
    {
        await ChoRefreshAfter();
        if (res.Skipped.Count > 0) await Ui.Message(this, $"{what} {res.Rows} khoản. Bỏ qua {res.Skipped.Count}:\n" + string.Join("\n", res.Skipped.Take(15)) + (res.Skipped.Count > 15 ? "\n…" : ""), "Chờ xử lý");
    }

    /// <summary>✓ Xác nhận xuất: bảng các dòng đã tích, cột «Thực xuất» gõ được (mặc định = hết số chờ); phần còn lại ở lại Chờ xử lý.</summary>
    private async Task ChoXacNhan()
    {
        var sel = _chg.PickedRows.Where(r => r < _chShown.Count && _chShown[r].Valid).Distinct().OrderBy(r => r).Select(r => _chShown[r]).ToList();
        if (sel.Count == 0) { await Ui.Message(this, "Tích (hoặc bôi đen) các dòng chờ cần xác nhận xuất rồi bấm lại.", "Xác nhận xuất"); return; }
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (_entry is { IsDirty: true }) await _entry.FlushAsync();
        var m = new GridModel();
        var cols = new List<GridColumn> { new("vt", "Vị trí", 140) { ReadOnly = true }, new("ma", "Mã hàng", 250) { ReadOnly = true }, new("cho", "Đang chờ", 90, "number") { ReadOnly = true }, new("x", "Thực xuất lần này", 130, "number"), new("con", "Còn chờ sau xác nhận", 150, "number") { ReadOnly = true }, new("net", "Net xuất (kg)", 110, "number") { ReadOnly = true },
            new("dt", "Đặc tính", 100) { ReadOnly = true }, new("hd", "Hợp đồng", 110) { ReadOnly = true }, new("lo", "Lô", 120) { ReadOnly = true }, new("nn", "Ngày nhập", 95) { ReadOnly = true, Center = true }, new("ln", "Loại nhập", 120) { ReadOnly = true } };   // 1.452: đối chiếu
        // 1.369: ô «Thực xuất» để TRỐNG (trước mặc định = hết số chờ, dễ xuất nhầm); nút «Hết» / «½» / «Xóa» / «cùng một số» điền nhanh
        m.Load(cols, sel.Select(r => new[] { r.Item.Vt, r.Item.Ma, Q(r.Item.Sl), "", "", "", r.Dt, r.Dc.Hd, r.Dc.Lo, r.Dc.NgayNhap, r.Dc.LoaiNhap }).ToList());
        double X(int r) => Ui.TryParseNumber(m.Get(r, 3), out var v) ? v : 0;
        var grid = new SheetGrid(m) { SpareRows = 0, ShowTotals = true, EmptyText = null };
        grid.Display = (r, c, t) => r < 0 || r >= sel.Count ? t : c == 4 ? (X(r) > 0 ? Q(Math.Max(0, sel[r].Item.Sl - X(r))) : "") : c == 5 ? (X(r) > 0 ? NumFmt.Kg(X(r) * sel[r].Tl) : "") : t;
        grid.CellBackground = (r, c) => c == 3 && r >= 0 && r < sel.Count && X(r) > sel[r].Item.Sl + 1e-9 ? AppTheme.Brush("#FDE8E6") : null;
        // 1.353: ngày xuất đã chọn ở «Chọn dòng xuất» — hộp này KHÔNG cho sửa lại ngày (muốn đổi: Hủy chờ rồi chọn lại)
        var ngayTxt = string.Join(", ", sel.Select(r => r.Item.NgayHa).Distinct());
        var info = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var go = new Button { Content = "✓ Xác nhận xuất", Classes = { "primary" }, MinWidth = 160, HorizontalContentAlignment = HorizontalAlignment.Center };
        void Info()
        {
            double q = 0, rest = 0; var n = 0;
            for (var r = 0; r < sel.Count; r++) { var x = X(r); if (x > 0) { n++; q += x; } rest += Math.Max(0, sel[r].Item.Sl - x); }
            info.Text = n == 0 ? "Chưa nhập số thực xuất." : $"Xuất {n} khoản · {Q(q)} kiện · còn chờ {Q(rest)}";
            go.IsEnabled = n > 0;
        }
        m.Changed += Info; Info();
        void Fill(Func<EntryService.ChoRow, double> f) { for (var r = 0; r < sel.Count; r++) { var v = f(sel[r]); m.Set(r, 3, v > 0 ? FmtNum(v) : ""); } grid.Refresh(); Info(); }
        var same = new TextBox { Width = 70, Watermark = "số kiện", VerticalAlignment = VerticalAlignment.Center };
        var quick = new ToolRow { Margin = new Thickness(0, 0, 0, 6) };
        quick.Children.Add(new TextBlock { Text = "Điền nhanh cho các dòng:", FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        quick.Children.Add(Btn("Hết", () => Fill(r => r.Item.Sl), tip: "Thực xuất = toàn bộ số đang chờ"));
        quick.Children.Add(Btn("½ (một nửa)", () => Fill(r => Math.Abs(r.Item.Sl - Math.Round(r.Item.Sl)) < 1e-9 ? Math.Ceiling(r.Item.Sl / 2) : Math.Round(r.Item.Sl / 2, 2)), tip: "Một nửa số chờ (làm tròn lên với số kiện nguyên)"));
        quick.Children.Add(Btn("Xóa", () => Fill(_ => 0), tip: "Bỏ hết số đã nhập"));
        quick.Children.Add(new TextBlock { Text = "hoặc cùng một số:", Foreground = AppTheme.Brush("#5D6B78"), VerticalAlignment = VerticalAlignment.Center });
        quick.Children.Add(same);
        quick.Children.Add(Btn("Áp dụng", () => { if (Ui.TryParseNumber(same.Text ?? "", out var v) && v > 0) Fill(r => Math.Min(v, r.Item.Sl)); }, tip: "Mọi dòng xuất đúng số này (dòng chờ ít hơn thì xuất hết số chờ của dòng đó)"));
        var top = new ToolRow { Margin = new Thickness(0, 0, 0, 8) };
        top.Children.Add(new TextBlock { Text = "Ngày xuất: " + ngayTxt, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center });
        top.Children.Add(Muted("Gõ số thực xuất hoặc bấm nút điền nhanh (nhỏ hơn số chờ thì phần còn lại tiếp tục ở Chờ xử lý). Không trừ Tồn kho An An."));
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(go, Dock.Right); foot.Children.Add(go); foot.Children.Add(info);
        var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        DockPanel.SetDock(quick, Dock.Top);
        root.Children.Add(top); root.Children.Add(quick); root.Children.Add(foot); root.Children.Add(grid);
        var w = ChoWindow(owner, "Xác nhận đã xuất", root, 1320, 500);
        string? error = null; EntryService.XuatResult? res = null;
        go.Click += async (_, _) =>
        {
            var items = new List<(string, double)>();
            for (var r = 0; r < sel.Count; r++)
            {
                var x = X(r); if (x <= 0) continue;
                if (x > sel[r].Item.Sl + 1e-9) { await Ui.Message(w, $"Dòng {sel[r].Item.Vt} · {sel[r].Item.Ma}: thực xuất {Q(x)} lớn hơn số đang chờ {Q(sel[r].Item.Sl)}.", "Xác nhận xuất"); return; }
                items.Add((sel[r].Item.Id, x));
            }
            go.IsEnabled = false;
            try { res = await Task.Run(() => Ent.XacNhanXuatTheoNgayChon(items)); w.Close(); }
            catch (SheetConflictException) { error = "Có trang vừa bị máy khác sửa. Bấm «Tải lại» rồi thử lại."; w.Close(); }
            catch (BusinessException ex) { await Ui.Message(w, ex.Message, "Xác nhận xuất"); go.IsEnabled = true; }
        };
        ChoDialog = w; w.Closed += (_, _) => ChoDialog = null;
        await Ui.Show(this, w);
        if (error is not null) { await Ui.Message(this, error, "Xác nhận xuất"); return; }
        if (res is null) return;
        await ChoReport("Đã xác nhận xuất", res);
    }
    internal Window? ChoDialog { get; private set; }
    internal void ReopenForTest() { _ = ChoRefreshAfter(); }
    private static string FmtNum(double v) => Math.Abs(v - Math.Round(v)) < 1e-9 ? ((long)Math.Round(v)).ToString(CultureInfo.InvariantCulture) : v.ToString("0.##", CultureInfo.InvariantCulture);

    /// <summary>↩ Trả về kệ: chia số kiện đang chờ của 1 dòng ra một hoặc nhiều vị trí đích (hiện tình trạng từng vị trí theo dữ liệu kiểm kê).</summary>
    private async Task ChoTra()
    {
        var pick = _chg.PickedRows.Where(r => r < _chShown.Count && _chShown[r].Valid).Distinct().ToList();
        if (pick.Count != 1) { await Ui.Message(this, "Chọn đúng 1 dòng chờ để trả về kệ (tích hoặc bôi đen 1 dòng).", "Trả về kệ"); return; }
        if (TopLevel.GetTopLevel(this) is not Window owner) return;
        if (_entry is { IsDirty: true }) await _entry.FlushAsync();
        var cr = _chShown[pick[0]]; var it = cr.Item;
        HashSet<string> known; try { known = App.Services.SoDo.AllCodes(); } catch { known = new(); }
        // vị trí nào đang có hàng khác (theo số liệu kiểm kê trong đợt, bỏ dòng đang chờ)
        var occ = new Dictionary<string, List<(string Ma, double Sl)>>();
        if (XuatCur() is { } a)
        {
            var cV = EntryRules.VtCol(a.Columns); var cM = XuatKk.MaCol(a.Columns); var cS = ColBy(a.Columns, h => h == "so luong");
            if (cV >= 0 && cM >= 0)
                for (var i = 0; i < a.Rows.Count; i++)
                {
                    var r = a.Rows[i]; if (i < a.Cho.Count && a.Cho[i] > 0 || XuatKk.IsXuat(a.Columns, r)) continue;
                    var key = NVt(r[cV]); if (key.Length == 0 || (r[cM] ?? "").Trim().Length == 0) continue;
                    var sl = cS >= 0 && cS < r.Length && Ui.TryParseNumber(r[cS], out var v) ? v : 0;
                    if (!occ.TryGetValue(key, out var l)) occ[key] = l = new(); l.Add((r[cM].Trim(), sl));
                }
        }
        string NormV(string t) => EntryRules.NormVt(t, it.Vt, known);
        var m = new GridModel();
        m.Load(new List<GridColumn> { new("vt", "Vị trí đích", 190), new("sl", "Số kiện", 100, "number"), new("tt", "Tình trạng vị trí đích", 430) { ReadOnly = true } },
            new List<string[]> { new[] { "", "", "" }, new[] { "", "", "" } });
        var grid = new SheetGrid(m) { SpareRows = 1, EmptyText = null };
        string Status(int r)
        {
            var vt = (m.Get(r, 0) ?? "").Trim(); if (vt.Length == 0) return "";
            var n = NormV(vt);
            if (NVt(n) == NVt(it.Vt)) return "Vị trí cũ — chỉ bớt số chờ, không thêm dòng";
            var bits = new List<string>();
            if (known.Count > 0 && !known.Contains(n)) bits.Add("⚠ không có trong Sơ đồ kho");
            if (occ.TryGetValue(NVt(n), out var l))
            {
                var same = l.Where(x => NVt(x.Ma) == NVt(it.Ma)).Sum(x => x.Sl); var other = l.Where(x => NVt(x.Ma) != NVt(it.Ma)).ToList();
                if (other.Count > 0) bits.Add($"⚠ đã có {Short(other[0].Ma)}{(other.Count > 1 ? $" +{other.Count - 1} mã" : "")} · {Q(other.Sum(x => x.Sl))} (khác mã — sẽ báo trùng vị trí)");
                else bits.Add($"đã có cùng mã · {Q(same)}");
            }
            else bits.Add("Trống theo kiểm kê");
            return string.Join(" · ", bits);
        }
        grid.Display = (r, c, t) => c == 2 ? Status(r) : t;
        double Sum() { double s = 0; for (var r = 0; r < m.RowCount; r++) if (Ui.TryParseNumber(m.Get(r, 1), out var v) && v > 0) s += v; return s; }
        var info = new TextBlock { FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        var go = new Button { Content = "↩ Trả về kệ", Classes = { "primary" }, MinWidth = 140, HorizontalContentAlignment = HorizontalAlignment.Center };
        void Info()
        {
            var s = Sum(); var ok = s > 0 && s <= it.Sl + 1e-9;
            info.Text = s > it.Sl + 1e-9 ? $"Đã phân bổ {Q(s)} / {Q(it.Sl)} kiện — vượt số đang chờ" : $"Đã phân bổ {Q(s)} / {Q(it.Sl)} kiện" + (s > 0 && s < it.Sl ? $" — còn {Q(it.Sl - s)} ở lại Chờ xử lý" : s >= it.Sl ? " ✔ đủ" : "");
            info.Foreground = s > it.Sl + 1e-9 ? AppTheme.Brush("#B42318") : null; go.IsEnabled = ok;
        }
        m.Changed += Info; Info();
        var back = Btn("Trả hết về vị trí cũ", () => { m.Load(m.Columns.Select(c => c.Clone()).ToList(), new List<string[]> { new[] { it.Vt, FmtNum(it.Sl), "" } }); grid.Refresh(); Info(); });
        var head = new StackPanel { Spacing = 4, Margin = new Thickness(0, 0, 0, 8) };
        head.Children.Add(Label($"{it.Ma} · {(cr.Size.Length > 0 ? "Size " + cr.Size + " · " : "")}từ vị trí {it.Vt} · đang chờ {Q(it.Sl)} kiện", true, 13));
        head.Children.Add(Muted("Mỗi vị trí đích khác vị trí cũ thêm 1 dòng mới vào trang kiểm kê (giữ mã, size, trọng lượng, lô); số lượng dòng cũ giảm tương ứng. Gõ tắt vị trí như ở Nhập kiểm kê."));
        var foot = new DockPanel { Margin = new Thickness(0, 8, 0, 0) };
        DockPanel.SetDock(go, Dock.Right); foot.Children.Add(go);
        foot.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { back, info } });
        var root = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(head); root.Children.Add(foot); root.Children.Add(grid);
        var w = ChoWindow(owner, "Trả về kệ — chia số kiện ra các vị trí đích", root, 940, 500);
        string? error = null; var done = false;
        go.Click += async (_, _) =>
        {
            var ds = new List<EntryService.DichTra>();
            for (var r = 0; r < m.RowCount; r++)
            {
                var vt = (m.Get(r, 0) ?? "").Trim(); var has = Ui.TryParseNumber(m.Get(r, 1), out var q) && q > 0;
                if (vt.Length == 0 && !has) continue;
                if (vt.Length == 0 || !has) { await Ui.Message(w, $"Dòng {r + 1}: cần nhập cả vị trí đích và số kiện.", "Trả về kệ"); return; }
                ds.Add(new EntryService.DichTra(NormV(vt), q));
            }
            go.IsEnabled = false;
            try { await Task.Run(() => Ent.TraVeKe(it.Id, ds, Today)); done = true; w.Close(); }
            catch (SheetConflictException) { error = "Có trang vừa bị máy khác sửa. Bấm «Tải lại» rồi thử lại."; w.Close(); }
            catch (BusinessException ex) { await Ui.Message(w, ex.Message, "Trả về kệ"); go.IsEnabled = true; }
        };
        ChoDialog = w; w.Closed += (_, _) => ChoDialog = null;
        await Ui.Show(this, w);
        if (error is not null) { await Ui.Message(this, error, "Trả về kệ"); return; }
        if (done) await ChoRefreshAfter();
    }
    private static string NVt(string? s) => (s ?? "").Replace(" ", "").ToUpperInvariant();
    private static string Short(string ma) => ma.Length > 12 ? ma[..12] + "…" : ma;

    private async Task ChoHuy()
    {
        var sel = _chg.PickedRows.Where(r => r < _chShown.Count).Distinct().Select(r => _chShown[r]).ToList();
        if (sel.Count == 0) { await Ui.Message(this, "Tích (hoặc bôi đen) các dòng chờ cần hủy rồi bấm lại.", "Hủy chờ"); return; }
        if (!await Ui.Confirm(this, $"Hủy chờ {sel.Count} khoản ({Q(sel.Sum(r => r.Item.Sl))} kiện)?\nHàng quay lại kệ cũ — số liệu kiểm kê không đổi.", "Hủy chờ", "Hủy chờ")) return;
        try { await Task.Run(() => Ent.HuyCho(sel.Select(r => r.Item.Id))); }
        catch (SheetConflictException) { await Ui.Message(this, "Dữ liệu vừa đổi ở máy khác. Bấm «Tải lại» rồi thử lại.", "Hủy chờ"); return; }
        catch (BusinessException ex) { await Ui.Message(this, ex.Message, "Hủy chờ"); return; }
        await ChoRefreshAfter();
    }
}
