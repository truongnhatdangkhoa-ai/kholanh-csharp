using System.Diagnostics;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Primitives;
using Avalonia.Input;
using Avalonia.Interactivity;
using Avalonia.Threading;
using Avalonia.VisualTree;
using KhoLanh.Core.TroLy;

namespace KhoLanh.App;

/// <summary>
/// 1.287: theo dõi giao diện bị ĐỨNG (luồng giao diện không trả lời ≥ <see cref="Perf.SlowMs"/>) và ghi vào <c>logs/cham.log</c> thao tác
/// "Giao diện đứng" kèm việc nền đang chạy (<see cref="Perf.ActiveOps"/>), số lần GC thế hệ 2 + thời gian GC dừng trong lúc đứng.
/// Trợ lý hệ thống › Thao tác chậm sẽ thấy; khi người dùng báo "app lag lúc mới mở" thì xem dòng này để biết việc nào gây ra.
/// </summary>
internal static class StallWatch
{
    private static int _started;
    /// <summary>1.415: ngữ cảnh giao diện lúc đứng (trang đang mở, mở được bao lâu) — MainWindow gán; đọc từ luồng theo dõi nên chỉ đọc biến đơn.</summary>
    public static Func<string>? Context;

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        var t = new Thread(Loop) { IsBackground = true, Name = "StallWatch", Priority = ThreadPriority.BelowNormal };
        t.Start();
        // 1.428: nhớ thao tác cuối của người dùng (bấm / phím, mọi cửa sổ) — cham.log 13/12/2026 đứng 9 s ở Lịch xuất «không có việc đo», không biết vừa bấm gì
        try
        {
            InputElement.PointerPressedEvent.AddClassHandler<Window>((_, e) => Note("bấm " + Describe(e.Source)), RoutingStrategies.Tunnel, handledEventsToo: true);
            InputElement.KeyDownEvent.AddClassHandler<Window>((_, e) => { if (e.Key is not (Key.LeftCtrl or Key.RightCtrl or Key.LeftShift or Key.RightShift or Key.LeftAlt or Key.RightAlt)) Note("phím " + (e.KeyModifiers == KeyModifiers.None ? "" : e.KeyModifiers + "+") + e.Key); }, RoutingStrategies.Tunnel, handledEventsToo: true);
        }
        catch { /* không gắn được thì thôi */ }
    }

    private static volatile string _last = "";
    private static long _lastAt;
    private static void Note(string what) { _last = what; Interlocked.Exchange(ref _lastAt, Stopwatch.GetTimestamp()); }

    /// <summary>Thao tác cuối + cách đây bao lâu (đọc từ luồng theo dõi), rỗng nếu chưa có.</summary>
    internal static string LastAction()
    {
        var w = _last; if (w.Length == 0) return "";
        var s = Stopwatch.GetElapsedTime(Interlocked.Read(ref _lastAt)).TotalSeconds;
        return $"thao tác cuối: {w} ({s:0.0} s trước)";
    }

    /// <summary>Mô tả ngắn chỗ vừa bấm: chữ của nút / tab / mục menu gần nhất, không có thì tên loại control.</summary>
    internal static string Describe(object? src)
    {
        try
        {
            for (var v = src as Visual; v is not null; v = v.GetVisualParent())
            {
                string? text = v switch
                {
                    Button or TabItem or MenuItem or ToggleButton or ComboBox or CheckBox or ListBoxItem => (v as ContentControl)?.Content as string ?? (v as HeaderedSelectingItemsControl)?.Header as string ?? (v as HeaderedContentControl)?.Header as string ?? FirstText(v),
                    TextBox tb => "ô nhập" + (string.IsNullOrEmpty(tb.PlaceholderText) ? "" : " «" + tb.PlaceholderText + "»"),
                    _ => null,
                };
                if (text is null) continue;
                var kind = v switch { TabItem => "tab", MenuItem => "menu", TextBox => "", ComboBox => "ô chọn", CheckBox => "ô tích", ListBoxItem => "dòng", _ => "nút" };
                text = text.Replace('\n', ' ').Trim(); if (text.Length > 40) text = text[..40] + "…";
                return kind.Length == 0 ? text : $"{kind} «{text}»";
            }
            if (src is Visual sv && sv.GetVisualAncestors().FirstOrDefault(a => a.GetType().Name == "SheetGrid") is not null) return "bảng";
            return src?.GetType().Name ?? "?";
        }
        catch { return "?"; }
    }
    private static string? FirstText(Visual v) => v.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text).FirstOrDefault(t => !string.IsNullOrWhiteSpace(t)) ?? "";

    private static string Ctx()
    {
        string a = "", b = "";
        try { a = Context?.Invoke() ?? ""; } catch { }
        try { b = LastAction(); } catch { }
        return a.Length == 0 ? b : b.Length == 0 ? a : a + " · " + b;
    }

    private static void Loop()
    {
        var up = Stopwatch.StartNew(); var nhip = Stopwatch.StartNew();
        while (true)
        {
            try
            {
                Thread.Sleep(500);
                var acked = new ManualResetEventSlim(false);
                var sw = Stopwatch.StartNew();
                var g2 = GC.CollectionCount(2); var gp = GC.GetTotalPauseDuration().TotalMilliseconds;
                string ops = "", ctx = "";
                Dispatcher.UIThread.Post(() => acked.Set(), DispatcherPriority.Background);
                var warned = false; long ghi = 0;
                while (!acked.Wait(250))
                {
                    if (!warned && sw.ElapsedMilliseconds >= 1500) { ops = Perf.ActiveOps(); ctx = Ctx(); warned = true; ghi = sw.ElapsedMilliseconds; PhienLog.Nhip((int)(ghi / 1000), ops + (ctx.Length > 0 ? " · " + ctx : "")); }   // ghi lại việc nền đang chạy NGAY lúc đứng
                    else if (warned && sw.ElapsedMilliseconds - ghi >= 5000) { ghi = sw.ElapsedMilliseconds; PhienLog.Nhip((int)(ghi / 1000), Perf.ActiveOps() + (ctx.Length > 0 ? " · " + ctx : "")); }
                }
                var ms = sw.ElapsedMilliseconds;
                if (warned || nhip.ElapsedMilliseconds >= 30_000) { nhip.Restart(); PhienLog.Nhip(0, Perf.ActiveOps()); }   // 1.487: nhịp 30 giây / hết đứng
                if (ms < Perf.SlowMs) continue;
                if (ops.Length == 0) ops = Perf.ActiveOps();
                if (ctx.Length == 0) ctx = Ctx();
                Perf.Record("Giao diện đứng",
                    $"sau khi mở {(int)up.Elapsed.TotalSeconds} s · việc nền: {(ops.Length == 0 ? "(không có việc đo)" : ops)} · GC2 +{GC.CollectionCount(2) - g2}, GC dừng {GC.GetTotalPauseDuration().TotalMilliseconds - gp:0} ms" + (ctx.Length > 0 ? " · " + ctx : ""), ms);
            }
            catch { /* theo dõi lỗi thì thôi, không ảnh hưởng app */ }
        }
    }
}
