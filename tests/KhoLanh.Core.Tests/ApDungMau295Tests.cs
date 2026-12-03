using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.295: Nhập liệu › Mẫu › áp dụng bộ cột mẫu cho các trang đã tạo (thêm cột, đổi chỗ, đổi tên; giữ cột ngoài mẫu).</summary>
public class ApDungMau295Tests
{
    private static List<GridColumn> Cols(params (string k, string h)[] a) => a.Select(x => new GridColumn(x.k, x.h, 100)).ToList();

    [Fact]
    public void Khong_doi_gi_thi_khong_co_thay_doi()
    {
        var c = Cols(("a", "A"), ("b", "B"));
        Assert.Null(EntryService.MergeTemplateColumns(c, Cols(("a", "A"), ("b", "B"))));
    }

    [Fact]
    public void Them_cot_chen_dung_cho_cua_mau_va_giu_cot_ngoai_mau_o_cuoi()
    {
        var page = Cols(("a", "A"), ("b", "B"), ("x", "Cột riêng"));
        var r = EntryService.MergeTemplateColumns(page, Cols(("a", "A"), ("n", "Mới"), ("b", "B")))!.Value;
        Assert.Equal(new[] { "a", "n", "b", "x" }, r.cols.Select(c => c.Key).ToArray());
        Assert.Contains("thêm cột Mới", r.summary);
    }

    [Fact]
    public void Doi_cho_va_doi_ten_giu_kieu_va_cong_thuc_cua_trang()
    {
        var page = new List<GridColumn> { new("a", "A", 100), new("b", "B", 100, "number") { Formula = "=[A]*2" } };
        var tpl = new List<GridColumn> { new("b", "B", 50, "text"), new("a", "Cột A mới", 50) };
        var r = EntryService.MergeTemplateColumns(page, tpl)!.Value;
        Assert.Equal(new[] { "b", "a" }, r.cols.Select(c => c.Key).ToArray());
        Assert.Equal("number", r.cols[0].Type);          // giữ kiểu của trang
        Assert.Equal(100, r.cols[0].Width);
        Assert.Equal("Cột A mới", r.cols[1].Header);
        Assert.Contains("[Cột A mới]", r.cols[0].Formula); // công thức đổi theo tên mới
        Assert.Contains("đổi chỗ", r.summary);
    }

    [Fact]
    public void Cot_mau_da_bo_khong_xoa_khoi_trang()
    {
        var page = Cols(("a", "A"), ("b", "B"));
        var r = EntryService.MergeTemplateColumns(page, Cols(("a", "A"), ("c", "C")))!.Value;
        Assert.Equal(new[] { "a", "c", "b" }, r.cols.Select(c => c.Key).ToArray());
    }
}
