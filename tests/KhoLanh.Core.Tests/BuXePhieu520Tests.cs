using KhoLanh.Core.LichXuat;
using KhoLanh.Core.PhieuKho;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.LichXuat.LichXuatEmail;

namespace KhoLanh.Core.Tests;

/// <summary>1.520 — lịch đã có seal / xe từ thư khác mẫu nhưng phiếu xuất kho (đã có số cont + số điện thoại) thì chưa (người dùng báo 29/12/2026).</summary>
public class BuXePhieu520Tests : IDisposable
{
    private const string Thu = "Thông tin xe:\n- Xe: 51c12399\n- ĐT 0900000010\n- TX nguyen van a\n- Cont: YMLU1234567\n- Seal: YMAW111222\n- Nhiệt độ: -18oC";
    private static readonly DateTime Now = new(2026, 12, 29, 9, 0, 0);
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-bx-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private LichXuatService Lx => _s.LichXuat;

    public BuXePhieu520Tests()
    {
        Directory.CreateDirectory(_dir); _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1"); _s.Auth.Login("admin", "matkhau1"); Lx.Now = () => Now;
        Lx.Add(new LichXuatService.Input { Ngay = "2026-12-29", Lsx = "26.12.097" });
        Lx.ProcessMessages(new() { new("x", "t", Now.AddMinutes(-30), "Người khác <nk@x.vn>", "Re: AN AN - LSX 26.12.097 - KEO DONG", Thu) }, new MailConfig { Auto = true, Days = 7 });
        Assert.Equal("Đã duyệt", Lx.EmailRows().Single().TrangThai);
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private Phieu Tao(Action<Xe> xe, string ngay = "2026-12-29", string so = "01")
    {
        var s = _s.PhieuKho; s.Load(); var p = s.NewPhieu(); p.Loai = "xuat_khau"; p.Lsx = "26.12.097"; p.Ngay = ngay; p.SoPhieu = so; xe(p.Xe); return s.Save(p);
    }
    private string XeOf(string id) { _s.PhieuKho.Load(); var x = _s.PhieuKho.List.Single(z => z.Id == id).Xe; return $"{x.Cont}|{x.SoXe}|{x.Seal}|{x.TaiXe}|{x.Sdt}"; }

    [Fact]
    public void Phieu_da_lap_chi_co_cont_va_dien_thoai_duoc_dien_not()
    {
        var p = Tao(x => { x.Cont = "YMLU1234567"; x.Sdt = "0900000010"; });
        Assert.Single(Lx.BuXePhieu(force: true));
        Assert.Equal("YMLU1234567|51C12399|YMAW111222|nguyen van a|0900000010", XeOf(p.Id));
        Assert.Empty(Lx.BuXePhieu(force: true));   // không ghi lại lần nữa
    }

    [Fact]
    public void Mo_lich_xuat_cung_dien_khong_can_quet_thu()
    {
        var p = Tao(x => x.Sdt = "0900000010");
        var lx2 = new AppServices(Path.Combine(_dir, "kho.db")); lx2.Auth.Login("admin", "matkhau1"); lx2.LichXuat.Now = () => Now;
        lx2.LichXuat.Load();
        Assert.Equal("YMLU1234567|51C12399|YMAW111222|nguyen van a|0900000010", XeOf(p.Id));
    }

    [Fact]
    public void Khong_de_o_go_tay()
    {
        var a = Tao(x => { x.Cont = "YMLU1234567"; x.Seal = "TAY999"; x.Sdt = "0911111111"; });
        Lx.BuXePhieu(force: true);
        Assert.Equal("YMLU1234567|51C12399|TAY999||0911111111", XeOf(a.Id));   // điện thoại khác thư → không ghép tên tài xế của thư
    }

    [Fact]
    public void Cont_khac_ngay_xa_hoac_nhieu_chuyen_thi_khong_dien()
    {
        var khac = Tao(x => { x.Cont = "TEMU7654321"; x.Sdt = "0900000010"; });
        var xa = Tao(x => x.Sdt = "0900000010", "2026-12-20", "02");
        var chuaRo = Tao(x => x.Sdt = "0900000010", so: "03");   // cùng LSX còn phiếu khác → chưa biết thư của chuyến nào
        Assert.Empty(Lx.BuXePhieu(force: true));
        Assert.Equal("TEMU7654321||||0900000010", XeOf(khac.Id)); Assert.Equal("||||0900000010", XeOf(xa.Id)); Assert.Equal("||||0900000010", XeOf(chuaRo.Id));
    }

    [Fact]
    public void Phieu_dang_mo_ban_cu_luu_lai_khong_xoa_phan_vua_dien()
    {
        var p = Tao(x => { x.Cont = "YMLU1234567"; x.Sdt = "0900000010"; });
        var mo = PhieuKhoCore.Clone(_s.PhieuKho.List.Single(z => z.Id == p.Id));
        Lx.BuXePhieu(force: true);
        mo.Khach = "KH mới"; mo.Xe.SoXe = "60H-11111";
        _s.PhieuKho.Save(mo);
        Assert.Equal("YMLU1234567|60H-11111|YMAW111222|nguyen van a|0900000010", XeOf(p.Id));
        Assert.Equal("KH mới", _s.PhieuKho.List.Single(z => z.Id == p.Id).Khach);
    }

    [Fact]
    public void Phieu_da_doi_noi_khac_ngoai_thong_tin_xe_thi_bao_trung()
    {
        var p = Tao(x => { }); var mo = PhieuKhoCore.Clone(p);
        var kia = new PhieuKhoService(() => _s.Lan, _s.Session, _s.Audit); kia.Load();
        var q = PhieuKhoCore.Clone(kia.List.Single(z => z.Id == p.Id)); q.Khach = "A"; kia.Save(q);
        mo.Khach = "B";
        Assert.Throws<KhoLanh.Core.Modules.SheetConflictException>(() => _s.PhieuKho.Save(mo));
        _s.PhieuKho.Load(); Assert.Equal("KH mới", _s.PhieuKho.Save(((Func<Phieu>)(() => { mo.Khach = "KH mới"; return mo; }))()).Khach);
    }
}
