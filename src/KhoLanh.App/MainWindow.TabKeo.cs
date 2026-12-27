using Avalonia;
using Avalonia.Animation;
using Avalonia.Controls;
using Avalonia.Media;

namespace KhoLanh.App;

/// <summary>
/// Kéo thẻ tab sang trái / phải để đổi thứ tự (người dùng yêu cầu 27/12/2026). Lúc kéo chỉ dời hình vẽ (không đổi danh sách con của thanh:
/// gỡ thẻ ra gắn lại là mất chuột đang giữ), thả chuột mới đổi <c>_tabKeys</c>. Tổng quan luôn đứng đầu. Kéo hẳn ra khỏi thanh = cửa sổ riêng.
/// </summary>
public partial class MainWindow
{
    private double _keoX;                                       // chỗ bấm chuột, tính trong TabPanel
    private int _doiCho = -1;                                   // chỗ sẽ thả (thứ tự trong các tab đang hiện); -1 = chưa kéo ngang
    private List<(Border Box, double X, double W)>? _oTab;      // vị trí các thẻ lúc bắt đầu kéo

    /// <param name="x">chuột trong TabPanel</param><param name="xKhung">chuột trong khung nhìn của thanh (để tự cuộn khi nhiều tab)</param>
    private void KeoNgang(Border box, double x, double xKhung)
    {
        if (_oTab is null)
        {
            if (Math.Abs(x - _keoX) < 8) return;                // rung tay khi bấm thì không tính là kéo
            _oTab = TabPanel.Children.OfType<Border>().Select(b => (b, b.Bounds.X, b.Bounds.Width)).ToList();
            box.ZIndex = 1;
        }
        var i = _oTab.FindIndex(o => o.Box == box);
        if (i < 0) { ThoiDoiCho(); return; }
        var dau = (string?)_oTab[0].Box.Tag == TabHome ? 1 : 0;
        var (_, x0, w) = _oTab[i];
        var trai = Math.Clamp(x0 + x - _keoX, _oTab[dau].X, Math.Max(_oTab[dau].X, _oTab[^1].X + _oTab[^1].W - w));
        _doiCho = ChoTha(_oTab.Select(o => (o.X, o.W)).ToList(), i, trai, dau);
        box.RenderTransform = new TranslateTransform(trai - x0, 0);
        var buoc = w + TabPanel.Spacing;
        for (var k = dau; k < _oTab.Count; k++)
            if (k != i) DoiHinh(_oTab[k].Box, k > i && k <= _doiCho ? -buoc : k < i && k >= _doiCho ? buoc : 0);
        if (xKhung < 24) TabScroll.Offset = new Vector(Math.Max(0, TabScroll.Offset.X - 12), 0);
        else if (xKhung > TabScroll.Bounds.Width - 24) TabScroll.Offset = new Vector(Math.Min(Math.Max(0, TabScroll.Extent.Width - TabScroll.Viewport.Width), TabScroll.Offset.X + 12), 0);
    }

    /// <summary>Thẻ thứ <paramref name="i"/> đang có mép trái ở <paramref name="trai"/> → chỗ sẽ thả. Tính theo MÉP thẻ vượt quá giữa thẻ bên cạnh
    /// (tính theo giữa thẻ thì thẻ dài không bao giờ qua được thẻ ngắn ở cuối thanh).</summary>
    internal static int ChoTha(IReadOnlyList<(double X, double W)> o, int i, double trai, int dau)
    {
        var phai = trai + o[i].W; var cho = i;
        while (cho + 1 < o.Count && phai > o[cho + 1].X + o[cho + 1].W / 2) cho++;
        if (cho == i) while (cho - 1 >= dau && trai < o[cho - 1].X + o[cho - 1].W / 2) cho--;
        return cho;
    }

    private static void DoiHinh(Border b, double dx)
    {
        if (b.RenderTransform is not TranslateTransform t)
        {
            if (dx == 0) return;
            b.RenderTransform = t = new TranslateTransform();
            if (Motion.Enabled) t.Transitions = new Transitions { new DoubleTransition { Property = TranslateTransform.XProperty, Duration = TimeSpan.FromMilliseconds(120) } };
        }
        if (t.X != dx) t.X = dx;
    }

    private void ThoiDoiCho()
    {
        foreach (var (b, _, _) in _oTab ?? new()) { b.RenderTransform = null; b.ZIndex = 0; }
        _oTab = null; _doiCho = -1;
    }

    /// <summary>Đưa tab tới chỗ thứ <paramref name="cho"/> trong các tab đang hiện, nhớ lại thứ tự.</summary>
    internal void DoiChoTab(string key, int cho)
    {
        var l = OpenTabs;
        if (key == TabHome || !l.Remove(key)) return;
        cho = Math.Clamp(cho, l.Contains(TabHome) ? 1 : 0, l.Count);
        _tabKeys.Remove(key);
        _tabKeys.Insert(cho < l.Count ? _tabKeys.IndexOf(l[cho]) : _tabKeys.Count, key);   // _tabKeys có thể còn module vừa mất quyền (không hiện)
        LuuTab(); PaintTabs();
    }
}
