using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.406: quy tắc phân bổ người dùng tự lập (tab Điều kiện lọc) — mặc định giữ nguyên, quy tắc chỉ thêm vào.</summary>
public class QuyTacPhanBoTests
{
    private static readonly string[] H = { "Tình trạng", "Mã hàng", "Khách hàng", "Mạ băng", "Tồn cuối" };
    private static string[] R(string tt, string ma, string kh = "", string mb = "") => new[] { tt, ma, kh, mb, "1" };
    private static PhanLoaiM1.CustomFilter C(string col, string op, string val) => new() { ColLabel = col, Op = op, Value = val };

    private static AnAnData Data(params string[][] rows)
    {
        var d = new AnAnData { Headers = H.ToList(), Rows = rows.ToList() };
        d.Invalidate();
        return d;
    }

    private static List<string[]> Rows() => new()
    {
        R("Thành phẩm", "ARHL0123"),               // 0 tpc
        R("Tạm", "ARHL0123", "", ""),              // 1 hlso
        R("Tạm", "AXXX0001", "HÀN QUỐC"),          // 2 không bảng nào → tptam
        R("Tạm", "ARHL0999", "HÀN QUỐC"),          // 3 không bảng nào (hlso cần KH trống) → tptam
        R("Tạm", "AXXX0002", "ECUADOR"),           // 4 tomnk
    };

    private static string GroupOf(AnAnData d, int i) => AnAnData.FilterOrder.First(g => d.BaseRows(g).Contains(i));

    [Fact]
    public void Khong_co_quy_tac_thi_giong_het_mac_dinh()
    {
        var d = Data(Rows().ToArray());
        foreach (var g in AnAnData.FilterOrder) Assert.Equal(d.DefaultRows(g), d.BaseRows(g));
        d.SetRules(new() { new QuyTac { Id = "x", Target = "tomnk", On = false, Conds = { C("Khách hàng", "eq", "HÀN QUỐC") } } });
        foreach (var g in AnAnData.FilterOrder) Assert.Equal(d.DefaultRows(g), d.BaseRows(g));
    }

    [Fact]
    public void Dua_vao_nhom_lay_ca_dong_mac_dinh_da_xep()
    {
        var d = Data(Rows().ToArray());
        d.SetRules(new() { new QuyTac { Id = "a", Target = "tomnk", Conds = { C("Khách hàng", "in", "HÀN QUỐC; KOREA"), C("Tình trạng", "contains", "Tạm") } } });
        Assert.Equal("tomnk", GroupOf(d, 2));
        Assert.Equal("tomnk", GroupOf(d, 3));
        Assert.Equal(new[] { 4, 2, 3 }, d.BaseRows("tomnk"));   // dòng mặc định giữ thứ tự, dòng quy tắc đưa vào nằm cuối
        Assert.DoesNotContain(2, d.BaseRows("tptam"));
        Assert.Equal("tpc", GroupOf(d, 0));
        var st = d.RulesResult().Stats["a"];
        Assert.Equal(2, st.Hits);
        Assert.Equal((2, 0), st.ByGroup["tomnk"]);
        Assert.Equal((0, 2), st.ByGroup["tptam"]);
        // bước lọc của Tôm Nhập Khẩu có dòng quy tắc, số còn lại = số dòng của bảng
        var f = d.Funnel("tomnk");
        Assert.StartsWith("Quy tắc: ", f[^1].Step);
        Assert.Equal(3, f[^1].Left);
    }

    [Fact]
    public void Quy_tac_dung_truoc_thang_va_chuyen_tay_dung_tren_quy_tac()
    {
        var d = Data(Rows().ToArray());
        d.ManualAssign[3] = "bm";
        d.SetRules(new()
        {
            new QuyTac { Id = "1", Target = "tomgs", Conds = { C("Mã hàng", "startswith", "AXXX0001"), C("Mạ băng", "empty", "") } },
            new QuyTac { Id = "2", Target = "tomnk", Conds = { C("Khách hàng", "eq", "HÀN QUỐC") } },
        });
        Assert.Equal("tomgs", GroupOf(d, 2));
        Assert.Equal("bm", GroupOf(d, 3));
        Assert.Single(AnAnData.FilterOrder, g => d.BaseRows(g).Contains(2));
    }

