using System.Diagnostics;
using System.Text.Json.Nodes;
using ClosedXML.Excel;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Modules;
using KhoLanh.Core.ViTri;
using Xunit;
using Xunit.Abstractions;

namespace KhoLanh.Core.Tests;

/// <summary>1.449 — Ngày nhập theo số RO ở Tồn vị trí: đọc file «Loại chứng từ · Ngày chứng từ · Số lệnh», xem trước, lưu, tra theo Lô.</summary>
public class NgayNhapRo449Tests
{
    private readonly ITestOutputHelper _out;
    public NgayNhapRo449Tests(ITestOutputHelper o) { _out = o; }

    // Giống file người dùng gửi 18/12/2026 (grdflexData): tiêu đề dòng 3, dòng nhóm chỉ có tên loại, mỗi RO lặp nhiều dòng
    private static readonly List<string[]> File3Cot = new()
    {
        new[] { "Báo cáo - Kho - 08-Nhập xuất trong ngày", "", "" },
        new[] { "", "", "" },
        new[] { "Loại chứng từ", "Ngày chứng từ", "Số  lệnh " },
        new[] { "Nhập chuyển nội bộ ", "", "" },
        new[] { "Nhập chuyển nội bộ", "2026-12-09", "5RO-010210" },
        new[] { "Nhập chuyển nội bộ", "2026-12-09", "5RO-010210" },
        new[] { "Nhập sản xuất ", "", "" },
        new[] { "Nhập sản xuất", "05/01/2023", "5RO-000101" },
        new[] { "Nhập sản xuất", "16/12/2026", "5RO-010247" },
        new[] { "Nhập gởi kho", "2024-06-30", "5ro-004500" },
    };

    private sealed class Mem : ISheetSource
    {
        public readonly Dictionary<string, string> D = new();
        public int Reads;
        public string Read(string db, string sheet) { Reads++; return D.GetValueOrDefault(db + "/" + sheet, "[]"); }
        public List<string> List(string db) => D.Keys.Where(k => k.StartsWith(db + "/")).Select(k => k[(db.Length + 1)..]).ToList();
        public void Write(string db, IDictionary<string, JsonArray?> sheets) { foreach (var (k, v) in sheets) D[db + "/" + k] = v?.ToJsonString() ?? "[]"; }
    }

    [Fact]
    public void Doc_File3Cot_BoDongNhom_NhieuNam()
    {
        var k = NgayNhapRo.Doc(File3Cot);
        Assert.Equal(new[] { "5RO-000101", "5RO-004500", "5RO-010210", "5RO-010247" }, k.Phieus.Select(p => p.So));
        Assert.Equal(5, k.Dong);
        Assert.Equal(2, k.BoQua);   // 2 dòng nhóm
        Assert.Equal("2023-01-05", k.Phieus[0].Ngay);
        Assert.Equal("2024-06-30", k.Phieus[1].Ngay);
        Assert.Equal("Nhập gởi kho", k.Phieus[1].Loai);
        Assert.Equal("2023-01-05", k.From); Assert.Equal("2026-12-16", k.To);
    }

    [Fact]
    public void Plan_Moi_Giong_DoiNgay_LayFileMoi()
    {
        var cur = new Dictionary<string, NgayNhapRo.Info>
        {
            ["5RO-010210"] = new("2026-12-09", "Nhập chuyển nội bộ"),
            ["5RO-010247"] = new("2026-12-15", "Nhập sản xuất"),
            ["5RO-999999"] = new("2025-01-01", "Nhập khác"),
        };
        var p = NgayNhapRo.MakePlan(cur, NgayNhapRo.Doc(File3Cot).Phieus);
        Assert.Equal(2, p.Moi); Assert.Equal(1, p.Giong);
        var d = Assert.Single(p.Doi);
        Assert.Equal("5RO-010247", d.So); Assert.Equal("2026-12-15", d.Cu.Ngay); Assert.Equal("2026-12-16", d.Moi.Ngay);
        Assert.Equal(5, p.SauNap);   // giữ RO cũ không có trong file
        Assert.Equal("2026-12-16", p.Merged["5RO-010247"].Ngay);
        Assert.True(p.CoThayDoi);
    }

    [Fact]
    public void Plan_FileThieuNgay_GiuNgayCu()
    {
        var cur = new Dictionary<string, NgayNhapRo.Info> { ["5RO-1"] = new("2026-01-02", "Nhập sản xuất") };
        var p = NgayNhapRo.MakePlan(cur, new[] { new NhapSauKk.Phieu("5RO-1", "", "") });
        Assert.Equal(1, p.Giong); Assert.False(p.CoThayDoi);
    }

    [Fact]
    public void Luu_Doc_TraTheoLo()
    {
        var m = new Mem();
        NgayNhapRo.Save(m, NgayNhapRo.MakePlan(new Dictionary<string, NgayNhapRo.Info>(), NgayNhapRo.Doc(File3Cot).Phieus).Merged);
        var map = NgayNhapRo.Load(m);
        Assert.Equal(4, map.Count);
        Assert.Equal("16/12/2026", map.NgayOf("5RO-010247 NSX/14/C1/A"));
        Assert.Equal("16/12/2026", map.NgayOf("5ro-010247"));
        Assert.Equal("Nhập sản xuất", map.LoaiOf("5RO-010247/X"));
        Assert.Equal("", map.NgayOf("LOT 123"));
        Assert.Equal("", map.NgayOf("5RO-777777"));
        Assert.Equal("", map.NgayOf(""));
        // nội dung không đổi → dùng lại bảng đã dựng; đổi → dựng lại
        Assert.Same(map, NgayNhapRo.Load(m));
        NgayNhapRo.Save(m, new Dictionary<string, NgayNhapRo.Info> { ["5RO-010247"] = new("2026-12-17", "Nhập khác") });
        var m2 = NgayNhapRo.Load(m);
        Assert.NotSame(map, m2); Assert.Equal("17/12/2026", m2.NgayOf("5RO-010247 A")); Assert.Equal(1, m2.Count);
        NgayNhapRo.Clear(m);
        Assert.Equal(0, NgayNhapRo.Load(m).Count);
    }

