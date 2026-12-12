using System.Diagnostics;
using Avalonia.Threading;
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
    }

    private static string Ctx() { try { return Context?.Invoke() ?? ""; } catch { return ""; } }

    private static void Loop()
    {
        var up = Stopwatch.StartNew();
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
                var warned = false;
                while (!acked.Wait(250))
                {
                    if (!warned && sw.ElapsedMilliseconds >= 1500) { ops = Perf.ActiveOps(); ctx = Ctx(); warned = true; }   // ghi lại việc nền đang chạy NGAY lúc đứng
                }
                var ms = sw.ElapsedMilliseconds;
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
