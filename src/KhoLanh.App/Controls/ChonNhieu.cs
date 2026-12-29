using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.507: ô chọn được NHIỀU số (dãy, tầng…). Bấm mở bảng: tích 1 hoặc nhiều mục (bấm ô hay bấm tên đều được), không tích mục nào = tất cả.
/// Đóng bảng (Xong, bấm ra ngoài, Esc) mới báo <see cref="Changed"/> một lần. <see cref="Chon"/> rỗng = tất cả.
/// </summary>
public sealed class ChonNhieu : UserControl
{
    private readonly string _loai;
    private readonly Func<int, string> _ten;
    private readonly Func<IReadOnlyCollection<int>, string> _gon;
    private readonly Button _b = new() { VerticalAlignment = VerticalAlignment.Center, HorizontalContentAlignment = HorizontalAlignment.Left };
    private List<int> _items = new(), _chon = new();
    private List<CheckBox> _boxes = new();
    private CheckBox _all = null!;
    private Button _xong = null!;
    private Flyout? _fly;
    private bool _dangDat;

    /// <summary>Người dùng vừa đổi lựa chọn (không báo khi gọi <see cref="Dat"/>).</summary>
    public event Action? Changed;
    /// <summary>Các số đang chọn, tăng dần; rỗng = tất cả.</summary>
    public IReadOnlyList<int> Chon => _chon;
    public IReadOnlyList<int> Items => _items;
    public string Text => _b.Content as string ?? "";

    /// <param name="loai">Chữ thường: «dãy», «tầng».</param>
    /// <param name="ten">Tên 1 mục: 3 → «Dãy 03».</param>
    /// <param name="gon">Tên gọn của nhiều mục: «Dãy 01-03, 07».</param>
    public ChonNhieu(string loai, Func<int, string> ten, Func<IReadOnlyCollection<int>, string> gon)
    {
        _loai = loai; _ten = ten; _gon = gon;
        _b.MinWidth = 104;
        _b.Click += (_, _) => Mo();
        Content = _b; VerticalAlignment = VerticalAlignment.Center;
        Ve();
    }

    /// <summary>Đặt danh sách + lựa chọn, không báo <see cref="Changed"/>.</summary>
    public void Dat(IEnumerable<int> items, IEnumerable<int> chon) { _items = items.ToList(); _chon = Chuan(chon); Ve(); }
    private List<int> Chuan(IEnumerable<int> c) { var l = c.Where(_items.Contains).Distinct().OrderBy(x => x).ToList(); return l.Count == _items.Count ? new() : l; }
    private void Ve()
    {
        _b.Content = (_chon.Count == 0 ? "Tất cả " + _loai : _gon(_chon) is { Length: <= 16 } t ? t : $"{_chon.Count} {_loai}") + " ▾";
        ToolTip.SetTip(_b, _chon.Count == 0 ? $"Bấm để chọn 1 hoặc nhiều {_loai}" : string.Join(", ", _chon.Select(_ten)));
    }

    private void Mo()
    {
        if (_items.Count == 0 || _fly is { IsOpen: true }) return;
        // 1.514: bấm ô hay bấm tên đều là tích / bỏ tích, bảng không tự đóng (1.507 bấm tên = chỉ chọn mục đó rồi đóng → người dùng không chọn được nhiều).
        // Đang «Tất cả» thì các ô để trống: tích mục nào lấy mục đó, không phải bỏ tích từng ô.
        _boxes = _items.Select(n => new CheckBox { Content = _ten(n), IsChecked = _chon.Contains(n), Tag = n, MinWidth = 0, Margin = new Thickness(0, 0, 14, 0) }).ToList();
        _all = new CheckBox { Content = "Tất cả " + _loai, FontWeight = FontWeight.SemiBold };
        _xong = new Button { Content = "Xong", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Right };
        var grid = new UniformGrid { Columns = _items.Count > 24 ? 4 : _items.Count > 8 ? 3 : 2 };
        foreach (var cb in _boxes) { cb.IsCheckedChanged += (_, _) => { if (!_dangDat) Dem(); }; grid.Children.Add(cb); }
        _all.Click += (_, _) => { _dangDat = true; foreach (var x in _boxes) x.IsChecked = false; _dangDat = false; Dem(); };
        _xong.Click += (_, _) => _fly?.Hide();
        Dem();
        var hint = new TextBlock { Text = $"Tích 1 hoặc nhiều {_loai}, rồi bấm Xong.", Classes = { "muted" }, FontSize = 12, Tag = "keep" };
        var body = new StackPanel { Spacing = 6, Children = { hint, _all, new ScrollViewer { Content = grid, MaxHeight = 340 }, _xong } };
        _fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = body };
        _fly.Closed += (_, _) => Nhan();
        _fly.ShowAt(_b);
    }
    private void Dem()
    {
        _dangDat = true; _all.IsChecked = !_boxes.Any(x => x.IsChecked == true); _dangDat = false;
    }
    private void Nhan()
    {
        var l = _boxes.Where(x => x.IsChecked == true).Select(x => (int)x.Tag!).ToList();
        var moi = Chuan(l);
        if (moi.SequenceEqual(_chon)) return;
        _chon = moi; Ve(); Changed?.Invoke();
    }

    // --- công cụ chụp / tự kiểm
    internal void MoBang() => Mo();
    internal IReadOnlyList<CheckBox> O => _boxes;
    internal Button Xong => _xong;
    internal Flyout? Bang => _fly;
    internal void Tich(params int[] ds) { foreach (var x in _boxes) x.IsChecked = ds.Contains((int)x.Tag!); }
}
