using System.Globalization;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.LichXuat;

namespace KhoLanh.App.Views;

/// <summary>1.536 — Tổng quan › Thống kê (mẫu A người dùng duyệt 02/01/2027): 4 số chính, biểu đồ cột theo tháng (bấm tháng → khách hàng tháng đó), khách hàng, bảng chi tiết.
/// Số kg theo phiếu xuất kho đã tạo (<see cref="ThongKeNam"/>).</summary>
public partial class TongQuanView
{
    private readonly StackPanel _stats = new() { Spacing = 12 };
    private readonly TextBlock _yearLb = new() { FontSize = 17, FontWeight = FontWeight.Bold, Foreground = Dark, VerticalAlignment = VerticalAlignment.Center, MinWidth = 96, TextAlignment = TextAlignment.Center };
    private readonly Button _tkXuat;
    private ThongKeNam.Data? _tk;
    private int _tkThang = -1;
    private bool _tkChuyen, _tkHienTrong, _tkHep;
    private const double TkH = 210;
    private static readonly Cursor Tay = new(StandardCursorType.Hand);

    private Button TaoNutXuatThongKe()
    {
        var b = Btn("Xuất Excel", async () =>
        {
            if (_tk is not { } d) return;
            var path = await Ui.SaveFile(this, "Xuất thống kê năm", $"Thong_ke_xuat_hang_{d.Nam}.xlsx", "xlsx", "Excel"); if (path is null) return;
            if (await Ui.RunAsync(this, () => Task.Run(() => Svc.XuatThongKe(d, path)))) Ui.Exported(this, path);
        }, "Xuất 3 sheet: theo tháng, khách hàng, từng chuyến (kèm số phiếu)");
        b.Content = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Icon.Make("download", 15), new TextBlock { Text = "Xuất Excel", VerticalAlignment = VerticalAlignment.Center } } };
        b.IsVisible = Svc.CanXuatThongKe;
        return b;
    }

    private Control StatsTab()
    {
        Button Nam(string icon, int d, string tip)
        {
            var b = Btn("", () => { _year += d; _tkThang = -1; PaintStats(); return Task.CompletedTask; }, tip);
            b.Content = Icon.Make(icon, 15); b.Padding = new Thickness(8, 6); return b;
        }
        var seg = new StackPanel { Orientation = Orientation.Horizontal }; var nut = new List<ToggleButton>();
        foreach (var (ten, ch) in new[] { ("Tấn", false), ("Chuyến", true) })
        {
            var t = new ToggleButton { Content = ten, IsChecked = ch == _tkChuyen }; t.Classes.Add("segitem");
            t.Click += (_, _) => { _tkChuyen = ch; foreach (var z in nut) z.IsChecked = ReferenceEquals(z, t); VeThongKe(); };
            nut.Add(t); seg.Children.Add(t);
        }
        var head = new DockPanel();
        DockPanel.SetDock(_tkXuat, Dock.Right); head.Children.Add(_tkXuat);
        var segBox = new Border { Child = seg, Margin = new Thickness(8, 0, 0, 0), VerticalAlignment = VerticalAlignment.Center }; segBox.Classes.Add("seg");
        head.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Spacing = 4, Children = { Nam("chevron-left", -1, "Năm trước"), _yearLb, Nam("chevron-right", 1, "Năm sau"), segBox } });
        _stats.SizeChanged += (_, e) => { var hep = e.NewSize.Width < 940; if (e.NewSize.Width > 0 && hep != _tkHep) { _tkHep = hep; Avalonia.Threading.Dispatcher.UIThread.Post(VeThongKe); } };
        return new StackPanel { Spacing = 12, Children = { head, _stats } };
    }

    private void PaintStats()
    {
        if (!_loaded) return;
        _yearLb.Text = "Năm " + _year; _tk = Svc.ThongKe(_year);
        if (_tkThang >= 0 && !_tk.Thangs[_tkThang].Co) _tkThang = -1;
        _tkXuat.IsEnabled = _tk.Chuyens.Count > 0;
        VeThongKe();
    }

    private static TextBlock Chu(string t, double fs = 12.5, IBrush? mau = null, bool dam = false, TextAlignment can = TextAlignment.Left) =>
        new() { Text = t, FontSize = fs, Foreground = mau ?? AppTheme.Text, FontWeight = dam ? FontWeight.SemiBold : FontWeight.Normal, TextAlignment = can, VerticalAlignment = VerticalAlignment.Center };
    private static string So(int n) => n == 0 ? "–" : n.ToString("#,0", CultureInfo.InvariantCulture);
    private static string TanGach(double kg) => kg > 0 ? Tan(kg) : "–";
    private static string PhanTram(double v, double tong) => tong > 0 && v > 0 ? (v / tong * 100).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "–";
    private void ChonThang(int i) { if (_tk is null || !_tk.Thangs[i].Co) return; _tkThang = _tkThang == i ? -1 : i; VeThongKe(); }

    private void VeThongKe()
    {
        if (_tk is not { } d) return;
        _stats.Children.Clear();
        if (!Svc.XemKgPhieu) _stats.Children.Add(NhacTk("Tài khoản không có quyền xem Phiếu xuất kho nên trang này chỉ đếm được số chuyến, không có số tấn.", null));
        if (d.Chuyens.Count == 0)
        {
            _stats.Children.Add(Card(new StackPanel { Spacing = 6, Margin = new Thickness(0, 56), HorizontalAlignment = HorizontalAlignment.Center, Children = { Chu($"Năm {d.Nam} chưa có chuyến xuất nào", 16, Dark, true, TextAlignment.Center), Chu("Số liệu tự hiện khi có lịch xuất hoặc phiếu xuất khẩu trong năm này.", 12.5, Muted, can: TextAlignment.Center) } }));
            return;
        }
        _stats.Children.Add(SoChinh(d));
        if (Svc.XemKgPhieu && d.Thieu is { Count: > 0 } th)
            _stats.Children.Add(NhacTk($"{th.Count} chuyến đã xuất chưa có đủ số kg vì chưa có phiếu xuất kho hoặc phiếu thiếu quy cách, nên tổng tấn đang thấp hơn thực tế.",
                async () => await Ui.Message(this, string.Join("\n", th.OrderByDescending(c => c.Ngay, StringComparer.Ordinal).Take(40).Select(c => $"{LichXuatCore.Vn(c.Ngay)} · {c.Lsx}{(c.SoPhieu.Length > 0 ? " · phiếu " + c.SoPhieu : "")}: {c.Thieu}")) + (th.Count > 40 ? $"\n… và {th.Count - 40} chuyến nữa (xem đủ ở file Xuất Excel)." : ""), "Chuyến chưa có đủ số kg")));
        var (bd, kh) = (Card(BieuDo(d), 16), Card(KhachTk(d), 16));
        var g = _tkHep ? new Grid { RowDefinitions = new RowDefinitions("Auto,12,Auto") } : new Grid { ColumnDefinitions = new ColumnDefinitions("5*,12,3*") };
        if (_tkHep) Grid.SetRow(kh, 2); else Grid.SetColumn(kh, 2);
        g.Children.Add(bd); g.Children.Add(kh); _stats.Children.Add(g);
        _stats.Children.Add(BangThang(d));
    }

    private static Border NhacTk(string t, Func<Task>? xem)
    {
        var p = new DockPanel();
        if (xem is not null) { var b = Btn("Xem danh sách", xem); DockPanel.SetDock(b, Dock.Right); b.Margin = new Thickness(10, 0, 0, 0); p.Children.Add(b); }
        p.Children.Add(Chu(t, 12.5, B("#9A5B00")).Also(x => x.TextWrapping = TextWrapping.Wrap));
        return new Border { Background = B("#FFF2D6"), CornerRadius = new CornerRadius(8), Padding = new Thickness(12, 7), Child = p };
    }

    private Control SoChinh(ThongKeNam.Data d)
    {
        var ms = d.Thangs; var kg = d.Kg; var cao = Enumerable.Range(0, 12).MaxBy(i => ms[i].Kg); var co = ms.Count(m => m.Kg > 0); int cp = ms.Sum(m => m.ContPlan), xp = ms.Sum(m => m.XePlan); var coKg = d.CoKg();
        var o = new (string, string, string, string)[]
        {
            ("Tấn đã xuất", TanGach(kg), "tấn", kg > 0 ? $"Cao nhất tháng {cao + 1:00}: {Tan(ms[cao].Kg)} tấn" : "Chưa có phiếu xuất kho có số kg"),
            ("Chuyến đã xuất", So(d.Done), "chuyến", $"{ms.Sum(m => m.Cont)} cont · {ms.Sum(m => m.Xe)} xe"),
            ("Bình quân mỗi chuyến", coKg > 0 ? Tan(kg / coKg) : "–", "tấn", co > 0 ? $"{co} tháng có xuất, bình quân {Tan(kg / co)} tấn / tháng" : ""),
            ("Còn dự kiến", (cp + xp).ToString(), "chuyến", cp + xp == 0 ? "Không có lịch đang chờ xuất" : $"{cp} cont · {xp} xe" + (ms.Sum(m => m.KgPlan) is > 0 and var kp ? $" · {Tan(kp)} tấn theo phiếu đã lập" : "")),
        };
        var u = new UniformGrid { Columns = _tkHep ? 2 : 4 };
        for (var i = 0; i < 4; i++)
        {
            var (ten, v, dv, phu) = o[i];
            var vach = _tkHep ? i % 2 == 0 : i < 3;
            u.Children.Add(new Border
            {
                Padding = new Thickness(18, 11), BorderBrush = Line_, BorderThickness = new Thickness(0, 0, vach ? 1 : 0, _tkHep && i < 2 ? 1 : 0),
                Child = new StackPanel { Spacing = 2, Children = { Chu(ten, 12.5, Muted), new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { Chu(v, 26, Dark).Also(t => t.FontWeight = FontWeight.Bold), Chu(dv, 13, Muted).Also(t => { t.VerticalAlignment = VerticalAlignment.Bottom; t.Margin = new Thickness(0, 0, 0, 4); }) } }, Chu(phu, 12, Muted).Also(t => t.TextTrimming = TextTrimming.CharacterEllipsis) } },
            });
        }
        return Card(u, 0);
    }

    private static string DocThang(ThongKeNam.Data d, int i)
    {
        var m = d.Thangs[i]; var t = $"Tháng {i + 1:00}/{d.Nam}: ";
        return !m.Co ? t + "chưa có chuyến xuất" : t + $"{Tan(m.Kg)} tấn · {m.Cont} cont · {m.Xe} xe" + (m.Plan > 0 ? $" · dự kiến {m.Plan} chuyến" + (m.KgPlan > 0 ? $", {Tan(m.KgPlan)} tấn" : "") : "");
    }

    private Control BieuDo(ThongKeNam.Data d)
    {
        double V1(ThongKeNam.Thang m) => _tkChuyen ? m.Done : m.Kg; double V2(ThongKeNam.Thang m) => _tkChuyen ? m.Plan : m.KgPlan;
        var max = Math.Max(d.Thangs.Max(m => V1(m) + V2(m)), 0.0001);
        Control ChuThich(string mau, string t) => new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new Border { Width = 10, Height = 10, CornerRadius = new CornerRadius(3), Background = B(mau), VerticalAlignment = VerticalAlignment.Center }, Chu(t, 12, Muted) } };
        var head = new DockPanel(); var ct = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 14, Children = { ChuThich("#1F6FD6", "Đã xuất"), ChuThich("#A9CBF5", "Dự kiến") } };
        DockPanel.SetDock(ct, Dock.Right); head.Children.Add(ct); head.Children.Add(H2(_tkChuyen ? "Số chuyến xuất theo tháng (cont + xe)" : "Sản lượng xuất theo tháng (tấn)"));
        string Mac() => _tkThang >= 0 ? DocThang(d, _tkThang) : "Bấm một tháng để xem khách hàng của tháng đó";
        var doc = Chu(Mac(), 12.5, Muted); doc.Margin = new Thickness(0, 2, 0, 8);
        var cot = new UniformGrid { Columns = 12, VerticalAlignment = VerticalAlignment.Bottom };
        for (var i0 = 0; i0 < 12; i0++)
        {
            var i = i0; var m = d.Thangs[i]; double a = V1(m), b = V2(m); var chon = _tkThang == i;
            var s = new StackPanel { VerticalAlignment = VerticalAlignment.Bottom };
            if (a + b > 0) s.Children.Add(Chu(_tkChuyen ? So((int)(a + b)) : Tan(a + b), 11.5, Dark, true, TextAlignment.Center).Also(t => t.Margin = new Thickness(0, 0, 0, 4)));
            if (b > 0) s.Children.Add(new Border { Width = 26, Height = Math.Max(2, TkH * b / max), Background = B("#A9CBF5"), CornerRadius = new CornerRadius(4, 4, 0, 0), Margin = new Thickness(0, 0, 0, a > 0 ? 2 : 0) });
            if (a > 0) s.Children.Add(new Border { Width = 26, Height = Math.Max(2, TkH * a / max), Background = B("#1F6FD6"), CornerRadius = b > 0 ? default : new CornerRadius(4, 4, 0, 0) });
            s.Children.Add(new Border { BorderBrush = B("#B9C3D0"), BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 6, 0, 4), Child = Chu("T" + (i + 1), 12, m.Co ? Dark : Muted, chon, TextAlignment.Center) });
            var o = new Border { Height = TkH + 52, Background = chon ? B("#E6F0FC") : Brushes.Transparent, CornerRadius = new CornerRadius(8, 8, 0, 0), Child = s, Cursor = m.Co ? Tay : Cursor.Default, Tag = "tk-cot" + i };
            o.PointerEntered += (_, _) => { doc.Text = DocThang(d, i); if (m.Co && !chon) o.Background = B("#F1F4F8"); };
            o.PointerExited += (_, _) => { doc.Text = Mac(); if (!chon) o.Background = Brushes.Transparent; };
            o.PointerPressed += (_, _) => ChonThang(i);
            cot.Children.Add(o);
        }
        var p = new DockPanel(); DockPanel.SetDock(head, Dock.Top); DockPanel.SetDock(doc, Dock.Top); p.Children.Add(head); p.Children.Add(doc); p.Children.Add(cot);
        return p;
    }

    private Control KhachTk(ThongKeNam.Data d)
    {
        var q = _tkThang; double Kg(ThongKeNam.KhachHang k) => q < 0 ? k.TongKg : k.Kg[q]; int C(ThongKeNam.KhachHang k) => q < 0 ? k.Cont.Sum() : k.Cont[q]; int X(ThongKeNam.KhachHang k) => q < 0 ? k.Xe.Sum() : k.Xe[q];
        double Gt(ThongKeNam.KhachHang k) => _tkChuyen ? C(k) + X(k) : Kg(k);
        var ds = d.Khachs.Where(k => C(k) + X(k) > 0).OrderByDescending(Gt).ThenByDescending(Kg).ToList(); var tong = ds.Sum(Gt);
        var dong = ds.Take(8).Select(k => (k.Ten, V: Gt(k), C: C(k), X: X(k), Khac: false)).ToList();
        if (ds.Count > 8) { var r = ds.Skip(8).ToList(); dong.Add(($"{r.Count} khách khác", r.Sum(Gt), r.Sum(C), r.Sum(X), true)); }
        var max = Math.Max(dong.Select(x => x.V).DefaultIfEmpty(0).Max(), 0.0001);
        var s = new StackPanel { Spacing = 7 }; var head = new DockPanel { Margin = new Thickness(0, 0, 0, 3) };
        if (q >= 0) { var b = Btn("Xem cả năm", () => { _tkThang = -1; VeThongKe(); return Task.CompletedTask; }, fs: 12); b.VerticalAlignment = VerticalAlignment.Top; DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); }
        head.Children.Add(new StackPanel { Spacing = 2, Children = { H2("Khách hàng xuất nhiều nhất"), Chu((q < 0 ? "Cả năm " + d.Nam : $"Tháng {q + 1:00}/{d.Nam}") + (_tkChuyen ? " · chuyến và tỷ trọng" : " · tấn và tỷ trọng"), 12.5, Muted) } });
        s.Children.Add(head);
        if (dong.Count == 0) s.Children.Add(Chu("Chưa có chuyến nào đã xuất.", 12.5, Muted));
        foreach (var x in dong)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,Auto,54"), RowDefinitions = new RowDefinitions("Auto,Auto") };
            void Dat(Control c, int col, int row = 0) { Grid.SetColumn(c, col); Grid.SetRow(c, row); g.Children.Add(c); }
            var ten = Chu(x.Ten, 12.5, Dark, true); ten.TextTrimming = TextTrimming.CharacterEllipsis;
            var phu = Chu(string.Join(" · ", new[] { x.C > 0 ? x.C + " cont" : "", x.X > 0 ? x.X + " xe" : "" }.Where(z => z.Length > 0)), 11.5, Muted); phu.Margin = new Thickness(8, 0);
            var tp = new DockPanel { HorizontalAlignment = HorizontalAlignment.Left }; DockPanel.SetDock(phu, Dock.Right); tp.Children.Add(phu); tp.Children.Add(ten); ToolTip.SetTip(tp, x.Ten); Dat(tp, 0);
            Dat(Chu(_tkChuyen ? So((int)x.V) : TanGach(x.V), 12.5, Dark, true), 1); Dat(Chu(PhanTram(x.V, tong), 12, Muted, can: TextAlignment.Right), 2);
            var ty = Math.Clamp(x.V / max, 0, 1);
            var thanh = new Grid { ColumnDefinitions = new ColumnDefinitions { new ColumnDefinition(ty, GridUnitType.Star), new ColumnDefinition(1 - ty, GridUnitType.Star) }, Children = { new Border { Background = B(x.Khac ? "#9AA7B6" : "#1F6FD6"), CornerRadius = new CornerRadius(3) } } };
            var nen = new Border { Height = 6, CornerRadius = new CornerRadius(3), Background = B("#EDF1F6"), Child = thanh, Margin = new Thickness(0, 3, 0, 0) }; Grid.SetColumnSpan(nen, 3); Dat(nen, 0, 1);
            s.Children.Add(g);
        }
        return s;
    }

    private static readonly string[] TkCot = { "Tháng", "Tấn đã xuất", "So tháng trước", "% cả năm", "Cont đã xuất", "Xe đã xuất", "Tấn / chuyến", "An An (chuyến)", "Thuận Phước (chuyến)", "Cont dự kiến", "Xe dự kiến" };
    private Control BangThang(ThongKeNam.Data d)
    {
        var ms = d.Thangs; var trong = ms.Count(m => !m.Co); var kg = d.Kg; var s = new StackPanel { MinWidth = 980 };
        Border Hang(string[] c, string loai, int i = -1, double? doi = null)
        {
            var g = new Grid { ColumnDefinitions = new ColumnDefinitions("1*,1.15*,1.25*,*,1.15*,1.1*,1.15*,1.3*,1.7*,1.15*,1.1*") };
            for (var k = 0; k < c.Length; k++)
            {
                var t = Chu(c[k], loai == "dau" ? 12 : 12.5, loai == "dau" ? Muted : c[k] == "–" ? Muted : k == 2 && doi is { } v ? B(v >= 0 ? "#1E7B4A" : "#B42318") : AppTheme.Text, loai != "thuong" || k < 2, k == 0 ? TextAlignment.Left : TextAlignment.Right);
                if (loai == "tong") t.FontWeight = FontWeight.Bold; Grid.SetColumn(t, k); g.Children.Add(t);
            }
            return new Border { Child = g, Padding = new Thickness(16, loai == "dau" ? 7 : 6.5), Background = loai != "thuong" ? B("#F8FAFC") : i == _tkThang ? B("#E6F0FC") : Brushes.Transparent, BorderBrush = loai == "tong" ? B("#B9C3D0") : Line_, BorderThickness = loai == "tong" ? new Thickness(0, 1, 0, 0) : new Thickness(0, loai == "dau" ? 1 : 0, 0, loai == "dau" ? 1 : 0.6) };
        }
        string Bq(double k, int n) => k > 0 && n > 0 ? Tan(k / n) : "–";
        s.Children.Add(Hang(TkCot, "dau"));
        for (var i0 = 0; i0 < 12; i0++)
        {
            var i = i0; var m = ms[i]; if (!m.Co && !_tkHienTrong) continue;
            var doi = ThongKeNam.SoThangTruoc(d, i);
            var r = Hang(new[] { $"{i + 1:00}/{d.Nam}", TanGach(m.Kg), doi is { } v ? (v >= 0 ? "▲ " : "▼ ") + Math.Abs(v).ToString("0.0", CultureInfo.InvariantCulture) + "%" : "–", PhanTram(m.Kg, kg), So(m.Cont), So(m.Xe), Bq(m.Kg, d.CoKg(i)), So(m.An), So(m.Tp), So(m.ContPlan), So(m.XePlan) }, "thuong", i, doi);
            if (m.Co) { r.Cursor = Tay; r.PointerPressed += (_, _) => ChonThang(i); }
            s.Children.Add(r);
        }
        s.Children.Add(Hang(new[] { "Cả năm", TanGach(kg), "", kg > 0 ? "100%" : "–", So(ms.Sum(m => m.Cont)), So(ms.Sum(m => m.Xe)), Bq(kg, d.CoKg()), So(ms.Sum(m => m.An)), So(ms.Sum(m => m.Tp)), So(ms.Sum(m => m.ContPlan)), So(ms.Sum(m => m.XePlan)) }, "tong"));
        var head = new DockPanel { Margin = new Thickness(16, 9, 12, 9) };
        if (trong > 0) { var b = Btn(_tkHienTrong ? "Ẩn tháng chưa có số liệu" : $"Hiện {trong} tháng chưa có số liệu", () => { _tkHienTrong = !_tkHienTrong; VeThongKe(); return Task.CompletedTask; }); b.Classes.Add("ghost"); DockPanel.SetDock(b, Dock.Right); head.Children.Add(b); }
        head.Children.Add(H2("Chi tiết theo tháng"));
        return Card(new StackPanel { Children = { head, new ScrollViewer { Content = s, HorizontalScrollBarVisibility = ScrollBarVisibility.Auto, VerticalScrollBarVisibility = ScrollBarVisibility.Disabled } } }, 0).Also(c => c.ClipToBounds = true);
    }
}
