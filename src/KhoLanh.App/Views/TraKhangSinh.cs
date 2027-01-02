using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Threading;
using KhoLanh.App.Controls;
using KhoLanh.Core.KhangSinh;
using static KhoLanh.Core.KhangSinh.KhangSinhCore;
using Loai = KhoLanh.Core.KhangSinh.KhangSinhTraNhanh.Loai;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.494 — Tra nhanh kháng sinh (mẫu người dùng duyệt 25/12/2026): Tổng quan chỉ thêm MỘT dòng tìm cùng hàng tab lịch xuất (<see cref="DongTim"/>);
/// Enter → popup nổi giữa cửa sổ (lớp phủ trong app, Esc / bấm ra ngoài là đóng). Hai kiểu: Theo lô · Theo chỉ tiêu. Chỉ xem, không sửa.
/// Dùng KhangSinhService RIÊNG: đọc lại dữ liệu mỗi lần mở mà không đụng số liệu trang Kết quả kháng sinh đang mở.
/// </summary>
public sealed class TraKhangSinh : Border
{
    private const int Max = 8;
    private static IBrush B(string l, string? d = null) => AppTheme.Brush(l, d);
    private static readonly IBrush Tim = B("#5B4BC4", "#5B4BC4"), TimNhat = B("#EEEBFC", "#2A2543"), TimChu = B("#4B3BB3", "#C2BAFF"), Ke = B("#E3E8EF"), Nen2 = B("#F1F4F8"), Chu = B("#1A2433"), Phu = B("#5D6B78"), So = B("#9A5B00");
    private static readonly Dictionary<Loai, (IBrush Bg, IBrush Fg)> Mau = new()
    {
        [Loai.Nhat] = (B("#CFF0EC", "#114640"), B("#0B5F57", "#86E0D5")), [Loai.Asc] = (B("#FFE9B0", "#4A3A10"), B("#744700", "#F5CF74")),
        [Loai.Eu] = (B("#D6E6FD", "#1D3F70"), B("#174F9E", "#A5CBFF")), [Loai.My] = (B("#E4DEFC", "#392F70"), B("#4B3BB3", "#C9C2FF")),
        [Loai.Hq] = (B("#FBDDEE", "#571F41"), B("#90205F", "#FFAFD8")), [Loai.Mks] = (B("#D5F0DE", "#1A4A2E"), B("#176339", "#8FE0B0")),
        [Loai.KhongDat] = (B("#B42318", "#B42318"), Brushes.White), [Loai.Khac] = (Nen2, Chu),
    };

