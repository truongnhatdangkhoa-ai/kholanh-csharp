using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core.PhieuKho;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;
using static KhoLanh.Core.LichXuat.LichXuatCore;

namespace KhoLanh.Core.LichXuat;

/// <summary>
/// 1.525 — List sản xuất ĐI THEO TỒN: nạp Tồn kho An An mới (hoặc mở List / Phiếu xuất kho mà tồn đã khác lần trước) → List tự tạo lấy lại số theo tồn,
/// List TRỐNG (tạo từ lịch xuất lúc chưa có hàng) được điền, phiếu xuất khẩu còn trống phần hàng được điền theo List. Dấu «đã làm theo tồn nào» lưu chung
/// (<see cref="SheetTheoTon"/>) nên mỗi lần tồn đổi chỉ một máy làm, List người dùng đã xóa không tự hiện lại khi tồn chưa đổi.
/// </summary>
public sealed partial class LichXuatService
{
    public const string SheetTheoTon = "PNX_TheoTon", FileTon = "(tồn kho)";

    /// <summary>List do máy lập từ tồn, hoặc List còn trống → được lấy số theo tồn. List nạp từ file của khách thì không đụng.</summary>
    public static bool ListTheoTon(PhieuKhoService.ListRec r) => r.File == FileTon || r.Data.Rows.Count == 0;

    public sealed record TheoTonKq(List<string> Tao, List<string> CapNhat, List<string> Phieu)
    {
        public bool CoDoi => Tao.Count + CapNhat.Count + Phieu.Count > 0;
        private static string Ke(List<string> l) => string.Join(", ", l.Take(12)) + (l.Count > 12 ? " …" : "");
        public string Message => string.Join("\n", new[]
        {
            Tao.Count > 0 ? $"Đã tạo {Tao.Count} List từ tồn kho: {Ke(Tao)}." : "",
            CapNhat.Count > 0 ? $"Đã cập nhật {CapNhat.Count} List theo tồn hiện tại: {Ke(CapNhat)}." : "",
            Phieu.Count > 0 ? $"Đã điền hàng vào {Phieu.Count} phiếu xuất khẩu đang trống: {Ke(Phieu)}." : "",
        }.Where(x => x.Length > 0));
    }

    /// <summary>Vừa tự cập nhật theo tồn mới (giao diện hiện thông báo).</summary>
    public event Action<TheoTonKq>? TheoTonXong;
    private readonly object _tonLock = new();

    /// <summary>Tự chạy: tồn Thành Phẩm Chính khác lần làm trước thì cập nhật List + phiếu trống. Lỗi (mất mạng, máy khác vừa ghi) → null, lần mở sau làm lại.</summary>
    public TheoTonKq? TheoTonMoi() => TheoTonMoi(false);
    private string? _metaDaXem;
    /// <param name="nhanh">mở Tổng quan / Lịch xuất: đợt nạp tồn vẫn như lần xem trước trong phiên thì khỏi đọc cả bảng tồn.</param>
    private TheoTonKq? TheoTonMoi(bool nhanh)
    {
        if (!Auto || !CanPnx || !DuocTuGhi()) return null;
        try
        {
            TheoTonKq? r;
            var meta = _src().Read(AnAnStore.Db, AnAnStore.SMeta);
            if (nhanh && meta == _metaDaXem) return null;
            lock (_tonLock)
            {
                ResetStockCache(); var d = AnAn();
                if (!d.HasData || d.Col("Hợp đồng") < 0) return null;
                if (d.TonCu) { _metaDaXem = meta; return null; }   // 1.529: đang xem lại tồn cũ — không lấy số cũ điền vào List / phiếu sắp xuất
                var dau = DauTon(d);
                if (DauDaLam() == dau) { _metaDaXem = meta; return null; }
                r = LamTheoTon(d, dau, AutoMode != "off");
                _metaDaXem = meta;
            }
            LoadPnx();
            if (r.CoDoi) { Changed?.Invoke(); TheoTonXong?.Invoke(r); }
            return r;
        }
        catch { return null; }
    }

