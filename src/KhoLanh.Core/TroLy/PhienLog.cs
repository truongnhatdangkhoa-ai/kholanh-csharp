using System.Diagnostics;
using System.Globalization;
using System.Text.Json;

namespace KhoLanh.Core.TroLy;

/// <summary>
/// 1.487 — <c>logs/phien.log</c>: mỗi lần mở / đóng app một dòng, để biết app «dis» là do đâu. Trong lúc chạy, trạng thái gần nhất nằm ở
/// <c>logs/phien-dang-chay.json</c> (xóa khi thoát đúng cách); lần mở sau còn thấy file đó mà tiến trình không còn → ghi «TẮT BẤT THƯỜNG» kèm lúc đó
/// giao diện có đang đứng không, đứng bao lâu, việc nền nào đang chạy. Không bao giờ ném lỗi ra ngoài.
/// </summary>
public static class PhienLog
{
    public const string FileName = "phien.log", StateName = "phien-dang-chay.json";
    private const long Max = 500_000;
    public sealed class State
    {
        public int Pid { get; set; }
        public string Ban { get; set; } = "";
        public DateTime Mo { get; set; }
        public DateTime Nhip { get; set; }
        /// <summary>Giao diện đã đứng bao nhiêu giây ở nhịp cuối (0 = bình thường).</summary>
        public int Dung { get; set; }
        public string Viec { get; set; } = "";
        public string Loi { get; set; } = "";
    }

    private static readonly object Khoa = new();
    private static State? _st; private static string _dir = "";

    /// <summary>Gọi khi mở app. Trả câu mô tả lần trước nếu lần trước tắt bất thường (null = lần trước thoát đúng cách).</summary>
    public static string? Mo(string dataDir, string ban, string lyDo = "", Func<State, bool>? conChay = null)
    {
        lock (Khoa)
        {
            try
            {
                _dir = Path.Combine(dataDir, "logs"); Directory.CreateDirectory(_dir);
                string? truoc = null;
                var f = Path.Combine(_dir, StateName);
                if (File.Exists(f))
                {
                    State? old = null;
                    try { old = JsonSerializer.Deserialize<State>(File.ReadAllText(f)); } catch { /* ghi dở lúc mất điện */ }
                    if (old is null) truoc = "không đọc được trạng thái lần trước";
                    else if (!(conChay ?? ConChay)(old)) truoc = MoTa(old);
                    if (truoc is not null) Ghi("TẮT BẤT THƯỜNG", old?.Ban ?? "", truoc);
                }
                _st = new State { Pid = Environment.ProcessId, Ban = ban, Mo = DateTime.Now, Nhip = DateTime.Now };
                Luu();
                Ghi("MỞ", ban, lyDo);
                return truoc;
            }
            catch { return null; }
        }
    }

    public static string MoTa(State s) =>
        $"mở lúc {T(s.Mo)}, nhịp cuối {T(s.Nhip)} · "
        + (s.Loi.Length > 0 ? "văng vì lỗi phần mềm: " + s.Loi
            : s.Dung > 0 ? $"giao diện đang ĐỨNG {s.Dung} giây (bị đóng khi không phản hồi)"
            : "giao diện đang bình thường (văng không kịp ghi lỗi, bị tắt ngang hoặc mất điện)")
        + (s.Viec.Length > 0 ? " · việc đang chạy: " + s.Viec : "");

    /// <summary>Nhịp từ luồng theo dõi giao diện: <paramref name="dung"/> = số giây giao diện đang đứng.</summary>
    public static void Nhip(int dung, string viec)
    {
        lock (Khoa) { if (_st is null) return; _st.Nhip = DateTime.Now; _st.Dung = dung; _st.Viec = viec; Luu(); }
    }

    public static void LoiVang(Exception e)
    {
        lock (Khoa) { if (_st is null) return; _st.Nhip = DateTime.Now; _st.Loi = e.GetType().Name + ": " + e.Message; Luu(); }
    }

    /// <summary>Thoát đúng cách (chỉ lần gọi đầu có tác dụng).</summary>
    public static void Dong(string lyDo)
    {
        lock (Khoa)
        {
            if (_st is null) return;
            var ban = _st.Ban; _st = null;
            Ghi("ĐÓNG", ban, lyDo);
            try { File.Delete(Path.Combine(_dir, StateName)); } catch { }
        }
    }

    private static bool ConChay(State s)
    {
        if (s.Pid == Environment.ProcessId) return false;   // Windows cấp lại đúng số cũ cho lần mở này
        try { using var p = Process.GetProcessById(s.Pid); return !p.HasExited && Math.Abs((p.StartTime - s.Mo).TotalMinutes) < 5; }
        catch { return false; }
    }

    private static string T(DateTime d) => d.ToString("yyyy-MM-dd HH:mm:ss", CultureInfo.InvariantCulture);
    private static void Luu() { try { File.WriteAllText(Path.Combine(_dir, StateName), JsonSerializer.Serialize(_st)); } catch { } }
    private static void Ghi(string viec, string ban, string chiTiet)
    {
        try
        {
            var f = Path.Combine(_dir, FileName);
            if (File.Exists(f) && new FileInfo(f).Length > Max) File.Move(f, f + ".cu", true);
            File.AppendAllText(f, $"{T(DateTime.Now)}\t{viec}\t{ban}\t{chiTiet.Replace('\n', ' ').Replace('\r', ' ')}\n");
        }
        catch { }
    }
}
