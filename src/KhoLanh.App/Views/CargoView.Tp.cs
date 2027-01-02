using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.PhieuKho;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.453: mục hàng Thành phẩm / TP tạm của «Cargo xuất nội địa thành phẩm»: gõ LSX / hợp đồng (hoặc Chọn từ tồn) → app lấy hàng từ Tồn kho An An, chia theo date.
/// Bảng trên «Tổng theo size» (sửa Tổng xuất khi hàng chưa đủ), bảng dưới «Cargo theo date» (gõ tay số kiện từng date được — ô tay giữ khi chia lại).
/// </summary>
public sealed partial class CargoView
{
    private static readonly IBrush TayBg = AppTheme.Brush("#FFF7E0");
    private static readonly IBrush MutedFg = AppTheme.Brush("#5D6B78");

    /// <summary>Mục thành phẩm đang mở: bảng tổng + bảng date (công cụ chụp ảnh dùng).</summary>
    internal (GridModel Sizes, GridModel Dates)? TpGrids { get; private set; }

    private DateTime RefDate() => _cur is not null && DateTime.TryParse(_cur.Ngay, out var d) ? d : DateTime.Today;

    private string Pull(CargoBlock b)
    {
        if (Svc.TpStock.Count == 0) Svc.LoadStock();
        if (Svc.TpStock.Count == 0) return "Chưa có tồn Thành Phẩm Chính / Tạm (nạp Load Data ở module Tồn kho An An trước).";
        var r = CargoTp.Pull(b, Svc.TpStock, RefDate());
        var msg = r.Items == 0
            ? $"Không thấy hàng {(b.Loai == CargoTp.LoaiTpTam ? "Thành Phẩm Tạm" : "Thành Phẩm Chính")} còn tồn cho {string.Join(", ", b.TpSrc)}" + (b.TpMa.Count > 0 ? $" / {b.TpMa.Count} mã chọn" : "") + "."
            : $"Đã lấy {r.Items} mặt hàng · {r.Lines} dòng date · {CargoTp.Kien(b):#,0} kiện từ tồn.";
        if (r.Notes.Count > 0) msg += " " + string.Join(" ", r.Notes);
        return msg;
    }

