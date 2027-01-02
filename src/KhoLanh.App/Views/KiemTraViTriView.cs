using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.KiemTraViTri;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.438 (người dùng duyệt mẫu gọn «Kiểm tra vị trí»): TỒN KHO › Kiểm tra vị trí — so vị trí kiểm kê thực tế với vị trí trên phần mềm kho
/// (Tồn theo vị trí) và tự liệt kê dòng sai vị trí để người dùng chuyển trên phần mềm kho. App không chuyển gì.
/// 2 bảng: Sai vị trí · Lệch số lượng, cần đếm lại. Lọc kho + tìm, Xuất Excel theo đúng lọc.
/// </summary>
public sealed class KiemTraViTriView : UserControl, IPage
{
    public string Title => "Kiểm tra vị trí";
    public string Subtitle => "Vị trí kiểm kê thực tế so với vị trí trên phần mềm kho, từng ô, chỉ ở các dãy đã đếm (đổi khoang cùng tầng mà đúng số kiện thì không tính sai). Chuyển trên phần mềm kho theo danh sách này.";

    private static readonly IBrush Line = AppTheme.Brush("#D0D7E2");
    private readonly KiemTraViTriService _s = App.Services.KiemTraViTri;
    private readonly GridModel _mSai = new() { ReadOnly = true }, _mLech = new() { ReadOnly = true };
    private readonly SheetGrid _gSai, _gLech;
    private readonly TextBlock _dot = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center };
    private readonly ComboBox _kho = new() { MinWidth = 110 };
    private readonly TextBox _tim = new() { PlaceholderText = "Tìm mã, vị trí…", MinWidth = 200 };
    private readonly TextBlock _sum = new() { FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 2, 0, 6) };
    private readonly TextBlock _hSai = Head(), _hLech = Head();
    private bool _loading;

    public KiemTraViTriView()
    {
        _gSai = new SheetGrid(_mSai) { SpareRows = 0, MinRows = 5, ShowTotals = false };
        _gLech = new SheetGrid(_mLech) { SpareRows = 0, MinRows = 4, ShowTotals = false };
        var bar = new ToolRow { Margin = new Thickness(0, 0, 0, 4) };
        bar.Children.Add(ToolRow.Pin(new TextBlock { Text = "Đợt kiểm kê", VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } }));
        bar.Children.Add(ToolRow.Pin(_dot));
        bar.Children.Add(ToolRow.Pin(new TextBlock { Text = "Kho", VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" }, Margin = new Thickness(8, 0, 0, 0) }));
        bar.Children.Add(ToolRow.Pin(_kho));
        bar.Children.Add(ToolRow.Pin(_tim));
        bar.Children.Add(ToolRow.Gap());
        if (_s.CanExport)
        {
            var x = new Button { Content = "Xuất Excel", Classes = { "primary" } };
            x.Click += async (_, _) => await Xuat();
            bar.Children.Add(ToolRow.Right(x));
        }
        ToolTip.SetTip(_dot, "Mọi trang kiểm kê (như Kiểm kê › Đối chiếu), số còn lại tính đến hôm nay. Chỉ so các dãy đã có dòng kiểm kê.");
        _kho.SelectionChanged += (_, _) => { if (!_loading) Render(); };
        _tim.TextChanged += (_, _) => { if (!_loading) Render(); };

        var body = new Grid { RowDefinitions = new RowDefinitions("Auto,3*,Auto,2*") };
        body.Children.Add(_hSai);
        var b1 = Box(_gSai); Grid.SetRow(b1, 1); body.Children.Add(b1);
        _hLech.Margin = new Thickness(0, 10, 0, 4); Grid.SetRow(_hLech, 2); body.Children.Add(_hLech);
        var b2 = Box(_gLech); Grid.SetRow(b2, 3); body.Children.Add(b2);

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(_sum, Dock.Top);
        root.Children.Add(bar); root.Children.Add(_sum); root.Children.Add(body);
        Content = root;
        Render();
        _ = LoadAsync();
    }

    private static TextBlock Head() => new() { FontSize = 15, FontWeight = FontWeight.Bold, Margin = new Thickness(0, 0, 0, 4) };
    private static Border Box(Control c) => new() { BorderBrush = Line, BorderThickness = new Thickness(1), Child = c, MinHeight = 140 };

    private async Task LoadAsync()
    {
        Msg("Đang so vị trí…");
        try { await Task.Run(_s.Load); }
        catch (Exception e) { Msg("Không đọc được dữ liệu: " + (e is BusinessException ? e.Message : Ui.Describe(e)), "#B42318"); return; }
        _loading = true;
        var cur = _kho.SelectedItem as string;
        var khos = new List<string> { "Tất cả" }; khos.AddRange(_s.R.Khos);
        _kho.ItemsSource = khos; _kho.SelectedIndex = Math.Max(0, cur is null ? 0 : khos.IndexOf(cur));
        _loading = false;
        _dot.Text = _s.DotText;
        Render();
    }

    private InlineCollection Msg(string text, string? color = null)
    {
        var inl = _sum.Inlines ??= new InlineCollection(); inl.Clear();
        if (text.Length > 0) inl.Add(new Run(text) { Foreground = color is null ? null : AppTheme.Brush(color) });
        return inl;
    }

    private string Kho => _kho.SelectedIndex > 0 ? _kho.SelectedItem as string ?? "" : "";
    private string Q => (_tim.Text ?? "").Trim();

    private static string N(double n) => n.ToString("#,0.##");
    private static string Signed(double n) => (n > 0 ? "+" : n < 0 ? "−" : "") + Math.Abs(n).ToString("#,0.##");

    private void Render()
    {
        var r = _s.R; string kho = Kho, q = Q;
        var sai = r.SaiViTri.Where(x => KiemTraViTriCore.Pass(x, kho, q)).ToList();
        var lech = r.LechSl.Where(x => KiemTraViTriCore.Pass(x, kho, q)).ToList();
        _hSai.Text = $"Sai vị trí ({sai.Count:#,0})";
        _hLech.Text = $"Lệch số lượng, cần đếm lại ({lech.Count:#,0})";
        _mSai.Load(new[]
        {
            new GridColumn("ma", "Mã hàng", 190), new GridColumn("ten", "Tên hàng", 230), new GridColumn("lo", "Lô", 100), new GridColumn("nn", "Ngày nhập", 85, "date"),
            new GridColumn("tu", "Vị trí trên phần mềm", 150), new GridColumn("den", "Vị trí thực tế", 140), new GridColumn("k", "Số kiện", 80, "number"),
            new GridColumn("gc", "Ghi chú", 330),
        }, sai.Select(x => new[] { x.Ma, x.Ten, x.Lo, _s.NgayNhap(x.Lo), x.Tu, x.Den, N(x.Kien), x.Note }));
        _mLech.Load(new[]
        {
            new GridColumn("ma", "Mã hàng", 190), new GridColumn("ten", "Tên hàng", 230), new GridColumn("lo", "Lô", 100), new GridColumn("nn", "Ngày nhập", 85, "date"), new GridColumn("vt", "Vị trí", 150),
            new GridColumn("pm", "Phần mềm", 100, "number"), new GridColumn("tt", "Thực tế", 100, "number"), new GridColumn("ch", "Chênh", 100, "number"),
            new GridColumn("gc", "Ghi chú", 330),
        }, lech.Select(x => new[] { x.Ma, x.Ten, x.Lo, _s.NgayNhap(x.Lo), x.Vt, N(x.PhanMem), N(x.ThucTe), Signed(x.Chenh), x.Note }));
        _gSai.Refresh(); _gLech.Refresh();

        if (_s.DotText.Length == 0) return;   // chưa đọc xong
        if (!_s.HasSoDo) { Msg("Chưa có Tồn theo vị trí — nạp file ở Tồn kho › Tồn vị trí rồi mở lại màn hình này."); return; }
        if (_s.NLines == 0) { Msg("Chưa có dòng kiểm kê nào để so — nhập ở Kiểm kê › Nhập kiểm kê."); return; }
        var inl = Msg(""); inl.Clear();
        inl.Add(new Run($"So {r.NCells:#,0} ô ở {r.NDays:#,0} dãy đã đếm với {_s.NguonText}. "));
        inl.Add(new Run($"{sai.Count:#,0} dòng sai vị trí ({N(sai.Sum(x => x.Kien))} kiện)") { FontWeight = FontWeight.Bold });
        inl.Add(new Run(" · "));
        inl.Add(new Run($"{lech.Count:#,0} dòng lệch số lượng") { FontWeight = FontWeight.Bold, Foreground = lech.Count > 0 ? AppTheme.Brush("#B42318") : null });
        inl.Add(new Run($" · {r.NDung:#,0} dòng đúng vị trí."));
        if (r.Bad.Count > 0) inl.Add(new Run($" {r.Bad.Count:#,0} dòng kiểm kê không so được (không có vị trí hoặc vị trí không có trên Sơ đồ kho).") { Foreground = AppTheme.Brush("#9A5B00") });
    }

    private async Task Xuat()
    {
        if (!_s.HasSoDo) { await Ui.Message(this, "Chưa có dữ liệu để xuất.", "Xuất Excel"); return; }
        string kho = Kho, q = Q;
        var path = await Ui.SaveFile(this, "Xuất danh sách kiểm tra vị trí", $"kiem-tra-vi-tri_{DateTime.Now:yyyy-MM-dd}.xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.RunAsync(this, () => Task.Run(() => _s.Export(path, kho, q)))) Ui.Exported(this, path);
    }
}
