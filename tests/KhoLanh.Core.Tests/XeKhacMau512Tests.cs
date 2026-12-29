using KhoLanh.Core.LichXuat;
using KhoLanh.Core.PhieuKho;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.LichXuat.LichXuatEmail;

namespace KhoLanh.Core.Tests;

/// <summary>1.512 — thư «Thông tin xe» do người khác gửi, viết khác mẫu (ảnh người dùng gửi 29/12/2026).</summary>
public class XeKhacMau512Tests : IDisposable
{
    private const string Anh = "Dear All!\n\nThông tin xe:\n- Xe: 51c12399\n- ĐT 0900000010\n- TX nguyen van a\n- Cont: YMLU1234567\n- Seal: YMAW111222\n- Nhiệt độ: -18oC\n\nThanks!\n\nVào Thứ 3, 29 thg 12, 2026 vào lúc 08:02 X <x@y.z> đã viết:\n> cũ";
    private static readonly DateTime Now = new(2026, 12, 29, 9, 0, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-xk-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private LichXuatService Lx => _s.LichXuat;
    private static readonly MailConfig Cfg = new() { Auto = true, Days = 7 };

    public XeKhacMau512Tests()
    {
        Directory.CreateDirectory(_dir); _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1"); Lx.Now = () => Now;
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static string Doc(string t) { var x = PhieuKhoCore.ParseXeEmail(t).Xe; return string.Join("|", new[] { "soXe", "sdt", "taiXe", "cont", "seal", "booking", "nhietDo" }.Select(k => x.GetValueOrDefault(k, ""))); }

    [Theory]
    [InlineData(Anh, "51C12399|0900000010|nguyen van a|YMLU1234567|YMAW111222||-18℃")]
    [InlineData("Xe 51C-989.45, tx Trần Văn Bé 0900 000 011, cont TEMU 765432-1, seal AB123456", "51C-989.45|0900000011|Trần Văn Bé|TEMU7654321|AB123456||")]
    [InlineData("Biển số: 60H-12345\nTài xế: Lê C - 0900000012\nCont/Seal: YMLU1234567 / YMAW111222", "60H-12345|0900000012|Lê C|YMLU1234567|YMAW111222||")]
    [InlineData("BKS 77H-09023\nLái xe: Võ D\nSĐT tài xế: 0900000013\nContainer no: FBIU5295068\nNiêm chì: 998877\nBKG: SGN123456\nTemp: -20", "77H-09023|0900000013|Võ D|FBIU5295068|998877|SGN123456|-20℃")]
    [InlineData("Số xe: 51C-12345\nSố cont: YMLU1234567 / Số seal: YMAW111222", "51C-12345|||YMLU1234567|YMAW111222||")]
    [InlineData("Cont:\nYMLU1234567\nSeal:\nYMAW111222\nXe:\n51C12399", "51C12399|||YMLU1234567|YMAW111222||")]
    // không nhận bừa
    [InlineData("Cont: 1x40RF\nXe: 2 chiếc\nSeal: chưa có\nTài xế sẽ đến lúc 8h\nThanks\nTel: 0283123456", "||||||")]
    public void Doc_cac_kieu_viet(string thu, string dung) => Assert.Equal(dung, Doc(thu));

    [Theory]
    [InlineData(Anh, XeMuc.Chac)]
    [InlineData("Cont YMLU1234567\nSeal YMAW111222", XeMuc.ChuaChac)]
    [InlineData("Xe 51C12399 cont YMLU1234567 seal AA12345\nXe 51C98946 cont TEMU7654321 seal AA12346", XeMuc.ChuaChac)]
    [InlineData("BP Kho An An gửi List xuất hàng ngày 29/12\nNgười nhận hàng : A ( 0900000010 )\nCont/Xe : YMLU1234567 / 51C12399\nSeal : YMAW111222", XeMuc.Khong)]
    [InlineData("Booking: SGN123456\nCont: 1x40RF\nNhiệt độ: -18\nCut-off 12h ngày 30/12", XeMuc.Khong)]
    public void Phan_loai(string thu, XeMuc m) => Assert.Equal(m, DocThongTinXe(thu));

    private const string Td = "AN AN - LSX 26.12.097 - KEO DONG";
    private static Msg M(string id, string text, int phut = -30, string td = "Re: " + Td, string th = "t") => new(id, th, Now.AddMinutes(phut), "Người khác <nk@x.vn>", td, text);
    private Lich Lich(string lsx = "26.12.097") => Lx.Add(new LichXuatService.Input { Ngay = "2026-12-29", Lsx = lsx });
    private ContRow Dong() { Lx.Load(); return Lx.BuildHome("2026-12-29").Today.Single(); }

    [Fact]
    public void Thu_trong_anh_tu_ghi_cont_seal_vao_lich()
    {
        Lich(); Lx.ProcessMessages(new() { M("x", Anh) }, Cfg);
        Assert.Equal("Đã duyệt", Lx.EmailRows().Single().TrangThai);
        var d = Dong(); Assert.Equal(("YMLU1234567", "YMAW111222", "51C12399"), (d.Cont, d.Seal, d.Xe));
    }

    [Theory]
    [InlineData("Thông tin xe LSX 26.12.097")]          // thư mới, không bấm trả lời
    [InlineData("LSX 26.12.097")]                        // tiêu đề thiếu từ khóa
    public void Thu_moi_co_LSX_la_thong_tin_xe_khong_phai_tao_lich(string td)
    {
        Lich(); Lx.ProcessMessages(new() { M("x", Anh, td: td) }, Cfg);
        Assert.Equal("xe", Lx.EmailRows().Single().HanhDong); Assert.Equal("YMLU1234567", Dong().Cont);
    }

    [Fact]
    public void Thu_chua_chac_thi_cho_duyet_quet_lai_van_cho_sua_roi_gan()
    {
        var l = Lich(); var thu = new List<Msg> { M("x", "Cont YMLU1234567\nSeal YMAW111222") };
        for (var i = 0; i < 2; i++) { Lx.ProcessMessages(thu, Cfg); Assert.True(Lx.EmailRows().Single() is { ChoLich: true, KhongChac: true }); Assert.Equal("", Dong().Cont); }
        Assert.Equal(l.Id, Lx.XeCandidates(Lx.EmailRows().Single())[0].Ids.Single());
        Lx.LuuXeTay(new[] { l.Id }, new Xe { Cont = "YMLU1234567", Seal = "YMAW111223", SoXe = "51C12399" }, "x");
        var d = Dong(); Assert.Equal(("YMLU1234567", "YMAW111223", "51C12399"), (d.Cont, d.Seal, d.Xe));
        Lx.HoanGanXe("x"); d = Dong(); Assert.Equal(("", ""), (d.Cont, d.Seal)); Assert.Contains("YMAW111222", Lx.EmailRows().Single().GhiChu);
    }

    [Fact]
    public void Thu_cu_nay_moi_nhan_ra_khong_de_so_da_go_tay()
    {
        var l = Lich(); Lx.ProcessMessages(new(), Cfg); Lx.SetContSo(new[] { l.Id }, "TEMU7654321");
        Lx.ProcessMessages(new() { M("x", Anh, -60) }, Cfg);
        Assert.Equal("TEMU7654321", Dong().Cont); Assert.True(Lx.EmailRows().Single().ChoLich);
    }

    [Fact]
    public void Nhap_tay_luu_ca_seal_phieu_tao_sau_tu_dien_nhan_vien_lam_duoc()
    {
        var l = Lich();
        _s.Auth.CreateUser("nhanvien", "Nhân viên", "matkhau3", KhoLanh.Core.Models.Roles.Staff); _s.Auth.Login("nhanvien", "matkhau3");
        Assert.True(Lx.CanEdit); Lx.Load(); Lx.LuuXeTay(new[] { l.Id }, new Xe { Cont = "ymlu 1234567", Seal = "YMAW111222", TaiXe = "Nguyễn Văn A" }); Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => Lx.LuuXeTay(new[] { l.Id }, new Xe { Seal = "1" }, "x"));
        _s.Auth.Login("admin", "matkhau1"); Lx.Load();
        var d = Dong(); Assert.Equal(("YMLU1234567", "YMAW111222"), (d.Cont, d.Seal));
        var (p, _, _) = Lx.CreatePhieu(new[] { l.Id }); _s.PhieuKho.Load();
        var x = _s.PhieuKho.List.Single(z => z.Id == p.Id).Xe; Assert.Equal(("YMAW111222", "Nguyễn Văn A"), (x.Seal, x.TaiXe));
        Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => Lx.LuuXeTay(new[] { l.Id }, new Xe()));
    }

    [Fact]
    public void Nhap_tay_vao_phieu_da_co_va_hoan_tac()
    {
        var l = Lich(); var (p, _, _) = Lx.CreatePhieu(new[] { l.Id });
        Lx.LuuXeTay(new[] { l.Id }, new Xe { Cont = "YMLU1234567", Seal = "YMAW111222" });
        _s.PhieuKho.Load(); Assert.Equal("YMAW111222", _s.PhieuKho.List.Single(z => z.Id == p.Id).Xe.Seal);
        Lx.HoanGanXe(Lx.EmailRows().Single().Id);
        _s.PhieuKho.Load(); Assert.Equal("", _s.PhieuKho.List.Single(z => z.Id == p.Id).Xe.Seal); Assert.Empty(Lx.EmailRows()); Assert.Equal("", Dong().Cont);
    }
}
