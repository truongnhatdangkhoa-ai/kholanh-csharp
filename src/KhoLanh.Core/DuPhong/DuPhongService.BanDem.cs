using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.DuPhong;

/// <summary>
/// 1.491 — BƯỚC 3: tài khoản được phép (1.492, trước là máy) thì lưu lên Supabase khi máy chủ tắt, máy khác nhận trong ít giây (SQL: deploy/supabase/003_luu_ban_dem.sql).
///  - Bản đêm nằm riêng ở <c>kl.dem</c>; bản sao của máy chủ không bị đụng tới.
///  - Hai máy cùng lưu một bảng: máy sau tải bản mới, gộp theo dòng rồi gửi lại. Trùng đúng một dòng thì phần sửa nằm chờ trên máy, máy chủ mở lại sẽ đưa vào «Trùng sửa».
///  - Máy chủ mở lại: lấy bản đêm, gộp, chép kết quả lên rồi mới xóa bản đêm.
/// </summary>
public sealed partial class DuPhongService
{
    /// <summary>Máy chủ: tên đăng nhập các tài khoản được lưu khi máy chủ tắt (mảng JSON). 1.491 chọn theo máy (khóa «dp_ghi») — không dùng nữa.</summary>
    public const string KeyGhi = "dp_ghi_tk";
    /// <summary>1.496 (bước 4): mọi tài khoản, kể cả tài khoản tạo sau này. Vẫn lưu kèm từng tên để máy con còn 1.492 hiểu được.</summary>
    public const string MoiTk = "*";
    private const int GiuOp = 2000;
    internal static TimeSpan ChoLayToiDa = TimeSpan.FromMinutes(2);

    // ---------------------------------------------------------------- chọn tài khoản được lưu

    public List<string> TaiKhoanGhi() => DocTk(_settings.Get(KeyGhi));

    public void DatTaiKhoanGhi(IEnumerable<string> ds)
    {
        CanQuanTri();
        _settings.Set(KeyGhi, MangTk(ds).ToJsonString());
    }

    private static JsonArray MangTk(IEnumerable<string> ds) => new(ds.Select(x => (JsonNode)x).ToArray());
    private static List<string> DocTk(string json)
    {
        try { return (JsonNode.Parse(json.Length == 0 ? "[]" : json) as JsonArray ?? new()).Select(x => x?.ToString() ?? "").Where(x => x.Length > 0).ToList(); }
        catch (System.Text.Json.JsonException) { return new(); }
    }

    // ---------------------------------------------------------------- máy con

    /// <summary>Vì sao phần sửa chưa gửi được lúc máy chủ tắt ("" = không có gì vướng).</summary>
    public string LoiDem { get; private set; } = "";
    private volatile (string Db, string Sheet)[] _bangTrung = Array.Empty<(string, string)>();
    /// <summary>1.532: bảng máy này đang phải giữ bản cũ vì phần sửa trùng dòng với bản mới (màn hình báo cho người dùng biết).</summary>
    public IReadOnlyList<(string Db, string Sheet)> BangTrung => _lan().DungDuPhong ? _bangTrung : Array.Empty<(string, string)>();

    private readonly Dictionary<string, LanService.BanDem> _dem = new();   // mã bảng → bản đêm đang có trên Supabase
    private readonly Dictionary<string, (string Op, long Ver)> _trung = new();   // bảng trùng dòng với bản đêm này → khỏi thử lại tới khi một bên đổi
    private long _demSo = -1; private (long Ky, long Seq) _demNen = (-1, -1);
    private DateTime _demLuc = DateTime.MinValue;

    /// <summary>Đang có người sửa → hỏi dày hơn.</summary>
    private bool DemNong => DateTime.UtcNow - _demLuc < TimeSpan.FromMinutes(10);

