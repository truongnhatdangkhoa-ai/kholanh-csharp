using Xunit;
using ClosedXML.Excel;
using KhoLanh.Core.KiemKe;

namespace KhoLanh.Core.Tests;

/// <summary>1.539: bản in kiểm tra Tồn kiểm kê, mã rút gọn.</summary>
public class TonKkIn539Tests
{
    private static TonKkIn.Dong D(string vt, string ma, string tl, string sl) => new(vt, ma, "", tl, sl, "", "", "");
    private static string Tag(string ma, string _) => ma.StartsWith("VRHL") ? "BTP " + ma.Substring(14, 2).TrimStart('0') + "/" + ma.Substring(16, 2) : "";

    [Fact]
    public void Khac_trong_luong_khong_them_duoi_trung_trong_luong_thi_them()
    {
        const string E1 = "VRHLBTNXXXR001315IME1", F1 = "VRHLBTNXXXR001315IMF1", I1 = "VRHLITNXXXR001315IME1";
        string T(string m, string t) => Tag(m, t).Length > 0 ? "BTP 13/15" : "";
        Assert.Equal(new[] { "BTP 13/15", "BTP 13/15" }, TonKkIn.RutGon(new[] { D("", E1, "10.80", "1"), D("", F1, "12.60", "1") }, T));
        Assert.Equal(new[] { "BTP 13/15 · IME1", "BTP 13/15 · IMF1" }, TonKkIn.RutGon(new[] { D("", E1, "10.80", "1"), D("", F1, "10.8", "1") }, T));
        Assert.Equal(new[] { E1, I1 }, TonKkIn.RutGon(new[] { D("", E1, "9", "1"), D("", I1, "9", "1") }, T));   // cùng cả đuôi → mã đầy đủ
        Assert.Equal(new[] { "TPC123", "" }, TonKkIn.RutGon(new[] { D("", "TPC123", "1", "1"), D("", "", "", "") }, T));
    }

    [Fact]
    public void File_in_xep_theo_vi_tri_khong_gop_dong_vua_mot_trang_ngang()
    {
        const string A = "VRHLBTNXXXR001315IME1";
        var f = Path.Combine(Path.GetTempPath(), "in539_" + Guid.NewGuid().ToString("N") + ".xlsx");
        try
        {
            TonKkIn.Write(f, "T", "S", new[] { D("", A, "10.80", "3"), D("TG4.K.10.1.1", A, "10.80", "1,200"), D("TG4.K.02.2.2", A, "10.80", "2"), D("TG4.K.02.2.2", A, "10.80", "2") }, (_, _) => "BTP 13/15");
            using var wb = new XLWorkbook(f); var ws = wb.Worksheet(1);
            Assert.Equal(new[] { "TG4.K.02.2.2", "TG4.K.02.2.2", "TG4.K.10.1.1", "" }, Enumerable.Range(4, 4).Select(r => ws.Cell(r, 1).GetString()));
            Assert.Equal("BTP 13/15", ws.Cell(4, 2).GetString()); Assert.Equal(1207, ws.Cell(8, 4).GetDouble());
            Assert.Equal(1, ws.PageSetup.PagesWide); Assert.Equal(XLPageOrientation.Portrait, ws.PageSetup.PageOrientation);
            Assert.Equal(A, wb.Worksheet("Mã đầy đủ").Cell(2, 2).GetString());
        }
        finally { try { File.Delete(f); } catch { } }
    }
}
