using KhoLanh.Core.KiemKe;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>Danh sách nhóm tự thêm là trạng thái chung của app → chạy riêng, không song song với test khác.</summary>
[CollectionDefinition("NhomTuThem", DisableParallelization = true)]
public class NhomTuThemCollection { }

/// <summary>1.419: nhóm phân loại người dùng tự thêm (An An + Kho gửi) — không điều kiện mặc định, dòng vào nhờ quy tắc «Đưa vào».</summary>
[Collection("NhomTuThem")]
public class NhomTuThemTests : IDisposable
{
    private static readonly string[] H = { "Tình trạng", "Mã hàng", "Khách hàng", "Mạ băng", "Tồn cuối", "Trọng lượng", "Size" };
    private static string[] R(string tt, string ma, string kh = "") => new[] { tt, ma, kh, "", "2", "10", "16/20" };
    private static PhanLoaiM1.CustomFilter C(string col, string op, string val) => new() { ColLabel = col, Op = op, Value = val };
    private const string Nm = "nm_test1";

    public NhomTuThemTests() { NhomTuThem.SetAnAn(new[] { new NhomMoi(Nm, "Tôm Hàn Quốc") }); NhomTuThem.SetGui(new[] { new NhomMoi(Nm, "Tôm Hàn Quốc") }); }
    public void Dispose() { NhomTuThem.SetAnAn(Array.Empty<NhomMoi>()); NhomTuThem.SetGui(Array.Empty<NhomMoi>()); }

    private static List<string[]> Rows() => new()
    {
        R("Thành phẩm", "ARHL0123"),         // 0 tpc
        R("Tạm", "ARHL0123"),                // 1 hlso
        R("Tạm", "AXXX0001", "HÀN QUỐC"),    // 2 tptam theo mặc định
        R("Tạm", "AXXX0002", "ECUADOR"),     // 3 tomnk
    };

    private static AnAnData Data()
    {
        var d = new AnAnData { Headers = H.ToList(), Rows = Rows() };
        d.Invalidate();
        return d;
    }

    [Fact]
    public void Nhom_moi_o_cuoi_danh_sach_va_khong_co_dong_mac_dinh()
    {
        Assert.Equal(AnAnData.BuiltInOrder.Append(Nm), AnAnData.FilterOrder);
        Assert.Equal("Tôm Hàn Quốc", AnAnData.LabelOf(Nm));
        Assert.True(AnAnData.IsCustomGroup(Nm)); Assert.False(AnAnData.IsCustomGroup("tpc"));
        var d = Data();
        Assert.Empty(d.BaseRows(Nm));
        Assert.Contains(2, d.BaseRows("tptam"));   // nhóm mới không làm đổi phân loại mặc định
        Assert.Equal("Nhóm tự thêm — không có điều kiện mặc định", d.Funnel(Nm)[0].Step);
    }

    [Fact]
    public void Quy_tac_dua_vao_nhom_moi_va_hien_o_bao_cao_excel()
    {
        var d = Data();
        d.SetRules(new() { new QuyTac { Id = "a", Target = Nm, Conds = { C("Khách hàng", "eq", "HÀN QUỐC") } } });
        Assert.Equal(new[] { 2 }, d.BaseRows(Nm));
        Assert.DoesNotContain(2, d.BaseRows("tptam"));
        Assert.Contains(d.TongTonRows(), r => r.Label == "Tôm Hàn Quốc" && r.Weight > 0);
        var x = AnAnExport.BaoCaoAll(d, "12/12/2026")!;
        Assert.Contains(x.Sheets, s => s.Name == "Tôm Hàn Quốc");   // mỗi nhóm một sheet như nhóm có sẵn
        Assert.Contains(PhoneSync.PhoneSyncService.PhanLoaiM01(d)["loai"]!.AsArray(), l => l!["id"]!.ToString() == Nm);
        // Sơ đồ / Kiểm kê / Phiếu kho phân loại giống hệt
        var res = PhanLoaiM1.Classify(H, Rows(), null, null, d.Rules);
        Assert.Equal(Nm, res.Primary[2]);
        Assert.Equal("Tôm Hàn Quốc", PhanLoaiM1.LabelOf(Nm));
    }

