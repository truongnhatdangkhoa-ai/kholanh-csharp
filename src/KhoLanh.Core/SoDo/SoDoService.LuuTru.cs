using System.Globalization;
using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;

namespace KhoLanh.Core.SoDo;

/// <summary>
/// 1.507 (người dùng 28/12/2026): lưu trữ Phiếu In vị trí — mỗi lần in / xuất Excel giữ lại đúng nội dung phiếu lúc đó (kể cả chỗ sửa tay, vị trí trống).
/// Sheet <see cref="SheetLuuTru"/> của db Sơ đồ kho, 1 dòng / phiếu; nội dung nén gzip + base64 (cột <c>z</c>) để bảng nhẹ khi đồng bộ LAN.
/// </summary>
public sealed partial class SoDoService
{
    public const string SheetLuuTru = "PhieuInVT";

    /// <summary>1 phiếu đã lưu. <see cref="Ts"/> = lần in / xuất gần nhất (giờ máy, yyyy-MM-ddTHH:mm:ss); <see cref="Cach"/> = «In», «Excel» hoặc «In + Excel».</summary>
    public sealed record PhieuLuu(string Id, string Ts, string By, string Kho, string Khu, string Days, string Mode, bool Tang, string Tangs, int Dong, int CoHang, string Cach, int Lan, string NgayTon)
    {
        internal string Z { get; init; } = "";
        internal string Sig { get; init; } = "";
        public DateTime Luc => DateTime.TryParse(Ts, CultureInfo.InvariantCulture, DateTimeStyles.None, out var d) ? d : DateTime.MinValue;
        public string Ten => $"{SoDoCore.KhoLabel(Kho)} · Khu {Khu} · " + PhamVi(Tang, SoTu(Days), SoTu(Tangs));
    }

    /// <summary>Nội dung phiếu đúng như lúc in (gọi trước khi ghi nền: phiếu trên màn hình còn sửa tiếp được).</summary>
    public string ChupKk(KkSheet k)
    {
        var pages = new JsonArray();
        foreach (var pg in k.Pages)
        {
            var rows = new JsonArray();
            foreach (var x in k.PrintRows(pg))
            {
                var o = new JsonObject { ["c"] = x.Code };
                void S1(string key, string v) { if (v.Length > 0) o[key] = v; }
                S1("ma", x.Ma); S1("tl", x.Tl); S1("sl", x.Sl); S1("ghi", x.Ghi); S1("lo", x.Lo); S1("g", x.G); S1("lb", x.Lb); S1("m0", x.M0); S1("t0", x.T0);
                if (x.Known) o["k"] = 1;
                var gk = x.Gk > 0 ? x.Gk : x.Known ? QcOf(x.M0)?.Gk ?? 0 : 0; if (gk > 0) o["gk"] = gk;
                rows.Add(o);
            }
            pages.Add(new JsonObject { ["n"] = pg.N, ["r"] = rows });
        }
        return new JsonObject { ["kho"] = k.Kho, ["khu"] = k.Khu, ["d"] = SoRa(k.Ds), ["mode"] = k.Mode, ["tang"] = k.Tang, ["t"] = SoRa(k.Ts), ["p"] = pages }.ToJsonString(Json.Options);
    }

    private static KkSheet MoKk(string json)
    {
        var o = JsonNode.Parse(json) as JsonObject ?? new();
        var tang = o["tang"]?.GetValue<bool>() == true;
        var k = new KkSheet { Kho = S(o["kho"]), Khu = S(o["khu"]), Ds = SoTu(S(o["d"])), Mode = S(o["mode"]), Tang = tang, Ts = SoTu(S(o["t"])) };
        foreach (var p in (o["p"] as JsonArray ?? new()).OfType<JsonObject>())
            k.Pages.Add(new KkPage
            {
                N = (int)Num(p["n"]), Tang = tang,
                Rows = (p["r"] as JsonArray ?? new()).OfType<JsonObject>().Select(x => new KkLine
                {
                    Code = S(x["c"]), Pos = S(x["c"]), Ma = S(x["ma"]), Tl = S(x["tl"]), Sl = S(x["sl"]), Ghi = S(x["ghi"]), Lo = S(x["lo"]),
                    G = S(x["g"]), Lb = S(x["lb"]), M0 = S(x["m0"]), T0 = S(x["t0"]), Known = x["k"] is not null, Gk = (int)Num(x["gk"]),
                }).ToList(),
            });
        return k;
    }

    /// <summary>Danh sách dãy / tầng dạng chữ «1,2,3» (trống = tất cả).</summary>
    public static string SoRa(IEnumerable<int> l) => string.Join(",", l);
    public static List<int> SoTu(string s) => s.Split(',', StringSplitOptions.RemoveEmptyEntries).Select(x => int.TryParse(x, out var n) ? n : 0).Where(n => n > 0).ToList();