    [Fact]
    public void Loai_khoi_nhom_ve_nhom_con_lai()
    {
        var d = Data(Rows().ToArray());
        d.SetRules(new() { new QuyTac { Id = "o", Kind = "out", Target = "tomnk", Conds = { C("Mã hàng", "endswith", "0002") } } });
        Assert.Empty(d.BaseRows("tomnk"));
        Assert.Contains(4, d.BaseRows("tptam"));
    }

    [Fact]
    public void Thieu_cot_thi_bo_qua_quy_tac()
    {
        var d = Data(Rows().ToArray());
        d.SetRules(new() { new QuyTac { Id = "m", Target = "tomnk", Conds = { C("Cột không có", "eq", "x") } } });
        foreach (var g in AnAnData.FilterOrder) Assert.Equal(d.DefaultRows(g), d.BaseRows(g));
        Assert.True(d.RulesResult().Stats["m"].Missing);
    }

    [Fact]
    public void PhanLoaiM1_cung_ket_qua_voi_AnAnData()
    {
        var rows = Rows();
        var rules = new List<QuyTac>
        {
            new() { Id = "a", Target = "tomnk", Any = true, Conds = { C("Khách hàng", "eq", "HÀN QUỐC"), C("Mã hàng", "eq", "zzz") } },
            new() { Id = "o", Kind = "out", Target = "hlso", Conds = { C("Mã hàng", "pos_in", "RHL") } },
        };
        rules[1].Conds[0].From = 2; rules[1].Conds[0].To = 4;
        var d = Data(rows.ToArray()); d.SetRules(rules);
        var res = PhanLoaiM1.Classify(H, rows, null, null, rules);
        for (var i = 0; i < rows.Count; i++)
            Assert.Equal(PhanLoaiM1.Order.Where(g => d.BaseRows(g).Contains(i)).OrderBy(g => g), res.Hit[i].OrderBy(g => g));
        Assert.Equal("tomnk", res.Primary[2]);
        Assert.Equal("tptam", res.Primary[1]);
    }

    [Fact]
    public void Luu_doc_lai_json()
    {
        var r = new QuyTac { Id = "q1", Ten = "Tôm Hàn", Kind = "out", Target = "bm", Any = true, On = false, By = "A", At = "11/12/2026 10:00", Conds = { C("Mã hàng", "pos_in", "RBR;CBR") } };
        r.Conds[0].From = 2; r.Conds[0].To = 4;
        var back = QuyTacPhanBo.Parse(QuyTacPhanBo.ToJson(new[] { r }));
        var b = Assert.Single(back);
        Assert.Equal(("q1", "Tôm Hàn", "out", "bm", true, false), (b.Id, b.Ten, b.Kind, b.Target, b.Any, b.On));
        Assert.Equal((2, 4, "RBR;CBR"), (b.Conds[0].From, b.Conds[0].To, b.Conds[0].Value));
        Assert.Null(QuyTacPhanBo.Validate(b));
        Assert.NotNull(QuyTacPhanBo.Validate(new QuyTac { Target = "bm" }));
        Assert.NotNull(QuyTacPhanBo.Validate(new QuyTac { Target = "bm", Conds = { C("Tồn cuối", "gt", "abc") } }));
    }