    private static string DauTon(AnAnData d)
    {
        var cols = LineCols.Select(c => d.Col(c)).Where(i => i >= 0).ToList(); var sb = new StringBuilder();
        foreach (var i in d.BaseRows("tpc")) { foreach (var c in cols) sb.Append(d.Rows[i][c]).Append('\t'); sb.Append('\n'); }
        return Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(sb.ToString())));
    }
    private string DauDaLam()
    {
        try { return S((JsonNode.Parse(_src().Read(PhieuKhoService.Db, SheetTheoTon)) as JsonArray)?.OfType<JsonObject>().FirstOrDefault()?["dau"]); } catch { return ""; }
    }

    private TheoTonKq LamTheoTon(AnAnData d, string dau, bool taoMoi)
    {
        var pnx = _pnx(); pnx.Load();
        var hd = d.Col("Hợp đồng"); var tc = d.Col("Tồn cuối");
        List<string> tao = new(), cap = new(), phieu = new(); var luu = new List<(ListData D, string File)>();
        var moiCo = new HashSet<string>();   // LSX vừa từ «không có hàng» sang «có hàng»
        foreach (var rec in pnx.Lists.Where(ListTheoTon).ToList())
        {
            var trong = rec.Data.Rows.Count == 0;
            if (!LayLaiTheoTon(d, rec, out var ns, out var nc)) continue;
            luu.Add((rec.Data, FileTon)); cap.Add($"{rec.Lsx} (size ±{ns}, ô ±{nc})");
            if (trong) moiCo.Add(LsxKeyOf(rec.Lsx));
        }
        if (taoMoi)
        {
            var have = pnx.Lists.Select(l => LsxKeyOf(l.Lsx)).ToHashSet();
            var codes = d.BaseRows("tpc").Select(i => (Raw: d.Rows[i][hd], Q: Num(tc >= 0 ? d.Rows[i][tc] : "")))
                .Select(x => (Code: TroLy.TroLyChuY.LsxCodes(x.Raw).FirstOrDefault() ?? "", x.Q)).Where(x => x.Code.Length > 0)
                .GroupBy(x => TroLy.TroLyChuY.LsxCmp(x.Code)).Where(g => g.Sum(x => x.Q) > 0 && !have.Contains(g.Key)).Select(g => g.First().Code).ToList();
            foreach (var c in codes)
            {
                var ld = ListFromStock(TpcLines(d, c).Lines, c, Now()); if (!ld.Ok) continue;
                luu.Add((ld, FileTon)); tao.Add(c); moiCo.Add(LsxKeyOf(c));
            }
        }
        pnx.SaveListDatas(luu);
        phieu.AddRange(DienPhieuTrong(pnx, moiCo));
        if (DauDaLam() != dau)
            _src().Write(PhieuKhoService.Db, new Dictionary<string, JsonArray?> { [SheetTheoTon] = new JsonArray(new JsonObject { ["dau"] = dau, ["luc"] = Now().ToString("yyyy-MM-dd HH:mm:ss"), ["nguoi"] = _session.Username }) });
        return new(tao, cap, phieu);
    }

    /// <summary>Lấy lại số của một List theo tồn (chưa lưu). false = không có hàng trong tồn / không đổi gì.</summary>
    private bool LayLaiTheoTon(AnAnData d, PhieuKhoService.ListRec rec, out int sizes, out int cells)
    {
        sizes = cells = 0;
        var (ln, _) = TpcLines(d, rec.Lsx); if (ln.Count == 0) return false;
        var fresh = ListFromStock(ln, rec.Lsx, Now()); if (!fresh.Ok) return false;
        (sizes, cells) = MergeFromStock(rec.Data, fresh);
        if (sizes == 0 && cells == 0) return false;
        if (rec.Data.Khach.Length == 0) rec.Data.Khach = fresh.Khach;
        rec.Data.Extra?.Remove("nguon");   // nhãn «tay» của List trống
        return true;
    }

    /// <summary>
    /// Phiếu xuất khẩu từ hôm nay trở đi, chưa xuất Excel, còn trống phần hàng → điền theo List. Phiếu ghép nhiều LSX đã có hàng một phần: chỉ thêm LSX vừa có hàng
    /// (<paramref name="moiCo"/>). LSX đã có hàng ở phiếu khác sắp xuất thì bỏ (nhiều chuyến: không biết chia thế nào).
    /// </summary>
    private List<string> DienPhieuTrong(PhieuKhoService pnx, HashSet<string> moiCo)
    {
        var o = new List<string>(); var t = Iso(Now());
        bool Sap(Phieu p) => p.Loai == "xuat_khau" && string.CompareOrdinal(p.Ngay, t) >= 0;
        static bool CoHang(Phieu p, string k) => p.Mh.Any(m => PhieuKhoCore.UsedBlock(m) && (m.Lsx.Trim().Length > 0 ? LsxKeyOf(m.Lsx) == k : PhieuKhoCore.LsxList(p.Lsx).Any(c => LsxKeyOf(c) == k)));
        foreach (var id in pnx.List.Where(p => Sap(p) && p.XuatLuc.Length == 0).OrderBy(p => p.Ngay, StringComparer.Ordinal).ThenBy(p => p.CapNhat, StringComparer.Ordinal).Select(p => p.Id).ToList())
        {
            var p = PhieuKhoCore.Clone(pnx.List.First(x => x.Id == id)); var trong = !p.Mh.Any(PhieuKhoCore.UsedBlock); var lsx = p.Lsx; var n = 0;
            foreach (var c in PhieuKhoCore.LsxList(p.Lsx))
            {
                var k = LsxKeyOf(c);
                if (!trong && !moiCo.Contains(k)) continue;
                if (pnx.FindList(c) is not { Data.Rows.Count: > 0 } rec || CoHang(p, k) || pnx.List.Any(x => x.Id != id && Sap(x) && CoHang(x, k))) continue;
                if (pnx.ApplyList(p, rec.Data, true).Ok) n++;
            }
            if (n == 0) continue;
            p.Lsx = lsx; pnx.Save(p, tay: false);
            o.Add(p.SoPhieu.Length > 0 ? $"{p.SoPhieu} (LSX {p.Lsx})" : $"LSX {p.Lsx}");
        }
        return o;
    }
}
