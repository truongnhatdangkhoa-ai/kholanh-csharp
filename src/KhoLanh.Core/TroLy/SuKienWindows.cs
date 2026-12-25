using System.Diagnostics;
using System.Globalization;
using System.Text;
using System.Xml.Linq;

namespace KhoLanh.Core.TroLy;

/// <summary>1.493: lỗi văng / treo của KhoLanh.exe trong Nhật ký sự kiện Windows (Application) — loại lỗi mà app không kịp tự ghi (văng ở thư viện đồ họa, tràn ngăn xếp…).</summary>
public static class SuKienWindows
{
    public record Muc(DateTime Luc, string MoTa);

    /// <summary>Chạy wevtutil (có sẵn trong Windows, không cần quyền quản trị). Ném lỗi nếu không đọc được — khác với «đọc được mà không có lỗi».</summary>
    public static string Hoi(DateTime tu)
    {
        var q = "*[System[Provider[@Name='Application Error' or @Name='Application Hang' or @Name='.NET Runtime'] and TimeCreated[@SystemTime>='"
            + tu.ToUniversalTime().ToString("yyyy-MM-ddTHH:mm:ss.000Z", CultureInfo.InvariantCulture) + "']]]";
        var psi = new ProcessStartInfo(Path.Combine(Environment.SystemDirectory, "wevtutil.exe"), $"qe Application /rd:true /c:300 /f:xml /uni:true \"/q:{q}\"")
        { UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, StandardOutputEncoding = Encoding.Unicode };
        using var p = Process.Start(psi) ?? throw new InvalidOperationException("không chạy được wevtutil");
        var doc = p.StandardOutput.ReadToEndAsync();
        if (!p.WaitForExit(20000)) { try { p.Kill(); } catch { } throw new TimeoutException("wevtutil quá 20 giây"); }
        var s = doc.GetAwaiter().GetResult();
        if (p.ExitCode != 0) throw new InvalidOperationException("wevtutil mã " + p.ExitCode);
        return s;
    }

    public static List<Muc> Doc(string xml, string exe = "KhoLanh.exe")
    {
        var goc = XElement.Parse("<r>" + xml.Trim().TrimStart('\uFEFF') + "</r>");
        var o = new List<Muc>();
        foreach (var e in goc.Elements())
        {
            XElement? Con(XElement? x, string n) => x?.Elements().FirstOrDefault(c => c.Name.LocalName == n);
            var sys = Con(e, "System"); var d = Con(e, "EventData")?.Elements().Select(x => x.Value.Trim()).ToList() ?? new();
            if (!d.Any(x => x.Contains(exe, StringComparison.OrdinalIgnoreCase))) continue;
            if (!DateTime.TryParse(Con(sys, "TimeCreated")?.Attribute("SystemTime")?.Value, CultureInfo.InvariantCulture, DateTimeStyles.AdjustToUniversal | DateTimeStyles.AssumeUniversal, out var utc)) continue;
            var ten = Con(sys, "Provider")?.Attribute("Name")?.Value ?? "";
            string O(int i) => i < d.Count ? d[i] : "?";
            var gon = string.Join(" ", string.Join(" ", d).Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
            o.Add(new Muc(utc.ToLocalTime(), ten switch
            {
                "Application Error" => $"VĂNG trong {O(3)} {O(4)}, mã {O(6)}, vị trí {O(7)}",
                "Application Hang" => "TREO, Windows đóng app",
                _ => "VĂNG (.NET): " + (gon.Length > 600 ? gon[..600] + "…" : gon),
            }));
        }
        return o.OrderBy(x => x.Luc).ToList();
    }
}
