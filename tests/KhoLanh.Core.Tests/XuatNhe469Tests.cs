using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.469 — xuất Excel nhẹ hơn: sheet dựng lúc ghi rồi bỏ khỏi bộ nhớ, đặc tính Kho gửi tra theo chỉ mục; kết quả không đổi.</summary>
public class XuatNhe469Tests
{
    private static byte[] Bytes(XlsxOut x)
    {
        var f = Path.Combine(Path.GetTempPath(), "kl469-" + Guid.NewGuid().ToString("N") + ".xlsx");
        try { x.Save(f); return File.ReadAllBytes(f); } finally { try { File.Delete(f); } catch { } }
    }
    private static Dictionary<string, string> Parts(byte[] b)
    {
        using var z = new System.IO.Compression.ZipArchive(new MemoryStream(b));
        return z.Entries.ToDictionary(e => e.FullName, e => { using var r = new StreamReader(e.Open()); return r.ReadToEnd(); });
    }

    [Fact]
    public void Sheet_dung_sau_ghi_y_nhu_dung_san_va_nha_bo_nho()
    {
        static void Fill(XlsxOut.Sheet s)
        {
            s.Aoa.Add(new object?[] { "Tên", "Số kiện" }); for (var i = 0; i < 30; i++) s.Aoa.Add(new object?[] { "a" + i, i * 1.5 });
            for (var r = 0; r < 31; r++) for (var c = 0; c < 2; c++) s.Set(r, c, new XlsxOut.St(r == 0, NumFmt: c == 1 ? "#,##0.00" : null));
            s.AutoFilter = (0, 0, 1);
        }
        var san = new XlsxOut(); var sau = new XlsxOut(); var dung = 0;
        foreach (var n in new[] { "Một", "Hai" })
        {
            var a = new XlsxOut.Sheet { Name = n }; Fill(a); san.Sheets.Add(a);
            sau.Sheets.Add(XlsxOut.Sheet.DungSau(n, s => { dung++; Fill(s); }));
        }
        Assert.Equal(0, dung);
        var p = Parts(Bytes(san));
        Assert.Equal(p, Parts(Bytes(sau))); Assert.Equal(2, dung);
        Assert.Equal(p, Parts(Bytes(sau))); Assert.Equal(4, dung);   // đã nhả → ghi lần hai thì dựng lại, vẫn đúng
    }

    [Fact]
    public void Dac_tinh_nhap_tay_lay_dong_khop_dau_tien_va_theo_kip_khi_bang_doi()
    {
        var d = new GuiData();
        d.DtManual.Add(("x", "083.EU")); d.DtManual.Add(("x", "83.MKS")); d.DtManual.Add(("x", "khong-cham")); d.DtManual.Add(("x", "A1.HQ")); d.DtManual.Add(("x", " ")); d.DtManual.Add(("x", "A1.EU"));
        Assert.Equal("083.EU", d.MatchManual("83"));    // so theo số: dòng đầu tiên trong bảng
        Assert.Equal("083.EU", d.MatchManual("0083"));
        Assert.Equal("A1.HQ", d.MatchManual(" A1 "));
        Assert.Null(d.MatchManual("a1")); Assert.Null(d.MatchManual("khong-cham")); Assert.Null(d.MatchManual(""));
        d.DtManual.Add(("x", "7.EU")); Assert.Equal("7.EU", d.MatchManual("007"));
        d.DtManual = new() { ("x", "83.NHẬT") }; Assert.Equal("83.NHẬT", d.MatchManual("83")); Assert.Null(d.MatchManual("A1"));
    }

    [Fact]
    public void Bao_cao_tinh_san_het_hieu_luc_khi_du_lieu_doi()
    {
        var d = new AnAnData { Headers = AnAnData.RequiredColumns.ToList(), Rows = new() { AnAnData.RequiredColumns.Select(_ => "1").ToArray() } };
        d.Invalidate(); Assert.False(d.BaoCaoNong);
        d.LamNongBaoCao(); Assert.True(d.BaoCaoNong);
        d.Invalidate(); Assert.False(d.BaoCaoNong);
    }
}
