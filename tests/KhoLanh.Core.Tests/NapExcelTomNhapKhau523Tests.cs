using ClosedXML.Excel;
using KhoLanh.Core;
using KhoLanh.Core.KhangSinh;
using KhoLanh.Core.TonKho;
using Microsoft.Data.Sqlite;
using Xunit;
using Nk = KhoLanh.Core.KhangSinh.KhangSinhNhapKhau;

namespace KhoLanh.Core.Tests;

/// <summary>1.524: nạp Excel ở tab Tôm nhập khẩu (mỗi dòng một mẫu, một file nhiều phiếu).</summary>
public class NapExcelTomNhapKhau523Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-nk523-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public NapExcelTomNhapKhau523Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quan tri", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static readonly string[] H = { "Số phiếu", "Ngày phân tích", "Nước", "INVOICE", "Contract", "TP", "Hàng", "Size", "Mẫu", "Kiện", "Ngày nhập", "Enro", "Cipro", "Oxy", "Doxy", "Sulfo", "AOZ", "CAP", "Kết quả", "Đặc tính", "Ghi chú" };
    private static object[] R(string so, DateTime d, string inv, string ct, object mau, string hang = "Tôm HLSO", string size = "51/60", object? aoz = null, object? doxy = null, string dt = "") =>
        new object[] { so, d, "Ấn Độ", inv, ct, "", hang, size, mau, 50, "18/11/2026", "nd", "ND", "ND", doxy ?? "ND", "ND", aoz ?? "ND", "ND", "", dt, "" };
    private static byte[] File_(string[] heads, IEnumerable<object[]> rows, Action<IXLWorksheet>? them = null)
    {
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Kết quả");
        ws.Cell(1, 1).Value = "BẢNG KẾT QUẢ TÔM NHẬP KHẨU";
        for (var i = 0; i < heads.Length; i++) ws.Cell(3, i + 1).Value = heads[i];
        var r = 4; foreach (var x in rows) { for (var i = 0; i < x.Length; i++) ws.Cell(r, i + 1).Value = XLCellValue.FromObject(x[i]); r++; }
        them?.Invoke(ws);
        using var ms = new MemoryStream(); wb.SaveAs(ms); return ms.ToArray();
    }
    private static readonly DateTime D1 = new(2026, 11, 19), D2 = new(2026, 11, 25);
    private static List<Nk.Phieu> Read(byte[] b, IReadOnlyDictionary<string, List<string>>? al = null) => KhangSinhNhapKhauExcel.Read(b, "a.xlsx", KhangSinhCore.DefaultRules(), al);

    [Fact]
    public void Mot_file_nhieu_phieu_tinh_dac_tinh_va_nap_duoc()
    {
        var b = File_(H, new[]
        {
            R("19/KS 11", D1, "INV-1", "TP-143/26-ABC", 1), R("19/KS 11", D1, "INV-1", "TP-143/26-ABC", "Mẫu 2", aoz: 0.11),
            R("19/KS 11", D1, "INV-1", "TP-143/26-ABC", 3, size: "31/40"), R("20/KS 11", D2, "INV-2", "C-2", 1, doxy: "***"),
            new object[] { "", "Tổng", "", "", "", "", "", "", "", 200 },
        });
        var l = Read(b);
        Assert.Equal(2, l.Count); Assert.Equal(new[] { 3, 1 }, l.Select(p => p.Mau.Count));
        var p = l[0];
        Assert.Equal(("19/KS 11", "2026-11-19", "INV-1", "TP-143/26-ABC", "143", "Ấn Độ"), (p.So, p.Date, p.Invoice, p.Contract, p.Tp, p.Country));
        Assert.Equal(new[] { "31/40", "51/60" }, p.BySize().Select(g => g.Size).OrderBy(x => x)); Assert.All(p.BySize(), g => Assert.Equal("Tôm HLSO", g.Hang));
        Assert.Equal(("23.MKS", "ĐẠT MKS", 50, "2026-11-18", "ND"), (p.Mau[0].DatTinh, p.Mau[0].Kq, p.Mau[0].Kien, p.Mau[0].NgayNhap, p.Mau[0].Inputs["enro"]));
        Assert.Equal("55.N-EU-H", p.Mau[1].DatTinh); Assert.Equal("0.11", p.Mau[1].Inputs["aoz"]);
        Assert.Equal("23.MKS", l[1].Mau[0].DatTinh);                  // *** = không phân tích
        Assert.All(l, x => Assert.All(x.BySize(), g => Assert.Equal((0, "Đọc đủ"), Nk.Status(x, g.Hang, g.Size, g.Mau))));
        var ks = _s.KhangSinh; ks.Load();
        var r = ks.ImportNhapKhau(l); Assert.Equal(3, r.Added);
        Assert.Equal(3, ks.ImportNhapKhau(Read(b)).Same);             // nạp lại không nhân đôi
        Assert.Equal(3, ks.UndoNhapKhau(r)); Assert.Empty(ks.NhapKhau);
    }

    [Fact]
    public void Phieu_cu_thieu_so_phieu_Contract_chi_canh_bao_PDF_van_chan()
    {
        var p = Read(File_(H, new[] { R("", D1, "INV-1", "", 1) })).Single(); var g = p.BySize().Single();
        var (lv, why) = Nk.Status(p, g.Hang, g.Size, g.Mau);
        Assert.Equal(1, lv); Assert.Contains("thiếu Contract", why); Assert.Contains("thiếu số phiếu", why);
        Assert.Equal(1, Nk.Status(p.Clone(), g.Hang, g.Size, g.Mau).Level);
        p.TuExcel = false; Assert.Equal(2, Nk.Status(p, g.Hang, g.Size, g.Mau).Level);
        p.TuExcel = true; p.Invoice = ""; Assert.Equal(2, Nk.Status(p, g.Hang, g.Size, g.Mau).Level);
    }

    [Fact]
    public void Cung_INV_Size_khac_Hang_khong_thay_nhau_cung_Hang_thi_phieu_sau_thay()
    {
        var l = Read(File_(H, new[] { R("2", D2, "INV-1", "C", 1), R("1", D1, "INV-1", "C", 1), R("", D1, "INV-1", "C", 1, hang: "Vỏ block") }));
        Assert.Contains(l.SelectMany(p => p.Issues), i => i.Contains("nhiều phiếu trong file"));
        var ks = _s.KhangSinh; ks.Load(); var r = ks.ImportNhapKhau(l);
        Assert.Equal((2, 1), (r.Added, r.Replaced));
        Assert.Equal(new[] { "2026-11-19 Vỏ block", "2026-11-25 Tôm HLSO" }, ks.NhapKhau.Select(n => n.Date + " " + n.Hang).OrderBy(x => x));
        ks.UndoNhapKhau(r); Assert.Empty(ks.NhapKhau); Assert.Empty(ks.NhapKhauCu);   // bản bị thay trong cùng lần nạp cũng được dọn
    }

    [Fact]
    public void Cot_doi_ten_thi_bao_thieu_nho_ten_roi_doc_duoc_o_sai_co_canh_bao()
    {
        var h = H.ToArray(); h[3] = "Mã chứng từ hàng";
        var b = File_(h, new[] { R("1", D1, "INV-1", "C", "A") });
        var e = Assert.Throws<CotThieuException>(() => Read(b)); Assert.Contains("INVOICE", e.Message); Assert.Contains("Mã chứng từ hàng", e.Headers);
        CotNap.Them(_s.Lan, KhangSinhService.Db, "INVOICE", "Mã chứng từ hàng");
        var p = Read(b, CotNap.Doc(_s.Lan, KhangSinhService.Db)).Single();
        Assert.Equal("INV-1", p.Invoice); Assert.Contains(p.Issues, i => i.Contains("số mẫu «A»"));
        // ô chỉ tiêu trống → không tự tính đặc tính, dòng vàng
        var t = R("1", D1, "INV-1", "C", 1); t[11] = "";
        p = Read(File_(H, new[] { t })).Single(); Assert.Equal("", p.Mau[0].DatTinh); Assert.Contains(p.Issues, i => i.Contains("thiếu giá trị chỉ tiêu"));
        Assert.ThrowsAny<Services.BusinessException>(() => Read(File_(new[] { "a", "b" }, new[] { new object[] { 1, 2 } })));
    }

    [Fact]
    public void File_mau_dien_vao_la_nap_duoc_sheet_huong_dan_khong_nap()
    {
        var f = Path.Combine(_dir, "mau.xlsx"); KhangSinhNhapKhauExcel.GhiMau(f);
        Assert.Throws<Services.BusinessException>(() => Read(File.ReadAllBytes(f)));   // mẫu trống: không nạp dòng ví dụ
        using (var wb = new XLWorkbook(f))
        {
            wb.Worksheet("Hướng dẫn").Range("A2:Z3").CopyTo(wb.Worksheet("Tôm nhập khẩu").Cell(2, 1)); wb.Save();
        }
        var p = Read(File.ReadAllBytes(f)).Single();
        Assert.Equal(2, p.Mau.Count); Assert.Equal("51/60", p.BySize().Single().Size); Assert.Equal("55.N-EU-H", p.Mau[1].DatTinh); Assert.Equal("2026-11-01", p.InvDate);
        Assert.Equal(0, Nk.Status(p, "Tôm HLSO", "51/60", p.Mau).Level);
    }

    /// <summary>Thử file thật: KL_NK_FILE=&lt;đường dẫn&gt; (không có thì bỏ qua).</summary>
    [Fact]
    public void File_that()
    {
        var f = Environment.GetEnvironmentVariable("KL_NK_FILE"); if (string.IsNullOrEmpty(f)) return;
        var l = Read(File.ReadAllBytes(f)); var o = new System.Text.StringBuilder();
        foreach (var p in l)
        {
            foreach (var g in p.BySize()) o.AppendLine($"{p.So} | {p.Date} | {p.Invoice} | {p.InvDate} | {p.Tp} | {g.Hang} {g.Size} | {g.Mau.Count} | {Nk.Status(p, g.Hang, g.Size, g.Mau)}");
            foreach (var i in p.Issues) o.AppendLine("   " + i);
        }
        var ks = _s.KhangSinh; ks.Load(); var r = ks.ImportNhapKhau(l);
        o.AppendLine($"thêm {r.Added} thay {r.Replaced}"); foreach (var n in ks.NhapKhau) o.AppendLine(n.Label + " → " + Nk.Summarize(n).Text + " / " + Nk.Summarize(n).NhiemText);
        File.WriteAllText(f + ".log", o.ToString());
    }
}
