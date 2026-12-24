using KhoLanh.Core.Entry;
using KhoLanh.Core.GiaCong;
using KhoLanh.Core.Grid;
using KhoLanh.Core.SoDo;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.486: cột Loại nhập ở trang Gia công, lấy theo Tồn vị trí (số RO đầu Lô).</summary>
public class LoaiNhapGiaCong486Tests
{
    private static string Loai(string lo) => lo.StartsWith("5RO-1") ? "Nhập khẩu" : lo.StartsWith("5RO-2") ? "Nhập sản xuất" : "";

    private static Dictionary<string, Pos> Ton(params (string Vt, string Ma, string Hd, string Lo)[] rows)
    {
        var d = new Dictionary<string, Pos>(StringComparer.Ordinal);
        foreach (var r in rows)
        {
            var p = Parse(r.Vt)!; if (!d.TryGetValue(p.Code, out var x)) d[p.Code] = x = new Pos { Code = p.Code };
            x.It.Add(new Item { Ma = r.Ma, Ten = $"Tôm HLSO - CKQ - {r.Hd}", Lo = r.Lo, Sl = 60, Tl = 10.8 });
        }
        return d;
    }

    [Fact]
    public void Trang_cu_them_cot_sau_Ngay_nhap_khoa_cu_giu_nguyen()
    {
        var moi = EntryService.GiaCongTpl.Columns;
        var i = moi.FindIndex(c => c.Header == "Loại nhập");
        Assert.Equal("Ngày nhập", moi[i - 1].Header);
        var cu = moi.Where(c => c.Header != "Loại nhập").ToList();
        var up = EntryService.UpgradeGiaCong(cu);
        Assert.Equal(moi.Select(c => (c.Key, c.Header)), up.Select(c => (c.Key, c.Header)));
        Assert.Equal(up.Count, EntryService.UpgradeGiaCong(up).Count);
        Assert.Equal(up.Count, up.Select(c => c.Key).Distinct().Count());
    }

    [Fact]
    public void Lay_theo_vi_tri_ma_hang_khong_doan_khi_nhieu_loai()
    {
        var t = Ton(("TG2.F.09.4.2", "AAA", "HD1", "5RO-100001 x"), ("TG2.F.09.4.2", "AAA", "HD2", "5RO-200001 x"), ("TG2.F.09.4.3", "AAA", "HD1", "5RO-100002"), ("TG2.F.09.4.4", "AAA", "HD1", "không RO"));
        string L(string vt, string hd) => SoDoChon.LoaiNhapCua(t, Loai, vt, "AAA", "CKQ", hd);
        Assert.Equal("Nhập khẩu", L("TG2.F.09.4.2", "HD1"));
        Assert.Equal("Nhập sản xuất", L("TG2.F.09.4.2", "HD2"));
        Assert.Equal("", L("TG2.F.09.4.2", ""));
        Assert.Equal("Nhập khẩu", L("TG2.F.09.4.2, TG2.F.09.4.3", "HD1"));
        Assert.Equal("", L("TG2.F.09.4.3, TG2.F.09.4.4", "HD1"));
        Assert.Equal("", L("TG2.F.09.5.1", "HD1"));
    }

    [Fact]
    public void Dien_tu_so_do_va_tu_ton_An_An()
    {
        var cols = EntryService.GiaCongTpl.Columns; var ln = cols.FindIndex(c => c.Header == "Loại nhập");
        var cot = SoDoChon.Cot.Of(cols.Select(c => c.Header)); Assert.Equal(ln, cot.Ln);
        KkRow R(string lo) => new() { Code = "TG2.F.09.4.2", Known = true, Ma = "AAA", Ten = "Tôm - CKQ - HD1", Lo = lo, Sl0 = 60, Tl = 10.8 };
        Assert.Contains((ln, "Nhập khẩu"), SoDoChon.Cells(cot, R("5RO-100001"), (_, _) => "", Loai));
        Assert.Contains((ln, ""), SoDoChon.Cells(cot, R(""), (_, _) => "", Loai));   // lấy lại hàng khác lên dòng cũ → không giữ loại cũ
        var rows = GcNxt.RowsFromSrc(new[] { new GcLive("AAA", "Tôm", "31/40", "CKQ", "HD1", "TG2.F.09.4.2", 60, 648) }, GiaCongCore.Nl, cols, DateTime.Today, _ => "Nhập khẩu");
        Assert.Equal("Nhập khẩu", GcNxt.Rows("p", "Trang", cols, rows)[0].LoaiNhap);
        Assert.Equal(GiaCongCore.Nl, GcNxt.Rows("p", "Trang", cols, rows)[0].Loai);
    }

    [Fact]
    public void Bao_cao_Tong_cot_dau_la_Loai_nhap_khac_loai_thi_tach_dong()
    {
        GcRow R(int row, string loai, string nhap, double sl) => new("p", "Trang", row, loai, "TG2.F.09.4." + row, "AAA", "31/40", 10, sl, 0, sl, "05/12/2026", "", "", "HD1", "", "CKQ", "", nhap);
        using var ms = new MemoryStream(GcBaoCaoXlsx.Build(new[] { R(1, GiaCongCore.Nl, "Nhập khẩu", 60), R(2, GiaCongCore.Nl, "nhập khẩu ", 40), R(3, GiaCongCore.Nl, "Nhập nội địa", 5), R(4, GiaCongCore.Tp, "Nhập khẩu", 7) }, new DateTime(2026, 12, 24)));
        using var wb = new ClosedXML.Excel.XLWorkbook(ms); var t = wb.Worksheet("Tổng");
        Assert.Equal(("Loại nhập", "Ngày nhập"), (t.Cell("A4").GetString(), t.Cell("B4").GetString()));
        Assert.Equal(new[] { ("Nhập khẩu", 100.0), ("Nhập nội địa", 5.0) }, Enumerable.Range(5, 2).Select(r => (t.Cell(r, 1).GetString(), t.Cell(r, 6).GetDouble())));
        Assert.Equal(105, t.Cell("F7").CachedValue.GetNumber());
        Assert.Equal(("LSX", "HD1"), (t.Cell("A10").GetString(), t.Cell("A11").GetString())); Assert.True(t.Range("A10:C10").IsMerged());
    }
}
