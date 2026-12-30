using System.Text.Json.Nodes;
using KhoLanh.Core.Grid;
using KhoLanh.Core.TongHop;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.522: tên hàng tự ghép dùng dấu phẩy như file gốc; tên « • » đã lưu từ bản trước tự đổi khi đọc.</summary>
public class TenHangDauPhay522Tests : IDisposable
{
    private const string Ma = "VUTOICMJMUR00G118IAH1";
    private const string Cu = "Tôm TCT PTO tẩm bột Uchiko (An An) • IQF • Chính • Có HC (NPP, E500) • JAPAN • MATSUOKA • R00 • 11.8gr • 1.0 kg/gói • 10 gói/thùng";
    private const string Moi = "Tôm TCT PTO tẩm bột Uchiko (An An), IQF, Chính, Có HC (NPP, E500), JAPAN, MATSUOKA, R00, 11.8gr (1 kg x 10 gói)";

    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-ten-" + Guid.NewGuid().ToString("N"));
    private AppServices? _s;
    public void Dispose() { _s?.Lan.Dispose(); SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static readonly Dictionary<(int, string), string> Chuan = TongHopService.FixedCatalog()
        .SelectMany(k => k.Value.Select(e => (k.Key, e.Code, e.Name))).GroupBy(x => (x.Key, x.Code.Trim().ToUpperInvariant())).ToDictionary(g => g.Key, g => g.First().Name);
    private static string? Tra(int s, string c) => Chuan.GetValueOrDefault((s, c));

    [Fact]
    public void Ghep_va_doi_ten_cu()
    {
        Assert.Equal(Moi, TenHang.Ghep(Ma, Tra));
        Assert.Equal(Moi, TenHang.Phay(Cu));
        Assert.Equal(Moi, TenHang.Phay(Moi));
        Assert.Equal("", TenHang.Phay(null)); Assert.Equal("", TenHang.Ghep("ABC", Tra));
        Assert.Equal(" Tôm , 16/20 ", TenHang.Phay(" Tôm , 16/20 "));                 // không có « • » → không đụng
        Assert.Equal("Tôm, 40gr, 10 gói/thùng", TenHang.Phay("Tôm • 40gr • 10 gói/thùng"));   // 40gr là Size, không phải trọng lượng
        Assert.Equal("Tôm, IQF (0.800 kg/túi x 10túi/ctn)", TenHang.Phay("Tôm • IQF • Không có • XXX • 0.800 kg/túi • 10túi/ctn"));
        Assert.Equal("IQF, 16/20", TenHang.Ghep("ZZZZITNXXXXXX1620ZZZZ", (s, c) => s == 2 ? "IQF" : s == 8 ? "16/20" : null));   // đoạn chưa khai báo → bỏ qua
    }

    [Fact]
    public void Danh_sach_ten_goc_khong_con_dau_cham_giua()
    {   // 11.600 mã chuẩn: ghép theo mã phải trùng phần lớn tên thật của phần mềm kho, và đổi tên cũ phải ra đúng như ghép mới
        int n = 0, dung = 0, khac = 0;
        foreach (var (code, note) in TongHopService.DefaultCodes().Rows.Where(r => r.Code.Length == 21))
        {
            n++; var moi = TenHang.Ghep(code, Tra); Assert.DoesNotContain("•", moi);
            if (moi == note) dung++;
            var pos = 0; var cu = new List<string>();
            foreach (var d in TongHopService.Segs) { if (Tra(d.Seg, code.Substring(pos, d.Length).ToUpperInvariant()) is { Length: > 0 } t) cu.Add(t); pos += d.Length; }
            if (cu.Count > 1 && TenHang.Phay(string.Join(" • ", cu)) != moi) khac++;
        }
        Assert.True(dung > n * 0.8, $"{dung}/{n}");
        Assert.True(khac < n * 0.02, $"đổi tên cũ khác ghép mới: {khac}/{n}");
    }

    [Fact]
    public void Ten_da_luu_doi_o_moi_noi_doc()
    {
        Directory.CreateDirectory(_dir);
        var s = _s = new AppServices(Path.Combine(_dir, "kho.db"));
        s.Auth.CreateFirstAdmin("admin", "QT", "matkhau1"); s.Auth.Login("admin", "matkhau1");
        s.Lan.Write("tong-hop", new Dictionary<string, JsonArray?> { ["MaDaTao"] = new JsonArray(new JsonObject { ["STT"] = 1, ["Mã"] = Ma, ["Ghi chú"] = Cu }) });
        s.DanhMuc.Load(); Assert.Equal(Moi, s.DanhMuc.Rows[0].Note);
        s.TongHop.Load(); Assert.Equal(Moi, s.TongHop.Results.First(r => r.Code == Ma).Note);
        s.DoiChieu.LoadDictionaries(); Assert.Equal((Moi, 10d), s.DoiChieu.CodeList[Ma]);   // đọc được cả trọng lượng 1 kg x 10
        Assert.Equal(Moi, KhoLanh.Core.Entry.MaGoiY.ReadCatalog(s.Lan).First(x => x.Code == Ma).Note);
        // trang nhập đã tự điền tên kiểu cũ
        var p = s.Entry.Create("Trang 1", s.Entry.Templates().First(t => t.Id == "kiem-ke"));
        var cols = p.Columns.Append(new GridColumn("tenx", "Tên hàng", 200)).ToList(); var ma = cols.FindIndex(c => c.Header == "Mã hàng");
        var row = new string[cols.Count]; Array.Fill(row, ""); row[ma] = Ma; row[^1] = Cu;
        p = s.Entry.Save(p, cols, new[] { row });
        Assert.Equal(Moi, s.Entry.Load(p)[0][cols.Count - 1]);
    }
}
