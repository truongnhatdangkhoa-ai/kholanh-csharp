using Dapper;
using KhoLanh.Core.Data;
using KhoLanh.Core.Lan;
using KhoLanh.Core.TroLy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.254 — rà soát lỗi tích tụ khi dùng lâu: bảng trùng sửa LAN không được dọn, loi.log không giới hạn.</summary>
public class RaSoat254Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "kl-rs-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_tmp, true); } catch { } }

    [Fact]
    public void Don_trung_sua_LAN_cu_giu_muc_con_cho_xu_ly()
    {
        Directory.CreateDirectory(_tmp);
        var db = new Database(Path.Combine(_tmp, "k.db")); db.Initialize();
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        string At(int days) => now.AddDays(-days).ToString("yyyy-MM-dd HH:mm:ss");
        using var c = db.Open();
        void Add(string status, int days) => c.Execute(
            "INSERT INTO lan_conflicts(at, machine, username, db_key, sheet, status, client_data, note) VALUES(@at,'M','u','d','s',@status,'[big]','')",
            new { at = At(days), status });
        Add("maychu", 40);  // đã xử lý, quá 30 ngày → xóa
        Add("gop", 31);     // tự gộp, hết hạn hoàn tác → xóa (1.337: còn xóa sớm hơn, sau 7 ngày)
        Add("daxem", 5);    // đã xử lý, còn mới → giữ
        Add("cho", 100);    // còn chờ xử lý → giữ
        Add("cho", 200);    // chờ quá lâu (> 180 ngày) → xóa
        var n = LanService.PruneConflicts(c, now);
        Assert.Equal(3, n);
        var left = c.Query<(string, string)>("SELECT status, at FROM lan_conflicts ORDER BY id").ToList();
        Assert.Equal(new[] { "daxem", "cho" }, left.Select(x => x.Item1));
    }

    [Fact]
    public void Muc_da_tu_gop_khong_tinh_la_xung_dot_va_tu_don_sau_7_ngay_337()
    {
        Directory.CreateDirectory(_tmp);
        var db = new Database(Path.Combine(_tmp, "k337.db")); db.Initialize();
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        using var c = db.Open();
        void Add(string status, int days) => c.Execute(
            "INSERT INTO lan_conflicts(at, machine, username, db_key, sheet, status, client_data, note) VALUES(@at,'M','u','d','s',@status,'[big]','')",
            new { at = now.AddDays(-days).ToString("yyyy-MM-dd HH:mm:ss"), status });
        Add("gop", 8);   // tự gộp quá 7 ngày → xóa
        Add("gop", 2);   // còn mới → giữ
        Add("cho", 8);   // chờ chọn → giữ
        Assert.Equal(1, LanService.PruneConflicts(c, now));
        Assert.Equal(2, c.ExecuteScalar<long>("SELECT COUNT(*) FROM lan_conflicts"));
        // «chờ chọn» là mục duy nhất tính vào số đỏ
        Assert.Equal(1, c.ExecuteScalar<long>("SELECT COUNT(*) FROM lan_conflicts WHERE status = 'cho'"));
    }

    [Fact]
    public void Loi_log_xoay_vong_khi_qua_lon()
    {
        var f = Path.Combine(_tmp, "logs", "loi.log");
        TroLyService.AppendErrorLog(_tmp, "a\n");
        File.AppendAllText(f, new string('x', (int)TroLyService.ErrorLogMax + 10));
        TroLyService.AppendErrorLog(_tmp, "moi\n");
        Assert.Equal("moi\n", File.ReadAllText(f));
        Assert.True(File.Exists(f + ".cu"));
        Assert.True(new FileInfo(f + ".cu").Length > TroLyService.ErrorLogMax);
    }
}

