using KhoLanh.Core.Models;
using KhoLanh.Core.Scan;
using KhoLanh.Core.Services;
using Xunit;

namespace KhoLanh.Core.Tests;

public class ScanTests
{
    // Ảnh giả "chụp tài liệu": bàn gỗ màu nâu, tờ giấy trắng hơi nghiêng (4 góc biết trước), chữ đen, dòng kẻ xám nhạt, bóng tối dần sang phải.
    private static readonly (double x, double y)[] Corners = { (0.18, 0.12), (0.84, 0.16), (0.80, 0.90), (0.14, 0.86) };

    private static RgbaImage Photo(int W = 900, int H = 1200)
    {
        var img = new RgbaImage(W, H); var d = img.Px;
        var P = Corners.Select(c => (x: c.x * W, y: c.y * H)).ToArray();
        bool Inside(double x, double y)
        {
            var sign = 0;
            for (var i = 0; i < 4; i++)
            {
                var a = P[i]; var b = P[(i + 1) % 4]; var z = (b.x - a.x) * (y - a.y) - (b.y - a.y) * (x - a.x);
                var s = z > 0 ? 1 : -1; if (sign == 0) sign = s; else if (s != sign) return false;
            }
            return true;
        }
        for (var y = 0; y < H; y++)
            for (var x = 0; x < W; x++)
            {
                var p = (y * W + x) * 4; byte r, g, b;
                if (Inside(x, y))
                {
                    var shade = 1 - 0.35 * x / W;                     // bóng tối dần
                    var v = 235 * shade;
                    if (y % 60 == 0) v *= 0.75;                         // dòng kẻ mảnh
                    if (y % 60 > 20 && y % 60 < 34 && x % 40 < 22 && x > W * 0.3 && x < W * 0.7) v = 30; // "chữ"
                    r = g = b = (byte)v;
                }
                else { r = 120; g = 78; b = 40; }                       // bàn gỗ
                d[p] = r; d[p + 1] = g; d[p + 2] = b; d[p + 3] = 255;
            }
        return img;
    }

    [Fact]
    public void Detects_paper_corners()
    {
        var q = ScanCore.DetectQuad(Photo());
        Assert.NotNull(q);
        for (var i = 0; i < 4; i++)
        {
            Assert.True(Math.Abs(q![i].X - Corners[i].x) < 0.03, $"góc {i} X {q[i].X:0.000} ≠ {Corners[i].x}");
            Assert.True(Math.Abs(q[i].Y - Corners[i].y) < 0.03, $"góc {i} Y {q[i].Y:0.000} ≠ {Corners[i].y}");
        }
    }

    [Fact]
    public void Plain_page_has_no_quad()
    {
        var img = new RgbaImage(400, 500); Array.Fill(img.Px, (byte)250);
        Assert.Null(ScanCore.DetectQuad(img));
    }

    [Fact]
    public void Bw_mode_whitens_shadowed_background_and_keeps_text_black()
    {
        var src = Photo(); var q = ScanCore.DetectQuad(src)!;
        var outp = ScanCore.Process(src, q, 0, "bw", null);
        Assert.True(outp.W > 300 && outp.H > 400);
        // vùng nền giấy phía bên phải (nơi có bóng) phải trắng hẳn sau khi khử bóng
        int white = 0, total = 0, black = 0;
        for (var y = outp.H / 5; y < outp.H * 4 / 5; y++)
            for (var x = outp.W * 3 / 4; x < outp.W * 9 / 10; x++) { total++; if (outp.Px[(y * outp.W + x) * 4] >= 245) white++; }
        for (var y = 0; y < outp.H; y++) for (var x = 0; x < outp.W; x++) if (outp.Px[(y * outp.W + x) * 4] < 60) black++;
        Assert.True(white > total * 0.9, $"nền trắng {white}/{total}");
        Assert.True(black > outp.W * outp.H * 0.01, "chữ đen phải còn");
    }

    [Fact]
    public void Rotate_and_modes()
    {
        var img = new RgbaImage(3, 2); img.Px[0] = 9; // điểm (0,0)
        var r = ScanCore.Rotate(img, 90);
        Assert.Equal(2, r.W); Assert.Equal(3, r.H);
        Assert.Equal(9, r.Px[(0 * r.W + 1) * 4]); // (0,0) → (H-1-0, 0) = (1,0)
        Assert.Equal("bw", ScanCore.Resolve(null, null).Kieu);
        Assert.Equal("goc", ScanCore.Resolve("goc", null).Kieu);
        Assert.True(ScanCore.Resolve("tay", null).Li);
        Assert.Equal(100, ScanCore.Resolve("tuy", new ScanParams("bw", 150, -3, 50, false, 9, 0)).Bong);
    }

