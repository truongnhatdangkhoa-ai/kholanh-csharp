using System.IO.Compression;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>
/// 1.359: BỘ TEST HỒI QUY NẠP FILE bằng 4 file THẬT của người dùng (đã ẩn tên khách / chủ hàng, cắt còn vài chục dòng, giữ nguyên hình dạng:
/// sheet, dòng tiêu đề, kiểu ô, .xls dạng BIFF). Mục đích: sửa một module không được làm hỏng nạp file ở module khác mà không ai biết.
/// File mẫu: Data/files (xem README.md ở đó). Thêm file thật mới thì thêm một dòng vào các test này.
/// </summary>
public class NapFileHoiQuy359Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-nf-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public NapFileHoiQuy359Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static string F(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "files", name);
    private string Copy(string name) { var p = Path.Combine(_dir, name); File.Copy(F(name), p, true); return p; }
    private const string AnAn = "ton-an-an.xlsx", ViTri = "ton-vi-tri.xlsx", Gui = "ton-gui-kho.xls", KeToan = "ke-toan.xlsx";

    // ---------- đọc đúng từng file ở module của nó
    [Fact]
    public void Ton_An_An_doc_dung_khong_loi()
    {
        var pv = _s.AnAn.Preview(F(AnAn));
        Assert.Empty(pv.Check.Errors);
        Assert.Equal(26, pv.Check.Total);   // 60 dòng đã cắt, dòng không có tồn cuối bị bỏ theo luật nạp
        Assert.True(pv.Check.Kg > 0);
    }

    [Fact]
    public void Ton_theo_vi_tri_doc_dung_hai_duong_doc_cho_cung_ket_qua()
    {
        var fast = _s.ViTri.ReadFile(F(ViTri)); var slow = _s.ViTri.ReadFileClosedXml(F(ViTri));
        Assert.Equal(60, fast.Rows.Count);
        Assert.Equal(fast.Rows.Count, slow.Rows.Count);
        for (var i = 0; i < fast.Rows.Count; i++)
        {
            Assert.Equal(slow.Rows[i].Ma, fast.Rows[i].Ma); Assert.Equal(slow.Rows[i].Vt, fast.Rows[i].Vt);
            Assert.Equal(slow.Rows[i].Sl, fast.Rows[i].Sl, 6);
        }
    }

    [Fact]
    public void Ton_kho_gui_xls_doc_dung_so_goc_va_ngay()
    {
        var pv = _s.Gui.Preview(F(Gui));
        Assert.NotNull(pv.Extracted);
        Assert.Empty(pv.Check.Errors);
        Assert.Equal(40, pv.Extracted!.Rows.Count);
        Assert.All(pv.Extracted.Rows, r => Assert.True(r.MaHang.Trim().Length > 0));
        Assert.True(pv.Extracted.Rows.Sum(r => r.TrongLuong) > 0);
    }

    [Fact]
    public void Ke_toan_doc_ra_dong_ma_hang_va_cac_sheet_con_du()
    {
        var rows = KiemKeService.ReadKeToanFile(F(KeToan));
        Assert.True(rows.Count >= 80, "ít dòng: " + rows.Count);
        Assert.All(rows, r => Assert.True(r.Ma.Length > 0));
        // KIỆN, GÓI = số lượng · NET = trọng lượng 1 kiện / gói · SLKG = tổng kg (= NET × số kiện)
        var a = rows.First(r => r.Sl == "90");
        Assert.Equal("0.75", a.Tl); Assert.Equal("67.5", a.Net);
        var set = KiemKeCore.MakeKeToan(rows);
        Assert.Equal(67.5, set.Map[KiemKeCore.NormKey(a.Ma)].Kg);
        Assert.Equal(90, set.Map[KiemKeCore.NormKey(a.Ma)].Kien);
        var (book, names) = KhoLanh.Core.CuoiKy.CkService.ReadExcel(F(KeToan));
        foreach (var n in new[] { "Nhap lieu", "NXT", "DMVT" }) Assert.Contains(n, names);
        Assert.True(book["Nhap lieu"].Count >= 90);
    }

    // ---------- bộ đọc nhanh phải cho CÙNG kết quả với ClosedXML (chữ hiển thị)
    [Theory]
    [InlineData(AnAn)] [InlineData(ViTri)] [InlineData(KeToan)]
    public void Bo_doc_nhanh_va_ClosedXml_cho_cung_ket_qua(string name)
    {
        var a = SheetText.ReadXlsxFast(F(name)); var b = SheetText.ReadClosedXml(F(name));
        Assert.Equal(b.SheetNames, a.SheetNames);
        foreach (var sh in a.SheetNames)
        {
            Assert.Equal(b.Sheets[sh].Count, a.Sheets[sh].Count);
            for (var i = 0; i < a.Sheets[sh].Count; i++)
                Assert.True(b.Sheets[sh][i].Select(x => x ?? "").SequenceEqual(a.Sheets[sh][i].Select(x => x ?? "")), $"{name}/{sh} dòng {i + 1} khác nhau");
        }
    }

    // ---------- nạp nhầm file: phải báo rõ, không im lặng nạp bậy, không văng lỗi lạ
    [Fact]
    public void Nap_nham_file_van_bao_loi_ro_rang()
    {
        var vt = _s.AnAn.Preview(F(ViTri));                // tồn vị trí vào An An
        Assert.NotEmpty(vt.Check.Errors);
        var aa = _s.Gui.Preview(F(AnAn));                  // An An vào Tồn kho gửi
        Assert.Null(aa.Extracted); Assert.NotEmpty(aa.Check.Errors);
        Assert.ThrowsAny<Exception>(() => KiemKeService.ReadGuiFile(F(AnAn)));   // phải là lỗi có nghĩa
        var ex = Record.Exception(() => KiemKeService.ReadGuiFile(F(AnAn)));
        Assert.IsType<BusinessException>(ex);
    }

    // ---------- file đang mở ở Excel (khóa không cho ghi) vẫn phải đọc được ở MỌI đường đọc
    [Fact]
    public void File_dang_mo_o_Excel_van_doc_duoc_o_moi_module()
    {
        var kt = Copy(KeToan); var aa = Copy(AnAn); var vt = Copy(ViTri); var gu = Copy(Gui);
        using var l1 = new FileStream(kt, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var l2 = new FileStream(aa, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var l3 = new FileStream(vt, FileMode.Open, FileAccess.Read, FileShare.Read);
        using var l4 = new FileStream(gu, FileMode.Open, FileAccess.Read, FileShare.Read);
        Assert.NotEmpty(KiemKeService.ReadKeToanFile(kt));
        Assert.Equal(26, _s.AnAn.Preview(aa).Check.Total);
        Assert.Equal(60, _s.ViTri.ReadFile(vt).Rows.Count);
        Assert.Equal(40, _s.Gui.Preview(gu).Extracted!.Rows.Count);
        Assert.NotEmpty(KhoLanh.Core.CuoiKy.CkService.ReadExcel(kt).Names);
        Assert.NotEmpty(WorkbookIo.OpenXlsx(kt).Worksheets);
        foreach (var sh in SheetText.Read(aa).SheetNames) Assert.NotEmpty(GuiRaw.ReadRaw(aa, sh, SheetText.Read(aa)));
    }

    // ---------- lỗi cũ: xlsx dạng "Strict Open XML" ra 0 sheet mà không báo gì
    private string Strict(string name)
    {
        var src = F(name); var dst = Path.Combine(_dir, "strict-" + name);
        using (var zin = ZipFile.OpenRead(src)) using (var fs = File.Create(dst)) using (var zout = new ZipArchive(fs, ZipArchiveMode.Create))
            foreach (var e in zin.Entries)
            {
                using var rs = e.Open(); using var ms = new MemoryStream(); rs.CopyTo(ms);
                var bytes = ms.ToArray();
                if (e.FullName is "xl/workbook.xml" or "xl/_rels/workbook.xml.rels")
                    bytes = System.Text.Encoding.UTF8.GetBytes(System.Text.Encoding.UTF8.GetString(bytes)
                        .Replace("http://schemas.openxmlformats.org/officeDocument/2006/relationships", "http://purl.oclc.org/ooxml/officeDocument/relationships"));
                var o = zout.CreateEntry(e.FullName); using var os = o.Open(); os.Write(bytes);
            }
        return dst;
    }

    [Fact]
    public void Xlsx_Strict_khong_con_ra_0_sheet_lang_le()
    {
        var p = Strict(AnAn);
        var b = SheetText.Read(p);
        Assert.Equal(new[] { "Sheet" }, b.SheetNames);
        Assert.Equal(63, b.Sheets["Sheet"].Count);
        var pv = _s.AnAn.Preview(p); Assert.Equal(26, pv.Check.Total);   // 60 dòng đã cắt, dòng không có tồn cuối bị bỏ theo luật nạp
        Assert.Equal(60, _s.ViTri.ReadFile(Strict(ViTri)).Rows.Count);
    }

    [Fact]
    public void Doc_nhanh_nem_loi_khi_khong_thay_sheet_de_noi_goi_roi_ve_ClosedXml()
    {
        var p = Path.Combine(_dir, "hong.xlsx");
        using (var fs = File.Create(p)) using (var z = new ZipArchive(fs, ZipArchiveMode.Create))
        {
            using (var w = new StreamWriter(z.CreateEntry("xl/workbook.xml").Open())) w.Write("<workbook xmlns=\"http://schemas.openxmlformats.org/spreadsheetml/2006/main\"><sheets/></workbook>");
        }
        Assert.Throws<InvalidDataException>(() => SheetText.ReadXlsxFast(p));
    }

    // ---------- GuiRaw: mở một lần, không nuốt lỗi
    [Fact]
    public void GuiRaw_mo_mot_lan_cho_nhieu_sheet_va_bao_khi_roi_ve_bang_chu()
    {
        var book = SheetText.Read(F(KeToan));
        using var h = GuiRaw.Open(F(KeToan));
        Assert.NotNull(h.Wb); Assert.Null(h.Error);
        var warns = new List<string>();
        var a = GuiRaw.ReadRaw(F(KeToan), "NXT", book, h, warns.Add); var b = GuiRaw.ReadRaw(F(KeToan), "DMVT", book, h, warns.Add);
        Assert.NotEmpty(a); Assert.NotEmpty(b); Assert.Empty(warns);
        // sheet không có trong workbook → rơi về bảng chữ NHƯNG phải báo
        book.Sheets["Ma"] = new() { new[] { "x" } }; book.SheetNames.Add("Ma");
        var c = GuiRaw.ReadRaw(F(KeToan), "Ma", book, h, warns.Add);
        Assert.Single(c); Assert.Single(warns);
        // file không mở được → báo, không văng lỗi
        var bad = Path.Combine(_dir, "bad.xlsx"); File.WriteAllText(bad, "khong phai xlsx");
        var w2 = new List<string>(); var r = GuiRaw.ReadRaw(bad, "Sheet", new SheetText.Book { SheetNames = { "Sheet" }, Sheets = { ["Sheet"] = new() { new[] { "a" } } } }, null, w2.Add);
        Assert.Single(r); Assert.Single(w2);
    }
}
