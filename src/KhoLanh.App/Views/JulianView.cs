using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Julian;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.463: Công cụ › Ngày Julian — bảng số thứ tự ngày trong năm (001–365/366) theo từng năm, đổi 2 chiều Julian ↔ ngày, xuất Excel.
/// Chỉ là bảng tra (không có dữ liệu kho) nên mọi tài khoản đều xem được, không có mục quyền riêng.
/// </summary>
public sealed class JulianView : UserControl, IPage
{
    public string Title => "Ngày Julian";
    public string Subtitle => "Số thứ tự ngày trong năm: 01/01 là 001, 31/12 là 365 (năm nhuận 366).";

    private readonly TextBlock _namText = new() { FontSize = 16, FontWeight = FontWeight.Bold, MinWidth = 48, TextAlignment = TextAlignment.Center, VerticalAlignment = VerticalAlignment.Center };
    private readonly TextBox _tra = new() { PlaceholderText = "Julian (138, 26138) hoặc ngày (18/5)", Width = 270 };
    private readonly TextBlock _kq = new() { FontSize = 13.5, FontWeight = FontWeight.SemiBold, VerticalAlignment = VerticalAlignment.Center };
    private readonly Border _bang = new();
    private readonly GridModel _m = new() { ReadOnly = true };
    private readonly SheetGrid _g;
    private int _nam = DateTime.Today.Year;
    private DateTime? _chon;
    private readonly Border[,] _o = new Border[32, 13];          // ô của bảng năm: [ngày, tháng], hàng / cột 0 là tiêu đề
    private readonly IBrush?[,] _nen = new IBrush?[32, 13];      // nền gốc để trả lại khi chuột rời đi
    private (int R, int C) _re = (0, 0);

    public int Nam => _nam;
    public TextBox TraBox => _tra;
    /// <summary>1.535: ô đang rê chuột ở bảng năm (ngày, tháng); (0, 0) = không rê.</summary>
    public (int R, int C) DangRe => _re;
    public Border OBang(int ngay, int thang) => _o[ngay, thang];
    public string KetQua => _kq.Text ?? "";

    public JulianView()
    {
        _g = new SheetGrid(_m) { SpareRows = 0, ShowTotals = false };
        var bar = new ToolRow { Margin = new Thickness(0, 0, 0, 6) };
        Button B(string icon, string tip, Action act)
        {
            var b = new Button { Content = Icon.Make(icon, 14), Padding = new Thickness(8, 5) };
            ToolTip.SetTip(b, tip); b.Click += (_, _) => act(); return b;
        }
        bar.Children.Add(ToolRow.Pin(new TextBlock { Text = "Năm", Classes = { "muted" }, VerticalAlignment = VerticalAlignment.Center }));
        bar.Children.Add(ToolRow.Pin(B("chevron-left", "Năm trước", () => DoiNam(_nam - 1))));
        bar.Children.Add(ToolRow.Pin(_namText));
        bar.Children.Add(ToolRow.Pin(B("chevron-right", "Năm sau", () => DoiNam(_nam + 1))));
        var nay = new Button { Content = "Hôm nay" };
        nay.Click += (_, _) => { _tra.Text = ""; DoiNam(DateTime.Today.Year); };
        bar.Children.Add(ToolRow.Pin(nay));
        bar.Children.Add(ToolRow.Pin(_tra));
        bar.Children.Add(ToolRow.Pin(_kq));
        bar.Children.Add(ToolRow.Gap());
        var x = new Button { Content = "Xuất Excel", Classes = { "primary" } };
        x.Click += async (_, _) => await Xuat();
        bar.Children.Add(ToolRow.Pin(x));
        _tra.TextChanged += (_, _) => Tra();

        var tabs = Ui.SubTabs(("Bảng năm", _bang), ("Danh sách", _g));
        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(bar, Dock.Top);
        root.Children.Add(bar); root.Children.Add(tabs);
        Content = root;
        AttachedToVisualTree += (_, _) => Tra();   // trang giữ sẵn: qua ngày mới thì ô «hôm nay» đổi theo
        DoiNam(_nam);
    }

    private void DoiNam(int nam)
    {
        _nam = Math.Clamp(nam, JulianCore.MinYear, JulianCore.MaxYear);
        NapDanhSach();
        Tra();
    }

    private void NapDanhSach()
    {
        _m.Load(new[] { new GridColumn("j", "Julian", 90), new GridColumn("d", "Ngày", 120, "date"), new GridColumn("t", "Thứ", 110), new GridColumn("m", "Tháng", 80) },
            JulianCore.List(_nam).Select(d => new[] { JulianCore.So(d), JulianCore.Ngay(d), JulianCore.Thu(d), d.Month.ToString() }));
        _g.Refresh();
    }

    /// <summary>Đổi theo ô tra; kết quả ở năm khác thì chuyển bảng sang năm đó. Ô trống → hiện số của hôm nay.</summary>
    private void Tra()
    {
        var (d, loi) = JulianCore.Tra(_tra.Text, _nam);
        _chon = d;
        if (d is { } v && v.Year != _nam) { _nam = v.Year; NapDanhSach(); }
        var hien = d ?? DateTime.Today;
        _kq.Text = loi.Length > 0 ? loi : $"{(d is null ? "Hôm nay: " : "")}{JulianCore.Thu(hien)} {JulianCore.Ngay(hien)} = {JulianCore.So(hien)}";
        _kq.Foreground = AppTheme.Brush(loi.Length > 0 ? "#B42318" : "#1A2433");
        _namText.Text = _nam.ToString();
        VeBang();
    }