    private async Task DemAsync(LanService lan, DuPhongKhoa khoa, Noi_ noi, TT tt, CancellationToken ct)
    {
        if (tt.DemSo is not { } so) return;   // Supabase chưa chạy 003
        if (_demNen != (tt.Ky, tt.Seq)) { _dem.Clear(); _trung.Clear(); _demSo = -1; _demNen = (tt.Ky, tt.Seq); }
        if (so != _demSo) await NhanBanDem(lan, khoa, noi, ct).ConfigureAwait(false);
        // theo người đã sửa, không theo người đang đăng nhập: máy dùng chung thì phần của người không được phép vẫn nằm chờ máy chủ
        var tk = ConTaiKhoan();
        var het = lan.HangChoDem().Where(x => x.DemOp != x.Op).ToList();
        var cho = het.Where(x => CoTk(tk, x.Ai)).ToList();
        var nguoiKhac = het.Where(x => !CoTk(tk, x.Ai)).Select(x => x.Ai).Distinct(StringComparer.OrdinalIgnoreCase).ToList();
        var choChu = nguoiKhac.Count == 0 ? "" : $"Phần sửa của {string.Join(", ", nguoiKhac)} chờ máy chủ mở lại (tài khoản không được lưu khi máy chủ tắt).";
        if (cho.Count == 0) { LoiDem = choChu; _bangTrung = Array.Empty<(string, string)>(); return; }
        if (!tt.Dong) { LoiDem = "Máy chủ vừa mất tín hiệu, chờ tối đa 3 phút cho chắc là đã tắt rồi mới gửi."; return; }
        var trung = new List<string>(); var ket = new List<(string, string)>(); var cam = new List<string>();
        foreach (var x in cho.OrderBy(x => PhieuMerge.CuaPhieu(x.Db, x.Sheet) is null ? 0 : 1))
        {
            if (lan.Online || lan.Serving) return;
            // 1.510: bảng tồn đi cùng chưa gửi được thì phiếu cũng khoan gửi
            if (PhieuMerge.CuaPhieu(x.Db, x.Sheet) is { } cap && lan.HangChoDem().Any(y => y.Db == cap.Db && y.Sheet == cap.Ton && y.DemOp != y.Op)) { trung.Add(x.Sheet); ket.Add((x.Db, x.Sheet)); continue; }
            if (!lan.DuocSua(x.Ai, x.Db)) { cam.Add(x.Sheet); continue; }
            if (!await GuiBang(lan, khoa, noi, tt, x, ct).ConfigureAwait(false)) { trung.Add(x.Sheet); ket.Add((x.Db, x.Sheet)); }
        }
        _bangTrung = ket.ToArray();
        LoiDem = trung.Count > 0 ? $"Trùng dòng với máy khác: {string.Join(", ", trung)}. Phần sửa giữ trên máy này, máy chủ mở lại sẽ để Quản trị chọn."
            : cam.Count > 0 ? $"Tài khoản không có quyền sửa: {string.Join(", ", cam)}." : choChu;
    }

