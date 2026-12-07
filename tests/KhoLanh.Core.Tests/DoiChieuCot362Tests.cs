using ClosedXML.Excel;
using KhoLanh.Core.DoiChieu;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.DoiChieu.DcxEngine;

namespace KhoLanh.Core.Tests;

/// <summary>1.362: Đối chiếu hàng ngày — cho thấy cột đã nhận + kiểm tra (A) và tự nhận lại khi file đổi tên / đổi chỗ cột (B).</summary>
public class DoiChieuCot362Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-dcc-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private const string M1 = "SPA00000000000000000A", M2 = "SPB00000000000000000B", M3 = "SPC00000000000000000C";
    private static readonly DateTime D1 = new(2026, 12, 3);

    public DoiChieuCot362Tests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private string Kho()
    {
        var path = Path.Combine(_dir, "kho.xlsx");
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("Xuat");
        var h = new[] { "Ngày", "Mã hàng", "Số lượng", "Net" };
        for (var i = 0; i < h.Length; i++) ws.Cell(1, i + 1).Value = h[i];
        var rows = new[] { (M1, 245.0, 10.8), (M2, 160.0, 10.8), (M3, 55.0, 9.0) };
        for (var i = 0; i < rows.Length; i++) { ws.Cell(i + 2, 1).Value = D1; ws.Cell(i + 2, 2).Value = rows[i].Item1; ws.Cell(i + 2, 3).Value = rows[i].Item2; ws.Cell(i + 2, 4).Value = rows[i].Item2 * rows[i].Item3; }
        wb.SaveAs(path); return path;
    }
    /// <summary>File Xưởng như thật: NET = kg / kiện, SỐ LƯỢNG (CTNS) = kiện, SỐ LƯỢNG (KG) = tổng kg.</summary>
    private string Xuong(string name, string kgHeader, bool chenCotDau = false)
    {
        var path = Path.Combine(_dir, name);
        using var wb = new XLWorkbook(); var ws = wb.AddWorksheet("XUAT TBB");
        var h = new List<string> { "NGÀY", "LOẠI SIZE", "NET", "SỐ LƯỢNG (CTNS)", kgHeader, "MÃ HÓA", "GHI CHÚ" };
        if (chenCotDau) h.Insert(0, "STT");
        ws.Cell(1, 1).Value = "XUẤT TBB THÁNG 12";
        for (var i = 0; i < h.Count; i++) ws.Cell(4, i + 1).Value = h[i];
        var rows = new[] { (M1, 245.0, 10.8), (M2, 160.0, 10.8), (M3, 55.0, 9.0), ("X", 50.0, 12.6) };
        var o = chenCotDau ? 1 : 0;
        for (var i = 0; i < rows.Length; i++)
        {
            var r = 5 + i;
            if (chenCotDau) ws.Cell(r, 1).Value = i + 1;
            ws.Cell(r, 1 + o).Value = D1; ws.Cell(r, 2 + o).Value = "BTP 30"; ws.Cell(r, 3 + o).Value = rows[i].Item3;
            ws.Cell(r, 4 + o).Value = rows[i].Item2; ws.Cell(r, 5 + o).Value = rows[i].Item2 * rows[i].Item3; ws.Cell(r, 6 + o).Value = rows[i].Item1 == "X" ? M1 : rows[i].Item1;
        }
        wb.SaveAs(path); return path;
    }
    private DoiChieuService Setup(string xuong)
    {
        var dc = _s.DoiChieu; dc.Load();
        dc.LinkFile("kho1", Kho()); dc.LinkFile("xuong", xuong);
        dc.P1.XuongSheet = "XUAT TBB"; dc.LinkFile("xuong", xuong);
        return dc;
    }

    [Fact]
    public void Hien_cot_da_nhan_va_kiem_SL_nhan_NET_bang_KG()
    {
        var dc = Setup(Xuong("x.xlsx", "SỐ LƯỢNG (KG)"));
        var x = dc.P1.Xuong!;
        var net = x.Cols.First(c => c.Field == "net");
        Assert.Equal(4, net.J); Assert.Equal("SỐ LƯỢNG (KG)", net.Name);
        Assert.Equal(0, net.Level); Assert.Contains("SL × cột C", net.Check);
        Assert.Equal(3, x.Cols.First(c => c.Field == "sl").J);
        Assert.Contains(dc.P1.Kho!.Cols, c => c.Field == "net");           // file Kho cũng có
    }

    [Fact]
    public void Chon_nham_cot_NET_kg_tren_kien_bi_bao_nghi_sai_va_chi_cot_tong_kg()
    {
        var dc = Setup(Xuong("x.xlsx", "SỐ LƯỢNG (KG)"));
        var x = dc.P1.Xuong!;
        var map = new Dictionary<string, int>(x.Res.Map) { ["net"] = 2 };
        var (res, cols) = dc.PreviewCols(x, map, null);
        Assert.True(res.Ok);
        var net = cols.First(c => c.Field == "net");
        Assert.Equal(2, net.Level); Assert.Contains("cột E", net.Check);
    }

    [Fact]
    public void Dat_ten_cot_khac_app_de_xuat_roi_nho_ten_moi()
    {
        var dc = Setup(Xuong("x.xlsx", "SỐ LƯỢNG (KG)"));
        Assert.Empty(dc.Props);
        // file đổi tên cột tổng kg → TỔNG KG
        var moi = Xuong("x2.xlsx", "TỔNG KG");
        dc.LinkFile("xuong", moi);
        Assert.True(dc.Props.TryGetValue("x:XUAT TBB", out var pr));
        var p = Assert.Single(pr!); Assert.Equal("net", p.Field); Assert.Equal(4, p.J); Assert.True(p.Sure); Assert.Equal("TỔNG KG", p.NewName);
        Assert.Single(dc.P1.Xuong!.Props);
        Assert.Equal(4, dc.P1.Xuong.Res.Map["net"]);                     // vẫn đọc được bằng cột đoán
        Assert.Equal(245 * 10.8, dc.P1.Xuong.Res.Rows.First(r => r.Sl == 245).Net, 3);
        dc.ConfirmProps("x:XUAT TBB");
        Assert.Empty(dc.Props);
        Assert.Contains("tong kg", dc.St.Aliases["net"]);
        // nạp lại: không còn hỏi, kể cả máy khác mở lại
        dc.LinkFile("xuong", moi);
        Assert.Empty(dc.Props); Assert.Empty(dc.P1.Xuong!.Props);
        var again = new DoiChieuService(() => _s.Lan, _s.Session, _s.Audit, _s.Settings, _dir); again.Load();
        Assert.Empty(again.Props); Assert.Contains("tong kg", again.St.Aliases["net"]);
    }

    [Fact]
    public void Chen_cot_phia_truoc_van_nhan_dung_theo_ten_khong_hoi()
    {
        var dc = Setup(Xuong("x.xlsx", "SỐ LƯỢNG (KG)"));
        dc.LinkFile("xuong", Xuong("x3.xlsx", "SỐ LƯỢNG (KG)", chenCotDau: true));
        Assert.Empty(dc.Props);
        Assert.Equal(5, dc.P1.Xuong!.Res.Map["net"]); Assert.Equal(4, dc.P1.Xuong.Res.Map["sl"]);
    }

    [Fact]
    public void Nguoi_dung_tu_gan_cot_luu_theo_ten_va_thang_so_voi_tu_doan()
    {
        var dc = Setup(Xuong("x.xlsx", "SỐ LƯỢNG (KG)"));
        var x = dc.P1.Xuong!;
        dc.SaveCols(x, new Dictionary<string, int>(x.Res.Map) { ["net"] = 2 }, null);      // cố ý chọn NET (kg/kiện)
        Assert.Equal(2, dc.P1.Xuong!.Res.Map["net"]);
        dc.ResetCols(dc.P1.Xuong); Assert.Equal(4, dc.P1.Xuong!.Res.Map["net"]);
    }

    [Fact]
    public void Resolve_khong_doan_bua_khi_khong_co_cot_nao_hop()
    {
        var aoa = new List<object?[]> { new object?[] { "NGÀY", "KHÁC", "A", "B" }, new object?[] { D1.ToOADate(), "x", "y", "z" } };
        var rs = DcxCols.Resolve(aoa, 0, new Dictionary<string, int> { ["net"] = 2 }, new Dictionary<string, string> { ["net"] = "SỐ LƯỢNG (KG)" }, null);
        Assert.Contains("net", rs.Lost.Concat(rs.Proposals.Select(p => p.Field)));
        Assert.DoesNotContain(rs.Proposals, p => p.Field == "net" && p.Sure && p.J == 0);
    }

    [Fact]
    public void Cot_khong_tieu_de_chon_duoc_va_nho_theo_vi_tri_371()
    {
        var aoa = new List<object?[]> { new object?[] { "NGÀY", "MÃ", "SL", "NET", null } };
        for (var i = 0; i < 6; i++) aoa.Add(new object?[] { D1.ToOADate(), "VLTOIBNJCGR004150IAA1", 10.0 + i, 0.5, (10.0 + i) * 0.5 });
        var heads = DcxEngine.HeaderList(aoa, 0);
        Assert.Contains(heads, h => h.J == 4 && h.Blank);                 // hiện trong danh sách chọn cột (E)
        var rs = DcxCols.Resolve(aoa, 0, new Dictionary<string, int> { ["net"] = 4 }, new Dictionary<string, string> { ["net"] = "(không có tiêu đề)" }, null);
        Assert.Equal(4, rs.Map["net"]);                                   // nhớ theo chữ cái cột
        Assert.Empty(rs.Proposals);
    }
}