    [Fact]
    public void Kho_gui_dua_vao_va_loai_khoi()
    {
        var d = new GuiData
        {
            Rows = new()
            {
                new GuiRow { MaHang = "M1", SoLo = "ADX01", Size = "16/20" },     // mặc định Tôm Ấn Độ
                new GuiRow { MaHang = "M2", SoLo = "L02", Size = "21/25" },       // HLSO
                new GuiRow { MaHang = "M3", SoLo = "TGS03", Size = "26/30" },     // Giám sát
            },
        };
        Assert.Equal(new[] { "M1" }, d.GroupRows("ad").Select(r => r.MaHang));
        d.Rules = new() { new QuyTac { Id = "g", Target = "5", Conds = { C("Số lô", "startswith", "ADX") } } };
        Assert.Empty(d.GroupRows("ad"));
        Assert.Equal(new[] { "M2", "M1" }, d.GroupRows("5").Select(r => r.MaHang));
        d.Rules.Add(new QuyTac { Id = "o", Kind = "out", Target = "4", Conds = { C("Mã hàng", "eq", "M3") } });
        Assert.Empty(d.GroupRows("4"));
        Assert.Contains(d.GroupRows("5"), r => r.MaHang == "M3");
        var f = d.FunnelOf("5");
        Assert.Equal(3, f.Final);
        Assert.Contains(f.Steps, s => s.Kind == "rule");
        var p = d.Preview(new QuyTac { Target = "5", Conds = { C("Số lô", "contains", "0") } })!.Value;
        Assert.Equal(3, p.Rows.Count);
    }

    // 1.407: ví dụ người dùng — ĐK1 = Khách hàng XAI, ĐK2 = Mạ băng XTC. Phân loại 1: XAI không XTC; phân loại 2: XAI và XTC.
    private static AnAnData XaiData() => Data(
        R("Tạm", "ARHL0001", "XAI", ""),       // 0 chỉ XAI → nhóm 1 (mã RHL, Tạm: đúng mặc định Gia Công ở cột khác)
        R("Tạm", "ARHL0002", "XAI", "XTC"),    // 1 XAI + XTC → nhóm 2
        R("Tạm", "ARHL0003", "XAI", "XTC"),    // 2 XAI + XTC → nhóm 2
        R("Tạm", "ARHL0004", "KHÁC", "XTC"));  // 3 không XAI → giữ mặc định

    [Fact]
    public void XAI_XTC_quy_tac_chung_dung_tren_che_quy_tac_cu_the_va_bao_bi_che()
    {
        var d = XaiData();
        var q1 = new QuyTac { Id = "q1", Ten = "XAI", Target = "tomgc", Conds = { C("Khách hàng", "eq", "XAI") } };
        var q2 = new QuyTac { Id = "q2", Ten = "XAI + XTC", Target = "tomnk", Conds = { C("Khách hàng", "eq", "XAI"), C("Mạ băng", "eq", "XTC") } };
        d.SetRules(new() { q1, q2 });
        Assert.Equal(new[] { 0, 1, 2 }, d.BaseRows("tomgc").OrderBy(i => i));   // đúng như người dùng báo: quy tắc 1 lấy hết
        var st = d.RulesResult().Stats["q2"];
        Assert.Equal((0, 2, "q1"), (st.Hits, st.Shadowed, st.ShadowBy));        // giờ app báo «2 dòng bị quy tắc số 1 lấy trước»
        d.SetRules(new() { q2, q1 });                                             // đưa quy tắc cụ thể lên trên
        Assert.Equal(new[] { 0 }, d.BaseRows("tomgc"));
        Assert.Equal(new[] { 1, 2 }, d.BaseRows("tomnk").OrderBy(i => i));
        Assert.Equal(0, d.RulesResult().Stats["q2"].Shadowed);
    }

    [Fact]
    public void XAI_XTC_quy_tac_moi_cu_the_hon_tu_dat_len_tren()
    {
        var d = XaiData();
        var q1 = new QuyTac { Id = "q1", Target = "tomgc", Conds = { C("Khách hàng", "eq", "XAI") } };
        var q2 = new QuyTac { Id = "q2", Target = "tomnk", Conds = { C("Khách hàng", "eq", "XAI"), C("Mạ băng", "eq", "XTC") } };
        var list = new List<QuyTac> { q1 };
        Assert.Equal(0, QuyTacPhanBo.InsertIndex(list, q2, q => d.Preview(q)?.Rows));
        // quy tắc mới KHÔNG nằm gọn trong quy tắc cũ → đặt cuối như thường
        var q3 = new QuyTac { Id = "q3", Target = "tomnk", Conds = { C("Mạ băng", "eq", "XTC") } };
        Assert.Equal(1, QuyTacPhanBo.InsertIndex(list, q3, q => d.Preview(q)?.Rows));
        // cách 2: thêm «khác XTC» vào quy tắc 1 thì thứ tự không còn quan trọng
        q1.Conds.Add(C("Mạ băng", "neq", "XTC"));
        d.SetRules(new() { q1, q2 });
        Assert.Equal(new[] { 0 }, d.BaseRows("tomgc"));
        Assert.Equal(new[] { 1, 2 }, d.BaseRows("tomnk").OrderBy(i => i));
    }