    private async Task NhanBanDem(LanService lan, DuPhongKhoa khoa, Noi_ noi, CancellationToken ct)
    {
        var r = await Goi(noi, "kl_dem_muc", new JsonObject { ["p_ma"] = khoa.MaTruyCap }, ct).ConfigureAwait(false);
        var so = r!["so"]!.GetValue<long>();
        var muc = MucDem(r);
        var doi = new HashSet<string>(StringComparer.Ordinal);
        var can = muc.Where(x => !_dem.TryGetValue(x.Ma, out var d) || d.Ver != x.Ver).ToList();
        var du = true;
        foreach (var (ma, ver, d, _) in await TaiDem(khoa, noi, can, false, ct).ConfigureAwait(false))
        {
            var b = MoDem(khoa, ma, ver, d);
            _dem[ma] = b;
            if (lan.DatLop(b)) doi.Add(b.Db);
        }
        foreach (var x in can) if (!_dem.TryGetValue(x.Ma, out var d) || d.Ver != x.Ver) du = false;   // vừa đổi tiếp giữa hai lệnh → lượt sau hỏi lại
        // bản đêm đã được máy chủ lấy về → bảng trở lại bản của máy chủ
        var con = muc.Select(x => x.Ma).ToHashSet();
        foreach (var ma in _dem.Keys.Where(m => !con.Contains(m)).ToList()) _dem.Remove(ma);
        var mat = lan.DsLop().Select(x => (x.Db, x.Sheet, Ma: khoa.Ma(x.Db, x.Sheet))).Where(x => !con.Contains(x.Ma)).ToList();
        if (mat.Count > 0)
        {
            var goc = new Dictionary<string, DuPhongKhoa.Bang>();
            foreach (var nhom in mat.Select(x => x.Ma).Chunk(5))
                foreach (var (ma, khoi) in await Tai(khoa, noi, nhom.ToList(), ct).ConfigureAwait(false)) goc[ma] = khoa.Mo(ma, khoi);
            foreach (var x in mat) if (lan.GoLop(x.Db, x.Sheet, goc.GetValueOrDefault(x.Ma)?.Json, goc.GetValueOrDefault(x.Ma)?.Ver ?? 0)) doi.Add(x.Db);
        }
        if (du) _demSo = so;
        if (can.Count > 0 || mat.Count > 0) _demLuc = DateTime.UtcNow;
        lan.BaoDoi(doi);
    }

    /// <summary>Gộp phần sửa của máy này vào bản đêm mới nhất rồi gửi. False = trùng dòng, để máy chủ xử lý.</summary>
    private async Task<bool> GuiBang(LanService lan, DuPhongKhoa khoa, Noi_ noi, TT tt, LanService.HangCho x, CancellationToken ct)
    {
        var ma = khoa.Ma(x.Db, x.Sheet);
        for (var lan_ = 0; lan_ < 4; lan_++)
        {
            var dau = _dem.GetValueOrDefault(ma);
            if (dau is not null && dau.Ops.Contains(x.Op)) { lan.DatLop(dau); return true; }   // lần trước gửi tới nơi mà mất câu trả lời
            if (_trung.TryGetValue(ma, out var t) && t == (x.Op, dau?.Ver ?? 0)) return false;
            async Task<string?> DangCo(string sheet)
            {
                var ms = khoa.Ma(x.Db, sheet);
                if (_dem.GetValueOrDefault(ms) is { } d0) return d0.Json;
                return (await Tai(khoa, noi, new List<string> { ms }, ct).ConfigureAwait(false)) is { Count: > 0 } g ? khoa.Mo(ms, g[0].Khoi).Json : null;
            }
            var cur = await DangCo(x.Sheet).ConfigureAwait(false);
            PhieuMerge.Kem? kem = null;
            if (PhieuMerge.CuaTon(x.Db, x.Sheet) is { } cap && lan.HangChoDem().FirstOrDefault(y => y.Db == cap.Db && y.Sheet == cap.Phieu && y.DemOp != y.Op) is { } p)
                kem = new(BanGoc(p, _dem.GetValueOrDefault(khoa.Ma(p.Db, p.Sheet))), p.Data, PhieuCua(dau, khoa.Ma(p.Db, p.Sheet)) ?? await DangCo(cap.Phieu).ConfigureAwait(false), await DangCo(cap.Meta).ConfigureAwait(false));
            var m = PhieuMerge.Gop(x.Db, x.Sheet, BanGoc(x, dau), x.Data, cur, kem);
            if (!m.Clean) { _trung[ma] = (x.Op, dau?.Ver ?? 0); return false; }
            var moi = new LanService.BanDem(x.Db, x.Sheet, 0, m.Merged, (dau?.Ops ?? new()).Append(x.Op).TakeLast(GiuOp).ToList(),
                (dau?.Ai ?? new()).Where(a => a != x.Ai).Append(x.Ai).ToList(), lan.MachineName,
                kem is not null ? PhieuMerge.PhieuSauGop(kem) : PhieuMerge.CuaTon(x.Db, x.Sheet) is { } c1 ? PhieuCua(dau, khoa.Ma(c1.Db, c1.Phieu)) : null);
            lan.DanhDauGui(x.Op);   // trước khi gửi: người dùng sửa tiếp lúc này thì lần sửa đó nhớ được bản đã gửi
            var r = await Goi(noi, "kl_dem_ghi", new JsonObject
            {
                ["p_ma"] = khoa.MaTruyCap, ["p_ky"] = tt.Ky, ["p_seq"] = tt.Seq, ["p_bang"] = ma, ["p_ver"] = dau?.Ver ?? 0,
                ["p_d"] = Convert.ToBase64String(GoiDem(khoa, moi)),
            }, ct).ConfigureAwait(false);
            _demLuc = DateTime.UtcNow;
            if (r?["ok"]?.GetValue<bool>() == true)
            {
                var so = r["so"]!.GetValue<long>();
                _dem[ma] = moi = moi with { Ver = so };
                if (so == _demSo + 1) _demSo = so;   // không ai chen giữa → khỏi hỏi lại
                lan.BaoDoi(lan.DatLop(moi, x.Op) ? new[] { x.Db } : Array.Empty<string>());
                return true;
            }
            await NhanBanDem(lan, khoa, noi, ct).ConfigureAwait(false);
        }
        throw new BusinessException("Nhiều máy cùng lưu một bảng, đang gửi lại.");
    }