/// <summary>1.256 — Đối chiếu kiểm kê: nguồn dữ liệu riêng (không đọc module Tồn kho gửi) + bảng ghép mã từng nguồn, dùng lại các kỳ sau.</summary>
public class NguonKiemKe256Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "kl-nkk-" + Guid.NewGuid().ToString("N"));
    private readonly KhoLanh.Core.AppServices _s;
    public NguonKiemKe256Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new KhoLanh.Core.AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau123");
        _s.Auth.Login("admin", "matkhau123");
    }
    public void Dispose() { _s.Lan.Dispose(); SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    [Fact]
    public void Lay_nhanh_tu_module_ton_kho_an_an_va_gui()   // 1.379: Nguồn dữ liệu › «⚡ Lấy từ …» chép số gốc của file ở module
    {
        var kk = _s.KiemKe; kk.Load();
        Assert.Null(kk.ModuleInfo("an")); Assert.Null(kk.ModuleInfo("gui"));
        Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => kk.LayTuModuleAn());
        // module Tồn kho An An: LoadData {c0..} + meta (headers, fileName, dataDate)
        var meta = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray("Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "Tồn cuối", "Trọng lượng"), ["fileName"] = "TON 08.12.xlsx", ["dataDate"] = "08/12/2026", ["importedAt"] = 1796700000000 };
        _s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?>
        {
            ["LoadDataMeta"] = KhoLanh.Core.TonKho.AnAnStore.JsonCell(meta),
            ["LoadData"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["c0"] = "VRPDITNXXXR001002KAA1", ["c1"] = "Tôm", ["c2"] = "", ["c3"] = "", ["c4"] = 12, ["c5"] = 9 }),
        });
        var m = kk.ModuleInfo("an")!;
        Assert.Equal("TON 08.12.xlsx", m.File); Assert.Equal("08/12/2026", m.Date);
        Assert.False(kk.SameAsModule("an", m));
        Assert.Equal(1, kk.LayTuModuleAn());
        Assert.True(kk.SameAsModule("an", m));
        Assert.Equal(12, kk.StockSnap.Single().Ton);
        // module Tồn kho gửi: dòng đã trừ theo phiếu xuất vẫn lấy (số gốc của file)
        var r1 = new KhoLanh.Core.TonKhoGui.GuiRow { MaHang = "26BTP5MKS01AN0001AB", TenHang = "BTP 50", SoLo = "LA01", Size = "50", SoKien = 10, TrongLuong = 100 };
        var r2 = new KhoLanh.Core.TonKhoGui.GuiRow { MaHang = "26BTP5MKS01AN0002AB", TenHang = "BTP 50", SoLo = "LA02", Size = "50", SoKien = 2, TrongLuong = 20, PxDaXuat = true };
        _s.Lan.Write("ton-kho-gui", new Dictionary<string, System.Text.Json.Nodes.JsonArray?>
        {
            ["DuLieuChinh"] = KhoLanh.Core.TonKhoGui.GuiStore.RowsSheet(new[] { r1, r2 }),
            ["DuLieuMeta"] = KhoLanh.Core.TonKho.AnAnStore.JsonCell(new System.Text.Json.Nodes.JsonObject { ["dataDate"] = "07/12/2026", ["importedAt"] = 1796700000000 }),
        });
        var g = kk.ModuleInfo("gui")!;
        Assert.Equal(2, kk.LayTuModuleGui());
        Assert.Equal(120, kk.GuiRows.Sum(x => x.Kg));
        Assert.True(kk.SameAsModule("gui", g));
    }

    [Fact]
    public void Ton_kho_gui_nap_rieng_ghep_ma_19_sang_21_va_dung_lai()
    {
        var kk = _s.KiemKe;
        // bảng chuyển đổi cũ (Số liệu cuối kỳ) được chép sang bảng ghép mã kho gửi ở lần mở đầu
        _s.Lan.Write(KhoLanh.Core.KiemKe.KiemKeService.DbCuoiKy, new Dictionary<string, System.Text.Json.Nodes.JsonArray?>
        {
            [KhoLanh.Core.KiemKe.KiemKeService.SheetGuiMap] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["gui"] = "26BTP5MKS01AN0001AB", ["ma"] = "26BTP5MXXXR00KS01AN01" }),
        });
        // module Tồn kho gửi có dữ liệu nhưng Đối chiếu KHÔNG đọc
        _s.Lan.Write("ton-kho-gui", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["DuLieuChinh"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["Mã hàng"] = "X", ["Trọng Lượng (KG)"] = 99 }) });
        kk.Load();
        Assert.Empty(kk.GuiRows);
        Assert.Equal("26BTP5MXXXR00KS01AN01", kk.GhepOf("gui")["26BTP5MKS01AN0001AB"]);

        var rows = new List<KhoLanh.Core.KiemKe.KhoGui.Line>
        {
            new() { Ma = "26BTP5MKS01AN0001AB", Ten = "BTP 50", Lo = "LA01", Size = "50", Kg = 100, Kien = 10 },          // đã ghép (bảng cũ)
            new() { Ma = "26NL90TKS02AN0004AB", Ten = "NL 90", Lo = "TGS 01", Size = "90", Kg = 50, Kien = 5 },           // tự đoán (TGS)
            new() { Ma = "SAI123", Ten = "Lạ", Lo = "", Size = "", Kg = 7, Kien = 1 },                                 // không ghép được
        };
        Assert.Equal(3, kk.SaveGui(rows, "NXT 30.11.xls", "30/11/2026"));
        Assert.True(kk.GuiOn);
        var g = kk.GhepList("gui");
        Assert.Equal(new[] { "bad", "auto", "tay" }, g.Select(x => x.St));
        Assert.Equal(150, kk.Gui.KgAll);   // dòng sai mã không tính
        Assert.Equal(1, kk.ConfirmAuto("gui", Array.Empty<string>()));
        Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => kk.SetGhep("gui", new[] { ("SAI123", "NGAN") }));
        kk.SetGhep("gui", new[] { ("SAI123", "26XXXXXXXXR00XXXXXXX1") });
        Assert.DoesNotContain(kk.GhepList("gui"), x => x.St is "bad" or "auto");
        Assert.Equal(157, kk.Gui.KgAll);

        // kỳ sau: nạp file mới → ghép mã dùng lại, không phải ghép lại
        var again = new KhoLanh.Core.KiemKe.KiemKeService(() => _s.Lan, _s.Session, _s.Audit, _s.Entry, _s.SoDo); again.Load();
        again.SaveGui(rows, "NXT 31.12.xls", "31/12/2026");
        Assert.DoesNotContain(again.GhepList("gui"), x => x.St is "bad" or "auto");
        again.UndoNguon("gui");
        Assert.Contains("30.11", again.GuiInfo);

        // kế toán: mã không đủ 21 ký tự → chờ ghép; ghép xong vào đối chiếu
        again.SaveKeToan(new[] { new KhoLanh.Core.KiemKe.KiemKeCore.KtRow("TP-BTP50", "BTP 50", "", "", "100") }, "Dán");
        Assert.Equal("bad", again.GhepList("kt").Single().St);
        again.SetGhep("kt", new[] { ("TP-BTP50", "26BTP5MXXXR00KS01AN01") });
        Assert.True(again.Kt.Map.ContainsKey("26BTP5MXXXR00KS01AN01"));
        again.XoaNguon("kt");
        Assert.Empty(again.KtRows);
        Assert.Equal("26BTP5MXXXR00KS01AN01", again.GhepOf("kt")["TP-BTP50"]);   // xóa nguồn giữ bảng ghép mã
    }
}
