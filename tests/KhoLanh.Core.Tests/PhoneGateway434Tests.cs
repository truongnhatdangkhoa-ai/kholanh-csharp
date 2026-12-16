using System.Text.Json.Nodes;
using KhoLanh.Core.PhoneSync;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.434: điện thoại nối thẳng máy chủ — cổng /dt nói đúng lệnh Code.gs, số sống, phiếu trừ tồn ngay, lệnh khác trả DT_SKIP để điện thoại về Google Sheet.</summary>
public class PhoneGateway434Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-dt-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private readonly List<JsonObject> _mirrored = new();
    private bool _ready = true;
    private int _pqReads;
    private List<Dictionary<string, JsonNode?>> _pq;

    public PhoneGateway434Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "QT", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
        _pq = new() { Pq("kho1", "mk123456", "xuat", "M02,M01VT,LX"), Pq("khoa", "mk999999", "xuat", "M02", "Tắt"), Pq("sep", "sep12345", "quantri", "") };
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static Dictionary<string, JsonNode?> Pq(string ten, string mk, string quyen, string kho, string tt = "Bật") => new()
    {
        ["tokenHash"] = PhoneGateway.Sha256Hex(mk), ["ten"] = ten, ["tenHienThi"] = ten.ToUpperInvariant(), ["quyen"] = quyen, ["kho"] = kho, ["trangThai"] = tt,
    };
    private static JsonArray A(params JsonObject[] o) => new(o.Select(x => (JsonNode)x).ToArray());
    private static JsonArray Cell(string json) => A(new JsonObject { ["data"] = "__JSON__" + json });

    private PhoneGateway Gw()
    {
        _s.Lan.Write("ton-kho-gui", new Dictionary<string, JsonArray?>
        {
            ["DuLieuChinh"] = A(new JsonObject { ["Mã hàng"] = "G1", ["Tên hàng"] = "TÔM, BLOCK", ["Số lô"] = "LO1", ["Size"] = "NL85", ["Phiếu nhập/Voucher"] = "PN1", ["Số kiện"] = 10, ["Trọng Lượng (KG)"] = 100 },
                                new JsonObject { ["Mã hàng"] = "G2", ["Tên hàng"] = "TÔM, CKQ", ["Số lô"] = "LOX", ["Size"] = "50", ["Phiếu nhập/Voucher"] = "PN2", ["Số kiện"] = 5, ["Trọng Lượng (KG)"] = 50 }),
            ["DuLieuMeta"] = Cell("{\"importedAt\":1795000000000,\"dataDate\":\"22/11/2026\"}"),
        });
        _s.Lan.Write("ton-vi-tri-an-an", new Dictionary<string, JsonArray?>
        {
            ["ViTriMeta"] = Cell("{\"importedAt\":1795000000000,\"dataDate\":\"23/11/2026\"}"),
            ["ViTri"] = A(new JsonObject { ["Mã hàng"] = "VRHLA", ["Tên hàng"] = "Tôm", ["ĐVT"] = "Kiện", ["Lô (Batch)"] = "L1", ["Vị trí"] = "A.01", ["SL Tồn"] = 10, ["T.Lượng"] = 10 }),
        });
        return new PhoneGateway(_s)
        {
            ReadPq = _ => { _pqReads++; return Task.FromResult(_pq); },
            Mirror = (o, _) => { lock (_mirrored) _mirrored.Add(o); return Task.CompletedTask; },
            ReadyOverride = () => _ready,
            MaxAge = TimeSpan.FromMinutes(10),
        };
    }
    private static JsonObject Req(string action, string tk = "kho1", string mk = "mk123456", JsonObject? extra = null)
    {
        var o = new JsonObject { ["token"] = mk, ["nguoiDung"] = tk, ["action"] = action };
        foreach (var (k, v) in extra ?? new()) o[k] = v?.DeepClone();
        return o;
    }
    private static JsonObject Phieu(string id, string module, params JsonObject[] items) => new() { ["phieu"] = new JsonObject { ["id"] = id, ["maPhieu"] = "PX-" + id[^4..], ["module"] = module, ["ghiChu"] = "gc", ["nguoiTao"] = "tự gõ", ["items"] = A(items.Select(x => (JsonObject)x.DeepClone()).ToArray()) } };
    private static double Kien(JsonObject res, string ma)
    {
        var h = (res["headers"] as JsonArray)!.Select(x => x!.ToString()).ToList();
        var row = (res["rows"] as JsonArray)!.OfType<JsonArray>().First(r => r[h.IndexOf("Mã hàng")]!.ToString() == ma);
        return double.Parse(row[h.IndexOf("Số kiện")]!.ToJsonString(), System.Globalization.CultureInfo.InvariantCulture);
    }

    [Fact]
    public void Dang_o_nhu_Google_Sheet_tra_ve()
    {
        var t = PhoneGateway.SheetLike(new[] { "a", "b", "c" }, new()
        {
            new() { ["a"] = 1, ["b"] = "x", ["c"] = 2.5 },
            new() { ["a"] = "", ["b"] = 3, ["c"] = null },
            new() { ["a"] = "", ["b"] = "", ["c"] = "" },   // dòng trống → bỏ (readTab_)
        });
        Assert.Equal(2, t.Rows.Count);
        Assert.Equal("1", t.Rows[0][0]!.ToJsonString());          // cột toàn số giữ số
        Assert.Equal("3", t.Rows[1][1]!.GetValue<string>());          // cột có chữ → chữ
        Assert.Equal("", t.Rows[1][2]!.GetValue<string>());
        Assert.Equal(-1, new PhoneGateway.VTab(new() { "Tồn cuối" }, new()).Find("Ton cuoi x"));
        Assert.Equal(0, new PhoneGateway.VTab(new() { "Tồn Cuối" }, new()).Find("ton cuoi"));
        Assert.Equal(1234.5, PhoneGateway.LooseNum(JsonValue.Create("1,234.5")));
        Assert.Equal(9698.4, PhoneGateway.LooseNum(JsonValue.Create("9.698,4")));
    }

    [Fact]
    public void Nhan_tai_khoan_nhu_Code_gs()
    {
        var h = PhoneGateway.Sha256Hex("mk123456");
        Assert.Equal("KHO1", PhoneGateway.Find(_pq, h, "Kho1", out _)!.HienThi);    // tên không phân biệt hoa thường
        Assert.Null(PhoneGateway.Find(_pq, h, "nguoikhac", out var seen)); Assert.True(seen);
        Assert.Null(PhoneGateway.Find(_pq, PhoneGateway.Sha256Hex("mk999999"), "khoa", out _));   // đã khóa
        var sep = PhoneGateway.Find(_pq, PhoneGateway.Sha256Hex("sep12345"), "sep", out _)!;
        Assert.True(sep.QuanLy); Assert.Contains("KK", sep.Kho);                                   // Quản trị chưa lưu kho = đủ kho
        Assert.Null(PhoneGateway.Find(_pq, PhoneGateway.Sha256Hex("sai"), "kho1", out seen)); Assert.False(seen);
    }

    [Fact]
    public async Task Doc_ton_song_va_lenh_khac_ve_Google_Sheet()
    {
        var g = Gw();
        var ping = await g.HandleAsync(new JsonObject { ["action"] = "dt.ping" });
        Assert.True(ping["ready"]!.GetValue<bool>());

        var r = await g.HandleAsync(Req("tonKhoGui"));
        Assert.True(r["ok"]!.GetValue<bool>());
        Assert.Equal(10, Kien(r, "G1"));
        Assert.Empty((JsonObject)r["pending"]!);
        Assert.Equal("pc", r["meta"]!["dtVia"]!.ToString());
        Assert.False(string.IsNullOrEmpty(r["meta"]!["lastPushAt_M02"]?.ToString()));
        var stamp = r["meta"]!["lastPushAt_M02"]!.ToString();

        // không đổi dữ liệu → mốc giữ nguyên (điện thoại không tải lại mỗi phút)
        var st = await g.HandleAsync(Req("trangThai"));
        Assert.Equal(stamp, st["meta"]!["lastPushAt_M02"]!.ToString());
        Assert.Null(st["meta"]!["lastPushAt_M01"]);                    // không có quyền kho M01 → không dựng

        Assert.Equal(PhoneGateway.Skip, (await g.HandleAsync(Req("phieu")))["code"]!.ToString());        // lệnh chưa làm ở máy chủ → Sheet
        Assert.Equal(PhoneGateway.Skip, (await g.HandleAsync(Req("tonKhoGui", mk: "sai")))["code"]!.ToString());   // không nhận ra → Sheet tự báo
        Assert.Equal("FORBIDDEN", (await g.HandleAsync(Req("viTriBot")))["code"]!.ToString());
        _ready = false;
        Assert.Equal(PhoneGateway.Skip, (await g.HandleAsync(Req("tonKhoGui")))["code"]!.ToString());   // chưa kéo phiếu đêm qua
        Assert.False((await g.HandleAsync(new JsonObject { ["action"] = "dt.ping" }))["ready"]!.GetValue<bool>());
        _ready = true;
        g.On = false;
        Assert.Equal(PhoneGateway.Skip, (await g.HandleAsync(Req("tonKhoGui")))["code"]!.ToString());
    }

    [Fact]
    public async Task Phieu_noi_thang_tru_ton_ngay_khong_tru_2_lan_va_chep_len_Sheet()
    {
        var g = Gw();
        var it = new JsonObject { ["maHang"] = "G1", ["soLo"] = "LO1", ["size"] = "NL85", ["phieuNhap"] = "PN1", ["soLuongXuat"] = 3 };
        var r = await g.HandleAsync(Req("taoPhieu", extra: Phieu("dt_abc123456", "M02", it)));
        Assert.True(r["ok"]!.GetValue<bool>(), r.ToJsonString());
        Assert.True(r["daXuLy"]!.GetValue<bool>());
        Assert.Equal(7, Kien(await g.HandleAsync(Req("tonKhoGui")), "G1"));      // số sống trừ ngay
        var hd = _s.Lan.Read("ton-kho-gui", "PhieuXuat");
        Assert.Contains("dt_abc123456", hd); Assert.Contains("KHO1", hd);         // người tạo theo tài khoản, không theo chữ gõ

        // gửi lại cùng phiếu (rớt mạng lúc chờ trả lời) → không trừ lần 2
        var again = await g.HandleAsync(Req("taoPhieu", extra: Phieu("dt_abc123456", "M02", it)));
        Assert.True(again["duplicate"]!.GetValue<bool>());
        Assert.Equal(7, Kien(await g.HandleAsync(Req("tonKhoGui")), "G1"));

        var over = await g.HandleAsync(Req("taoPhieu", extra: Phieu("dt_over123456", "M02", new JsonObject { ["maHang"] = "G1", ["soLo"] = "LO1", ["size"] = "NL85", ["phieuNhap"] = "PN1", ["soLuongXuat"] = 8 })));
        Assert.Equal("THIEU_HANG", over["code"]!.ToString());
        Assert.Contains("còn 7, xin xuất 8", over["error"]!.ToString());

        var vt = await g.HandleAsync(Req("taoPhieu", extra: Phieu("dt_vt12345678", "M01VT", new JsonObject { ["maHang"] = "VRHLA", ["itemKey"] = "VRHLA|L1|A.01#0", ["soLuongXuat"] = 4 })));
        Assert.True(vt["ok"]!.GetValue<bool>(), vt.ToJsonString());
        Assert.Contains("\"SL Tồn\":6", _s.Lan.Read("ton-vi-tri-an-an", "ViTri"));

        Assert.Equal("FORBIDDEN", (await g.HandleAsync(Req("taoPhieu", extra: Phieu("dt_m01x2345678", "M01", it))))["code"]!.ToString());   // không có kho M01

        for (var i = 0; i < 50 && (_mirrored.Count < 2 || g.MirrorPending > 0); i++) await Task.Delay(100);
        lock (_mirrored)
        {
            Assert.Equal(new[] { "dt_abc123456", "dt_vt12345678" }, _mirrored.Select(m => m["phieu"]!["id"]!.ToString()).ToArray());
            Assert.Equal("kho1", _mirrored[0]["phieu"]!["nguoiDung"]!.ToString());
            Assert.Equal("3", _mirrored[0]["items"]![0]!["soLuongXuat"]!.ToJsonString());
        }
        Assert.Equal(0, g.MirrorPending);
        Assert.Equal(2, g.DirectSlips);
    }
}