    /// <summary>1.536: máy khác vừa gửi bảng tồn mà chưa kịp gửi bảng phiếu → bảng phiếu đi kèm bảng tồn mới là bản khớp.</summary>
    private string? PhieuCua(LanService.BanDem? ton, string maPhieu) => ton?.Phieu is { } p && (_dem.GetValueOrDefault(maPhieu)?.Ver ?? 0) < ton.Ver ? p : null;

    /// <summary>Bản gốc của lần sửa: lần gửi trước của chính mục này đã nằm trong bản đêm thì so với nội dung lần đó (cùng luật với ApplySyncItem).</summary>
    private static string? BanGoc(LanService.HangCho x, LanService.BanDem? dau)
    {
        if (dau is not null && JsonNode.Parse(x.Prev) is JsonArray prev)
            foreach (var p in prev.OfType<JsonObject>().Reverse())
                if (p["op"]?.ToString() is { Length: > 0 } op && dau.Ops.Contains(op)) return p["d"]?.ToString();
        return x.Goc;
    }

    private static byte[] GoiDem(DuPhongKhoa khoa, LanService.BanDem b) => khoa.GoiDem(new JsonObject
    {
        ["db"] = b.Db, ["sheet"] = b.Sheet, ["xoa"] = b.Json is null, ["may"] = b.May,
        ["ops"] = new JsonArray(b.Ops.Select(x => (JsonNode)x).ToArray()), ["ai"] = new JsonArray(b.Ai.Select(x => (JsonNode)x).ToArray()), ["phieu"] = b.Phieu,
    }, b.Json ?? "");

    private static LanService.BanDem MoDem(DuPhongKhoa khoa, string ma, long ver, byte[] khoi)
    {
        var (h, json) = khoa.MoDem(ma, khoi);
        List<string> Ds(string k) => (h[k] as JsonArray ?? new()).Select(x => x!.ToString()).ToList();
        return new(h["db"]!.ToString(), h["sheet"]!.ToString(), ver, h["xoa"]?.GetValue<bool>() == true ? null : json, Ds("ops"), Ds("ai"), h["may"]?.ToString() ?? "", h["phieu"]?.ToString());
    }

    private static List<(string Ma, long Ver, long Co)> MucDem(JsonNode? r) =>
        (r?["ds"] as JsonArray ?? new()).OfType<JsonObject>().Select(o => (o["m"]!.ToString(), o["v"]!.GetValue<long>(), o["n"]!.GetValue<long>())).ToList();

