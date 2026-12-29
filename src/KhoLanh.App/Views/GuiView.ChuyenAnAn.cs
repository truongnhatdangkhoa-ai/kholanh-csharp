using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using KhoLanh.App.Controls;
using KhoLanh.Core.ChungTu;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using static KhoLanh.Core.ViTri.ViTriService;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.198: tab "Chuyển sang An An" — chọn phiếu xuất kho gửi → xem trước (mã 19 → 21, đặc tính, hợp đồng NGK; sửa được trên bảng) →
/// tạo phiếu NHẬP Tồn kho An An, cộng thẳng vào tồn, chờ đối soát. Dùng tạm khi phần mềm chưa cập nhật kịp để gửi báo cáo.
/// </summary>
public sealed partial class GuiView
{
    private readonly GridModel _naSl = new() { ReadOnly = true }, _naPv = new(), _naHs = new() { ReadOnly = true };
    private SheetGrid _naSlG = null!, _naPvG = null!, _naHsG = null!;
    private readonly TextBox _naHd = new() { Text = AnAnService.HopDongMacDinh, Width = 90, FontSize = 12.5 };
    private readonly TextBlock _naInfo = new() { FontSize = 12.5, TextWrapping = Avalonia.Media.TextWrapping.Wrap, Margin = new Thickness(0, 4, 0, 4) };
    private List<GuiStore.Slip> _naList = new(); private List<GuiNhapAnAn.Item> _naItems = new(); private List<int> _naMap = new();
    private GridColumn[] _naSlC = null!, _naPvC = null!, _naHsC = null!;
    private bool _naBusy; private List<AnAnService.NhapRow> _naPrev = new();
    private string[] _naSlipIds = Array.Empty<string>();

    private Control BuildNa()
    {
        GridColumn C(string k, string h, double w, string t = "text", bool ro = true) => new(k, h, w, t) { ReadOnly = ro };
        _naSlC = new[] { C("ma", "Phiếu", 110), C("ngay", "Ngày lập", 100), C("n", "Số dòng", 70, "number"), C("tt", "Trạng thái", 230) }; _naSl.Load(_naSlC, new List<string[]>());
        _naPvC = new[] { C("ph", "Phiếu", 80), C("gui", "Mã kho gửi", 190), C("ma", "Mã An An (21 ký tự)", 220, "text", false), C("dt", "Đặc tính", 110, "text", false), C("hd", "Hợp đồng", 90, "text", false), C("sl", "SL nhập", 80, "number"), C("tt", "Tình trạng", 300) }; _naPv.Load(_naPvC, new List<string[]>());
        _naHsC = new[] { C("id", "Phiếu An An", 100), C("ngay", "Ngày", 100), C("n", "Số dòng", 70, "number"), C("gui", "Từ phiếu kho gửi", 200), C("tt", "Tình trạng", 200) }; _naHs.Load(_naHsC, new List<string[]>());
        _naSlG = new SheetGrid(_naSl) { SpareRows = 0, RowChecks = true, Height = 170, Filterable = false, ShowTotals = false };
        _naPvG = new SheetGrid(_naPv) { SpareRows = 0, RowChecks = false, Height = 240, LargeTitle = "Chuyển sang An An", Filterable = false };
        _naHsG = new SheetGrid(_naHs) { SpareRows = 0, Height = 130, Filterable = false, ShowTotals = false };
        _naPvG.CellBackground = (r, c) => r < _naMap.Count ? NaBg(r) : null;
        _naSlG.ChecksChanged += () => { if (!_naBusy) NaBuild(); };
        _naPv.Changed += () => { if (!_naBusy) NaRefresh(fromGrid: true); };

        var bar = Bar();
        bar.Children.Add(Label("Hợp đồng mặc định:"));
        bar.Children.Add(_naHd);
        bar.Children.Add(Btn("↻ Dựng lại bảng xem trước", () => NaBuild(), tip: "Dựng lại từ các phiếu đã tích, bỏ mọi chỉnh tay trên bảng xem trước."));
        if (App.Services.AnAn.CanEdit)
            bar.Children.Add(Btn("Tạo phiếu nhập An An", async () => await NaCreate(), primary: true, tip: "Cộng thẳng vào Tồn cuối của Tồn kho An An, tạo phiếu nhập chờ đối soát.").Viec("m1.phieu"));
        var hbar = Bar();
        if (App.Services.AnAn.CanEdit)
        {
            hbar.Children.Add(Btn("✓ Đã đối soát", async () => await NaReviewed(), tip: "Bỏ cờ chờ đối soát của phiếu nhập đang chọn."));
            hbar.Children.Add(Btn("Hoàn tác nhập", async () => await NaUndo(), danger: true, tip: "Trừ lại số đã cộng (dòng An An mới thêm vẫn còn, tồn 0).").Viec("m1.phieu"));
        }
        var top = new StackPanel { Margin = new Thickness(0, 0, 0, 4), Children =
        {
            Muted("Dùng tạm để gửi báo cáo khi phần mềm chưa cập nhật kịp. Chọn phiếu xuất kho gửi → kiểm bảng xem trước (sửa được mã / đặc tính / hợp đồng; dòng vàng = mã tự đoán, dòng đỏ = chưa chuyển được) → Tạo phiếu nhập An An."),
            bar, Framed(_naSlG), _naInfo,
        } };
        var bottom = new StackPanel { Children = { Label("Phiếu nhập An An đã tạo từ kho gửi", true), hbar, Framed(_naHsG) } };
        var p = new DockPanel();
        DockPanel.SetDock(top, Dock.Top); DockPanel.SetDock(bottom, Dock.Bottom);
        p.Children.Add(top); p.Children.Add(bottom); p.Children.Add(Framed(_naPvG));
        return new ScrollViewer { Content = p, HorizontalScrollBarVisibility = Avalonia.Controls.Primitives.ScrollBarVisibility.Disabled };
    }

