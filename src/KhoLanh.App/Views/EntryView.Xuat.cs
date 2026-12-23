using Avalonia.Interactivity;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>1.327: dòng đã xuất (Mã hàng + Số lượng xuất &gt; 0) bị khóa + làm mờ; «Hoàn xuất» (có lý do, ghi nhật ký) để mở khóa.</summary>
public partial class EntryView
{
    private int _xX = -2, _xM = -2, _xN = -2;
    private static readonly IBrush XuatFg = AppTheme.Brush("#9AA5B1"), XuatBg = AppTheme.Brush("#F1F3F6");

    private void XuatIdx()
    {
        if (_xX != -2) return;
        var cols = PageCols;
        _xX = EntryRules.XuatQtyCol(cols); _xM = XuatKk.MaCol(cols); _xN = XuatKk.NgayCol(cols);
    }

    /// <summary>Dòng <paramref name="r"/> (chỉ số dòng dữ liệu) đã xuất?</summary>
    internal bool XuatRow(int r)
    {
        XuatIdx();
        return _xX >= 0 && _xM >= 0 && r >= 0 && r < _model.RowCount && _model.Get(r, _xM).Trim().Length > 0 && XuatKk.Positive(_model.Get(r, _xX));
    }

    private void InitXuat()
    {
        _model.RowFrozen = XuatRow;
        _model.FrozenExemptCol = c => c >= 0 && c == XuatKk.NhapCol(PageCols);   // 1.366: Ngày nhập vẫn sửa được ở dòng đã xuất
        _grid.RowMarkTip = r => XuatRow(r) ? "Đã xuất" + (_xN >= 0 && _model.Get(r, _xN).Trim().Length > 0 ? " ngày " + _model.Get(r, _xN).Trim() : "") + " — dòng khóa, bấm «Hoàn xuất» để sửa" : null;
    }

    private async void OnHoanXuat(object? sender, RoutedEventArgs e)
    {
        if (_page is null || _model.ReadOnly) return;
        XuatIdx();
        var rows = _grid.PickedRows.Where(XuatRow).Distinct().ToList();
        if (rows.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) các dòng đã xuất (dòng mờ có biểu tượng hộp mũi tên) rồi bấm «Hoàn xuất».", "Hoàn xuất"); return; }
        var why = await Ui.Prompt(this, $"Hoàn xuất {rows.Count} dòng: xóa Số lượng xuất và Ngày xuất, dòng được mở khóa để sửa.\nNhập lý do (ghi vào nhật ký):", "Hoàn xuất");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do hoàn xuất.", "Hoàn xuất"); return; }
        var detail = string.Join("; ", rows.Take(20).Select(r => $"#{r + 1} {_model.Get(r, EntryRules.VtCol(PageCols))} {_model.Get(r, _xM)} SL xuất {_model.Get(r, _xX)}".Replace("  ", " ")));
        var vtc = EntryRules.VtCol(PageCols);
        var uu = vtc < 0 ? new List<(string PageId, string Vt, string Ma, string Ngay)>() : rows.Select(r => (_page.Id, _model.Get(r, vtc), _model.Get(r, _xM), _xN >= 0 ? _model.Get(r, _xN) : "")).ToList();   // 1.349: hoàn đúng ngày xuất của dòng
        var cells = rows.SelectMany(r => _xN >= 0 ? new[] { (r, _xX, ""), (r, _xN, "") } : new[] { (r, _xX, "") }).ToList();
        var pc = PageCols; var cc = ColorCol;
        foreach (var r in rows)   // 1.484 (Gia công): LSX do bước xuất điền → trả về như trước khi xuất
            if (Svc.LsxSauHoan(pc, Enumerable.Range(0, pc.Count).Select(c => _model.Get(r, c)).ToList(), cc >= 0 ? _model.Get(r, cc) : "") is { } h)
            { cells.Add((r, h.Col, h.Lsx)); if (cc >= 0) cells.Add((r, cc, h.Bg)); }
        _model.SetCells(cells, force: true);
        _grid.Refresh();
        if (!await SaveAsync(quiet: true)) return;
        try { Svc.NoteHoanXuat(_page.Name, rows.Count, why, detail, _page.Id, uu); } catch (BusinessException) { }
        StatusText.Text = $"Đã hoàn xuất {rows.Count} dòng";
    }