    private readonly KhangSinhService _svc = new(() => App.Services.Lan, App.Services.Session, App.Services.Audit);
    private readonly TextBox _q = new() { PlaceholderText = "Lô, ngày, ký hiệu, MKS…", Width = 290, VerticalAlignment = VerticalAlignment.Center };
    private readonly Button _tabLo = new() { Content = "Theo lô" }, _tabCt = new() { Content = "Theo chỉ tiêu" };
    private readonly StackPanel _body = new() { Margin = new Thickness(12, 8, 12, 12) };
    private readonly TextBox[] _in = Fields.Select(_ => new TextBox { PlaceholderText = "ND", TextAlignment = TextAlignment.Center, HorizontalAlignment = HorizontalAlignment.Stretch }).ToArray();
    private readonly Border _kq = new() { Background = Nen2, BorderBrush = Ke, BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 9), Margin = new Thickness(0, 10, 0, 8) };
    private List<Row> _list = new(); private int _cur = -1; private bool _dangDoc = true, _theoLo = true; private string _loi = "";
    private readonly Control _owner; private Panel? _nen; private OverlayLayer? _lop;

    /// <summary>Popup đang mở (công cụ chụp dùng để kiểm).</summary>
    public static TraKhangSinh? DangMo { get; private set; }
    public IReadOnlyList<Row> KetQua => _list;
    public TextBox OTim => _q;
    public IReadOnlyList<TextBox> OChiTieu => _in;
    public Rule? KetQuaChiTieu { get; private set; }

    // ------------------------------------------------------------------ dòng tìm trên trang

    /// <summary>Dòng tìm đặt ở Tổng quan. Không có quyền xem Kết quả kháng sinh → null (không hiện).</summary>
    public static TextBox? DongTim()
    {
        if (!App.Services.KhangSinh.CanView) return null;
        var t = new TextBox
        {
            PlaceholderText = "Tra kháng sinh: gõ số lô", Width = 280, Background = TimNhat, BorderBrush = Tim, Foreground = Chu, VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Right,
            InnerLeftContent = new Border { Padding = new Thickness(8, 0, 0, 0), Child = Icon.Make("search", 14, TimChu) },
        };
        ToolTip.SetTip(t, "Gõ số lô (16), lô + ngày (L17 18/11), mẫu chờ (MKS2), ký hiệu… — ngừng gõ là kết quả tự hiện (hoặc Enter / nút Tìm). Để trống + Enter: các lô mới nhất.");
        t.KeyDown += (_, e) => { if (e.Key != Key.Enter) return; e.Handled = true; Mo(t, t.Text ?? ""); };
        // 1.498: không bắt nhớ phím Enter (dòng nhắc mất ngay khi gõ chữ đầu) — có nút Tìm, và ngừng gõ một chút là popup tự mở; chữ + con trỏ chuyển sang ô tìm trong popup nên gõ tiếp được
        var nut = new Button { Content = "Tìm", Classes = { "ghost" }, Foreground = TimChu, FontWeight = FontWeight.SemiBold, FontSize = 12.5, Padding = new Thickness(10, 2), Focusable = false, VerticalAlignment = VerticalAlignment.Stretch, VerticalContentAlignment = VerticalAlignment.Center };
        nut.Click += (_, _) => Mo(t, t.Text ?? ""); t.InnerRightContent = nut;
        var lan = 0;
        t.TextChanged += async (_, _) =>
        {
            var n = ++lan; await Task.Delay(ChoTuMo);
            if (n == lan && t.IsFocused && !string.IsNullOrWhiteSpace(t.Text) && DangMo is null) Mo(t, t.Text!);
        };
        return t;
    }
    private const int ChoTuMo = 600;   // ms ngừng gõ

    public static TraKhangSinh? Mo(Control owner, string q)
    {
        DangMo?.Dong();
        var lop = OverlayLayer.GetOverlayLayer(owner); if (lop is null) return null;
        var p = new TraKhangSinh(owner, q); p.Hien(lop); return p;
    }

    private TraKhangSinh(Control owner, string q)
    {
        _owner = owner;
        Width = 780; Background = AppTheme.Card; BorderBrush = Tim; BorderThickness = new Thickness(1); CornerRadius = new CornerRadius(10); ClipToBounds = true;
        BoxShadow = BoxShadows.Parse("0 14 40 0 #550F1E33"); VerticalAlignment = VerticalAlignment.Top; HorizontalAlignment = HorizontalAlignment.Center;
        KeyboardNavigation.SetTabNavigation(this, KeyboardNavigationMode.Cycle);

        foreach (var b in new[] { _tabLo, _tabCt }) b.Classes.Add("trakstab");
        _tabLo.Click += (_, _) => DoiKieu(true); _tabCt.Click += (_, _) => DoiKieu(false);
        var x = new Button { Content = Icon.Make("x", 15), Padding = new Thickness(6, 2), Classes = { "trakstab", "on" } };
        ToolTip.SetTip(x, "Đóng (Esc)"); x.Click += (_, _) => Dong();
        var phai = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { _q, x } };
        DockPanel.SetDock(phai, Dock.Right);
        var trai = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 6, Children = { new TextBlock { Text = "Tra kháng sinh", FontSize = 15, FontWeight = FontWeight.Bold, Foreground = Brushes.White, VerticalAlignment = VerticalAlignment.Center, Margin = new Thickness(4, 0, 8, 0) }, _tabLo, _tabCt } };
        var dau = new Border { Background = Tim, MinHeight = 48, Padding = new Thickness(12, 9), Child = new DockPanel { Children = { phai, trai } } };
        Child = new StackPanel { Children = { dau, _body } };

        _q.Text = q;
        _q.TextChanged += (_, _) => { if (!_theoLo) return; _cur = -1; VeLo(); };
        _q.KeyDown += (_, e) =>
        {
            if (_list.Count == 0) return;
            if (e.Key is Key.Down or Key.Up) { _cur = Math.Clamp(_cur + (e.Key == Key.Down ? 1 : -1), 0, _list.Count - 1); VeLo(); e.Handled = true; }
            else if (e.Key == Key.Enter) { if (_cur < 0) _cur = 0; VeLo(); e.Handled = true; }
        };
        foreach (var t in _in) t.TextChanged += (_, _) => VeKq();
        // Esc đóng popup, không lan ra cửa sổ chính (nếu không sẽ lùi màn hình)
        AddHandler(KeyDownEvent, (_, e) => { if (e.Key == Key.Escape) { e.Handled = true; Dong(); } }, RoutingStrategies.Tunnel);
    }

    // ------------------------------------------------------------------ mở / đóng

    private void Hien(OverlayLayer lop)
    {
        _lop = lop; DangMo = this;
        Control the = this;   // theo cỡ chữ đang chọn, như hộp thoại (Ui.ApplyZoom)
        if (Math.Abs(AppTheme.Scale - 1) > 0.001) the = new LayoutTransformControl { Child = this, LayoutTransform = new ScaleTransform(AppTheme.Scale, AppTheme.Scale), VerticalAlignment = VerticalAlignment.Top, HorizontalAlignment = HorizontalAlignment.Center };
        var cuon = new ScrollViewer { Content = the, HorizontalScrollBarVisibility = ScrollBarVisibility.Disabled, Padding = new Thickness(12, 0, 12, 16) };
        _nen = new Panel { Background = new SolidColorBrush(Colors.Black, 0.4), Children = { cuon } };
        _nen.PointerPressed += (_, e) => { if (e.Source is Visual v && (ReferenceEquals(v, this) || Avalonia.VisualTree.VisualExtensions.IsVisualAncestorOf(this, v)) || e.Source is Visual s && Avalonia.VisualTree.VisualExtensions.FindAncestorOfType<ScrollBar>(s, true) is not null) return; e.Handled = true; Dong(); };
        lop.Children.Add(_nen); lop.SizeChanged += CoLop; CoLop(null, null);
        _owner.DetachedFromVisualTree += RoiTrang;
        DoiKieu(true);
        _ = DocAsync();
    }
    private void CoLop(object? s, SizeChangedEventArgs? e)
    {
        if (_nen is null || _lop is null) return;
        var z = TopLevel.GetTopLevel(_owner)?.ClientSize ?? _lop.Bounds.Size;
        _nen.Width = z.Width; _nen.Height = z.Height;
        Width = Math.Min(780, Math.Max(320, z.Width / AppTheme.Scale - 24));
        _q.Width = Math.Clamp(Width - 420, 130, 290);
        ((ScrollViewer)_nen.Children[0]).Margin = new Thickness(0, Math.Clamp(z.Height * 0.12, 12, 90), 0, 0);
    }
    private void RoiTrang(object? s, VisualTreeAttachmentEventArgs e) => Dong();
    public void Dong()
    {
        if (_nen is null) return;
        _owner.DetachedFromVisualTree -= RoiTrang;
        if (_lop is not null) { _lop.SizeChanged -= CoLop; _lop.Children.Remove(_nen); }
        _nen = null; if (ReferenceEquals(DangMo, this)) DangMo = null;
        if (_owner is TextBox t && t.IsEffectivelyVisible) { t.Text = ""; t.Focus(); }   // sẵn sàng gõ lô tiếp theo
    }
    private void MoModule(string tab) { var nav = MainWindow.Of(_owner); Dong(); nav?.OpenTab("m10", tab); }

    private async Task DocAsync()
    {
        try { await Ui.TaiTrang(_svc.Load); _loi = ""; }
        catch (Exception e) { _loi = "Không đọc được kết quả kháng sinh: " + e.Message; }
        _dangDoc = false;
        if (_theoLo) { VeLo(); if (_list.Count == 1 && _cur < 0 && (_q.Text ?? "").Trim().Length > 0) { _cur = 0; VeLo(); } }
        else VeKq();   // quy định có thể đã được sửa riêng
    }

    private void DoiKieu(bool theoLo)
    {
        _theoLo = theoLo; _q.IsVisible = theoLo;
        _tabLo.Classes.Set("on", theoLo); _tabCt.Classes.Set("on", !theoLo);
        if (theoLo) VeLo(); else VeChiTieu();
        var o = theoLo ? _q : _in[0];
        Dispatcher.UIThread.Post(() => { o.Focus(); o.CaretIndex = o.Text?.Length ?? 0; });
    }
    public void ChonKieu(bool theoLo) => DoiKieu(theoLo);

    // ------------------------------------------------------------------ vẽ

    private static TextBlock T(string s, IBrush? fg = null, double fs = 13, bool dam = false) =>
        new() { Text = s, Foreground = fg ?? Chu, FontSize = fs, FontWeight = dam ? FontWeight.Bold : FontWeight.Medium, VerticalAlignment = VerticalAlignment.Center };
    private static Control Nhans(string dat, double fs = 12)
    {
        var w = new WrapPanel { ItemSpacing = 4, LineSpacing = 3, VerticalAlignment = VerticalAlignment.Center };
        foreach (var (c, l) in KhangSinhTraNhanh.Nhan(dat))
            w.Children.Add(new Border { Background = Mau[l].Bg, CornerRadius = new CornerRadius(5), Padding = new Thickness(fs > 13 ? 11 : 7, fs > 13 ? 3 : 1), Child = T(c, Mau[l].Fg, fs, true) });
        return w;
    }
    private Control Chan(string trai, string nut, string tab)
    {
        var b = new Button { Content = nut, Classes = { "ghost" }, Foreground = TimChu }; b.Click += (_, _) => MoModule(tab); DockPanel.SetDock(b, Dock.Right);
        return new DockPanel { Margin = new Thickness(6, 6, 0, 0), Children = { b, T(trai, Phu, 12) } };
    }
    private static Grid Hang(params Control[] o)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("1.3*,95,2.5*,2.5*") };
        for (var i = 0; i < o.Length; i++) { o[i].Margin = new Thickness(8, 0, 4, 0); Grid.SetColumn(o[i], i); g.Children.Add(o[i]); }
        return g;
    }

    private void VeLo()
    {
        _body.Children.Clear();
        if (_dangDoc || _loi.Length > 0) { _list = new(); _body.Children.Add(new TextBlock { Text = _loi.Length > 0 ? _loi : "Đang đọc dữ liệu…", Foreground = Phu, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 14) }); return; }
        var q = (_q.Text ?? "").Trim();
        var kq = KhangSinhTraNhanh.Tim(_svc.Records, q, Max); _list = kq.Dong;
        if (_list.Count == 0) _body.Children.Add(new Border { Padding = new Thickness(8, 14), Child = T(_svc.Records.Count == 0 ? "Chưa có kết quả kháng sinh nào." : "Không có lô nào khớp.", Phu) });
        else
        {
            if (kq.GoiY.Length > 0) _body.Children.Add(new TextBlock { Text = kq.GoiY, Foreground = So, FontWeight = FontWeight.SemiBold, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(8, 4, 8, 8) });
            _body.Children.Add(new Border { Background = Nen2, Padding = new Thickness(0, 4), Child = Hang(T("Lô", dam: true, fs: 12), T("Ngày", dam: true, fs: 12), T("Kết quả lần 1", dam: true, fs: 12), T("Kiểm lại mới nhất", dam: true, fs: 12)) });
            for (var i = 0; i < _list.Count; i++)
            {
                var r = _list[i]; var n = i; var l2 = r.R.Lan2Latest;
                var lo = T(r.Batch, dam: true, fs: 14); lo.TextTrimming = TextTrimming.CharacterEllipsis; ToolTip.SetTip(lo, r.Batch);
                var h = new Border
                {
                    BorderBrush = Ke, BorderThickness = new Thickness(0, 1, 0, 0), Padding = new Thickness(0, 5), MinHeight = 30, Background = i == _cur ? TimNhat : Brushes.Transparent, Cursor = new Cursor(StandardCursorType.Hand),
                    Child = Hang(lo, T(Dmy(r.Date)), r.Dat.Length > 0 ? Nhans(r.Dat) : T("chưa có", Phu), l2 is null ? T("chưa có", Phu) : Str(l2["dat"]).Length > 0 ? Nhans(Str(l2["dat"])) : T("chưa rõ", Phu)),
                };
                h.PointerPressed += (_, e) => { e.Handled = true; _cur = _cur == n ? -1 : n; VeLo(); _q.Focus(); };
                _body.Children.Add(h);
                if (i == _cur) _body.Children.Add(ChiTiet(r));
            }
        }
        var con = kq.Tong > Max ? $"Còn {kq.Tong - Max:#,0} lô nữa" : $"{kq.Tong} lô";
        _body.Children.Add(Chan(con + (q.Length == 0 ? ", mới nhất trước" : "") + ". ↑ ↓ chọn, Enter xem chỉ tiêu", "Mở Kết quả kháng sinh", "Dữ liệu"));
    }

    private static Control ChiTiet(Row r)
    {
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("170,*,*,*,*,*,*,*") }; var y = 0;
        void O(Control c, int x) { if (x > 0) c.HorizontalAlignment = HorizontalAlignment.Center; Grid.SetRow(c, y); Grid.SetColumn(c, x); g.Children.Add(c); }
        void Dong(string ten, IReadOnlyDictionary<string, string> v)
        {
            y++; g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            O(T(ten, fs: 12.5), 0);
            for (var i = 0; i < Fields.Length; i++) { var s = v.GetValueOrDefault(Fields[i].Key) ?? ""; O(IsBlank(s) ? T("ND", Phu, 12.5) : T(s, So, 12.5, true), i + 1); }
        }
        g.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        for (var i = 0; i < Fields.Length; i++) O(T(Fields[i].Label, Phu, 12), i + 1);
        static string Kh(string a, string b) => b.Length > 0 ? a + " · " + b : a;
        if (r.R.HasLan1) Dong(Kh("Lần 1", r.KyHieu), r.Inputs);
        var ghi = new List<string>(); if (r.Note.Length > 0) ghi.Add("Ghi chú: " + r.Note);
        foreach (var l in r.R.Lan2.OrderBy(l => Str(l["date"]), StringComparer.Ordinal))
        {
            var lan = "Lần " + r.R.RoundOf(l);
            Dong(Kh(lan, Str(l["kyhieu"])), InputsOf(l["inputs"]));
            ghi.Add($"{lan} kiểm {Dmy(Str(l["date"]))}" + (Str(l["mau"]).Length > 0 ? ": " + Str(l["mau"]) : ""));
        }
        var s = new StackPanel { Spacing = 4, Children = { g } };
        if (ghi.Count > 0) s.Children.Add(new TextBlock { Text = string.Join("\n", ghi), Foreground = Phu, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        return new Border { Background = Nen2, Padding = new Thickness(8, 6), Child = s };
    }

    private void VeChiTieu()
    {
        _body.Children.Clear();
        var g = new Grid { ColumnDefinitions = new ColumnDefinitions("*,*,*,*,*,*,*"), ColumnSpacing = 6 };
        for (var i = 0; i < _in.Length; i++)
        {
            (_in[i].Parent as Panel)?.Children.Remove(_in[i]);
            _in[i].MinWidth = 0;
            var o = new StackPanel { Spacing = 2, Children = { T(Fields[i].Label, Phu, 12, true), _in[i] } }; Grid.SetColumn(o, i); g.Children.Add(o);
        }
        _body.Children.Add(g); _body.Children.Add(_kq);
        _body.Children.Add(Chan("Để trống là ND (không phát hiện)", "Mở Quy định kháng sinh", "Quy định kháng sinh"));
        VeKq();
    }
    private void VeKq()
    {
        var v = Fields.Select((f, i) => (f.Key, V: _in[i].Text ?? "")).ToDictionary(x => x.Key, x => x.V);
        var r = KetQuaChiTieu = _svc.Pick(v);
        if (r is null) { _kq.Child = new StackPanel { Spacing = 3, Children = { T("Không khớp quy định nào", fs: 14, dam: true), T("Kiểm tra lại số vừa nhập.", Phu, 12.5) } }; return; }
        var dau = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8 };
        if (!r.IsFail) dau.Children.Add(T("Đạt", fs: 15, dam: true));
        dau.Children.Add(Nhans(r.Dat, 15));
        _kq.Child = new StackPanel { Spacing = 5, Children = { dau, T($"Ký hiệu {r.KyHieu}, trường hợp {r.Stt}" + (v.Values.All(IsBlank) ? ". Tất cả chỉ tiêu đều ND" : ""), fs: 12.5) } };
    }
}
