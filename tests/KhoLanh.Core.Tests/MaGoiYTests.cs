using KhoLanh.Core.Entry;
using KhoLanh.Core.TimNhanh;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>Gợi ý mã hàng ở cột Mã hàng của Nhập liệu: gộp tồn mọi module + danh mục, tìm không dấu, xếp mã đầu khớp / còn tồn trước.</summary>
public class MaGoiYTests
{
    [Fact]
    public void Gop_ton_va_danh_muc_roi_tim()
    {
        var stock = new[]
        {
            new GsRow { Src = "M01VT", Ma = "VRHLBTNXECR001620IMA1", Ten = "Tôm PD BTP (2 kg x 5 gói)", Size = "16/20", Dt = "Semi", Ton = 8 },
            new GsRow { Src = "M01", Ma = "TPC-VRHLBTNXECR001620IMA1", Ten = "", Size = "16/20", Ton = 12 },
            new GsRow { Src = "M02", Ma = "VRHOITNXXXR000170JPA1", Ten = "Tôm HOSO 170", Size = "170", Dt = "XANH", Ton = 50 },
        };
        var cat = new[] { ("VRHLBTNXECR001620IMA1", "BTP 16/20 Semi"), ("VRHLBTNXXXR009990IMB1", "Mã mới chưa có tồn") };
        var all = MaGoiY.Build(stock, cat);
        Assert.Equal(3, all.Count);
        var a = all.Single(x => x.Ma == "VRHLBTNXECR001620IMA1");
        Assert.Equal(20, a.Ton); Assert.True(a.TrongDanhMuc); Assert.Equal("16/20", a.Size); Assert.Contains("Tồn", a.Nguon);
        Assert.Equal("Mã mới chưa có tồn", all.Single(x => x.Ma.EndsWith("009990IMB1")).Ten);

        Assert.Empty(MaGoiY.Search(all, "v"));                                  // < 2 ký tự
        Assert.Equal(2, MaGoiY.Search(all, "VR").Count);                        // 1.89: mã chỉ có trong danh mục không gợi ý
        var hoso = MaGoiY.Search(all, "hoso 170");                              // tên + size, không dấu
        Assert.Equal("VRHOITNXXXR000170JPA1", Assert.Single(hoso).Ma);
        Assert.Single(MaGoiY.Search(all, "tôm pd semi"));
        var vrhl = MaGoiY.Search(all, "vrhlbtnx");
        Assert.Equal("VRHLBTNXECR001620IMA1", Assert.Single(vrhl).Ma);          // mã danh mục 009990 không vào gợi ý
        Assert.Contains("VRHLBTNXXXR009990IMB1", MaGoiY.Known(all));             // …nhưng vẫn là mã đã biết (không tô mã lạ)
        Assert.Equal("Mã mới chưa có tồn", MaGoiY.Lookup(all)["VRHLBTNXXXR009990IMB1"].Ten);   // …và vẫn tự điền được
        Assert.Contains("VRHOITNXXXR000170JPA1", MaGoiY.Known(all));
        }

    [Fact]
    public void Go_nhanh_nhom_va_size_BTP_30_TGS_30_NL_90()
    {
        GsRow R(string ma, string tag, string size, string dt = "") => new() { Src = "M01", Ma = ma, Ten = "Tôm " + tag, Size = size, Tag = tag, Dt = dt, Ton = 5 };
        var all = MaGoiY.Build(new[]
        {
            R("VRHLBTNXXXR000300JRA1", "BTP 30", "30", "MKS"), R("VRHLBTNXXXR000300JRB1", "BTP 30", "30"), R("VRHLBTNXXXR000304JRA1", "BTP 30/40", "30/40"),
            R("VRHLBTNXXXR000500JRA1", "BTP 50", "50"), R("VRHLTGSXXXR000300JRA1", "TGS 30", "30"), R("VRHLNLNXXXR000900JRA1", "NL 90", "90"),
        }, Array.Empty<(string, string)>());
        Assert.Equal(3, MaGoiY.Search(all, "BTP 30").Count);                         // BTP 30 + BTP 30/40 (đầu nhãn)
        Assert.Equal(2, MaGoiY.Search(all, "btp 30 ").Count);                        // dấu cách cuối = đúng nhãn BTP 30
        Assert.Single(MaGoiY.Search(all, "BTP 30 MKS"));                              // thêm chữ lọc đặc tính
        Assert.Equal("VRHLTGSXXXR000300JRA1", Assert.Single(MaGoiY.Search(all, "TGS 30")).Ma);
        Assert.Equal("VRHLNLNXXXR000900JRA1", Assert.Single(MaGoiY.Search(all, "nl90")).Ma);   // gõ liền
        Assert.Equal(4, MaGoiY.Search(all, "BTP").Count);                             // chỉ nhóm → mọi size của nhóm
    }