    // ---------------- 1.408: cột đoạn mã theo 10 tổ hợp của Tổng hợp (ký hiệu ↔ tên)

    private static Dictionary<int, List<KyHieu>> MaHoa() => QuyTacPhanBo.MaHoaOf(new System.Text.Json.Nodes.JsonArray(
        new System.Text.Json.Nodes.JsonObject { ["Tổ hợp"] = 7, ["Mã"] = "TGC", ["Tên"] = "Tôm gia công" },
        new System.Text.Json.Nodes.JsonObject { ["Tổ hợp"] = "7", ["Mã"] = "XTC", ["Tên"] = "Xuất tiêu chuẩn" },
        new System.Text.Json.Nodes.JsonObject { ["Tổ hợp"] = 6, ["Mã"] = "AD", ["Tên"] = "Ấn Độ" }));
    private const string MaTgc = "VRHLBTNXADTGC08101006", MaXtc = "VRHLBTNXXYXTC08101006";
    private static string MbCol => QuyTacPhanBo.SegCols.First(c => c.Seg == 7).Label;

    [Fact]
    public void SegCols_DungDoan_KyTu11Den13()
    {
        var c = QuyTacPhanBo.SegCols.First(x => x.Seg == 7);
        Assert.Equal((10, 3), (c.Offset, c.Length));
        Assert.Equal("Mã hàng · Mạ băng (ký tự 11–13)", c.Label);
        Assert.Equal("TGC", MaTgc.Substring(c.Offset, c.Length));
    }

    [Fact]
    public void SegCodes_GoTenHoacKyHieu_DeuRaKyHieu()
    {
        var m = MaHoa();
        Assert.Equal(new[] { "TGC" }, QuyTacPhanBo.SegCodes(7, "tôm gia công", m));
        Assert.Equal(new[] { "TGC" }, QuyTacPhanBo.SegCodes(7, "tgc", m));
        Assert.Equal(new[] { "AD" }, QuyTacPhanBo.SegCodes(6, "ấn độ", m));
        Assert.Equal(new[] { "TGC", "XTC" }, QuyTacPhanBo.SegCodes(7, "Tôm gia công; XTC", m));
        Assert.Equal(new[] { "ZZZ" }, QuyTacPhanBo.SegCodes(7, "zzz", m));   // chưa có trong bảng → coi là ký hiệu
        Assert.Equal("TGC; XTC", QuyTacPhanBo.CleanSegValue("TGC — Tôm gia công; XTC — Xuất tiêu chuẩn"));
        Assert.Contains("TGC — Tôm gia công", QuyTacPhanBo.SegSuggest(7, m));
    }

    [Fact]
    public void QuyTac_DoanMa_SoDungDoanCuaMaHang_KhongPhaiCotMaBang()
    {
        // cột «Mạ băng» của file ghi khác hẳn, quy tắc đoạn mã vẫn so ký tự 11–13 của Mã hàng
        var d = Data(R("Tạm", MaTgc, "XAI", "khác"), R("Tạm", MaXtc, "XAI", "TGC"));
        d.MaHoa = MaHoa();
        d.SetRules(new() { new QuyTac { Id = "q1", Target = "tomgc", Conds = { C(MbCol, "eq", "Tôm gia công") } } });
        Assert.Empty(d.BaseRows("tomgc"));   // 1.409: quy tắc không nhắc Khách hàng → vẫn phải đúng khách mặc định (TÂN PHONG PHÚ)
        d.SetRules(new() { new QuyTac { Id = "q1", Target = "tomgc", Conds = { C(MbCol, "eq", "Tôm gia công"), C("Khách hàng", "eq", "XAI") } } });
        Assert.Equal(new[] { 0 }, d.BaseRows("tomgc"));
        d.SetRules(new() { new QuyTac { Id = "q1", Target = "tomgc", Conds = { C(MbCol, "neq", "TGC"), C("Khách hàng", "eq", "XAI") } } });
        Assert.Equal(new[] { 1 }, d.BaseRows("tomgc"));
    }

