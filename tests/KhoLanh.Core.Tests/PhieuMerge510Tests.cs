using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using KhoLanh.Core.TonKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.510: hai máy cùng lập phiếu khi mất máy chủ → giữ đủ phiếu, tồn trừ đúng tổng các phiếu.</summary>
public class PhieuMerge510Tests
{
    private const string Vt = "ton-vi-tri-an-an", An = "ton-kho-an-an";
    private static string Rows(params (string Ma, double Sl)[] r) => new JsonArray(r.Select(x => (JsonNode)new JsonObject { ["Mã hàng"] = x.Ma, ["Lô (Batch)"] = "L", ["Vị trí"] = "A.01", ["SL Tồn"] = x.Sl }).ToArray()).ToJsonString();
    private static JsonObject P(string id, string ma, double q, bool tru = true, string phone = "", double load = 7)
    {
        var o = new JsonObject { ["id"] = id, ["deducted"] = tru, ["loadAt"] = load, ["lines"] = new JsonArray(new JsonObject { ["key"] = ma + "|L|A.01#0", ["qty"] = q }) };
        if (phone.Length > 0) o["phoneId"] = phone;
        return o;
    }
    private static string Phieu(int seq, params JsonObject[] p) => AnAnStore.JsonCell(new JsonObject { ["slips"] = new JsonArray(p.Select(x => (JsonNode)x.DeepClone()).ToArray()), ["seq"] = seq }).ToJsonString();
    private static JsonObject O(string? json) => (JsonObject)JsonNode.Parse(JsonNode.Parse(json!)![0]!["data"]!.ToString()["__JSON__".Length..])!;
    private static string[] Ids(string? json) => O(json)["slips"]!.AsArray().Select(x => x!["id"]!.ToString()).ToArray();
    private static double[] Sl(string? json) => JsonNode.Parse(json!)!.AsArray().Select(x => x!["SL Tồn"]!.GetValue<double>()).ToArray();
    private static readonly string Meta = AnAnStore.JsonCell(new JsonObject { ["importedAt"] = 7 }).ToJsonString();

    private static (SheetMerge.Result Ton, SheetMerge.Result Phieu) Ca((string, double)[] tb, (string, double)[] tm, (string, double)[] tt, string pb, string pm, string pt, string? meta = null) =>
        (PhieuMerge.Gop(Vt, "ViTri", Rows(tb), Rows(tm), Rows(tt), new(pb, pm, pt, meta ?? Meta)), PhieuMerge.Gop(Vt, "ViTriPhieuDienThoai", pb, pm, pt, null));

    [Fact]
    public void Hai_may_them_phieu_khac_dong_thi_du_phieu()
    {
        var cu = P("PCVT-28122601", "A", 1);
        var (t, p) = Ca(new[] { ("A", 50.0), ("B", 40.0) }, new[] { ("A", 44.0), ("B", 40.0) }, new[] { ("A", 50.0), ("B", 33.0) },
            Phieu(1, cu), Phieu(1, P("PCVT-29122601", "A", 6), cu), Phieu(1, P("PCVT-29122601", "B", 7), cu));
        Assert.True(t.Clean && p.Clean, t.Note + " / " + p.Note);
        Assert.Equal(new[] { 44.0, 33 }, Sl(t.Merged));
        // trùng số phiếu: máy chủ giữ số, phiếu máy con lấy số kế tiếp
        Assert.Equal(new[] { "PCVT-28122601", "PCVT-29122601", "PCVT-29122602" }, Ids(p.Merged).Order());
        Assert.Equal(6, O(p.Merged)["slips"]!.AsArray().Single(x => x!["id"]!.ToString() == "PCVT-29122602")!["lines"]![0]!["qty"]!.GetValue<double>());
    }

    [Theory]
    [InlineData(6, 9, 35)]
    [InlineData(5, 5, 40)]   // cùng số lượng: hai bảng tồn giống hệt nhau nhưng là HAI phiếu
    public void Cung_mot_dong_ton_thi_tru_ca_hai(double m, double c, double con)
    {
        var (t, p) = Ca(new[] { ("A", 50.0) }, new[] { ("A", 50 - m) }, new[] { ("A", 50 - c) }, Phieu(1), Phieu(1, P("PCVT-29122601", "A", m)), Phieu(1, P("PCVT-29122601", "A", c, phone: "khac")));
        Assert.True(t.Clean && p.Clean, t.Note + " / " + p.Note);
        Assert.Equal(new[] { con }, Sl(t.Merged)); Assert.Equal(2, Ids(p.Merged).Length);
    }

    [Fact]
    public void Cung_phieu_dien_thoai_chi_tru_mot_lan()
    {
        var (t, p) = Ca(new[] { ("A", 50.0) }, new[] { ("A", 45.0) }, new[] { ("A", 45.0) }, Phieu(1), Phieu(2, P("VT-0001", "A", 5, phone: "dt1")), Phieu(3, P("VT-0002", "A", 5, phone: "dt1")));
        Assert.Equal(new[] { 45.0 }, Sl(t.Merged)); Assert.Equal(new[] { "VT-0002" }, Ids(p.Merged));
    }