    [Fact]
    public void Kiem_ke_go_4_so_size_chi_ra_ma_ton_an_an_dung_size()
    {
        // Tồn kho An An (mọi dòng còn tồn) — 0050 phải khớp đoạn Size, không kèm 005060 / mã danh mục chứa "0050"
        var anAn = new[]
        {
            new GsRow { Src = "M01", Ma = "VRHLITNXXXR000050JRA1", Ten = "Tôm TCT vỏ (An An)", Size = "50", Dt = "12.N-EU-H", Ton = 24, Kg = 216 },
            new GsRow { Src = "M01", Ma = "VRHLITNXXXR000050JRA1", Ten = "Tôm TCT vỏ (An An)", Size = "50", Dt = "46.EU-H", Ton = 107 },
            new GsRow { Src = "M01", Ma = "VRHLBTNXXXR000050IMD1", Ten = "Tôm BTP", Size = "50", Dt = "03.N-EU-H", Ton = 3 },
            new GsRow { Src = "M01", Ma = "PBXPICYESGR005060JYB1", Ten = "Tôm PD 50/60", Size = "50/60", Ton = 9 },
        };
        var cat = new[] { ("PRHLBTNXTPR000050IME1", "Tôm TCT vỏ, Block, TPC, 50"), ("PCTOICYUBER005060LDD1", "PTO 50/60") };
        var all = MaGoiY.Build(anAn, cat);

        var hit = MaGoiY.Search(all, "0050");
        Assert.Equal(new[] { "VRHLBTNXXXR000050IMD1", "VRHLITNXXXR000050JRA1" }, hit.Select(x => x.Ma).OrderBy(x => x).ToArray());
        var a = hit.Single(x => x.Ma == "VRHLITNXXXR000050JRA1");
        Assert.Equal(131, a.Ton); Assert.Equal("12.N-EU-H, 46.EU-H", a.Dt); Assert.Equal("Tồn kho An An", a.Nguon);
        Assert.Equal("9", a.Tl);                                                 // 216 kg / 24 thùng
        Assert.Equal("0050", MaGoiY.SizeSeg("VRHLITNXXXR000050JRA1"));

        // không có size đúng 4 số → tìm như thường (chứa chuỗi)
        Assert.Equal("PBXPICYESGR005060JYB1", Assert.Single(MaGoiY.Search(all, "5060")).Ma);
        // mã chỉ có trong danh mục: không có mã tồn nào khớp thì gợi ý từ danh mục (1.308); vẫn tự điền / không lạ
        Assert.Equal("PRHLBTNXTPR000050IME1", Assert.Single(MaGoiY.Search(all, "PRHL")).Ma);
        Assert.Contains("PRHLBTNXTPR000050IME1", MaGoiY.Known(all));
        Assert.Equal("PTO 50/60", MaGoiY.Lookup(all)["PCTOICYUBER005060LDD1"].Ten);
    }

    [Fact]
    public void Khong_co_trong_ton_thi_goi_y_tu_danh_muc_ton_van_duoc_uu_tien_308()
    {
        var anAn = new[] { new GsRow { Src = "M01", Ma = "VRHLBTNXXXTGS0050IME1", Ten = "Tôm BTP", Size = "50", Ton = 4 } };
        var cat = new[] { ("VRHLBTNXXXTGS0030IME1", "Tôm BTP TGS 30"), ("VRHLBTNXXXTGS0050IME1", "BTP TGS 50") };
        var seg = new Dictionary<int, Dictionary<string, string>> { [8] = new() { ["0030"] = "30" } };
        var all = MaGoiY.Build(anAn, cat, seg);

        // "TGS0030" không có tồn → lấy từ danh mục (trước đây không gợi ý gì; còn bị nhánh nhãn "TGS 30" nuốt)
        var hit = MaGoiY.Search(all, "TGS0030");
        Assert.Equal("VRHLBTNXXXTGS0030IME1", Assert.Single(hit).Ma);
        Assert.Equal("30", hit[0].Size);                                        // ánh xạ Size theo Mã hóa sản phẩm
        Assert.Equal("Tôm BTP TGS 30", MaGoiY.Lookup(all)["VRHLBTNXXXTGS0030IME1"].Ten);
        // có tồn → chỉ mã tồn (mã danh mục gần giống không chen vào)
        Assert.Equal("VRHLBTNXXXTGS0050IME1", Assert.Single(MaGoiY.Search(all, "TGS0050")).Ma);
        Assert.Equal("VRHLBTNXXXTGS0050IME1", Assert.Single(MaGoiY.Search(all, "TGS")).Ma);
    }
}