    private Control BuildTpBlock(CargoRec c, int bi, bool open)
    {
        var b = c.Blocks[bi]; var tam = b.Loai == CargoTp.LoaiTpTam;
        Button? rm = null;
        if (_edit)
        {
            rm = new Button { Content = "Xóa", Padding = new Thickness(8, 3) }; rm.Classes.Add("danger");
            ToolTip.SetTip(rm, $"Xóa mục hàng {bi + 1}");
            rm.Click += async (_, _) =>
            {
                if (b.TpLines.Count > 0 && !await Ui.Confirm(this, $"Xóa mục hàng {bi + 1} ({CargoTp.KindLabel(b.Loai)})?", "Xóa mục hàng", "Xóa")) return;
                c.Blocks.Remove(b); if (c.Blocks.Count == 0) c.Blocks.Add(new CargoBlock { Loai = CargoTp.LoaiTp, Id = NewId() }); if (_openBlock >= bi && _openBlock > 0) _openBlock--; _dirty = true; ShowEditor();
            };
        }
        var kind = new Border { Child = new TextBlock { Text = tam ? "TP tạm" : "thành phẩm" }, Classes = { "pill", tam ? "warn" : "accent" }, Padding = new Thickness(7, 1), CornerRadius = new CornerRadius(10), VerticalAlignment = VerticalAlignment.Center };
        ToolTip.SetTip(kind, (tam ? "Hàng Thành Phẩm Tạm" : "Hàng Thành Phẩm Chính") + " của Tồn kho An An, chia theo date = ngày sản xuất ghi sau dấu «-» trong cột Hợp đồng (không có thì cột NSX / Ngày SX).");
        var tog = PhieuShell.Toggle($"Mục hàng {bi + 1}", open, () => OpenBlock(bi));
        var items = CargoTp.Items(b);
        string Summary() => (b.Ten.Length > 0 ? b.Ten + " · " : "") + (b.TpSrc.Count > 0 ? "LSX " + string.Join(", ", b.TpSrc) : b.TpMa.Count > 0 ? $"{b.TpMa.Count} mã chọn từ tồn" : "(chưa lấy hàng)")
            + $"  —  {items.Count} size · {b.TpLines.Where(l => l.Kien > 0).Select(l => l.Date).Distinct().Count()} date · {CargoTp.Kien(b).ToString("#,0", Ui.Vi)} kiện"
            + (items.Any(i => i.Thieu > 0) ? $" · thiếu {items.Sum(i => i.Thieu).ToString("#,0", Ui.Vi)}" : "");
        if (!open)
        {
            var info = new TextBlock { Text = Summary(), Classes = { "muted" }, FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis };
            var cells = new List<(Control, string)> { (tog, "Auto"), (kind, "Auto"), (info, "*") };
            if (rm is not null) cells.Add((rm, "Auto"));
            var card = PhieuShell.Card(PhieuShell.Row(cells.ToArray()), new Thickness(8, 4));
            card.Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand);
            card.PointerPressed += (_, e) => { if (e.Source is not Button && (e.Source as Visual)?.GetVisualAncestors().OfType<Button>().Any() != true) OpenBlock(bi); };
            return card;
        }

        // ---- đầu mục: tên · LSX / hợp đồng · Chọn từ tồn · Lấy lại · Bớt ở date …
        var ten = Tb(b.Ten, v => b.Ten = v, watermark: "Tên trên phiếu (trống = tên trong tồn)"); ten.Width = double.NaN; ten.MinWidth = 120; ToolTip.SetTip(ten, "Tên mặt hàng ghi trên phiếu; để trống thì lấy Tên hàng trong tồn.");
        var src = new TextBox { Width = 170, FontSize = 12.5, PlaceholderText = "Thêm LSX / hợp đồng…", IsEnabled = _edit };
        ToolTip.SetTip(src, "Gõ LSX / hợp đồng (VD 26.12.045) rồi Enter: lấy mọi dòng " + (tam ? "Thành Phẩm Tạm" : "Thành Phẩm Chính") + " có Hợp đồng đó. Nhiều mã: cách nhau dấu phẩy.");
        async Task AddSrc()
        {
            var t = (src.Text ?? "").Trim(); if (t.Length == 0) return;
            foreach (var x in t.Split(new[] { ',', ';' }, StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries))
                if (!b.TpSrc.Any(y => string.Equals(y, x, StringComparison.OrdinalIgnoreCase))) b.TpSrc.Add(x);
            var msg = await Task.Run(() => Pull(b));
            _dirty = true; ShowEditor(); _status.Text = msg;
        }
        src.KeyDown += async (_, e) => { if (e.Key == Avalonia.Input.Key.Enter) { e.Handled = true; await AddSrc(); } };
        var headCells = new List<(Control, string)> { (tog, "Auto"), (kind, "Auto"), (ten, "*") };
        if (_edit)
        {
            headCells.Add((src, "Auto"));
            var add = Btn("Lấy", AddSrc); ToolTip.SetTip(add, "Lấy hàng của LSX / hợp đồng vừa gõ từ tồn");
            var pick = Btn("Chọn từ tồn…", async () => await PickTp(c, bi));
            ToolTip.SetTip(pick, "Chọn thêm mặt hàng (mã · size) từ tồn " + (tam ? "Thành Phẩm Tạm" : "Thành Phẩm Chính") + " — lấy mọi date của mặt hàng đó.");
            var again = Btn("Lấy lại theo tồn", async () => { var m = await Task.Run(() => Pull(b)); _dirty = true; ShowEditor(); _status.Text = m; });
            ToolTip.SetTip(again, "Đọc lại tồn hiện tại (sau khi nạp tồn mới): giữ Tổng xuất đã sửa, ô gõ tay và date gõ tay, chia lại theo tồn mới.");
            var bot = new ComboBox { ItemsSource = new[] { "Thiếu: bớt date mới nhất", "Thiếu: bớt date cũ nhất" }, SelectedIndex = b.TpBotCu ? 1 : 0, FontSize = 12.5 };
            ToolTip.SetTip(bot, "Khi Tổng xuất nhỏ hơn tồn: bớt ở date mới nhất trước (hàng cũ đi trước) hoặc ngược lại.");
            bot.SelectionChanged += (_, _) =>
            {
                if (_loading) return; var v = bot.SelectedIndex == 1; if (v == b.TpBotCu) return;
                b.TpBotCu = v; CargoTp.Alloc(b); _dirty = true; Dispatcher.UIThread.Post(ShowEditor);
            };
            headCells.Add((add, "Auto")); headCells.Add((pick, "Auto")); headCells.Add((again, "Auto")); headCells.Add((bot, "Auto"));
        }
        if (rm is not null) headCells.Add((rm, "Auto"));
        var head = PhieuShell.Row(headCells.ToArray());

        // ---- dòng nguồn: LSX đã lấy (bấm để bỏ) + mã chọn tay
        var chips = new WrapPanel { ItemSpacing = 6, LineSpacing = 4, Margin = new Thickness(0, 6, 0, 0) };
        foreach (var s0 in b.TpSrc.ToList())
        {
            var s = s0;
            var chip = new Button { Content = "LSX " + s + (_edit ? "  ✕" : ""), Padding = new Thickness(9, 2), FontSize = 12, IsEnabled = _edit };
            ToolTip.SetTip(chip, "Bỏ LSX / hợp đồng này khỏi mục (bỏ các dòng hàng của nó)");
            chip.Click += async (_, _) => { b.TpSrc.Remove(s); var m = await Task.Run(() => Pull(b)); _dirty = true; ShowEditor(); _status.Text = m; };
            chips.Children.Add(chip);
        }
        if (b.TpMa.Count > 0)
        {
            var chip = new Button { Content = $"{b.TpMa.Count} mã chọn từ tồn" + (_edit ? "  ✕" : ""), Padding = new Thickness(9, 2), FontSize = 12, IsEnabled = _edit };
            ToolTip.SetTip(chip, "Bỏ các mặt hàng đã chọn tay từ tồn");
            chip.Click += async (_, _) => { b.TpMa.Clear(); var m = await Task.Run(() => Pull(b)); _dirty = true; ShowEditor(); _status.Text = m; };
            chips.Children.Add(chip);
        }
        chips.Children.Add(new TextBlock
        {
            Text = b.TpLines.Count == 0 ? "Gõ LSX / hợp đồng rồi Enter, hoặc Chọn từ tồn…" : Summary().Split("  —  ").Last() + " · sửa ô vàng «Tổng xuất» khi hàng chưa đủ",
            Classes = { "muted" }, FontSize = 12, VerticalAlignment = VerticalAlignment.Center, Tag = "keep",
        });

        // ---- bảng 1: Tổng theo size
        var sm = new GridModel { ReadOnly = !_edit };
        var view = new List<TpLine>();
        var dm = new GridModel { ReadOnly = !_edit };
        string N(double v) => v == 0 ? "" : v.ToString("#,0.##", Ui.Vi);
        void LoadModels()
        {
            var wl = _loading; _loading = true;
            items = CargoTp.Items(b);
            sm.Load(new[]
            {
                new GridColumn("size", "Size", 75) { ReadOnly = true }, new GridColumn("ten", "Mặt hàng", 160) { ReadOnly = true }, new GridColumn("ma", "Mã hàng", 175) { ReadOnly = true },
                new GridColumn("pack", "Packing", 85) { ReadOnly = true }, new GridColumn("ton", "Tồn (kiện)", 85, "number") { ReadOnly = true },
                new GridColumn("want", "Tổng xuất", 90, "number") { ReadOnly = !_edit }, new GridColumn("kien", "Đã chia", 80, "number") { ReadOnly = true },
                new GridColumn("st", "Tình trạng", 150) { ReadOnly = true },
            }, items.Select(i => new[]
            {
                i.Size, i.Ten, i.Ma, i.Pack, N(i.Ton), i.Want.ToString("0", System.Globalization.CultureInfo.InvariantCulture), N(i.Kien),
                i.Thieu > 0 ? $"Thiếu {N(i.Thieu)} kiện" : i.Bot > 0 ? $"Bớt {N(i.Bot)} kiện" : "Đủ",
            }));
            view = b.TpLines.OrderBy(l => l.Date.Length == 0 ? 1 : 0).ThenBy(l => l.Date, StringComparer.Ordinal).ThenBy(l => l.Size, Comparer<string>.Create(PhieuKhoCore.NaturalCmp)).ThenBy(l => l.Key, StringComparer.Ordinal).ToList();
            dm.Load(new[]
            {
                new GridColumn("date", "Date", 95) { ReadOnly = !_edit }, new GridColumn("size", "Size", 75) { ReadOnly = true }, new GridColumn("ma", "Mã hàng", 190) { ReadOnly = true },
                new GridColumn("pack", "Packing", 100) { ReadOnly = true }, new GridColumn("hd", "Hợp đồng", 150) { ReadOnly = true }, new GridColumn("ton", "Tồn date", 80, "number") { ReadOnly = true },
                new GridColumn("kien", "Số kiện xuất", 95, "number") { ReadOnly = !_edit }, new GridColumn("net", "NET / kiện", 80) { ReadOnly = true },
                new GridColumn("kg", "Kg", 95, "number") { ReadOnly = true }, new GridColumn("gc", "Ghi chú", 170) { ReadOnly = true },
            }, view.Select(l => new[]
            {
                l.Date.Length > 0 ? CargoTpXlsx.Dmy(l.Date) : "", l.Size, l.Ma, l.Pack, l.Hd, N(l.Ton), l.Kien.ToString("0", System.Globalization.CultureInfo.InvariantCulture),
                l.Net is > 0 ? l.Net.Value.ToString("0.00", Ui.Vi) : "", CargoTp.Kg(l).ToString("#,0.00", Ui.Vi),
                string.Join(" · ", new[] { l.Date.Length == 0 ? "chưa rõ date — gõ date" : l.IsoTay.Length > 0 ? "date gõ tay" : "", l.Tay ? "số gõ tay" : "", l.Kien > l.Ton ? "vượt tồn date" : "" }.Where(x => x.Length > 0)),
            }));
            _loading = wl;
        }
        LoadModels();
        var sg = new SheetGrid(sm) { SpareRows = 0, MinRows = 0, Sortable = false };
        sg.Height = SheetGrid.FitHeight(Math.Max(2, Math.Min(items.Count, 6)) + 1, 260);
        sg.CellBackground = (r, col) => col == 5 && r < items.Count ? TayBg : col == 7 && r < items.Count ? (items[r].Thieu > 0 ? BadBg : items[r].Bot > 0 ? WarnBg : OkBg) : null;
        var dg = new SheetGrid(dm) { SpareRows = 0 };
        dg.CellBackground = (r, col) => r < view.Count && ((col == 6 && view[r].Tay) || (col == 0 && view[r].Date.Length == 0)) ? TayBg : r < view.Count && col == 6 && view[r].Kien > view[r].Ton ? BadBg : null;
        dg.CellTip = (r, col) => r < view.Count && col == 6 ? "Gõ số kiện cho date này (giữ khi chia lại). Xóa trống = chia tự động lại." : r < view.Count && col == 0 && view[r].Iso.Length == 0 ? "Dòng tồn không ghi ngày sản xuất — gõ date (dd/mm/yyyy)." : null;
        TpGrids = (sm, dm);

        void Reload() => Dispatcher.UIThread.Post(() => { LoadModels(); sg.Refresh(); dg.Refresh(); RefreshAll(); });
        sm.Changed += () =>
        {
            if (_loading || !_edit) return; var hit = false;
            for (var r = 0; r < Math.Min(sm.RowCount, items.Count); r++)
            {
                var t = sm.Get(r, 5).Trim(); var it = items[r];
                var v = t.Length == 0 ? it.Ton : Ui.TryParseNumber(t, out var n) ? n : double.NaN;
                if (double.IsNaN(v)) { _status.Text = "Tổng xuất phải là số."; hit = true; continue; }
                if (Math.Abs(Math.Floor(v) - it.Want) > 1e-9) { CargoTp.SetWant(b, it.Key, v); hit = true; }
            }
            if (!hit) return;
            _dirty = true; Reload();
        };
        dm.Changed += () =>
        {
            if (_loading || !_edit) return; var hit = false;
            for (var r = 0; r < Math.Min(dm.RowCount, view.Count); r++)
            {
                var l = view[r];
                var dt = dm.Get(r, 0).Trim(); var shown = l.Date.Length > 0 ? CargoTpXlsx.Dmy(l.Date) : "";
                if (dt != shown && l.Iso.Length == 0)
                {
                    var iso = CargoTp.ParseDate(dt);
                    if (dt.Length > 0 && iso.Length == 0) _status.Text = $"Date «{dt}» không đúng dạng dd/mm/yyyy.";
                    else { l.IsoTay = iso; hit = true; }
                }
                else if (dt != shown) hit = true;   // date theo tồn không sửa — trả lại
                var t = dm.Get(r, 6).Trim(); var cur = l.Kien.ToString("0", System.Globalization.CultureInfo.InvariantCulture);
                if (t == cur) continue;
                if (t.Length == 0) { CargoTp.SetCell(b, l, null); hit = true; }
                else if (Ui.TryParseNumber(t, out var n) && n >= 0) { CargoTp.SetCell(b, l, n); hit = true; }
                else { _status.Text = "Số kiện phải là số."; hit = true; }
            }
            if (!hit) return;
            _dirty = true; Reload();
        };

        var top = new StackPanel { Spacing = 0 };
        top.Children.Add(head); top.Children.Add(chips);
        top.Children.Add(new TextBlock { Text = "Tổng theo size", FontWeight = FontWeight.SemiBold, FontSize = 13, Margin = new Thickness(0, 8, 0, 4) });
        top.Children.Add(Framed(sg));
        top.Children.Add(new TextBlock { Text = "Cargo theo date", FontWeight = FontWeight.SemiBold, FontSize = 13, Margin = new Thickness(0, 10, 0, 4) });
        var body = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); body.Children.Add(top);
        body.Children.Add(Framed(dg));
        return PhieuShell.Card(body, new Thickness(8, 6, 8, 8));
    }

    /// <summary>Cửa sổ «Chọn từ tồn» của mục thành phẩm: mặt hàng (mã · size) còn tồn trong phân loại của mục, tích → thêm vào mục (mọi date).</summary>
    private async Task PickTp(CargoRec c, int bi)
    {
        if (bi >= c.Blocks.Count || TopLevel.GetTopLevel(this) is not Window owner) return;
        var b = c.Blocks[bi];
        if (Svc.TpStock.Count == 0) await Task.Run(Svc.LoadStock);
        var nh = CargoTp.NhomOf(b);
        var have = b.TpLines.Select(l => l.Key).ToHashSet();
        var rows = Svc.TpStock.Where(s => s.Nhom == nh && s.Ton > 0).GroupBy(s => s.Key).Select(g => (Key: g.Key, F: g.First(), Ton: g.Sum(x => x.Ton),
            Dates: g.Select(x => CargoTp.DateOf(x.Hd, x.Nsx, RefDate())).Distinct().Count(), Hd: string.Join(" · ", g.Select(x => x.Hd).Where(x => x.Length > 0).Distinct().Take(3)),
            Khach: string.Join(" · ", g.Select(x => x.Khach).Where(x => x.Length > 0).Distinct().Take(2))))
            .OrderBy(x => x.F.Size, Comparer<string>.Create(PhieuKhoCore.NaturalCmp)).ThenBy(x => x.F.Ma, StringComparer.Ordinal).ToList();
        if (rows.Count == 0) { await Ui.Message(this, $"Không có hàng {(nh == "tptam" ? "Thành Phẩm Tạm" : "Thành Phẩm Chính")} còn tồn (nạp Load Data ở module Tồn kho An An).", "Chọn từ tồn"); return; }
        const int CChon = 8;
        var gm = new GridModel();
        gm.Load(new[]
        {
            new GridColumn("size", "Size", 75) { ReadOnly = true }, new GridColumn("ten", "Tên hàng", 200) { ReadOnly = true }, new GridColumn("ma", "Mã hàng", 190) { ReadOnly = true },
            new GridColumn("kh", "Khách hàng", 130) { ReadOnly = true }, new GridColumn("hd", "Hợp đồng", 190) { ReadOnly = true }, new GridColumn("ton", "Tồn (kiện)", 85, "number") { ReadOnly = true },
            new GridColumn("nd", "Số date", 65, "number") { ReadOnly = true }, new GridColumn("co", "Đã có", 60) { ReadOnly = true }, new GridColumn("chon", "Lấy", 55),
        }, rows.Select(r => new[] { r.F.Size, r.F.Ten, r.F.Ma, r.Khach, r.Hd, r.Ton.ToString("#,0.##", Ui.Vi), r.Dates.ToString(), have.Contains(r.Key) ? "✓" : "", "" }));
        var grid = new SheetGrid(gm) { SpareRows = 0, CheckCol = CChon, CheckFill = _ => "x" };
        bool On(int r) => gm.Get(r, CChon).Trim().Length > 0;
        var info = new TextBlock { FontSize = 13, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
        void Info() => info.Text = Enumerable.Range(0, Math.Min(gm.RowCount, rows.Count)).Count(On) is var n && n > 0 ? $"Đang chọn {n} mặt hàng" : "Tích ô đầu dòng để chọn (lọc theo cột như Excel).";
        gm.Changed += Info; Info();
        var add = new Button { Content = "Thêm vào mục", Classes = { "primary" }, MinWidth = 140 }; var close = new Button { Content = "Đóng", IsCancel = true };
        var btns = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 }; btns.Children.Add(close); btns.Children.Add(add);
        var bar = new DockPanel { Margin = new Thickness(0, 10, 0, 0) }; DockPanel.SetDock(btns, Dock.Right); bar.Children.Add(btns); bar.Children.Add(info);
        var top = new TextBlock { Text = $"Mục hàng {bi + 1} ({CargoTp.KindLabel(b.Loai)}) · {Svc.StockInfo} · gộp theo mã + size, mỗi mặt hàng lấy mọi date còn tồn.", FontSize = 12.5, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 8) };
        var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bar, Dock.Bottom);
        root.Children.Add(top); root.Children.Add(bar); root.Children.Add(Framed(grid));
        var w = new Window
        {
            Title = "Chọn từ tồn — " + (nh == "tptam" ? "Thành Phẩm Tạm" : "Thành Phẩm Chính"), Width = 1080, Height = 620, MinWidth = 700, MinHeight = 420,
            WindowStartupLocation = WindowStartupLocation.CenterOwner, ShowInTaskbar = false, Background = AppTheme.Card, Content = new Border { Padding = new Thickness(14, 12), Child = root },
        };
        var ok = false;
        add.Click += (_, _) => { ok = true; w.Close(); }; close.Click += (_, _) => w.Close();
        PickerWindow = w;
        await Ui.Show(this, w);
        PickerWindow = null;
        if (!ok) return;
        var keys = Enumerable.Range(0, Math.Min(gm.RowCount, rows.Count)).Where(On).Select(r => rows[r].Key).ToList();
        if (keys.Count == 0) return;
        foreach (var k in keys) if (!b.TpMa.Contains(k)) b.TpMa.Add(k);
        var msg = await Task.Run(() => Pull(b));
        _dirty = true; ShowEditor(); _status.Text = msg;
    }

    /// <summary>Xem trước phiếu xuất kho của cont thành phẩm (phần I thành phẩm, phần II bán thành phẩm).</summary>
    private void RenderPreviewTp()
    {
        var d = CargoTp.Build(Svc.Cfg, _cur!, Svc.Ks);
        var rows = new List<string[]>();
        foreach (var g in d.Phieu.GroupBy(p => p.Phan))
        {
            foreach (var p in g) rows.Add(new[] { g.Key == "I" ? "I. Thành phẩm" : "II. Bán thành phẩm", p.Ten, p.Size, p.Pack, p.Dates, p.Market, p.Kien.ToString("#,0", Ui.Vi), p.Kg.ToString("#,0.00", Ui.Vi) });
            rows.Add(new[] { "Cộng " + (g.Key == "I" ? "thành phẩm" : "bán thành phẩm"), "", "", "", "", "", g.Sum(p => p.Kien).ToString("#,0", Ui.Vi), g.Sum(p => p.Kg).ToString("#,0.00", Ui.Vi) });
        }
        rows.Add(new[] { "TỔNG", "", "", "", "", "", d.Kien.ToString("#,0", Ui.Vi), d.Kg.ToString("#,0.00", Ui.Vi) });
        _pm.Load(new[]
        {
            new GridColumn("phan", "Phần", 135), new GridColumn("ten", "Tên hàng", 230), new GridColumn("size", "Size", 75), new GridColumn("pack", "Quy cách", 100),
            new GridColumn("date", "Date", 150), new GridColumn("mk", "Thị trường", 150), new GridColumn("kien", "Số lượng", 85, "number"), new GridColumn("kg", "Kg", 100, "number"),
        }, rows);
        _pg.Refresh();
    }
}