    private Avalonia.Media.IBrush? NaBg(int r)
    {
        var s = _naMap[r]; if (s < 0 || s >= _naItems.Count) return null;
        var pv = _naPrev.FirstOrDefault(x => ReferenceEquals(x.Src, _naLines.ElementAtOrDefault(r)));
        var it = _naItems[s];
        if (pv is { Ok: false } || (pv is null && it.Why.Length > 0)) return AppTheme.Brush("#FDE8E6");
        if (it.Line.Guess && NaEdited(r, it) == false) return AppTheme.Brush("#FFF2D6");
        return null;
    }
    private bool NaEdited(int r, GuiNhapAnAn.Item it) => !string.Equals(_naPv.Get(r, 2), it.Line.Ma, StringComparison.Ordinal);
    private List<AnAnService.NhapLine> _naLines = new();

    private void RenderNa()
    {
        var an = App.Services.AnAn; try { if (!an.Loaded) an.Load(); } catch { }
        _naBusy = true;
        try
        {
            _naList = Svc.Slips.Where(Svc.IsActive).OrderByDescending(s => s.NgayTao).ToList();
            _naSl.Load(_naSlC, _naList.Select(s =>
            {
                var done = an.NhapOfGui(s.Id);
                return new[] { s.MaPhieu, Dmy(s.NgayTao.Length >= 10 ? s.NgayTao[..10] : s.NgayTao), s.Items.Count.ToString(), done.Length > 0 ? "✔ Đã chuyển → " + done : "Chưa chuyển" };
            }));
            _naSlG.Refresh();
            var h = an.Slips.Where(AnAnService.IsNhapSlip).ToList();
            _naHs.Load(_naHsC, h.Select(s => new[] { AnAnService.SlipId(s), Dmy((AnAnStore.S(s["createdAt"]) is { Length: >= 10 } d ? d[..10] : "")), AnAnService.SlipLines(s).Count.ToString(),
                string.Join(", ", AnAnService.GuiSlipsOf(s)), !AnAnService.SlipDeducted(s) ? "Đã hoàn tác" : AnAnService.NeedsReview(s) ? "⚠ Chờ đối soát" : "Đã đối soát" }));
            _naHsG.Refresh();
            _naHsIds = h.Select(AnAnService.SlipId).ToList();
        }
        finally { _naBusy = false; }
        NaBuild();
    }
    private List<string> _naHsIds = new();

