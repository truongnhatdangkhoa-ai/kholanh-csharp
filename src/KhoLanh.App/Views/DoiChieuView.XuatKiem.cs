using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.ChungTu;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// Tab "Xuất kiểm" của Đối chiếu hàng ngày (theo dcx-xuatkiem.js của app cũ): chọn file GỐC của phần mềm kho → tách riêng loại "Xuất kiểm hàng", gộp theo (Ngày, Mã hàng)
/// thành danh sách rút gọn 8 cột → xuất file Excel mới. "Cập nhật tên hàng": tra tên chuẩn theo MÃ (Danh sách mã hàng, rồi Mã hóa sản phẩm của Tổng hợp), xem trước và chọn từng dòng.
/// KHÔNG ghi vào file gốc; dữ liệu nằm trong bộ nhớ của tab cho tới khi bấm "Xuất file rút gọn", "Ghi vào file Xuất kiểm" (1.509, file liên kết thứ 3) hoặc "Chuyển sang file xuất".
/// </summary>
public sealed partial class DoiChieuView
{
    private XuatKiem.Result? _xk;       // file gốc vừa chọn
    // 1.528: tab này tự mở danh sách của file Excel Xuất kiểm đã liên kết (như Xuất thay thùng / Xuất rã đông); chọn file gốc thì chuyển sang xem file gốc
    private XuatKiem.Result? _xkLk;
    private bool _xkGoc, _xkVe;
    private bool XemLk => !_xkGoc && Svc.St.Links.ContainsKey("kho3");
    private XuatKiem.Result? XkXem => XemLk ? _xkLk : _xk;
    private readonly RadioButton _xkR1 = new() { Content = "File đã liên kết", GroupName = "dcxkiem", IsChecked = true, Margin = new Thickness(0, 0, 8, 0) }, _xkR2 = new() { Content = "File gốc", GroupName = "dcxkiem", Margin = new Thickness(0, 0, 10, 0) };
    private string _xkFile = "";
    private Dictionary<string, string>? _xkUndo;
    private readonly HashSet<string> _xkRenamed = new();
    private readonly GridModel _xkm = new() { ReadOnly = true };
    private SheetGrid? _xkg;
    private readonly TextBlock _xkInfo = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap };
    private readonly TextBlock _xkWarn = new() { FontSize = 12, TextWrapping = TextWrapping.Wrap, Foreground = AppTheme.Brush("#B23B00") };
    private Button? _xkTen, _xkUndoBtn, _xkSave, _xkMove, _xkGhi, _xkMo;

    private Control BuildXuatKiem()
    {
        _xkg = new SheetGrid(_xkm) { SpareRows = 0, RowChecks = true };   // 1.170: ô tích từng dòng + ô chọn tất cả ở góc
        _xkg.CellBackground = (r, c) =>
        {
            if (XkXem is not { } x || r >= x.Groups.Count) return null;
            var g = x.Groups[r];
            if (c == 3 && !XemLk && _xkRenamed.Contains(g.Ngay + "|" + g.Ma)) return AppTheme.Brush("#E2EFDA");
            return g.NetLech ? AppTheme.Brush("#FFE699") : null;
        };
        var pick = Btn("📂 Chọn file gốc…", async () => await XkPick(), primary: true);
        _xkTen = Btn("Cập nhật tên hàng…", async () => await XkTen(), tip: "Tra tên chuẩn theo mã hàng để thay tên bị cắt trong file gốc — xem trước rồi mới áp"); _xkTen.IsEnabled = false;
        _xkUndoBtn = Btn("↶ Hoàn tác tên hàng", () => XkUndo(), tip: "Trả lại tên hàng như trong file gốc"); _xkUndoBtn.IsVisible = false;
        _xkSave = Btn("📤 Xuất file rút gọn (.xlsx)", async () => await XkSave()); _xkSave.IsEnabled = false;
        _xkMove = Btn("⇥ Chuyển sang file xuất…", async () => await XkChuyen(), tip: "Tích các mã (hoặc chọn 1 dòng) rồi chuyển sang file Xuất thay thùng / Xuất rã đông: ghi vào file Excel Kho (kèm chữ “Xuất kiểm” ở cột Ghi chú), không đối chiếu với Xưởng."); _xkMove.IsEnabled = false;
        _xkGhi = Btn("💾 Ghi vào file Xuất kiểm…", async () => { if (!XemLk && _xk is { Groups.Count: > 0 } r && await CoFileKiem()) await GhiKiem(r, _xkFile); }, tip: "Ghi danh sách này vào file Excel Xuất kiểm đã liên kết (tab Liên kết file): xem trước từng ngày rồi mới ghi, hoàn tác được ở Lịch sử ghi file."); _xkGhi.IsEnabled = false;
        var bar = new ToolRow { Margin = new Thickness(0, 8, 0, 6) };
        _xkMo = Btn("Mở file Excel", () => { if (Svc.LinkOf("kho3") is { } lk) Ui.OpenExternal(lk.Path); }, tip: "Mở file Xuất kiểm đã liên kết bằng Excel");
        _xkR1.IsCheckedChanged += (_, _) => { if (!_xkVe && _xkR1.IsChecked == true) { _xkGoc = false; XkRender(); } };
        _xkR2.IsCheckedChanged += (_, _) => { if (!_xkVe && _xkR2.IsChecked == true) { _xkGoc = true; XkRender(); } };
        bar.Children.Add(_xkR1); bar.Children.Add(_xkR2); bar.Children.Add(pick); bar.Children.Add(_xkGhi); bar.Children.Add(_xkMove); bar.Children.Add(ToolRow.Gap());
        bar.Children.Add(ToolRow.More(_xkTen)); bar.Children.Add(ToolRow.More(_xkUndoBtn)); bar.Children.Add(ToolRow.More(_xkSave)); bar.Children.Add(ToolRow.More(_xkMo));
        var hint = new TextBlock
        {
            Text = "Đã liên kết file Xuất kiểm (tab Liên kết file) thì danh sách trong file đó tự hiện ở đây. Muốn nạp thêm: chọn file GỐC của phần mềm kho (báo cáo “Nhập xuất chi tiết”, .xlsx / .xlsm). App lấy riêng các dòng Xuất kiểm hàng, gộp theo Ngày + Mã hàng thành danh sách rút gọn (Ngày · Mã hàng · Tên hàng · TLg Net · Số lượng tồn · Net · SIZE · Hợp đồng). Chỉ ghi vào file Excel khi bạn bấm «Ghi vào file Xuất kiểm…» hoặc «Chuyển sang file xuất…».",
            Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap,
        };
        var top = new StackPanel { Spacing = 4 }; top.Children.Add(hint); top.Children.Add(bar); top.Children.Add(_xkInfo); top.Children.Add(_xkWarn);
        var root = new DockPanel(); DockPanel.SetDock(top, Dock.Top); root.Children.Add(top);
        root.Children.Add(new Border { BorderBrush = AppTheme.Brush("#D0D7E2"), BorderThickness = new Thickness(1), Child = _xkg });
        XkRender();
        return root;
    }

    private async Task XkPick()
    {
        if (await XkRead("Chọn file gốc của phần mềm kho (hoặc file rút gọn đã xuất)") is not { } x) return;
        var (res, path) = x;
        _xk = res; _xkGoc = true; _xkFile = Path.GetFileName(path); _xkUndo = null; _xkRenamed.Clear();
        KhoLanh.Core.NapGoc.NapGocService.Luu(path, XuatKiem.Db, "Xuất kiểm hàng · file gốc", DoiChieuService.PermKey);   // 1.436
        XkRender();
        _status.Text = res.Groups.Count > 0 ? $"Đã tách {res.Groups.Count:#,0} dòng Xuất kiểm hàng." : "File không có dòng Xuất kiểm hàng.";
    }

    /// <summary>Chọn file rồi đọc phần Xuất kiểm hàng (thiếu cột thì hỏi chọn cột). null = bỏ qua / không đọc được (đã báo).</summary>
    private async Task<(XuatKiem.Result Res, string Path)?> XkRead(string title)
    {
        var top = TopLevel.GetTopLevel(this); if (top is null) return null;
        var files = await top.StorageProvider.OpenFilePickerAsync(new Avalonia.Platform.Storage.FilePickerOpenOptions
        {
            Title = title, AllowMultiple = false,
            FileTypeFilter = new[] { new Avalonia.Platform.Storage.FilePickerFileType("Excel (.xlsx, .xlsm)") { Patterns = new[] { "*.xlsx", "*.xlsm" } } },
        });
        if (files.Count == 0 || Avalonia.Platform.Storage.StorageProviderExtensions.TryGetLocalPath(files[0]) is not { } path) return null;
        XuatKiem.Result? res = null;
        _status.Text = "Đang đọc file gốc…";
        for (var lan = 0; ; lan++)
        {
            try { res = await Task.Run(() => XuatKiem.BuildFromBook(XuatKiem.ReadBook(path), KhoLanh.Core.TonKho.CotNap.Doc(App.Services.Lan, XuatKiem.Db))); }
            catch (BusinessException e) { _status.Text = ""; await Ui.Message(this, e.Message, "Không đọc được file"); return null; }
            catch (Exception e) { _status.Text = ""; await Ui.Message(this, Ui.Describe(e), "Lỗi"); return null; }
            _status.Text = "";
            if (res.Ok) return (res, path);
            // 1.430: thiếu cột (phần mềm kho đổi tên cột) → hộp chọn cột, nhớ cho lần sau, đọc lại
            if (lan < 5 && res.Headers.Count > 0 && Ui.Owner(this) is { } ow
                && await CotNapBox.Ask(ow, "Nhận cột cho file gốc (Xuất kiểm)", XuatKiem.Db, res.Headers, XuatKiem.CotBatBuoc)) continue;
            await Ui.Message(this, res.Err.Length > 0 ? res.Err : "Không có dữ liệu.", "Không nhận ra file gốc"); return null;
        }
    }

    // ------------------------------------------------------------------ 1.509: ghi vào file Excel Xuất kiểm đã liên kết

    /// <summary>Tab Liên kết file › «Nạp riêng Xuất kiểm…».</summary>
    private async Task LoadKiem()
    {
        if (!await CoFileKiem()) return;
        if (await XkRead("Chọn file gốc có dòng Xuất kiểm hàng") is not { } x) return;
        if (await GhiKiem(x.Res, Path.GetFileName(x.Path)))
            KhoLanh.Core.NapGoc.NapGocService.Luu(x.Path, XuatKiem.Db, "Xuất kiểm hàng · file gốc", DoiChieuService.PermKey);
    }
    private async Task<bool> CoFileKiem()
    {
        if (Svc.IsLinked(Svc.P3)) return true;
        await Ui.Message(this, "Chưa liên kết file Excel Xuất kiểm (hoặc chưa đọc được đủ cột). Mở tab Liên kết file, mục Xuất kiểm, để chọn file.", "Ghi vào file Xuất kiểm");
        return false;
    }
    /// <summary>Xem trước từng ngày (mới / khác số / giống) rồi mới ghi; sao lưu + hoàn tác như hai file Kho.</summary>
    private async Task<bool> GhiKiem(XuatKiem.Result res, string file)
    {
        DoiChieuService.Goc? g = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => g = Svc.PlanKiem(res, file)))) return false;
        // 1.521: đã «Cập nhật tên hàng» trong bảng → mã có sẵn trong file (kể cả đúng số, không cần ghi số) cũng phải đổi tên theo
        var ten = ReferenceEquals(res, _xk) ? res.Groups.Where(x => _xkRenamed.Contains(x.Ngay + "|" + x.Ma)).ToDictionary(x => x.Ngay + "|" + DcxEngine.NormMa(x.Ma), x => x.Ten) : new();
        (string, string)? TenBang(string ngay, string ma) => ten.TryGetValue(ngay + "|" + ma, out var t) ? (t, "Bảng Xuất kiểm") : null;
        if (ten.Count > 0 && !g!.Plan.Days.Any(d => d.Kiem.Actionable))
        {
            List<XuatKiem.TenChange>? doi = null;
            if (!await Ui.RunAsync(this, () => Task.Run(() => doi = Svc.TenKhacKiem(TenBang)))) return false;
            if (doi!.Count > 0) return await HoiGhiTen(doi, "Số lượng trong file đã đúng, chỉ còn khác tên. ");
        }
        var dlg = new GocDialog(g!);
        await Ui.Show(this, dlg);
        if (dlg.Picks is not { Count: > 0 } picks) return false;
        var del = dlg.AllowDelete;
        if (!await Act(() => Svc.ApplyGoc(g!, picks, del).Message)) return false;
        if (ten.Count > 0) await TenVaoFile(TenBang);
        return true;
    }

    /// <summary>1.521: file Xuất kiểm đã liên kết còn mã khác tên thì cho xem trước rồi ghi. Chưa liên kết / không có gì khác → không hỏi, trả false.</summary>
    private async Task<bool> TenVaoFile(Func<string, string, (string Ten, string Src)?> tenMoi)
    {
        if (!Svc.CanEdit || !Svc.IsLinked(Svc.P3)) return false;
        List<XuatKiem.TenChange>? doi = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => doi = Svc.TenKhacKiem(tenMoi)))) return false;
        if (doi!.Count == 0) return false;
        await HoiGhiTen(doi, ""); return true;
    }
    private async Task<bool> HoiGhiTen(List<XuatKiem.TenChange> doi, string dau)
    {
        var pick = await ChonTen("Ghi tên hàng vào file Xuất kiểm", doi, "Tên trong file", "Ghi vào file",
            $"{dau}{doi.Count:#,0} mã trong file Excel Xuất kiểm đang khác tên. Xóa chữ x ở cột “Đổi” của dòng nào không muốn đổi.",
            "Chỉ đổi ô Tên hàng, số lượng giữ nguyên. File được sao lưu trước khi ghi; hoàn tác được ở Lịch sử ghi file.");
        if (pick is null) { _status.Text = "Chưa ghi tên hàng vào file Xuất kiểm."; return false; }
        if (pick.Count == 0) { _status.Text = "Chưa chọn dòng nào."; return false; }
        return await Act(() => Svc.GhiTenKiem(pick).Message);
    }
    /// <summary>Bảng xem trước tên cũ → tên mới, bỏ chữ x dòng không đổi. null = đóng, không làm gì.</summary>
    private async Task<List<XuatKiem.TenChange>?> ChonTen(string title, List<XuatKiem.TenChange> list, string cotCu, string nut, string dau, string cuoi)
    {
        var gm = new GridModel();
        gm.Load(new[]
        {
            new GridColumn("do", "Đổi (x)", 60), new GridColumn("ngay", "Ngày", 95) { ReadOnly = true }, new GridColumn("ma", "Mã hàng", 190) { ReadOnly = true },
            new GridColumn("cu", cotCu, 330) { ReadOnly = true }, new GridColumn("moi", "Tên mới", 330) { ReadOnly = true }, new GridColumn("src", "Nguồn", 130) { ReadOnly = true },
        }, list.Select(x => new[] { "x", XuatKiem.Dmy(x.Ngay), x.Ma, x.Cu.Length > 0 ? x.Cu : "(trống)", x.Moi, x.Src }));
        var grid = new SheetGrid(gm) { SpareRows = 0, Height = 340 };
        var ok = new Button { Content = nut, Classes = { "primary" } }; var close = new Button { Content = "Đóng", IsCancel = true };
        var body = new StackPanel { Spacing = 6 };
        body.Children.Add(new TextBlock { Text = dau, TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
        body.Children.Add(new Border { BorderBrush = AppTheme.Brush("#D0D7E2"), BorderThickness = new Thickness(1), Child = grid });
        body.Children.Add(new TextBlock { Text = cuoi, Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        body.Children.Add(Ui.Buttons(close, ok));
        var w = Ui.Dialog(title, body, 1180); var apply = false;
        ok.Click += (_, _) => { apply = true; w.Close(); }; close.Click += (_, _) => w.Close();
        await Ui.Show(this, w);
        return apply ? list.Where((_, i) => gm.Get(i, 0).Trim().Length > 0).ToList() : null;
    }

    /// <summary>Mã đang nằm ở file Excel nào: đã chuyển sang 2 file Kho, hoặc có trong file Xuất kiểm (khác số thì ghi số trong file).</summary>
    private static string XkDaGhi(XuatKiem.Group g)
    {
        var o = new List<string>();
        if (Svc.XkTo(g.Ngay, g.Ma) is var to and > 0) o.Add("✔ " + DoiChieuService.KN(to));
        if (Svc.IsLinked(Svc.P3) && Svc.KhoHas(3, g.Ngay, g.Ma) is var co and > 0) o.Add(Math.Abs(co - g.Sl) < 1e-6 ? "✔ File Xuất kiểm" : $"File Xuất kiểm: {N(co)}");
        return string.Join(" · ", o);
    }

    private void XkRender()
    {
        _xkLk = XemLk ? Svc.KiemDaGhi() : null;
        var r = XkXem; var coLk = Svc.St.Links.ContainsKey("kho3");
        _xkVe = true; _xkR1.IsVisible = _xkR2.IsVisible = coLk; _xkR1.IsChecked = XemLk; _xkR2.IsChecked = !XemLk; _xkVe = false;
        _xkMo!.IsVisible = coLk; _xkGhi!.IsVisible = !XemLk;
        _xkTen!.IsEnabled = r is { Groups.Count: > 0 }; _xkMove!.IsEnabled = _xkGhi!.IsEnabled = r is { Groups.Count: > 0 } && Svc.CanEdit; _xkSave!.IsEnabled = r is { Groups.Count: > 0 } && Svc.CanExport; _xkUndoBtn!.IsVisible = !XemLk && _xkUndo is not null;
        if (r is null)
        {
            _xkInfo.Text = XemLk ? "Chưa đọc được file Xuất kiểm đã liên kết." : coLk ? "Chưa chọn file gốc." : "Chưa liên kết file Xuất kiểm (tab Liên kết file) và chưa chọn file gốc.";
            _xkWarn.Text = XemLk && Svc.P3.LinkErr.Length > 0 ? "⚠ " + Svc.P3.LinkErr : "";
            _xkm.Load(Array.Empty<GridColumn>(), Array.Empty<string[]>()); _xkg!.Refresh(); return;
        }
        var other = string.Join(", ", r.Khac.Select(x => $"{x.Loai} {x.N:#,0} dòng"));
        _xkInfo.Text = $"File{(r.Rutgon ? " rút gọn" : "")}: {_xkFile} — {r.NRows:#,0} dòng · {r.NKiem:#,0} dòng Xuất kiểm hàng → gộp còn {r.Groups.Count:#,0} dòng" + (r.NGop > 0 ? $" ({r.NGop:#,0} dòng cùng ngày + mã được cộng dồn)" : "")
            + $" · Tổng SL {r.TotSl:#,0} · Tổng Net {r.TotNet:#,0.####} kg"
            + (other.Length > 0 ? $"\nKhông lấy: {other}" + (r.BoQua > 0 ? $" · bỏ {r.BoQua:#,0} dòng thiếu mã / ngày (dòng tổng)" : "") : r.BoQua > 0 ? $"\nBỏ {r.BoQua:#,0} dòng thiếu mã / ngày (dòng tổng)." : "");
        if (XemLk && Svc.P3.Kho is { } lkf)
            _xkInfo.Text = $"File đã liên kết: {lkf.File} — sheet “{lkf.Sheet}” · {r.NRows:#,0} dòng" + (r.NGop > 0 ? $" → gộp còn {r.Groups.Count:#,0} dòng theo ngày + mã" : "") + $" · Tổng SL {r.TotSl:#,0} · Tổng Net {r.TotNet:#,0.####} kg · đọc lúc {lkf.LoadedAt}";
        _xkWarn.Text = r.Warn.Count == 0 ? "" : $"⚠ {r.Warn.Count} cảnh báo:\n" + string.Join("\n", r.Warn.Take(6)) + (r.Warn.Count > 6 ? $"\n… và {r.Warn.Count - 6} cảnh báo nữa." : "");
        var cols = new[]
        {
            new GridColumn("stt", "STT", 45, "number"), new GridColumn("ngay", "Ngày chứng từ", 105), new GridColumn("ma", "Mã hàng", 190), new GridColumn("ten", "Tên hàng", 430),
            new GridColumn("tlg", "TLg Net", 75, "number"), new GridColumn("sl", "Số lượng tồn", 100, "number"), new GridColumn("net", "Net", 90, "number"), new GridColumn("size", "SIZE", 75), new GridColumn("hd", "Hợp đồng", 110), new GridColumn("gop", "Dòng gộp", 80, "number"), new GridColumn("sang", XemLk ? "Đã chuyển sang" : "Đã ghi vào", 170),
        };
        var rows = r.Groups.Select((g, i) => new[]
        {
            (i + 1).ToString(), XuatKiem.Dmy(g.Ngay), g.Ma, g.Ten, N(g.Tlg), N(g.Sl), N(g.Net), g.Size, g.Hopdong,
            g.NDong > 1 ? g.NDong.ToString() : "", XemLk ? (Svc.XkTo(g.Ngay, g.Ma) is var to and > 0 ? DoiChieuService.KN(to) : "") : XkDaGhi(g),   // 1.521: số dòng gộp ra cột riêng (trước ghi «2 (2)» ở cột số lượng nên dòng Tổng cuối bảng bỏ sót)
        }).ToList();
        _xkm.Load(cols, rows); _xkg!.Refresh();
    }

    /// <summary>
    /// 1.170: chuyển các mã đã tích (hoặc dòng đang chọn) sang file Xuất thay thùng / Xuất rã đông: ghi vào file Excel Kho, ghi chú "Xuất kiểm",
    /// các mã này KHÔNG đối chiếu với Xưởng. Mã đã chuyển rồi thì bỏ qua (chặn chuyển trùng); hoàn tác ở Lịch sử ghi file.
    /// </summary>
    private async Task XkChuyen()
    {
        if (XkXem is not { Groups.Count: > 0 } r) return;
        if (!Svc.CanEdit) { await Ui.Message(this, "Tài khoản không có quyền sửa Đối chiếu hàng ngày.", "Chuyển sang file xuất"); return; }
        var idx = _xkg!.CheckedRows.Where(i => i < r.Groups.Count).ToList();
        if (idx.Count == 0 && _xkg.Row >= 0 && _xkg.Row < r.Groups.Count) idx.Add(_xkg.Row);
        if (idx.Count == 0) { await Ui.Message(this, "Tích ô đầu dòng các mã cần chuyển (ô trên cùng = chọn tất cả), hoặc bấm chọn 1 dòng.", "Chuyển sang file xuất"); return; }
        var sel = idx.Select(i => r.Groups[i]).Where(g => g.Sl > 0).ToList();
        if (sel.Count == 0) { await Ui.Message(this, "Các dòng đã chọn không có số lượng nên không chuyển được.", "Chuyển sang file xuất"); return; }
        var done = sel.Where(g => Svc.XkTo(g.Ngay, g.Ma) != 0).ToList();
        var todo = sel.Except(done).ToList();
        if (todo.Count == 0) { await Ui.Message(this, $"{done.Count} mã đã chuyển trước đó ({string.Join(", ", done.Take(5).Select(g => g.Ma))}{(done.Count > 5 ? "…" : "")}) — không chuyển lại để tránh trừ trùng.", "Chuyển sang file xuất"); return; }
        var pick = await Ui.Choose(this, $"Chuyển {todo.Count} mã (SL {N(todo.Sum(g => g.Sl))} · Net {N(todo.Sum(g => g.Net))} kg) sang file nào?", "Chuyển sang file xuất", new[] { "Xuất thay thùng", "Xuất rã đông (xả)" }, 0);
        if (pick is null) return;
        var pid = pick.Value.Index + 1;
        if (!Svc.IsLinked(Svc.PairOf(pid))) { await Ui.Message(this, $"Chưa liên kết file Excel {DoiChieuService.KN(pid)} (tab Liên kết file) nên chưa ghi được.", "Chuyển sang file xuất"); return; }
        var has = todo.Where(g => Svc.KhoHas(pid, g.Ngay, g.Ma) > 0).ToList();
        var text = $"Chuyển {todo.Count} mã Xuất kiểm sang {DoiChieuService.KN(pid)}?\n\nGhi thêm dòng vào file Excel Kho (giữ mẫu). Chữ “Xuất kiểm” được ghi vào cột Ghi chú của file Excel (file chưa có cột Ghi chú thì thêm 1 cột cuối). Các mã này KHÔNG đối chiếu với Xưởng. Hoàn tác được ở Lịch sử ghi file."
            + (done.Count > 0 ? $"\n\n{done.Count} mã đã chuyển trước đó sẽ bỏ qua." : "")
            + (has.Count > 0 ? $"\n\n⚠ {has.Count} mã đã có sẵn ở file {DoiChieuService.KN(pid)} cùng ngày ({string.Join(", ", has.Take(3).Select(g => g.Ma))}{(has.Count > 3 ? "…" : "")}) — số lượng sẽ CỘNG DỒN vào dòng đó." : "");
        var trung = Svc.IsLinked(Svc.P3) ? todo.Count(g => Svc.KhoHas(3, g.Ngay, g.Ma) > 0) : 0;
        if (trung > 0) text += $"\n\n⚠ {trung} mã đang có trong file Xuất kiểm — chuyển xong số vẫn còn ở file đó (có ở cả 2 file).";
        if (!await Ui.Confirm(this, text, "Chuyển sang file xuất", "Chuyển")) return;
        await Act(() => Svc.ChuyenXuatKiem(pid, todo).Message);
        XkRender();
    }

    /// <summary>Tra tên chuẩn theo mã: Danh sách mã hàng (Tổng hợp), rồi ghép từ Mã hóa sản phẩm.</summary>
    private Func<string, (string Ten, string Src)?> XkLookup()
    {
        var th = App.Services.TongHop;
        Dictionary<int, Dictionary<string, string>> seg = new();
        try
        {
            th.Load();
            seg = th.SegmentData.ToDictionary(p => p.Key, p => p.Value.GroupBy(e => e.Code.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().Name));
        }
        catch { /* tra được tới đâu hay tới đó */ }
        string? Name(int s, string code) => seg.TryGetValue(s, out var d) && d.TryGetValue(code.ToUpperInvariant(), out var n) ? n : null;
        return ma =>
        {
            if (Svc.CodeList.TryGetValue(DcxEngine.NormMa(ma), out var l) && l.Ten.Trim().Length > 0) return (l.Ten.Trim(), "Danh sách mã hàng");
            var c = ChungTuService.Compose(ma, Name);
            return c.Ok ? (c.Ten, "Mã hóa sản phẩm") : null;
        };
    }

    private async Task XkTen()
    {
        if (XemLk) { await XkTenFile(); return; }
        var r = _xk; if (r is null || r.Groups.Count == 0) return;
        XuatKiem.TenPlan plan; Func<string, (string Ten, string Src)?> look = _ => null;
        try { plan = await Task.Run(() => { Svc.LoadDictionaries(); look = XkLookup(); return XuatKiem.PlanTen(r.Groups, look); }); }
        catch (Exception e) { await Ui.Message(this, Ui.Describe(e), "Lỗi"); return; }
        if (plan.List.Count == 0)
        {
            if (await TenVaoFile((_, ma) => look(ma))) return;   // bảng đã đúng tên nhưng file liên kết còn tên cũ
            await Ui.Message(this, $"Không có dòng nào cần cập nhật: {plan.Same:#,0} dòng đã đúng tên" + (plan.NoName > 0 ? $", {plan.NoName:#,0} dòng không tra được tên theo mã (giữ nguyên)." : ".")
                + (plan.NoName == r.Groups.Count ? "\n\nKhông tra được tên của mã nào — kiểm tra Tổng hợp › Danh sách mã hàng và Mã hóa sản phẩm đã có dữ liệu chưa." : ""), "Tên hàng đã khớp");
            return;
        }
        const int Max = 300; var shown = plan.List.Take(Max).ToList();
        var coFile = Svc.CanEdit && Svc.IsLinked(Svc.P3);
        var pick = await ChonTen("Cập nhật tên hàng — Xuất kiểm", shown, "Tên hiện có", "Áp dụng",
            $"{plan.List.Count:#,0} dòng khác tên" + (plan.Same > 0 ? $" · {plan.Same:#,0} dòng đã đúng" : "") + (plan.NoName > 0 ? $" · {plan.NoName:#,0} dòng không tra được tên (giữ nguyên)" : "")
                + ". Tra tên theo MÃ HÀNG từ Danh sách mã hàng rồi Mã hóa sản phẩm; tên mới KHÔNG có phần đuôi “ - đặc tính - hợp đồng-lô”. Xóa chữ x ở cột “Đổi” của dòng nào không muốn đổi.",
            (plan.List.Count > Max ? $"Chỉ hiện {Max} dòng đầu; {plan.List.Count - Max:#,0} dòng còn lại không đổi (bấm lại sau khi áp để làm tiếp). " : "")
                + (coFile ? "Áp dụng đổi tên trong bảng này, sau đó app cho xem trước các mã khác tên trong file Xuất kiểm đã liên kết để ghi luôn." : "Chỉ đổi tên trong bảng này (chưa liên kết file Xuất kiểm). Tên mới có trong file khi bấm “Xuất file rút gọn”."));
        if (pick is null) return;
        if (pick.Count == 0) { _status.Text = "Chưa chọn dòng nào."; return; }
        var pickKeys = pick.ToDictionary(x => x.Key);
        _xkUndo ??= new();
        foreach (var g in r.Groups)
        {
            var k = g.Ngay + "|" + g.Ma;
            if (!pickKeys.TryGetValue(k, out var x)) continue;
            if (!_xkUndo.ContainsKey(k)) _xkUndo[k] = g.Ten;
            g.Ten = x.Moi; _xkRenamed.Add(k);
        }
        XkRender(); _status.Text = $"Đã cập nhật tên hàng {pickKeys.Count:#,0} dòng trong bảng.";
        // 1.521: file Xuất kiểm đã liên kết đổi tên theo (dòng người dùng bỏ chữ x thì không đề nghị)
        var bo = shown.Where(x => !pickKeys.ContainsKey(x.Key)).Select(x => x.Ngay + "|" + DcxEngine.NormMa(x.Ma)).ToHashSet();
        await TenVaoFile((ngay, ma) => bo.Contains(ngay + "|" + ma) ? null : look(ma));
    }

    /// <summary>1.528: đang xem file đã liên kết → đổi tên thẳng trong file (xem trước rồi ghi).</summary>
    private async Task XkTenFile()
    {
        if (!Svc.CanEdit) { await Ui.Message(this, "Tài khoản không có quyền sửa Đối chiếu hàng ngày.", "Cập nhật tên hàng"); return; }
        List<XuatKiem.TenChange>? doi = null;
        if (!await Ui.RunAsync(this, () => Task.Run(() => { Svc.LoadDictionaries(); var look = XkLookup(); doi = Svc.TenKhacKiem((_, ma) => look(ma)); }))) return;
        if (doi!.Count == 0) { await Ui.Message(this, "Không có mã nào cần đổi tên: tên trong file đã đúng, hoặc không tra được tên theo mã (Danh sách mã hàng, Mã hóa sản phẩm).", "Tên hàng đã khớp"); return; }
        await HoiGhiTen(doi, "");
    }

    private void XkUndo()
    {
        if (_xkUndo is null || _xk is null) return;
        foreach (var g in _xk.Groups) if (_xkUndo.TryGetValue(g.Ngay + "|" + g.Ma, out var old)) g.Ten = old;
        _xkUndo = null; _xkRenamed.Clear(); XkRender(); _status.Text = "Đã trả lại tên hàng như trong file gốc.";
    }

    private async Task XkSave()
    {
        var r = XkXem; if (r is null || r.Groups.Count == 0) return;
        var goc = XemLk ? Svc.LinkOf("kho3")?.Name ?? "" : _xkFile;
        var name = Path.GetFileNameWithoutExtension(goc.Length > 0 ? goc : "XuatKiem") + "_rut_gon.xlsx";
        var path = await Ui.SaveFile(this, "Xuất file Xuất kiểm rút gọn", name, "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.RunNen(this, () => XuatKiem.Export(r, path))) { _status.Text = $"Đã xuất {r.Groups.Count:#,0} dòng → {Path.GetFileName(path)}"; Ui.Exported(this, path); }
    }
}