    private int ScIdx() => PageCols.FindIndex(c => KhoLanh.Core.Grid.GridFilter.Fold(c.Header).Trim() == "so luong");

    /// <summary>1.349: «Tách phần còn lại» — dòng đã xuất một phần từ trước (Số lượng &gt; SL xuất &gt; 0): giữ phần đã xuất, thêm dòng còn lại ngay dưới.</summary>
    private async void OnTachConLai(object? sender, RoutedEventArgs e)
    {
        if (_page is null || _model.ReadOnly) return;
        XuatIdx(); var sc = ScIdx();
        double N(int r, int c) => double.TryParse(_model.Get(r, c).Replace(",", "").Trim(), System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var v) ? v : 0;
        var rows = sc < 0 ? new List<int>() : _grid.PickedRows.Where(r => XuatRow(r) && N(r, sc) - N(r, _xX) > 1e-9).Distinct().ToList();
        if (rows.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) dòng đã xuất MỘT PHẦN (dòng mờ còn «Số lượng» lớn hơn «Số lượng xuất») rồi bấm «Tách phần còn lại».", "Tách phần còn lại"); return; }
        if (!await SaveAsync(quiet: true)) return;
        var res = Svc.TachConLai(rows.Select(r => (_page.Id, r)));
        ReopenCurrent();
        StatusText.Text = $"Đã tách {res.Rows} dòng" + (res.Skipped.Count > 0 ? $" ({res.Skipped.Count} dòng bỏ qua)" : "");
    }

    /// <summary>1.349: «Gộp lại» — dòng còn lại (chưa xuất) gộp vào dòng đã xuất ngay trên nó.</summary>
    private async void OnGopTach(object? sender, RoutedEventArgs e)
    {
        if (_page is null || _model.ReadOnly) return;
        XuatIdx();
        var rows = _grid.PickedRows.Where(r => r > 0 && !XuatRow(r) && XuatRow(r - 1)).Distinct().ToList();
        if (rows.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) dòng «còn lại» (chưa xuất) nằm ngay dưới dòng đã xuất cùng Vị trí + Mã hàng rồi bấm «Gộp lại».", "Gộp lại"); return; }
        if (!await Ui.Confirm(this, $"Gộp {rows.Count} dòng còn lại vào dòng đã xuất ngay trên? Dòng đã xuất lấy lại tổng Số lượng (vẫn giữ SL xuất, ngày xuất).", "Gộp lại")) return;
        if (!await SaveAsync(quiet: true)) return;
        var res = Svc.GopTach(rows.Select(r => (_page.Id, r)));
        ReopenCurrent();
        StatusText.Text = $"Đã gộp {res.Rows} dòng" + (res.Skipped.Count > 0 ? $" — {string.Join("; ", res.Skipped.Take(2))}" : "");
    }

    /// <summary>Câu cảnh báo thêm khi xóa trang còn dòng đã xuất ("" = không có).</summary>
    private async Task<string> XuatWarnAsync(IEnumerable<string> pageIds)
    {
        try
        {
            var c = await Task.Run(() => Svc.XuatCounts(pageIds));
            var n = c.Values.Sum();
            return n == 0 ? "" : $"\n\n⚠ Có {n} dòng ĐÃ XUẤT (đang khóa) trong {c.Count} trang này. Xóa trang là mất cả bằng chứng xuất — nên «Hoàn xuất» hoặc xuất Excel trước.";
        }
        catch { return ""; }
    }
}
