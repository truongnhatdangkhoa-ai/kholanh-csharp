using KhoLanh.Core.Grid;
using Xunit;

namespace KhoLanh.Core.Tests;

public class GridFilterTests
{
    private static readonly string[][] Data =
    {
        new[] { "Tôm thẻ HLSO", "21/11/2026", "1,250.50", "Đông lạnh" },
        new[] { "Tôm sú PD", "22/11/2026", "300", "Đông lạnh" },
        new[] { "Mực ống", "05/10/2026", "0", "" },
        new[] { "Tôm thẻ PTO", "02/01/2025", "-12", "Mát" },
    };
    private static string Cell(int r, int c) => Data[r][c];

    [Fact]
    public void Text_search_ignores_case_and_vietnamese_marks()
    {
        Assert.True(GridFilter.MatchText("Tôm thẻ HLSO", "tom the"));
        Assert.True(GridFilter.MatchText("Đông lạnh", "dong"));
        Assert.True(GridFilter.MatchText("Tôm thẻ HLSO", "hlso   thẻ"));   // nhiều từ, đảo thứ tự
        Assert.False(GridFilter.MatchText("Tôm sú PD", "the"));
        Assert.True(GridFilter.MatchText("bất kỳ", "  "));
    }

    [Fact]
    public void Number_operators()
    {
        Assert.True(GridFilter.MatchText("1,250.50", ">1000"));
        Assert.False(GridFilter.MatchText("300", ">1000"));
        Assert.True(GridFilter.MatchText("0", "<=0"));
        Assert.True(GridFilter.MatchText("-12", "<0"));
        Assert.True(GridFilter.MatchText("300", "=300"));
        Assert.True(GridFilter.MatchText("300", "<>0"));
        Assert.False(GridFilter.MatchText("abc", ">1"));
        Assert.True(GridFilter.MatchText("Mát", "=mat"));                     // = với chữ: bằng đúng
        Assert.False(GridFilter.MatchText("Mát lạnh", "=mat"));
    }

    [Fact]
    public void Numbers_parse_both_styles()
    {
        Assert.True(GridFilter.TryNumber("1,234.5", out var a)); Assert.Equal(1234.5, a);
        Assert.True(GridFilter.TryNumber("1.234,5", out var b)); Assert.Equal(1234.5, b);
        Assert.True(GridFilter.TryNumber("12,5", out var c)); Assert.Equal(12.5, c);
        Assert.True(GridFilter.TryNumber("1,234", out var d)); Assert.Equal(1234, d);
    }

    [Fact]
    public void Rows_combine_columns_and_value_lists()
    {
        var f = new Dictionary<int, ColumnFilter>
        {
            [0] = new() { Text = "tôm" },
            [3] = new() { Allowed = new HashSet<string> { "Đông lạnh" } },
        };
        Assert.Equal(new[] { 0, 1 }, GridFilter.Rows(Data.Length, Cell, f));
        // phân tầng: bỏ qua cột 3 → danh sách của cột 3 chỉ còn giá trị của các dòng "tôm"
        var rows = GridFilter.Rows(Data.Length, Cell, f, skipCol: 3);
        Assert.Equal(new[] { 0, 1, 3 }, rows);
        var tree = GridFilter.BuildTree(rows.Select(r => Cell(r, 3)));
        Assert.Equal(new[] { "Đông lạnh", "Mát" }, tree.Select(n => n.Label));
        Assert.Equal(2, tree[0].Count);
    }

    [Fact]
    public void Blank_values_are_listed_and_filterable()
    {
        var tree = GridFilter.BuildTree(Data.Select(d => d[3]));
        Assert.Equal(GridFilter.Blank, tree[^1].Label);
        var f = new Dictionary<int, ColumnFilter> { [3] = new() { Allowed = new HashSet<string> { GridFilter.Blank } } };
        Assert.Equal(new[] { 2 }, GridFilter.Rows(Data.Length, Cell, f));
    }

    [Fact]
    public void Date_column_is_grouped_year_month_day()
    {
        var tree = GridFilter.BuildTree(Data.Select(d => d[1]));
        Assert.Equal(new[] { "Năm 2026", "Năm 2025" }, tree.Select(n => n.Label));
        Assert.Equal(new[] { "Tháng 10", "Tháng 11" }, tree[0].Children.Select(n => n.Label));
        Assert.Equal(new[] { "21/11/2026", "22/11/2026" }, tree[0].Children[1].Children.Select(n => n.Label));
        Assert.Equal(3, tree[0].Count);
        Assert.Equal(new[] { "05/10/2026", "21/11/2026", "22/11/2026" }, tree[0].Values().OrderBy(x => x));
    }

    [Fact]
    public void Number_column_sorted_by_value()
    {
        var tree = GridFilter.BuildTree(Data.Select(d => d[2]));
        Assert.Equal(new[] { "-12", "0", "300", "1,250.50" }, tree.Select(n => n.Label));
    }

    [Fact]
    public void SuggestValues_ranks_exact_prefix_contains_then_near()
    {
        var cells = new[] { "ABC-12", "XABC12Y", "ABC12", "ABC123", "ABD12", "ZZZ", "ABC12", "", "abc 12 kg" };
        var r = GridFilter.SuggestValues(cells, "abc12");
        Assert.Equal("ABC12", r[0].Value); Assert.Equal(2, r[0].Count);   // trùng hẳn trước (2 dòng)
        Assert.Contains(r.Take(4), x => x.Value == "ABC-12");             // bỏ qua gạch nối
        Assert.Contains(r, x => x.Value == "ABC123" && !x.Near);           // bắt đầu bằng
        Assert.Contains(r, x => x.Value == "XABC12Y" && !x.Near);          // chứa
        Assert.Contains(r, x => x.Value == "ABD12" && x.Near);             // gõ sai 1 ký tự → gần giống, xếp cuối
        Assert.Equal("ABD12", r[^1].Value);
        Assert.DoesNotContain(r, x => x.Value == "ZZZ");
    }

    [Fact]
    public void SuggestValues_skips_operators_empty_and_short_typos()
    {
        var cells = new[] { "100", "200", "AB" };
        Assert.Empty(GridFilter.SuggestValues(cells, ""));
        Assert.Empty(GridFilter.SuggestValues(cells, ">100"));
        Assert.Empty(GridFilter.SuggestValues(cells, "AC"));   // chữ ngắn không đoán gần giống
        Assert.Single(GridFilter.SuggestValues(new[] { "Tôm thẻ" }, "tom the"));
        Assert.Equal(3, GridFilter.SuggestValues(Enumerable.Range(0, 10).Select(i => "M" + i), "m", 3).Count);
    }
}