    private static string Nen(string s)
    {
        using var ms = new MemoryStream();
        using (var gz = new GZipStream(ms, CompressionLevel.SmallestSize)) gz.Write(Encoding.UTF8.GetBytes(s));
        return Convert.ToBase64String(ms.ToArray());
    }
    private static string Mo(string z)
    {
        using var gz = new GZipStream(new MemoryStream(Convert.FromBase64String(z)), CompressionMode.Decompress);
        using var r = new StreamReader(gz, Encoding.UTF8);
        return r.ReadToEnd();
    }

    private static PhieuLuu LtOf(JsonObject r) => new(S(r["id"]), S(r["ts"]), S(r["by"]), S(r["kho"]), S(r["khu"]), S(r["d"]), S(r["mode"]), Num(r["tang"]) > 0, S(r["t"]),
        (int)Num(r["n"]), (int)Num(r["hang"]), S(r["cach"]), Math.Max(1, (int)Num(r["lan"])), S(r["ngayTon"])) { Z = S(r["z"]), Sig = S(r["sig"]) };
    private static JsonObject LtRow(PhieuLuu p) => new()
    {
        ["id"] = p.Id, ["ts"] = p.Ts, ["by"] = p.By, ["kho"] = p.Kho, ["khu"] = p.Khu, ["d"] = p.Days, ["mode"] = p.Mode, ["tang"] = p.Tang ? 1 : 0, ["t"] = p.Tangs,
        ["n"] = p.Dong, ["hang"] = p.CoHang, ["cach"] = p.Cach, ["lan"] = p.Lan, ["ngayTon"] = p.NgayTon, ["sig"] = p.Sig, ["z"] = p.Z,
    };
    /// <summary>Đọc thẳng (lỗi thì ném ra): đường ghi KHÔNG được coi «đọc lỗi» là bảng rỗng rồi ghi đè mất phiếu cũ.</summary>
    private List<PhieuLuu> LtDoc() => (JsonNode.Parse(_src().Read(Db, SheetLuuTru)) as JsonArray ?? new()).OfType<JsonObject>().Select(LtOf).Where(p => p.Id.Length > 0).ToList();
    private void LtGhi(List<PhieuLuu> l) => _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetLuuTru] = new JsonArray(l.Select(p => (JsonNode)LtRow(p)).ToArray()) });
    /// <summary>Đọc – sửa – ghi; máy khác vừa ghi chen vào thì đọc lại rồi làm lại.</summary>
    private void LtSua(Func<List<PhieuLuu>, bool> sua)
    {
        for (var lan = 1; ; lan++)
        {
            var l = LtDoc();
            if (!sua(l)) return;
            try { LtGhi(l); return; }
            catch (SheetConflictException) when (lan < 3) { }
        }
    }

    /// <summary>Phiếu đã lưu, mới nhất trước.</summary>
    public List<PhieuLuu> LuuTruList() { RequireView(); return LtDoc().OrderByDescending(p => p.Ts, StringComparer.Ordinal).ToList(); }
    public static KkSheet MoPhieuLuu(PhieuLuu p) => MoKk(Mo(p.Z));

    /// <summary>Lưu phiếu vừa in / xuất (<paramref name="chup"/> từ <see cref="ChupKk"/>). Cùng người in rồi xuất lại đúng phiếu đó trong ngày → vẫn 1 dòng, tăng số lần.</summary>
    public PhieuLuu LuuTru(string chup, string cach)
    {
        RequireEdit();
        var k = MoKk(chup); var by = UserName; var now = DateTime.Now; var ts = now.ToString("yyyy-MM-dd'T'HH:mm:ss", CultureInfo.InvariantCulture);
        var sig = Convert.ToHexString(SHA256.HashData(Encoding.UTF8.GetBytes(chup)))[..24];
        var rows = k.Pages.SelectMany(p => p.Rows).ToList();
        PhieuLuu kq = null!;
        LtSua(l =>
        {
            var i = l.FindIndex(p => p.Sig == sig && p.By == by && p.Ts.StartsWith(ts[..10], StringComparison.Ordinal));
            if (i >= 0) { var c = l[i]; l[i] = kq = c with { Ts = ts, Lan = c.Lan + 1, Cach = c.Cach.Contains(cach) ? c.Cach : "In + Excel" }; }
            else
                l.Add(kq = new PhieuLuu("p" + Guid.NewGuid().ToString("N")[..12], ts, by, k.Kho, k.Khu, SoRa(k.Ds), k.Mode, k.Tang, SoRa(k.Ts), rows.Count, rows.Count(r => r.Ma.Length > 0 && r.Ma != "trống"), cach, 1, DataDate)
                { Sig = sig, Z = Nen(chup) });
            return true;
        });
        return kq;
    }

    public int XoaLuuTru(IReadOnlyCollection<string> ids)
    {
        RequireEdit(); _session.Viec(PermKey + ".xoa");
        var xoa = new List<PhieuLuu>();
        LtSua(l => { xoa = l.Where(p => ids.Contains(p.Id)).ToList(); return l.RemoveAll(p => ids.Contains(p.Id)) > 0; });
        if (xoa.Count > 0) Log("xóa phiếu in vị trí đã lưu trữ", string.Join("; ", xoa.Select(p => $"{p.Ten} {p.Luc:dd/MM/yyyy HH:mm}")));
        return xoa.Count;
    }
}
