using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using KhoLanh.Core.ViTri;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// 1.198 (người dùng: "chuyển phiếu xuất kho gửi thành phiếu NHẬP của Tồn kho An An … làm tạm để hỗ trợ khi phần mềm chỉnh chưa cập nhật kịp để gửi báo cáo"):
/// cộng thẳng vào "Tồn cuối" An An theo khóa mã 21 · đặc tính · hợp đồng (mặc định "NGK"). Mã chưa có → thêm dòng mới, tên hàng ánh xạ từ danh mục.
/// Tạo phiếu loại "nhap" (module <see cref="NhapModId"/>) đã cộng ngay, đánh dấu CHỜ ĐỐI SOÁT; "Hủy trừ" ở Phiếu xuất = trừ lại (dòng mới giữ nguyên, tồn 0).
/// </summary>
public sealed partial class AnAnService
{
    public const string NhapModId = "nhap-gui", NhapModLabel = "Nhập từ phiếu kho gửi", HopDongMacDinh = "NGK";

    public sealed record NhapLine(string Ma, string Dt, string Hd, double Qty, string Ten = "", string Size = "", bool Guess = false);
    public sealed record NhapRow(NhapLine Src, string Status, int Row, double Ton, double Sau)
    {
        public bool Ok => Status is "co-dong" or "them-moi";
    }
    public sealed record NhapResult(JsonObject? Slip, List<NhapRow> Rows)
    {
        public int Done => Rows.Count(r => r.Ok);
        public int Skipped => Rows.Count(r => !r.Ok);
    }

    public static bool IsNhapSlip(JsonObject s) => AnAnStore.S(s["kind"]) == "nhap";
    public static bool NeedsReview(JsonObject s) => IsNhapSlip(s) && s["doiSoat"] is JsonValue v && v.TryGetValue<bool>(out var b) && b;
    public static List<string> GuiSlipsOf(JsonObject s) => (s["guiSlips"] as JsonArray ?? new()).Select(x => AnAnStore.S(x)).Where(x => x.Length > 0).ToList();
    /// <summary>Mã phiếu An An đã nhận phiếu kho gửi này (còn hiệu lực), "" nếu chưa chuyển.</summary>
    public string NhapOfGui(string guiSlipId) => Slips.FirstOrDefault(s => IsNhapSlip(s) && SlipDeducted(s) && GuiSlipsOf(s).Contains(guiSlipId)) is { } p ? SlipId(p) : "";

    public List<NhapRow> PreviewNhap(IEnumerable<NhapLine> lines)
    {
        var res = new List<NhapRow>();
        int cMa = D.Col("Mã hàng"), cDt = D.Col("Đặc tính"), cHd = D.Col("Hợp đồng"), cTon = D.Col("Tồn cuối");
        if (cMa < 0 || cTon < 0) throw new BusinessException("Load Data chưa có cột “Mã hàng” / “Tồn cuối” — nạp file Tồn kho An An trước.");
        var idx = new Dictionary<string, int>();
        for (var i = 0; i < D.Rows.Count; i++)
        {
            var k = Key(ViTriService.ShortCode(D.Cell(i, cMa))) + "|" + Key(cDt < 0 ? "" : D.Cell(i, cDt)) + "|" + Key(cHd < 0 ? "" : D.Cell(i, cHd));
            idx.TryAdd(k, i);
        }
        var seen = new Dictionary<string, double>();
        foreach (var g in lines.Where(x => x.Qty > 0))
        {
            var ma = ViTriService.ShortCode(g.Ma);
            if (ma.Length != 21) { res.Add(new NhapRow(g, "thieu-ma", -1, 0, 0)); continue; }
            if (cDt >= 0 && Key(g.Dt).Length == 0) { res.Add(new NhapRow(g, "thieu-dt", -1, 0, 0)); continue; }
            var k = Key(ma) + "|" + Key(g.Dt) + "|" + Key(g.Hd);
            var add = seen.GetValueOrDefault(k) + g.Qty; seen[k] = add;
            if (idx.TryGetValue(k, out var i))
            {
                var t = JsText.LooseNum(D.Cell(i, cTon)); var ton = double.IsNaN(t) ? 0 : t;
                res.Add(new NhapRow(g, "co-dong", i, ton, Math.Round(ton + g.Qty, 4)));
            }
            else res.Add(new NhapRow(g, "them-moi", -1, 0, Math.Round(add, 4)));
        }
        return res;
    }

