using System.Diagnostics;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Threading;
using KhoLanh.Core.Data;
using KhoLanh.Core.Services;

namespace KhoLanh.App;

/// <summary>
/// 1.487: mỗi nơi lưu dữ liệu chỉ chạy MỘT app (trước chỉ máy chủ có, 1.129). Bấm mở lần nữa → hiện lại cửa sổ đang chạy.
/// App đang chạy mà không trả lời (đang bận / treo) → hỏi chờ hay đóng app cũ. Đang thay file cập nhật → nhường tiến trình phụ mở app.
/// </summary>
internal static class MotCuaSo
{
    private static EventWaitHandle? _hien, _da;
    private const int ChoTraLoiMs = 6000;
    /// <summary>Avalonia đã dựng xong (chưa xong mà gọi Dispatcher từ luồng khác thì hỏng luồng giao diện).</summary>
    public static readonly ManualResetEventSlim SanSang = new();

    /// <summary>Gọi đầu <c>Main</c>. False = đã có app lo (tiến trình này thoát luôn).</summary>
    public static bool DuocChay()
    {
        if (!OperatingSystem.IsWindows()) return true;
        try
        {
            if (AppUpdater.ExePath is { } exe && NhuongTienTrinhPhu(exe)) return false;
            return Giu();
        }
        catch { return true; }   // không tạo được khóa: mở như thường, không chặn người dùng
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool NhuongTienTrinhPhu(string exe)
    {
        static bool DangThay(string e) { if (!Mutex.TryOpenExisting(UpdateScript.LockName(e), out var m)) return false; m.Dispose(); return true; }
        if (!DangThay(exe)) return false;
        var co = UpdateScript.FlagOf(exe);
        File.WriteAllText(co, "1");
        if (DangThay(exe)) return true;   // tiến trình phụ chưa nhả khóa → chắc chắn sẽ thấy dấu và mở app
        // vừa xong đúng lúc này: giành lại dấu; không còn dấu = tiến trình phụ đã mở app rồi
        var rieng = co + "." + Environment.ProcessId;
        try { File.Move(co, rieng); } catch (FileNotFoundException) { return true; }
        try { File.Delete(rieng); } catch { }
        return false;
    }

    [System.Runtime.Versioning.SupportedOSPlatform("windows")]
    private static bool Giu()
    {
        var ma = UpdateScript.Ma(Path.GetFullPath(new DataLocation().Resolve()));
        var hien = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\KhoLanh.HienCuaSo." + ma, out var moi);
        var da = new EventWaitHandle(false, EventResetMode.AutoReset, @"Local\KhoLanh.DaHien." + ma);
        if (!moi)
        {
            da.Reset();
            try { AllowSetForegroundWindow(-1); } catch { }
            hien.Set();
            if (da.WaitOne(ChoTraLoiMs)) { hien.Dispose(); da.Dispose(); return false; }
            var cu = AppCu();
            if (cu.Count > 0)
            {
                const uint YesNo = 4, Warn = 0x30, Top = 0x40000, Fg = 0x10000;
                var r = MessageBoxW(IntPtr.Zero, "Kho Lạnh đang mở nhưng đang bận nên chưa hiện lên được.\n\n• Yes: chờ thêm, app sẽ tự hiện khi xong việc.\n• No: đóng app đang bận và mở lại (phần chưa lưu sẽ mất).", "Kho Lạnh", YesNo | Warn | Top | Fg);
                if (r != 7) return false;
                KhoLanh.Core.TroLy.PhienLog.TatBoi(new DataLocation().Resolve(), "app đang bận, người dùng chọn đóng để mở lại");
                foreach (var p in cu) try { p.Kill(); p.WaitForExit(5000); } catch { }
            }
            hien.Reset();
        }
        _hien = hien; _da = da;
        new Thread(() =>
        {
            try { while (hien.WaitOne() && ReferenceEquals(_hien, hien)) { SanSang.Wait(); Dispatcher.UIThread.Post(() => { HienLen(); try { da.Set(); } catch { } }); } }
            catch { /* đã đóng */ }
        }) { IsBackground = true, Name = "KhoLanh.MotCuaSo" }.Start();
        return true;
    }

    private static List<Process> AppCu()
    {
        var o = new List<Process>();
        using var me = Process.GetCurrentProcess();
        foreach (var p in Process.GetProcessesByName(me.ProcessName))
            if (p.Id != me.Id && p.SessionId == me.SessionId && CungFile(p)) o.Add(p); else p.Dispose();
        return o;
    }

    private static bool CungFile(Process p)
    {
        try { return string.Equals(p.MainModule?.FileName, Environment.ProcessPath, StringComparison.OrdinalIgnoreCase); } catch { return false; }
    }

    private static void HienLen()
    {
        if (ChayAn.CoCuaSo) { ChayAn.ShowMain(); return; }
        var w = (Application.Current?.ApplicationLifetime as IClassicDesktopStyleApplicationLifetime)?.MainWindow;
        if (w is null) return;
        try { w.Show(); if (w.WindowState == WindowState.Minimized) w.WindowState = WindowState.Normal; w.Activate(); } catch { /* cửa sổ vừa đóng */ }
    }

    /// <summary>App bắt đầu thoát: lần mở mới không chờ tiến trình đang tắt này.</summary>
    public static void Nha()
    {
        var h = Interlocked.Exchange(ref _hien, null); if (h is null) return;
        try { h.Set(); } catch { }
        var d = Interlocked.Exchange(ref _da, null);
        // để luồng chờ thoát rồi mới đóng (đóng ngay thì tên vẫn bị giữ tới khi luồng tỉnh)
        _ = Task.Delay(50).ContinueWith(_ => { try { h.Dispose(); d?.Dispose(); } catch { } });
    }

    [DllImport("user32.dll")] private static extern bool AllowSetForegroundWindow(int pid);
    [DllImport("user32.dll", CharSet = CharSet.Unicode)] private static extern int MessageBoxW(IntPtr hWnd, string text, string caption, uint type);
}
