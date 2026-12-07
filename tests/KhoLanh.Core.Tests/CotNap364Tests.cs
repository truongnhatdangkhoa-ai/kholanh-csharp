using ClosedXML.Excel;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.ViTri;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>
/// 1.364: nhận cột file nạp theo tên cho Tồn kho An An / gửi / vị trí / Kế toán — dùng 4 file THẬT đã ẩn danh (Data/files):
/// đổi tên 1 cột bắt buộc → báo thiếu + gợi ý → «Nhận» (lưu tên gọi khác) → đọc lại ra ĐÚNG số liệu như file gốc; file đúng mẫu không bị đổi gì.
/// </summary>
public class CotNap364Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-cn-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public CotNap364Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static string F(string name) => Path.Combine(AppContext.BaseDirectory, "Data", "files", name);

    /// <summary>Chép file thật sang thư mục tạm, đổi ô tiêu đề «cũ» (so theo khóa) thành «mới».</summary>
    private string Doi(string file, string cu, string moi, string? sheet = null)
    {
        var p = Path.Combine(_dir, Guid.NewGuid().ToString("N")[..6] + "-" + file);
        File.Copy(F(file), p, true);
        using var wb = new XLWorkbook(p);
        var done = false;
        foreach (var ws in wb.Worksheets.Where(w => sheet is null || w.Name == sheet))
        {
            for (var r = 1; r <= 40 && !done; r++)
                foreach (var c in ws.Row(r).CellsUsed())
                    if (MauFile.Key(c.GetFormattedString()) == MauFile.Key(cu)) { c.Value = moi; done = true; break; }
            if (done) break;
        }
        Assert.True(done, "không thấy ô tiêu đề " + cu);
        wb.Save();
        return p;
    }

    /// <summary>Đổi chữ của 1 ô chuỗi nội tuyến (inlineStr) trong sheet xlsx — ClosedXML không ghi lại được file này (bộ lọc tự động lạ).</summary>
    private string DoiO(string file, string sheetXml, string cell, string moi)
    {
        var p = Path.Combine(_dir, Guid.NewGuid().ToString("N")[..6] + "-" + file);
        File.Copy(F(file), p, true);
        using var z = System.IO.Compression.ZipFile.Open(p, System.IO.Compression.ZipArchiveMode.Update);
        var e = z.GetEntry(sheetXml)!; string x;
        using (var rd = new StreamReader(e.Open())) x = rd.ReadToEnd();
        var re = new System.Text.RegularExpressions.Regex("(<c r=\"" + cell + "\"[^>]*><is><t>)[^<]*(</t>)");
        Assert.True(re.IsMatch(x), "không thấy ô " + cell);
        x = re.Replace(x, "${1}" + moi + "${2}", 1); e.Delete();
        using var w = new StreamWriter(z.CreateEntry(sheetXml).Open()); w.Write(x);
        return p;
    }

    [Fact]
    public void Goi_y_cot_giong_nhat_va_nho_ten_goi_khac()
    {
        var heads = new[] { "Mã hàng hóa", "Tên hàng", "Đặc tính", "Size", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng", "Ghi chú" };
        var t = CotNap.ThieuCot(heads, MauFile.BatBuocAnAn);
        var ma = Assert.Single(t);
        Assert.Equal("Mã hàng", ma.Label); Assert.Equal("Mã hàng hóa", ma.Header);
        Assert.Contains("Ghi chú", CotNap.CotConLai(heads, MauFile.BatBuocAnAn));
        CotNap.Them(_s.Lan, AnAnStore.Db, "Mã hàng", "Mã hàng hóa");
        var al = CotNap.Doc(_s.Lan, AnAnStore.Db);
        Assert.Empty(CotNap.ThieuCot(heads, MauFile.BatBuocAnAn, al));
        CotNap.Bo(_s.Lan, AnAnStore.Db, "Mã hàng");
        Assert.Empty(CotNap.Doc(_s.Lan, AnAnStore.Db));
    }

    [Fact]
    public void Ton_An_An_doi_ten_cot_Ma_hang_nhan_lai_ra_dung_so_lieu()
    {
        var goc = _s.AnAn.Preview(F("ton-an-an.xlsx"));
        var p = Doi("ton-an-an.xlsx", "Mã hàng", "Mã SP nội bộ");
        var lech = _s.AnAn.Preview(p);
        Assert.NotEmpty(CotNap.ThieuCot(lech.Prepared.Headers, MauFile.BatBuocAnAn));   // app biết đang thiếu
        CotNap.Them(_s.Lan, AnAnStore.Db, "Mã hàng", "Mã SP nội bộ");
        var ok = _s.AnAn.Preview(p);
        Assert.Empty(CotNap.ThieuCot(ok.Prepared.Headers, MauFile.BatBuocAnAn));
        Assert.Equal(goc.Check.Total, ok.Check.Total); Assert.Equal(goc.Check.Items, ok.Check.Items); Assert.Equal(goc.Check.Kg, ok.Check.Kg, 6);
        Assert.Empty(ok.Check.Errors);
    }

    [Fact]
    public void Ton_vi_tri_thieu_cot_bao_kem_tieu_de_roi_nhan_lai_ra_60_dong()
    {
        var p = Doi("ton-vi-tri.xlsx", "Vị trí", "Khu vực lưu");
        var ex = Assert.Throws<CotThieuException>(() => _s.ViTri.ReadFile(p));
        Assert.Contains("Khu vực lưu", ex.Headers);
        Assert.Equal("Vị trí", CotNap.ThieuCot(ex.Headers, MauFile.BatBuocViTri).Single(x => x.Label == "Vị trí").Label);
        CotNap.Them(_s.Lan, ViTriService.Db, "Vị trí", "Khu vực lưu");
        var f = _s.ViTri.ReadFile(p); var goc = _s.ViTri.ReadFile(F("ton-vi-tri.xlsx"));
        Assert.Equal(60, f.Rows.Count);
        for (var i = 0; i < f.Rows.Count; i++) { Assert.Equal(goc.Rows[i].Vt, f.Rows[i].Vt); Assert.Equal(goc.Rows[i].Sl, f.Rows[i].Sl, 6); }
    }

    [Fact]
    public void Ke_toan_doi_ten_cot_Ma_hang_nhan_lai_ra_cung_so_dong()
    {
        var goc = KiemKeService.ReadKeToanFile(F("ke-toan.xlsx"));
        var p = DoiO("ke-toan.xlsx", "xl/worksheets/sheet4.xml", "D3", "Mã nội bộ XYZ");
        var ex = Assert.Throws<CotThieuException>(() => _s.KiemKe.ReadKeToan(p));
        Assert.Contains("Mã nội bộ XYZ", ex.Headers);
        CotNap.Them(_s.Lan, KiemKeService.Db, "Mã hàng", "Mã nội bộ XYZ");
        var rows = _s.KiemKe.ReadKeToan(p);
        Assert.Equal(goc.Count, rows.Count);
        Assert.Equal(goc.Select(r => r.Ma), rows.Select(r => r.Ma));
    }

    [Fact]
    public void Ton_kho_gui_doi_ten_o_tieu_de_duoc_dua_ve_ten_chuan()
    {
        var raw = _s.Gui.Preview(F("ton-gui-kho.xls")).Raw;
        static string T(object? x) => (Convert.ToString(x, System.Globalization.CultureInfo.InvariantCulture) ?? "").Split('\n')[0].Trim();
        var r = raw.FindIndex(row => row.Any(c => MauFile.Key(T(c)) == "mahang"));
        Assert.True(r >= 0, "không thấy dòng tiêu đề: " + string.Join(" / ", raw.Take(14).Select(x => string.Join("|", x.Select(T).Where(y => y.Length > 0)))));
        var c = Array.FindIndex(raw[r], x => MauFile.Key(T(x)) == "mahang");
        Assert.Empty(CotNap.ThieuCot(MauFile.TieuDeTho(raw), MauFile.BatBuocGui));   // file thật: đủ cột, KHÔNG báo nhầm thiếu
        raw[r][c] = "Mã SP kho gửi\nItem";
        Assert.Contains("Mã hàng", CotNap.ThieuCot(MauFile.TieuDeTho(raw), MauFile.BatBuocGui).Select(x => x.Label));
        CotNap.Them(_s.Lan, TonKhoGui.GuiStore.Db, "Mã hàng", "Mã SP kho gửi");
        Assert.Equal(1, CotNap.Ap(raw, CotNap.Doc(_s.Lan, TonKhoGui.GuiStore.Db), MauFile.BatBuocGui));
        Assert.Equal("Mã hàng", raw[r][c]);
        Assert.Empty(CotNap.ThieuCot(MauFile.TieuDeTho(raw), MauFile.BatBuocGui));
    }

    [Fact]
    public void File_dung_mau_khong_bi_doi_gi_khi_da_co_ten_goi_khac()
    {
        CotNap.Them(_s.Lan, AnAnStore.Db, "Mã hàng", "Mã SP nội bộ");
        var a = _s.AnAn.Preview(F("ton-an-an.xlsx"));
        Assert.Equal(26, a.Check.Total); Assert.Empty(a.Check.Errors);
        Assert.Equal(60, _s.ViTri.ReadFile(F("ton-vi-tri.xlsx")).Rows.Count);
    }
}
