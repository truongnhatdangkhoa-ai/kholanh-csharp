using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.62: công thức Excel, tự điền theo mã hàng (gõ / dán nhiều dòng), ngày tạo dòng, màu ô.</summary>
public class EntryRulesTests
{
    private sealed class Row : CongThuc.IRow
    {
        private readonly Dictionary<string, string> _d; private readonly string[] _cols;
        public Row(params (string h, string v)[] cells) { _d = cells.ToDictionary(c => c.h, c => c.v); _cols = cells.Select(c => c.h).ToArray(); }
        public string? ByName(string header) => _d.FirstOrDefault(kv => string.Equals(kv.Key, header, StringComparison.OrdinalIgnoreCase)).Value;
        public string? ByIndex(int col) => col >= 0 && col < _cols.Length ? _d[_cols[col]] : null;
    }

    [Fact]
    public void Formulas_like_excel()
    {
        var row = new Row(("Số lượng", "12"), ("Trọng lượng", "10,8"), ("Mã", "abc"), ("Trống", ""));
        Assert.Equal("129.6", CongThuc.Eval("=[Số lượng]*[Trọng lượng]", row));
        Assert.Equal("129.6", CongThuc.Eval("=A1*B1", row));                    // chữ cột như Excel, số dòng bỏ qua
        Assert.Equal("22.8", CongThuc.Eval("=SUM(A, B, D)", row));
        Assert.Equal("130", CongThuc.Eval("=ROUND(A*B; 0)", row));              // dấu ; kiểu Excel tiếng Việt
        Assert.Equal("lớn", CongThuc.Eval("=IF([Số lượng]>10,\"lớn\",\"nhỏ\")", row));
        Assert.Equal("ABC-12", CongThuc.Eval("=UPPER(C)&\"-\"&A", row));
        Assert.Equal("#DIV/0!", CongThuc.Eval("=A/0", row));
        Assert.Equal("0", CongThuc.Eval("=IFERROR(A/0,0)", row));
        Assert.Equal("#NAME?", CongThuc.Eval("=FOO(A)", row));
        Assert.Equal("#REF!", CongThuc.Eval("=[Không có]+1", row));
        Assert.Equal("6", CongThuc.Eval("=2+2^2*1-0%", row));
        Assert.Equal("", CongThuc.Eval("=A*D", row));                       // thiếu số → để trống, không ghi 0
        Assert.Equal("12", CongThuc.Eval("=A+D", row));
        Assert.Equal("TRUE", CongThuc.Eval("=AND(A>1, NOT(D<>\"\"))", row));
        Assert.Equal("ab", CongThuc.Eval("=LEFT(C,2)", row));
        Assert.Equal("2", CongThuc.Eval("=MOD(12,5)", row));
        Assert.NotNull(CongThuc.Check("=SUM(A,"));
        Assert.Null(CongThuc.Check("=[Số lượng]*[Trọng lượng]"));
    }

    private static List<GridColumn> KiemKe() => EntryService.BuiltIn.First(t => t.Id == "kiem-ke").Columns.Select(c => c.Clone()).ToList();

    private static readonly Dictionary<string, EntryRules.Info> Cat = new()
    {
        ["MA1"] = new("Tôm 1", "16/20", "10.8"), ["MA2"] = new("Tôm 2", "21/25", "2"),
    };
    private static EntryRules.Info? Look(string m) => Cat.GetValueOrDefault(m.Trim().ToUpperInvariant());

    private static GridModel Model(List<GridColumn> cols, DateTime today)
    {
        var m = new GridModel();
        m.Load(cols, Array.Empty<string[]>());
        foreach (var c in m.Columns) c.ReadOnly = c.Formula.Length > 0;
        m.Derive = ch => EntryRules.Derive(m.Columns, m.Get, ch, Look, today);
        return m;
    }

    [Fact]
    public void Go_so_dac_tinh_1_den_83_tu_dien_ky_hieu_289()
    {
        var cols = KiemKe(); var dt = cols.FindIndex(c => c.Header == "Đặc tính");
        var cells = new Dictionary<(int, int), string> { [(0, dt)] = "77" };
        string Get(int r, int c) => cells.TryGetValue((r, c), out var v) ? v : "";
        var res = EntryRules.Derive(cols, Get, new[] { (0, dt, "", "77") }, _ => null, new DateTime(2026, 12, 3), _ => null);
        var exp = KhoLanh.Core.PhieuKho.CargoCore.KsLabel(KhoLanh.Core.PhieuKho.CargoCore.KsRule(77));
        Assert.NotEmpty(exp); Assert.NotEqual("77", exp);
        Assert.Contains((0, dt, exp), res);
        // chữ thường / số ngoài 1–83 giữ nguyên
        cells[(0, dt)] = "23.MKS";
        Assert.DoesNotContain(EntryRules.Derive(cols, Get, new[] { (0, dt, "", "23.MKS") }, _ => null, new DateTime(2026, 12, 3), _ => null), x => x.c == dt);
        cells[(0, dt)] = "99";
        Assert.DoesNotContain(EntryRules.Derive(cols, Get, new[] { (0, dt, "", "99") }, _ => null, new DateTime(2026, 12, 3), _ => null), x => x.c == dt);
    }