    private async Task<List<(string Ma, long Ver, byte[] D, byte[]? Goc)>> TaiDem(DuPhongKhoa khoa, Noi_ noi, List<(string Ma, long Ver, long Co)> ds, bool goc, CancellationToken ct)
    {
        var o = new List<(string, long, byte[], byte[]?)>();
        foreach (var nhom in ChiaGoi(ds))
            foreach (var x in (await Goi(noi, "kl_dem_tai", new JsonObject { ["p_ma"] = khoa.MaTruyCap, ["p_bang"] = new JsonArray(nhom.Select(m => (JsonNode)m).ToArray()), ["p_goc"] = goc }, ct)
                         .ConfigureAwait(false) as JsonArray ?? new()).OfType<JsonObject>())
                o.Add((x["m"]!.ToString(), x["v"]!.GetValue<long>(), Convert.FromBase64String(x["d"]!.ToString()), x["g"] is { } g ? Convert.FromBase64String(g.ToString()) : null));
        return o;
    }

    // ---------------------------------------------------------------- máy chủ

    private readonly DateTime _moLuc = DateTime.UtcNow;
    private volatile bool _demDaLay;
    /// <summary>Máy chủ vừa mở, chưa lấy xong bản đêm (tối đa 2 phút; không có Internet thì thôi chờ, máy con gửi thẳng sổ chờ như trước).</summary>
    private bool DangChoLay => On && !_demDaLay && DateTime.UtcNow - _moLuc < ChoLayToiDa;

    /// <summary>Lấy bản đêm về gộp. Trả các phiên bản đã gộp để xóa trên Supabase SAU KHI chép xong kết quả lên.</summary>
    private async Task<List<(string Ma, long Ver)>> LayBanDem(DuPhongKhoa khoa, LanService lan, CancellationToken ct)
    {
        var muc = MucDem(await Goi(NoiChu, "kl_dem_muc", new JsonObject { ["p_ma"] = khoa.MaTruyCap }, ct).ConfigureAwait(false));
        var ds = new List<(LanService.BanDem, string?)>(); var xong = new List<(string, long)>();
        foreach (var (ma, ver, d, g) in await TaiDem(khoa, NoiChu, muc, true, ct).ConfigureAwait(false))
        {
            try { ds.Add((MoDem(khoa, ma, ver, d), g is null ? null : khoa.Mo(ma, g).Json)); xong.Add((ma, ver)); }
            catch (InvalidDataException) { /* khối hỏng: để nguyên trên Supabase, máy con còn giữ phần sửa trong sổ chờ */ }
        }
        // 1.536: có bảng tồn mà bảng phiếu chưa kịp gửi → cần bản gốc của bảng phiếu (bản máy chủ chép lên trước khi tắt)
        var goc = new Dictionary<string, string?>();
        foreach (var (b, _) in ds)
            if (b.Phieu is not null && PhieuMerge.CuaTon(b.Db, b.Sheet) is { } cap && !ds.Any(x => x.Item1.Db == cap.Db && x.Item1.Sheet == cap.Phieu))
            {
                var mp = khoa.Ma(cap.Db, cap.Phieu);
                goc[mp] = (await Tai(khoa, NoiChu, new List<string> { mp }, ct).ConfigureAwait(false)) is { Count: > 0 } t ? khoa.Mo(mp, t[0].Khoi).Json : "[]";
            }
        lan.GopBanDem(ds, (db, sheet) => goc.GetValueOrDefault(khoa.Ma(db, sheet)));
        return xong;
    }

    private Task XoaBanDem(DuPhongKhoa khoa, LanService lan, long ep, List<(string Ma, long Ver)> ds, CancellationToken ct) =>
        ds.Count == 0 ? Task.CompletedTask : Goi(NoiChu, "kl_dem_xoa", new JsonObject
        {
            ["p_ma"] = khoa.MaTruyCap, ["p_pc"] = lan.MachineId, ["p_nhiem_ky"] = ep,
            ["p_ds"] = new JsonArray(ds.Select(x => (JsonNode)new JsonObject { ["m"] = x.Ma, ["v"] = x.Ver }).ToArray()),
        }, ct);
}
