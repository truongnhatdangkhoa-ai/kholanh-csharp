using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.256 — tab «Nguồn dữ liệu» (người dùng duyệt mẫu https://claude.ai/artifact/GSGBohDErKa8Cxzres4EZU): số tồn An An / kế toán / tồn kho gửi đều nạp
/// từ file NGAY Ở ĐÂY (ngăn dữ liệu riêng, không đọc module Tồn kho), mỗi nguồn: nạp file · dán từ Excel · hoàn tác lần nạp · xóa, bảng dữ liệu,
/// bảng ghép mã (mã trong file → mã 21 ký tự; kho gửi 18–19 ký tự tự đoán theo Mã hóa sản phẩm, chờ xác nhận) dùng lại các kỳ sau.
/// </summary>
public sealed partial class KiemKeView
{
    private string _nSrc = KiemKeService.NguonAn;
    private readonly StackPanel _nList = new() { Spacing = 6 };
    private readonly ToolRow _nBar = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly TextBlock _nMeta = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly Seg _nSeg = new("Bảng dữ liệu", "Ghép mã");
    private readonly WrapPanel _nPills = new() { ItemSpacing = 6, VerticalAlignment = VerticalAlignment.Center };
    private readonly ToolRow _nGhepBar = new() { Margin = new Thickness(0, 0, 0, 4) };
    private readonly CheckBox _nOnly = new() { Content = "Chỉ mã chờ ghép", IsChecked = true, FontSize = 12.5 };
    private readonly Border _nHost = new();
    private readonly GridModel _ndm = new() { ReadOnly = true }, _ngm = new();
    private SheetGrid _ndg = null!, _ngg = null!;
    private Control _ndFrame = null!, _ngDock = null!;
    private readonly TextBlock _nGhepNote = new() { Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap };
    private List<KiemKeService.GhepItem> _nItems = new();
    private Control? _ktHead;   // bảng số kế toán (dán / gõ tay) dựng ở BuildKt, hiện ở nguồn Kế toán
    private const int GTo = 2;  // cột Mã 21 ký tự (sửa được) của bảng ghép mã

    private Control BuildNguon()
    {
        _ndg = new SheetGrid(_ndm) { SpareRows = 0 };
        _ngg = new SheetGrid(_ngm) { SpareRows = 0, CellBackground = (r, c) => r < _nItems.Count && c == GTo ? _nItems[r].St switch { "bad" => BadBg, "auto" => WarnBg, "tay" => OkBg, _ => null } : null };
        _ngm.CellLocked = (r, c) => c != GTo;
        _nSeg.Changed += _ => RenderNguon();
        _nOnly.IsCheckedChanged += (_, _) => { if (!_loading) RenderNguon(); };
        if (_edit)
        {
            _nGhepBar.Children.Add(Btn("✓ Xác nhận mã tự đoán", async () => await GhepConfirm(), primary: true, tip: "Mã kho gửi app tự đổi theo Mã hóa sản phẩm (tô vàng) → thành mã đã ghép, kỳ sau dùng lại. Có dòng tích thì chỉ xác nhận các dòng đó.").Viec("m9.ma"));
            _nGhepBar.Children.Add(Btn("💾 Lưu mã đã sửa", async () => await GhepSave(), tip: "Gõ mã 21 ký tự vào cột «Mã 21 ký tự» (dán được từ Excel) rồi bấm Lưu. Xóa trống ô = bỏ ghép.").Viec("m9.ma"));
        }
        _nGhepBar.Children.Add(_nOnly);
        _ndFrame = Framed(_ndg);
        var gh = new StackPanel { Spacing = 4 }; gh.Children.Add(_nGhepBar); gh.Children.Add(_nGhepNote);
        var gd = new DockPanel(); DockPanel.SetDock(gh, Dock.Top); gd.Children.Add(gh); gd.Children.Add(Framed(_ngg));
        _ngDock = gd;
        var side = new StackPanel { Spacing = 6, Margin = new Thickness(0, 0, 12, 0) };
        side.Children.Add(Label("Nguồn dữ liệu (ngăn riêng)", true, 13));
        side.Children.Add(_nList);
        side.Children.Add(Muted("Số liệu kiểm kê lấy từ trang Nhập liệu — xem tab «Số liệu kiểm kê». Nạp lại ở module Tồn kho không làm đổi kết quả đối chiếu ở đây."));
        var top = new StackPanel { Spacing = 4 };
        top.Children.Add(_nBar); top.Children.Add(_nMeta);
        var segRow = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Margin = new Thickness(0, 2, 0, 4) };
        segRow.Children.Add(_nSeg); segRow.Children.Add(_nPills);
        top.Children.Add(segRow);
        var main = new DockPanel(); DockPanel.SetDock(top, Dock.Top); main.Children.Add(top); main.Children.Add(_nHost);
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("240,*"), Margin = new Thickness(0, 8, 0, 0) };
        g.Children.Add(new ScrollViewer { Content = side }); Grid.SetColumn(main, 1); g.Children.Add(main);
        return g;
    }

    private void RenderNguon()
    {
        // danh sách nguồn
        _nList.Children.Clear();
        foreach (var src in new[] { KiemKeService.NguonAn, KiemKeService.NguonKt, KiemKeService.NguonGui })
        {
            var items = Svc.GhepList(src); var cho = items.Count(x => x.St is "bad" or "auto");
            var (file, n) = SrcFile(src);
            var sp = new StackPanel { Spacing = 2 };
            sp.Children.Add(new TextBlock { Text = KiemKeService.TenNguon(src), FontWeight = FontWeight.SemiBold, FontSize = 13.5 });
            sp.Children.Add(new TextBlock { Text = n == 0 ? "Chưa nạp" : $"{file} · {n:#,0} dòng", FontSize = 12, Classes = { "muted" }, TextWrapping = TextWrapping.Wrap });
            if (n > 0) sp.Children.Add(new Border { Classes = { "pill", cho > 0 ? (items.Any(x => x.St == "bad") ? "bad" : "warn") : "ok" }, HorizontalAlignment = HorizontalAlignment.Left, Padding = new Thickness(8, 1), Child = new TextBlock { Text = cho > 0 ? $"{cho} mã chờ ghép" : "Đã ghép hết", FontSize = 12 } });
            var b = new Button { Content = sp, HorizontalAlignment = HorizontalAlignment.Stretch, HorizontalContentAlignment = HorizontalAlignment.Left, Padding = new Thickness(10, 6) };
            if (src == _nSrc) { b.BorderBrush = Accent; b.BorderThickness = new Thickness(2); }
            var s0 = src; b.Click += (_, _) => { _nSrc = s0; RenderNguon(); };
            _nList.Children.Add(b);
        }
        // thanh công cụ của nguồn đang chọn
        var name = KiemKeService.TenNguon(_nSrc);
        var mod = _nSrc == KiemKeService.NguonKt ? null : Svc.ModuleInfo(_nSrc);   // 1.379: file đang có ở module Tồn kho An An / Tồn kho gửi
        _nBar.Children.Clear();
        if (_edit && !Svc.Locked)
        {
            if (_nSrc == KiemKeService.NguonKt)
            {
                _nBar.Children.Add(Btn("📂 Nạp file Kế toán…", async () => await KtFile(), primary: true).Viec("m9.nap"));
                _nBar.Children.Add(Btn("💾 Lưu số kế toán", async () => await KtSave(), tip: "Dán thẳng từ Excel (Ctrl+V) vào bảng dữ liệu bên dưới rồi bấm Lưu").Viec("m9.nap"));
            }
            else
            {
                // 1.379: lấy nhanh từ module (chép một lần số gốc của file đã nạp ở module) — nút chính; module chưa nạp thì mờ
                var lay = Btn($"⚡ Lấy từ {name}", async () => await NguonModule(), primary: true,
                    tip: $"Chép dữ liệu file đang có ở module {name} vào nguồn này (không cần chọn file). Là bản chép một lần — module nạp file mới thì bấm lại.");
                lay.IsEnabled = mod is not null;
                _nBar.Children.Add(lay);
                _nBar.Children.Add(Btn($"📂 Nạp file…", async () => await NguonFile(), tip: $"Chọn file {name} trên máy").Viec("m9.nap"));
                _nBar.Children.Add(Btn("📋 Dán từ Excel", async () => await NguonPaste(), tip: "Chép bảng trong Excel (kể cả dòng tiêu đề) rồi bấm — đọc như nạp file").Viec("m9.nap"));
            }
            if (Svc.CanUndo(_nSrc)) _nBar.Children.Add(Btn("↶ Hoàn tác lần nạp", async () => { if (await Ui.Confirm(this, $"Đưa nguồn «{name}» về bản trước lần nạp / lưu gần nhất? (Bấm lại = làm lại.)", "Hoàn tác lần nạp", "Hoàn tác")) { var s = _nSrc; await Act(() => Svc.UndoNguon(s), "Đã hoàn tác lần nạp " + name); } }).Viec("m9.nap"));
            _nBar.Children.Add(ToolRow.Gap());
            _nBar.Children.Add(Btn("Xóa nguồn", async () => { if (await Ui.Confirm(this, $"Xóa dữ liệu nguồn «{name}»? Bảng ghép mã giữ nguyên; hoàn tác được.", "Xóa nguồn", "Xóa")) { var s = _nSrc; await Act(() => Svc.XoaNguon(s), "Đã xóa nguồn " + name); } }, danger: true).Viec("m9.nap"));
        }
        else if (Svc.Locked) _nBar.Children.Add(Muted("Kỳ đã chốt — hủy chốt (tab Chốt kỳ) để nạp lại / ghép mã."));
        _nMeta.Text = _nSrc switch
        {
            KiemKeService.NguonAn => Svc.SnapInfo.Length > 0 ? "File " + Svc.SnapInfo + $" · {Svc.StockSnap.Count:#,0} dòng" : "Chưa nạp file Tồn kho An An (mẫu file Tồn kho An An: Mã hàng, Tên hàng, Đặc tính, Hợp đồng, Tồn cuối, Trọng lượng).",
            KiemKeService.NguonKt => Svc.KtRows.Count > 0 ? $"{Svc.KtInfo} · {Svc.Kt.N:#,0} dòng / {Svc.Kt.Map.Count:#,0} mã" + (_ktDirty ? " — có thay đổi chưa lưu" : "") : "Chưa có số kế toán — nạp file hoặc dán từ Excel vào bảng (Mã hàng, Tên hàng, Trọng lượng, Số lượng, Net).",
            _ => Svc.GuiInfo + (Svc.GuiRows.Count > 0 ? $" · tính được {Kg(Svc.Gui.KgAll)} kg / {Svc.Gui.Map.Count:#,0} mã" + (Svc.Gui.Bad.Count > 0 ? $" · {Svc.Gui.Bad.Count} dòng ({Kg(Svc.Gui.KgBad)} kg) chưa ghép mã — không tính" : "") + " · cộng vào đối chiếu Kế toán (Tổng = kiểm kê + kho gửi)" : ""),
        };
        if (mod is not null)   // 1.379: file đang có ở module — để biết trước khi bấm «Lấy từ …»
            _nMeta.Text += $"\nỞ {(_nSrc == KiemKeService.NguonAn ? KiemKeService.ModuleAnLabel : KiemKeService.ModuleGuiLabel)}: "
                + (mod.File.Length > 0 ? "file " + mod.File + " · " : "") + (mod.Date.Length > 0 ? "dữ liệu ngày " + mod.Date : "chưa rõ ngày dữ liệu")
                + (mod.At is { } at ? " · nạp " + at.ToString("dd/MM/yyyy HH:mm", System.Globalization.CultureInfo.InvariantCulture) : "")
                + (Svc.SameAsModule(_nSrc, mod) ? " — đang dùng bản này" : " — khác bản đang dùng, bấm «⚡ Lấy từ …» để chép");
        else if (_nSrc != KiemKeService.NguonKt) _nMeta.Text += $"\n{(_nSrc == KiemKeService.NguonAn ? "Module Tồn kho An An" : "Module Tồn kho gửi")} chưa nạp file — nút «⚡ Lấy từ …» chưa dùng được.";
        // số mã theo trạng thái
        _nItems = Svc.GhepList(_nSrc);
        _nPills.Children.Clear();
        void Pill(string cls, string text) => _nPills.Children.Add(new Border { Classes = { "pill", cls }, Padding = new Thickness(8, 1), Child = new TextBlock { Text = text, FontSize = 12 } });
        var ok = _nItems.Count(x => x.St is "ok" or "tay"); var au = _nItems.Count(x => x.St == "auto"); var bad = _nItems.Count(x => x.St == "bad");
        if (_nItems.Count > 0) { Pill("ok", $"{ok:#,0} mã dùng được"); if (au > 0) Pill("warn", $"{au} tự đoán"); if (bad > 0) Pill("bad", $"{bad} chưa ghép"); }
        _nSeg.SetText(1, au + bad > 0 ? $"Ghép mã ({au + bad})" : "Ghép mã");
        if (_nSeg.Selected == 1) RenderGhep(); else RenderNguonData();
    }

    private (string File, int N) SrcFile(string src) => src switch
    {
        KiemKeService.NguonAn => (Svc.StockFile, Svc.StockSnap.Count),
        KiemKeService.NguonKt => (Svc.KtInfo.Split(" · ")[0], Svc.KtRows.Count),
        _ => (Svc.GuiFile, Svc.GuiRows.Count),
    };

    private void RenderNguonData()
    {
        if (_nSrc == KiemKeService.NguonKt)
        {
            RenderKtGrid();
            if (_ktHead is not null) { if (_ktHead.Parent is Panel p) p.Children.Remove(_ktHead); else if (_ktHead.Parent is Decorator d) d.Child = null; _nHost.Child = _ktHead; }
            return;
        }
        var map = Svc.GhepList(_nSrc).ToDictionary(x => x.From, x => x);
        string To(string ma) => map.TryGetValue(KiemKeService.GhepKey(ma), out var g) ? (g.To.Length > 0 ? g.To : "(chưa ghép)") : "";
        if (_nSrc == KiemKeService.NguonAn)
            _ndm.Load(new[] { new GridColumn("ma", "Mã trong file", 230), new GridColumn("ten", "Tên hàng", 220), new GridColumn("dt", "Đặc tính", 110), new GridColumn("hd", "Hợp đồng", 120), new GridColumn("nh", "Nhóm", 120), new GridColumn("ton", "Tồn (kiện)", 90, "number"), new GridColumn("tl", "Trọng lượng", 90, "number"), new GridColumn("to", "Mã đối chiếu", 215) },
                Svc.StockSnap.Select(x => new[] { x.Ma, x.Ten, x.Dt, x.Hd, PhanLoaiM1.LabelOf(x.Nhom), Q(x.Ton), x.Tl is { } t ? Q(t) : "", To(x.Ma) }));
        else
            _ndm.Load(new[] { new GridColumn("ma", "Mã kho gửi", 190), new GridColumn("ten", "Tên hàng", 220), new GridColumn("lo", "Số lô", 120), new GridColumn("size", "Size", 80), new GridColumn("k", "Số kiện", 80, "number"), new GridColumn("kg", "Kg", 95, "number"), new GridColumn("to", "Mã 21 ký tự", 215) },
                Svc.GuiRows.Select(x => new[] { x.Ma, x.Ten, x.Lo, x.Size, x.Kien is double k ? Q(k) : "", Kg(x.Kg), To(x.Ma) }));
        _ndg.Refresh();
        _nHost.Child = _ndFrame;
    }

    private void RenderKtGrid()
    {
        if (_ktDirty) return;
        _loading = true;
        _km.Load(KtCols, Svc.KtRows.Select(r => new[] { r.Ma, r.Ten, r.Tl, r.Sl, r.Net }));
        _km.ReadOnly = !_edit || Svc.Locked;
        _loading = false;
        _kg.Refresh();
    }

    private void RenderGhep()
    {
        var all = _nItems;
        _nItems = _nOnly.IsChecked == true ? all.Where(x => x.St is "bad" or "auto").ToList() : all;
        _ngm.ReadOnly = !_edit || Svc.Locked;
        _ngm.Load(new[]
        {
            new GridColumn("from", _nSrc == KiemKeService.NguonGui ? "Mã kho gửi" : "Mã trong file", 210), new GridColumn("ten", "Tên hàng", 200), new GridColumn("to", "Mã 21 ký tự", 215),
            new GridColumn("st", "Trạng thái", 110), new GridColumn("n", "Số dòng", 70, "number"), new GridColumn("kg", "Kg", 95, "number"), new GridColumn("why", "Ghi chú", 300),
        }, _nItems.Select(x => new[] { x.From, x.Ten, x.To, x.St switch { "bad" => "Chưa ghép", "auto" => "Tự đoán", "tay" => "Đã ghép", _ => "Đủ 21 ký tự" }, x.Rows.ToString(), Kg(x.Kg), x.Why }));
        _ngg.Refresh();
        _nGhepNote.Text = _nItems.Count == 0 ? (all.Count == 0 ? "Nguồn chưa có dữ liệu." : "Mọi mã đều đã ghép / đủ 21 ký tự — bỏ tích «Chỉ mã chờ ghép» để xem cả bảng.")
            : "Đỏ = chưa ghép (KHÔNG vào đối chiếu) · Vàng = app tự đoán (đã tính, bấm Xác nhận để ghi nhớ) · Xanh = đã ghép. Bảng ghép mã lưu riêng cho nguồn này và dùng lại các kỳ sau.";
        _nHost.Child = _ngDock;
    }

    private async Task GhepConfirm()
    {
        var picked = _ngg.CheckedRows.Where(r => r < _nItems.Count).Select(r => _nItems[r].From).ToList();
        var s = _nSrc; var n = 0;
        if (Svc.GhepList(s).All(x => x.St != "auto")) { await Ui.Message(this, "Không có mã tự đoán nào chờ xác nhận.", "Ghép mã"); return; }
        if (await Act(() => n = Svc.ConfirmAuto(s, picked), null)) _status.Text = $"Đã xác nhận {n} mã tự đoán ({DateTime.Now:HH:mm:ss})";
    }
    private async Task GhepSave()
    {
        var edits = new List<(string, string)>();
        for (var r = 0; r < Math.Min(_ngm.RowCount, _nItems.Count); r++)
        {
            var now = (_ngm.Get(r, GTo) ?? "").Trim(); var it = _nItems[r];
            var cur = it.St is "tay" ? it.To : "";
            if (it.St is "auto" or "ok" && now == it.To) continue;   // chưa sửa
            if (now != cur) edits.Add((it.From, now));
        }
        if (edits.Count == 0) { await Ui.Message(this, "Chưa sửa mã nào — gõ / dán mã 21 ký tự vào cột «Mã 21 ký tự» rồi bấm Lưu.", "Ghép mã"); return; }
        var s = _nSrc; var n = 0;
        if (await Act(() => n = Svc.SetGhep(s, edits), null)) _status.Text = $"Đã lưu {n} mã ghép ({DateTime.Now:HH:mm:ss})";
    }

    private async Task<string?> PickPath(string title)
    {
        var top = TopLevel.GetTopLevel(this); if (top is null) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Excel / CSV") { Patterns = new[] { "*.xlsx", "*.xlsm", "*.xls", "*.csv" } } },
        });
        return files.Select(f => Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(f)).FirstOrDefault(p => p is not null);
    }

    /// <summary>1.379: «⚡ Lấy từ Tồn kho An An / Tồn kho gửi» — chép số gốc của file đang có ở module (đi đúng đường nạp file: phân loại, ghép mã, giữ bản trước để hoàn tác).</summary>
    private async Task NguonModule()
    {
        var src = _nSrc; var name = KiemKeService.TenNguon(src);
        if (Svc.ModuleInfo(src) is not { } m) { await Ui.Message(this, $"Module {name} chưa nạp file nào.", "Lấy dữ liệu"); return; }
        var cur = src == KiemKeService.NguonAn ? Svc.StockSnap.Count : Svc.GuiRows.Count;
        if (cur > 0 && !await Ui.Confirm(this, $"Thay nguồn «{name}» đang có ({cur:#,0} dòng) bằng dữ liệu ở module {name}" + (m.Date.Length > 0 ? $" (dữ liệu ngày {m.Date})" : "") + "?\nBản đang có được giữ để «Hoàn tác lần nạp».", "Lấy dữ liệu", "Lấy")) return;
        await Act(() => { if (src == KiemKeService.NguonAn) Svc.LayTuModuleAn(); else Svc.LayTuModuleGui(); }, $"Đã lấy dữ liệu từ module {name}");
    }

    private async Task NguonFile()
    {
        if (_nSrc == KiemKeService.NguonAn) { await PickStockFile(); return; }
        var path = await PickPath("Chọn file Tồn kho gửi (báo cáo NXT kho gửi)");
        if (path is null) return;
        var name = Path.GetFileName(path);
        List<KhoGui.Line> rows; string dd;
        try { (rows, dd) = await Task.Run(() => KiemKeService.ReadGuiFile(path)); }
        catch (Exception e) { await Ui.Message(this, "Không đọc được " + name + ": " + (e is BusinessException ? e.Message : Ui.Describe(e))); return; }
        if (await Act(() => Svc.SaveGui(rows, name, dd), $"Đã nạp {rows.Count:#,0} dòng tồn kho gửi từ {name}")) KhoLanh.Core.NapGoc.NapGocService.Luu(path, KiemKeService.Db, "Kiểm kê · file tồn kho gửi", KiemKeService.PermKey);   // 1.436
    }

    private async Task NguonPaste()
    {
        string? text = null;
        if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) { try { text = await Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(cb); } catch { } }
        if (string.IsNullOrWhiteSpace(text)) { await Ui.Message(this, "Khay chép đang trống — chép bảng trong Excel (kể cả dòng tiêu đề) rồi bấm lại.", "Dán từ Excel"); return; }
        var rows = text.Replace("\r\n", "\n").Replace('\r', '\n').Split('\n').Where(l => l.Trim().Length > 0).Select(l => l.Split('\t')).ToList();
        if (_nSrc == KiemKeService.NguonAn)
        {
            var pr = KhoLanh.Core.TonKho.AnAnData.Prepare(rows);
            await Act(() => Svc.LoadStockFile(pr.Headers, pr.Rows, "Dán từ Excel", DateTime.Today.ToString("dd/MM/yyyy")), "Đã dán tồn kho An An");
            return;
        }
        var raw = rows.Select(r => r.Select(c => (object?)(double.TryParse(c, System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) && c.Trim().Length > 0 && !c.Contains('/') ? d : c)).ToArray()).ToList();
        var lines = KiemKeService.ReadGuiRaw(raw);
        if (lines is null || lines.Count == 0) { await Ui.Message(this, "Không thấy bảng tồn kho gửi theo mẫu trong dữ liệu dán (cần dòng tiêu đề có Mã hàng / Tên hàng / Số lô / Size / Số kiện / Trọng lượng).", "Dán từ Excel"); return; }
        await Act(() => Svc.SaveGui(lines, "Dán từ Excel", DateTime.Today.ToString("dd/MM/yyyy")), $"Đã dán {lines.Count:#,0} dòng tồn kho gửi");
    }
}
