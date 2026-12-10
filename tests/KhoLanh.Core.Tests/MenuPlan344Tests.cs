using KhoLanh.Core.Models;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;
using static KhoLanh.Core.Services.MenuPlan;

namespace KhoLanh.Core.Tests;

/// <summary>1.344 — sắp xếp menu đầy đủ: chuyển module ra thanh chính / sang cụm khác / đổi thứ tự / tạo-đổi tên-xóa cụm / đổi tên module. Bất biến: mọi module đúng 1 lần.</summary>
public class MenuPlan344Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-mp-" + Guid.NewGuid().ToString("N"));
    private readonly AppServices _a;
    public MenuPlan344Tests() { Directory.CreateDirectory(_dir); _a = new AppServices(Path.Combine(_dir, "a", "kho.db")); }
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private static Layout Def() => new()
    {
        Tops = new()
        {
            new ModTop("lx"), new ModTop("px"),
            new GrpTop("TON", "", new() { "t1", "t2", "t3" }),
            new GrpTop("CN", "", new() { "c1", "c2" }),
            new GrpTop("HT", "", new() { "h1", "h2" }),
        }
    };
    private static readonly string[] AllMods = { "lx", "px", "t1", "t2", "t3", "c1", "c2", "h1", "h2" };
    private static void Invariant(Layout l)
    {
        Assert.Equal(AllMods.Order(), AllKeys(l).Order());   // đủ, đúng 1 lần
        Assert.Equal(l.Tops.OfType<GrpTop>().Count(), l.Tops.OfType<GrpTop>().Select(g => g.Id).Distinct().Count());
    }

    [Fact]
    public void Khong_co_ban_luu_thi_dung_mac_dinh()
    {
        var r = Resolve(Def(), null); Invariant(r);
        Assert.Equal(ToJson(Def()), ToJson(r));
    }

    [Fact]
    public void Chuyen_module_ra_thanh_chinh_sang_cum_khac_va_doi_thu_tu_luu_roi_doc_lai_dung()
    {
        var d = Def();
        var l = MoveToBar(d, "c2", 2);                         // Kiểm kê ra thanh chính, sau Phiếu xuất
        l = MoveToGroup(l, "t1", "HT", 0);                     // sang cụm khác, đầu cụm
        l = Step(l, "t3", -1);                                 // lên 1 bước trong cụm
        l = StepGroup(l, "HT", -1);                            // đổi chỗ cả cụm
        l = RenameGroup(l, "TON", "Kho hằng ngày");
        l = RenameModule(l, "c1", "  Báo   cáo\trã đông ");
        var (l2, id) = AddGroup(l, "Của tôi"); l = MoveToGroup(l2, "px", id);
        Invariant(l);
        var back = Resolve(d, Parse(ToJson(l))); Invariant(back);
        Assert.Equal(ToJson(l), ToJson(back));
        Assert.Equal("Báo cáo rã đông", back.Labels["c1"]);
        Assert.Equal(new[] { "lx", "c2" }, back.Tops.Take(2).Select(t => ((ModTop)t).Key));   // px đã sang cụm «Của tôi»
        Assert.Equal(new[] { "t1", "h1", "h2" }.Length, back.Tops.OfType<GrpTop>().First(g => g.Id == "HT").Keys.Count);
    }

    [Fact]
    public void Du_lieu_hong_hoac_tham_chieu_khong_con_tu_bo_qua_va_van_du_module()
    {
        Assert.Null(Parse("không phải json")); Assert.Null(Parse("{}")); Assert.Null(Parse("[1,2]")); Assert.Null(Parse(""));
        var bad = """{"v":2,"t":[{"k":"m","i":"ma-khong-con"},{"k":"m","i":"t1"},{"k":"m","i":"t1"},{"k":"g","i":"CN","m":["c1","c1","zzz","t2"]},{"k":"g","i":"CN","m":["h1"]},{"k":"g","i":"","m":["h2"]},{"k":"x"},5,null],"l":{"t1":"","zzz":"Ma","c1":"A"}}""";
        var r = Resolve(Def(), Parse(bad)); Invariant(r);
        Assert.Single(r.Tops.OfType<GrpTop>().Where(g => g.Id == "CN"));
        Assert.DoesNotContain("zzz", r.Labels.Keys); Assert.False(r.Labels.ContainsKey("t1")); Assert.Equal("A", r.Labels["c1"]);
        // cụm TON không có trong bản lưu → t2, t3 hiện thành nút cuối thanh chính (không mất)
        Assert.Contains(r.Tops, t => t is ModTop m && m.Key == "t3");
    }

    [Fact]
    public void Module_moi_cua_ban_cap_nhat_ve_cum_mac_dinh_hoac_cuoi_thanh_chinh_neu_cum_da_xoa()
    {
        var def = Def(); def.Tops.OfType<GrpTop>().First(g => g.Id == "CN").Keys.Add("c3"); def.Tops.Add(new ModTop("moi"));
        var old = Def();                                                // bản lưu từ trước khi có c3 và «moi»
        var l = Resolve(def, old);
        Assert.Contains("c3", l.Tops.OfType<GrpTop>().First(g => g.Id == "CN").Keys);
        Assert.Equal("moi", ((ModTop)l.Tops[^1]).Key);
        // cụm CN đã bị xóa khỏi bản lưu → c3 hiện thành nút cuối thanh
        var noCn = RemoveGroup(old, "CN", old);
        var l2 = Resolve(def, noCn);
        Assert.Contains(l2.Tops, t => t is ModTop m && m.Key == "c3");
        Assert.DoesNotContain(l2.Tops, t => t is GrpTop g && g.Id == "CN");
    }

    [Fact]
    public void Xoa_cum_khong_mat_module_nao_cum_tu_tao_ve_cum_mac_dinh_cum_mac_dinh_thanh_nut()
    {
        var def = Def();
        var (l, id) = AddGroup(def, "Tạm"); l = MoveToGroup(l, "t2", id); l = MoveToGroup(l, "h1", id);
        var x = RemoveGroup(l, id, def); Invariant(x);
        Assert.Contains("t2", x.Tops.OfType<GrpTop>().First(g => g.Id == "TON").Keys);   // về cụm mặc định
        Assert.Contains("h1", x.Tops.OfType<GrpTop>().First(g => g.Id == "HT").Keys);
        var y = RemoveGroup(def, "CN", def); Invariant(y);                                 // xóa cụm mặc định → module thành nút tại chỗ
        Assert.Equal(new[] { "lx", "px", "TON", "c1", "c2", "HT" }, y.Tops.Select(t => t is ModTop m ? m.Key : ((GrpTop)t).Id));
        Assert.Equal(def.Tops.Count, RemoveGroup(def, "khong-co", def).Tops.Count);
    }

    [Fact]
    public void Thao_tac_sai_khong_doi_gi_khong_nem_loi()
    {
        var d = Def();
        Assert.Same(d, MoveToGroup(d, "khong-co", "TON")); Assert.Same(d, MoveToGroup(d, "t1", "khong-co"));
        Assert.Same(d, MoveToBar(d, "khong-co")); Assert.Same(d, Step(d, "lx", -1)); Assert.Same(d, Step(d, "t1", -1)); Assert.Same(d, Step(d, "t3", 1));
        Assert.Same(d, StepGroup(d, "TON", -5)); Assert.Same(d, RenameGroup(d, "khong-co", "x")); Assert.Same(d, RenameModule(d, "khong-co", "x"));
        Assert.Equal(40, CleanName(new string('a', 100)).Length); Assert.Equal("", CleanName("  \t\n ")); Assert.Equal("a b", CleanName("a\u0001  b"));
    }

    [Fact]
    public void Dat_theo_ten_truoc_sau_module_hoac_cum_dung_cho_ke_ca_khi_co_module_bi_giau()
    {
        var d = Def();
        var a = PlaceNear(d, "h1", "t2", after: true); Invariant(a);                                  // vào cụm TON, ngay sau t2
        Assert.Equal(new[] { "t1", "t2", "h1", "t3" }, a.Tops.OfType<GrpTop>().First(g => g.Id == "TON").Keys);
        var b = PlaceNear(d, "c1", "px", after: false); Invariant(b);                                  // ra thanh chính, trước px
        Assert.Equal(new[] { "lx", "c1", "px" }, b.Tops.Take(3).Select(t => ((ModTop)t).Key));
        var c = PlaceNearGroup(d, "t1", "HT", after: true); Invariant(c);                              // nút ngay sau cụm HT
        Assert.Equal("t1", ((ModTop)c.Tops[^1]).Key);
        var e = PlaceGroupNear(d, "HT", "px", after: false); Invariant(e);                             // cụm HT lên trước px
        Assert.Equal(new[] { "lx", "HT", "px" }, e.Tops.Take(3).Select(t => t is ModTop m ? m.Key : ((GrpTop)t).Id));
        var f = PlaceGroupNear(d, "HT", "t2", after: false); Invariant(f);                             // đích là module trong cụm TON → trước cả cụm TON
        Assert.Equal(new[] { "lx", "px", "HT", "TON", "CN" }, f.Tops.Select(t => t is ModTop m ? m.Key : ((GrpTop)t).Id));
        Assert.Same(d, PlaceNear(d, "t1", "t1", true)); Assert.Same(d, PlaceNear(d, "t1", "khong-co", true)); Assert.Same(d, PlaceGroupNear(d, "HT", "g:HT", true));
    }

    [Fact]
    public void Thu_ngau_nhien_thao_tac_va_du_lieu_hong_luon_giu_bat_bien()
    {
        var rnd = new Random(344); var def = Def(); var l = def.Clone();
        for (var i = 0; i < 3000; i++)
        {
            var k = AllMods[rnd.Next(AllMods.Length)]; var gids = l.Tops.OfType<GrpTop>().Select(g => g.Id).ToList();
            switch (rnd.Next(12))
            {
                case 0: l = MoveToBar(l, k, rnd.Next(-1, 12)); break;
                case 1: if (gids.Count > 0) l = MoveToGroup(l, k, gids[rnd.Next(gids.Count)], rnd.Next(-1, 6)); break;
                case 2: l = Step(l, k, rnd.Next(2) * 2 - 1); break;
                case 3: if (gids.Count > 0) l = StepGroup(l, gids[rnd.Next(gids.Count)], rnd.Next(2) * 2 - 1); break;
                case 4: l = AddGroup(l, "g" + i).Item1; break;
                case 5: if (gids.Count > 0) l = RemoveGroup(l, gids[rnd.Next(gids.Count)], def); break;
                case 6: l = RenameModule(l, k, rnd.Next(3) == 0 ? "" : "T" + i); break;
                case 7: if (gids.Count > 0) l = MoveGroup(l, gids[rnd.Next(gids.Count)], rnd.Next(-3, 15)); break;
                case 9: l = PlaceNear(l, k, AllMods[rnd.Next(AllMods.Length)], rnd.Next(2) == 0); break;
                case 10: if (gids.Count > 0) l = PlaceGroupNear(l, gids[rnd.Next(gids.Count)], rnd.Next(2) == 0 ? AllMods[rnd.Next(AllMods.Length)] : "g:" + gids[rnd.Next(gids.Count)], rnd.Next(2) == 0); break;
                case 11: if (gids.Count > 0) l = PlaceNearGroup(l, k, gids[rnd.Next(gids.Count)], rnd.Next(2) == 0); break;
                default: l = Resolve(def, Parse(ToJson(l))); break;
            }
            Invariant(l);
        }
        // cắt cụt / hỏng ngẫu nhiên bản JSON → Parse không ném lỗi, Resolve luôn đủ module
        var json = ToJson(l);
        for (var i = 0; i < 300; i++)
        {
            var cut = json.Substring(0, rnd.Next(json.Length)); var r = Parse(cut);
            Invariant(Resolve(def, r));
        }
    }

    [Fact]
    public void Bo_cuc_cu_1_329_va_ghim_duoc_nap_dung_cho_ca_vai_tro_tai_khoan()
    {
        var def = Def();
        var v1 = new BoCucList.MenuLayout(new() { "HT", "TON", "px" }, new() { ["TON"] = new() { "t3", "t1" } });
        var l = Resolve(def, FromLegacy(def, v1, new[] { "c2", "lx", "ma-cu", "c2" })); Invariant(l);
        // sau mục đầu (nhóm HT) có nút ghim c2 ("lx" bị bỏ qua, "ma-cu" bị loại, trùng chỉ 1 lần)
        Assert.Equal("HT", ((GrpTop)l.Tops[0]).Id); Assert.Equal("c2", ((ModTop)l.Tops[1]).Key);
        Assert.Equal(new[] { "t3", "t1", "t2" }, l.Tops.OfType<GrpTop>().First(g => g.Id == "TON").Keys);
        Assert.DoesNotContain("c2", l.Tops.OfType<GrpTop>().First(g => g.Id == "CN").Keys);
    }

    [Fact]
    public void Dich_vu_theo_tai_khoan_cua_toi_mac_dinh_nap_cu_va_dat_lai()
    {
        var bc = _a.BoCuc; var def = Def();
        Assert.Equal(ToJson(def), ToJson(bc.EffectiveMenu("u1", def)));
        // ghim kiểu cũ + bố cục 1.329 của tài khoản
        _a.UserPrefs.Set("u1", "ui_ghim_menu", "c1,h2");
        bc.SetOwn("u1", BoCuc.KMenu, BoCucList.ToJson(new BoCucList.MenuLayout(new() { "CN" }, new())));
        var cu = bc.EffectiveMenu("u1", def); Invariant(cu);
        Assert.Equal("CN", ((GrpTop)cu.Tops[0]).Id); Assert.Equal("c1", ((ModTop)cu.Tops[1]).Key);
        // lưu kiểu mới → thay hẳn: ghim + menu cũ bị xóa (không chồng 2 nguồn)
        var mới = RenameModule(MoveToBar(def, "t2", 0), "t2", "Kiểm kê"); bc.SaveMenu("u1", mới);
        Assert.Equal("", _a.UserPrefs.Get("u1", "ui_ghim_menu")); Assert.Equal("", bc.Own("u1", BoCuc.KMenu));
        var now = bc.EffectiveMenu("u1", def); Invariant(now);
        Assert.Equal("t2", ((ModTop)now.Tops[0]).Key); Assert.Equal("Kiểm kê", now.Labels["t2"]);
        // 1.400: mỗi tài khoản riêng — u1 sắp xếp không ảnh hưởng u2 (chưa sắp xếp = mặc định phần mềm)
        Assert.Equal(ToJson(def), ToJson(bc.EffectiveMenu("u2", def)));
        // dữ liệu hỏng ở bản riêng → bỏ qua, rơi về mặc định
        bc.SetOwn("u3", BoCuc.KMenu2, "{hỏng"); var f = bc.EffectiveMenu("u3", def); Invariant(f); Assert.Equal(ToJson(def), ToJson(f));
        // đặt lại
        bc.ResetMenu("u1"); Assert.Equal(ToJson(def), ToJson(bc.EffectiveMenu("u1", def)));
    }

    [Fact]
    public void Ban_luu_cu_co_Gia_cong_o_nut_rieng_tu_ve_cum_Ton_kho_ban_luu_moi_giu_nguyen()
    {
        // mặc định 1.400: Gia công (m25gc) ở cuối cụm TỒN KHO
        void Du(Layout x) => Assert.Equal(new[] { "lx", "m1", "m25gc", "m8", "m9" }, AllKeys(x).Order());
        var def = new Layout { Tops = new() { new ModTop("lx"), new GrpTop("TỒN KHO", "", new() { "m1", "m8", "m25gc" }), new GrpTop("CN", "", new() { "m9" }) } };
        // bản lưu v2 (1.395–1.398): Gia công là nút riêng, có tên tự đặt; module khác đã xếp lại
        var cu = "{\"v\":2,\"t\":[{\"k\":\"m\",\"i\":\"m25gc\"},{\"k\":\"m\",\"i\":\"lx\"},{\"k\":\"g\",\"i\":\"TỒN KHO\",\"n\":\"Kho\",\"m\":[\"m8\",\"m1\"]},{\"k\":\"g\",\"i\":\"CN\",\"n\":\"\",\"m\":[\"m9\"]}],\"l\":{\"m25gc\":\"GC\"}}";
        var l = Resolve(def, Parse(cu)); Du(l);
        Assert.Equal("lx", ((ModTop)l.Tops[0]).Key);
        Assert.Equal(new[] { "m8", "m1", "m25gc" }, l.Tops.OfType<GrpTop>().First(g => g.Id == "TỒN KHO").Keys);   // xếp cũ giữ nguyên, Gia công vào cuối cụm
        Assert.Equal("Kho", l.Tops.OfType<GrpTop>().First(g => g.Id == "TỒN KHO").Name);
        Assert.Equal("GC", l.Labels["m25gc"]);
        Assert.DoesNotContain(l.Tops, t => t is ModTop m && m.Key == "m25gc");
        // bản lưu mới (v3): người dùng chủ động đưa Gia công ra thanh chính → giữ nguyên
        var moi = MoveToBar(l, "m25gc", 0); var back = Resolve(def, Parse(ToJson(moi)));
        Assert.Equal("m25gc", ((ModTop)back.Tops[0]).Key);
        // dịch vụ: bản lưu cũ của tài khoản đọc êm
        _a.BoCuc.SetOwn("u9", BoCuc.KMenu2, cu);
        var eff = _a.BoCuc.EffectiveMenu("u9", def); Du(eff);
        Assert.Contains("m25gc", eff.Tops.OfType<GrpTop>().First(g => g.Id == "TỒN KHO").Keys);
    }
}
