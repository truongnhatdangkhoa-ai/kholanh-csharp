using System.Text.Json.Nodes;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.KiemTraViTri;
using KhoLanh.Core.ViTri;
using Xunit;
using static KhoLanh.Core.SoDo.SoDoCore;

namespace KhoLanh.Core.Tests;

/// <summary>1.459 (người dùng: «app lấy tồn từ tồn vị trí đã trừ tồn nên ra sai, cần lấy theo file gốc nạp vào»): Kiểm tra vị trí so với tồn FILE GỐC
/// = Tồn theo vị trí (đã trừ) + phiếu xuất đang trừ của đợt nạp hiện tại.</summary>
public class TonGoc459Tests
{
    private const double Nap = 1_766_000_000_000;   // importedAt (ms)
    private static string Iso(DateTime local) => ViTriService.Iso(local);
    private static readonly DateTime NapLuc = DateTime.UnixEpoch.AddMilliseconds(Nap).ToLocalTime();

    private static JsonObject Slip(string id, bool deducted, double? loadAt, DateTime deductedAt, params (string Key, double Qty, bool FileDa)[] lines)
    {
        var o = new JsonObject { ["id"] = id, ["deducted"] = deducted, ["createdAt"] = Iso(deductedAt), ["deductedAt"] = Iso(deductedAt),
            ["lines"] = new JsonArray(lines.Select(l => (JsonNode)new JsonObject { ["key"] = l.Key, ["qty"] = l.Qty, ["fileDa"] = l.FileDa ? true : null }).ToArray()) };
        if (loadAt is double v) o["loadAt"] = v;
        return o;
    }
    private static JsonObject Store(params JsonObject[] s) => new() { ["slips"] = new JsonArray(s.Select(x => (JsonNode)x).ToArray()), ["seq"] = 5 };

    private static List<StockRow> Live() => new()
    {
        new() { Ma = "M1", Lo = "L1", Vt = "TG2.F.03.1.1", Sl = 40 },   // file 60, đã trừ 20
        new() { Ma = "M1", Lo = "L1", Vt = "TG2.F.03.1.1", Sl = 5 },    // dòng trùng #1, file 15, đã trừ 10
        new() { Ma = "M2", Lo = "L2", Vt = "TG2.F.04.1.1", Sl = 0 },    // xuất hết: file 8
    };

    [Fact]
    public void Cong_lai_phieu_dang_tru_cua_dot_hien_tai()
    {
        var st = Store(
            Slip("VT-01", true, Nap, NapLuc.AddHours(1), ("M1|L1|TG2.F.03.1.1#0", 20, false), ("M2|L2|TG2.F.04.1.1#0", 8, false)),
            Slip("VT-02", true, null, NapLuc.AddHours(2), ("M1|L1|TG2.F.03.1.1#1", 10, false)),          // không loadAt, tạo sau lần nạp = đợt hiện tại
            Slip("VT-03", false, Nap, NapLuc.AddHours(3), ("M1|L1|TG2.F.03.1.1#0", 99, false)),           // đã hủy trừ
            Slip("VT-04", true, 1, NapLuc.AddDays(-2), ("M1|L1|TG2.F.03.1.1#0", 50, false)),              // đợt cũ (đã khóa)
            Slip("VT-05", true, Nap, NapLuc.AddHours(1), ("M2|L2|TG2.F.04.1.1#0", 3, true), ("X|Y|Z#0", 4, false)));   // fileDa: không bị trừ; dòng mất
        var tra = TonGoc.Active(TonGoc.FromSlips(st, Nap), Nap);
        var (rows, added, missing, nPhieu) = TonGoc.Restore(Live(), tra);
        Assert.Equal(new[] { 60.0, 15, 8 }, rows.Select(r => r.Sl));
        Assert.Equal(38, added);
        Assert.Equal(1, missing);
        Assert.Equal(2, nPhieu);   // VT-01, VT-02 (VT-05: dòng fileDa bỏ, dòng còn lại không còn trong tồn)
        Assert.Equal(40, Live()[0].Sl);   // không sửa danh sách gốc
    }

    [Fact]
    public void Khoa_kiem_ke_chi_cong_phieu_tru_truoc_luc_khoa()
    {
        var st = Store(
            Slip("VT-01", true, Nap, NapLuc.AddHours(1), ("M1|L1|TG2.F.03.1.1#0", 20, false)),
            Slip("VT-02", true, Nap, NapLuc.AddHours(5), ("M1|L1|TG2.F.03.1.1#0", 7, false)));
        var all = TonGoc.FromSlips(st, Nap);
        var lockTs = NapLuc.AddHours(3).ToString("yyyy-MM-dd'T'HH:mm");
        Assert.Equal(new[] { "VT-01" }, TonGoc.ForLock(all, Nap, lockTs).Select(t => t.Phieu));
        // khóa TRƯỚC lần nạp hiện tại → đợt cũ gần nhất trước lúc khóa
        var old = Nap - 86_400_000;
        var st2 = Store(Slip("VT-09", true, old, NapLuc.AddHours(-20), ("M1|L1|TG2.F.03.1.1#0", 4, false)), Slip("VT-01", true, Nap, NapLuc.AddHours(1), ("M1|L1|TG2.F.03.1.1#0", 20, false)));
        var lk2 = NapLuc.AddHours(-10).ToString("yyyy-MM-dd'T'HH:mm");
        Assert.Equal(new[] { "VT-09" }, TonGoc.ForLock(TonGoc.FromSlips(st2, Nap), Nap, lk2).Select(t => t.Phieu));
    }

    [Fact]
    public void Kiem_tra_vi_tri_dung_so_file_goc_khong_bao_lech()
    {
        // phần mềm (file gốc) 60 kiện ở ô; app đã làm phiếu xuất 20 → Tồn theo vị trí còn 40; kiểm kê đếm 60 (chưa xuất thật / phần mềm chính chưa trừ)
        var cfg = new Cfg { ["TG2"] = new List<KhuCfg> { new() { Khu = "F", D = 10, K = 4, T = 7 } } };
        var live = new List<StockRow> { new() { Ma = "M1", Lo = "L1", Vt = "TG2.F.03.1.1", Sl = 40, Tl = 10 } };
        var tra = TonGoc.Active(TonGoc.FromSlips(Store(Slip("VT-01", true, Nap, NapLuc.AddHours(1), ("M1|L1|TG2.F.03.1.1#0", 20, false))), Nap), Nap);
        var page = new KiemKeCore.Page { Id = "p1", Name = "KK", Columns = new() { "Vị trí", "Mã hàng", "Lô", "Số lượng" }, Rows = new() { new[] { "TG2.F.03.1.1", "M1", "L1", "60" } } };
        var lines = KiemKeCore.ExtractRows(new[] { page }).Rows;

        var daTru = KiemTraViTriCore.Run(Build(live, cfg, _ => null, (_, _) => ""), lines, _ => null);
        Assert.Single(daTru.LechSl);   // so với tồn đã trừ: báo lệch 20 (sai)
        var goc = KiemTraViTriCore.Run(Build(TonGoc.Restore(live, tra).Rows, cfg, _ => null, (_, _) => ""), lines, _ => null);
        Assert.Empty(goc.LechSl);
        Assert.Empty(goc.SaiViTri);
    }
}
