using System.Text.Json.Nodes;
using ClosedXML.Excel;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.69: tab Báo Cáo Tồn kho An An (Bột + Sốt + Bếp luôn hiện, dòng Tồn Kho Gửi, nhắc khi xuất) + cảnh báo đối soát An An / Gửi.</summary>
public class BaoCaoTongTonTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-bc-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public BaoCaoTongTonTests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static readonly string[] Heads = { "Item ID", "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn đầu", "Nhập", "Xuất", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng", "Nguyên liệu", "Qui cách đông", "Tình trạng", "Hóa chất", "Thị trường", "Khách hàng", "Mạ băng", "Size", "Qui cách gói" };

    private string AnAnXlsx()
    {
        var path = Path.Combine(_dir, "TON 20.11.xlsx");
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Sheet");
        ws.Cell(1, 1).Value = "Báo cáo - Kho - 05-Nhập xuất tồn";
        for (var i = 0; i < Heads.Length; i++) ws.Cell(2, i + 1).Value = Heads[i];
        var rows = new[] { ("A1", "KD", 10.0, 2.0, "16/20", "Thành phẩm"), ("B2", "EU", 5.0, 3.0, "21/25", "Thành phẩm"), ("C3", "EU", 4.0, 1.0, "31/40", "") };
        var r = 3;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).Value = r; ws.Cell(r, 2).Value = "TPC-" + x.Item1; ws.Cell(r, 3).Value = "Tôm " + x.Item1; ws.Cell(r, 4).Value = x.Item2; ws.Cell(r, 5).Value = "HD"; ws.Cell(r, 6).Value = "Thùng";
            ws.Cell(r, 10).Value = x.Item3; ws.Cell(r, 11).Value = x.Item3 * x.Item4; ws.Cell(r, 12).Value = x.Item4; ws.Cell(r, 15).Value = x.Item6; ws.Cell(r, 20).Value = x.Item5; r++;
        }
        wb.SaveAs(path); return path;
    }

    [Fact]
    public void Bot_sot_bep_always_shown_as_zero_and_export_warns()
    {
        var aa = _s.AnAn; aa.Load();
        aa.Commit(aa.Preview(AnAnXlsx()), keepUndo: false);
        var rows = aa.D.TongTonRows();
        Assert.Equal(AnAnData.ManualLabel, rows[0].Label);
        Assert.Equal(0, rows[0].Weight);                                        // chưa nhập → vẫn hiện, = 0
        Assert.True(BaoCaoTongTon.ManualMissing(aa.D));
        var warn = BaoCaoTongTon.CanhBaoXuat(aa.D);
        Assert.Equal(2, warn.Count);                                             // Bột + Sốt + Bếp + Kho Gửi chưa có
        Assert.Contains(warn, w => w.Contains(AnAnData.ManualLabel));

        // file Excel tổng tồn: dòng Bột + Sốt + Bếp = 0 ngay dưới tiêu đề
        var p = Path.Combine(_dir, "tt.xlsx"); AnAnExport.BaoCaoAll(aa.D, "20/11/2026")!.Save(p);
        using (var wb = new XLWorkbook(p))
        {
            var ws = wb.Worksheet("Tổng Tồn");
            Assert.Equal(AnAnData.ManualLabel, ws.Cell(3, 1).GetString());
            Assert.Equal(0, ws.Cell(3, 2).GetDouble());
        }

        // nhập Bột + Sốt + Bếp, có Kho Gửi → hết nhắc; bảng có Tồn Kho Gửi + tổng cộng dồn (Kho Gửi không cộng vào TỔNG TỒN KHO)
        aa.SetManualValue(AnAnData.ManualLabel, 120);
        _s.Lan.Write("ton-kho-gui", new Dictionary<string, JsonArray?>
        {
            ["DuLieuChinh"] = new JsonArray(new JsonObject { ["Trọng Lượng (KG)"] = "300" }),
            ["DuLieuMeta"] = new JsonArray(new JsonObject { ["data"] = "__JSON__{\"dataDate\":\"21/11/2026\",\"importedAt\":1}" }),
        });
        aa.SyncKhoGui(true);
        Assert.Empty(BaoCaoTongTon.CanhBaoXuat(aa.D));
        var bang = BaoCaoTongTon.Bang(aa.D);
        Assert.Equal(new[] { "total", "khogui", "grand" }, bang.TakeLast(3).Select(b => b.Kind));
        var total = bang.Single(b => b.Kind == "total").Weight!.Value;
        Assert.Equal(aa.D.TongTonRows().Sum(r => r.Weight ?? 0), total, 6);
        Assert.Equal(300, bang.Single(b => b.Kind == "khogui").Weight);
        Assert.Equal(total + 300, bang.Single(b => b.Kind == "grand").Weight!.Value, 6);
    }

    [Fact]
    public void An_an_doi_soat_ignores_manual_row_and_flags_difference()
    {
        var aa = _s.AnAn; aa.Load();
        aa.Commit(aa.Preview(AnAnXlsx()), keepUndo: false);
        var ds = BaoCaoTongTon.DoiSoat(aa.D);
        double? V(string k) => ds.Rows.Single(r => r.Key == k).Value;
        Assert.Equal(V("mod")!.Value - V("all")!.Value, V("diff")!.Value, 6);
        Assert.Equal(BaoCaoTongTon.Lech(V("diff")), ds.CanhBao.Any(c => c.Key == "diff" && c.Loi));
        var before = V("diff");
        aa.SetManualValue(AnAnData.ManualLabel, 999);                           // số nhập tay không có trong Load Data → không làm lệch
        var ds2 = BaoCaoTongTon.DoiSoat(aa.D);
        Assert.Equal(before, ds2.Rows.Single(r => r.Key == "diff").Value);
        Assert.Equal(ds2.Rows.Single(r => r.Key == "mod").Value!.Value + 999, ds2.Rows.Single(r => r.Key == "tong").Value!.Value, 6);
    }

    [Fact]
    public void Gui_doi_soat_warnings()
    {
        var ok = new GuiData.DoiSoat { LoadTotal = 100, ModuleTotal = 100 };
        Assert.Empty(BaoCaoTongTon.GuiCanhBao(ok, 100));
        var w = BaoCaoTongTon.GuiCanhBao(ok, 90);                                // Bảng Tổng Hợp thiếu 10 kg không rõ lý do → lỗi
        Assert.Contains(w, c => c.Key == "c" && c.Loi && c.Text.Contains("10.00"));
        // 1.435: Bảng Tổng Hợp cộng dòng trùng ở mỗi nhóm của nó (như tổng các nhóm) → 120 − 30 chưa gộp = 90
        var dup = new GuiData.DoiSoat { LoadTotal = 100, ModuleTotal = 120, DupSum = 20, DupCount = 1, UngroupedSum = 30, UngroupedCount = 2 };
        var w2 = BaoCaoTongTon.GuiCanhBao(dup, 90);
        Assert.DoesNotContain(w2, c => c.Key == "c");                            // lệch đã giải thích được (đếm trùng + chưa gộp)
        Assert.Contains(w2, c => c.Key == "m" && !c.Loi);
        Assert.Contains(w2, c => c.Key == "!ung" && !c.Loi);
    }

    // ------------------------------------------------------------------ 1.435: truy nguồn chênh lệch

    /// <summary>Tồn kho An An: 1 dòng Thành phẩm chính + 3 dòng Tôm HLSO (Tình trạng Tạm, Mã vị trí 2–4 «RHL») lệch Bảng Tổng Hợp HLSO vì 3 lý do.</summary>
    private string AnAnHlsoXlsx()
    {
        var path = Path.Combine(_dir, "TON HLSO.xlsx");
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Sheet");
        ws.Cell(1, 1).Value = "Báo cáo - Kho - 05-Nhập xuất tồn";
        for (var i = 0; i < Heads.Length; i++) ws.Cell(2, i + 1).Value = Heads[i];
        var rows = new[]
        {
            ("TPC-A1", "KD", 10.0, 2.0, "16/20", "Thành phẩm"),
            ("TRHL-1", "EU", 10.0, 2.0, "", "Tạm"),          // Size trống → không vào cụm Size
            ("TRHL-2", "EU", 5.0, 3.0, "16/20", "Tạm"),      // Đặc tính chưa gộp nhóm
            ("TRHL-3", "", 4.0, 1.0, "21/25", "Tạm"),        // Đặc tính trống
        };
        var r = 3;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).Value = r; ws.Cell(r, 2).Value = x.Item1; ws.Cell(r, 3).Value = "Tôm " + x.Item1; ws.Cell(r, 4).Value = x.Item2; ws.Cell(r, 5).Value = "HD" + r; ws.Cell(r, 6).Value = "Thùng";
            ws.Cell(r, 10).Value = x.Item3; ws.Cell(r, 11).Value = x.Item3; ws.Cell(r, 12).Value = x.Item4; ws.Cell(r, 15).Value = x.Item6; ws.Cell(r, 20).Value = x.Item5; r++;
        }
        wb.SaveAs(path); return path;
    }

    [Fact]
    public void An_an_truy_nguon_children_add_up_to_each_difference()
    {
        var aa = _s.AnAn; aa.Load();
        aa.Commit(aa.Preview(AnAnHlsoXlsx()), keepUndo: false);
        Assert.Equal(new[] { 1, 2, 3 }, aa.D.BaseRows("hlso").Order());
        var ds = BaoCaoTongTon.DoiSoat(aa.D);
        double? V(string k) => ds.Rows.Single(r => r.Key == k).Value;
        Assert.Equal(0, V("diff")!.Value, 6);
        Assert.Equal(-39, V("dhlso")!.Value, 6);                                 // 20 + 15 + 4 kg chưa vào Bảng Tổng Hợp HLSO
        foreach (var parent in new[] { "diff", "dhlso" })
        {
            Assert.Equal(V(parent)!.Value, ds.Truy.Of(parent).Sum(n => n.Kg), 6);  // cộng nguyên nhân = đúng chênh lệch
            foreach (var n in ds.Truy.Of(parent).Where(n => !n.ChuaRo)) Assert.Equal(n.Kg, n.Rows.Sum(r => r.Gop), 6);
        }
        Assert.Equal(0, ds.Truy.Get("dhlso:?")!.Kg);                             // không còn phần chưa rõ nguồn
        var size = ds.Truy.Get("dhlso:size")!.Rows.Single();
        Assert.Equal((2, "TRHL-1", "HD4", -20.0, "Tôm HLSO"), (size.So, size.Ma, size.Lo, size.Gop, size.Thuoc));
        Assert.Equal(-15, ds.Truy.Get("dhlso:gop")!.Kg, 6);
        Assert.Equal(-4, ds.Truy.Get("dhlso:dt")!.Kg, 6);
        Assert.Equal(3, ds.Truy.RowsOf("dhlso").Count);
        Assert.Equal(-20, ds.Truy.RowsOf("dhlso")[0].Gop, 6);                    // xếp theo |kg| giảm dần
        // dòng con hiện ngay dưới dòng chênh lệch, có số dòng; nguyên nhân không có dòng thì không hiện
        var keys = ds.Rows.Select(r => r.Key).ToList();
        Assert.Equal(new[] { "dhlso", "dhlso:size", "dhlso:dt", "dhlso:gop" }, keys.Skip(keys.IndexOf("dhlso")).ToArray());
        Assert.DoesNotContain("diff:trung", keys);
        Assert.Equal(3, ds.Rows.Single(r => r.Key == "dhlso").So);
        Assert.True(ds.Rows.Single(r => r.Key == "dhlso:size").Con);
        Assert.Contains(ds.CanhBao, c => c.Key == "dhlso" && c.Text.Contains("1 dòng size trống"));
        var gop = TruyNguonLech.GopTheo(ds.Truy.RowsOf("dhlso"), r => r.Thuoc).Single();
        Assert.Equal(("Tôm HLSO", 3, -39.0), (gop.Key, gop.Count, gop.Kg));

        // Excel chi tiết: Tóm tắt + mỗi nguyên nhân có dòng một sheet
        var p = Path.Combine(_dir, "ct.xlsx");
        TruyNguonLech.Excel(ds.Truy, ds.Rows.Where(r => !r.Con && r.Key is "diff" or "dhlso").Select(r => (r.Key, r.Label, r.Value)).ToList(), "20/11/2026")!.Save(p);
        using var wb = new XLWorkbook(p);
        Assert.Equal("Tóm tắt", wb.Worksheet(1).Name);
        Assert.Equal(4, wb.Worksheets.Count);
        var sh = wb.Worksheets.Single(w => w.Name.StartsWith("Size trống"));
        Assert.Equal("Góp vào chênh lệch (kg)", sh.Cell(1, 9).GetString());
        Assert.Equal("TRHL-1", sh.Cell(2, 2).GetString());
        Assert.Equal(-20, sh.Cell(3, 9).GetDouble(), 6);                         // dòng Tổng
    }

    private string GuiXlsx(params (string ma, string ten, string lo, string size, double sk, double tl)[] rows)
    {
        var path = Path.Combine(_dir, "gui.xlsx");
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Sheet1");
        ws.Cell(1, 1).Value = "BÁO CÁO TỒN KHO GỬI";
        var h = new[] { "Mã hàng", "Tên hàng", "Số lô", "Size", "Quy cách", "Ngày nhập kho", "Phiếu nhập", "Số kiện", "Trọng lượng" };
        for (var i = 0; i < h.Length; i++) ws.Cell(2, i + 1).Value = h[i];
        var r = 3;
        foreach (var x in rows)
        {
            ws.Cell(r, 1).Value = x.ma; ws.Cell(r, 2).Value = x.ten; ws.Cell(r, 3).Value = x.lo; ws.Cell(r, 4).Value = x.size; ws.Cell(r, 5).Value = "1.8Kg x 6";
            ws.Cell(r, 6).Value = new DateTime(2026, 11, 5); ws.Cell(r, 7).Value = "PN" + r; ws.Cell(r, 8).Value = x.sk; ws.Cell(r, 9).Value = x.tl; r++;
        }
        wb.SaveAs(path); return path;
    }

    [Fact]
    public void Gui_truy_nguon_uses_real_groups_and_explains_duplicates()
    {
        _s.Gui.Commit(_s.Gui.Preview(GuiXlsx(
            ("A1", "TÔM TCT BTP50, BLOCK, 1.8Kg x 6, 0083", "L1", "BTP50", 10, 108),
            ("A3", "TÔM ECU 41/50, BLOCK, 1.8Kg x 7, ASCN", "ECUADOR-TGC-01", "ECU41/50", 8, 100),   // Ecuador + Gia Công → đếm trùng
            ("A4", "TÔM TGS 45, BLOCK, 1.8Kg x 6, 0083", "TGS-9", "TGS 45", 3, 30))));
        var d = _s.Gui.D;
        var ds = d.ComputeDoiSoat(); var pivot = d.ComputePivot().Grand.Tong;
        Assert.Equal(1, ds.DupCount); Assert.Equal(100, ds.DupSum, 6);
        Assert.Equal(ds.LoadTotal + ds.DupSum - ds.MissingSum, ds.ModuleTotal, 6);
        Assert.Equal(ds.ModuleTotal - ds.NoDtSum - ds.UngroupedSum, pivot, 6);   // Bảng Tổng Hợp cộng dòng trùng ở cả 2 nhóm
        Assert.Equal(0, BaoCaoTongTon.GuiUnexplained(ds, pivot), 6);              // trước 1.435: báo sai −100 kg «chưa giải thích»
        Assert.DoesNotContain(BaoCaoTongTon.GuiCanhBao(ds, pivot), c => c.Key == "c");
        var dup = ds.DupList.Single();
        Assert.Equal((2, "Tôm Gia Công, Tôm Ecuador"), (dup.So, dup.Nhom));

        // điều kiện lọc ở tab Tôm Giám Sát loại dòng TGS → dòng không thuộc nhóm nào (trước đây đối soát không thấy)
        d.CustomFor("4").Add(new CustomFilter { ColLabel = GuiData.TargetCols[0].Label, Op = "eq", Value = "không-có" });
        var ds2 = d.ComputeDoiSoat();
        Assert.Equal(1, ds2.MissingCount); Assert.Equal(30, ds2.MissingSum, 6);
        var t = TruyNguonLech.Gui(ds2);
        Assert.Equal(ds2.ModuleTotal - ds2.LoadTotal, t.Of("m").Sum(n => n.Kg), 6);
        Assert.Equal(-30, t.Get("!mis")!.Rows.Single().Gop, 6);
        Assert.Equal(3, t.Get("!mis")!.Rows.Single().So);
        Assert.Contains(BaoCaoTongTon.GuiCanhBao(ds2, d.ComputePivot().Grand.Tong), c => c.Key == "m" && c.Text.Contains("không thuộc nhóm nào"));
    }

    [Fact]
    public void Gui_warns_when_surplus_and_shortfall_cancel_out()
    {
        var ds = new GuiData.DoiSoat { LoadTotal = 100, ModuleTotal = 100, DupSum = 20, DupCount = 1, MissingSum = 20, MissingCount = 1 };
        var w = BaoCaoTongTon.GuiCanhBao(ds, 100);
        Assert.Contains(w, c => c.Key == "m" && c.Text.Contains("bù nhau"));     // net = 0 nhưng vẫn báo
    }
}
