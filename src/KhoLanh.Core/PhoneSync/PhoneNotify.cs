using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.LichXuat;
using KhoLanh.Core.TroLy;

namespace KhoLanh.Core.PhoneSync;

/// <summary>
/// 1.432 (ĐT 3.3, người dùng chốt bảng sự kiện 15/12/2026): thông báo trên điện thoại mà CHỈ PC biết — gửi lên tab ThongBao bằng lệnh
/// <c>pc.thongBao</c> của Code.gs. Lịch xuất / phiếu / tồn mới do Code.gs tự sinh khi PC ghi bảng, không ở đây.
/// <list type="bullet">
/// <item><c>xe</c>: thư «Thông tin xe» nhận trong <see cref="XeDays"/> ngày (mới / chờ duyệt gán lịch) — Quản lý trở lên.</item>
/// <item><c>troly</c>: Trợ lý báo lỗi đỏ đang mở (Mới / Tái phát) — Quản trị.</item>
/// </list>
/// Mỗi sự kiện có khóa riêng; Code.gs bỏ khóa đã có nên gửi lại không sinh trùng. PC nhớ các khóa đã gửi để không gọi Google khi không có gì mới.
/// </summary>
public static class PhoneNotify
{
    public const int XeDays = 3;
    public const string KeySent = "phone_tb_sent", KeyTkLog = "phone_tk_log_at";
    private static string Cut(string s, int n) => s.Length > n ? s[..n] + "…" : s;

    public static List<JsonObject> Build(IEnumerable<LichXuatEmail.Row> email, IEnumerable<KeyValuePair<string, TroLyQueue.Item>> troly, DateTime now)
    {
        var o = new List<JsonObject>();
        foreach (var r in email.Where(r => r.HanhDong == "xe" && !r.Id.StartsWith(KhoLanh.Core.LichXuat.LichXuatService.TayId, StringComparison.Ordinal) && r.NhanLuc >= now.AddDays(-XeDays)).OrderBy(r => r.NhanLuc))
        {
            var lsx = r.Lsx.Trim().Length > 0 ? r.Lsx.Trim() : r.GoiY.Trim().Length > 0 ? "chưa rõ LSX (gợi ý " + r.GoiY.Trim() + ")" : "chưa rõ LSX";
            var tt = r.TrangThai.Length == 0 ? (r.ChoLich ? "Chờ duyệt gán lịch" : "Chờ duyệt") : r.TrangThai;
            o.Add(new JsonObject
            {
                ["loai"] = "xe", ["tieuDe"] = Cut("Thư «Thông tin xe»: " + lsx, 130),
                ["noiDung"] = Cut($"{tt} · {r.NhanLuc.ToString("HH:mm dd/MM", CultureInfo.InvariantCulture)}" + (r.GhiChu.Trim().Length > 0 ? " · " + r.GhiChu.Trim() : ""), 400),
                ["mo"] = "lxEmail", ["khoa"] = "xe|" + r.Id,
            });
        }
        foreach (var (id, it) in troly.Where(kv => kv.Value.Sev == "do" && !kv.Value.Hidden && kv.Value.St is "moi" or "taiPhat" && kv.Value.LastSeenAt >= now.AddDays(-2)).OrderBy(kv => kv.Value.FirstAt))
        {
            var moc = it.St == "taiPhat" && it.History.Count > 0 ? it.History[^1].At : it.FirstAt;
            o.Add(new JsonObject
            {
                ["loai"] = "troly", ["tieuDe"] = Cut((it.St == "taiPhat" ? "Trợ lý (tái phát): " : "Trợ lý: ") + it.Title, 130),
                ["noiDung"] = Cut((it.Mod.Length > 0 ? it.Mod + " — " : "") + "mở Trợ lý hệ thống trên máy tính để xem.", 400),
                ["mo"] = "troly", ["khoa"] = "troly|" + id + "|" + moc.ToString("yyyyMMddHH", CultureInfo.InvariantCulture),
            });
        }
        return o;
    }

    /// <summary>Chỉ giữ sự kiện chưa gửi (theo khóa đã nhớ). Trả danh sách cần gửi + danh sách khóa mới để nhớ (tối đa 400 khóa gần nhất).</summary>
    public static (List<JsonObject> Send, string Remember) Pending(List<JsonObject> all, string sentCsv)
    {
        var sent = sentCsv.Split('\n', StringSplitOptions.RemoveEmptyEntries).ToList();
        var have = sent.ToHashSet(StringComparer.Ordinal);
        var send = all.Where(x => !have.Contains(x["khoa"]!.GetValue<string>())).ToList();
        var keep = sent.Concat(send.Select(x => x["khoa"]!.GetValue<string>())).ToList();
        return (send, string.Join('\n', keep.Skip(Math.Max(0, keep.Count - 400))));
    }
}
