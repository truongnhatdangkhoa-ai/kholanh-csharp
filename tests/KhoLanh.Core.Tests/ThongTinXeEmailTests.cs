using KhoLanh.Core.LichXuat;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.122 — email «Thông tin xe» / đổi lịch như app cũ (ảnh người dùng: phiếu LSX 26.09.020 tự tạo chỉ có Số cont, thiếu tài xế / SĐT / số xe / seal / booking).</summary>
public class ThongTinXeEmailTests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-xe-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _s;
    private static readonly DateTime Now = new(2026, 11, 26, 9, 0, 0);
    private LichXuatService Lx => _s.LichXuat;
    private static readonly MailConfig Cfg = new() { Auto = true, Days = 7 };

    // đúng nội dung thư trong ảnh người dùng gửi
    private const string XeMail = "Dear All!\n\nThông tin xe:\nHọ tên tài xế: Lê Minh Đức\nSố điện thoại: 0939177714\nSố xe: 51C-63773\nSố cont: IAAU8692960\nSố seal: IAAJ420482\nSố booking: A59GX37929\nNhiệt độ cài đặt cont: -18℃\n\nThanks!\n\nVào Thứ 5, 26 thg 11, 2026 vào lúc 08:15 tien ha <a@b.vn> đã viết:\n> cũ";

    public ThongTinXeEmailTests()
    {
        Directory.CreateDirectory(_dir);
        _s = new AppServices(Path.Combine(_dir, "kho.db"));
        _s.Auth.CreateFirstAdmin("admin", "Quản trị", "matkhau1");
        _s.Auth.Login("admin", "matkhau1");
        Lx.Now = () => Now;
    }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static LichXuatEmail.Msg M(string id, string th, DateTime d, string from, string subj, string text) => new(id, th, d, from, subj, text);
    private static List<LichXuatEmail.Msg> Chuoi(params LichXuatEmail.Msg[] more)
    {
        var l = new List<LichXuatEmail.Msg> { M("g", "t", Now.AddDays(-3), "Sale <sale@an.vn>", "AN AN - LSX 26.09.020 - TOYO REIZO - KEO DONG - ETD 26/11", "x") };
        l.AddRange(more); return l;
    }

    [Fact]
    public void Thu_xe_den_truoc_khi_co_phieu_thi_phieu_tao_sau_du_thong_tin_xe()
    {
        var lich = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        var r = Lx.ProcessMessages(Chuoi(M("x", "t", Now.AddMinutes(-40), "tien ha <ha@x.vn>", "Re: AN AN - LSX 26.09.020 - TOYO REIZO - KEO DONG - ETD 26/11", XeMail)), Cfg);
        var row = Lx.EmailRows().Single(e => e.Id == "x");
        Assert.Equal("Đã duyệt", row.TrangThai);
        Assert.Contains("chưa có phiếu", row.KetQua);
        Lx.Load(); Assert.Equal("IAAU8692960", Lx.Rows.Single().ContSo);

        var (p, created, notes) = Lx.CreatePhieu(new[] { lich.Id });
        Assert.True(created);
        _s.PhieuKho.Load(); var x = _s.PhieuKho.List.Single(z => z.Id == p.Id).Xe;
        Assert.Equal("Lê Minh Đức", x.TaiXe); Assert.Equal("0939177714", x.Sdt); Assert.Equal("51C-63773", x.SoXe);
        Assert.Equal("IAAU8692960", x.Cont); Assert.Equal("IAAJ420482", x.Seal); Assert.Equal("A59GX37929", x.Booking); Assert.Equal("-18℃", x.NhietDo);
        Assert.Contains(notes, n => n.Contains("thông tin xe"));
    }

    [Fact]
    public void So_xe_tu_thu_hien_o_Tong_quan_khi_chua_co_phieu()
    {
        var lich = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        Assert.Equal("", Lx.BuildHome("2026-11-26").Today.Single().Xe);
        Lx.ProcessMessages(Chuoi(M("x", "t", Now.AddMinutes(-40), "tien ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", XeMail)), Cfg);
        var row = Lx.BuildHome("2026-11-26").Today.Single();
        Assert.Equal("51C-63773", row.Xe); Assert.Equal("IAAU8692960", row.Cont); Assert.False(row.HasPhieu);
    }

    [Fact]
    public void So_seal_o_Lich_xuat_lay_tu_thu_roi_theo_phieu_467()
    {
        var lich = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        Assert.Equal("", Lx.BuildHome("2026-11-26").Today.Single().Seal);
        // thư sau chỉ có số xe, không có seal → số xe theo thư mới, số seal vẫn giữ theo thư trước
        var xe2 = XeMail.Replace("Số seal: IAAJ420482\n", "").Replace("51C-63773", "50E-88725");
        Lx.ProcessMessages(Chuoi(M("x", "t", Now.AddMinutes(-40), "tien ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", XeMail),
            M("y", "t", Now.AddMinutes(-20), "tien ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", xe2)), Cfg);
        var row = Lx.BuildHome("2026-11-26").Today.Single();
        Assert.Equal("IAAJ420482", row.Seal); Assert.Equal("50E-88725", row.Xe); Assert.False(row.HasPhieu);

        // có phiếu: số seal sửa ở phiếu là số hiện trên lịch
        var (p, _, _) = Lx.CreatePhieu(new[] { lich.Id });
        _s.PhieuKho.Load(); var px = _s.PhieuKho.List.Single(z => z.Id == p.Id); px.Xe.Seal = " SL-889900 "; _s.PhieuKho.Save(px);
        Lx.Load(); row = Lx.BuildHome("2026-11-26").Today.Single();
        Assert.True(row.HasPhieu); Assert.Equal("SL-889900", row.Seal);
    }

    [Fact]
    public void Cont_seal_len_dien_thoai_505()
    {
        var a = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        var b = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-27", Lsx = "26.09.021" });
        List<PhieuKho.Phieu> Ph() => PhieuKho.PhieuKhoService.DocPhieu(_s.Modules.ReadSheet(PhieuKho.PhieuKhoService.Db, PhieuKho.PhieuKhoService.SheetPhieu));
        var r = Lx.ContSealChoDt(Lx.Rows, Ph());
        Assert.Equal(("", "", "", false), r[a.Id]);
        // chưa có phiếu: theo thư «Thông tin xe»
        Lx.ProcessMessages(Chuoi(M("x", "t", Now.AddMinutes(-40), "tien ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", XeMail)), Cfg);
        Lx.Load(); typeof(LichXuatService).GetField("_xeMail", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(Lx, null);
        r = Lx.ContSealChoDt(Lx.Rows, Ph());
        Assert.Equal(("IAAU8692960", "51C-63773", "IAAJ420482", false), r[a.Id]); Assert.Equal(("", "", "", false), r[b.Id]);
        // có phiếu: theo phiếu, không cần danh sách phiếu đang mở trên màn hình (Lx.Phieus chưa nạp lại)
        var (p, _, _) = Lx.CreatePhieu(new[] { a.Id });
        _s.PhieuKho.Load(); var px = _s.PhieuKho.List.Single(z => z.Id == p.Id); px.Xe.Seal = "SL-889900"; px.Xe.Cont = "tghu6523187"; _s.PhieuKho.Save(px);
        Lx.Phieus.Clear();
        Assert.Equal(("TGHU6523187", "51C-63773", "SL-889900", false), Lx.ContSealChoDt(Lx.Rows, Ph())[a.Id]);
        // chuyến xe: không có số cont, có số xe
        _s.PhieuKho.Load(); px = _s.PhieuKho.List.Single(z => z.Id == p.Id); px.LoaiCont = "Xe"; _s.PhieuKho.Save(px);
        Assert.Equal(("", "51C-63773", "SL-889900", true), Lx.ContSealChoDt(Lx.Rows, Ph())[a.Id]);
        // sửa phiếu → đẩy lại bảng lịch; sửa kho List thì không
        Assert.Equal(new[] { "LX" }, PhoneSync.PhoneSyncService.TablesOfWrite(PhieuKho.PhieuKhoService.Db, new[] { PhieuKho.PhieuKhoService.SheetPhieu }));
        Assert.Empty(PhoneSync.PhoneSyncService.TablesOfWrite(PhieuKho.PhieuKhoService.Db, new[] { PhieuKho.PhieuKhoService.SheetLsx }));
    }

    [Fact]
    public void Phieu_tao_tay_sau_khi_thu_den_luot_quet_sau_tu_dien_va_thu_moi_thang()
    {
        Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        var msgs = Chuoi(M("x", "t", Now.AddMinutes(-40), "tien ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", XeMail));
        Lx.ProcessMessages(msgs, Cfg);
        // phiếu tạo tay sau khi thư đến (chưa có thông tin xe)
        var pnx = _s.PhieuKho; pnx.Load();
        var p = pnx.NewPhieu(); p.Loai = "xuat_khau"; p.Lsx = "26.09.020"; p.Ngay = "2026-11-26";
        p = pnx.Save(p);
        var r = Lx.ProcessMessages(msgs, Cfg);   // lượt quét sau: không có thư mới
        Assert.Equal(0, r.New);
        pnx.Load(); Assert.Equal("51C-63773", pnx.List.Single(z => z.Id == p.Id).Xe.SoXe);
        // đổi xe: thư mới → ghi đè (thư sau cùng thắng, như app cũ)
        msgs.Add(M("x2", "t", Now, "tien ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", XeMail.Replace("51C-63773", "51D-11111").Replace("Lê Minh Đức", "Trần Văn B")));
        r = Lx.ProcessMessages(msgs, Cfg);
        Assert.Equal(1, r.XeFilled);
        pnx.Load(); var x = pnx.List.Single(z => z.Id == p.Id).Xe;
        Assert.Equal("51D-11111", x.SoXe); Assert.Equal("Trần Văn B", x.TaiXe);
    }

    [Fact]
    public void Thu_tra_loi_ghi_ro_ngay_gio_keo_dong_tu_tao_lich_khi_LSX_chua_co_lich()
    {
        // chuỗi thật LSX 26.11.063: thư đầu không có ngày ETD → chưa có lịch; thư cuối "OK kéo đóng lúc 19h00 ngày 30/11" phải tự tạo lịch
        Lx.SaveTrust("ha@x.vn", true);
        const string S = "AN AN - LOADING AMERICAN- HĐ 538/2026- LSX 26.11.063- 40' - DDP NEW YORK- ETD";
        var msgs = new List<LichXuatEmail.Msg>
        {
            M("a", "t", Now.AddDays(-5), "Vân <van@x.vn>", S, "Dear anh, chị Sản xuất : 30/11 xong VOC kiểm hàng"),
            M("b", "t", Now.AddDays(-3), "tien ha <ha@x.vn>", "Re: " + S, "Dear all, Em gửi booking SGNM48994100 revise, New ETD: 05/12 - ETA: 14/01"),
            M("c", "t", Now.AddMinutes(-16), "tien ha <ha@x.vn>", "Re: " + S, "Dear All!\n\nCont này OK kéo đóng tại kho An An lúc 19h00 ngày 30/11"),
        };
        var r = Lx.ProcessMessages(msgs, Cfg);
        Assert.Equal(1, r.Auto);
        Lx.Load();
        var l = Lx.Rows.Single(x => x.Lsx.Contains("26.11.063"));
        Assert.Equal("2026-11-30", l.Ngay); Assert.Equal("19:00", l.Gio);
    }

    [Fact]
    public void Thu_doi_lich_cho_duyet_tu_ap_khi_lich_co_sau()
    {
        Lx.SaveTrust("sale@an.vn", true);
        var msgs = new List<LichXuatEmail.Msg>
        {
            M("g", "t", Now.AddDays(-10), "Khác <k@x.vn>", "LSX 26.09.021 - KEO DONG - ETD 28/11", "x"),   // thư gốc cũ, người khác gửi
            M("d", "t", Now.AddHours(-2), "Sale <sale@an.vn>", "Re: LSX 26.09.021 - KEO DONG - ETD 28/11", "Đổi ngày kéo đóng sang ngày 30/11"),
        };
        var r = Lx.ProcessMessages(msgs, Cfg);
        Assert.Equal(0, r.Auto);   // LSX chưa có lịch → chờ
        Lx.Add(new LichXuatService.Input { Ngay = "2026-11-28", Lsx = "26.09.021" });
        r = Lx.ProcessMessages(msgs, Cfg);   // lượt sau: thư chờ của người tin cậy được thử lại (app cũ emAuto)
        Assert.Equal(1, r.Auto);
        Lx.Load(); Assert.Equal("2026-11-30", Lx.Rows.Single().Ngay);
        Assert.Equal("Đã duyệt", Lx.EmailRows().Single(e => e.Id == "d").TrangThai);
    }

    // 1.411 — thư «Thông tin xe» tiêu đề không có LSX: chờ chọn lịch, duyệt tay → số cont vào lịch đã chọn + phiếu
    [Fact]
    public void Thu_xe_khong_co_LSX_tren_tieu_de_cho_chon_lich_roi_gan_tay()
    {
        var a = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        var b = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.031" });
        var r = Lx.ProcessMessages(new() { M("x", "lẻ", Now.AddMinutes(-30), "tien ha <ha@x.vn>", "Thông tin xe hôm nay", XeMail) }, Cfg);
        var row = Lx.EmailRows().Single(e => e.Id == "x");
        Assert.Equal("", row.TrangThai); Assert.True(row.CanGan); Assert.Equal("", row.Lsx);
        Assert.Contains(r.Notes, n => n.Contains("không có số LSX"));
        Lx.Load(); Assert.All(Lx.Rows, x => Assert.Equal("", x.ContSo));   // chưa tự áp

        var cands = Lx.XeCandidates(row);
        Assert.Equal(2, cands.Count);
        var pick = cands.Single(c => c.Ids.Contains(b.Id));
        var msg = Lx.GanXe("x", pick.Ids);
        Assert.Contains("IAAU8692960", msg);
        Lx.Load();
        Assert.Equal("IAAU8692960", Lx.Rows.Single(x => x.Id == b.Id).ContSo);
        Assert.Equal("", Lx.Rows.Single(x => x.Id == a.Id).ContSo);
        var done = Lx.EmailRows().Single(e => e.Id == "x");
        Assert.Equal("Đã duyệt", done.TrangThai); Assert.Contains("26.09.031", done.Lsx); Assert.False(done.CanGan);

        // phiếu tạo sau vẫn nhận thông tin xe của thư đã gán
        var (p, _, _) = Lx.CreatePhieu(new[] { b.Id });
        _s.PhieuKho.Load(); Assert.Equal("51C-63773", _s.PhieuKho.List.Single(z => z.Id == p.Id).Xe.SoXe);
        Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => Lx.GanXe("x", pick.Ids));   // đã xử lý
    }

    [Fact]
    public void Thu_xe_khong_co_LSX_goi_y_lich_theo_LSX_trong_noi_dung()
    {
        Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.09.020" });
        var b = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-27", Lsx = "26.09.031" });
        Lx.ProcessMessages(new() { M("x", "lẻ", Now.AddMinutes(-30), "tien ha <ha@x.vn>", "Fw: xe", "Cont cho lô 26.09.031\n" + XeMail) }, Cfg);
        var row = Lx.EmailRows().Single(e => e.Id == "x");
        Assert.Equal("26.09.031", row.GoiY);
        var c = Lx.XeCandidates(row);
        Assert.Contains(b.Id, c[0].Ids); Assert.True(c[0].Diem > 0);
    }

    [Fact]
    public void Thu_khong_LSX_khong_phai_thong_tin_xe_thi_bo()
    {
        var built = LichXuatEmail.BuildRows(new[] { M("x", "lẻ", Now, "a@b", "Hỏi giá", "Báo giá cont lạnh tháng 12") }, null, null, 7, Now);
        Assert.Empty(built);
    }

    // ---- 1.477: tiêu đề ghi nhầm LSX (đúng 27.01.061, ghi 26.01.061) ----
    private const string Nham = "Re: AN AN: LOADING CGC - LSX 26.01.061 - CONT 20FT - ETD 28/11";
    private KhoLanh.Core.PhieuKho.Phieu Pnx(string lsx, string ngay, string taiXe = "")
    {
        var pnx = _s.PhieuKho; pnx.Load(); var p = pnx.NewPhieu(); p.Loai = "xuat_khau"; p.Lsx = lsx; p.Ngay = ngay;
        if (taiXe.Length > 0) { p.Xe.TaiXe = taiXe; p.Xe.Cont = "OLDU1111111"; }
        return pnx.Save(p);
    }
    private KhoLanh.Core.PhieuKho.Xe XeOf(string id) { _s.PhieuKho.Load(); return _s.PhieuKho.List.Single(z => z.Id == id).Xe; }
    private Lich L(string id) { Lx.Load(); return Lx.Rows.Single(x => x.Id == id); }

    [Fact]
    public void Ghi_nham_LSX_khong_tu_ap_khong_de_phieu_cu_gan_o_nut_Cont_roi_ca_chuoi_theo_477()
    {
        Lx.SaveTrust("ha@x.vn", true);   // người tin cậy: trước 1.477 tự tạo lịch hôm nay cho LSX sai
        var dung = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "27.01.061" });
        var khac = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "26.12.081" });
        var cu = Pnx("26.01.061", "2026-01-20", "Tài xế cũ"); var moi = Pnx("27.01.061", "2026-11-26");
        var msgs = new List<LichXuatEmail.Msg> { M("x", "t61", Now.AddMinutes(-40), "ha <ha@x.vn>", Nham, XeMail) };
        var r = Lx.ProcessMessages(msgs, Cfg);
        Assert.Contains(r.Notes, n => n.Contains("không khớp lịch"));
        Assert.True(Lx.EmailRows().Single().ChoLich); Lx.Load(); Assert.Equal(2, Lx.Rows.Count);
        Assert.Equal("Tài xế cũ", XeOf(cu.Id).TaiXe);

        var t = Lx.XeMails(new[] { dung.Id })[0]; Assert.Equal(4, t.Diem); Assert.True(t.NenNho);
        Assert.NotEqual(4, Lx.XeMails(new[] { khac.Id })[0].Diem);
        Assert.Contains(dung.Id, Lx.XeCandidates(t.Thu)[0].Ids);
        Lx.GanXe("x", new[] { dung.Id }, nho: true);
        Assert.Equal("IAAU8692960", L(dung.Id).ContSo); Assert.Equal("Lê Minh Đức", XeOf(moi.Id).TaiXe);
        var row = Lx.EmailRows().Single(); Assert.Equal("27.01.061", row.Lsx); Assert.Equal("26.01.061", row.LsxGoc);

        // thư sau cùng chuỗi (vẫn tiêu đề sai) → tự về LSX đúng
        msgs.Add(M("y", "t61", Now, "ha <ha@x.vn>", Nham, XeMail.Replace("IAAU8692960", "TEMU9190015")));
        Lx.ProcessMessages(msgs, Cfg);
        Assert.Equal("TEMU9190015", L(dung.Id).ContSo); Assert.Equal("TEMU9190015", XeOf(moi.Id).Cont); Assert.Equal("Tài xế cũ", XeOf(cu.Id).TaiXe);
        // hoàn tác thư đầu không đụng số cont thư sau đã ghi
        Lx.HoanGanXe("x"); Assert.Equal("TEMU9190015", L(dung.Id).ContSo);
    }

    [Fact]
    public void Thu_da_tu_duyet_nham_gan_lai_go_phan_ghi_nham_va_hoan_tac_ve_nhu_truoc_477()
    {
        // LSX sai cũng có lịch quanh ngày → thư tự duyệt cho LSX sai
        var sai = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-28", Lsx = "26.01.061" }); Lx.SetContSo(new[] { sai.Id }, "CUUU0000001");
        var dung = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "27.01.061" });
        var ps = Pnx("26.01.061", "2026-11-28", "Tài xế A"); var pd = Pnx("27.01.061", "2026-11-26");
        Lx.ProcessMessages(new() { M("x", "t61", Now, "ha <ha@x.vn>", Nham, XeMail) }, Cfg);
        Assert.Equal("IAAU8692960", L(sai.Id).ContSo); Assert.Equal("Lê Minh Đức", XeOf(ps.Id).TaiXe);
        Assert.Equal("28/11/2026", Lx.XeMails(new[] { dung.Id }).Single().LichRieng);

        var m = Lx.GanXe("x", new[] { dung.Id });
        Assert.Equal("CUUU0000001", L(sai.Id).ContSo); Assert.Equal("Tài xế A", XeOf(ps.Id).TaiXe); Assert.Equal("OLDU1111111", XeOf(ps.Id).Cont);
        Assert.Equal("IAAU8692960", L(dung.Id).ContSo); Assert.Equal("51C-63773", XeOf(pd.Id).SoXe);
        Assert.Contains("vẫn có lịch", m);

        Assert.True(LichXuatService.CoTheHoanXe(Lx.EmailRows().Single()));
        Lx.Undo("x");
        Assert.Equal("IAAU8692960", L(sai.Id).ContSo); Assert.Equal("Lê Minh Đức", XeOf(ps.Id).TaiXe);
        Assert.Equal("", L(dung.Id).ContSo); Assert.Equal("", XeOf(pd.Id).SoXe);
        var row = Lx.EmailRows().Single(); Assert.Equal("26.01.061", row.Lsx); Assert.Equal("", row.LsxGoc); Assert.Equal("Đã duyệt", row.TrangThai);
    }

    [Fact]
    public void Thu_cho_vi_LSX_chua_co_lich_tu_ap_khi_them_lich_hoac_them_lich_tu_thu_477()
    {
        var msgs = new List<LichXuatEmail.Msg> { M("x", "t1", Now, "ha <ha@x.vn>", "Re: LSX 26.09.020 - KEO DONG", XeMail), M("y", "t2", Now, "ha <ha@x.vn>", "Re: LSX 26.09.033 - KEO DONG", XeMail.Replace("IAAU8692960", "TEMU9190015")) };
        Lx.ProcessMessages(msgs, Cfg);
        Assert.All(Lx.EmailRows(), r => Assert.True(r.ChoLich));
        var a = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-27", Lsx = "26.09.020" });
        Lx.ProcessMessages(msgs, Cfg);
        Assert.Equal("IAAU8692960", L(a.Id).ContSo);
        Lx.TaoLichXe("y"); Lx.Load();
        var b = Lx.Rows.Single(x => x.Lsx.Contains("26.09.033")); Assert.Equal("2026-11-26", b.Ngay); Assert.Equal("TEMU9190015", b.ContSo);
    }

    [Theory]
    [InlineData("26.01.061", "LSX 27.01.061", 1)]
    [InlineData("26.10.061", "26.01.061", 1)]
    [InlineData("26.01.061", "26.12.081", 3)]
    [InlineData("", "26.12.081", 99)]
    public void Lech_LSX_477(string a, string b, int n) => Assert.Equal(n, LichXuatService.LechLsx(a, b));

    [Fact]
    public void Quan_ly_gan_thu_o_nut_Cont_480()
    {
        var dung = Lx.Add(new LichXuatService.Input { Ngay = "2026-11-26", Lsx = "27.01.061" }); var p = Pnx("27.01.061", "2026-11-26");
        Lx.ProcessMessages(new() { M("x", "t61", Now, "ha <ha@x.vn>", Nham, XeMail) }, Cfg);
        _s.Auth.CreateUser("quanly", "Quản lý", "matkhau2", KhoLanh.Core.Models.Roles.Manager);
        _s.Auth.CreateUser("nhanvien", "Nhân viên", "matkhau3", KhoLanh.Core.Models.Roles.Staff);
        _s.Auth.Login("quanly", "matkhau2");
        Assert.True(Lx.CanGanXe); Assert.False(Lx.CanMail);
        Assert.Equal("x", Lx.XeMails(new[] { dung.Id }).Single().Thu.Id);
        Lx.GanXe("x", new[] { dung.Id }, nho: true);
        Assert.Equal("IAAU8692960", L(dung.Id).ContSo); Assert.Equal("51C-63773", XeOf(p.Id).SoXe);
        Lx.HoanGanXe("x"); Assert.Equal("", L(dung.Id).ContSo);
        Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => Lx.Decide("x", false));   // hộp Email vẫn chỉ Quản trị
        _s.Auth.Login("nhanvien", "matkhau3");
        Assert.False(Lx.CanGanXe); Assert.Empty(Lx.XeMails(new[] { dung.Id }));
        Assert.Throws<KhoLanh.Core.Services.BusinessException>(() => Lx.GanXe("x", new[] { dung.Id }));
    }
}