    private void NaBuild()
    {
        var an = App.Services.AnAn;
        var chosen = _naSlG.CheckedRows.Where(i => i < _naList.Count).Select(i => _naList[i]).ToList();
        _naSlipIds = chosen.Select(s => s.Id).ToArray();
        var hd = _naHd.Text?.Trim() is { Length: > 0 } t ? t : AnAnService.HopDongMacDinh;
        _naItems = chosen.Count == 0 ? new() : GuiNhapAnAn.Build(chosen, D, App.Services.KiemKe.GuiMap, hd);
        _naBusy = true;
        try
        {
            _naPv.Load(_naPvC, _naItems.Select(it => new[] { chosen.FirstOrDefault(x => x.Id == it.GuiSlip)?.MaPhieu ?? it.GuiSlip, it.MaGui, it.Line.Ma, it.Line.Dt, it.Line.Hd, Raw(it.Line.Qty), "" }));
        }
        finally { _naBusy = false; }
        NaRefresh(fromGrid: false);
    }

    private void NaRefresh(bool fromGrid)
    {
        var an = App.Services.AnAn;
        _naMap = new(); _naLines = new();
        for (var i = 0; i < _naItems.Count; i++)
        {
            var it = _naItems[i];
            var perm = it.Line.Qty <= 0;   // dòng xuất theo kg / SL 0 — không chuyển được
            if (perm) { _naMap.Add(i); continue; }
            _naMap.Add(i);
            _naLines.Add(new AnAnService.NhapLine(_naPv.Get(i, 2), _naPv.Get(i, 3), _naPv.Get(i, 4), it.Line.Qty, "", it.Line.Size));
        }
        _naPrev = new();
        try { _naPrev = an.Loaded && an.D.Rows.Count > 0 ? an.PreviewNhap(_naLines) : new(); } catch (Exception ex) { _naInfo.Text = Ui.Describe(ex); }
        var texts = new List<(int Row, string Text)>(); var k = 0; var ok = 0; var neu = 0; var guess = 0; var bad = 0;
        for (var i = 0; i < _naItems.Count; i++)
        {
            var it = _naItems[i]; string tt;
            if (it.Line.Qty <= 0) { tt = it.Why; bad++; }
            else
            {
                var pv = k < _naPrev.Count ? _naPrev[k] : null; k++;
                tt = pv is null ? "—" : pv.Status switch
                {
                    "co-dong" => $"Cộng vào dòng có sẵn ({Raw(pv.Ton)} → {Raw(pv.Sau)})",
                    "them-moi" => "Thêm dòng mới (tên lấy từ danh mục mã hàng)",
                    "thieu-ma" => "Mã chưa đủ 21 ký tự — gõ mã ở cột Mã An An",
                    _ => "Thiếu đặc tính — gõ ở cột Đặc tính",
                };
                if (pv is { Ok: true }) { ok++; if (pv.Status == "them-moi") neu++; if (it.Line.Guess && !NaEdited(i, it)) { guess++; tt += " · TỰ ĐOÁN mã " + it.Rule; } }
                else bad++;
            }
            texts.Add((i, tt));
        }
        _naBusy = true;
        try { _naPv.SetCells(texts.Select(x => (x.Row, 6, x.Text)), force: true); } finally { _naBusy = false; }
        _naPvG.Refresh();
        _naInfo.Text = _naItems.Count == 0 ? "Tích phiếu xuất kho gửi cần chuyển." : $"{_naSlipIds.Length} phiếu · {_naItems.Count} dòng: {ok} sẽ nhập ({neu} dòng An An mới" + (guess > 0 ? $", {guess} mã tự đoán — hãy kiểm" : "") + ")" + (bad > 0 ? $", {bad} chưa chuyển được (đỏ)" : "") + ".";
    }

