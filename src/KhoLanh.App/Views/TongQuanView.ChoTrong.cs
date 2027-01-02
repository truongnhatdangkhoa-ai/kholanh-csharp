using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.SoDo;

namespace KhoLanh.App.Views;

/// <summary>1.541: thẻ «Chỗ trống trong kho» (đề xuất số 6): mỗi kho một ô — chỗ pallet còn trống, tầng trống, tầng vượt mức;
/// «Chi tiết theo khu» mở bảng từng khu. Số theo Sơ đồ kho (mỗi tầng chứa tối đa số khoang pallet). Chỉ hiện cho tài khoản xem được Sơ đồ kho.</summary>
public sealed partial class TongQuanView
{
    private readonly StackPanel _cho = new() { IsVisible = false };
    private ChoTrong.KetQua? _choKq;
    private string _choNgay = "";

    /// <summary>Chạy trong luồng nền của <see cref="LoadAsync"/>: đọc lại sơ đồ (không có quyền / chưa có dữ liệu → ẩn thẻ).</summary>
    private void LoadCho()
    {
        var so = App.Services.SoDo;
        if (!so.CanView) { _choKq = null; return; }
        try { so.Load(); _choKq = ChoTrong.Tinh(so.B); _choNgay = so.DataDate; }
        catch { _choKq = null; }
    }