    // ---------------- 1.409: «Đưa vào» vẫn giữ điều kiện mặc định của nhóm đích ở cột quy tắc không nhắc tới

    [Fact]
    public void QuyTac_GiuDieuKienMacDinh_CotKhac()
    {
        var d = Data(
            R("Tạm", "ARHL0001", "XAI"),          // 0 đúng mặc định Gia Công ở cột khác (Tạm + RHL) → vào
            R("Thành phẩm", "ARHL0002", "XAI"),   // 1 Thành phẩm → không vào (mặc định Gia Công cần Tạm), ở lại Thành phẩm
            R("Tạm", "AXXX0003", "XAI"));         // 2 mã không RHL → không vào
        d.SetRules(new() { new QuyTac { Id = "q", Target = "tomgc", Conds = { C("Khách hàng", "eq", "XAI") } } });
        Assert.Equal(new[] { 0 }, d.BaseRows("tomgc"));
        Assert.Contains(1, d.BaseRows("tpc"));
        Assert.Equal(new[] { 0 }, d.Preview(d.Rules[0])!.Value.Rows);   // «Thử ngay» cũng tính như vậy
        // quy tắc tự đặt điều kiện ở cột Tình trạng / Mã hàng → thay điều kiện mặc định của cột đó
        d.SetRules(new() { new QuyTac { Id = "q", Target = "tomgc", Conds = { C("Khách hàng", "eq", "XAI"), C("Tình trạng", "notempty", "") } } });
        Assert.Equal(new[] { 0, 1 }, d.BaseRows("tomgc").OrderBy(i => i));
        d.SetRules(new() { new QuyTac { Id = "q", Target = "tomgc", Conds = { C("Khách hàng", "eq", "XAI"), C("Mã hàng", "startswith", "A") } } });
        Assert.Equal(new[] { 0, 2 }, d.BaseRows("tomgc").OrderBy(i => i));
        // phân loại dùng chung (Sơ đồ / Kiểm kê / Phiếu kho) cho cùng kết quả
        var pl = PhanLoaiM1.Classify(d.Headers, d.Rows, rules: d.Rules);
        Assert.Equal("tomgc", pl.Primary[0]); Assert.Equal("tomgc", pl.Primary[2]); Assert.NotEqual("tomgc", pl.Primary[1]);
    }

    // ------------------------------------------------------------------ 1.416: điều kiện chính + phụ

    private static Func<PhanLoaiM1.CustomFilter, Func<int, bool>?> Comp(List<string[]> rows) => cf =>
    {
        var ci = Array.IndexOf(H, cf.ColLabel); if (ci < 0) return null;
        return i => PhanLoaiM1.TestCustom(rows[i][ci], cf);
    };

    private static List<int> Hit(QuyTac r, List<string[]> rows) { var m = QuyTacPhanBo.Match(r, Comp(rows))!; return Enumerable.Range(0, rows.Count).Where(m).ToList(); }

