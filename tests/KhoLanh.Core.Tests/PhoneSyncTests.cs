using System.Text.Json.Nodes;
using KhoLanh.Core.PhoneSync;
using KhoLanh.Core.SoKho;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.SoKho.SoKhoCore;

namespace KhoLanh.Core.Tests;

/// <summary>Đồng bộ điện thoại mọi module với Web App giả: đẩy đủ tab / cột / Meta như app cũ, nhận phiếu từng module, đánh dấu, không trừ 2 lần.</summary>
public class PhoneSyncTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-ps-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private readonly FakeWebApp _fake = new();
    public PhoneSyncTests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "QT", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static JsonArray A(params JsonObject[] o) => new(o.Select(x => (JsonNode)x).ToArray());
    private static JsonArray Cell(string json) => A(new JsonObject { ["data"] = "__JSON__" + json });

    private PhoneSyncService Seed()
    {
        var L = _s.Lan;
        L.Write("ton-kho-an-an", new Dictionary<string, JsonArray?>
        {
            ["LoadDataMeta"] = Cell("{\"headers\":[\"Item ID\",\"Mã hàng\",\"Tên hàng\",\"Tồn cuối\",\"\",\"Mã hàng\"],\"fileName\":\"NXT.xlsx\",\"importedAt\":1795000000000,\"dataDate\":\"23/11/2026\"}"),
            ["LoadData"] = A(new JsonObject { ["c0"] = "I1", ["c1"] = "TPC-VRHLA", ["c2"] = "Tôm", ["c3"] = 50, ["c4"] = "", ["c5"] = "x" }, new JsonObject { ["c0"] = "", ["c1"] = "VRHLB", ["c2"] = "Tôm B", ["c3"] = "1,234.5", ["c4"] = "", ["c5"] = "y" }),
            ["DacTinh"] = A(new JsonObject { ["Đặc Tính"] = "Semi", ["Nhóm đã gộp"] = "BÁN THÀNH PHẨM" }),
        });
        L.Write("ton-vi-tri-an-an", new Dictionary<string, JsonArray?>
        {
            ["ViTriMeta"] = Cell("{\"importedAt\":1795000000000,\"dataDate\":\"23/11/2026\"}"),
            ["ViTri"] = A(new JsonObject { ["Mã hàng"] = "VRHLA", ["Tên hàng"] = "Tôm (2kg) - Semi - HD-1", ["ĐVT"] = "Kiện", ["Lô (Batch)"] = "L1", ["Vị trí"] = "A.01", ["SL Tồn"] = 10, ["T.Lượng"] = 10 },
                          new JsonObject { ["Mã hàng"] = "VRHLA", ["Tên hàng"] = "Tôm", ["ĐVT"] = "Kiện", ["Lô (Batch)"] = "L1", ["Vị trí"] = "A.01", ["SL Tồn"] = 4, ["T.Lượng"] = 10 },
                          new JsonObject { ["Mã hàng"] = "", ["Vị trí"] = "Z" }),
            ["ViTriPhieuDienThoai"] = Cell("{\"slips\":[{\"id\":\"VT-0001\",\"source\":\"pc\",\"createdAt\":\"2026-11-23T01:00:00.000Z\",\"deducted\":true,\"loadAt\":1795000000000,\"lines\":[{\"key\":\"VRHLA|L1|A.01#0\",\"qty\":2,\"maGoc\":\"VRHLA\",\"vt\":\"A.01\"}]}],\"seq\":2}"),
        });
        L.Write("ton-kho-gui", new Dictionary<string, JsonArray?>
        {
            ["DuLieuChinh"] = A(new JsonObject { ["Mã hàng"] = "G1", ["Tên hàng"] = "TÔM, BLOCK, 0046", ["Số lô"] = "LO1", ["Size"] = "NL85", ["Phiếu nhập/Voucher"] = "PN1", ["Số kiện"] = 10, ["Trọng Lượng (KG)"] = 100 },
                                new JsonObject { ["Mã hàng"] = "G2", ["Tên hàng"] = "TÔM, CKQ", ["Số lô"] = "LOX", ["Size"] = "50", ["Phiếu nhập/Voucher"] = "PN2", ["Số kiện"] = 5, ["Trọng Lượng (KG)"] = 50 }),
            ["DacTinh_NhapTay"] = A(new JsonObject { ["Đặc tính"] = "46.EU-H" }),
            ["DacTinh_ChuyenLo"] = A(new JsonObject { ["Số lô"] = "lox", ["Đặc tính"] = "JP" }),
            ["DuLieuMeta"] = Cell("{\"importedAt\":1795000000000,\"dataDate\":\"22/11/2026\"}"),
        });
        var sk = _s.SoKho; sk.Load();
        sk.Commit(new[] { NormLine(new JsonObject { ["loai"] = "nhap", ["ngay"] = "2026-11-01", ["maHang"] = "BOT-A", ["size"] = "25kg", ["soLuong"] = 10, ["netDv"] = 25, ["viTri"] = "B1", ["chungTu"] = "NK-1", ["hopDong"] = "LSX1" }) }, Array.Empty<string>(), Array.Empty<SkLine>(), "nhap", "t");
        _s.Vtb.Load(); _s.Vtb.Push(VtbService.FromLedger(sk.Lines, "2026-11-05"), "2026-11-05");
        _s.Phone.Save("https://script.google.com/macros/s/X/exec", "TK");
        return new PhoneSyncService(_s, new KhoLanh.Core.Services.PhoneWebApp(_s.Settings, _fake)) { Now = () => new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc) };
    }
    [Fact]
    public void Duong_dan_Web_App_cai_san_chi_can_nhap_ma()
    {
        var w = new KhoLanh.Core.Services.PhoneWebApp(_s.Settings);
        w.Clear();
        Assert.Equal(KhoLanh.Core.Services.PhoneWebApp.DefaultUrl, w.Url);
        Assert.Null(KhoLanh.Core.Services.PhoneWebApp.CheckUrl(w.Url));
        Assert.False(w.Enabled);                      // chưa có mã
        w.Save("", "PC-ma");                          // để trống đường dẫn = dùng link cài sẵn
        Assert.True(w.Enabled); Assert.False(w.CustomUrl);
        w.Save("https://script.google.com/macros/s/KHAC/exec", "PC-ma");
        Assert.True(w.CustomUrl); Assert.EndsWith("/KHAC/exec", w.Url);
    }
    [Fact]
    public async Task Phieu_PC_luu_xong_day_len_dien_thoai_ngay()
    {
        var ps = Seed();
        ps.Pick = new HashSet<string> { "M01VT" };
        ps.StartInstantSlipPush();
        _s.Lan.Write("ton-vi-tri-an-an", new Dictionary<string, JsonArray?>
        {
            ["ViTriPhieuDienThoai"] = Cell("{\"slips\":[{\"id\":\"VT-0002\",\"source\":\"pc\",\"createdAt\":\"2026-11-24T01:00:00.000Z\",\"deducted\":true,\"loadAt\":1795000000000,\"lines\":[{\"key\":\"VRHLA|L1|A.01#0\",\"qty\":3,\"maGoc\":\"VRHLA\",\"vt\":\"A.01\"}]}],\"seq\":3}"),
        });
        for (var i = 0; i < 150 && ps.LastSlipPush.Length == 0; i++) await Task.Delay(100);   // gom 3 giây rồi đẩy
        Assert.Contains(Tab("PhieuXuat_PC"), x => x["maPhieu"] == "VT-0002");
        Assert.StartsWith("Đã đẩy 1 phiếu PC", ps.LastSlipPush);
        Assert.False(PhoneSyncService.IsPcSlipWrite("ton-kho-an-an", new[] { "LoadData" }));   // ghi tồn không đẩy phiếu
    }

    /// <summary>1.90: đẩy phiếu PC chỉ ghi bảng có nội dung đổi (mỗi lần ghi = 1 lượt Google Apps Script vài giây).</summary>
    [Fact]
    public async Task Day_phieu_PC_bo_qua_bang_khong_doi()
    {
        var ps = Seed();
        _s.Lan.Write("ton-vi-tri-an-an", new Dictionary<string, JsonArray?>
        {
            ["ViTriPhieuDienThoai"] = Cell("{\"slips\":[{\"id\":\"VT-0002\",\"source\":\"pc\",\"createdAt\":\"2026-11-24T01:00:00.000Z\",\"deducted\":true,\"loadAt\":1795000000000,\"lines\":[{\"key\":\"VRHLA|L1|A.01#0\",\"qty\":3,\"maGoc\":\"VRHLA\",\"vt\":\"A.01\"}]}],\"seq\":3}"),
        });
        await ps.PushPcSlipsAsync();
        Assert.Equal(2, ps.PcTableWrites);
        Assert.Contains(Tab("PhieuXuat_PC"), x => x["maPhieu"] == "VT-0002");
        await ps.PushPcSlipsAsync();                       // không đổi gì → không gọi mạng
        Assert.Equal(2, ps.PcTableWrites);
        Assert.StartsWith("Phiếu PC không đổi", ps.LastSlipPush);
        _s.Lan.Write("ton-vi-tri-an-an", new Dictionary<string, JsonArray?>
        {
            ["ViTriPhieuDienThoai"] = Cell("{\"slips\":[{\"id\":\"VT-0002\",\"source\":\"pc\",\"createdAt\":\"2026-11-24T01:00:00.000Z\",\"deducted\":true,\"loadAt\":1795000000000,\"lines\":[{\"key\":\"VRHLA|L1|A.01#0\",\"qty\":5,\"maGoc\":\"VRHLA\",\"vt\":\"A.01\"}]}],\"seq\":3}"),
        });
        await ps.PushPcSlipsAsync();                       // chỉ đổi SL dòng → chỉ ghi bảng dòng phiếu
        Assert.Equal(3, ps.PcTableWrites);
        Assert.Contains(Tab("PhieuXuatItems_PC"), x => x["soLuongXuat"] == "5");
    }

    /// <summary>1.145: "Đẩy ngay khi có thay đổi" — gom nhiều lần sửa thành 1 lượt, chỉ đẩy bảng vừa đổi, không chạy khi tắt / khi đang có lần khác chạy.</summary>
    [Fact]
    public async Task Day_ngay_gom_thay_doi_va_chi_day_bang_vua_doi()
    {
        Assert.Equal(new[] { "M02" }, PhoneSyncService.TablesOfWrite("ton-kho-gui", new[] { "DuLieuChinh" }));
        Assert.Equal(new[] { "KK" }, PhoneSyncService.TablesOfWrite("nhap-lieu", new[] { "x" }));   // 1.404: trang kiểm kê → bảng Kiểm kê điện thoại
        var ps = Seed();
        ps.Pick = new HashSet<string> { "M02", "M03" };
        ps.InstantDelay = TimeSpan.FromMilliseconds(300);
        ps.StartInstantPush();
        void Edit(string ma) => _s.Lan.Write("ton-kho-gui", new Dictionary<string, JsonArray?> { ["DuLieuChinh"] = A(new JsonObject { ["Mã hàng"] = ma, ["Tên hàng"] = "TÔM", ["Số lô"] = "L", ["Size"] = "50", ["Phiếu nhập/Voucher"] = "P", ["Số kiện"] = 1, ["Trọng Lượng (KG)"] = 10 }) });
        Edit("T0"); await Task.Delay(800);                 // chế độ tắt → không đẩy gì
        Assert.Equal(0, ps.InstantRuns); Assert.False(_fake.Tabs.ContainsKey("TonKho_M02"));
        ps.InstantOn = true;
        Edit("T1"); Edit("T2"); Edit("T3");                // 3 lần sửa liên tiếp trong thời gian gom
        for (var i = 0; i < 100 && ps.InstantRuns == 0; i++) await Task.Delay(100);
        await Task.Delay(700);
        Assert.Equal(1, ps.InstantRuns);                   // gom thành 1 lượt
        Assert.Contains(Tab("TonKho_M02"), x => x.Values.Contains("T3"));
        Assert.False(_fake.Tabs.ContainsKey("TonKho_M03")); // bảng không đổi thì không đẩy
        Assert.StartsWith("Đã đẩy ngay M02", ps.LastInstant);
        // đang có lần đồng bộ khác chạy → hoãn, không chạy chồng
        await PhoneSyncService.Gate.WaitAsync();
        try { Edit("T4"); await Task.Delay(1200); Assert.Equal(1, ps.InstantRuns); }
        finally { PhoneSyncService.Gate.Release(); }
        for (var i = 0; i < 100 && ps.InstantRuns < 2; i++) await Task.Delay(100);
        Assert.Equal(2, ps.InstantRuns);
    }

    /// <summary>1.510: máy chủ đang bật và đã tự đồng bộ điện thoại thì máy con thôi chạy hẹn giờ (trước đây hai máy cùng ghi một Google Sheet).</summary>
    [Theory]
    [InlineData(false, true, true, "Mỗi 5 phút", true)]     // máy đơn / máy chủ: chạy
    [InlineData(true, true, true, "Mỗi 5 phút", false)]
    [InlineData(true, true, true, "Ngay khi có thay đổi", false)]
    [InlineData(true, true, true, "Tắt", true)]             // máy chủ tắt tự đồng bộ: máy con vẫn chạy như trước
    [InlineData(true, true, false, "Mỗi 5 phút", true)]     // máy chủ chưa nối Google Sheet
    [InlineData(true, false, true, "Mỗi 5 phút", true)]     // máy chủ đang tắt
    public void May_con_nhuong_may_chu_tu_dong_bo_510(bool mayCon, bool online, bool noi, string auto, bool chay) =>
        Assert.Equal(chay, PhoneSyncService.DuocTuChay(mayCon, online, new KhoLanh.Core.Lan.HtTrangThai { DtNoi = noi, DtAuto = auto }));

    private PhoneSyncService Svc() => Seed();
    private List<Dictionary<string, string>> Tab(string n) { var t = _fake.Tabs[n]; return t.Rows.Select(r => t.H.Select((h, i) => (h, v: r[i]?.ToString() ?? "")).ToDictionary(x => x.h, x => x.v)).ToList(); }

    [Fact]
    public async Task Lich_xuat_gui_kem_so_cont_seal_505()
    {
        var ps = Svc();
        _s.LichXuat.Add(new LichXuat.LichXuatService.Input { Ngay = DateTime.Today.ToString("yyyy-MM-dd"), Lsx = "26.09.020" });
        var pk = _s.PhieuKho; pk.Load(); var p = pk.NewPhieu();
        p.Loai = "xuat_khau"; p.Lsx = "26.09.020"; p.Ngay = DateTime.Today.ToString("yyyy-MM-dd"); p.Xe.Cont = "TGHU6523187"; p.Xe.Seal = "003318"; p.Xe.SoXe = "51C-1"; pk.Save(p);
        var r = await ps.PushAsync(new[] { "LX" });
        Assert.Empty(r.Errors);
        var t = Tab("LichXuat_Cont").Single(x => x["lsx"].Contains("26.09.020"));
        Assert.Equal(("TGHU6523187", "003318", "51C-1", ""), (t["soCont"], t["seal"], t["soXe"], t["laXe"]));
    }

    [Fact]
    public async Task Day_moi_bang_dung_tab_cot_meta()
    {
        var ps = Svc();
        var r = await ps.PushAsync(new[] { "M01", "M01VT", "M01VTB", "M02", "M03", "M08", "LX", "C3D" });
        Assert.Empty(r.Errors);
        // M01: cột thật, tên trống / trùng được đánh số, bỏ "TPC-", khóa id: / r:
        Assert.Equal(new[] { "Item ID", "Mã hàng", "Tên hàng", "Tồn cuối", "Cột 5", "Mã hàng (2)", "_key", "_row" }, _fake.Tabs["TonKho_M01"].H);
        var m1 = Tab("TonKho_M01"); Assert.Equal(("VRHLA", "id:I1", "r:1"), (m1[0]["Mã hàng"], m1[0]["_key"], m1[1]["_key"]));
        // M01VT: khóa Mã|Lô|Vị trí#n, dòng không mã bị bỏ, Đã xuất (phiếu đang trừ), nhóm đặc tính đã gộp
        var vt = Tab("TonKho_M01_ViTri"); Assert.Equal(2, vt.Count);
        Assert.Equal(("VRHLA|L1|A.01#0", "VRHLA|L1|A.01#1", "2", "BÁN THÀNH PHẨM"), (vt[0]["_key"], vt[1]["_key"], vt[0]["Đã xuất"], vt[0]["Nhóm đặc tính"]));
        // M02: đặc tính suy ra (0046 → 46.EU-H; CKQ → lô đã chuyển tay JP)
        var m2 = Tab("TonKho_M02"); Assert.Equal(("46.EU-H", "JP"), (m2[0]["Đặc tính"], m2[1]["Đặc tính"]));
        // M03: mỗi lô 1 dòng, cột cũ M3COL, khóa lô mã hóa URI
        var m3 = Tab("TonKho_M03"); Assert.Single(m3);
        Assert.Equal(("BOT-A", "25kg", "250", "25", "B1|BOT-A|25kg||2026-11-01"), (m3[0]["Loại Hàng"], m3[0]["Mã Hàng"], m3[0]["Tổng (kg)"], m3[0]["Trọng lượng (kg)"], m3[0]["_key"]));
        Assert.Equal("LSX1", Tab("DanhMuc_M03_LSX")[0]["code"]);
        Assert.Equal(VtbService.PushColumns, _fake.Tabs["TonKho_M01_ViTriBot"].H);
        Assert.Equal(new[] { "seg", "code", "name" }, _fake.Tabs["M08_MaHoa"].H);
        Assert.Contains(Tab("M08_AnhXa"), x => x["pv"] == "SEG" && x["ma"] == "SP" && x["short"] == "1-4");
        // phiếu PC cho điện thoại xem
        Assert.Contains(Tab("PhieuXuat_PC"), x => x["module"] == "M01VT" && x["trangThai"] == PhoneSyncService.TtPc);
        var meta = Tab("Meta").ToDictionary(x => x["key"], x => x["value"]);
        Assert.Equal(("2", "23/11/2026", "2", "1"), (meta["m01Rows"], meta["m01DataDate"], meta["m01ViTriRows"], meta["m03Rows"]));
        Assert.Equal(meta["lastPushAt_M01"], meta["lastPushAt"]);   // đủ 8 bảng → mốc chung = mốc sớm nhất
        Assert.True(ps.Status["M01"].Changed);
        await ps.PushAsync(new[] { "M01" }); Assert.False(ps.Status["M01"].Changed);   // không đổi dữ liệu → không đổi
    }

    [Fact]
    public async Task Mo_lai_app_khong_ghi_lai_bang_khong_doi_va_bao_cao_khong_gui_lai_khi_chi_doi_phut_415()
    {
        // 1.415 (cham.log máy người dùng 12/12/2026): lượt đẩy đầu sau khi mở app ghi lại đủ 9 bảng (100 s); báo cáo gửi lại MỖI 5 phút vì tên file có giờ:phút
        var all = new[] { "M01", "M01VT", "M01VTB", "M02", "M03", "M08", "LX", "C3D" };
        var t = new DateTime(2026, 11, 24, 9, 0, 0, DateTimeKind.Utc);
        var ps = Svc(); ps.Now = () => t;
        var r0 = await ps.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r0.Errors); Assert.True(ps.TableWrites >= 8);
        int Bc() => _fake.Payloads.Count(p => p["action"]?.ToString() == "pc.writeTable" && p["name"]?.ToString() is "BaoCao_M01" or "BaoCao_M02");
        var bc0 = Bc(); Assert.True(bc0 >= 1);
        // 5 phút sau (tên file báo cáo đổi giờ:phút), dữ liệu y nguyên → không gửi lại báo cáo, không dựng lại
        t = t.AddMinutes(5);
        var r1 = await ps.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r1.Errors); Assert.Equal(bc0, Bc());
        // «mở lại app» = dịch vụ mới cùng máy (cài đặt máy giữ chữ ký) → lượt định kỳ đầu tiên bỏ qua bảng không đổi
        var ps2 = new PhoneSyncService(_s, new KhoLanh.Core.Services.PhoneWebApp(_s.Settings, _fake)) { Now = () => t.AddMinutes(5) };
        var r2 = await ps2.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r2.Errors);
        Assert.True(r2.Skipped >= 8, "bỏ qua " + r2.Skipped);
        Assert.True(ps2.TableWrites <= 1, $"mở lại app vẫn ghi {ps2.TableWrites} bảng");
        Assert.Equal(bc0, Bc());
        // nút bấm (không bỏ qua) vẫn ghi đủ
        var r3 = await ps2.PushAsync(all); Assert.Equal(0, r3.Skipped); Assert.True(ps2.TableWrites >= 8);
    }

    [Fact]
    public async Task Dong_bo_dinh_ky_bo_qua_bang_khong_doi_va_ghi_du_moi_6_gio()
    {
        // 1.203: lượt định kỳ chỉ ghi bảng ĐỔI; nút bấm (skipUnchanged = false) luôn ghi đủ; quá FullEvery cũng ghi đủ
        var ps = Svc();
        var all = new[] { "M01", "M01VT", "M01VTB", "M02", "M03", "M08", "LX", "C3D" };
        var r0 = await ps.PushAsync(all, default, skipUnchanged: true);     // lần đầu (chưa có chữ ký) → ghi đủ
        Assert.Empty(r0.Errors); Assert.Equal(0, r0.Skipped);
        var w0 = ps.TableWrites; Assert.True(w0 >= 8);
        var r1 = await ps.PushAsync(all, default, skipUnchanged: true);     // dữ liệu không đổi → bỏ qua gần hết
        Assert.Empty(r1.Errors); Assert.True(r1.Skipped >= 8, "bỏ qua " + r1.Skipped);
        Assert.True(ps.TableWrites - w0 <= 2, $"ghi thêm {ps.TableWrites - w0} bảng"); // chỉ còn Meta + (nếu có) bảng luôn đổi
        Assert.Equal(r0.Rows["M01"], r1.Rows["M01"]);                         // số dòng vẫn báo đủ
        {   // 1.208: dựng báo cáo 2 lần cách nhau 1 giây → chữ ký nội dung phải giống nhau (file .xlsx ghi giờ tạo trong docProps)
            var a = ps.BuildReportM01()!; await Task.Delay(1100); var b = ps.BuildReportM01()!;
            string Ents(string b64) { using var z = new System.IO.Compression.ZipArchive(new MemoryStream(Convert.FromBase64String(b64))); return string.Join("\n", z.Entries.Where(e => !e.FullName.StartsWith("docProps/") && !e.FullName.StartsWith("package/services/") && e.FullName != "_rels/.rels").Select(e => { using var st = e.Open(); using var m = new MemoryStream(); st.CopyTo(m); var t = System.Text.Encoding.UTF8.GetString(m.ToArray()); return e.FullName + " " + t.Length + " " + (t.Length < 600 ? t : t.GetHashCode().ToString()); })); }
            for (var i = 0; i < a.Files.Count; i++)
                if (PhoneSyncService.ContentSig(a.Files[i].B64) != PhoneSyncService.ContentSig(b.Files[i].B64))
                {
                    var ea = Ents(a.Files[i].B64).Split('\n'); var eb = Ents(b.Files[i].B64).Split('\n');
                    throw new Exception("khác: " + string.Join(" || ", ea.Zip(eb).Where(x => x.First != x.Second).Select(x => x.First + " <> " + x.Second)));
                }
        }
        // 1.208: lượt định kỳ không đổi chỉ còn 1 lệnh Google (ghi Meta) — không hỏi lại bảng / đọc Meta / tài khoản
        var c0 = _fake.Calls.Count; var r1b = await ps.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r1b.Errors);
        Assert.True(_fake.Calls.Count - c0 <= 2, "lệnh Google: " + string.Join(",", _fake.Payloads.Skip(c0).Select(p => p["action"] + ":" + p["name"])));
        Assert.DoesNotContain("pc.ensureTabs", _fake.Calls.Skip(c0)); Assert.DoesNotContain("pc.readTable", _fake.Calls.Skip(c0));
        // sửa dữ liệu 1 module → chỉ bảng đó được ghi
        var w1 = ps.TableWrites;
        _s.Lan.Write("ton-kho-gui", new Dictionary<string, JsonArray?> { ["DuLieuChinh"] = A(new JsonObject { ["Mã hàng"] = "MOI1", ["Tên hàng"] = "TÔM", ["Số lô"] = "L", ["Size"] = "50", ["Phiếu nhập/Voucher"] = "V", ["Số kiện"] = 5, ["Trọng Lượng (KG)"] = 50 }) });
        var r2 = await ps.PushAsync(all, default, skipUnchanged: true);
        Assert.Contains(Tab("TonKho_M02"), x => x.Values.Contains("MOI1"));
        Assert.True(ps.TableWrites > w1);
        // nút bấm: ghi đủ, không bỏ qua
        var w2 = ps.TableWrites; var r3 = await ps.PushAsync(all);
        Assert.Equal(0, r3.Skipped); Assert.True(ps.TableWrites - w2 >= 8);
        // quá FullEvery → định kỳ ghi lại bảng không đổi, nhưng 1.428: mỗi lượt chỉ 1 bảng (rải ra, không dồn cả 9 bảng vào 1 lượt)
        ps.FullEvery = TimeSpan.Zero; var w3 = ps.TableWrites;
        var r4 = await ps.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r4.Errors); Assert.Equal(1, ps.TableWrites - w3);
    }

    [Fact]
    public async Task Qua_dem_luot_dau_buoi_sang_khong_ghi_lai_ca_9_bang_428()
    {
        // 1.428 (cham.log máy người dùng 13–14/12/2026): chữ ký nhớ qua lần mở app (1.415) nhưng qua đêm đã quá FullEvery 6 giờ
        // → lượt đẩy đầu buổi sáng vẫn ghi lại đủ bảng («bỏ qua 0 bảng không đổi», 85–100 s). Nay mỗi lượt chỉ ghi lại 1 bảng quá hạn.
        var all = new[] { "M01", "M01VT", "M01VTB", "M02", "M03", "M08", "LX", "C3D" };
        var t = new DateTime(2026, 12, 13, 18, 0, 0, DateTimeKind.Utc);
        var ps = Svc(); ps.Now = () => t;
        var r0 = await ps.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r0.Errors); var nTab = ps.TableWrites; Assert.True(nTab >= 8);
        // sáng hôm sau mở lại app (dịch vụ mới, cài đặt máy giữ chữ ký) — dữ liệu không đổi
        var t2 = t.AddHours(14);
        var ps2 = new PhoneSyncService(_s, new KhoLanh.Core.Services.PhoneWebApp(_s.Settings, _fake)) { Now = () => t2 };
        var r1 = await ps2.PushAsync(all, default, skipUnchanged: true);
        Assert.Empty(r1.Errors);
        Assert.True(ps2.TableWrites <= 2, $"lượt đầu buổi sáng ghi {ps2.TableWrites} bảng");   // 1 bảng quá hạn + lịch xuất (1.506: LxEvery)
        // các lượt 5 phút sau lần lượt ghi lại từng bảng quá hạn → sau đủ số lượt, mọi bảng đều đã được ghi lại (vẫn giữ việc phòng Sheet bị sửa tay)
        for (var i = 0; i < nTab + 2; i++) { t2 = t2.AddMinutes(5); await ps2.PushAsync(all, default, skipUnchanged: true); }
        var w = ps2.TableWrites; Assert.True(w >= nTab - 1, $"chỉ ghi lại {w}/{nTab} bảng");
        t2 = t2.AddMinutes(5); await ps2.PushAsync(all, default, skipUnchanged: true);
        Assert.True(ps2.TableWrites - w <= 1);   // đã ghi lại hết → lượt sau không ghi gì (trừ lịch xuất mỗi 15 phút, 1.506)
        // nút bấm (không bỏ qua) vẫn ghi đủ ngay
        var r3 = await ps2.PushAsync(all); Assert.Equal(0, r3.Skipped); Assert.True(ps2.TableWrites - w >= 8);
    }

    [Fact]
    public async Task Nhan_phieu_moi_module()
    {
        var ps = Svc();
        await ps.PushAsync(new[] { "M01", "M01VT", "M01VTB", "M02", "M03" });
        var m3key = Tab("TonKho_M03")[0]["_key"]; var vtbKey = Tab("TonKho_M01_ViTriBot")[0]["_key"];
        void P(string id, string mod, params (string Col, JsonNode? V)[] item)
        {
            _fake.Row("PhieuXuat", ("id", id), ("maPhieu", "DT-" + id), ("ngayTao", "2026-11-24T08:50:00.000Z"), ("nguoiTao", "kho1"), ("module", mod), ("lsxXuat", mod == "M03" ? "LSX9" : ""));
            var cells = new List<(string, JsonNode?)> { ("phieuId", id) }; cells.AddRange(item); _fake.Row("PhieuXuatItems", cells.ToArray());
        }
        P("p1", "M01", ("itemKey", "id:I1"), ("maHang", "VRHLA"), ("soLuongXuat", 5));
        P("p2", "M01VT", ("itemKey", "VRHLA|L1|A.01#1"), ("soLuongXuat", 1));
        P("p3", "", ("maHang", "G1"), ("soLo", "LO1"), ("size", "NL85"), ("phieuNhap", "PN1"), ("soLuongXuat", 4));   // module trống → M02
        P("p4", "M03", ("itemKey", m3key), ("soLuongXuat", 100));
        P("p5", "M01VTB", ("itemKey", vtbKey), ("soLuongXuat", 2));
        P("p6", "M03", ("itemKey", m3key), ("soLuongXuat", 999));   // vượt tồn → bỏ, để "Chưa xử lý"
        var (pull, push) = await ps.SyncAsync();
        Assert.Equal(5, pull.NewPhieu); Assert.Single(pull.Errors); Assert.Contains("vượt tồn", pull.Errors[0]);
        var px = Tab("PhieuXuat"); Assert.Equal(5, px.Count(x => x["trangThai"] == PhoneSyncService.DaXuLy)); Assert.Equal("", px[5]["trangThai"]);
        // M01: Tồn cuối 50 → 45, phiếu PX-0001 trong Xuất Hàng
        var ld = JsonNode.Parse(_s.Lan.Read("ton-kho-an-an", "LoadData"))!.AsArray(); Assert.Equal(45, ld[0]!["c3"]!.GetValue<double>());
        Assert.Contains("\\\"phoneId\\\":\\\"p1\\\"", _s.Lan.Read("ton-kho-an-an", "PhieuXuat"));
        // M01VT: dòng #1 4 → 3
        Assert.Equal(3, JsonNode.Parse(_s.Lan.Read("ton-vi-tri-an-an", "ViTri"))!.AsArray()[1]!["SL Tồn"]!.GetValue<double>());
        // M02: 10 kiện / 100 kg → 6 / 60, đánh dấu đã trừ, phiếu nguồn "Điện thoại"
        var du = JsonNode.Parse(_s.Lan.Read("ton-kho-gui", "DuLieuChinh"))!.AsArray()[0]!;
        Assert.Equal((6.0, 60.0, 1.0), (du["Số kiện"]!.GetValue<double>(), du["Trọng Lượng (KG)"]!.GetValue<double>(), du["Đã trừ theo phiếu xuất"]!.GetValue<double>()));
        Assert.Equal("Điện thoại", JsonNode.Parse(_s.Lan.Read("ton-kho-gui", "PhieuXuat"))!.AsArray()[0]!["nguon"]!.GetValue<string>());
        // M03: dòng xuất nguồn "dt" 100 kg = 4 bao, LSX của phiếu
        _s.SoKho.Load(); var x3 = _s.SoKho.Lines.Single(l => l.Nguon == "dt");
        Assert.Equal((4.0, 100.0, "LSX9", "p4"), (x3.SoLuong!.Value, x3.Net!.Value, x3.HopDong, x3.PhieuId));
        // M01VTB
        Assert.Equal(8, _s.Vtb.Rows[0].Sl);
        // tồn mới đã được đẩy lại cho điện thoại
        Assert.Equal("150", Tab("TonKho_M03")[0]["Tổng (kg)"]);
        Assert.Contains("M03", push.Tables);
        // đồng bộ lần nữa: không trừ 2 lần
        var (pull2, _) = await ps.SyncAsync();
        Assert.Equal(0, pull2.NewPhieu); Assert.Equal(45, JsonNode.Parse(_s.Lan.Read("ton-kho-an-an", "LoadData"))!.AsArray()[0]!["c3"]!.GetValue<double>());
    }

    // ------------------------------------------------------------------ 1.55: phần còn thiếu so với app PC cũ

    [Fact]
    public async Task Bao_cao_Excel_va_phan_loai_cho_dien_thoai()
    {
        var ps = Svc();
        await ps.PushAsync(new[] { "M01", "M02" });
        var b2 = Tab("BaoCao_M02");
        var th = b2.Where(r => r["key"] == "tonghop").OrderBy(r => int.Parse(r["part"])).ToList();
        Assert.NotEmpty(th);
        Assert.All(th, r => Assert.StartsWith("~", r["data"]));
        var bytes = Convert.FromBase64String(string.Concat(th.Select(r => r["data"][1..])));
        Assert.Equal((byte)'P', bytes[0]); Assert.Equal((byte)'K', bytes[1]);      // file xlsx (zip)
        Assert.Equal("22/11/2026", th[0]["reportDate"]);
        var pl = b2.Single(r => r["key"] == "phanloai");
        var json = JsonNode.Parse(System.Text.Encoding.UTF8.GetString(Convert.FromBase64String(pl["data"][1..])))!;
        Assert.Equal("m02", json["nguon"]!.ToString());
        Assert.Equal(6, json["loai"]!.AsArray().Count);
        var nl = json["loai"]![0]!;
        Assert.Equal("Tôm Nguyên Liệu", nl["name"]!.ToString()); Assert.Equal(100, nl["net"]!.GetValue<double>());
        Assert.Equal("NL85", nl["sizes"]![0]!["label"]!.ToString()); Assert.Equal("Lô LO1", nl["sizes"]![0]!["items"]![0]!["sub"]!.ToString());
        Assert.NotNull(nl["cross"]);
        var meta = Tab("Meta").ToDictionary(r => r["key"], r => r["value"]);
        Assert.Equal("2026-11-24T09:00:00.000Z", meta["m02BaoCaoAt"]);
        Assert.True(meta.ContainsKey("m01BaoCaoLoi"));
    }

    [Fact]
    public async Task Khang_sinh_chi_gui_phan_moi()
    {
        var ps = Svc();
        string Rec(string lo, string dat) => new JsonObject { ["date"] = "2026-11-20", ["batch"] = lo, ["dat"] = dat, ["inputs"] = new JsonObject { ["enro"] = 0.5, ["aoz"] = "KPH" }, ["lan2"] = new JsonObject { ["date"] = "2026-11-22", ["dat"] = "Đạt" } }.ToJsonString();
        void Put(params (string K, string V)[] rows) => _s.Lan.Write("ket-qua-khang-sinh", new Dictionary<string, JsonArray?> { ["KhangSinh"] = A(rows.Select(r => new JsonObject { ["key"] = r.K, ["value"] = r.V }).ToArray()) });
        Put(("s:batch:2026-11-20:L1:1", Rec("L1", "Đạt")), ("s:batch:2026-11-20:L2:2", Rec("L2", "Không đạt")), ("s:ksinhRulesData", "{}"));
        var k1 = await ps.PushKhangSinhAsync();
        Assert.True(k1.Full); Assert.Equal(3, k1.Sent);
        var up = _fake.Payloads.Last(p => p["action"]!.ToString() == "pc.ksUpsert");
        Assert.True(up["full"]!.GetValue<bool>());
        var v = up["rows"]![0]![2]!.ToString();
        Assert.StartsWith("~", v);
        var o = JsonNode.Parse(v[1..])!;
        Assert.Equal("L1", o["b"]!.ToString()); Assert.Equal("0.5", o["i"]![0]!.ToString()); Assert.Equal("KPH", o["i"]![5]!.ToString()); Assert.Equal("Đạt", o["L"]![0]![1]!.ToString());
        // không đổi → không gửi
        var n = _fake.Calls.Count(c => c == "pc.ksUpsert");
        Assert.Equal(0, (await ps.PushKhangSinhAsync()).Sent);
        Assert.Equal(n, _fake.Calls.Count(c => c == "pc.ksUpsert"));
        // sửa 1 dòng + xóa 1 dòng → chỉ gửi phần đổi
        Put(("s:batch:2026-11-20:L1:1", Rec("L1", "Không đạt")), ("s:ksinhRulesData", "{}"));
        var k3 = await ps.PushKhangSinhAsync();
        Assert.False(k3.Full); Assert.Equal(1, k3.Sent); Assert.Equal(1, k3.Deleted);
        var up3 = _fake.Payloads.Last(p => p["action"]!.ToString() == "pc.ksUpsert");
        Assert.Equal("s:batch:2026-11-20:L2:2", up3["dels"]![0]![0]!.ToString());
        // Code.gs cũ → đẩy cả bảng kiểu (key, value)
        _fake.Legacy = true; _s.Settings.Set(PhoneSyncService.KeyKsState, "");
        var k4 = await ps.PushKhangSinhAsync();
        Assert.True(k4.Legacy); Assert.Equal(2, Tab("M08_KhangSinh").Count);
    }

    [Fact]
    public async Task Yeu_cau_lich_xuat_tu_dien_thoai_va_luu_tru_phieu()
    {
        var Future = DateTime.Today.AddDays(30).ToString("yyyy-MM-dd");   // ngày đã qua tự chuyển «Đã xuất» (1.211) nên không dùng ngày cố định
        var ps = Svc();
        var lx = _s.LichXuat;
        var old = lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = "2026-12-02", Lsx = "26.12.050" });
        _fake.Tabs["LichXuat_YeuCau"] = (PhoneSyncService.LxYcHeaders.ToList(), new());
        _fake.Row("LichXuat_YeuCau", ("id", "Y1"), ("hanhDong", "add"), ("loai", "xuat"), ("ngay", "2026-12-01"), ("lsx", "26.12.001 + 26.12.002"), ("trangThaiLich", "plan"));
        _fake.Row("LichXuat_YeuCau", ("id", "Y2"), ("hanhDong", "add"), ("loai", "nhap"), ("ngay", "2026-12-03"), ("lsx", "Xe GC Thuận Phước"));
        _fake.Row("LichXuat_YeuCau", ("id", "Y3"), ("hanhDong", "move"), ("targetId", old.Id), ("ngay", Future), ("trangThaiLich", "wait"));
        _fake.Row("LichXuat_YeuCau", ("id", "Y4"), ("hanhDong", "add"), ("ngay", "1/12"), ("lsx", "26.12.009"));
        _fake.Row("LichXuat_YeuCau", ("id", "Y5"), ("hanhDong", "add"), ("ngay", "2026-12-09"), ("lsx", "26.12.010"), ("trangThai", "Đã xử lý"));
        var r = await ps.PullLichXuatRequestsAsync();
        Assert.Equal(3, r.Done); Assert.Equal(1, r.Err);
        Assert.Equal("Đã xử lý", _fake.Cell("LichXuat_YeuCau", 0, "trangThai"));
        Assert.StartsWith("Lỗi - Ngày không hợp lệ", _fake.Cell("LichXuat_YeuCau", 3, "trangThai"));
        lx.Load();
        var dec1 = lx.Rows.Where(x => x.Ngay == "2026-12-01").ToList();
        Assert.Equal(2, dec1.Count); Assert.Equal(dec1[0].Cont, dec1[1].Cont); Assert.NotEqual("", dec1[0].Cont);   // 2 LSX chung cont
        var moved = lx.Rows.Single(x => x.Id == old.Id);
        Assert.Equal(Future, moved.Ngay); Assert.Equal("wait", moved.TrangThai);
        Assert.Contains(_s.Modules.ReadSheet("lichxuat", "LichXuatCont").OfType<JsonObject>(), o => o["loai"]?.ToString() == "nhap" && o["lsx"]?.ToString() == "Xe GC Thuận Phước");
        Assert.True(_fake.Tabs.ContainsKey("LichXuat_Cont"));                       // đã đẩy lại bảng lịch trước khi đánh dấu
        // gọi lại: không xử lý lặp
        Assert.Equal(0, (await ps.PullLichXuatRequestsAsync()).Done);
        // lưu trữ phiếu cũ: 1 lần / ngày
        Assert.Equal(3, await ps.MaybeArchiveAsync());
        Assert.Null(await ps.MaybeArchiveAsync());
        Assert.Equal(90, _fake.Payloads.Last(p => p["action"]!.ToString() == "pc.archive")["days"]!.GetValue<int>());
    }
}