    [Fact]
    public void Lo_tu_dien_nam_day_du()
    {
        var today = new DateTime(2026, 11, 26);
        Assert.Equal("22.05.2026 L16", EntryRules.NormLo("22.05 L16", today));          // không gõ năm → năm hiện tại
        Assert.Equal("22.05.2025 L16", EntryRules.NormLo("22.05.25 L16", today));       // năm 2 số
        Assert.Equal("L3 02.05.2025", EntryRules.NormLo("L3 2/5/25", today));
        Assert.Equal("22.05.2024", EntryRules.NormLo("22-05-2024", today));
        Assert.Equal("25.12.2025 L1", EntryRules.NormLo("25.12 L1", today));             // ngày còn ở tương lai → năm trước
        Assert.Equal("L16", EntryRules.NormLo("L16", today));                            // không có ngày → giữ nguyên
        Assert.Equal("32.05 L1", EntryRules.NormLo("32.05 L1", today));                  // ngày sai → giữ nguyên
        // gõ vào ô Lô của trang kiểm kê → ô tự đổi
        var cols = KiemKe(); var lo = cols.FindIndex(c => c.Header == "Lô");
        var cells = new Dictionary<(int, int), string> { [(0, 1)] = "MA", [(0, lo)] = "22.05 L16" };
        string Get(int r, int c) => cells.TryGetValue((r, c), out var v) ? v : "";
        var res = EntryRules.Derive(cols, Get, new[] { (0, lo, "", "22.05 L16") }, _ => null, today, _ => null);
        Assert.Contains((0, lo, "22.05.2026 L16"), res);
    }

    [Fact]
    public void Kiem_ke_go_lo_thi_dac_tinh_lay_theo_ket_qua_khang_sinh()
    {
        var cols = KiemKe();
        int lo = cols.FindIndex(c => c.Header == "Lô"), dt = cols.FindIndex(c => c.Header == "Đặc tính"), gc = cols.FindIndex(c => c.Header == "Ghi chú");
        Assert.True(lo >= 0 && dt == lo + 1 && gc == dt + 1);
        var cells = new Dictionary<(int, int), string> { [(0, 1)] = "VRHLBTNXECR00162IMA1" };
        string Get(int r, int c) => cells.TryGetValue((r, c), out var v) ? v : "";
        string? Ks(string l) => l.Contains("L16") ? "33-EU" : null;
        void Apply(int c, string v)
        {
            var before = Get(0, c); cells[(0, c)] = v;
            foreach (var (r, cc, vv) in EntryRules.Derive(cols, Get, new[] { (0, c, before, v) }, _ => null, new DateTime(2026, 11, 26), Ks)) cells[(r, cc)] = vv;
        }
        Apply(lo, "22.05.26 L16");
        Assert.Equal("33-EU", Get(0, dt));
        Apply(lo, "22.05.26 L99");                  // lô chưa có kết quả → bỏ đặc tính của lô cũ
        Assert.Equal("", Get(0, dt));
        Apply(lo, "22.05.26 L16"); Apply(dt, "Sửa tay");
        Assert.Equal("Sửa tay", Get(0, dt));        // người dùng sửa tay → giữ cho tới khi đổi lô
        Apply(lo, "");
        Assert.Equal("", Get(0, dt));
    }

