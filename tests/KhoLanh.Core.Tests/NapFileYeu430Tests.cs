using ClosedXML.Excel;
using KhoLanh.Core.ChamCong;
using KhoLanh.Core.ChungTu;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.Entry;
using KhoLanh.Core.Grid;
using KhoLanh.Core.TongHop;
using KhoLanh.Core.TonKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.430 — các chỗ nạp file còn «đoán im lặng»: ô gộp, dòng tiêu đề không ở dòng 1, cột đổi tên (tên đồng nghĩa + tên đã nhớ).</summary>
public class NapFileYeu430Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "kl-nap430-" + Guid.NewGuid().ToString("N"));
    public NapFileYeu430Tests() => Directory.CreateDirectory(_tmp);
    public void Dispose() { try { Directory.Delete(_tmp, true); } catch { } }

    private string Xlsx(string name, Action<IXLWorksheet> fill)
    {
        var p = Path.Combine(_tmp, name);
        using var wb = new XLWorkbook(); fill(wb.AddWorksheet("Sheet1")); wb.SaveAs(p);
        return p;
    }

    private static void Row(IXLWorksheet ws, int r, params object?[] v)
    {
        for (var c = 0; c < v.Length; c++)
            switch (v[c])
            {
                case null: break;
                case double d: ws.Cell(r, c + 1).Value = d; break;
                case int i: ws.Cell(r, c + 1).Value = i; break;
                case DateTime t: ws.Cell(r, c + 1).Value = t; break;
                default: ws.Cell(r, c + 1).Value = v[c]!.ToString(); break;
            }
    }

    // ------------------------------------------------------------------ chung

    [Fact]
    public void Dong_tieu_de_khop_nhieu_cot_nhat_bo_dong_ten_bao_cao()
    {
        var g = new List<string[]>
        {
            new[] { "BÁO CÁO TỒN KHO", "", "" }, new[] { "Ngày in: 15/12/2026", "", "" },
            new[] { "VT", "Mã", "SL" }, new[] { "TG1.A.01.1.1", "M1", "5" },
        };
        var defs = EntryService.CotNapCua(new[] { new GridColumn("c0", "Vị trí"), new GridColumn("c1", "Mã hàng"), new GridColumn("c2", "Số lượng") });
        Assert.Equal(2, NapLuoi.DongTieuDe(g, defs));
        Assert.Equal(2, NapLuoi.DongTieuDe(g));   // không có cột mẫu: dòng nhiều ô chữ nhất
        var m = NapLuoi.Khop(g[2], defs);
        Assert.Equal(0, m["Vị trí"]); Assert.Equal(1, m["Mã hàng"]); Assert.Equal(2, m["Số lượng"]);
    }

    [Fact]
    public void Khop_uu_tien_dung_ten_roi_ten_da_nho_roi_dong_nghia()
    {
        var defs = new[] { new MauFile.Cot("Số lượng", "SL", "Số kiện"), new MauFile.Cot("Mã hàng", "Mã") };
        var heads = new[] { "Số kiện", "Mã", "Số lượng", "Code mới" };
        var m = NapLuoi.Khop(heads, defs);
        Assert.Equal(2, m["Số lượng"]);   // đúng tên thắng tên đồng nghĩa đứng trước
        Assert.Equal(1, m["Mã hàng"]);
        var al = new Dictionary<string, List<string>> { [MauFile.Key("Mã hàng")] = new() { "Code mới" } };
        Assert.Equal(3, NapLuoi.Khop(heads, defs, al)["Mã hàng"]);   // tên đã nhớ thắng tên đồng nghĩa
    }

    // ------------------------------------------------------------------ Nhập Excel trang Kiểm kê

    [Fact]
    public void Nhap_excel_kiem_ke_o_gop_dien_xuong_moi_dong_va_tieu_de_khong_o_dong_1()
    {
        var p = Xlsx("kk.xlsx", ws =>
        {
            ws.Cell(1, 1).Value = "PHIẾU KIỂM KÊ KHO TG1"; ws.Range(1, 1, 1, 4).Merge();
            Row(ws, 3, "Vị trí", "Mã hàng", "SL", "Ghi chú");
            Row(ws, 4, "TG1.A.01.1.1", "M1", 10.0, "a");
            Row(ws, 5, null, "M2", 4.0, null);
            Row(ws, 6, null, "M3", 2.0, null);
            Row(ws, 7, "TG1.A.01.1.2", "M4", 1.0, null);
            ws.Range(4, 1, 6, 1).Merge();   // Vị trí gộp cho 3 dòng
        });
        var pageCols = new[] { new GridColumn("c0", "Vị trí"), new GridColumn("c1", "Mã hàng"), new GridColumn("c2", "Số lượng"), new GridColumn("c3", "Ghi chú") };
        var defs = EntryService.CotNapCua(pageCols);
        var d = EntryService.ReadExcelDoc(p, null, true, defs);
        Assert.Equal(3, d.HeaderRow);
        Assert.Equal(new[] { "Vị trí", "Mã hàng", "SL", "Ghi chú" }, d.Cols.Select(c => c.Header));
        Assert.Equal(4, d.Rows.Count);
        Assert.Equal(new[] { "TG1.A.01.1.1", "TG1.A.01.1.1", "TG1.A.01.1.1", "TG1.A.01.1.2" }, d.Rows.Select(r => r[0]));
        Assert.Equal(2, d.MergedCells);
        var map = EntryService.KhopCot(d.Cols.Select(c => c.Header).ToList(), defs, null);
        Assert.Equal(new[] { 0, 1, 2, 3 }, map);   // «SL» = Số lượng
        // chữ ký cũ (Tổng hợp / Danh mục đọc không tiêu đề) giữ cột A…
        var (cols, rows, _) = EntryService.ReadExcel(p, null, firstRowHeader: false);
        Assert.Equal("A", cols[0].Header); Assert.Equal("PHIẾU KIỂM KÊ KHO TG1", rows[0][0]);
    }

    [Fact]
    public void Nhap_excel_kiem_ke_doc_csv()
    {
        var p = Path.Combine(_tmp, "kk.csv");
        File.WriteAllText(p, "Mã hàng,Số lượng\nM1,3\nM2,4\n");
        var d = EntryService.ReadExcelDoc(p);
        Assert.Equal(2, d.Rows.Count); Assert.Equal("M2", d.Rows[1][0]); Assert.Equal(1, d.HeaderRow);
    }

    // ------------------------------------------------------------------ Xuất kiểm

    [Fact]
    public void Xuat_kiem_nhan_cot_doi_ten_va_ten_da_nho()
    {
        var d = new DateTime(2026, 12, 3).ToOADate();
        var aoa = new List<object?[]>
        {
            new object?[] { "Báo cáo nhập xuất chi tiết" },
            new object?[] { "Ngày CT", "Mã HH", "Tên hàng", "SL", "Net (kg)", "Loại CT" },
            new object?[] { d, "M1", "x", 2.0, 10.0, "Xuất kiểm hàng" },
        };
        var r = XuatKiem.Build(aoa);
        Assert.True(r.Ok, r.Err); Assert.Single(r.Groups); Assert.Equal(10, r.TotNet);

        aoa[1][5] = "Kiểu phiếu";   // tên lạ → thiếu cột, có tiêu đề để chọn
        var bad = XuatKiem.Build(aoa);
        Assert.False(bad.Ok); Assert.Contains("Loại chứng từ", bad.Err); Assert.Contains("Kiểu phiếu", bad.Headers);
        var al = new Dictionary<string, List<string>> { [MauFile.Key("Loại chứng từ")] = new() { "Kiểu phiếu" } };
        Assert.True(XuatKiem.Build(aoa, al).Ok);
    }

    // ------------------------------------------------------------------ Chứng từ

    [Fact]
    public void Chung_tu_o_gop_ten_da_nho_va_bao_cot_size_doan()
    {
        var p = Xlsx("ct.xlsx", ws =>
        {
            Row(ws, 1, "Ngày chứng từ", "Mã hàng", "Tên hàng", null, "Số lượng", "Trọng lượng", "Net");
            Row(ws, 2, new DateTime(2026, 12, 1), "M1", "Tôm", "16/20", 2.0, 5.0, 10.0);
            Row(ws, 3, null, "M2", "Tôm", "21/25", 1.0, 5.0, 5.0);
            ws.Range(2, 1, 3, 1).Merge();
        });
        var pr = ChungTuService.Parse(ChungTuService.ReadRaw(p));
        Assert.Equal("", pr.Error);
        Assert.Equal(2, pr.Rows.Count);
        Assert.Equal(pr.Rows[0].NgayChungTu, pr.Rows[1].NgayChungTu);   // ngày gộp → cả 2 dòng
        Assert.Equal("21/25", pr.Rows[1].Size);
        Assert.Contains("Cột Size không có tiêu đề", pr.Warning);

        var raw = ChungTuService.ReadRaw(p); raw[0][1] = "Item";
        var thieu = ChungTuService.Parse(raw);
        Assert.Contains("Mã hàng", thieu.Error); Assert.Contains("Item", thieu.Headers);
        var al = new Dictionary<string, List<string>> { [MauFile.Key("Mã hàng")] = new() { "Item" } };
        Assert.Equal(2, ChungTuService.Parse(raw, al).Rows.Count);
    }

    // ------------------------------------------------------------------ Chấm công

    [Fact]
    public void Cham_cong_thieu_cot_hoi_chon_va_nho_ten()
    {
        var p = Xlsx("cc.xlsx", ws =>
        {
            Row(ws, 1, "Mã NV", "Tên nhân viên", "Ngày", "In", "Out");
            Row(ws, 2, "100", "A", "01/10/2026", "06:57", "16:31");
        });
        var e = Assert.Throws<CotThieuException>(() => ChamCongService.ReadFile(p));
        Assert.Contains("In", e.Headers);
        var al = new Dictionary<string, List<string>> { [MauFile.Key("Giờ vào")] = new() { "In" }, [MauFile.Key("Giờ ra")] = new() { "Out" } };
        var f = ChamCongService.ReadFile(p, al);
        Assert.Single(f.Rows); Assert.Equal("06:57", f.Rows[0].Vao);
    }

    // ------------------------------------------------------------------ Tổng hợp Bảng 1

    [Fact]
    public void Tong_hop_bang1_tieu_de_duoi_dong_ten_khong_doan_cot_ma_va_ngay_san_xuat()
    {
        var p = Xlsx("th.xlsx", ws =>
        {
            ws.Cell(1, 1).Value = "DỮ LIỆU THÁNG 12";
            Row(ws, 2, "STT", "Ngày SX", "Mã hàng", "Net");
            Row(ws, 3, 1, "01/12/2026", "M1", 5.0);
        });
        var t = TongHopService.ReadTable(p);
        Assert.Equal(2, t.HeaderRow);
        Assert.Equal("Mã hàng", t.CodeCol);
        Assert.Equal("", t.DateCol);                   // chỉ có Ngày SX → không tự lấy, màn hình hỏi
        Assert.Equal(new[] { "Ngày SX" }, TongHopService.CotNgay(t));
        Assert.Single(t.Rows);

        var p2 = Xlsx("th2.xlsx", ws => { Row(ws, 1, "STT", "Item", "Net"); Row(ws, 2, 1, "M1", 5.0); });
        Assert.Equal("", TongHopService.ReadTable(p2).CodeCol);   // trước đây lấy cột đầu tiên (STT)
    }
}
