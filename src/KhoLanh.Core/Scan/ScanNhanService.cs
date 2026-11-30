using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core.LuuTru;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Scan;

/// <summary>
/// 1.224: NHẬN ẢNH / PDF SCAN TỪ ĐIỆN THOẠI qua Google Drive cá nhân (cùng đăng nhập Google của Lưu trữ cá nhân / Sao lưu).
/// Thư mục <c>KhoLanh_Scan</c> ở gốc Drive; điện thoại tải lên, PC liệt kê → tải về → chuyển vào <c>Da_nhan</c> (không nhận trùng).
/// Điện thoại KHÔNG đăng nhập Google riêng: PC hiện mã QR <c>KLSCAN1:…</c> chứa Client OAuth + refresh token (cùng tài khoản Google) + mã thư mục —
/// cùng Client nên quyền drive.file thấy chung file của nhau. Mã chỉ đi từ màn hình PC sang camera điện thoại, không qua Sheet / Apps Script.
/// </summary>
public sealed class ScanNhanService
{
    public const string Folder = "KhoLanh_Scan", DoneFolder = "Da_nhan", Prefix = "KLSCAN1:";
    private readonly LuuTruService _lt;
    public ScanNhanService(LuuTruService lt) { _lt = lt; }

    public sealed record Item(string Id, string Name, long Size, DateTime Modified);

    public bool Linked => _lt.Config.Linked;
    public string Email => _lt.Config.Email;

    private async Task<(string Access, string Dir, string Done)> OpenAsync(CancellationToken ct)
    {
        var cfg = _lt.Config;
        if (!cfg.Linked) throw new BusinessException("Chưa đăng nhập Google — vào Hệ thống › Đồng bộ & sao lưu hoặc Công cụ › Lưu trữ cá nhân để đăng nhập Gmail của bạn.");
        if (_lt.EnsureClient is { } ec) { try { await ec(ct); } catch { /* thiếu mạng: dùng Client đã có */ } }
        if (!_lt.Client.Ok) throw new BusinessException("Máy chưa có Client ID Google — nhập ở Công cụ › Lưu trữ cá nhân (hoặc đăng nhập Gmail ở Hệ thống › Đồng bộ & sao lưu).");
        var access = await _lt.Google.AccessAsync(_lt.Client, Secret.Unprotect(cfg.Refresh), ct);
        var dir = await _lt.Google.EnsureFolderAsync(access, "root", Folder, ct);
        var done = await _lt.Google.EnsureFolderAsync(access, dir, DoneFolder, ct);
        return (access, dir, done);
    }

    /// <summary>Mã ghép cho điện thoại (hiện thành QR trên màn hình PC).</summary>
    public async Task<string> PairCodeAsync(CancellationToken ct = default)
    {
        var (_, dir, _) = await OpenAsync(ct);
        var cfg = _lt.Config; var c = _lt.Client;
        var o = new JsonObject { ["c"] = c.Id, ["s"] = c.Secret, ["r"] = Secret.Unprotect(cfg.Refresh), ["f"] = dir, ["e"] = cfg.Email };
        return Prefix + LtGoogle.B64Url(Encoding.UTF8.GetBytes(o.ToJsonString()));
    }

    /// <summary>Tệp điện thoại đã gửi, chưa nhận (mới nhất trước).</summary>
    public async Task<List<Item>> ListAsync(CancellationToken ct = default)
    {
        var (access, dir, _) = await OpenAsync(ct);
        return (await _lt.Google.ListAsync(access, dir, ct)).Where(f => !f.Folder)
            .OrderByDescending(f => f.Modified).Select(f => new Item(f.Id, f.Name, f.Size, f.Modified)).ToList();
    }

    /// <summary>Tải các tệp về <paramref name="destDir"/> rồi chuyển chúng vào Da_nhan trên Drive. Trả đường dẫn đã lưu (tên trùng thì thêm số).</summary>
    public async Task<List<string>> ReceiveAsync(IEnumerable<Item> items, string destDir, CancellationToken ct = default)
    {
        var (access, dir, done) = await OpenAsync(ct);
        Directory.CreateDirectory(destDir);
        var res = new List<string>();
        foreach (var it in items)
        {
            ct.ThrowIfCancellationRequested();
            var name = SafeName(it.Name); var path = Path.Combine(destDir, name); var n = 1;
            while (File.Exists(path)) path = Path.Combine(destDir, Path.GetFileNameWithoutExtension(name) + "_" + (++n) + Path.GetExtension(name));
            if (!await _lt.Google.DownloadAsync(access, it.Id, path, ct)) continue;   // đã bị xóa trên Drive
            await _lt.Google.MoveAsync(access, it.Id, dir, done, ct);
            res.Add(path);
        }
        return res;
    }

    private static string SafeName(string s)
    {
        foreach (var ch in Path.GetInvalidFileNameChars()) s = s.Replace(ch, '_');
        return s.Trim().Length == 0 ? "scan" : s.Trim();
    }
}