    [Fact]
    public void Nhom_moi_co_dong_rieng_o_Bang_Tong_Hop_HLSO_va_doi_soat_khop()
    {
        var d = Data();
        d.SetRules(new() { new QuyTac { Id = "a", Target = Nm, Conds = { C("Khách hàng", "eq", "HÀN QUỐC") } } });
        var rows = d.HlsoRows();
        var row = Assert.Single(rows, r => r.Label == "Tôm Hàn Quốc");
        Assert.Equal("static", row.Kind);
        Assert.Equal(rows.FindIndex(r => r.Label == "Tôm BM") + 1, rows.IndexOf(row));   // ngay sau Tôm BM
        Assert.Equal(d.WeightByLabel("Tôm Hàn Quốc"), d.HlsoTotal(row));
        Assert.True(d.HlsoTotal(row) > 0);
        Assert.Contains(d.HlsoRowsInStock(), r => r.Label == "Tôm Hàn Quốc");
        // Excel Bảng Tổng Hợp HLSO có dòng nhóm mới
        var x = AnAnExport.HlsoSummary(d, "12/12/2026");
        Assert.Contains(x.Sheets[0].Aoa, r => r[0] as string == "Tôm Hàn Quốc");
        // File «HLSO tự chọn» có sheet nhóm mới + dòng ở sheet Tổng Tồn
        var ids = AnAnExport.HlsoExportIdsAll;
        Assert.Equal(AnAnExport.HlsoExportIds.Append(Nm), ids);
        var hx = AnAnExport.BaoCaoAll(d, "12/12/2026", ids.ToHashSet())!;
        Assert.Contains(hx.Sheets, s => s.Name == "Tôm Hàn Quốc");
        Assert.Contains(hx.Sheets[0].Aoa, r => r[0] as string == "Tôm Hàn Quốc");
        // Đối soát: HLSO − Tổng tồn kho chỉ còn phần dòng chưa gộp đặc tính (dữ liệu mẫu không gộp), nhóm mới không làm lệch
        var ds = BaoCaoTongTon.DoiSoat(d);
        var dHl = ds.Rows.Single(r => r.Key == "dhlso").Value!.Value;
        Assert.Equal(0, dHl + d.HlsoGap()!.Value.Weight, 6);
    }

    [Fact]
    public void Ma_chuyen_vao_nhom_moi()
    {
        var d = Data();
        d.ChuyenMa = new() { new MaChuyen { Ma = "ARHL0123", Target = Nm } };
        d.Invalidate();
        Assert.Equal(new[] { 0, 1 }, d.BaseRows(Nm));
        Assert.Empty(d.BaseRows("hlso"));
    }

    [Fact]
    public void Luu_doc_lai_nhom_cung_o_quy_tac()
    {
        var rules = new[] { new QuyTac { Id = "a", Target = Nm, Conds = { C("Khách hàng", "eq", "X") } } };
        var json = QuyTacPhanBo.ToJson(rules, new[] { new NhomMoi(Nm, "Tôm Hàn Quốc") });
        var g = Assert.Single(NhomTuThem.Parse(json));
        Assert.Equal((Nm, "Tôm Hàn Quốc"), (g.Id, g.Ten));
        Assert.Single(QuyTacPhanBo.Parse(json));
        Assert.DoesNotContain("groups", QuyTacPhanBo.ToJson(rules).ToJsonString());
        var sheet = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + json.ToJsonString() });
        Assert.Single(NhomTuThem.FromSheet(sheet));
    }

    [Fact]
    public void Ten_nhom_khong_trung_khong_ky_tu_sheet()
    {
        var labels = AnAnData.FilterModules.Select(m => m.Label).ToList();
        Assert.NotNull(NhomTuThem.ValidateTen("", labels));
        Assert.NotNull(NhomTuThem.ValidateTen("tôm hlso", labels));      // trùng nhóm có sẵn (không phân biệt hoa / dấu)
        Assert.NotNull(NhomTuThem.ValidateTen("Tom Han Quoc", labels));  // trùng nhóm tự thêm
        Assert.NotNull(NhomTuThem.ValidateTen("A/B", labels));
        Assert.NotNull(NhomTuThem.ValidateTen(new string('x', 32), labels));
        Assert.Null(NhomTuThem.ValidateTen("Tôm Ấn Độ tạm", labels));
    }

    [Fact]
    public void Kho_gui_nhom_moi_tab_bang_tong_hop_va_sheet()
    {
        var d = new GuiData
        {
            Rows = new()
            {
                new GuiRow { MaHang = "M1", TenHang = "Tôm, 83.EU", SoLo = "KR01", Size = "16/20", TrongLuong = 5 },
                new GuiRow { MaHang = "M2", SoLo = "L02", Size = "21/25", TrongLuong = 3 },
            },
        };
        Assert.Equal(GuiData.BuiltInGroups.Select(g => g.Id).Append(Nm), GuiData.GroupOrder);
        Assert.Empty(d.GroupRows(Nm));
        d.Rules = new() { new QuyTac { Id = "g", Target = Nm, Conds = { C("Số lô", "startswith", "KR") } } };
        Assert.Equal(new[] { "M1" }, d.GroupRows(Nm).Select(r => r.MaHang));
        Assert.DoesNotContain(d.GroupRows("5"), r => r.MaHang == "M1");
        var f = d.FunnelOf(Nm);
        Assert.Equal(1, f.Final);
        Assert.Equal("Tôm Hàn Quốc", GuiExport.GroupSheetName(Nm));
        Assert.Equal("tom-han-quoc.xlsx", GuiExport.GroupFileName(Nm));
        var x = GuiExport.TuChon(d, "12/12/2026", false, new[] { Nm })!;
        Assert.Equal("Tôm Hàn Quốc", Assert.Single(x.Sheets).Name);
        Assert.Contains(PhoneSync.PhoneSyncService.PhanLoaiM02(d)["loai"]!.AsArray(), l => l!["id"]!.ToString() == Nm);
    }
}