/// <summary>1.434: đường /dt trên cổng HTTP của đường hầm — trả JSON + CORS cho app.kcenter.xyz / APK; /kl (máy PC) không đổi.</summary>
public class PhoneGatewayHttp434Tests
{
    [Fact]
    public async Task Duong_dt_tra_JSON_co_CORS()
    {
        var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); var port = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        {
            using var srv = new KhoLanh.Core.Lan.LanHttpServer(port, () => "k", (r, ip) => new JsonObject())
            { PhoneHandler = (body, ip) => Task.FromResult("{\"ok\":true,\"echo\":" + body + "}") };
            using var http = new HttpClient();
            var res = await http.PostAsync($"http://127.0.0.1:{port}/dt", new StringContent("{\"action\":\"dt.ping\"}", System.Text.Encoding.UTF8, "text/plain"));
            Assert.Equal("*", res.Headers.GetValues("Access-Control-Allow-Origin").Single());
            Assert.Contains("\"echo\":{\"action\":\"dt.ping\"}", await res.Content.ReadAsStringAsync());
            var opt = await http.SendAsync(new HttpRequestMessage(HttpMethod.Options, $"http://127.0.0.1:{port}/dt"));
            Assert.Equal(System.Net.HttpStatusCode.NoContent, opt.StatusCode);
            Assert.Equal("KhoLanh OK", await http.GetStringAsync($"http://127.0.0.1:{port}/"));
        }
    }
}