    [Fact]
    public void ChinhPhu_TatCa_va_MotTrong()
    {
        var rows = Rows();
        var r = new QuyTac { Id = "p", Target = "tomnk", Conds = { C("Tình trạng", "contains", "Tạm") }, Phu = { C("Khách hàng", "eq", "HÀN QUỐC"), C("Mã hàng", "startswith", "AXXX") } };
        Assert.Equal(new[] { 2 }, Hit(r, rows));                 // A: phải đúng cả 2 phụ
        r.PhuAny = true;
        Assert.Equal(new[] { 2, 3, 4 }, Hit(r, rows));           // B: chỉ cần 1 phụ (dòng 1 KH trống, mã ARHL → không)
        r.Phu.Clear();
        Assert.Equal(new[] { 1, 2, 3, 4 }, Hit(r, rows));        // không phụ = chỉ điều kiện chính
        // chính «Một trong» vẫn giữ như cũ, phần phụ AND thêm vào
        var r2 = new QuyTac { Id = "q", Target = "tomnk", Any = true, Conds = { C("Khách hàng", "eq", "ECUADOR"), C("Khách hàng", "eq", "HÀN QUỐC") }, Phu = { C("Mã hàng", "startswith", "AXXX") } };
        Assert.Equal(new[] { 2, 4 }, Hit(r2, rows));
        Assert.Contains("Mã hàng", QuyTacPhanBo.RuleCols(r2));   // cột ở phần phụ cũng thay điều kiện mặc định (1.409)
        Assert.Null(QuyTacPhanBo.Match(new QuyTac { Target = "x", Conds = { C("Tình trạng", "notempty", "") }, Phu = { C("Không có", "eq", "1") } }, Comp(rows)));
    }

    [Fact]
    public void ChinhPhu_LuuDocLai_va_QuyTacCu_KhongPhu()
    {
        var r = new QuyTac { Id = "p", Ten = "XAI", Target = "tomnk", Conds = { C("Mã hàng", "contains", "XAI") }, Phu = { C("Mã hàng", "notcontains", "XTC"), C("Khách hàng", "eq", "HÀN QUỐC") }, PhuAny = true };
        var back = QuyTacPhanBo.Parse(System.Text.Json.Nodes.JsonNode.Parse(QuyTacPhanBo.ToJson(new[] { r }).ToJsonString()))[0];
        Assert.Single(back.Conds); Assert.Equal(2, back.Phu.Count); Assert.True(back.PhuAny);
        Assert.Equal("XTC", back.Phu[0].Value);
        var c = back.Clone(); c.Phu.Clear(); Assert.Equal(2, back.Phu.Count);
        // quy tắc lưu trước 1.416: không có "phu" → mọi điều kiện là chính, không phụ, hành vi như cũ
        var old = QuyTacPhanBo.Parse(System.Text.Json.Nodes.JsonNode.Parse("""{"rules":[{"id":"o","target":"tomnk","any":true,"conds":[{"colLabel":"Khách hàng","op":"eq","value":"A"},{"colLabel":"Khách hàng","op":"eq","value":"B"}]}]}"""))[0];
        Assert.Equal(2, old.Conds.Count); Assert.Empty(old.Phu); Assert.False(old.PhuAny); Assert.True(old.Any);
        Assert.DoesNotContain("phu", QuyTacPhanBo.ToJson(new[] { old }).ToJsonString());
        Assert.Contains("một trong", QuyTacPhanBo.Desc(r, x => x));
    }

    [Fact]
    public void ChinhPhu_ThuNgay_va_ApQuyTac_DungPhanPhu()
    {
        var d = Data(Rows().ToArray());
        var r = new QuyTac { Id = "o", Kind = "out", Target = "tomnk", Conds = { C("Tình trạng", "contains", "Tạm") }, Phu = { C("Khách hàng", "eq", "ECUADOR"), C("Mã hàng", "startswith", "ZZZ") } };
        Assert.Empty(d.Preview(r)!.Value.Rows);                   // A: không dòng nào đúng cả 2 phụ
        r.PhuAny = true;
        Assert.Equal(new[] { 4 }, d.Preview(r)!.Value.Rows);
        d.SetRules(new() { r });
        Assert.DoesNotContain(4, d.BaseRows("tomnk"));
        Assert.Contains(4, d.BaseRows("tptam"));
        Assert.Equal("phu", QuyTacPhanBo.Validate(new QuyTac { Target = "x", Conds = { C("Mã hàng", "eq", "A") }, Phu = { C("Mã hàng", "eq", "") } }) is { } e && e.Contains("Mã hàng") ? "phu" : "");
    }
}
