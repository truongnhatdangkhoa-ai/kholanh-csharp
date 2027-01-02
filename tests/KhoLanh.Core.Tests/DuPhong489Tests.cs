using System.Net;
using System.Net.Sockets;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core;
using KhoLanh.Core.DuPhong;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.489: máy chủ chép bản sao đã mã hóa lên Supabase (giả lập đúng luật của deploy/supabase/*.sql).</summary>
public class DuPhong489Tests : IDisposable
{
    internal const string Url = "https://abcdefghijklmnopqrst.supabase.co", KhoaCk = "sb_publishable_abcdefghijklmnop123456";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kl-dp489-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    internal sealed class SupabaseGia : HttpMessageHandler
    {
        public readonly Dictionary<string, (long V, string B, byte[] D)> Bang = new();
        public readonly List<string> Lenh = new();
        public readonly List<string> Than = new();
        public string? Ma, Pc; public long? KyXong, Seq; public DateTimeOffset DongBo; public long Ky, DungLuong = 10_000_000;
        public readonly Dictionary<string, (long V, byte[] D, byte[]? G)> Dem = new(); public long DemSo; public bool Dong;
        public int ConGhi = int.MaxValue;   // số lần ghi bản đêm còn nhận, hết thì như máy chủ vừa mở
        public bool DutMang; public int DutSauKhiGhi;   // ghi xong rồi mới mất câu trả lời

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage q, CancellationToken ct)
        {
            if (DutMang) throw new HttpRequestException("mất mạng");
            var ham = q.RequestUri!.AbsolutePath.Split('/').Last();
            var than = await q.Content!.ReadAsStringAsync(ct);
            lock (this) return XuLy(q, ham, than);
        }

        private HttpResponseMessage XuLy(HttpRequestMessage q, string ham, string than)
        {
            Lenh.Add(ham); Than.Add(than);
            if (q.Headers.GetValues("apikey").Single() != KhoaCk) return Tra(HttpStatusCode.Unauthorized, "{}");
            var b = JsonNode.Parse(than)!;
            var ma = b["p_ma"]!.ToString();
            HttpResponseMessage Loi(string s) => Tra(HttpStatusCode.BadRequest, new JsonObject { ["code"] = "P0001", ["message"] = s }.ToJsonString());
            if (ham == "kl_may_chu") Ma ??= ma;
            if (Ma is null) return Loi("KL_CHUA_GHEP");
            if (Ma != ma) return Loi("KL_SAI_MA");
            switch (ham)
            {
                case "kl_may_chu":
                {
                    var (pc, ky) = (b["p_pc"]!.ToString(), b["p_nhiem_ky"]!.GetValue<long>());
                    if (Pc is not null && Pc != pc && ky <= Ky) return Loi("KL_MAY_KHAC");
                    Pc = pc; Ky = ky; Dong = false;
                    return Tra(HttpStatusCode.OK, new JsonObject { ["so_bang"] = Bang.Count, ["dung_luong"] = DungLuong, ["dem"] = Dem.Count }.ToJsonString());
                }
                case "kl_chep":
                    if (Pc != b["p_pc"]!.ToString() || Ky != b["p_nhiem_ky"]!.GetValue<long>()) return Loi("KL_MAY_KHAC");
                    Dong = false;
                    foreach (var x in b["p_bang"]!.AsArray())
                        if (x!["d"] is null) Bang.Remove(x["m"]!.ToString());
                        else Bang[x["m"]!.ToString()] = (x["v"]!.GetValue<long>(), x["b"]!.ToString(), Convert.FromBase64String(x["d"]!.ToString()));
                    if (b["p_xong"]!.GetValue<bool>()) { (KyXong, Seq, DongBo) = (Ky, b["p_seq"]!.GetValue<long>(), DateTimeOffset.UtcNow); }
                    if (DutSauKhiGhi > 0) { DutSauKhiGhi--; throw new HttpRequestException("mất câu trả lời"); }
                    return Tra(HttpStatusCode.OK, "1");
                case "kl_trang_thai":
                    return Tra(HttpStatusCode.OK, new JsonObject { ["ky"] = Ky, ["ky_xong"] = KyXong, ["seq"] = Seq, ["dong_bo"] = KyXong is null ? null : DongBo.ToUnixTimeMilliseconds(), ["dem_so"] = DemSo, ["dong"] = Dong }.ToJsonString());
                case "kl_dong": Dong = true; return Tra(HttpStatusCode.OK, "");
                case "kl_dem_muc":
                    return Tra(HttpStatusCode.OK, new JsonObject { ["so"] = DemSo, ["ds"] = new JsonArray(Dem.Select(p => (JsonNode)new JsonObject { ["m"] = p.Key, ["v"] = p.Value.V, ["n"] = (long)p.Value.D.Length }).ToArray()) }.ToJsonString());
                case "kl_dem_tai":
                    return Tra(HttpStatusCode.OK, new JsonArray(b["p_bang"]!.AsArray().Select(x => x!.ToString()).Where(Dem.ContainsKey).Select(m => (JsonNode)new JsonObject
                        { ["m"] = m, ["v"] = Dem[m].V, ["d"] = Convert.ToBase64String(Dem[m].D), ["g"] = b["p_goc"]!.GetValue<bool>() && Dem[m].G is { } g ? Convert.ToBase64String(g) : null }).ToArray()).ToJsonString());
                case "kl_dem_ghi":
                {
                    if (!Dong || ConGhi <= 0) return Loi("KL_MAY_CHU_MO");
                    ConGhi--;
                    if (KyXong != Ky || Ky != b["p_ky"]!.GetValue<long>() || Seq != b["p_seq"]!.GetValue<long>()) return Loi("KL_NEN_CU");
                    var m = b["p_bang"]!.ToString();
                    if ((Dem.TryGetValue(m, out var cu) ? cu.V : 0) != b["p_ver"]!.GetValue<long>()) return Tra(HttpStatusCode.OK, new JsonObject { ["ok"] = false, ["so"] = DemSo }.ToJsonString());
                    DemSo++;
                    Dem[m] = (DemSo, Convert.FromBase64String(b["p_d"]!.ToString()), Dem.ContainsKey(m) ? cu.G : Bang.TryGetValue(m, out var bg) ? bg.D : null);
                    if (DutSauKhiGhi > 0) { DutSauKhiGhi--; throw new HttpRequestException("mất câu trả lời"); }
                    return Tra(HttpStatusCode.OK, new JsonObject { ["ok"] = true, ["so"] = DemSo }.ToJsonString());
                }
                case "kl_dem_xoa":
                    if (Pc != b["p_pc"]!.ToString() || Ky != b["p_nhiem_ky"]!.GetValue<long>()) return Loi("KL_MAY_KHAC");
                    foreach (var x in b["p_ds"]!.AsArray()) if (Dem.TryGetValue(x!["m"]!.ToString(), out var co) && co.V == x["v"]!.GetValue<long>()) { Dem.Remove(x["m"]!.ToString()); DemSo++; }
                    return Tra(HttpStatusCode.OK, "1");
                case "kl_muc_luc":
                    return Tra(HttpStatusCode.OK, new JsonArray(Bang.Select(p => (JsonNode)new JsonObject { ["m"] = p.Key, ["v"] = p.Value.V, ["b"] = p.Value.B, ["n"] = (long)p.Value.D.Length }).ToArray()).ToJsonString());
                case "kl_tai":
                    return Tra(HttpStatusCode.OK, new JsonArray(b["p_bang"]!.AsArray().Select(x => x!.ToString()).Where(Bang.ContainsKey)
                        .Select(m => (JsonNode)new JsonObject { ["m"] = m, ["v"] = Bang[m].V, ["b"] = Bang[m].B, ["d"] = Convert.ToBase64String(Bang[m].D) }).ToArray()).ToJsonString());
            }
            return Tra(HttpStatusCode.NotFound, "{\"code\":\"PGRST202\"}");
        }

        private static HttpResponseMessage Tra(HttpStatusCode c, string s) => new(c) { Content = new StringContent(s, Encoding.UTF8, "application/json") };
    }

    private AppServices May(string ten, string vai = LanService.RoleServer)
    {
        var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); var port = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop();
        var path = Path.Combine(_root, ten, "kho.db");
        var s0 = new AppServices(path);
        s0.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); s0.Auth.Login("admin", "matkhau1");
        s0.Settings.Set("lan_addrs", $"127.0.0.1:{port}");
        LanService.Configure(s0.Settings, s0.Session, vai, null, port);
        var s = new AppServices(path);
        s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = 0.05; s.Lan.Start(); _live.Add(s);
        var end = DateTime.Now.AddSeconds(15);
        while (!s.Lan.Serving && DateTime.Now < end) Thread.Sleep(20);
        Assert.True(s.Lan.Serving);
        return s;
    }

    private static DuPhongService Dp(AppServices s, SupabaseGia g)
    {
        var d = new DuPhongService(() => s.Lan, s.Modules, s.Settings, s.Session, g);
        d.Luu(Url + "/rest/v1/", KhoaCk, true);
        return d;
    }

    private static void Ghi(AppServices s, string sheet, params string[] ma) =>
        s.Lan.Write("vi-tri", new Dictionary<string, JsonArray?> { [sheet] = new JsonArray(ma.Select(m => (JsonNode)new JsonObject { ["ma"] = m }).ToArray()) });

    [Fact]
    public async Task Chep_len_chi_gui_phan_doi_va_so_khop()
    {
        var s = May("chu"); var g = new SupabaseGia(); var d = Dp(s, g);
        Ghi(s, "TonBiMat", "TÔM-BÍ-MẬT"); Ghi(s, "B", "b1");
        Assert.True(await d.ChayAsync() >= 2);
        Assert.Equal(s.Modules.AllVersions().Count(), g.Bang.Count);
        // Supabase không thấy tên bảng, nội dung, khóa LAN
        Assert.All(g.Than, t => { Assert.DoesNotContain("TonBiMat", t); Assert.DoesNotContain("vi-tri", t); Assert.DoesNotContain(s.Lan.Key, t); });
        Assert.All(g.Bang.Values, b => Assert.False(b.D.AsSpan().IndexOf(Encoding.UTF8.GetBytes("BÍ-MẬT")) >= 0));
        var r = await d.SoLaiAsync();
        Assert.True(r.Dat); Assert.Equal(g.Bang.Count, r.Khop);

        // không đổi gì → không gọi gì thêm
        var n = g.Lenh.Count; Assert.Equal(0, await d.ChayAsync()); Assert.Equal(n, g.Lenh.Count);
        // đổi một bảng → gửi đúng một bảng
        Ghi(s, "B", "b1", "b2");
        Assert.Equal(1, await d.ChayAsync()); Assert.Equal(n + 1, g.Lenh.Count);
        // 1.490: lưu lại y nội dung cũ → phiên bản tăng, bản sao cũng phải mang phiên bản mới
        Ghi(s, "B", "b1", "b2"); await d.ChayAsync();
        Assert.Equal(s.Modules.ReadVersioned("vi-tri", "B").Version, g.Bang[new DuPhongKhoa(s.Lan.KhoaPhu("kholanh-du-phong-v1")!).Ma("vi-tri", "B")].V);
        // sửa hỏng / đổi chỗ khối trên Supabase → phát hiện
        var hai = g.Bang.Keys.Take(2).ToArray();
        (g.Bang[hai[0]], g.Bang[hai[1]]) = (g.Bang[hai[1]], g.Bang[hai[0]]);
        r = await d.SoLaiAsync();
        Assert.False(r.Dat); Assert.Equal(2, r.Lech.Count);
    }

    [Fact]
    public async Task Mo_lai_app_chi_gui_bang_lech_va_xoa_bang_thua()
    {
        var s = May("chu"); var g = new SupabaseGia(); var d = Dp(s, g);
        Ghi(s, "A", "a"); Ghi(s, "B", "b"); await d.ChayAsync();
        var co = g.Bang.Count;
        g.Bang[new string('a', 64)] = (1, new string('b', 64), new byte[40]);   // bảng máy chủ không còn
        g.Bang.Remove(new DuPhongKhoa(s.Lan.KhoaPhu("kholanh-du-phong-v1")!).Ma("vi-tri", "A"));
        var d2 = Dp(s, g);
        Assert.Equal(2, await d2.ChayAsync());
        Assert.Equal(co, g.Bang.Count);
        Assert.True((await d2.SoLaiAsync()).Dat);
    }

    [Fact]
    public async Task Mat_mang_thi_bao_loi_roi_gui_bu_khong_sot()
    {
        var s = May("chu"); var g = new SupabaseGia(); var d = Dp(s, g); d.GoiToiDa = 300;   // mỗi lệnh ~1 bảng
        for (var i = 0; i < 6; i++) Ghi(s, "S" + i, "x" + i, new string('y', 50 + i));
        await d.ChayAsync();
        Assert.True(g.Lenh.Count(x => x == "kl_chep") > 3);
        g.DutMang = true; Ghi(s, "S1", "mới");
        await Assert.ThrowsAnyAsync<Exception>(() => d.ChayAsync());
        Assert.Contains("Không nối được", d.Loi);
        Assert.Contains("mới", s.Modules.ReadVersioned("vi-tri", "S1").Json.Replace("\\u1EDB", "ớ"));   // lưu của người dùng vẫn còn
        g.DutMang = false; g.DutSauKhiGhi = 1; Ghi(s, "S2", "mới 2");
        await Assert.ThrowsAnyAsync<Exception>(() => d.ChayAsync());
        await d.ChayAsync();
        Assert.Equal("", d.Loi);
        Assert.True((await d.SoLaiAsync()).Dat);
    }

    [Fact]
    public async Task Khoa_LAN_khac_hoac_het_cho_thi_khong_ghi()
    {
        var a = May("a"); var g = new SupabaseGia(); Ghi(a, "A", "a"); await Dp(a, g).ChayAsync();
        var truoc = g.Bang.Count;
        var b = May("b"); Ghi(b, "A", "khác"); var db = Dp(b, g);
        await Assert.ThrowsAsync<BusinessException>(() => db.ChayAsync());
        Assert.Contains("khóa LAN khác", db.Loi); Assert.Equal(truoc, g.Bang.Count);

        var d = Dp(a, g); g.DungLuong = 460L << 20; Ghi(a, "A", "a", "b");
        await Assert.ThrowsAsync<BusinessException>(() => d.ChayAsync());
        Assert.Contains("tạm ngừng", d.Loi);
    }

    [Fact]
    public async Task Tat_thi_khong_goi_mang_va_chi_Quan_tri_duoc_cai()
    {
        var s = May("chu"); var g = new SupabaseGia(); var d = Dp(s, g); d.Tat();
        Ghi(s, "A", "a"); Assert.Equal(0, await d.ChayAsync()); Assert.Empty(g.Lenh);
        if (OperatingSystem.IsWindows()) Assert.DoesNotContain(KhoaCk, s.Settings.Get(DuPhongService.KeyKhoa));   // DPAPI chỉ có ở Windows
        s.Auth.CreateUser("nhanvien", "NV", "matkhau2", KhoLanh.Core.Models.Roles.Staff); s.Auth.Login("nhanvien", "matkhau2");
        Assert.Throws<BusinessException>(() => d.Luu(Url, KhoaCk, true));
    }

    [Fact]
    public void Chi_nhan_dia_chi_Supabase_va_khoa_cong_khai()
    {
        Assert.Equal(Url, DuPhongService.ChuanUrl(" abcdefghijklmnopqrst.supabase.co/rest/v1/ "));
        foreach (var u in new[] { "", "http://abcdefghijklmnopqrst.supabase.co", "https://abcdefghijklmnopqrst.supabase.co.xau.com", "https://a@abcdefghijklmnopqrst.supabase.co", "https://supabase.com/dashboard/project/abc" })
            Assert.Throws<BusinessException>(() => DuPhongService.ChuanUrl(u));
        static string Jwt(string vai) => "eyJhbGciOiJIUzI1NiJ9." + Convert.ToBase64String(Encoding.UTF8.GetBytes("{\"role\":\"" + vai + "\"}")).TrimEnd('=') + ".ky";
        Assert.Equal(KhoaCk, DuPhongService.ChuanKhoa(KhoaCk + "\n"));
        Assert.Equal(Jwt("anon"), DuPhongService.ChuanKhoa(Jwt("anon")));
        foreach (var k in new[] { "sb_secret_abcdefghijklmnop123456", Jwt("service_role") })
            Assert.Contains("BÍ MẬT", Assert.Throws<BusinessException>(() => DuPhongService.ChuanKhoa(k)).Message);
        Assert.Throws<BusinessException>(() => DuPhongService.ChuanKhoa("abc"));
    }
}