    private async Task NaCreate()
    {
        var an = App.Services.AnAn;
        if (!an.Loaded) an.Load();
        if (an.D.Rows.Count == 0) { await Ui.Message(this, "Tồn kho An An chưa có dữ liệu Load Data — nạp file An An trước."); return; }
        NaRefresh(fromGrid: true);
        if (!_naPrev.Any(r => r.Ok)) { await Ui.Message(this, "Không có dòng nào chuyển được."); return; }
        var again = _naSlipIds.Where(id => an.NhapOfGui(id).Length > 0).ToList();
        if (again.Count > 0 && !await Ui.Confirm(this, $"{again.Count} phiếu kho gửi ĐÃ chuyển sang An An trước đó. Chuyển nữa sẽ cộng TRÙNG. Vẫn chuyển?", "Chuyển trùng?", "Vẫn chuyển")) return;
        var ok = _naPrev.Count(r => r.Ok); var bad = _naPrev.Count - ok;
        if (!await Ui.Confirm(this, $"Cộng {ok} nhóm mã vào Tồn kho An An" + (bad > 0 ? $" ({bad} dòng chưa chuyển được sẽ bỏ qua)" : "") + "?\n\nTạo phiếu nhập An An ngày hôm nay, cộng thẳng vào Tồn cuối, đánh dấu chờ đối soát. Muốn quay lại: Hoàn tác nhập.", "Chuyển sang An An", "Chuyển")) return;
        try
        {
            var nameOf = NaNameOf();
            var r = await Task.Run(() => an.NhapGui(_naLines, _naSlipIds, nameOf));
            if (r.Slip is null) { await Ui.Message(this, "Không có dòng nào chuyển được."); return; }
            _status.Text = $"Đã nhập An An: phiếu {AnAnService.SlipId(r.Slip)} ({r.Done} nhóm mã)";
            RenderNa();
            await Ui.Message(this, $"Đã tạo phiếu nhập {AnAnService.SlipId(r.Slip)} và cộng {r.Done} nhóm mã vào Tồn kho An An." + (r.Skipped > 0 ? $"\n{r.Skipped} dòng chưa chuyển được." : "") + "\n\nPhiếu đang CHỜ ĐỐI SOÁT — kiểm số liệu ở Tồn kho An An rồi bấm “Đã đối soát”.");
        }
        catch (Exception ex) { await Ui.Message(this, ex is BusinessException ? ex.Message : Ui.Describe(ex), "Không chuyển được"); }
    }

    private string? NaPickHs() { var r = _naHsG.Row; return r >= 0 && r < _naHsIds.Count ? _naHsIds[r] : null; }

    private async Task NaReviewed()
    {
        if (NaPickHs() is not { } id) { await Ui.Message(this, "Chọn 1 phiếu ở bảng dưới."); return; }
        try { App.Services.AnAn.MarkReviewed(id); RenderNa(); } catch (Exception ex) { await Ui.Message(this, Ui.Describe(ex)); }
    }

    private async Task NaUndo()
    {
        if (NaPickHs() is not { } id) { await Ui.Message(this, "Chọn 1 phiếu ở bảng dưới."); return; }
        if (!await Ui.Confirm(this, $"Hoàn tác nhập {id}? Số đã cộng sẽ bị trừ lại (dòng An An mới thêm vẫn còn với tồn 0).", "Hoàn tác nhập", "Hoàn tác")) return;
        try { App.Services.AnAn.UndoSlip(id); RenderNa(); } catch (Exception ex) { await Ui.Message(this, Ui.Describe(ex)); }
    }

    /// <summary>Tên hàng theo mã 21 cho dòng An An mới: Danh sách mã hàng → ghép từ Mã hóa sản phẩm (như Đối chiếu hàng ngày › cập nhật tên).</summary>
    private static Func<string, string?> NaNameOf()
    {
        var dc = App.Services.DoiChieu; var th = App.Services.TongHop;
        Dictionary<int, Dictionary<string, string>> seg = new();
        try
        {
            dc.LoadDictionaries(); th.Load();
            seg = th.SegmentData.ToDictionary(p => p.Key, p => p.Value.GroupBy(e => e.Code.Trim().ToUpperInvariant()).ToDictionary(g => g.Key, g => g.First().Name));
        }
        catch { }
        string? Name(int s, string code) => seg.TryGetValue(s, out var d) && d.TryGetValue(code.ToUpperInvariant(), out var n) ? n : null;
        return ma =>
        {
            if (dc.CodeList.TryGetValue(DcxEngine.NormMa(ma), out var l) && l.Ten.Trim().Length > 0) return l.Ten.Trim();
            var c = ChungTuService.Compose(ma, Name);
            return c.Ok ? c.Ten : null;
        };
    }
}
