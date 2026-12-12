using Avalonia;
using Avalonia.Animation;
using Avalonia.Animation.Easings;
using Avalonia.Controls;
using Avalonia.Controls.Presenters;
using Avalonia.Media;
using Avalonia.Media.Transformation;
using Avalonia.Styling;
using Avalonia.Threading;
using Avalonia.VisualTree;

namespace KhoLanh.App;

/// <summary>
/// 1.414: hiệu ứng chuyển cảnh nhẹ (người dùng chọn nhóm C «hiệu ứng» 11/12/2026): đổi trang = mờ dần + trượt lên 6 px (160 ms), đổi tab = mờ dần
/// (120 ms), mở hộp thoại = nội dung mờ dần (120 ms), nút đổi màu nền mượt khi rê chuột (100 ms). Chỉ là hiệu ứng hiện — không chờ, không chặn thao tác.
/// Tắt được theo tài khoản ở «Giao diện &amp; cỡ chữ» (settings <c>ui_anim:&lt;tk&gt;</c>, mặc định bật). Công cụ chụp màn hình đặt <see cref="ForceOff"/>.
/// </summary>
public static class Motion
{
    private static bool _enabled = true;
    /// <summary>Công cụ chụp / kiểm thử: luôn tắt (ảnh chụp ngay sau khi mở không được bắt giữa lúc mờ).</summary>
    public static bool ForceOff { get; set; }
    public static bool Enabled
    {
        get => _enabled && !ForceOff;
        set { _enabled = value; ApplyButtonStyle(); }
    }
    public static string Key(string user) => "ui_anim:" + user.ToLowerInvariant();

    private static readonly Easing Ease = new CubicEaseOut();
    private static Style? _buttonStyle;

    /// <summary>Gắn 1 lần lúc mở app: đổi tab (mọi TabControl) + mở cửa sổ hộp thoại + màu nút.</summary>
    public static void Install(Application app)
    {
        Avalonia.Controls.Primitives.SelectingItemsControl.SelectionChangedEvent.AddClassHandler<TabControl>((tc, e) =>
        {
            // SelectionChanged NỔI BỌT (danh sách / ComboBox bên trong tab) — chỉ nhận lần đổi tab của chính TabControl này
            if (!ReferenceEquals(e.Source, tc) || !Enabled || !tc.IsEffectivelyVisible) return;
            if (tc.GetVisualDescendants().OfType<ContentPresenter>().FirstOrDefault(p => p.Name == "PART_SelectedContentHost") is { } host) FadeIn(host, 120, slide: false);
        });
        Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) =>
        {
            if (!Enabled || w is MainWindow || w is LoginWindow) return;
            if (w.Content is Visual v) FadeIn(v, 120, slide: false);
        });
        _buttonStyle = new Style(x => x.OfType<Button>().Template().OfType<ContentPresenter>().Name("PART_ContentPresenter"))
        {
            Setters = { new Setter(Animatable.TransitionsProperty, new Transitions { new BrushTransition { Property = ContentPresenter.BackgroundProperty, Duration = TimeSpan.FromMilliseconds(100) } }) },
        };
        _app = app;
        ApplyButtonStyle();
    }
    private static Application? _app;
    private static void ApplyButtonStyle()
    {
        if (_app is null || _buttonStyle is null) return;
        var has = _app.Styles.Contains(_buttonStyle);
        if (Enabled && !has) _app.Styles.Add(_buttonStyle);
        else if (!Enabled && has) _app.Styles.Remove(_buttonStyle);
    }

    /// <summary>Hiện dần một phần giao diện (trang, nội dung tab, hộp thoại). Không bật hiệu ứng thì không làm gì.</summary>
    public static void FadeIn(Visual v, int ms = 160, bool slide = true)
    {
        if (!Enabled) return;
        // gọi lại khi lượt trước chưa xong (trang dựng lại ngay) → lượt trước đang giữ RenderTransform của chính nó: coi như chưa có
        var ownTransform = _running.TryGetValue(v, out var prev) && prev.Moved;
        // bỏ hiệu ứng cũ trước (còn Transitions thì đặt Opacity = 0 sẽ «mờ đi» thay vì nhảy về 0)
        v.Transitions = null;
        v.Opacity = 0;
        if (ownTransform) v.RenderTransform = null;
        var moved = slide && v.RenderTransform is null;
        if (!slide && ownTransform) moved = false;
        var tag = new Run(moved); _running.AddOrUpdate(v, tag);
        if (moved) v.RenderTransform = TransformOperations.Parse("translateY(6px)");
        var tr = new Transitions { new DoubleTransition { Property = Visual.OpacityProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = Ease } };
        if (moved) tr.Add(new TransformOperationsTransition { Property = Visual.RenderTransformProperty, Duration = TimeSpan.FromMilliseconds(ms), Easing = Ease });
        v.Transitions = tr;
        // đặt giá trị đích ở lượt sau (khung đầu vẽ với Opacity 0) → chạy hiệu ứng
        Dispatcher.UIThread.Post(() =>
        {
            // 1.417: máy chậm (CI) — lượt Background này có thể chạy SAU Done() → đừng đặt lại translateY(0) cho hiệu ứng đã gỡ
            if (!_running.TryGetValue(v, out var cur) || !ReferenceEquals(cur, tag)) { v.Opacity = 1; return; }
            v.Opacity = 1;
            if (moved) v.RenderTransform = TransformOperations.Parse("translateY(0px)");
        }, DispatcherPriority.Background);
        // xong thì gỡ hiệu ứng, trả lại như cũ (trang giữ sẵn mở lại không bị «mờ đi» khi đặt Opacity)
        void Done()
        {
            if (!_running.TryGetValue(v, out var t) || !ReferenceEquals(t, tag)) return;
            _running.Remove(v);
            v.Transitions = null; v.Opacity = 1;
            if (moved) v.RenderTransform = null;
        }
        _ = Task.Delay(ms + 120).ContinueWith(_ => Dispatcher.UIThread.Post(Done), TaskScheduler.Default);
    }
    private sealed record Run(bool Moved);
    private static readonly System.Runtime.CompilerServices.ConditionalWeakTable<Visual, Run> _running = new();
}
