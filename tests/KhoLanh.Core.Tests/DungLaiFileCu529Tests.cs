using System.Text.Json.Nodes;
using ClosedXML.Excel;
using KhoLanh.Core.TonKho;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.529 — Lịch sử nạp › «Dùng lại file này»: lấy lại tồn của lần nạp cũ (người dùng 31/12/2026).</summary>
public class DungLaiFileCu529Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-529-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    public DungLaiFileCu529Tests()
    {
        Directory.CreateDirectory(_dir); _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1");
        _s.LichXuat.Now = () => new DateTime(2026, 12, 31, 9, 0, 0);
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private string File(string name, int ton, string sheet = "Ton")
    {
        var p = Path.Combine(_dir, name); using var wb = new XLWorkbook();
        foreach (var sh in new[] { "Ton", "Khac" })
        {
            var ws = wb.AddWorksheet(sh); var h = new[] { "Mã hàng", "Tên hàng", "Size", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng", "Tồn cuối (NET)", "Tình trạng" };
            for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
            var v = new[] { "VTOMSABCDKHMB1162010QC", "Tôm sú PTO (1kg x 10)", "16/20", "", "LSX 27.01.083-20/12", "Kiện", "", "10", "", "Thành phẩm" };
            for (var c = 0; c < v.Length; c++) ws.Cell(2, c + 1).Value = v[c];
            var q = sh == sheet ? ton : ton + 1; ws.Cell(2, 7).Value = q; ws.Cell(2, 9).Value = q * 10;
        }
        wb.SaveAs(p); return p;
    }
    private double Ton() { _s.AnAn.Load(); return _s.AnAn.D.SumAll("Tồn cuối") ?? -1; }
    private JsonObject Dot(string file) => _s.AnAn.History().First(x => NapExcel.S(x["fileName"]) == file);

    [Fact]
    public void Lay_lai_ton_cu_roi_hoan_tac_ve_ton_moi()
    {
        var a = _s.AnAn; a.Load();
        var cu = File("TON KHO 20.12.xlsx", 500); a.Commit(a.Preview(cu));
        a.Commit(a.Preview(File("TON KHO 29.12.xlsx", 900)));
        Assert.Equal(900, Ton()); Assert.False(a.D.TonCu);

        var pv = a.Preview(cu, NapExcel.NapLai.Of(Dot("TON KHO 20.12.xlsx")));
        Assert.True(pv.TonCu); Assert.False(pv.Blocking);
        a.Commit(pv);
        Assert.Equal(500, Ton()); Assert.True(a.D.TonCu);

        var log = a.History(); a.UndoNap(NapExcel.S(NapExcel.LastApplied(log)!["id"]));
        Assert.Equal(900, Ton()); Assert.False(a.D.TonCu);
    }

    [Fact]
    public void Giu_ngay_go_tay_va_sheet_cua_dot_cu()
    {
        var a = _s.AnAn; a.Load();
        var cu = File("ton kho.xlsx", 500, "Khac"); a.Commit(a.Preview(cu)); a.SwitchSheet("Khac"); a.SetDataDate("20/12/2026");
        a.Commit(a.Preview(File("TON KHO 29.12.xlsx", 900)));
        var d = Dot("ton kho.xlsx"); Assert.Equal(a.Preview(cu, NapExcel.NapLai.Of(d)).DataDate, NapExcel.S(d["dataDate"])); Assert.NotEqual("", NapExcel.S(d["dataDate"]));
        a.Commit(a.Preview(cu, NapExcel.NapLai.Of(d)));
        Assert.Equal(500, Ton()); Assert.Equal("Khac", a.D.CurrentSheet);
    }

    [Fact]
    public void Ton_cu_khong_dien_vao_list_va_phieu_file_moi_thi_co()
    {
        var a = _s.AnAn; a.Load(); _s.LichXuat.Auto = false;
        var cu = File("TON KHO 20.12.xlsx", 500); a.Commit(a.Preview(cu));
        a.Commit(a.Preview(File("TON KHO 29.12.xlsx", 900)));
        a.Commit(a.Preview(cu, NapExcel.NapLai.Of(Dot("TON KHO 20.12.xlsx"))));
        var td = _s.Modules.ReadSheet("ton-kho-an-an", AnAnStore.STheoDoi).ToJsonString();
        a.Load(); Assert.Equal(td, _s.Modules.ReadSheet("ton-kho-an-an", AnAnStore.STheoDoi).ToJsonString());
        _s.LichXuat.Auto = true;
        Assert.Null(_s.LichXuat.TheoTonMoi()); _s.PhieuKho.Load(); Assert.Null(_s.PhieuKho.FindList("27.01.083"));
        _s.LichXuat.Auto = false; a.Commit(a.Preview(File("TON KHO 30.12.xlsx", 950))); _s.LichXuat.Auto = true;
        Assert.False(a.D.TonCu); _s.LichXuat.TheoTonMoi(); _s.PhieuKho.Load();
        Assert.Equal(950, _s.PhieuKho.FindList("27.01.083")!.Data.Rows.Sum(r => r.Qty.Values.Sum()));
    }

    [Fact]
    public void File_moi_nhat_dung_lai_thi_khong_phai_ton_cu()
    {
        var a = _s.AnAn; a.Load();
        a.Commit(a.Preview(File("TON KHO 20.12.xlsx", 500)));
        var moi = File("TON KHO 29.12.xlsx", 900); a.Commit(a.Preview(moi));
        a.Commit(a.Preview(File("TON KHO 28.12.xlsx", 800)));   // nạp nhầm file ngày trước
        Assert.False(a.Preview(moi, NapExcel.NapLai.Of(Dot("TON KHO 29.12.xlsx"))).TonCu);
    }
}