    [Fact]
    public void Kiem_ke_template_fills_size_weight_net_and_date_once()
    {
        var cols = KiemKe().Where(c => c.Header is not ("Lô" or "Đặc tính")).ToList();   // 1.115: Lô / Đặc tính thử riêng ở test lô
        Assert.Equal(new[] { "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Tổng Net(kg)", "Ghi chú", "Ngày nhập",
            "Số lượng xuất", "Số lượng còn lại", "Tổng Net(kg) còn lại", "Ngày xuất" }, cols.Select(c => c.Header));
        var day1 = new DateTime(2026, 11, 24);
        var m = Model(cols, day1);

        // dán 2 dòng mã hàng + số lượng (dán nhiều dòng cũng tự điền)
        m.Paste(new CellRange(0, 1, 0, 1), "ma1\r\nMA2\r\n");
        m.SetCells(new[] { (0, 4, "5"), (1, 4, "3") });
        Assert.Equal(new[] { "", "ma1", "16/20", "10.8", "5", "54", "", "24/11/2026", "", "5", "54", "" }, m.Row(0));
        Assert.Equal(new[] { "21/25", "2", "6", "24/11/2026" }, new[] { m.Get(1, 2), m.Get(1, 3), m.Get(1, 5), m.Get(1, 7) });

        // 1.71: gõ số lượng xuất → còn lại = SL − SL xuất, Net còn lại = còn lại × TL, ngày xuất = hôm nay (1 lần)
        m.Set(1, 8, "1");
        Assert.Equal(new[] { "2", "4", "24/11/2026" }, new[] { m.Get(1, 9), m.Get(1, 10), m.Get(1, 11) });
        m.Undo();
        Assert.Equal(new[] { "", "3", "" }, new[] { m.Get(1, 8), m.Get(1, 9), m.Get(1, 11) });

        // ngày sau sửa phiếu: ngày nhập không đổi; đổi mã → size / trọng lượng / net cập nhật
        m.Derive = ch => EntryRules.Derive(m.Columns, m.Get, ch, Look, day1.AddDays(3));
        m.Set(0, 1, "MA2");
        Assert.Equal(new[] { "21/25", "2", "10", "24/11/2026" }, new[] { m.Get(0, 2), m.Get(0, 3), m.Get(0, 5), m.Get(0, 7) });
        // sửa tay ngày nhập được
        m.Set(0, 7, "20/11/2026");
        Assert.Equal("20/11/2026", m.Get(0, 7));
        // hoàn tác 1 lần trả cả ô tự điền
        m.Undo(); m.Undo();
        Assert.Equal(new[] { "ma1", "16/20", "10.8", "54", "24/11/2026" }, new[] { m.Get(0, 1), m.Get(0, 2), m.Get(0, 3), m.Get(0, 5), m.Get(0, 7) });
        // dòng mới hôm nay → ngày hôm nay
        m.Set(2, 1, "MA1");
        Assert.Equal("27/11/2026", m.Get(2, 7));
        // xóa hết phần nhập tay → ô tự động của dòng cũng trống
        m.Clear(new CellRange(2, 0, 2, 1));
        Assert.All(m.Row(2), v => Assert.Equal("", v));
    }

    [Fact]
    public void Old_pages_fill_by_column_name_without_overwriting_typed_values()
    {
        // trang cũ: cột chưa đặt tự điền
        var cols = new List<GridColumn> { new("c0", "Mã hàng"), new("c1", "Tên hàng"), new("c2", "Size"), new("c3", "Kg") };
        var m = Model(cols, DateTime.Today);
        m.Set(0, 2, "tự gõ");
        m.Paste(new CellRange(0, 0, 0, 0), "MA1\nMA2\nKHONGCO");
        Assert.Equal(new[] { "MA1", "Tôm 1", "tự gõ", "" }, m.Row(0));       // Size gõ tay giữ nguyên, "Kg" không đoán
        Assert.Equal(new[] { "MA2", "Tôm 2", "21/25", "" }, m.Row(1));
        Assert.Equal(new[] { "KHONGCO", "", "", "" }, m.Row(2));
        m.Set(1, 0, "MA1");                                                 // đổi mã → giá trị tự điền của mã cũ được thay
        Assert.Equal(new[] { "MA1", "Tôm 1", "16/20", "" }, m.Row(1));
        m.Set(1, 0, "KHONGCO");                                             // mã không tra được → bỏ giá trị của mã cũ
        Assert.Equal(new[] { "KHONGCO", "", "", "" }, m.Row(1));
        // dán cả mã lẫn tên cùng lúc → giữ tên đã dán
        m.Paste(new CellRange(3, 0, 3, 0), "MA2\tTên riêng");
        Assert.Equal("Tên riêng", m.Get(3, 1));
        Assert.Equal("21/25", m.Get(3, 2));
    }

    [Fact]
    public void Recompute_all_on_save_and_colors()
    {
        var cols = KiemKe();
        var rows = new List<IReadOnlyList<string>> { new[] { "A", "MA1", "", "10", "4", "", "", "" }, new[] { "", "", "", "", "", "99", "", "" } };
        var fx = EntryRules.RecomputeAll(cols, rows);
        Assert.Contains((0, 5, "40"), fx);
        Assert.Contains((1, 5, ""), fx);

        var bg = CellColors.Set("", new[] { "c1", "c3" }, "y");
        bg = CellColors.Set(bg, new[] { "c3" }, "r");
        Assert.Equal("c1:y,c3:r", bg);
        Assert.Equal("c3:r", CellColors.Clean(bg + ",c99:g", cols.Where(c => c.Key != "c1").ToList()));
        Assert.Equal("", CellColors.Set(bg, new[] { "c1", "c3" }, ""));
        Assert.Contains(("c1", "#FFEB9C"), CellColors.Parse(bg));
    }

