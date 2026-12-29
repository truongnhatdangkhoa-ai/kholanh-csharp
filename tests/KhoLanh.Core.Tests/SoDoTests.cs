using System.Text.Json.Nodes;
using ClosedXML.Excel;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;
using KhoLanh.Core.SoDo;
using KhoLanh.Core.ViTri;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

public class SoDoTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-sd-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string A = "TPC-VRHLBTNXECR003140IME1", B = "TPC-VRHLBTNXXXR002630IME1", C = "TPC-VRHLBTNXECR002130IME1";
    private const string TenA = "Tôm sú BTP 31/40 (1.8 kg x 6 gói) - IQF", TenB = "Tôm thẻ 26/30 (2 kg x 5 gói) - IQF", TenC = "Tôm sú BTP 21/30 (1.8 kg x 6 gói) - IQF";

    public SoDoTests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private SoDoService Sd => _s.SoDo;
    private SoDoService Fresh() { var v = new SoDoService(() => _s.Lan, _s.Session, _s.Audit, _s.Entry); v.Load(); return v; }

    /// <summary>Ghi thẳng bảng tồn theo vị trí (như sau khi nạp file ở module Tồn vị trí).</summary>
    private void Seed(params (string ma, string ten, string lo, string vt, double sl, double tl)[] rows)
    {
        var arr = new JsonArray(rows.Select(r => (JsonNode)new JsonObject
        {
            ["Mã hàng"] = r.ma, ["Tên hàng"] = r.ten, ["ĐVT"] = "Thùng", ["Lô (Batch)"] = r.lo, ["Vị trí"] = r.vt, ["SL Tồn"] = r.sl, ["T.Lượng"] = r.tl,
        }).ToArray());
        _s.Lan.Write(ViTriService.Db, new Dictionary<string, JsonArray?> { [ViTriService.SheetRows] = arr });
    }
    private static (string, string, string, string, double, double)[] Base(double bSl = 40) => new[]
    {
        (A, TenA, "L1", "TG1.A.01.1.1", 50.0, 10.8),
        (C, TenC, "L2", "TG1.A.01.1.1", 20.0, 10.8),
        (B, TenB, "L3", "TG1.A.01.1.2", bSl, 10.0),
        (C, TenC, "L2", "TG1.A.01.1.2", 5.0, 10.8),
        (A, TenA, "L1", "TG1.A.02.1.1", 10.0, 10.8),
        (B, TenB, "L4", "TG1.Z.01.1.1", 5.0, 10.0),
        (A, TenA, "L5", "KHO SAI", 1.0, 10.8),
    };
    /// <summary>Kho nhỏ: TG1 khu A — 2 dãy × 3 khoang × 2 tầng = 12 vị trí.</summary>
    private void Small()
    {
        Sd.Load();
        var c = new Cfg { ["TG1"] = new List<KhuCfg> { new() { Khu = "A", D = 2, K = 3, T = 2 } } };
        Sd.SaveConfig(c);
    }

    [Fact]
    public void Positions_config_and_floor_overrides()
    {
        var p = Parse("tg1.a.3.2.1")!;
        Assert.Equal(("TG1", "A", 3, 2, 1, false, "TG1.A.03.2.1"), (p.Kho, p.Khu, p.D, p.T, p.K, p.Z, p.Code));
        Assert.True(Parse("TG2.Z.01.1.1")!.Z);
        Assert.Null(Parse("TG1.A.01.8.1"));
        Assert.Null(Parse("A.02.01"));
        Assert.Equal("Kho 3", KhoLabel("TG3"));

        var td = ParseTd("3:6, 10-12:6; 99:9");
        Assert.Equal(new[] { 3, 10, 11, 12 }, td.Keys);
        Assert.Equal("3:6, 10-12:6", TdText(td));

        var d = DefaultCfg();
        Assert.Equal(new[] { "TG1", "TG2", "TG3", "TG4" }, d.Keys);
        Assert.Equal(9, d["TG1"].First(x => x.Khu == "A").D);
        var back = CleanCfg(CfgJson(d));
        Assert.Equal(CfgJson(d).ToJsonString(), CfgJson(back).ToJsonString());
        var e = new KhuCfg { Khu = "B", D = 5, K = 4, T = 5, Td = ParseTd("2:7") };
        Assert.Equal(7, TangOf(e, 2)); Assert.Equal(5, TangOf(e, 1)); Assert.Equal(NT, TangOf(null, 1));

        // dữ liệu vượt cấu hình → tự nới
        var (fc, notes) = FitCfg(new Cfg { ["TG1"] = new() { new() { Khu = "A", D = 1, K = 2, T = 2 } } }, new[] { Parse("TG1.A.03.4.3")!, Parse("TG5.Q.01.1.1")! });
        var a = fc["TG1"][0];
        Assert.Equal((3, 3, 4), (a.D, a.K, TangOf(a, 3)));
        Assert.True(fc.ContainsKey("TG5"));
        Assert.Equal(4, notes.Count);
    }

    [Fact]
    public void Build_counts_pallets_overflow_and_suggestions()
    {
        Seed(Base()); Small();
        var b = Sd.B;
        Assert.Single(b.Unparsed);
        var all = Sd.Scope("TG1", "ALL");
        Assert.Equal(12, all.Count);
        Assert.Equal(new Counts(12, 9, 1, 2, 1, 25), CountsOf(all, b));
        Assert.True(Sd.HasZ("TG1"));
        var z = Sd.Scope("TG1", "Z").Single();
        Assert.Equal(("TG1.Z.01.1.1", 0), (z.Code, z.Pal));

        var p = b.ByCode["TG1.A.01.1.1"];
        Assert.Equal("mm", Status(p));
        Assert.Equal(2, p.Pal);
        Assert.Equal(4, b.Tang[p.TangKey].Used);
        Assert.True(IsOver(p, b));
        Assert.Equal((133, "over"), FillLevel(p, b));
        Assert.Equal((33, "ok"), FillLevel(b.ByCode["TG1.A.02.1.3"], b));
        Assert.Equal(R2(50 * 10.8 + 20 * 10.8), p.Net);

        var sug = Suggest(p, b);
        Assert.Equal(3, sug.Count);
        Assert.Equal(("TG1.A.02.1.1", true), (sug[0].Code, sug[0].Same));   // tầng có cùng mã được ưu tiên

        // lọc
        Assert.Equal(3, all.Count(x => Pass(x, new Filter { St = "ov" }, b, _ => "")));
        Assert.Equal(1, all.Count(x => Pass(x, new Filter { St = "u" }, b, _ => "")));
        Assert.Equal(2, all.Count(x => Pass(x, new Filter { Q = "vrhlbtnxecr002130ime1" }, b, q => TextOf(q, Sd.Label))));
        Assert.Equal(1, all.Count(x => Pass(x, new Filter { Q = "26 / 30" }, b, q => TextOf(q, Sd.Label))));
        Assert.Equal(3, all.Count(x => Pass(x, new Filter { D = 2, T = 1 }, b, _ => "")));

        // mã rút gọn
        Assert.EndsWith("(1.8kg x6)", Sd.Label(A, TenA));
        Assert.Contains("31/40", Sd.Label(A, TenA));
        Assert.NotEqual(Sd.GrpOf(A, TenA), Sd.GrpOf(C, TenC));
        Assert.Equal("VRHLBTNXECR003140IME1", KeyMa(A));
        Assert.Equal((1.8, 6, "1.8kg x6"), GoiY(TenA));
    }

    [Fact]
    public void Quy_cach_is_saved_and_used_for_totals()
    {
        Seed(Base()); Small();
        Assert.Equal(3, MissingQc(Sd.B.Pos, Sd.QcOf).Count);
        Assert.Throws<BusinessException>(() => Sd.SaveQc(new[] { (A, "gói", 0) }));
        Assert.Equal(2, Sd.SaveQc(new[] { (A, "gói", 6), (B, "kiện", 0) }));
        var v = Fresh();
        Assert.Equal(("gói", 6), (v.QcOf(A)!.Dv, v.QcOf(A)!.Gk));
        Assert.Equal("kiện", v.DvOf(B));
        Assert.Single(MissingQc(v.B.Pos, v.QcOf));
        Assert.Equal(new List<(string, double)> { ("gói", 10) }, v.B.ByCode["TG1.A.02.1.1"].Tot);
        Assert.Equal(2, KienOf(12, v.QcOf(A)));
        Assert.Equal(2, v.Config["TG1"][0].T);   // cấu hình đọc lại đúng
    }

    [Fact]
    public void Lock_keeps_snapshot_and_lists_changes_until_unlocked()
    {
        Seed(Base()); Small();
        var added = Sd.AddLocks(new[] { ("TG1", "A", 1), ("TG1", "A", 1) }, "kiểm kê tháng 11");
        Assert.Single(added);
        Assert.Throws<BusinessException>(() => Sd.AddLocks(new[] { ("TG1", "A", 1) }, ""));
        Assert.Equal("Kho 1 · Khu A · Dãy 1", SoDoService.LockName(added[0]));

        Seed(Base(bSl: 30));       // trong lúc khóa: xuất 10 thùng B ở dãy 1
        var v = Fresh();
        Assert.True(v.IsLocked("TG1", "A"));
        Assert.Equal(40, v.B.ByCode["TG1.A.01.1.2"].It.First(x => x.Ma == KeyMa(B)).Sl);   // sơ đồ giữ số lúc khóa
        var d = Assert.Single(v.LockDiff);
        Assert.Equal(("TG1.A.01.1.2", 40.0, 30.0, -10.0, "Xuất"), (d.Vt, d.Was, d.Now, d.D, d.Kind));

        v.Unlock(added[0].Id);
        Assert.Empty(v.LockDiff);
        Assert.Equal(30, v.B.ByCode["TG1.A.01.1.2"].It.First(x => x.Ma == KeyMa(B)).Sl);
        Assert.Empty(Fresh().Locks);
    }

    [Fact]
    public void Diff_rows_kinds()
    {
        var snap = new List<StockRow> { new() { Ma = A, Vt = "TG1.A.01.1.1", Sl = 5 }, new() { Ma = B, Vt = "TG1.A.01.1.2", Sl = 3 } };
        var now = new List<StockRow> { new() { Ma = A, Vt = "TG1.A.1.1.1", Sl = 8 }, new() { Ma = C, Vt = "TG1.A.01.1.3", Sl = 2 } };
        var d = DiffRows(snap, now, "k1");
        Assert.Equal(new[] { "Nhập", "Hết hàng", "Hàng mới" }, d.Select(x => x.Kind));
    }

    [Fact]
    public void Ma_rut_gon_bo_qua_thanh_pham_chinh_va_tam_257()
    {
        // Tồn kho An An: A = Thành Phẩm Chính, C = hàng Tạm (Tôm Giám Sát) → chỉ A giữ mã 21 ký tự khi bật «Mã rút gọn»
        var hd = new[] { "Mã hàng", "Tên hàng", "Tình trạng", "Khách hàng", "Tồn cuối", "Trọng lượng" };
        var rows = new[] { new[] { A, TenA, "Thành phẩm", "ABC", "60", "10.8" }, new[] { C, TenC, "Tạm", "", "20", "10.8" } };
        var data = new JsonArray(rows.Select(r => (JsonNode)new JsonObject(r.Select((v, i) => new KeyValuePair<string, JsonNode?>("c" + i, v)))).ToArray());
        var meta = new JsonObject { ["headers"] = new JsonArray(hd.Select(h => (JsonNode)h).ToArray()) };
        _s.Lan.Write("ton-kho-an-an", new Dictionary<string, JsonArray?> { ["LoadData"] = data, ["LoadDataMeta"] = new JsonArray(new JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });
        Seed(Base()); Small();
        Assert.True(Sd.KeepFullMa(A));
        Assert.False(Sd.KeepFullMa(C));
        Assert.Equal(A, Sd.ShowMa(A, TenA, true));   // giữ nguyên mã truyền vào
        Assert.NotEqual(C, Sd.ShowMa(C, TenC, true));
        var all = new[] { 1, 2 }.SelectMany(d => Sd.BuildKk("TG1", "A", d, "so", rut: true).Pages.SelectMany(p => p.Rows)).Where(r => r.Known).ToList();
        Assert.Contains(all, r => r.M0 == KeyMa(A) && r.Ma == KeyMa(A));
        Assert.Contains(all, r => r.M0 == KeyMa(C) && r.Ma != KeyMa(C));
    }

    [Fact]
    public void Tong_VT_khong_gop_khac_ma_265()
    {
        const string X = "VRPDITNXXXR003140KAA1", Y = "VCPDIBPGTWR003140HAA1";
        KhoLanh.Core.SoDo.SoDoService.KkLine L(string pos, string m0) => new() { Code = pos, M0 = m0, Ma = m0, Known = true };
        var g = KhoLanh.Core.SoDo.SoDoService.GroupForTotal(new() { L("P1", X), L("P1", Y), L("P2", X), L("P1", X) });
        // cùng Tên sản phẩm + Khách hàng + Size, chỉ khác Mạ băng / Quy cách thùng → vẫn cùng nhóm
        Assert.Equal(SoDoService.TotKey(L("P1", X)), SoDoService.TotKey(L("P1", "VRPDITNXXXR003140KAB2")));
        Assert.NotEqual(SoDoService.TotKey(L("P1", X)), SoDoService.TotKey(L("P1", "VRPDITNXXYR003140KAA1")));   // khác Khách hàng
        Assert.NotEqual(SoDoService.TotKey(L("P1", X)), SoDoService.TotKey(L("P1", "VRPDITNXXXR003240KAA1")));   // khác Size
        Assert.Equal(new[] { "P1:" + X, "P1:" + X, "P1:" + Y, "P2:" + X }, g.Select(x => x.Code + ":" + x.M0).ToArray());
    }

    [Fact]
    public void Gop_size_theo_3_kieu_phan_loai_259()
    {
        // A = Thành phẩm chính, B = Thành phẩm tạm (có khách hàng, không khớp nhóm nào), C = HLSO
        var hd = new[] { "Mã hàng", "Tên hàng", "Tình trạng", "Khách hàng", "Mạ băng", "Tồn cuối", "Trọng lượng" };
        var rows = new[] { new[] { KeyMa(A), TenA, "Thành phẩm", "ABC", "", "60", "10.8" }, new[] { KeyMa(B), TenB, "Tạm", "XYZ", "", "20", "10" }, new[] { KeyMa(C), TenC, "Tạm", "", "", "20", "10.8" } };   // mã An An không có tiền tố TPC-
        var data = new JsonArray(rows.Select(r => (JsonNode)new JsonObject(r.Select((v, i) => new KeyValuePair<string, JsonNode?>("c" + i, v)))).ToArray());
        var meta = new JsonObject { ["headers"] = new JsonArray(hd.Select(h => (JsonNode)h).ToArray()) };
        _s.Lan.Write("ton-kho-an-an", new Dictionary<string, JsonArray?> { ["LoadData"] = data, ["LoadDataMeta"] = new JsonArray(new JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });
        Seed(Base()); Small();
        Assert.True(Sd.TamKnown);
        SoDoService.KkSheet Sheet()
        {
            var k = new SoDoService.KkSheet { Kho = "TG1", Khu = "A", Ds = new() { 1 } };
            var pg = new SoDoService.KkPage { N = 1 }; k.Pages.Add(pg);
            foreach (var (ma, vt) in new[] { (A, "TG1.A.01.1.1"), (A, "TG1.A.01.1.1"), (B, "TG1.A.01.1.2"), (B, "TG1.A.01.1.2"), (C, "TG1.A.01.2.1"), (C, "TG1.A.01.2.1") })
                pg.Rows.Add(new SoDoService.KkLine { Code = vt, Pos = vt, M0 = KeyMa(ma), Ma = ma, Lb = ma, Tl = "10 kg", Sl = "5 kiện", Known = true });
            return k;
        }
        Assert.Equal(1, SoDoService.MergeCount(Sheet(), Sd.MergeKind("tam")));    // chỉ B
        Assert.Equal(1, SoDoService.MergeCount(Sheet(), Sd.MergeKind("hlso")));   // chỉ C (không A, B)
        Assert.Equal(3, SoDoService.MergeCount(Sheet(), Sd.MergeKind("all")));
        var k1 = Sheet(); Assert.Equal(1, SoDoService.Merge(k1, Sd.MergeKind("hlso")));
        Assert.Equal(5, k1.Pages[0].Rows.Count);
        Assert.Single(k1.Pages[0].Rows, r => r.M0 == KeyMa(C));
        Assert.Equal("10 kiện", k1.Pages[0].Rows.Single(r => r.M0 == KeyMa(C)).Sl);
        Assert.Equal(2, k1.Pages[0].Rows.Count(r => r.M0 == KeyMa(A)));
    }

    [Fact]
    public void Phieu_in_theo_tang_moi_tang_mot_trang_gom_moi_day_258()
    {
        Seed(Base().Append((A, TenA, "L9", "TG1.A.02.2.3", 7.0, 10.8)).ToArray()); Small();
        Assert.Equal(new[] { 1, 2 }, Sd.TangList("TG1", "A"));
        var k = Sd.BuildKk("TG1", "A", 0, "so", tang: true);
        Assert.True(k.Tang);
        Assert.Equal(new[] { 1, 2 }, k.Pages.Select(p => p.N));
        Assert.All(k.Pages, p => Assert.All(p.Rows, r => Assert.Equal(p.N, SoDoCore.Parse(r.Code)!.T)));
        var t1 = k.Pages[0].Rows.Where(r => r.Known).Select(r => r.Code).Distinct().ToList();
        Assert.Contains("TG1.A.01.1.1", t1); Assert.Contains("TG1.A.02.1.1", t1);   // tầng 1 gồm cả dãy 01 và 02
        Assert.Contains(k.Pages[1].Rows, r => r.Code == "TG1.A.02.2.3" && r.Known);
        var one = Sd.BuildKk("TG1", "A", 0, "trong", tang: true, tangNo: 2);
        Assert.Single(one.Pages);
        Assert.Equal(2 * 3, one.Pages[0].Rows.Count);   // phiếu trắng: 2 dãy × 3 khoang ở tầng 2
        var f = Path.Combine(_dir, "tang.xlsx"); Sd.ExportKk(f, k);
        using var wb = new ClosedXML.Excel.XLWorkbook(f);
        Assert.Equal(new[] { "Tang 1", "Tang 2" }, wb.Worksheets.Select(w => w.Name));
        Assert.Contains("Tầng 1", wb.Worksheet(1).Cell(1, 1).GetString());
        Assert.Equal("Tầng 2", SoDoService.PageName(k.Pages[1]));
    }

    [Fact]
    public void Phieu_in_builds_moves_merges_and_undoes()
    {
        Seed(Base().Append((A, TenA, "L9", "TG1.A.02.1.1", 7.0, 10.8)).ToArray()); Small();
        var k = Sd.BuildKk("TG1", "A", 1, "so");
        var pg = Assert.Single(k.Pages);
        Assert.Equal(8, pg.Rows.Count);
        Assert.Equal(4, pg.Rows.Count(r => r.Ma == "trống"));
        var c = pg.Rows.Single(r => r.Code == "TG1.A.01.1.1" && r.M0 == KeyMa(C));
        Assert.Equal("TG1.A.01.1.3", c.Mv);
        Assert.Equal(1, k.MoveCount);
        Assert.Equal("20 kiện", c.Sl);

        k.Snap();
        Assert.True(SoDoService.Move(k, c));
        Assert.Equal(7, pg.Rows.Count);
        Assert.Equal("TG1.A.01.1.3", c.Code);
        Assert.Contains("chuyển từ TG1.A.01.1.1", c.Ghi);
        Assert.Equal(0, k.MoveCount);
        Assert.True(k.Undo());
        Assert.Equal(8, k.Pages[0].Rows.Count);

        var k2 = Sd.BuildKk("TG1", "A", 2, "so");
        Assert.Equal(1, SoDoService.MergeCount(k2));
        Assert.Equal(1, SoDoService.Merge(k2));
        Assert.Equal("17 kiện", k2.Pages[0].Rows.First(r => r.Code == "TG1.A.02.1.1").Sl);

        // tab "Vị trí có hàng": không hiện dòng trống (vẫn giữ làm đích chuyển); tab "Vị trí trống": chỉ ô không có hàng
        Assert.Equal(4, k.Visible().Count());
        var rong = Sd.BuildKk("TG1", "A", 1, "rong");
        Assert.Equal(new[] { "TG1.A.01.1.3", "TG1.A.01.1.4", "TG1.A.01.2.3", "TG1.A.01.2.4" }.Length, rong.Pages[0].Rows.Count);
        Assert.All(rong.Pages[0].Rows, r => Assert.True(r.Ma.Length == 0 && r.Sl.Length == 0 && !k.Pages[0].Rows.Any(x => x.Code == r.Code && x.Ma != "trống")));
        Assert.True(rong.Blank);

        var all = Sd.BuildKk("TG1", "A", 0, "trong");
        Assert.Equal(2, all.Pages.Count);
        Assert.Equal(6, all.Pages[1].Rows.Count);

        // 1.213: mã rút gọn chỉ còn "NL 90", trọng lượng ở cột riêng
        var rg = pg.Rows.First(r => r.Ma != "trống");
        Assert.DoesNotContain("(", rg.Ma);
        Assert.Matches(@"^[\d.,]+ kg( x \d+)?$", rg.Tl);
        Assert.Equal(Sd.LabelParts(rg.M0, rg.T0).Tag, rg.Ma);
        // mã đầy đủ thay vì rút gọn
        Assert.Equal(KeyMa(A), Sd.BuildKk("TG1", "A", 2, "so", rut: false).Pages[0].Rows[0].Ma);

        var path = Path.Combine(_dir, "phieu.xlsx");
        Sd.ExportKk(path, k);
        Assert.True(k.Out);
        using var wb = new XLWorkbook(path);
        var ws = wb.Worksheet("Day 01");
        Assert.StartsWith("PHIẾU IN VỊ TRÍ", ws.Cell(1, 1).GetString());
        Assert.Equal("TG1.A.01.1.1", ws.Cell(4, 1).GetString());
        Assert.Equal(XLPaperSize.A4Paper, ws.PageSetup.PaperSize);
        Assert.DoesNotContain(Enumerable.Range(4, 10).Select(r => ws.Cell(r, 2).GetString()), v => v == "trống");
        // 1.507: in / xuất đủ cả 4 vị trí trống, đúng thứ tự vị trí trong dãy
        Assert.Equal(4 + 8, ws.LastRowUsed()!.RowNumber() + 1);
        Assert.Equal(4, k.EmptyCount);
        var cot1 = Enumerable.Range(4, 8).Select(r => ws.Cell(r, 1).GetString()).ToList();
        Assert.Equal(new[] { "TG1.A.01.1.1", "TG1.A.01.1.2", "TG1.A.01.1.3", "TG1.A.01.2.1", "TG1.A.01.2.2", "TG1.A.01.2.3" }, cot1.Distinct());
        Assert.Equal("", ws.Cell(4 + cot1.IndexOf("TG1.A.01.1.3"), 4).GetString());
        // 1.231 + 1.232 (mẫu B): tiêu đề gọn, cột «Tổng vị trí» gộp ô theo vị trí, 2 cột ghi tay trống, Số lượng không còn chữ «kiện»
        Assert.Equal(new[] { "Vị trí", "Mã hàng", "Tr.lượng", "Số lượng", "", "Kiểm kê", "Ghi chú" }, Enumerable.Range(1, 7).Select(c => ws.Cell(3, c).GetString()).ToArray());
        Assert.DoesNotContain(Enumerable.Range(4, 10).Select(r => ws.Cell(r, 4).GetString()), v => v.Contains("kiện"));
        Assert.All(Enumerable.Range(4, 5), r => Assert.Equal("", ws.Cell(r, 6).GetString()));
        var first = k.Visible().First().L;
        var firstRun = k.Visible().Select(x => x.L).Where(l => l.Code == first.Code && l.M0 == first.M0).ToList();
        var (tx, _) = Sd.PosTotal(firstRun);   // 1.265: Tổng VT tính riêng từng mã
        Assert.Matches(@"^[\d.,]+( \+ [\d.,]+ gói)?$", tx);
        Assert.Equal(firstRun.Count > 1 ? tx : "", ws.Cell(4, 5).GetString());   // 1.278: vị trí chỉ 1 dòng thì không ghi tổng
        Assert.All(Enumerable.Range(4, ws.LastRowUsed()!.RowNumber() - 3).Where(r => !ws.Cell(r, 5).IsMerged() && ws.Cell(r, 5).GetString() != ""), r => Assert.Fail("ô tổng ở dòng đơn phải trống"));
        // vị trí nhiều dòng: ô tổng gộp qua các dòng của vị trí đó
        var runs = k.Visible().Select(x => x.L).GroupBy(l => (l.Code, l.M0)).Where(g => g.Count() > 1).ToList();
        foreach (var g in runs) { var row = 4 + SoDoService.GroupForTotal(k.Visible().Select(x => x.L).ToList()).IndexOf(g.First()); Assert.True(ws.Cell(row, 5).IsMerged()); }
        // phiếu trắng không có cột tổng
        var blank = Path.Combine(_dir, "trang.xlsx"); var kt = Sd.BuildKk("TG1", "A", 1, "trong"); Sd.ExportKk(blank, kt);
        using (var wb2 = new XLWorkbook(blank)) Assert.Equal("Kiểm kê", wb2.Worksheet(1).Cell(3, 5).GetString());
        Assert.Equal("50", SoDoService.SlKhongDonVi("50 kiện")); Assert.Equal("3", SoDoService.SlKhongDonVi("3 gói"));
    }

    [Fact]
    public void Popup_chon_vi_tri_tu_so_do_380()
    {
        // 1.380: Nhập kiểm kê › «Chọn vị trí trên sơ đồ…» — dòng theo sổ của ô đã chọn, cột nhận theo tên, chống trùng
        Seed(Base()); Small();
        var sd = new SoDoService(() => _s.Lan, _s.Session, _s.Audit, _s.Entry); sd.ReloadForRead();   // không xét quyền Sơ đồ kho
        // chọn lộn thứ tự → sắp Dãy › Tầng › Khoang; ô 2 mã → 2 dòng; ô trống → 1 dòng chỉ vị trí
        var rows = SoDoChon.RowsOf(sd.B.ByCode, new[] { "TG1.A.02.1.1", "TG1.A.01.2.3", "TG1.A.01.1.1", "TG1.A.01.1.1" }, withSo: true);
        Assert.Equal(new[] { "TG1.A.01.1.1", "TG1.A.01.1.1", "TG1.A.01.2.3", "TG1.A.02.1.1" }, rows.Select(r => r.Code));
        Assert.Equal(new[] { true, true, false, true }, rows.Select(r => r.Known));
        Assert.Equal(50, rows[0].Sl0); Assert.Equal("L1", rows[0].Lo);
        // không kèm sổ → mỗi vị trí 1 dòng, chỉ có vị trí
        var bare = SoDoChon.RowsOf(sd.B.ByCode, new[] { "TG1.A.01.1.1", "TG9.X.01.1.1" }, withSo: false);
        Assert.Equal(2, bare.Count); Assert.All(bare, r => Assert.False(r.Known));

        // mẫu Kiểm kê trong module Kiểm kê (có cột Lô) và mẫu cũ (Tên hàng, Số thùng, Kg; không cột Lô → «lô …» ở Ghi chú)
        // 1.383: chữ «lô» của tồn vị trí (5RO-… NSX/…) bỏ hẳn; cột Đặc tính = đặc tính thật theo tên «… - Đặc tính - Hợp đồng»
        var moi = SoDoChon.Cot.Of(new[] { "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Tổng Net(kg)", "Lô", "Đặc tính", "Ghi chú" });
        var c1 = SoDoChon.Cells(moi, rows[0], sd.SizeOf).ToDictionary(x => x.C, x => x.V);
        Assert.Equal("TG1.A.01.1.1", c1[0]); Assert.Equal(KeyMa(A), c1[1]); Assert.Equal("50", c1[4]); Assert.Equal("10.8", c1[3]);
        Assert.Equal("L1", rows[0].Lo);                                              // sổ có «lô»…
        Assert.False(c1.ContainsKey(5)); Assert.False(c1.ContainsKey(6)); Assert.False(c1.ContainsKey(7)); Assert.False(c1.ContainsKey(8));   // …nhưng không vào Lô / Đặc tính / Ghi chú
        var co = new KkRow { Code = "TG2.E.01.7.2", Known = true, Ma = "VRHLITNXXXR006170JRA1", Ten = "Tôm thẻ 61/70 (0.9kg x10) - 67.N-AS-H/Na - HD-0123", Lo = "5RO-010138 NSX/14/C1/14/67.N-AS-H/Na", Sl0 = 45, Tl = 9 };
        var c3 = SoDoChon.Cells(moi, co, sd.SizeOf).ToDictionary(x => x.C, x => x.V);
        Assert.Equal("67.N-AS-H/Na", c3[7]); Assert.False(c3.ContainsKey(6)); Assert.DoesNotContain(c3.Values, v => v.Contains("5RO-"));
        var cu = SoDoChon.Cot.Of(new[] { "Vị trí", "Tên hàng", "Số thùng", "Kg", "Ghi chú" });
        var c2 = SoDoChon.Cells(cu, co, sd.SizeOf).ToDictionary(x => x.C, x => x.V);
        Assert.Equal(co.Ten, c2[1]); Assert.Equal("45", c2[2]); Assert.False(c2.ContainsKey(4));   // không cột Đặc tính → không ghi đâu khác
        Assert.Equal(new[] { 0 }, SoDoChon.Cells(moi, rows[2], sd.SizeOf).Select(x => x.C));   // ô trống: chỉ vị trí

        // trên trang: vị trí gõ thường / thiếu số 0 vẫn nhận ra; thêm nhiều thì bỏ vị trí đã có
        var page = new[] { "tg1.a.1.1.1", "", "TG1.A.01.2.3", "TG1.A.01.1.1" };
        var on = SoDoChon.OnPage(page.Length, r => page[r]);
        Assert.Equal(new[] { 0, 3 }, on["TG1.A.01.1.1"]);
        var (add, skip) = SoDoChon.SplitPicked(new[] { "TG1.A.01.1.1", "TG1.A.01.1.2", "TG1.A.01.2.3" }, on);
        Assert.Equal(new[] { "TG1.A.01.1.2" }, add); Assert.Equal(2, skip.Count);
        Assert.Equal(1, SoDoChon.NextEmpty(page.Length, r => page[r].Length == 0, 0));
        Assert.Equal(4, SoDoChon.NextEmpty(page.Length, r => page[r].Length == 0, 2));    // hết bảng → dòng mới

        // chữ trong ô popup
        Assert.Equal("trống", SoDoChon.CellLabel(sd.B.ByCode["TG1.A.01.2.3"], sd.SizeOf));
        var two = SoDoChon.CellLabel(sd.B.ByCode["TG1.A.01.1.1"], sd.SizeOf);   // 2 mã khác size → «2 mã», cùng size → «26/30 ×2»
        Assert.True(two == "2 mã" || two.EndsWith(" ×2", StringComparison.Ordinal), two);
    }

    [Fact]
    public void Popup_chuyen_vi_tri_nhanh_giong_phieu_in_386()
    {
        // ô 1 tầng 1 có 2 nhóm (size 26/30 × 10 kiện, 16/20 × 40 kiện) → nhóm ít hơn sang ô trống cùng tầng gần nhất
        static Item It(string ma, double sl) => new() { Ma = ma, Ten = ma, Sl = sl };
        Pos P(int t, int k, params Item[] it) => new() { Kho = "TG1", Khu = "A", D = 1, T = t, K = k, Code = $"TG1.A.01.{t}.{k}", It = it.ToList() };
        var a = It("X2630", 10); var b = It("X1620", 40);
        var day = new List<Pos> { P(1, 1, a, b), P(1, 2), P(1, 3), P(2, 1), P(2, 2, It("X1620", 5)) };
        string Grp(string ma, string _) => ma[1..];
        var mv = SoDoChon.Sugs(day, Grp);
        var m = Assert.Single(mv);
        Assert.Equal(("TG1.A.01.1.1", "TG1.A.01.1.2", "2630"), (m.From, m.To, m.Grp));
        Assert.Same(a, Assert.Single(m.Items));
        var view = SoDoChon.Apply(day, mv);
        Assert.Same(b, Assert.Single(view["TG1.A.01.1.1"]).It);
        var to = Assert.Single(view["TG1.A.01.1.2"]); Assert.Same(a, to.It); Assert.Equal("TG1.A.01.1.1", to.From);
        Assert.Empty(view["TG1.A.01.1.3"]); Assert.Single(view["TG1.A.01.2.2"]);
        // kèm sổ sau khi chuyển: ô đích ra hàng đã chuyển + Ghi chú «chuyển từ …» như Phiếu In vị trí
        var byCode = day.ToDictionary(x => x.Code);
        var rows = SoDoChon.RowsOf(byCode, new[] { "TG1.A.01.1.1", "TG1.A.01.1.2" }, true, view);
        Assert.Equal(new[] { ("TG1.A.01.1.1", "X1620", ""), ("TG1.A.01.1.2", "X2630", "TG1.A.01.1.1") }, rows.Select(r => (r.Code, r.Ma, r.From)));
        var moi = SoDoChon.Cot.Of(new[] { "Vị trí", "Mã hàng", "Số lượng", "Ghi chú" });
        Assert.Equal("chuyển từ TG1.A.01.1.1", SoDoChon.Cells(moi, rows[1], (_, _) => "").ToDictionary(x => x.C, x => x.V)[3]);
        Assert.False(SoDoChon.Cells(moi, rows[0], (_, _) => "").Any(x => x.C == 3));
        // ô hết chỗ trống cùng tầng → không đề xuất
        Assert.Empty(SoDoChon.Sugs(new List<Pos> { P(1, 1, It("X2630", 1), It("X1620", 2)), P(2, 1) }, Grp));
    }

    [Fact]
    public void Phieu_in_them_tay_va_chuyen_het_hang_507()
    {
        Seed(Base()); Small();
        var k = Sd.BuildKk("TG1", "A", 1, "so"); var pg = k.Pages[0];
        // thêm dòng hàng bằng tay vào ô trống → ô đó không in thêm dòng trống
        pg.Rows.Add(new SoDoService.KkLine { Code = "TG1.A.01.2.3", Pos = "TG1.A.01.2.3", Ma = "BTP 23", Sl = "5 kiện" });
        Assert.Equal("BTP 23", Assert.Single(k.PrintRows(pg), r => r.Code == "TG1.A.01.2.3").Ma);
        // chuyển hết hàng khỏi 1 ô → ô cũ vẫn in là vị trí trống
        var c = pg.Rows.Single(r => r.Code == "TG1.A.01.1.1" && r.M0 == KeyMa(C)); var to = c.Mv;
        pg.Rows.RemoveAll(r => r.Code == "TG1.A.01.1.1" && r != c);
        Assert.True(SoDoService.Move(k, c));
        Assert.Equal("trống", Assert.Single(k.PrintRows(pg), r => r.Code == "TG1.A.01.1.1").Ma);
        Assert.Equal(to, c.Code);
    }

    [Fact]
    public void Chon_nhieu_day_nhieu_tang_507()
    {
        Seed(Base()); Sd.Load();
        Sd.SaveConfig(new Cfg { ["TG1"] = new List<KhuCfg> { new() { Khu = "A", D = 5, K = 2, T = 4 } } });
        // theo tầng: tầng 1 + 3, dãy 1, 2, 3 — vị trí trống cũng chỉ trong phạm vi đã chọn
        var k = Sd.BuildKk("TG1", "A", new[] { 3, 1, 2 }, "so", true, true, new[] { 3, 1 });
        Assert.Equal(new[] { 1, 3 }, k.Pages.Select(p => p.N));
        Assert.Equal("Tầng 1, 3 · Dãy 01-03", k.PhamVi);
        Assert.Equal("Tầng 3 · Dãy 01-03", k.TenTrang(k.Pages[1]));
        var vt = k.Pages.SelectMany(k.PrintRows).Select(r => Parse(r.Code)!).ToList();
        Assert.Equal(12, vt.Select(p => p.Code).Distinct().Count());
        Assert.All(vt, p => Assert.True(p.D <= 3 && p.T is 1 or 3));
        // theo dãy: mỗi dãy 1 trang, chỉ các tầng đã chọn
        var d = Sd.BuildKk("TG1", "A", new[] { 1, 4 }, "trong", true, false, new[] { 2 });
        Assert.Equal(new[] { 1, 4 }, d.Pages.Select(p => p.N));
        Assert.All(d.Pages, p => Assert.Equal(2, p.Rows.Count));
        Assert.Equal("Dãy 01, 04 · Tầng 2", d.PhamVi);
        var f = Path.Combine(_dir, "nhieu.xlsx"); Sd.ExportKk(f, k);
        using (var wb = new XLWorkbook(f)) { Assert.Equal(2, wb.Worksheets.Count); Assert.EndsWith("Tầng 1 · Dãy 01-03", wb.Worksheet(1).Cell(1, 1).GetString()); }
        // 1.515: gộp 1 sheet — đủ dòng như 2 sheet riêng, thêm 1 dòng tên mỗi tầng
        var g = Path.Combine(_dir, "gop.xlsx"); Sd.ExportKk(g, k, gop: true);
        using (var wb = new XLWorkbook(g)) using (var wt = new XLWorkbook(f))
        {
            var ws = Assert.Single(wb.Worksheets); Assert.EndsWith("Tầng 1, 3 · Dãy 01-03", ws.Cell(1, 1).GetString());
            static List<string> Dong(IXLWorksheet w) => Enumerable.Range(4, w.LastRowUsed()!.RowNumber() - 3).Select(r => string.Join("|", Enumerable.Range(1, 7).Select(c => w.Cell(r, c).GetString()))).ToList();
            Assert.Equal(new[] { "Tầng 1||||||" }.Concat(Dong(wt.Worksheet(1))).Append("Tầng 3||||||").Concat(Dong(wt.Worksheet(2))), Dong(ws));
        }
        Sd.ExportKk(g, Sd.BuildKk("TG1", "A", 1, "so"), gop: true);   // chỉ 1 dãy → như tách riêng
        using (var wb = new XLWorkbook(g)) Assert.Equal("Day 01", Assert.Single(wb.Worksheets).Name);
        // lưu trữ giữ đúng phạm vi
        var p1 = Sd.LuuTru(Sd.ChupKk(k), "In");
        Assert.Equal("Kho 1 · Khu A · Tầng 1, 3 · Dãy 01-03", Fresh().LuuTruList().Single(x => x.Id == p1.Id).Ten);
        Assert.Equal(k.PhamVi, SoDoService.MoPhieuLuu(p1).PhamVi);
    }

    [Fact]
    public void Luu_tru_phieu_in_507()
    {
        Seed(Base()); Small();
        Sd.SaveQc(new[] { (C, "gói", 6) });
        var k = Sd.BuildKk("TG1", "A", 1, "so");
        k.Pages[0].Rows.First(r => r.Ma != "trống").Ghi = "sửa tay";
        var chup = Sd.ChupKk(k);
        var p = Sd.LuuTru(chup, "In");
        var p2 = Sd.LuuTru(chup, "Excel");   // cùng phiếu, cùng ngày → 1 dòng
        Assert.Equal((p.Id, 2, "In + Excel"), (p2.Id, p2.Lan, p2.Cach));
        var tr = Sd.LuuTru(Sd.ChupKk(Sd.BuildKk("TG1", "A", 0, "trong", tang: true, tangNo: 2)), "In");

        var ds = Fresh().LuuTruList();
        Assert.Equal(2, ds.Count);
        var x = ds.Single(d => d.Id == p.Id);
        Assert.Equal((k.PrintRows(k.Pages[0]).Count, 4, "Kho 1 · Khu A · Dãy 01"), (x.Dong, x.CoHang, x.Ten));
        Assert.Equal("Kho 1 · Khu A · Tầng 2", ds.Single(d => d.Id == tr.Id).Ten);

        // đổi quy cách + đổi tồn sau đó: phiếu lưu xuất lại vẫn y như lúc in, ghi ngày cũ
        var f1 = Path.Combine(_dir, "a.xlsx"); var f2 = Path.Combine(_dir, "b.xlsx");
        Sd.ExportKk(f1, k, new DateTime(2026, 12, 1));
        Sd.SaveQc(new[] { (C, "gói", 2) }); Seed((A, TenA, "L1", "TG1.A.02.1.1", 1, 10.8)); Sd.Load();
        Sd.ExportKk(f2, SoDoService.MoPhieuLuu(x), new DateTime(2026, 12, 1));
        using (var a = new XLWorkbook(f1)) using (var b = new XLWorkbook(f2))
        {
            Assert.Contains("01/12/2026", b.Worksheet(1).Cell(2, 1).GetString());
            string[] O(XLWorkbook w) => w.Worksheet(1).RangeUsed()!.Cells().Select(c => c.GetString()).ToArray();
            Assert.Equal(O(a), O(b));
        }

        Assert.Equal(1, Sd.XoaLuuTru(new[] { tr.Id }));
        Assert.Equal(p.Id, Assert.Single(Sd.LuuTruList()).Id);
    }

    [Fact]
    public void Popup_chuyen_nhanh_khop_de_xuat_phieu_in_386()
    {
        Seed(Base()); Small();
        var sd = new SoDoService(() => _s.Lan, _s.Session, _s.Audit, _s.Entry); sd.ReloadForRead();
        foreach (var d in sd.DayList("TG1", "A"))
        {
            var k = sd.BuildKk("TG1", "A", d, "so");
            var want = k.All().Where(x => x.L.Mv.Length > 0).Select(x => (x.L.Pos, x.L.Mv)).Distinct().OrderBy(x => x).ToList();
            var got = SoDoChon.Sugs(sd.B.Pos.Where(p => p.Kho == "TG1" && p.Khu == "A" && p.D == d), sd.GrpOf).Select(m => (m.From, m.To)).Distinct().OrderBy(x => x).ToList();
            Assert.Equal(want, got);
        }
    }

    /// <summary>Trang kiểm kê (mẫu Kiểm kê) dãy 01 khu A, số theo sổ — như khi lấy vị trí bằng popup sơ đồ «kèm hàng theo sổ» (1.380).</summary>
    private KhoLanh.Core.Entry.EntryService.PageInfo KkPageDay1()
    {
        var page = _s.Entry.Create("Kiểm kê dãy 01", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
        var cot = SoDoChon.Cot.Of(page.Columns.Select(c => c.Header));
        var data = KkRows(Sd.B.Pos, "TG1", "A", 1).Select(r =>
        {
            var a = new string[page.Columns.Count]; Array.Fill(a, "");
            foreach (var (c, v) in SoDoChon.Cells(cot, r, Sd.SizeOf)) a[c] = v;
            return (IReadOnlyList<string>)a;
        }).ToList();
        return _s.Entry.Save(page, page.Columns, data);
    }

    [Fact]
    public void Trang_kiem_ke_da_tao_khong_doi_khi_ton_vi_tri_va_phieu_xuat_thay_doi_313()
    {
        // 1 chiều: tạo trang xong thì lưu phiếu xuất / nạp lại tồn vị trí KHÔNG được đổi số trong trang kiểm kê.
        Seed(Base()); Small();
        var page = KkPageDay1();
        var before = _s.Entry.Load(page).Select(r => string.Join("|", r)).ToList();
        Assert.Contains(before, r => r.Contains("|50|"));

        _s.Lan.Write(ViTriService.Db, new Dictionary<string, JsonArray?> { [ViTriService.SheetMeta] = new JsonArray(new JsonObject { ["data"] = "__JSON__{}" }) });
        var vt = new ViTriService(() => _s.Lan, _s.Session, _s.Audit); vt.Load();
        var i = vt.Rows.FindIndex(r => r.Sl == 50);
        Assert.True(i >= 0, "rows=" + vt.Rows.Count + " " + string.Join(";", vt.Rows.Select(r => r.Sl + "@" + r.Vt)));
        vt.CreateSlip(new List<ViTriService.Pick> { new(i, 50) }, false, "xuất xả", DateTime.Today.AddDays(1), "phiếu ngày mai");
        Assert.Equal(0, vt.Rows[i].Sl);                      // tồn vị trí đã trừ về 0

        Seed(Base(bSl: 1));                                   // nạp lại tồn khác hẳn
        Sd.Load();

        var after = _s.Entry.Load(page).Select(r => string.Join("|", r)).ToList();
        Assert.Equal(before, after);                          // trang kiểm kê giữ nguyên
        Assert.Equal(before, _s.Entry.Load(_s.Entry.Pages().Single(x => x.Id == page.Id)).Select(r => string.Join("|", r)).ToList());
    }

    [Fact]
    public void Export_list_and_permissions()
    {
        Seed(Base()); Small();
        var path = Path.Combine(_dir, "ds.xlsx");
        Sd.ExportList(path, Sd.Scope("TG1", "ALL"));
        Assert.True(File.Exists(path));
        Assert.Equal("m8", ModuleBridge.PermKey("so-do-vi-tri"));
        Assert.Contains(Perm.Items, x => x.Key == "m8");
    }
    [Fact]
    public void Nhan_o_2_size_2_nhom_va_canh_bao_nhom_qua_60_kien()
    {
        var grp = new Dictionary<string, string> { ["M1"] = "NL|90", ["M2"] = "NL|90", ["M3"] = "NL|100", ["M4"] = "AĐ|90", ["M5"] = "BTP|60" };
        string G(string ma, string ten) => grp.GetValueOrDefault(ma, "");
        StockRow R(string vt, string ma, double sl) => new() { Vt = vt, Ma = ma, Sl = sl, Tl = 8 };
        var rows = new[]
        {
            R("TG1.A.01.1.1", "M1", 50), R("TG1.A.01.1.1", "M2", 50),   // cùng nhóm, 100 kiện → vượt 60
            R("TG1.A.01.1.2", "M1", 20), R("TG1.A.01.1.2", "M3", 20),   // 2 size
            R("TG1.A.01.1.3", "M1", 20), R("TG1.A.01.1.3", "M4", 20),   // cùng size khác mặt hàng → "2 nhóm"
            R("TG1.A.01.1.4", "M1", 30), R("TG1.A.01.1.4", "M2", 30),   // 60 kiện đúng ngưỡng → không cảnh báo
            R("TG1.A.01.2.1", "M5", 45), R("TG1.A.01.2.1", "M3", 70),   // 2 size, nhóm NL|100 70 kiện → cảnh báo
        };
        var cfg = new Cfg { ["TG1"] = new() { new() { Khu = "A", D = 1, K = 4, T = 2 } } };
        var b = Build(rows, cfg, _ => null, G);
        var p1 = b.ByCode["TG1.A.01.1.1"];
        Assert.Equal("u", Status(p1)); Assert.True(KienOver(p1));
        var o = Assert.Single(KienOverList(p1)); Assert.Equal(100, o.Kien); Assert.Equal(2, o.Pal);
        Assert.Equal("2 size", GroupText(b.ByCode["TG1.A.01.1.2"]));
        Assert.Equal("2 nhóm", GroupText(b.ByCode["TG1.A.01.1.3"]));
        Assert.False(KienOver(b.ByCode["TG1.A.01.1.4"]));                      // đúng 60 kiện: chưa vượt
        Assert.True(KienOver(b.ByCode["TG1.A.01.2.1"]));
        Assert.Equal(2, b.Pos.Count(p => Pass(p, new Filter { St = "kien" }, b, _ => "")));
    }

    [Fact]
    public void Nhieu_ma_chi_canh_bao_khi_khac_size_hoac_khac_mat_hang()
    {
        // nhóm = mặt hàng | size (như SoDoService.GrpOf); mã "X…" không quy ra size → mỗi mã 1 nhóm
        var grp = new Dictionary<string, string> { ["M1"] = "NL|90", ["M2"] = "NL|90", ["M3"] = "NL|100", ["M4"] = "AĐ|90" };
        string G(string ma, string ten) => grp.GetValueOrDefault(ma, "");
        StockRow R(string vt, string ma) => new() { Vt = vt, Ma = ma, Sl = 10, Tl = 8 };
        var rows = new[]
        {
            R("TG1.A.01.1.1", "M1"), R("TG1.A.01.1.1", "M2"),   // 2 mã cùng size, cùng mặt hàng → không cảnh báo
            R("TG1.A.01.1.2", "M1"), R("TG1.A.01.1.2", "M3"),   // 2 size → cảnh báo
            R("TG1.A.01.1.3", "M1"), R("TG1.A.01.1.4", "M4"),
            R("TG1.A.01.2.1", "M2"), R("TG1.A.01.2.1", "M4"),   // cùng size 90, khác mặt hàng → cảnh báo
            R("TG1.A.01.2.2", "X1"), R("TG1.A.01.2.2", "X2"),   // không rõ size → 2 mã = cảnh báo như cũ
            R("TG1.A.01.2.3", "X1"), R("TG1.A.01.2.3", "X1"),   // cùng 1 mã 2 lô → không cảnh báo
        };
        var cfg = new Cfg { ["TG1"] = new() { new() { Khu = "A", D = 1, K = 4, T = 2 } } };
        var b = Build(rows, cfg, _ => null, G);
        Assert.Equal("u", Status(b.ByCode["TG1.A.01.1.1"]));
        Assert.Equal(2, CodeCount(b.ByCode["TG1.A.01.1.1"]));
        Assert.Equal("mm", Status(b.ByCode["TG1.A.01.1.2"]));
        Assert.Equal("u", Status(b.ByCode["TG1.A.01.1.3"]));
        Assert.Equal("mm", Status(b.ByCode["TG1.A.01.2.1"]));
        Assert.Equal("mm", Status(b.ByCode["TG1.A.01.2.2"]));
        Assert.Equal("u", Status(b.ByCode["TG1.A.01.2.3"]));
        Assert.Equal("e", Status(b.ByCode["TG1.A.01.2.4"]));
        var c = CountsOf(b.Pos, b);
        Assert.Equal((8, 1, 4, 3), (c.All, c.E, c.U, c.Mm));
        // bộ lọc trạng thái dùng cùng quy tắc
        Assert.Equal(3, b.Pos.Count(p => Pass(p, new Filter { St = "mm" }, b, _ => "")));
    }

    [Fact]
    public void Chu_so_kien_canh_so_luong_cho_ma_dang_goi_321()
    {
        var goi = new Qc { Dv = "gói", Gk = 6 };
        Assert.Equal("(24 kiện)", KienText(144, goi));
        Assert.Equal("(4 kiện + 3 gói)", KienText(27, goi));
        Assert.Equal("(0 kiện + 5 gói)", KienText(5, goi));
        Assert.Equal("", KienText(144, new Qc { Dv = "kiện" }));
        Assert.Equal("", KienText(144, null));
        Assert.Equal("", KienText(0, goi));
    }
}