    /// <summary>Cộng tồn + tạo phiếu nhập (đã cộng, chờ đối soát). <paramref name="nameOf"/>: tên hàng theo mã 21 cho dòng mới (null / rỗng → để trống).</summary>
    public NhapResult NhapGui(IEnumerable<NhapLine> lines, IEnumerable<string> guiSlipIds, Func<string, string?>? nameOf = null)
    {
        RequireEdit(); _session.Viec(PermKey + ".phieu");
        var prev = PreviewNhap(lines);
        if (!prev.Any(r => r.Ok)) return new NhapResult(null, prev);
        int cMa = D.Col("Mã hàng"), cTen = D.Col("Tên hàng"), cDt = D.Col("Đặc tính"), cHd = D.Col("Hợp đồng"), cSize = D.Col("Size");
        var tpc = cMa >= 0 && D.Rows.Count > 0 && D.Cell(0, cMa).Trim().StartsWith("TPC-", StringComparison.OrdinalIgnoreCase);
        var byRow = new Dictionary<int, double>(); var made = new Dictionary<string, int>();
        foreach (var r in prev.Where(r => r.Ok))
        {
            var s = r.Src; var ma = ViTriService.ShortCode(s.Ma); int row = r.Row;
            if (row < 0)
            {
                var k = Key(ma) + "|" + Key(s.Dt) + "|" + Key(s.Hd);
                if (!made.TryGetValue(k, out row))
                {
                    var cells = new string[D.Headers.Count];
                    for (var j = 0; j < cells.Length; j++) cells[j] = "";
                    void Set(int c, string v) { if (c >= 0 && c < cells.Length) cells[c] = v; }
                    Set(cMa, tpc ? "TPC-" + ma : ma); Set(cDt, s.Dt); Set(cHd, s.Hd); Set(cSize, s.Size);
                    var ten = (s.Ten.Trim().Length > 0 ? s.Ten.Trim() : nameOf?.Invoke(ma)?.Trim() ?? "");
                    Set(cTen, ten.Length == 0 ? "" : ten + (s.Dt.Length > 0 ? " - " + s.Dt : "") + (s.Hd.Length > 0 ? " - " + s.Hd : ""));
                    D.Rows.Add(cells); row = D.Rows.Count - 1; made[k] = row;
                }
            }
            byRow[row] = byRow.GetValueOrDefault(row) + s.Qty;
        }
        // CreateSlip đọc thông tin dòng từ D.Rows; phiếu loại "nhap" nên khi "trừ" = cộng.
        var ids = guiSlipIds.ToList();
        var slip = CreateSlip(NhapModId, byRow, NhapModLabel, s =>
        {
            s["kind"] = "nhap"; s["nguon"] = "gui"; s["doiSoat"] = true;
            s["guiSlips"] = new JsonArray(ids.Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
            s["newRows"] = new JsonArray(made.Values.Distinct().Select(x => (JsonNode)JsonValue.Create(x)!).ToArray());
        });
        if (slip is null) return new NhapResult(null, prev);
        DeductSlip(SlipId(slip));   // ApplySlip đảo dấu cho phiếu nhập → cộng vào Tồn cuối
        Log("Nhập từ kho gửi", $"{SlipId(slip)} · {prev.Count(r => r.Ok)} nhóm mã ({made.Count} dòng mới) · chờ đối soát");
        return new NhapResult(slip, prev);
    }

    /// <summary>Người dùng đã đối soát xong phiếu nhập (bỏ cờ chờ đối soát).</summary>
    public void MarkReviewed(string id)
    {
        RequireEdit();
        var s = Slips.FirstOrDefault(x => SlipId(x) == id) ?? throw new BusinessException("Không thấy phiếu " + id);
        s["doiSoat"] = false; s["doiSoatAt"] = NapExcel.IsoNow(); SaveSlips();
        Log("Đã đối soát phiếu nhập", id);
    }

    /// <summary>Chỉ số dòng An An thuộc các phiếu nhập còn chờ đối soát (để tô nổi ở Load Data).</summary>
    public HashSet<int> ReviewRows()
    {
        var set = new HashSet<int>();
        foreach (var s in Slips.Where(s => NeedsReview(s) && SlipDeducted(s)))
            foreach (var l in SlipLines(s)) { var d = Num(l["i"]); if (double.IsFinite(d)) set.Add((int)d); }
        return set;
    }
}