    [Fact]
    public void Huy_phieu_ben_nay_them_phieu_ben_kia()
    {
        var cu = P("PCVT-28122601", "A", 10);
        var (t, p) = Ca(new[] { ("A", 40.0) }, new[] { ("A", 50.0) }, new[] { ("A", 37.0) }, Phieu(1, cu), Phieu(1), Phieu(1, P("PCVT-29122601", "A", 3), cu));
        Assert.Equal(new[] { 47.0 }, Sl(t.Merged)); Assert.Equal(new[] { "PCVT-29122601" }, Ids(p.Merged));
    }

    [Fact]
    public void Khong_chac_thi_de_nguoi_chon()
    {
        var cu = P("PCVT-28122601", "A", 10);
        // cùng sửa một phiếu cũ theo hai cách
        Assert.False(PhieuMerge.Gop(Vt, "ViTriPhieuDienThoai", Phieu(1, cu), Phieu(1, P("PCVT-28122601", "A", 11)), Phieu(1, P("PCVT-28122601", "A", 12)), null).Clean);
        // máy chủ đã nạp lại file tồn (importedAt khác đợt của phiếu) → không trừ tiếp vào tồn mới
        var (t, _) = Ca(new[] { ("A", 50.0), ("B", 1.0) }, new[] { ("A", 44.0), ("B", 1.0) }, new[] { ("A", 50.0), ("B", 2.0) }, Phieu(1), Phieu(1, P("PCVT-29122601", "A", 6)), Phieu(1),
            AnAnStore.JsonCell(new JsonObject { ["importedAt"] = 8 }).ToJsonString());
        Assert.False(t.Clean);
        // dòng tồn không còn trên máy chủ
        (t, _) = Ca(new[] { ("A", 50.0), ("B", 1.0) }, new[] { ("A", 44.0), ("B", 1.0) }, new[] { ("B", 1.0) }, Phieu(1), Phieu(1, P("PCVT-29122601", "A", 6)), Phieu(1));
        Assert.False(t.Clean);
    }

    [Fact]
    public void Sua_dong_khac_ngoai_phieu_van_gop()
    {
        var (t, _) = Ca(new[] { ("A", 50.0), ("B", 1.0) }, new[] { ("A", 44.0), ("B", 1.0), ("C", 9.0) }, new[] { ("A", 48.0), ("B", 1.0) }, Phieu(1), Phieu(1, P("PCVT-29122601", "A", 6)), Phieu(1, P("PCVT-29122601", "A", 2)));
        Assert.True(t.Clean, t.Note); Assert.Equal(new[] { 42.0, 1, 9 }, Sl(t.Merged));
    }

    [Fact]
    public void Ton_kho_An_An_tru_theo_so_dong_va_phieu_nhap_thi_cong()
    {
        static string R(params double[] v) => new JsonArray(v.Select((x, i) => (JsonNode)new JsonObject { ["c0"] = "M" + i, ["c1"] = x }).ToArray()).ToJsonString();
        static JsonObject S(string id, int i, double q, string kind = "") { var o = new JsonObject { ["id"] = id, ["deducted"] = true, ["lines"] = new JsonArray(new JsonObject { ["i"] = i, ["qty"] = q }) }; if (kind.Length > 0) o["kind"] = kind; return o; }
        var meta = AnAnStore.JsonCell(new JsonObject { ["headers"] = new JsonArray("Mã hàng", "Tồn cuối") }).ToJsonString();
        var (pb, pm, pt) = (Phieu(5), Phieu(6, S("PX-0005", 0, 4)), Phieu(7, S("PX-0006", 1, 3, "nhap"), S("PX-0005", 0, 1)));
        var t = PhieuMerge.Gop(An, "LoadData", R(10, 20), R(6, 20), R(9, 23), new(pb, pm, pt, meta));
        Assert.True(t.Clean, t.Note); Assert.Equal(new[] { 5.0, 23 }, JsonNode.Parse(t.Merged!)!.AsArray().Select(x => x!["c1"]!.GetValue<double>()));
        var p = PhieuMerge.Gop(An, "PhieuXuat", pb, pm, pt, null);
        Assert.Equal(new[] { "PX-0005", "PX-0006", "PX-0007" }, Ids(p.Merged).Order()); Assert.Equal(8, O(p.Merged)["seq"]!.GetValue<int>());
    }

    [Fact]
    public void Vi_tri_bot()
    {
        static string R(double x) => new JsonArray(new JsonObject { ["VT"] = "A1", ["MÃ HÀNG"] = "BOT", ["SL"] = x, ["NSX"] = "", ["HSD"] = "" }).ToJsonString();
        static JsonObject S(double q) => new() { ["id"] = "VTB-0001", ["deducted"] = true, ["loadAt"] = 7, ["loadAtX"] = 0, ["lines"] = new JsonArray(new JsonObject { ["key"] = "BOT|A1||#0", ["qty"] = q }) };
        var (pb, pm, pt) = (Phieu(1), Phieu(2, S(4)), Phieu(2, S(5)));
        var t = PhieuMerge.Gop(An, "ViTriBot", R(20), R(16), R(15), new(pb, pm, pt, Meta));
        Assert.True(t.Clean, t.Note); Assert.Equal(11, JsonNode.Parse(t.Merged!)![0]!["SL"]!.GetValue<double>());
    }

    [Fact]
    public void Bang_khac_van_theo_luat_cu()
    {
        Assert.False(PhieuMerge.Gop(Vt, "ViTriMeta", """[{"data":"a"}]""", """[{"data":"b"}]""", """[{"data":"c"}]""", null).Clean);
    }
}