    [Fact]
    public void Load_GopKhoCuNhapSauKk_BangMoiUuTien()
    {
        var m = new Mem();
        m.Write(KiemKeService.Db, new Dictionary<string, JsonArray?> { [NhapSauKk.Sheet] = new JsonArray(
            new JsonObject { ["so"] = "5RO-010186", ["ngay"] = "2026-12-05", ["loai"] = "Nhập gởi kho" },
            new JsonObject { ["so"] = "5RO-010201", ["ngay"] = "2026-12-01", ["loai"] = "Nhập sản xuất" }) });
        NgayNhapRo.Save(m, new Dictionary<string, NgayNhapRo.Info> { ["5RO-010201"] = new("2026-12-07", "Nhập sản xuất") });
        var map = NgayNhapRo.Load(m);
        Assert.Equal("05/12/2026", map.NgayOf("5RO-010186"));
        Assert.Equal("07/12/2026", map.NgayOf("5RO-010201 X"));
        Assert.Single(NgayNhapRo.LoadOwn(m));   // ghi chỉ dùng bảng riêng
    }

    [Fact]
    public void Cover_DemDong()
    {
        var map = new Dictionary<string, NgayNhapRo.Info> { ["5RO-000001"] = new("2023-01-01", "") };
        var c = NgayNhapRo.Cover(new[] { "5RO-000001 A", "5RO-000002 B", "", "LOT X" }, map);
        Assert.Equal((1, 1, 2), c);
    }

    /// <summary>File Excel thật (ô ngày kiểu Date) — như file người dùng xuất từ phần mềm kho gốc. 200 000 dòng ≈ 2023 → nay.</summary>
    [Fact]
    public void DocFile_Xlsx_NgayKieuDate_VaHieuNang()
    {
        var n = Environment.GetEnvironmentVariable("KL_PERF449") is { Length: > 0 } s && int.TryParse(s, out var v) ? v : 3000;
        var path = Path.Combine(Path.GetTempPath(), $"ro449-{Guid.NewGuid():N}.xlsx");
        try
        {
            using (var wb = new XLWorkbook())
            {
                var ws = wb.AddWorksheet("Sheet");
                ws.Cell(1, 1).Value = "Báo cáo - Kho - 08-Nhập xuất trong ngày";
                ws.Cell(3, 1).Value = "Loại chứng từ"; ws.Cell(3, 2).Value = "Ngày chứng từ"; ws.Cell(3, 3).Value = "Số  lệnh ";
                var d0 = new DateTime(2023, 1, 1);
                var data = new List<object[]>(n);
                for (var i = 0; i < n; i++) { var ro = i / 25; data.Add(new object[] { i % 7 == 0 ? "Nhập gởi kho" : "Nhập sản xuất", d0.AddDays(ro / 5), $"5RO-{ro:000000}" }); }
                ws.Cell(4, 1).InsertData(data);
                ws.Column(2).Style.NumberFormat.Format = "dd/MM/yyyy";   // như file phần mềm kho gốc
                wb.SaveAs(path);
            }
            var sw = Stopwatch.StartNew();
            var k = NgayNhapRo.DocFile(path);
            var tDoc = sw.ElapsedMilliseconds;
            Assert.Equal(n, k.Dong);
            Assert.Equal((n + 24) / 25, k.Phieus.Count);
            Assert.Equal("2023-01-01", k.Phieus[0].Ngay);
            sw.Restart();
            var m = new Mem();
            var p = NgayNhapRo.MakePlan(NgayNhapRo.LoadOwn(m), k.Phieus);
            NgayNhapRo.Save(m, p.Merged);
            var map = NgayNhapRo.Load(m);
            var tSave = sw.ElapsedMilliseconds;
            sw.Restart();
            var hit = 0; for (var i = 0; i < 20000; i++) if (map.NgayOf($"5RO-{i % k.Phieus.Count:000000} NSX/1").Length > 0) hit++;
            Assert.Equal(20000, hit);
            _out.WriteLine($"{n:#,0} dòng → {k.Phieus.Count:#,0} RO · đọc {tDoc} ms · so + lưu + đọc lại {tSave} ms · tra 20 000 dòng {sw.ElapsedMilliseconds} ms · JSON {m.D.Values.Sum(x => x.Length) / 1024} KB");
        }
        finally { try { File.Delete(path); } catch { } }
    }

    /// <summary>Kiểm tay với file thật (không đưa vào repo): KL_RO_FILE=đường dẫn.</summary>
    [Fact]
    public void DocFile_FileThat_NeuCo()
    {
        if (Environment.GetEnvironmentVariable("KL_RO_FILE") is not { Length: > 0 } f || !File.Exists(f)) return;
        var k = NgayNhapRo.DocFile(f);
        _out.WriteLine($"{k.Sheet}: {k.Dong} dòng, bỏ {k.BoQua}, {k.Phieus.Count} RO, {k.From} → {k.To}, thiếu ngày {k.Phieus.Count(p => p.Ngay.Length == 0)} · {string.Join(" | ", k.Notes)}");
        Assert.All(k.Phieus, p => Assert.NotEqual("", p.Ngay));
    }
}