    private void VeBang()
    {
        var line = AppTheme.Brush("#D0D7E2"); var today = DateTime.Today;
        _re = (0, 0);
        var g = new Grid
        {
            Background = Brushes.Transparent,
            ColumnDefinitions = new ColumnDefinitions("56," + string.Join(",", Enumerable.Repeat("*", 12))),
            RowDefinitions = new RowDefinitions("24," + string.Join(",", Enumerable.Repeat("*", 31))), MinWidth = 760, MinHeight = 24 + 31 * 17,
        };
        void O(int r, int c, string text, bool dam, string? nen, string chu)
        {
            var b = new Border
            {
                BorderBrush = line, BorderThickness = new Thickness(0, 0, 1, 1), Background = nen is null ? null : AppTheme.Brush(nen),
                Child = new TextBlock { Text = text, FontSize = 12, LineHeight = 15, FontWeight = dam ? FontWeight.Bold : FontWeight.Normal, Foreground = AppTheme.Brush(chu), HorizontalAlignment = HorizontalAlignment.Center, VerticalAlignment = VerticalAlignment.Center },
            };
            Grid.SetRow(b, r); Grid.SetColumn(b, c); g.Children.Add(b);
            _o[r, c] = b; _nen[r, c] = b.Background; b.PointerEntered += (_, _) => Re(r, c);
            if (r > 0 && c > 0 && text.Length > 0) { var d = new DateTime(_nam, c, r); ToolTip.SetTip(b, $"{JulianCore.Thu(d)} {JulianCore.Ngay(d)} = {text}"); }
        }
        O(0, 0, "Ngày", true, "#EEF2F7", "#5D6B78");
        for (var m = 1; m <= 12; m++) O(0, m, "Tháng " + m, true, "#EEF2F7", "#1A2433");
        for (var r = 1; r <= 31; r++)
        {
            O(r, 0, r.ToString(), true, "#EEF2F7", "#5D6B78");
            for (var m = 1; m <= 12; m++)
            {
                if (r > DateTime.DaysInMonth(_nam, m)) { O(r, m, "", false, "#F4F6F9", "#5D6B78"); continue; }
                var d = new DateTime(_nam, m, r); var ch = d == _chon; var nay = d == today;
                O(r, m, JulianCore.So(d), ch || nay, ch ? "#FFF2D6" : nay ? "#E3F4EA" : null, ch ? "#9A5B00" : nay ? "#1E7B4A" : d.DayOfWeek == DayOfWeek.Sunday ? "#B42318" : "#1A2433");
            }
        }
        g.PointerExited += (_, _) => Re(0, 0);
        var note = new TextBlock { Text = "Chữ đỏ: Chủ nhật · nền xanh: hôm nay · nền vàng: ngày đang tra · rê chuột để tô sáng dòng ngày.", Classes = { "muted" }, FontSize = 12, Margin = new Thickness(0, 4, 0, 0) };
        var p = new DockPanel(); DockPanel.SetDock(note, Dock.Bottom); p.Children.Add(note);
        p.Children.Add(new ScrollViewer { HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, Content = new Border { BorderBrush = line, BorderThickness = new Thickness(1, 1, 0, 0), Child = g } });
        _bang.Child = p;
    }

    /// <summary>1.535: rê chuột → tô sáng cả dòng ngày + tên tháng, ô dưới chuột đậm hơn. Ô hôm nay / đang tra giữ màu riêng.</summary>
    private void Re(int r, int c)
    {
        if (_re == (r, c)) return;
        var cu = _re; _re = (r, c);
        if (cu.R > 0 && cu.R != r) for (var i = 0; i <= 12; i++) To(cu.R, i);
        if (cu.C > 0 && cu.C != c) To(0, cu.C);
        if (r > 0) for (var i = 0; i <= 12; i++) To(r, i);
        if (c > 0) To(0, c);

        void To(int i, int j)
        {
            var dong = _re.R > 0 && i == _re.R; var cot = i == 0 && j > 0 && j == _re.C;
            var rieng = i > 0 && j > 0 && new DateTime(_nam, j, 1).AddDays(i - 1) is var d && d.Month == j && (d == _chon || d == DateTime.Today);
            _o[i, j].Background = rieng || !(dong || cot) ? _nen[i, j] : dong && j > 0 && j == _re.C ? AppTheme.Brush("#A9CDF7", "#2F5480") : AppTheme.Brush("#D3E5FB", "#233A57");
        }
    }

    private async Task Xuat()
    {
        var nam = _nam;
        var path = await Ui.SaveFile(this, "Xuất bảng ngày Julian", $"ngay-julian_{nam}.xlsx", "xlsx", "Excel");
        if (path is null) return;
        if (await Ui.RunNen(this, () => JulianCore.Export(path, nam))) Ui.Exported(this, path);
    }
}
