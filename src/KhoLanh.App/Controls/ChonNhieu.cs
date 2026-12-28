using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Layout;
using Avalonia.Media;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.507: ô chọn được NHIỀU số (dãy, tầng…). Bấm mở bảng: tích ô = chọn nhiều, bấm tên = chỉ chọn mục đó rồi đóng.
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
        _boxes = _items.Select(n => new CheckBox { IsChecked = _chon.Count == 0 || _chon.Contains(n), MinWidth = 0, Tag = n, VerticalAlignment = VerticalAlignment.Center }).ToList();
        _all = new CheckBox { Content = "Tất cả " + _loai, FontWeight = FontWeight.SemiBold };
        _xong = new Button { Content = "Xong", Classes = { "primary" }, HorizontalAlignment = HorizontalAlignment.Right };
        var grid = new UniformGrid { Columns = _items.Count > 24 ? 4 : _items.Count > 8 ? 3 : 2 };
        foreach (var cb in _boxes)
        {
            var n = (int)cb.Tag!;
            var only = new Button { Content = _ten(n), Classes = { "ghost" }, Padding = new Thickness(6, 3), VerticalAlignment = VerticalAlignment.Center };
            ToolTip.SetTip(only, "Chỉ chọn " + _ten(n));
            only.Click += (_, _) => { _dangDat = true; foreach (var x in _boxes) x.IsChecked = ReferenceEquals(x, cb); _dangDat = false; _fly?.Hide(); };
            cb.IsCheckedChanged += (_, _) => { if (!_dangDat) Dem(); };
            grid.Children.Add(new StackPanel { Orientation = Orientation.Horizontal, Children = { cb, only } });
        }
        _all.Click += (_, _) => { var on = _all.IsChecked == true; _dangDat = true; foreach (var x in _boxes) x.IsChecked = on; _dangDat = false; Dem(); };
        _xong.Click += (_, _) => _fly?.Hide();
        Dem();
        var hint = new TextBlock { Text = $"Tích ô để chọn nhiều {_loai}. Bấm tên để chỉ chọn {_loai} đó.", Classes = { "muted" }, FontSize = 12, Tag = "keep" };
        var body = new StackPanel { Spacing = 6, Children = { hint, _all, new ScrollViewer { Content = grid, MaxHeight = 340 }, _xong } };
        _fly = new Flyout { Placement = PlacementMode.BottomEdgeAlignedLeft, Content = body };
        _fly.Closed += (_, _) => Nhan();
        _fly.ShowAt(_b);
    }
    private void Dem()
    {
        var n = _boxes.Count(x => x.IsChecked == true);
        _dangDat = true; _all.IsChecked = n == _boxes.Count ? true : n == 0 ? false : null; _dangDat = false;
        _xong.IsEnabled = n > 0;
    }
    private void Nhan()
    {
        var l = _boxes.Where(x => x.IsChecked == true).Select(x => (int)x.Tag!).ToList();
        if (l.Count == 0) return;   // bỏ hết tích rồi đóng → giữ lựa chọn cũ
        var moi = Chuan(l);
        if (moi.SequenceEqual(_chon)) return;
        _chon = moi; Ve(); Changed?.Invoke();
    }

    // --- công cụ chụp / tự kiểm
    internal void MoBang() => Mo();
    internal Flyout? Bang => _fly;
    internal void Tich(params int[] ds) { foreach (var x in _boxes) x.IsChecked = ds.Contains((int)x.Tag!); }
}
