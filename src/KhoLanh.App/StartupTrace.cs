using System.Diagnostics;
using Avalonia.Controls.ApplicationLifetimes;

namespace KhoLanh.App;

/// <summary>
/// 1.412: đo từng chặng lúc MỞ APP (ms tính từ lúc tiến trình chạy): khung giao diện → mở dữ liệu → LAN → khung đăng nhập
/// (→ cửa sổ chính → trang đầu đã vẽ). Dùng cho bước đo khởi động trên Windows ở CI: biến môi trường <see cref="EnvVar"/> = đường dẫn file
/// kết quả → hiện khung đăng nhập xong thì ghi file rồi thoát; thêm <see cref="EnvLogin"/>=1 thì tự đăng nhập tài khoản thử và đo tới khi trang
/// đầu vẽ xong. Không đặt biến thì chỉ ghi nhớ các mốc (Trợ lý › Hiệu năng vẫn dùng mốc «Mở app» như cũ).
/// </summary>
internal static class StartupTrace
{
    public const string EnvVar = "KHOLANH_DO_KHOI_DONG", EnvLogin = "KHOLANH_DO_KHOI_DONG_DN";
    private static readonly List<(string Label, double Ms)> _marks = new();
    private static DateTime? _start;

    public static string? OutFile => Environment.GetEnvironmentVariable(EnvVar) is { Length: > 0 } f ? f : null;
    public static bool AutoLogin => OutFile is not null && Environment.GetEnvironmentVariable(EnvLogin) == "1";

    public static double SinceStart()
    {
        try { _start ??= Process.GetCurrentProcess().StartTime; return (DateTime.Now - _start.Value).TotalMilliseconds; }
        catch { return 0; }
    }

    public static void Mark(string label) { lock (_marks) _marks.Add((label, SinceStart())); if (OutFile is not null) Console.Error.WriteLine($"[do] {label} {SinceStart():0}"); }

    public static IReadOnlyList<(string Label, double Ms)> Marks { get { lock (_marks) return _marks.ToList(); } }

    /// <summary>Ghi các mốc vào file đo (dạng «nhãn<TAB>ms» mỗi dòng) rồi thoát app. Không ở chế độ đo thì không làm gì.</summary>
    public static void FinishAndExit(IClassicDesktopStyleApplicationLifetime desktop)
    {
        if (OutFile is not { } f) return;
        try { File.WriteAllLines(f, Marks.Select(m => $"{m.Label}\t{m.Ms:0}")); } catch { /* thư mục đo không ghi được */ }
        try { desktop.Shutdown(); } catch { }
    }
}