    [Fact]
    public void Auto_labels_round_trip()
    {
        foreach (var (k, label) in EntryRules.AutoKinds) Assert.Equal(k, EntryRules.AutoKey(label));
        Assert.Equal(EntryRules.Tl, EntryRules.AutoKey("trọng lượng"));
    }

    [Fact]
    public void Mau_chu_luu_cung_mau_nen_va_doc_rieng_290()
    {
        var s = CellColors.Set("", new[] { "c1" }, "y");
        s = CellColors.SetFg(s, new[] { "c1", "c2" }, "#C00000");
        Assert.Equal("#FFEB9C", CellColors.Hex(CellColors.Codes(s)["c1"]));
        Assert.Equal("#C00000", CellColors.FgHex(s, "c1"));
        Assert.Equal("#C00000", CellColors.FgHex(s, "c2"));
        Assert.Null(CellColors.FgHex(s, "c3"));
        var cols = new List<GridColumn> { new("c1", "A", 80) };
        var clean = CellColors.Clean(s, cols);
        Assert.Equal("#C00000", CellColors.FgHex(clean, "c1"));
        Assert.Null(CellColors.FgHex(clean, "c2"));
        s = CellColors.SetFg(s, new[] { "c1" }, "");
        Assert.Null(CellColors.FgHex(s, "c1"));
        Assert.Contains("c1:y", s);
    }

    [Fact]
    public void Kieu_chu_dam_nghieng_gach_chan_gach_ngang_luu_cung_mau_291()
    {
        var s = CellColors.SetStyle("", new[] { "c1", "c2" }, CellColors.Bold, true);
        s = CellColors.SetStyle(s, new[] { "c1" }, CellColors.Strike, true);
        s = CellColors.Set(s, new[] { "c1" }, "y");
        Assert.Equal(1 | 8, CellColors.StyleFlags(s, "c1"));
        Assert.Equal(1, CellColors.StyleFlags(s, "c2"));
        Assert.Equal(0, CellColors.StyleFlags(s, "c3"));
        Assert.Equal("#FFEB9C", CellColors.Hex(CellColors.Codes(s)["c1"]));
        var cols = new List<GridColumn> { new("c1", "A", 80) };
        var clean = CellColors.Clean(s, cols);
        Assert.Equal(1 | 8, CellColors.StyleFlags(clean, "c1"));
        Assert.Equal(0, CellColors.StyleFlags(clean, "c2"));
        Assert.Equal("b.c9", CellColors.Rekey("b.c1", "c9"));
        s = CellColors.SetStyle(s, new[] { "c1" }, CellColors.Bold, false);
        Assert.Equal(8, CellColors.StyleFlags(s, "c1"));
    }

    [Fact]
    public void PageTotals_sums_counted_qty_and_net()   // 1.378: Danh sách trang › Số kiện · Tổng Net
    {
        var cols = new List<GridColumn> { new("a", "Mã hàng", 100), new("b", "Số lượng", 80, "number"), new("c", "Tổng Net(kg)", 80, "number"), new("d", "Số lượng còn lại", 80, "number"), new("e", "Tổng Net(kg) còn lại", 80, "number") };
        var rows = new List<IReadOnlyList<string>> { new[] { "X", "10", "108", "2", "21.6" }, new[] { "Y", "1,500", "1,500.50", "", "" }, new[] { "", "", "", "", "" } };
        var (k, n) = EntryRules.PageTotals(cols, rows);
        Assert.Equal(1510, k); Assert.Equal(1608.5, n);
        var (k2, n2) = EntryRules.PageTotals(new List<GridColumn> { new("a", "Ghi chú", 100) }, rows);
        Assert.Null(k2); Assert.Null(n2);
    }

    [Fact]
    public void Quick_ranges_of_calendar_filter()   // 1.378: lọc cột ngày dạng lịch tháng
    {
        var today = new DateTime(2026, 12, 8);   // thứ Ba
        Assert.Equal((new DateTime(2026, 12, 7), new DateTime(2026, 12, 13)), GridFilter.QuickRange("tw", today));
        Assert.Equal((new DateTime(2026, 11, 30), new DateTime(2026, 12, 6)), GridFilter.QuickRange("lw", today));
        Assert.Equal((new DateTime(2026, 11, 1), new DateTime(2026, 11, 30)), GridFilter.QuickRange("lm", today));
        Assert.Equal((new DateTime(2026, 12, 1), new DateTime(2026, 12, 31)), GridFilter.QuickRange("tm", today));
        Assert.Equal((new DateTime(2026, 12, 7), new DateTime(2026, 12, 7)), GridFilter.QuickRange("yd", today));
        var sun = new DateTime(2026, 12, 13);
        Assert.Equal(new DateTime(2026, 12, 7), GridFilter.QuickRange("tw", sun).From);
    }
}
