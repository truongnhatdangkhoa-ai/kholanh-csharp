using System.Net;
using System.Net.Sockets;
using System.Text;
using System.Text.Json.Nodes;
using KhoLanh.Core;
using KhoLanh.Core.DuPhong;
using KhoLanh.Core.Lan;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.Tests.DuPhong489Tests;

namespace KhoLanh.Core.Tests;

/// <summary>1.491: máy chủ tắt, máy con lưu lên database dự phòng, máy khác thấy ngay; máy chủ mở lại lấy về gộp, không mất và không nhân đôi dòng.</summary>
public class DuPhongLuuDem491Tests : IDisposable
{
    private const string Db = "ton-kho-an-an";
    private readonly string _root = Path.Combine(Path.GetTempPath(), "kl-dp491-" + Guid.NewGuid().ToString("N"));
    private readonly List<AppServices> _live = new();
    private readonly SupabaseGia _g = new();
    private readonly Dictionary<AppServices, DuPhongService> _dp = new();

    public void Dispose()
    {
        foreach (var s in _live) s.Lan.Dispose();
        SqliteConnection.ClearAllPools();
        try { Directory.Delete(_root, true); } catch { }
    }

    private int _cong;
    private string Cai(string ten, string vai, string? ma)
    {
        if (_cong == 0) { var l = new TcpListener(IPAddress.Loopback, 0); l.Start(); _cong = ((IPEndPoint)l.LocalEndpoint).Port; l.Stop(); }
        var path = Path.Combine(_root, ten, "kho.db");
        var s = new AppServices(path);
        s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); s.Auth.Login("admin", "matkhau1");
        s.Auth.CreateUser("quanly", "Quản trị 2", "matkhau1", KhoLanh.Core.Models.Roles.Admin);
        s.Settings.Set("lan_addrs", $"127.0.0.1:{_cong}"); s.Settings.Set("lan_name", ten);
        LanService.Configure(s.Settings, s.Session, vai, ma, _cong);
        return path;
    }

    private AppServices Mo(string path)
    {
        var s = new AppServices(path);
        s.Auth.Login("admin", "matkhau1");
        s.Lan.TickMs = 40; s.Lan.Speed = 0.05;
        var d = new DuPhongService(() => s.Lan, s.Modules, s.Settings, s.Session, _g);
        d.Noi(s.Lan); _dp[s] = d;
        s.Lan.Start(); _live.Add(s);
        return s;
    }

    private void Tat(AppServices s) { s.Lan.Dispose(); _live.Remove(s); }

    private static void Cho(Func<bool> ok, string viec)
    {
        var end = DateTime.Now.AddSeconds(15);
        while (DateTime.Now < end) { if (ok()) return; Thread.Sleep(30); }
        Assert.Fail("Hết giờ chờ: " + viec);
    }

    private static void Ghi(AppServices s, string sheet, params string[] ma)
    {
        s.Lan.Read(Db, sheet);
        s.Lan.Write(Db, new Dictionary<string, JsonArray?> { [sheet] = Dong(ma) });
    }
    private static JsonArray Dong(params string[] ma) => new(ma.Select(m => (JsonNode)new JsonObject { ["ma"] = m }).ToArray());
    private static string Doc(AppServices s, string sheet) => string.Join(",", JsonNode.Parse(s.Modules.ReadVersioned(Db, sheet).Json)!.AsArray().Select(r => r!["ma"]!.ToString()));

    private AppServices _chu = null!, _a = null!, _b = null!, _c = null!, _d = null!; private string _pc = "";

    /// <summary>Máy chủ + máy A (admin, được lưu ban đêm) + máy B (bLuu = false: đăng nhập «quanly», không được lưu), rồi tắt máy chủ. Bảng T = x,y,z.</summary>
    private void DenDem(bool bLuu = true, bool tatCa = false, Action? truocKhiTat = null)
    {
        _pc = Cai("chu", LanService.RoleServer, null);
        _chu = Mo(_pc); Cho(() => _chu.Lan.Serving, "máy chủ lên");
        _dp[_chu].Luu(Url, KhoaCk, true);
        Ghi(_chu, "T", "x", "y", "z"); truocKhiTat?.Invoke();
        _dp[_chu].DatTaiKhoanGhi(new[] { tatCa ? DuPhongService.MoiTk : "Admin" });   // không phân biệt hoa thường; đặt trước khi máy con nối lần đầu
        var ma = _chu.Lan.ConnectionCode();
        _a = Mo(Cai("may-a", LanService.RoleClient, ma)); _b = Mo(Cai("may-b", LanService.RoleClient, ma));
        if (!bLuu) _b.Auth.Login("quanly", "matkhau1");
        foreach (var m in new[] { _a, _b })
            Cho(() => { m.Lan.Read(Db, "T"); return m.Lan.Online && Doc(m, "T") == "x,y,z" && _dp[m].ConSan && _dp[m].ConGhi == (m == _a || bLuu || tatCa) && m.Settings.Get("lan_last_seq") == _chu.Modules.CurrentSeq().ToString(); }, "máy con nhận đủ");
        if (tatCa)
        {
            _c = Mo(Cai("may-c", LanService.RoleClient, ma)); _d = Mo(Cai("may-d", LanService.RoleClient, ma));
            foreach (var m in new[] { _c, _d }) Cho(() => { m.Lan.Read(Db, "T"); return m.Lan.Online && Doc(m, "T") == "x,y,z" && _dp[m].ConGhi; }, "máy C, D nhận đủ");
        }
        _dp[_chu].ChepNotLucDong(10_000); Assert.True(_g.Dong);
        Tat(_chu);
        Cho(() => _a.Lan.DungDuPhong && _b.Lan.DungDuPhong, "hai máy dùng bản dự phòng");
    }

    private async Task Sang()
    {
        _chu = Mo(_pc); Cho(() => _chu.Lan.Serving, "máy chủ lên lại");
        await _dp[_chu].ChayAsync();
        Cho(() => _a.Lan.Online && _b.Lan.Online && _a.Lan.PendingCount() == 0 && _b.Lan.PendingCount() == 0, "máy con gửi hết sổ chờ");
    }

    private void BaMayGiong(string sheet, string noiDung)
    {
        Assert.Equal(noiDung, Doc(_chu, sheet));
        Cho(() => Doc(_a, sheet) == noiDung && Doc(_b, sheet) == noiDung, "ba máy giống nhau: " + Doc(_a, sheet) + " | " + Doc(_b, sheet));
    }

    [Fact]
    public async Task May_khac_thay_ngay_va_may_chu_lay_ve_dung_mot_lan()
    {
        DenDem();
        Assert.True(_a.Lan.LuuDem); Assert.Equal("Lưu dự phòng", _a.Lan.SyncState().Label);
        Ghi(_a, "T", "x", "y", "z", "a1");
        Cho(() => Doc(_b, "T") == "x,y,z,a1" && _a.Lan.ChuaGui() == 0, "B thấy phần A lưu");
        Assert.Equal(1, _a.Lan.PendingCount());   // vẫn giữ trên máy A tới khi máy chủ xác nhận
        // B sửa tiếp đúng dòng A vừa thêm, A sửa tiếp dòng B; thêm bảng mới; nhiều lượt qua lại
        Ghi(_b, "T", "x", "y", "z", "a1-b");
        Cho(() => Doc(_a, "T") == "x,y,z,a1-b", "A thấy phần B lưu");
        Ghi(_a, "T", "x", "y2", "z", "a1-b-a");
        Cho(() => Doc(_b, "T") == "x,y2,z,a1-b-a", "B thấy lượt hai của A");
        Ghi(_b, "Moi", "m1"); Cho(() => Doc(_a, "Moi") == "m1", "bảng mới");
        // Supabase không thấy nội dung, tên bảng, tên người
        Assert.All(_g.Than, t => { Assert.DoesNotContain("a1-b", t); Assert.DoesNotContain("\"Moi\"", t); Assert.DoesNotContain("admin", t); });
        Assert.All(_g.Dem.Values, d => Assert.True(d.D.AsSpan().IndexOf(Encoding.UTF8.GetBytes("a1-b")) < 0));

        await Sang();
        BaMayGiong("T", "x,y2,z,a1-b-a"); BaMayGiong("Moi", "m1");
        Assert.Equal(0, _chu.Lan.ConflictCount()); Assert.Empty(_g.Dem);
        // sáng ra ghi tiếp bình thường ở mọi máy, không báo trùng nhầm
        Ghi(_b, "T", "sang"); Ghi(_a, "T", "sang", "sang2"); Assert.Equal("sang,sang2", Doc(_chu, "T"));
    }

    [Fact]
    public async Task Hai_may_luu_cung_luc_thi_gop_theo_dong_trung_dong_thi_cho_may_chu()
    {
        DenDem();
        _g.DutMang = true;   // hai máy cùng sửa khi chưa thấy của nhau
        Ghi(_a, "T", "x-a", "y", "z", "them-a"); Ghi(_b, "T", "x", "y", "z-b", "them-b");
        _g.DutMang = false; _a.Lan.RetryNow(); _b.Lan.RetryNow();
        Cho(() => _a.Lan.ChuaGui() == 0 && _b.Lan.ChuaGui() == 0 && Doc(_a, "T") == Doc(_b, "T"), "gộp");
        Assert.Equal(new[] { "them-a", "them-b", "x-a", "y", "z-b" }, Doc(_a, "T").Split(',').Order(StringComparer.Ordinal));

        // cùng sửa đúng một dòng: một máy lên được, máy kia giữ lại và báo rõ
        var c = Doc(_a, "T").Split(',');
        _g.DutMang = true;
        Ghi(_a, "T", c.Select(x => x == "y" ? "y-a" : x).ToArray()); Ghi(_b, "T", c.Select(x => x == "y" ? "y-b" : x).ToArray());
        _g.DutMang = false; _a.Lan.RetryNow(); _b.Lan.RetryNow();
        Cho(() => _a.Lan.ChuaGui() + _b.Lan.ChuaGui() == 1 && (_dp[_a].LoiDem + _dp[_b].LoiDem).Contains("Trùng dòng"), "trùng dòng");
        await Sang();
        Assert.Equal(1, _chu.Lan.ConflictCount());   // Quản trị chọn, không bản nào mất
        var tr = _chu.Lan.Conflicts(true).Single(x => x.Status == "cho");
        Assert.Equal("T", tr.Sheet);
        Assert.Contains(Doc(_chu, "T").Contains("y-a") ? "y-a" : "y-b", Doc(_chu, "T"));
    }

    private const string Lx = KhoLanh.Core.LichXuat.LichXuatCore.Db, LxSheet = KhoLanh.Core.LichXuat.LichXuatCore.Sheet;
    private static JsonArray LichCu(params (string Id, string Tt, string Gio)[] ds) => new(ds.Select(x => (JsonNode)new KhoLanh.Core.LichXuat.Lich
        { Id = x.Id, Loai = "xuat", Ngay = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"), Lsx = "LSX 26.12.0" + x.Id, TrangThai = x.Tt, Gio = x.Gio }.ToJson()).ToArray());
    private static string DocLx(AppServices s) => string.Join(",", JsonNode.Parse(s.Modules.ReadVersioned(Lx, LxSheet).Json)!.AsArray().Select(r => r!["id"]!.ToString()));
    private static void GhiLx(AppServices s, JsonArray d) { s.Lan.Read(Lx, LxSheet); s.Lan.Write(Lx, new Dictionary<string, JsonArray?> { [LxSheet] = d }); }

    /// <summary>1.532 (31/12/2026): máy con nghỉ mấy ngày, mở lúc máy chủ tắt; Tổng quan tự đổi lịch cũ sang «Đã xuất» trước khi nhận bản dự phòng → lịch mới không vào được.</summary>
    [Theory, InlineData(false), InlineData(true)]
    public void Mo_may_con_luc_may_chu_tat_van_nhan_lich_xuat_moi_532(bool nguoiDungSua)
    {
        DenDem(truocKhiTat: () => GhiLx(_chu, LichCu(("11", "plan", ""), ("12", "plan", ""))));
        Assert.Equal("11,12", DocLx(_b));
        Tat(_b);
        _chu = Mo(_pc); Cho(() => _chu.Lan.Serving, "máy chủ lên lại");
        GhiLx(_chu, LichCu(("11", "ok", "08:00"), ("12", "ok", ""), ("13", "ok", "")));
        _dp[_chu].ChepNotLucDong(10_000); Assert.True(_g.Dong); Tat(_chu);

        _g.DutMang = true;   // chưa kịp nhận bản dự phòng thì Tổng quan đã mở
        _b = Mo(Path.Combine(_root, "may-b", "kho.db"));
        Assert.False(_b.Lan.DaCoBanMoi); Assert.False(_b.Lan.DuocTuGhi);
        _b.LichXuat.Load();
        Assert.All(_b.LichXuat.Rows, r => Assert.Equal("ok", r.TrangThai));   // vẫn hiện đúng
        Assert.Equal(0, _b.Lan.PendingCount());
        if (nguoiDungSua) _b.LichXuat.Mutate(l => l.First(x => x.Id == "11").GhiChu = "sửa tay");
        _g.DutMang = false; _b.Lan.RetryNow();
        if (nguoiDungSua)
        {
            Cho(() => _dp[_b].BangTrung.Contains((Lx, LxSheet)), "báo bảng đang giữ bản cũ");
            Assert.Equal("11,12", DocLx(_b)); return;   // phần người dùng sửa không bị đè
        }
        Cho(() => DocLx(_b) == "11,12,13", "nhận lịch mới"); Cho(() => _b.Lan.DaCoBanMoi, "đã có bản mới");
        _b.LichXuat.Load(); Assert.Equal(3, _b.LichXuat.Rows.Count); Assert.Empty(_dp[_b].BangTrung);
    }

    [Fact]
    public void Man_hinh_cu_khong_de_mat_phan_may_khac()
    {
        DenDem();
        _b.Lan.Read(Db, "T");   // B đang mở bảng
        Ghi(_a, "T", "x", "y", "z", "a1");
        Cho(() => Doc(_b, "T") == "x,y,z,a1", "B nhận");
        Assert.Throws<SheetConflictException>(() => _b.Lan.Write(Db, new Dictionary<string, JsonArray?> { ["T"] = Dong("x", "y", "z", "b1") }));
        Assert.Equal("x,y,z,a1", Doc(_b, "T"));
        Ghi(_b, "T", "x", "y", "z", "a1", "b1");
        Cho(() => Doc(_a, "T") == "x,y,z,a1,b1", "A nhận");
    }

    [Fact]
    public async Task Tai_khoan_khong_duoc_phep_van_xem_duoc_phan_sua_cho_o_may()
    {
        DenDem(bLuu: false);
        Ghi(_a, "T", "x", "y", "z", "a1");
        Cho(() => Doc(_b, "T") == "x,y,z,a1", "B xem được phần A lưu");
        Assert.False(_b.Lan.LuuDem);
        var n = _g.DemSo;
        Ghi(_b, "T", "x", "y", "z", "a1", "b1"); _b.Lan.RetryNow(); Thread.Sleep(500);
        Assert.Equal(n, _g.DemSo); Assert.Equal(1, _b.Lan.ChuaGui());
        await Sang();
        BaMayGiong("T", "x,y,z,a1,b1"); Assert.Equal(0, _chu.Lan.ConflictCount());
    }

    [Fact]
    public async Task Quyen_theo_nguoi_da_sua_khong_theo_may()
    {
        DenDem(bLuu: false);
        // tài khoản được phép sang máy B thì lưu được ở đó
        _b.Auth.Login("admin", "matkhau1"); Assert.True(_b.Lan.LuuDem);
        Ghi(_b, "T", "x", "y", "z", "b1"); Cho(() => Doc(_a, "T") == "x,y,z,b1" && _b.Lan.ChuaGui() == 0, "A thấy phần B lưu");
        // người không được phép sửa tiếp cùng bảng trên máy đó, rồi người được phép đăng nhập lại: phần đó vẫn chờ
        _b.Auth.Login("quanly", "matkhau1"); Assert.False(_b.Lan.LuuDem);
        Ghi(_b, "T", "x", "y", "z", "b1", "ql"); Ghi(_b, "Q", "q1");
        _b.Auth.Login("admin", "matkhau1"); var n = _g.DemSo; _b.Lan.RetryNow();
        Cho(() => _dp[_b].LoiDem.Contains("quanly"), "báo rõ phần của ai đang chờ"); Thread.Sleep(300);
        Assert.Equal(n, _g.DemSo); Assert.Equal(2, _b.Lan.ChuaGui()); Assert.Equal("x,y,z,b1", Doc(_a, "T"));
        await Sang();
        BaMayGiong("T", "x,y,z,b1,ql"); BaMayGiong("Q", "q1"); Assert.Equal(0, _chu.Lan.ConflictCount());
    }

    [Fact]
    public void May_con_con_cai_dat_cu_theo_may_thi_chua_luu_duoc()
    {
        var s = Mo(Cai("le", LanService.RoleServer, null));
        s.Settings.Set(DuPhongService.KeyCon, Secret.Protect(Url + " " + KhoaCk + " g"));
        Assert.True(_dp[s].ConSan); Assert.False(_dp[s].ConGhi);
    }

    /// <summary>1.496 (bước 4): bật cho mọi tài khoản, bốn máy cùng thêm dòng vào một bảng lúc máy chủ tắt.</summary>
    [Fact]
    public async Task Bon_may_cung_luu_mot_bang_496()
    {
        DenDem(bLuu: false, tatCa: true);
        Assert.True(_b.Lan.LuuDem);   // «quanly» không được tích riêng
        Cho(() => _c.Lan.LuuDem && _d.Lan.LuuDem, "máy C, D");
        var bon = new[] { _a, _b, _c, _d };
        for (var luot = 1; luot <= 3; luot++)
        {
            var dau = Doc(_a, "T").Split(',');
            Task.WaitAll(bon.Select((m, i) => Task.Factory.StartNew(() =>   // luồng riêng: chờ trong Task.Run chiếm chỗ của các test chạy cùng lúc
            {
                for (var k = 0; ; k++)   // màn hình cũ → đọc lại rồi lưu, như người dùng
                    try { m.Lan.Read(Db, "T"); Ghi(m, "T", Doc(m, "T").Split(',').Append($"m{i}-{luot}").ToArray()); return; }
                    catch (SheetConflictException) when (k < 20) { Thread.Sleep(20); }
            }, TaskCreationOptions.LongRunning)).ToArray());
            foreach (var m in bon) m.Lan.RetryNow();
            Cho(() => bon.All(m => m.Lan.ChuaGui() == 0) && bon.Select(m => Doc(m, "T")).Distinct().Count() == 1, $"bốn máy giống nhau, lượt {luot}");
            Assert.Equal(dau.Concat(Enumerable.Range(0, 4).Select(i => $"m{i}-{luot}")).Order(StringComparer.Ordinal), Doc(_a, "T").Split(',').Order(StringComparer.Ordinal));
        }
        var cuoi = Doc(_a, "T").Split(',').Order(StringComparer.Ordinal).ToArray(); Assert.Equal(15, cuoi.Length);
        await Sang();
        Cho(() => bon.All(m => m.Lan.Online && m.Lan.PendingCount() == 0), "bốn máy gửi hết");
        Assert.Equal(cuoi, Doc(_chu, "T").Split(',').Order(StringComparer.Ordinal)); Assert.Equal(0, _chu.Lan.ConflictCount()); Assert.Empty(_g.Dem);
        Cho(() => bon.All(m => Doc(m, "T") == Doc(_chu, "T")), "năm máy giống nhau");
    }

    // ---------------------------------------------------------------- 1.510: hai máy cùng lập phiếu Tồn vị trí lúc máy chủ tắt
    private static KhoLanh.Core.ViTri.ViTriService VtMoi(AppServices s) { var v = new KhoLanh.Core.ViTri.ViTriService(() => s.Lan, s.Session, s.Audit); v.Load(); return v; }
    private static double TonVt(AppServices s) => VtMoi(s).Rows.Single().Sl;
    private static string Phieu(AppServices s) => string.Join(" ", VtMoi(s).Slips.Select(x => x.Id + "=" + x.TongSl).Order(StringComparer.Ordinal));
    private static void Lap(AppServices s, double q) => VtMoi(s).CreateSlip(new() { new(0, q) }, false, "", DateTime.Now, "");
    private void ChoVt()
    {
        const string db = KhoLanh.Core.ViTri.ViTriService.Db;
        _chu.Lan.Write(db, new Dictionary<string, JsonArray?>
        {
            ["ViTriMeta"] = KhoLanh.Core.TonKho.AnAnStore.JsonCell(new JsonObject { ["importedAt"] = 1.0 }),
            ["ViTri"] = new JsonArray(new JsonObject { ["Mã hàng"] = "M1", ["Tên hàng"] = "T", ["ĐVT"] = "Thùng", ["Lô (Batch)"] = "L", ["Vị trí"] = "A.01.01", ["SL Tồn"] = 50.0, ["T.Lượng"] = 1.0 }),
        });
        Lap(_chu, 1);
    }

    [Theory]
    [InlineData(true, 5, 5)]    // qua Supabase, cùng dòng cùng số lượng
    [InlineData(true, 6, 7)]
    [InlineData(false, 5, 5)]   // không có Supabase: hai máy chờ máy chủ mở lại
    [InlineData(false, 6, 7)]
    public async Task Hai_may_cung_lap_phieu_vi_tri_510(bool supabase, double qa, double qb)
    {
        DenDem(truocKhiTat: ChoVt);
        Cho(() => TonVt(_a) == 49 && TonVt(_b) == 49, "máy con có tồn vị trí");
        _g.DutMang = true;
        Lap(_a, qa); Lap(_b, qb);
        if (supabase)
        {
            _g.DutMang = false; _a.Lan.RetryNow(); _b.Lan.RetryNow();
            Cho(() => _a.Lan.ChuaGui() == 0 && _b.Lan.ChuaGui() == 0 && Phieu(_a) == Phieu(_b), "gộp ban đêm");
            Assert.Equal(49 - qa - qb, TonVt(_a)); Assert.Equal(3, VtMoi(_a).Slips.Count);
        }
        _g.DutMang = false;
        await Sang();
        Assert.Equal(0, _chu.Lan.ConflictCount());
        Assert.Equal(49 - qa - qb, TonVt(_chu)); Assert.Equal(3, VtMoi(_chu).Slips.Select(x => x.Id).Distinct().Count());
        Cho(() => TonVt(_a) == TonVt(_chu) && TonVt(_b) == TonVt(_chu) && Phieu(_a) == Phieu(_chu) && Phieu(_b) == Phieu(_chu), "ba máy giống nhau");
    }

    /// <summary>
    /// 1.538: máy chủ mở lại đúng lúc máy A mới gửi xong bảng tồn, chưa kịp gửi bảng phiếu; máy B gửi thẳng cặp của mình trước.
    /// Hai máy trừ cùng số lượng → tồn hai bên giống hệt nhau, trước đây coi là «không đổi gì thêm» nên thiếu trừ một phiếu (CI đỏ chập chờn).
    /// </summary>
    [Theory]
    [InlineData(5, 5)]
    [InlineData(6, 7)]
    public async Task May_chu_mo_lai_giua_luc_gui_ton_va_phieu_536(double qa, double qb)
    {
        DenDem(bLuu: false, truocKhiTat: ChoVt);
        Cho(() => TonVt(_a) == 49 && TonVt(_b) == 49, "máy con có tồn vị trí");
        _g.DutMang = true; _g.ConGhi = 1;
        Lap(_a, qa); Lap(_b, qb);
        _g.DutMang = false; _a.Lan.RetryNow();
        Cho(() => _g.ConGhi == 0 && _a.Lan.ChuaGui() == 1, "A gửi được bảng tồn, chưa gửi được phiếu");
        _g.DutMang = true;   // máy chủ chưa lấy được bản đêm thì B đã gửi thẳng
        _chu = Mo(_pc); Cho(() => _chu.Lan.Serving && _b.Lan.Online && _b.Lan.PendingCount() == 0, "B gửi thẳng lên máy chủ");
        Assert.Equal(49 - qb, TonVt(_chu));
        _g.DutMang = false; await _dp[_chu].ChayAsync();
        Cho(() => _a.Lan.Online && _a.Lan.PendingCount() == 0, "A gửi hết sổ chờ");
        Assert.Equal(0, _chu.Lan.ConflictCount());
        Assert.Equal(49 - qa - qb, TonVt(_chu)); Assert.Equal(3, VtMoi(_chu).Slips.Select(x => x.Id).Distinct().Count());
        Cho(() => TonVt(_a) == TonVt(_chu) && TonVt(_b) == TonVt(_chu) && Phieu(_a) == Phieu(_chu) && Phieu(_b) == Phieu(_chu), "ba máy giống nhau");
    }

    /// <summary>1.511: máy con cũ hơn máy chủ thì được nhắc; máy chủ thấy bản của từng máy.</summary>
    [Fact]
    public void May_con_biet_minh_chay_ban_cu_511()
    {
        _pc = Cai("chu", LanService.RoleServer, null); _chu = Mo(_pc); Cho(() => _chu.Lan.Serving, "máy chủ lên");
        _a = Mo(Cai("may-a", LanService.RoleClient, _chu.Lan.ConnectionCode())); Cho(() => _a.Lan.Online && _a.Lan.BanMayChu == _chu.Lan.BanApp, "biết bản máy chủ");
        Assert.False(_a.Lan.CanCapNhat); Assert.Equal(_a.Lan.BanApp, _chu.Lan.BanCua(_chu.Lan.Machines().Single()));
        _a.Lan.BanApp = "1.400.0"; Assert.True(_a.Lan.CanCapNhat);
        Cho(() => _chu.Lan.BanCua(_chu.Lan.Machines().Single()) == "1.400.0 · bản cũ", "máy chủ thấy máy cũ");
    }

    [Fact]
    public async Task Mat_cau_tra_loi_mo_lai_app_va_may_chu_khong_co_mang_deu_khong_mat_khong_nhan_doi()
    {
        DenDem();
        _g.DutSauKhiGhi = 1;   // Supabase đã ghi mà máy A không biết
        Ghi(_a, "T", "x", "y", "z", "a1"); _a.Lan.RetryNow();
        Cho(() => _a.Lan.ChuaGui() == 0, "nhận ra đã gửi"); Assert.Equal(1, _g.DemSo);
        var pa = Path.Combine(_root, "may-a", "kho.db");
        Tat(_a); _a = Mo(pa); Cho(() => _a.Lan.LuuDem, "mở lại A");
        Assert.Equal("x,y,z,a1", Doc(_a, "T"));
        Ghi(_a, "T", "x", "y", "z", "a1", "a2"); Cho(() => Doc(_b, "T") == "x,y,z,a1,a2", "B nhận sau khi A mở lại");

        // sáng: máy chủ mở mà chưa có Internet → máy con khoan gửi, hết hạn thì gửi thẳng
        _g.DutMang = true;
        var cu = DuPhongService.ChoLayToiDa; DuPhongService.ChoLayToiDa = TimeSpan.FromSeconds(1.5);
        try
        {
            _chu = Mo(_pc);
            Cho(() => _a.Lan.Online && _a.Lan.PendingCount() == 0, "gửi thẳng sổ chờ");
            Assert.Equal("x,y,z,a1,a2", Doc(_chu, "T"));
        }
        finally { DuPhongService.ChoLayToiDa = cu; }
        Ghi(_chu, "T", "x", "y", "z", "a1", "a2", "chu");
        // có mạng lại: bản đêm về sau cũng không thêm dòng lần nữa
        _g.DutMang = false; await _dp[_chu].ChayAsync();
        Assert.Equal("x,y,z,a1,a2,chu", Doc(_chu, "T")); Assert.Empty(_g.Dem); Assert.Equal(0, _chu.Lan.ConflictCount());
    }

    [Fact]
    public void May_chu_con_mo_thi_khong_cho_luu()
    {
        DenDem();
        _g.Dong = false;   // máy chủ còn tín hiệu, chỉ là máy con không nối tới được
        Ghi(_a, "T", "x", "y", "z", "a1"); _a.Lan.RetryNow();
        Cho(() => _dp[_a].LoiDem.Contains("chờ tối đa"), "báo chờ");
        Assert.Equal(0, _g.DemSo); Assert.Equal(1, _a.Lan.ChuaGui());
        _g.Dong = true; _a.Lan.RetryNow();
        Cho(() => Doc(_b, "T") == "x,y,z,a1", "tắt hẳn thì gửi");
    }

    [Fact]
    public async Task May_chu_mo_roi_tat_lai_trong_dem()
    {
        DenDem();
        Ghi(_a, "T", "x", "y", "z", "a1"); Cho(() => Doc(_b, "T") == "x,y,z,a1" && _a.Lan.ChuaGui() == 0, "B nhận");
        // hai máy con tắt app; máy chủ mở, lấy về, sửa thêm rồi tắt
        Tat(_a); Tat(_b);
        _chu = Mo(_pc); Cho(() => _chu.Lan.Serving, "chủ"); await _dp[_chu].ChayAsync(); Assert.Empty(_g.Dem);
        Ghi(_chu, "T", "x", "y", "z", "a1", "chu"); _dp[_chu].ChepNotLucDong(10_000); Tat(_chu);
        _a = Mo(Path.Combine(_root, "may-a", "kho.db")); _b = Mo(Path.Combine(_root, "may-b", "kho.db"));
        Cho(() => Doc(_a, "T") == "x,y,z,a1,chu" && Doc(_b, "T") == "x,y,z,a1,chu", "nhận bản mới của máy chủ: " + Doc(_a, "T"));
        Ghi(_a, "T", "x", "y", "z", "a1", "chu", "a2"); Cho(() => Doc(_b, "T") == "x,y,z,a1,chu,a2", "lưu tiếp");
        await Sang();
        BaMayGiong("T", "x,y,z,a1,chu,a2"); Assert.Equal(0, _chu.Lan.ConflictCount());
    }
}