    private void PaintCho()
    {
        _cho.Children.Clear();
        var kq = _choKq;
        _cho.IsVisible = kq is { Co: true } && kq.Tong.SucChua > 0;
        if (!_cho.IsVisible || kq is null) return;
        var nav = MainWindow.Of(this);
        var body = new StackPanel { Spacing = 8 };
        var hd = new DockPanel();
        var chiTiet = Btn("Chi tiết theo khu", async () => await ChoTrongDialog(), "Bảng từng khu: tầng trống, tầng đầy, tầng vượt mức, chỗ pallet còn trống", fs: 12);
        DockPanel.SetDock(chiTiet, Dock.Right); hd.Children.Add(chiTiet);
        var t = kq.Tong;
        var tt = new StackPanel { Spacing = 1 };
        tt.Children.Add(new TextBlock { Text = "CHỖ TRỐNG TRONG KHO", FontSize = 11, FontWeight = FontWeight.SemiBold, Foreground = Muted });
        tt.Children.Add(new TextBlock
        {
            Text = $"Còn {t.ChoCon:#,0} chỗ pallet trên {t.SucChua:#,0} · {t.TangTrong:#,0} tầng trống" + (t.TangVuot > 0 ? $" · {t.TangVuot:#,0} tầng vượt mức" : "") + (_choNgay.Length > 0 ? $" · theo sơ đồ ngày {_choNgay}" : ""),
            FontSize = 12, Foreground = Muted, TextWrapping = TextWrapping.Wrap,
        });
        hd.Children.Add(tt);
        body.Children.Add(hd);
        var row = new UniformGrid { Rows = 1, Columns = kq.Kho.Count };
        foreach (var k in kq.Kho)
        {
            var o = new StackPanel { Spacing = 3 };
            var top = new DockPanel();
            var pct = Pill(k.PhanTram + "% đã dùng", k.PhanTram >= 95 ? "#FDE8E8" : k.PhanTram >= 80 ? "#FFF4CC" : "#E6F4EA", k.PhanTram >= 95 ? "#B42318" : k.PhanTram >= 80 ? "#8A5A00" : "#1E7B34", 10.5);
            DockPanel.SetDock(pct, Dock.Right); top.Children.Add(pct);
            top.Children.Add(new TextBlock { Text = k.Ten, FontSize = 12.5, FontWeight = FontWeight.SemiBold, Foreground = Dark, VerticalAlignment = VerticalAlignment.Center });
            o.Children.Add(top);
            var n = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4 };
            n.Children.Add(new TextBlock { Text = k.ChoCon.ToString("#,0"), FontSize = 20, FontWeight = FontWeight.SemiBold, Foreground = Dark });
            n.Children.Add(new TextBlock { Text = "chỗ pallet trống", FontSize = 12, Foreground = Muted, VerticalAlignment = VerticalAlignment.Bottom, Margin = new Thickness(0, 0, 0, 4) });
            o.Children.Add(n);
            var bar = new Grid { ColumnDefinitions = new ColumnDefinitions($"{Math.Max(1, k.PhanTram)}*,{Math.Max(1, 100 - k.PhanTram)}*"), Height = 6 };
            bar.Children.Add(new Border { Background = B(k.PhanTram >= 95 ? "#D92D20" : "#1F6FD6"), CornerRadius = new CornerRadius(3, 0, 0, 3) });
            var b2 = new Border { Background = B("#DCE6F2"), CornerRadius = new CornerRadius(0, 3, 3, 0) }; Grid.SetColumn(b2, 1); bar.Children.Add(b2);
            o.Children.Add(bar);
            var sub = new WrapPanel { ItemSpacing = 10 };
            sub.Children.Add(new TextBlock { Text = $"{k.TangTrong} tầng trống", FontSize = 11.5, Foreground = Muted });
            if (k.TangDay > 0) sub.Children.Add(new TextBlock { Text = $"{k.TangDay} tầng đầy", FontSize = 11.5, Foreground = Muted });
            if (k.TangVuot > 0) sub.Children.Add(new TextBlock { Text = $"{k.TangVuot} tầng vượt mức", FontSize = 11.5, FontWeight = FontWeight.SemiBold, Foreground = B("#B42318") });
            o.Children.Add(sub);
            var cell = new Border { Padding = new Thickness(10, 6), Margin = new Thickness(0, 0, 8, 0), CornerRadius = new CornerRadius(6), BorderBrush = Line_, BorderThickness = new Thickness(1), Child = o, Cursor = new Avalonia.Input.Cursor(Avalonia.Input.StandardCursorType.Hand) };
            ToolTip.SetTip(cell, "Mở Sơ đồ kho");
            cell.PointerPressed += (_, _) => nav?.Navigate("m8");
            row.Children.Add(cell);
        }
        body.Children.Add(row);
        _cho.Children.Add(new Border { Background = AppTheme.Card, BorderBrush = Line_, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(8), Padding = new Thickness(14, 9), Child = body });
    }

    private async Task ChoTrongDialog()
    {
        if (_choKq is not { } kq) return;
        var gm = new KhoLanh.Core.Grid.GridModel { ReadOnly = true };
        var rows = new List<string[]>();
        foreach (var k in kq.Kho)
        {
            foreach (var d in kq.Khu.Where(x => x.Kho == k.Kho)) rows.Add(Cells(d, d.Ten));
            rows.Add(Cells(k, "Cộng " + k.Ten));
        }
        if (kq.Kho.Count > 1) rows.Add(Cells(kq.Tong, "Cộng tất cả"));
        static string[] Cells(ChoTrong.Dong d, string ten) => new[] { ten, d.Tang.ToString("#,0"), d.TangTrong.ToString("#,0"), d.TangDay.ToString("#,0"), d.TangVuot.ToString("#,0"), d.SucChua.ToString("#,0"), d.DaDung.ToString("#,0"), d.ChoCon.ToString("#,0"), d.PhanTram + "%" };
        gm.Load(new[]
        {
            new KhoLanh.Core.Grid.GridColumn("ten", "Kho / khu", 150), new("t", "Số tầng", 72, "number"), new("tr", "Tầng trống", 86, "number"), new("day", "Tầng đầy", 78, "number"),
            new("vu", "Tầng vượt mức", 108, "number"), new("sc", "Sức chứa (pallet)", 122, "number"), new("dd", "Đang dùng", 86, "number"), new("con", "Chỗ còn trống", 104, "number"), new("pt", "% đã dùng", 82, "number"),
        }, rows);
        var grid = new KhoLanh.App.Controls.SheetGrid(gm) { SpareRows = 0, Height = Math.Min(460, 30 + rows.Count * 26) };
        grid.CellStyle = (r, _) => r < rows.Count && rows[r][0].StartsWith("Cộng", StringComparison.Ordinal) ? 1 : 0;
        var close = new Button { Content = "Đóng", IsCancel = true, IsDefault = true };
        var go = new Button { Content = "Mở Sơ đồ kho", Classes = { "primary" } };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new TextBlock { Text = "Mỗi tầng chứa tối đa bằng số khoang pallet; mỗi nhóm hàng (cùng loại, cùng size) trong một vị trí là 1 pallet. Tầng vượt mức = số pallet nhiều hơn số khoang, nên kiểm lại trên Sơ đồ kho. Hàng chưa nhập vị trí (khu Z) không tính.", TextWrapping = TextWrapping.Wrap, FontSize = 12.5 });
        body.Children.Add(new Border { BorderBrush = Line_, BorderThickness = new Thickness(1), Child = grid });
        body.Children.Add(Ui.Buttons(close, go));
        var w = Ui.Dialog("Chỗ trống theo khu" + (_choNgay.Length > 0 ? " · sơ đồ ngày " + _choNgay : ""), body, 1180);
        var open = false;
        close.Click += (_, _) => w.Close();
        go.Click += (_, _) => { open = true; w.Close(); };
        await Ui.Show(this, w);
        if (open) MainWindow.Of(this)?.Navigate("m8");
    }
}
