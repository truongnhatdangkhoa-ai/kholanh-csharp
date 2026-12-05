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
        _grid.RowMarkTip = r => XuatRow(r) ? "Đã xuất" + (_xN >= 0 && _model.Get(r, _xN).Trim().Length > 0 ? " ngày " + _model.Get(r, _xN).Trim() : "") + " — dòng khóa, bấm «Hoàn xuất» để sửa" : null;
    }

    private async void OnHoanXuat(object? sender, RoutedEventArgs e)
    {
        if (_page is null || _model.ReadOnly) return;
        XuatIdx();
        var rows = _grid.SelectedRows.Where(XuatRow).Distinct().ToList();
        if (rows.Count == 0) { await Ui.Message(this, "Chọn (bôi đen) các dòng đã xuất (dòng mờ có biểu tượng hộp mũi tên) rồi bấm «Hoàn xuất».", "Hoàn xuất"); return; }
        var why = await Ui.Prompt(this, $"Hoàn xuất {rows.Count} dòng: xóa Số lượng xuất và Ngày xuất, dòng được mở khóa để sửa.\nNhập lý do (ghi vào nhật ký):", "Hoàn xuất");
        if (why is null) return;
        if (why.Trim().Length == 0) { await Ui.Message(this, "Cần nhập lý do hoàn xuất.", "Hoàn xuất"); return; }
        var detail = string.Join("; ", rows.Take(20).Select(r => $"#{r + 1} {_model.Get(r, EntryRules.VtCol(PageCols))} {_model.Get(r, _xM)} SL xuất {_model.Get(r, _xX)}".Replace("  ", " ")));
        var cells = rows.SelectMany(r => _xN >= 0 ? new[] { (r, _xX, ""), (r, _xN, "") } : new[] { (r, _xX, "") }).ToList();
        _model.SetCells(cells, force: true);
        _grid.Refresh();
        if (!await SaveAsync(quiet: true)) return;
        try { Svc.NoteHoanXuat(_page.Name, rows.Count, why, detail, _page.Id); } catch (BusinessException) { }
        StatusText.Text = $"Đã hoàn xuất {rows.Count} dòng";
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
