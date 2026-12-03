using System.Threading;

namespace KhoLanh.Core.Services;

/// <summary>
/// 1.287: việc nền nặng (Trợ lý quét, tính số Danh mục…) chạy ở ưu tiên thấp để không tranh CPU với giao diện lúc mới mở app.
/// Dùng <c>using (LowPriority.Scope()) { … }</c> trong đoạn ĐỒNG BỘ (thread pool trả luồng về Normal khi xong).
/// </summary>
public static class LowPriority
{
    public static IDisposable Scope()
    {
        var t = Thread.CurrentThread; var old = t.Priority;
        try { if (old > ThreadPriority.BelowNormal) t.Priority = ThreadPriority.BelowNormal; } catch { }
        return new Restore(t, old);
    }
    private sealed class Restore(Thread t, ThreadPriority old) : IDisposable
    {
        public void Dispose() { try { t.Priority = old; } catch { } }
    }
}
