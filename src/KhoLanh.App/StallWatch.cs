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

    public static void Start()
    {
        if (Interlocked.Exchange(ref _started, 1) == 1) return;
        var t = new Thread(Loop) { IsBackground = true, Name = "StallWatch", Priority = ThreadPriority.BelowNormal };
        t.Start();
    }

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
                string ops = "";
                Dispatcher.UIThread.Post(() => acked.Set(), DispatcherPriority.Background);
                var warned = false;
                while (!acked.Wait(250))
                {
                    if (!warned && sw.ElapsedMilliseconds >= 1500) { ops = Perf.ActiveOps(); warned = true; }   // ghi lại việc nền đang chạy NGAY lúc đứng
                }
                var ms = sw.ElapsedMilliseconds;
                if (ms < Perf.SlowMs) continue;
                if (ops.Length == 0) ops = Perf.ActiveOps();
                Perf.Record("Giao diện đứng",
                    $"sau khi mở {(int)up.Elapsed.TotalSeconds} s · việc nền: {(ops.Length == 0 ? "(không có việc đo)" : ops)} · GC2 +{GC.CollectionCount(2) - g2}, GC dừng {GC.GetTotalPauseDuration().TotalMilliseconds - gp:0} ms", ms);
            }
            catch { /* theo dõi lỗi thì thôi, không ảnh hưởng app */ }
        }
    }
}