    [Fact]
    public void Jpeg_pdf_opens_with_pdfpig()
    {
        // JPEG tối thiểu hợp lệ không cần: PdfPig chỉ đọc cấu trúc trang
        var fake = new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 };
        var pdf = JpegPdf.Build(new[] { new JpegPdf.Page(fake, 100, 140, true), new JpegPdf.Page(fake, 200, 100, false) }, a4: true, title: "Tài liệu thử");
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(2, doc.NumberOfPages);
        Assert.True(doc.GetPage(1).Height > doc.GetPage(1).Width);   // A4 dọc
        Assert.True(doc.GetPage(2).Width > doc.GetPage(2).Height);   // A4 ngang (ảnh ngang)
    }

    // Trang giấy phẳng: 1 hàng "chữ nhỏ" (nét mảnh, chân chữ thẳng hàng — kiểu từng bị nhận nhầm là dòng kẻ) + 1 dòng kẻ thật suốt trang.
    private static RgbaImage SmallTextPage()
    {
        const int W = 1240, H = 1754; var img = new RgbaImage(W, H); Array.Fill(img.Px, (byte)255);
        void Dot(int x, int y, byte v) { var p = (y * W + x) * 4; img.Px[p] = img.Px[p + 1] = img.Px[p + 2] = v; }
        for (var x = 200; x < 1000; x += 8)
            for (var i = 0; i < 6; i++) { Dot(x + i, 600, 60); Dot(x + i, 606, 60); if (i < 1) for (var y = 600; y < 606; y++) Dot(x + i, y, 60); }
        for (var x = 60; x < 1180; x++) { Dot(x, 900, 120); Dot(x, 901, 120); }
        return img;
    }

    [Fact]
    public void Small_text_row_stays_black_while_ruled_line_fades_464()
    {
        var o = ScanCore.Process(SmallTextPage(), null, 0, "bw", null, print: true);
        Assert.Equal(ScanCore.PrintSide, o.H);                              // phóng tới khổ in 300 dpi
        int dark = 0, gray = 0; byte line = 255;
        for (var x = 420; x < 1980; x++)
        {
            byte m = 255; for (var y = 1196; y < 1218; y++) m = Math.Min(m, o.Px[(y * o.W + x) * 4]);
            if (m < 90) dark++; else if (m < 240) gray++;
        }
        for (var y = 1795; y < 1810; y++) line = Math.Min(line, o.Px[(y * o.W + 1200) * 4]);
        Assert.True(dark > gray * 4, $"chữ đen {dark} · xám {gray}");
        Assert.InRange(line, 200, 240);                                      // dòng kẻ vẫn làm nhạt
    }

    [Fact]
    public void Net_makes_blurred_edges_steeper_and_keeps_paper_clean_464()
    {
        const int W = 600, H = 800; var img = new RgbaImage(W, H); var rnd = new Random(1);
        for (var y = 0; y < H; y++) for (var x = 0; x < W; x++)
        {   // cột chữ mờ nhòe rộng ~4 điểm trên giấy có nhiễu nhẹ
            var d = Math.Abs(x % 40 - 20) / 2.2; var v = 225 - 110 * Math.Exp(-d * d / 2) + rnd.Next(-3, 4); var p = (y * W + x) * 4;
            img.Px[p] = img.Px[p + 1] = img.Px[p + 2] = (byte)v; img.Px[p + 3] = 255;
        }
        var baseP = ScanCore.Resolve("tay", null) with { Li = false };
        var soft = ScanCore.Process(img, null, 0, "tay", baseP with { Net = 0 }); var sharp = ScanCore.Process(img, null, 0, "tay", baseP with { Net = 100 });
        byte At(RgbaImage i, int x) => i.Px[(400 * i.W + x) * 4];
        Assert.True(At(sharp, 300) < At(soft, 300) - 20, $"{At(soft, 300)} → {At(sharp, 300)}");
        Assert.True(At(sharp, 280) >= 250);
    }

    [Fact]
    public void Bw_pdf_page_is_one_bit_mask_double_resolution_464()
    {
        var b = ScanCore.ProcessBw(SmallTextPage(), null, 0, "bw", null);
        Assert.Equal(ScanCore.PrintSide * 2, b.H); Assert.NotNull(b.Line); Assert.Equal(222, b.LineGray);
        var ink = 0; foreach (var x in b.Bits) ink += System.Numerics.BitOperations.PopCount(x);
        Assert.InRange(ink, 1000, b.W * b.H / 50);
        Assert.Equal(0, b.Bits[b.H / 4 * ((b.W + 7) / 8) + 100]);           // nền giấy: không có mực
        var pdf = JpegPdf.Build(new[] { new JpegPdf.Page(b), new JpegPdf.Page(new byte[] { 0xFF, 0xD8, 0xFF, 0xD9 }, 100, 200, false) }, a4: false);
        Assert.True(pdf.Length < 200_000, pdf.Length + " byte");
        using var doc = UglyToad.PdfPig.PdfDocument.Open(pdf);
        Assert.Equal(2, doc.NumberOfPages); Assert.Equal(841.89, doc.GetPage(1).Height, 1);
        Assert.Equal(2, doc.GetPage(1).GetImages().Count()); Assert.Single(doc.GetPage(2).GetImages());
        // bản lưu trước 1.464 (7 thông số) → độ nét mặc định
        Assert.Equal(ScanCore.DefaultNet, ScanStore.ParseP("bw;100;55;50;0;1;80")!.Net);
        Assert.Equal(30, ScanStore.ParseP(ScanStore.FormatP(new ScanParams("bw", 1, 2, 3, false, 1, 4, 30)))!.Net);
    }

    [Fact]
    public void Store_saves_per_account()
    {
        var root = Path.Combine(Path.GetTempPath(), "kl-scan-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new Session { CurrentUser = new User { Username = "anan", Role = Roles.Admin } };
            var st = new ScanStore(root, s);
            var doc = new ScanDoc { Id = ScanStore.NewId(), Name = "Phiếu nhập" };
            doc.Pages.Add(new ScanPage { Source = new byte[] { 1, 2, 3 }, CropOn = true, Rot = 90, Mode = "tuy", P = new ScanParams("xam", 70, 40, 30, true, 0.9, 10), Nhom = "n1" });
            st.Save(doc);
            var l = st.List(); Assert.Single(l); Assert.Equal("Phiếu nhập", l[0].Name);
            var back = st.Load(doc.Id)!;
            Assert.Equal(90, back.Pages[0].Rot); Assert.True(back.Pages[0].CropOn); Assert.Equal(70, back.Pages[0].P!.Bong); Assert.Equal(new byte[] { 1, 2, 3 }, back.Pages[0].Source);
            Assert.Equal("n1", back.Pages[0].Nhom);   // 1.305: mã lần nạp giữ sau khi lưu / mở lại
            s.CurrentUser = new User { Username = "khac", Role = Roles.Admin };
            Assert.Empty(st.List());                                    // tài khoản khác không thấy
            Assert.Throws<BusinessException>(() => st.Load("../x"));
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }

    [Fact]
    public void Default_params_saved_per_mode_and_survive_reopen()   // 1.441
    {
        var root = Path.Combine(Path.GetTempPath(), "kl-scan-" + Guid.NewGuid().ToString("N"));
        try
        {
            var s = new Session { CurrentUser = new User { Username = "anan", Role = Roles.Admin } };
            var st = new ScanStore(root, s);
            Assert.Null(st.ModeParams("bw"));
            var p = new ScanParams("bw", 94.35, 33.47, 74.6, true, 1.32, 80);
            st.SaveDefault("bw", p);
            var st2 = new ScanStore(root, s);   // như mở lại app
            Assert.Equal("bw", st2.GetSetting("mode"));
            Assert.Equal(p, st2.ModeParams("bw"));
            Assert.Null(st2.ModeParams("tuy"));                       // chế độ khác không bị đè
            st2.SaveDefault("tuy", p with { Kieu = "xam" });
            Assert.Equal("xam", ScanStore.ParseP(st2.GetSetting("pTuy")!)!.Kieu);   // giữ khóa cũ pTuy
            Assert.Equal(p, st2.ModeParams("bw"));
            st2.SaveDefault("bw", null);                              // lưu thông số gốc → xóa
            Assert.Null(st2.ModeParams("bw"));
            s.CurrentUser = new User { Username = "khac", Role = Roles.Admin };
            Assert.Null(st2.ModeParams("tuy"));                       // riêng từng tài khoản
        }
        finally { try { Directory.Delete(root, true); } catch { } }
    }
}
