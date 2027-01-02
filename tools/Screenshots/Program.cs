using Avalonia;
using Avalonia.Controls;
using Avalonia.Headless;
using Avalonia.Threading;
using KhoLanh.App;
using KhoLanh.App.Views;
using KhoLanh.Core.Models;
using Avalonia.VisualTree;

// Công cụ nội bộ: tạo dữ liệu mẫu và chụp ảnh các màn hình chính (không cần màn hình thật).
// Chạy: dotnet run --project tools/Screenshots -- <thư mục ảnh>
var outDir = Path.GetFullPath(args.Length > 0 ? args[0] : "screenshots");
Directory.CreateDirectory(outDir);
var culture = System.Globalization.CultureInfo.GetCultureInfo("vi-VN");
System.Globalization.CultureInfo.DefaultThreadCurrentCulture = culture;
System.Globalization.CultureInfo.CurrentCulture = culture;

AppBuilder.Configure<App>()
    .UseSkia()
    .UseHeadless(new AvaloniaHeadlessPlatformOptions { UseHeadlessDrawing = false })
    .WithInterFont()
    .SetupWithoutStarting();

var data = Path.Combine(Path.GetTempPath(), "kholanh-demo-" + Guid.NewGuid().ToString("N")[..6]);
App.InitServices(data); KhoLanh.App.MainWindow.CacheEnabled = false; KhoLanh.App.Motion.ForceOff = Environment.GetEnvironmentVariable("SHOTS_MOTION") != "1";   // ảnh chụp cần màn hình mới mỗi lần mở; 1.414: không bắt giữa lúc mờ
var s = App.Services;
// 1.499: SHOTS_ONLY=phongchu — đọc file phông trong lúc bộ dọn rác chạy liên tục (Avalonia 11.3 văng cả tiến trình, try/catch không bắt được).
// 1.543: lên Avalonia 12 (đã sửa chỗ đọc phông) → bỏ bộ phông tự vá KhoLanh.PhongChu; cảnh này giờ đọc qua đúng đường của Avalonia 12.
static int ThuDoc(Avalonia.Media.Typeface tf, int lan)
{
    if (!Avalonia.Media.FontManager.Current.TryGetGlyphTypeface(tf, out var gt)) return 0;
    var dai = 0;
    for (var i = 0; i < lan; i++)
    {
        if (!gt.PlatformTypeface.TryGetStream(out var st)) return 0;
        using (st) { var b = new byte[st.Length]; var n = 0; while (n < b.Length) { var r = st.Read(b, n, b.Length - n); if (r <= 0) break; n += r; } if (n != b.Length) return 0; dai = n; }
    }
    return dai;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "phongchu")
{
    var dung = false;
    var don = new Thread(() => { while (!Volatile.Read(ref dung)) { GC.Collect(0); GC.WaitForPendingFinalizers(); } }) { IsBackground = true }; don.Start();
    var ho = Avalonia.Media.FontManager.Current.SystemFonts.Select(f => f.Name).Distinct().ToList();
    var dem = 0; long tong = 0; var dh = System.Diagnostics.Stopwatch.StartNew();
    while (dh.Elapsed.TotalSeconds < 20)
        foreach (var h in ho) { var dai = ThuDoc(new Avalonia.Media.Typeface(h), 200); if (dai > 0) { dem += 200; tong += dai * 200; } if (dh.Elapsed.TotalSeconds >= 20) break; }
    Volatile.Write(ref dung, true);
    if (dem == 0) throw new Exception("Không đọc được phông nào");
    // chữ đậm / nghiêng vẫn vẽ được qua bộ phông đã sửa
    var chu = new Avalonia.Controls.StackPanel { Margin = new Avalonia.Thickness(12), Spacing = 6 };
    foreach (var h in ho.Take(6)) foreach (var (st, wt) in new[] { (Avalonia.Media.FontStyle.Normal, Avalonia.Media.FontWeight.Normal), (Avalonia.Media.FontStyle.Normal, Avalonia.Media.FontWeight.SemiBold), (Avalonia.Media.FontStyle.Italic, Avalonia.Media.FontWeight.ExtraBold) })
        chu.Children.Add(new Avalonia.Controls.TextBlock { Text = $"{h} · {wt} {st} · Tồn kho lạnh 1,234.50 ▾ ✕ ● 📦", FontFamily = new Avalonia.Media.FontFamily(h), FontStyle = st, FontWeight = wt, FontSize = 16 });
    var cs = new Window { Width = 900, Height = 620, Content = chu }; cs.Show(); Pump(); Snap(cs, "phong-chu-499");
    Console.WriteLine($"[PHONGCHU] {ho.Count} phông · đọc {dem} lần · {tong / 1048576} MB · không văng");
    Environment.Exit(0);
}
// 1.412: SHOTS_ONLY=cuon — đo thời gian vẽ khi cuộn bảng lớn (4000 dòng × 16 cột, cuộn 300 bước) — so trước / sau bộ đệm chữ của SheetGrid.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cuon")
{
    var cols = Enumerable.Range(0, 16).Select(i => new KhoLanh.Core.Grid.GridColumn("c" + i, "Cột " + i, 110, i % 3 == 0 ? "number" : "text")).ToList();
    var rnd = new Random(7);
    var rows = Enumerable.Range(0, 4000).Select(r => (IEnumerable<string?>)Enumerable.Range(0, 16).Select(c => c % 3 == 0 ? (rnd.Next(1, 99999) / 10.0).ToString("0.0") : $"MH{r % 700:000}-{c}-{rnd.Next(100, 999)} Tôm sú").ToList()).ToList();
    var g = new KhoLanh.App.Controls.SheetGrid(); g.Model.Load(cols, rows);
    var w = new Window { Width = 1600, Height = 900, Content = g }; w.Show(); Pump();
    var vbar = g.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().First(b => b.Orientation == Avalonia.Layout.Orientation.Vertical);
    double Run(int steps, int stride)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew();
        for (var i = 0; i < steps; i++) { vbar.Value = (i * stride) % 3900; Dispatcher.UIThread.RunJobs(); using var f = w.CaptureRenderedFrame(); }
        return sw.Elapsed.TotalMilliseconds / steps;
    }
    Run(20, 3);   // làm nóng
    var nho = Run(300, 3);    // cuộn từng 3 dòng (lăn chuột)
    var xa = Run(100, 97);    // nhảy xa (kéo thanh cuộn)
    var w0 = new Window { Width = 1600, Height = 900, Content = new Border { Background = Avalonia.Media.Brushes.White } }; w0.Show(); Pump();
    var sw0 = System.Diagnostics.Stopwatch.StartNew(); for (var i = 0; i < 100; i++) { w0.InvalidateVisual(); ((Border)w0.Content!).InvalidateVisual(); Dispatcher.UIThread.RunJobs(); using var f = w0.CaptureRenderedFrame(); }
    Console.WriteLine($"[CUON] khung trống (chi phí chụp) {sw0.Elapsed.TotalMilliseconds / 100:0.0} ms");
    Console.WriteLine($"[CUON] lăn chuột {nho:0.0} ms/khung · kéo thanh cuộn {xa:0.0} ms/khung");
    Environment.Exit(0);
}
// 1.364: SHOTS_ONLY=cotnap — hộp «Cột chưa nhận được» (file đổi tên cột Mã hàng) + đã nhớ tên gọi khác
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cotnap")
{
    var heads = new List<string> { "Mã hàng hóa", "Tên hàng", "Đặc tính", "Size", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng", "Ghi chú" };
    var defs = KhoLanh.Core.TonKho.MauFile.BatBuocAnAn;
    var saved = false;
    var box = KhoLanh.App.Controls.CotNapBox.Build(KhoLanh.Core.TonKho.AnAnStore.Db, heads, defs, () => saved = true);
    var ww = KhoLanh.App.Ui.Dialog("Xem trước khi nạp · Tồn kho An An", new Avalonia.Controls.StackPanel { Children = { box! } }, 720); ww.Show(); Pump();
    Snap(ww, "24-cot-nap-thieu");
    var cmb = ww.GetVisualDescendants().OfType<Avalonia.Controls.ComboBox>().FirstOrDefault(); var btn = ww.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => b.Content as string == "Nhận");
    var okSel = cmb?.SelectedItem as string == "Mã hàng hóa";
    btn!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump();
    var nho = KhoLanh.Core.TonKho.CotNap.Doc(s.Lan, KhoLanh.Core.TonKho.AnAnStore.Db);
    var box2 = KhoLanh.App.Controls.CotNapBox.Build(KhoLanh.Core.TonKho.AnAnStore.Db, heads, defs, () => { });
    ww.Content = new Avalonia.Controls.StackPanel { Children = { box2! } }; Pump();
    Snap(ww, "24b-cot-nap-da-nho");
    Console.WriteLine($"[COTNAP] chọn sẵn đúng={okSel} đã lưu={saved} nhớ={nho.Count}");
    if (!okSel || !saved || nho.Count != 1) { Console.WriteLine("[COTNAP] HỎNG"); Environment.ExitCode = 1; }
    Environment.Exit(Environment.ExitCode);
}

// 1.85.1: không phần nào của trang (thanh công cụ, chữ…) được nằm trên mép dưới thanh menu 44px (lỗi Container 3D: trang bị dời lên −38px)
var navBad = new List<string>();
void CheckUnderNav(MainWindow w, string name)
{
    if (w.PageHost.Content is not Control root) return;
    var top = root.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Height > 0 && c is TextBlock or Button or TextBox or ComboBox)
        .Select(c => c.TranslatePoint(new Point(0, 0), w)?.Y ?? 999).DefaultIfEmpty(999).Min();
    if (top < 43.5) { navBad.Add($"{name} (y={top:0})"); Console.WriteLine($"  [HỎNG] {name}: nội dung ở y={top:0} < 44 (thanh menu)"); }
}
void Pump() { for (var i = 0; i < 5; i++) { Dispatcher.UIThread.RunJobs(); Thread.Sleep(30); } }
void SnapFlyout(Window w, Button anchor, string name)
{
    Pump();
    using var frame = w.CaptureRenderedFrame()!;
    var pres = ((MenuFlyout)anchor.Flyout!).Items.OfType<MenuItem>().First().GetVisualAncestors().OfType<MenuFlyoutPresenter>().First();
    var pt = anchor.TranslatePoint(new Point(0, anchor.Bounds.Height), w) ?? new Point(0, 0);
    var ps = new PixelSize((int)Math.Ceiling(pres.Bounds.Width), (int)Math.Ceiling(pres.Bounds.Height));
    using var pop = new Avalonia.Media.Imaging.RenderTargetBitmap(ps); pop.Render(pres);
    using var all = new Avalonia.Media.Imaging.RenderTargetBitmap(frame.PixelSize);
    using (var ctx = all.CreateDrawingContext())
    {
        ctx.DrawImage(frame, new Rect(0, 0, frame.Size.Width, frame.Size.Height));
        ctx.DrawImage(pop, new Rect(pt.X, pt.Y + 2, ps.Width, ps.Height));
    }
    all.Save(Path.Combine(outDir, name + ".png"));
    Console.WriteLine("  " + name);
}

void SnapPopup(Window w, Control child, Control anchor, string name)
{
    Pump();
    using var frame = w.CaptureRenderedFrame()!;
    var pt = anchor.TranslatePoint(new Point(0, anchor.Bounds.Height), w) ?? new Point(0, 0);
    var ps = new PixelSize((int)Math.Ceiling(child.Bounds.Right), (int)Math.Ceiling(child.Bounds.Bottom));
    using var pop = new Avalonia.Media.Imaging.RenderTargetBitmap(ps); pop.Render(child);
    using var all = new Avalonia.Media.Imaging.RenderTargetBitmap(frame.PixelSize);
    using (var ctx = all.CreateDrawingContext())
    {
        ctx.DrawImage(frame, new Rect(0, 0, frame.Size.Width, frame.Size.Height));
        ctx.DrawImage(pop, new Rect(child.Bounds.X, child.Bounds.Y, child.Bounds.Width, child.Bounds.Height), new Rect(pt.X, pt.Y, child.Bounds.Width, child.Bounds.Height));
    }
    all.Save(Path.Combine(outDir, name + ".png"));
    Console.WriteLine("  " + name);
}

/// <summary>Nhập liệu: gõ vào cột Mã hàng → ô gợi ý (popup ghép vào ảnh).</summary>
void SnapSuggest(Window w, string name)
{
    var g = w.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    for (var i = 0; i < 60 && typeof(EntryView).GetField("_sugs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null) is null; i++) { Thread.Sleep(50); Pump(); }
    var mc = Enumerable.Range(0, g.Model.ColCount).First(c => g.Model.Columns[c].Header == "Mã hàng");
    g.Select(3, mc); g.BeginEdit("1620");   // 1.92: gợi ý chỉ từ Tồn kho An An, 4 số = đoạn Size
    for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    var pop = (Avalonia.Controls.Primitives.Popup)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_sug", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(g)!;
    var ed = (TextBox)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_editor", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(g)!;
    if (pop.IsOpen && pop.Child is Control ch) SnapPopup(w, ch, ed, name); else { Console.WriteLine("  (không mở được gợi ý)"); Snap(w, name); }
    var esc = new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Escape, RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent };
    ed.RaiseEvent(esc); ed.RaiseEvent(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Escape, RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent }); Pump();
}

void Snap(Window w, string name)
{
    Pump();
    Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(2); Pump();   // headless: vẽ lại theo bố cục mới nhất (không thì ảnh giữ khung cũ)
    using var frame = w.CaptureRenderedFrame();
    frame!.Save(Path.Combine(outDir, name + ".png"));
    Console.WriteLine("  " + name);
}

// Máy mới cài lần đầu: chọn nơi lưu dữ liệu
var pickWin = new DataFolderWindow(new KhoLanh.Core.Data.DataLocation(Path.Combine(Path.GetTempPath(), "kholanh-demo-macdinh")));
pickWin.Show();
Snap(pickWin, "00-chon-noi-luu-du-lieu");
pickWin.Close();

// Màn đăng nhập lần đầu
var first = new LoginWindow();
first.Show();
Snap(first, "01-thiet-lap-lan-dau");
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v206")
{
    // 1.106: máy mới = màn Đăng nhập thường (không mã); nút "Máy đầu tiên" mở form tạo Quản trị.
    var okL = first.Heading.Text == "Đăng nhập" && !first.FullNamePanel.IsVisible && first.SetupButton.IsVisible;
    Console.WriteLine($"[v206] máy mới: tiêu đề \"{first.Heading.Text}\", ô họ tên {(first.FullNamePanel.IsVisible ? "hiện" : "ẩn")}, nút máy đầu tiên {(first.SetupButton.IsVisible ? "có" : "không")}");
    Snap(first, "v206-may-moi-dang-nhap");
    first.SetupButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.Button.ClickEvent)); Pump();
    okL &= first.FullNamePanel.IsVisible && first.Heading.Text == "Thiết lập lần đầu";
    Snap(first, "v206-may-dau-tien");
    if (!okL) { Console.WriteLine("        HỎNG: màn đăng nhập máy mới"); Environment.ExitCode = 1; }
}
first.Close();

// Dữ liệu mẫu
s.Auth.CreateFirstAdmin("admin", "Nguyễn Văn An", "matkhau1");
s.Auth.Login("admin", "matkhau1");
s.Settings.Set("company_name", "CÔNG TY TNHH KHO LẠNH MẪU");
s.Settings.Set("warehouse_name", "Kho lạnh số 1");
s.Auth.CreateUser("nv1", "Trần Thị Bình", "matkhau2", Roles.Staff);

var login = new LoginWindow();
login.Show();
login.UserBox.Text = "admin";
Snap(login, "02-dang-nhap");
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v222")
{
    // 1.122: bỏ "Đăng nhập bằng Google" — màn đăng nhập không còn nút / chữ Google nào (kể cả khi máy có mã OAuth).
    var hasG = login.GetVisualDescendants().OfType<Avalonia.Controls.Button>().Any(b => b.IsVisible && (b.Content?.ToString() ?? "").Contains("Google"));
    Console.WriteLine($"[v222] nút Đăng nhập bằng Google: {(hasG ? "CÒN" : "không có")}");
    if (hasG) { Console.WriteLine("        HỎNG: còn nút đăng nhập Google"); Environment.ExitCode = 1; }
    login.Close(); return;
}
login.Close();

// Chế độ LAN: máy này làm máy chủ chính (cổng ngẫu nhiên để không đụng máy thật) + một mục trùng sửa mẫu.
s.Settings.Set("lan_addrs", "192.168.1.10:47820");
s.Settings.Set("lan_name", "MAY-CHU-KHO");
KhoLanh.Core.Lan.LanService.Configure(s.Settings, s.Session, KhoLanh.Core.Lan.LanService.RoleServer, null, 47000 + Random.Shared.Next(900));
App.InitServices(data); KhoLanh.App.MainWindow.CacheEnabled = false;
s = App.Services;
s.Auth.Login("admin", "matkhau1");
s.Lan.Speed = 0.01; s.Lan.TickMs = 20;
s.Lan.Start();
for (var i = 0; i < 100 && !s.Lan.Serving; i++) Thread.Sleep(30);
using (var c = s.Db.Open())
{
    Dapper.SqlMapper.Execute(c, "INSERT INTO lan_conflicts(at, machine, username, db_key, sheet, status, base_data, client_data, server_data, result_data, note) VALUES('22/11/2026 15:42','MAY-KHO-2','nv1','ton-kho-gui','PhieuXuat','cho','[]','[{},{},{}]','[{},{}]',NULL,'hai bên cùng sửa hoặc xóa một dòng')");
    Dapper.SqlMapper.Execute(c, "INSERT INTO lan_conflicts(at, machine, username, db_key, sheet, status, base_data, client_data, server_data, result_data, note) VALUES('22/11/2026 15:42','MAY-KHO-2','nv1','ton-kho-an-an','DacTinh','gop','[]','[{},{}]','[{}]','[{},{},{}]','tự gộp: máy con bỏ 0 dòng, thêm 1 dòng')");
}

// Nhập liệu mẫu
{
    var tpl = KhoLanh.Core.Entry.EntryService.BuiltIn[0];
    var pg = s.Entry.Create("Nhập kho 22/11", tpl);
    var rnd = new Random(7);
    string[] hang = { "HLSO 16/20 BLOCK", "PD 31/40 IQF", "PTO 26/30", "HOSO 20/30 SEMI", "PDTO 41/50 IQF" };
    var rows = Enumerable.Range(0, 60).Select(i =>
    {
        var thung = rnd.Next(10, 400); var kg = new[] { 10, 12, 20 }[rnd.Next(3)];
        return new[] { $"{1 + i / 10:00}/11/2026", $"AN{rnd.Next(1000, 9999)}-{i % 7}", hang[i % 5], new[] { "16/20", "31/40", "26/30" }[i % 3],
            thung.ToString(), kg.ToString(), (thung * kg).ToString(), $"K{rnd.Next(1, 9)}-{rnd.Next(1, 30):00}", i % 3 == 0 ? "AN AN" : "MINH PHÚ", i % 9 == 0 ? "Hàng gửi" : "" };
    }).ToList();
    s.Entry.Save(pg, tpl.Columns, rows);
    s.Entry.Create("Kiểm kê kho 2", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
}

// Tổng hợp mẫu: Bảng 1 lấy từ danh sách mã hàng mặc định
{
    var th = s.TongHop; th.Load();
    var rnd = new Random(3);
    var codes = th.Results.Where(r => r.Code.Length == 21).Take(400).Select(r => r.Code).ToList();
    th.Tab2 = new KhoLanh.Core.TongHop.TongHopService.Table
    {
        Headers = new() { "Ngày", "Mã hàng", "Số thùng", "Số kg" }, CodeCol = "Mã hàng", DateCol = "Ngày",
        Rows = Enumerable.Range(0, 80).Select(i => new Dictionary<string, System.Text.Json.Nodes.JsonNode?>
        {
            ["Ngày"] = $"{20 + i / 30}/11/2026", ["Mã hàng"] = codes[rnd.Next(12)], ["Số thùng"] = rnd.Next(5, 200), ["Số kg"] = rnd.Next(50, 4000),
        }).ToList(),
    };
    th.Save();
}

// Báo cáo rã đông mẫu: file báo cáo kho giả lập → Bảng 2 → lưu Bảng 3
{
    var rnd = new Random(5);
    string[] sp = { "VRHL", "VRHO", "VRPD" }, tt = { "XXX", "XEC", "XTC", "XAI" }, sz = { "3140", "4150", "5160", "0914", "0030", "0045", "4LXX" };
    var xlsx = Path.Combine(data, "rd-mau.xlsx");
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wb.AddWorksheet("Sheet1");
        ws.Cell(1, 1).Value = "BÁO CÁO NHẬP XUẤT TRONG NGÀY";
        var heads = new[] { "Loại chứng từ", "Mã hàng", "Tên hàng", "Số lượng", "Ngày chứng từ", "Trọng lượng", "Net" };
        for (var i = 0; i < heads.Length; i++) ws.Cell(3, i + 1).Value = heads[i];
        var r = 4;
        for (var d = 14; d <= 21; d++)
            for (var k = 0; k < 14; k++)
            {
                var size = sz[rnd.Next(sz.Length)];
                var code = sp[rnd.Next(sp.Length)] + "BTN" + tt[rnd.Next(tt.Length)] + (rnd.Next(6) == 0 ? "TGS" : "R00") + size + "IME1";
                var sl = rnd.Next(20, 500); var tl = new[] { 9, 10.8, 12.6 }[rnd.Next(3)];
                ws.Cell(r, 1).Value = "Xuất xả"; ws.Cell(r, 2).Value = "TPC-" + code;
                ws.Cell(r, 3).Value = size == "0914" ? "Tôm HLSO, 10%, 91/120 (9 kg x 1 gói)" : "Tôm";
                ws.Cell(r, 4).Value = sl; ws.Cell(r, 5).Value = new DateTime(2026, 11, d); ws.Cell(r, 6).Value = tl;
                if (k % 5 != 0) ws.Cell(r, 7).Value = Math.Round(sl * tl, 2);
                r++;
            }
        wb.SaveAs(xlsx);
    }
    var rd = s.RaDong; rd.Load();
    var dt = KhoLanh.Core.RaDong.RaDongService.ReadExcel(xlsx);
    rd.SetBang1(dt);
    var plan = rd.DaysFrom().Where(p => p.Key != "2026-11-21").Select(p => new KhoLanh.Core.RaDong.RaDongService.DayPlan { Date = p.Key, Rows = p.Value }).ToList();
    rd.Apply(plan, dt.FileName, "", 0, "replace");
    var k0 = rd.Compute().Order.Last();
    rd.EditGroup(k0, rd.Compute().NetCol, "1234.5");
    rd.AddRow("2026-11-20", "BTP", "31/40", "12", "");
}

// Đối chiếu hàng ngày mẫu: 2 file Kho (thay thùng / rã đông) + 1 file Xưởng 2 sheet, có lệch / chỉ 1 bên / nằm nhầm file
{
    var rnd = new Random(11);
    string Code(int i) => "VRPDBTN" + new[] { "XXX", "XEC", "XTC", "XAI" }[i % 4] + "R00" + new[] { "3140", "4150", "5160", "2630", "1620", "6170" }[i % 6] + "IM" + (char)('A' + i % 7) + "1";
    var days = Enumerable.Range(18, 4).Select(d => new DateTime(2026, 11, d)).ToList();
    var thay = new List<(DateTime d, string ma, double sl, double tl)>(); var rad = new List<(DateTime d, string ma, double sl, double tl)>();
    for (var di = 0; di < days.Count; di++)
        for (var k = 0; k < 7; k++)
        {
            var row = (days[di], Code(di * 7 + k), (double)rnd.Next(10, 300), new[] { 9.0, 10.8, 12.6 }[rnd.Next(3)]);
            if (k < 4) thay.Add(row); else rad.Add(row);
        }
    string KhoFile(string name, List<(DateTime d, string ma, double sl, double tl)> rows)
    {
        var path = Path.Combine(data, name);
        using var wb = new ClosedXML.Excel.XLWorkbook();
        var ws = wb.AddWorksheet("Xuat");
        ws.Cell(1, 1).Value = "BẢNG KÊ " + name.ToUpperInvariant();
        var heads = new[] { "Ngày", "Mã hàng", "Tên hàng", "Số lượng", "Trọng lượng", "Net" };
        for (var i = 0; i < heads.Length; i++) ws.Cell(3, i + 1).Value = heads[i];
        var r = 4;
        foreach (var g in rows.GroupBy(x => x.d))
        {
            var first = r;
            foreach (var x in g) { ws.Cell(r, 1).Value = x.d; ws.Cell(r, 2).Value = "TPC-" + x.ma; ws.Cell(r, 3).Value = "Tôm PD size " + x.ma[13..17]; ws.Cell(r, 4).Value = x.sl; ws.Cell(r, 5).Value = x.tl; ws.Cell(r, 6).Value = x.sl * x.tl; r++; }
            ws.Cell(r, 1).Value = g.Key; ws.Cell(r, 4).FormulaA1 = $"SUM(D{first}:D{r - 1})"; ws.Cell(r, 6).FormulaA1 = $"SUM(F{first}:F{r - 1})"; r++;
        }
        wb.RecalculateAllFormulas();   // ghi sẵn kết quả công thức như Excel lưu
        wb.SaveAs(path);
        return path;
    }
    // Xưởng: lệch 1 mã ngày 19, mã cuối ngày 20 của Thay thùng Xưởng ghi ở sheet Rã đông (nằm nhầm file), thêm 1 mã chỉ Xưởng có
    var xThay = thay.Select(x => (x.d, x.ma, x.sl, net: x.sl * x.tl)).ToList(); var xRad = rad.Select(x => (x.d, x.ma, x.sl, net: x.sl * x.tl)).ToList();
    var li = xThay.FindIndex(x => x.d.Day == 19); xThay[li] = (xThay[li].d, xThay[li].ma, xThay[li].sl - 5, xThay[li].net - 5 * 10.8);
    var mv = xThay.FindLastIndex(x => x.d.Day == 20); xRad.Add(xThay[mv]); xThay.RemoveAt(mv);
    xRad.Add((days[3], Code(40), 24, 24 * 12.6));
    var xu = Path.Combine(data, "xuong.xlsx");
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        foreach (var (name, rows) in new[] { ("Thay thùng", xThay), ("Rã đông", xRad) })
        {
            var ws = wb.AddWorksheet(name);
            var heads = new[] { "Ngày", "Mã hàng", "Số lượng", "Net" };
            for (var i = 0; i < heads.Length; i++) ws.Cell(1, i + 1).Value = heads[i];
            var r = 2;
            foreach (var x in rows.OrderBy(x => x.d)) { ws.Cell(r, 1).Value = x.d; ws.Cell(r, 2).Value = x.ma; ws.Cell(r, 3).Value = x.sl; ws.Cell(r, 4).Value = x.net; r++; }
        }
        wb.SaveAs(xu);
    }
    var dc = s.DoiChieu; dc.Load();
    dc.LinkFile("kho1", KhoFile("xuat-thay-thung.xlsx", thay)); dc.LinkFile("kho2", KhoFile("xuat-ra-dong.xlsx", rad)); dc.LinkFile("xuong", xu);
    var fix = rad.First(x => x.d.Day == 18);
    dc.ApplyOps(new() { new KhoLanh.Core.DoiChieu.DcxEngine.Op { Type = "setsl", Slot = 2, Ngay = "2026-11-18", Ma = fix.ma, Target = fix.sl + 2 } }, $"Đổi SL {fix.ma} ngày 18/11/2026 ở Xuất rã đông thành {fix.sl + 2}");
}

var vtDemo = new List<(string Vt, string Ma, string Ten, string Lo, int Sl, double Tl)>();
// Tồn vị trí mẫu: file vị trí 3 khu, phiếu hôm qua (đã vào lưu trữ), phiếu hôm nay, 1 phiếu chưa chọn loại
{
    var rnd = new Random(11);
    string Ma(int n) => "TPC-VRHLBTN" + new[] { "XXX", "XEC", "XTC" }[n % 3] + "R00" + new[] { "3140", "4150", "5160", "2630", "1620" }[n % 5] + "IM" + (char)('A' + n % 4) + "1";
    string[] dts = { "IQF", "Semi", "Block" }; string[] hds = { "HD-2611", "HD-2614", "HD-2620" };
    var path = Path.Combine(data, "TON VI TRI 23.11.xlsx");
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wb.AddWorksheet("TonViTri");
        ws.Cell(1, 1).Value = "BÁO CÁO TỒN KHO THEO VỊ TRÍ";
        var heads = KhoLanh.Core.ViTri.ViTriService.TemplateColumns;
        for (var i = 0; i < heads.Length; i++) ws.Cell(3, i + 1).Value = heads[i];
        var r = 4; var no = 0;
        void Put(string vt, int m)
        {
            ws.Cell(r, 1).Value = 1000 + no; ws.Cell(r, 2).Value = Ma(m);
            ws.Cell(r, 3).Value = $"Tôm PD BTP ({new[] { "1.8", "2", "0.9" }[m % 3]} kg x {new[] { 6, 5, 10 }[m % 3]} gói) - {dts[m % 3]} - {hds[m % 3]}";
            ws.Cell(r, 4).Value = "Thùng"; ws.Cell(r, 5).Value = "L" + (2600 + m % 7);
            ws.Cell(r, 6).Value = vt;
            var sl = rnd.Next(40, 160); var tl = new[] { 10.8, 10.0, 9.0 }[m % 3];
            if (Ma(m).EndsWith("A1")) sl = Math.Max(1, sl / 10) * new[] { 6, 5, 10 }[m % 3];   // mã tính theo gói: số gói chẵn kiện
            ws.Cell(r, 7).Value = sl; ws.Cell(r, 8).Value = tl; ws.Cell(r, 9).Value = sl * tl; r++; no++;
            vtDemo.Add((vt, Ma(m), ws.Cell(r - 1, 3).GetString(), "L" + (2600 + m % 7), sl, tl));
        }
        // Kho 1 (sơ đồ mặc định A9×4, B12×4, C12×4, D14×4, 7 tầng): ~45% ô có hàng, vài ô lẫn 2 size, 1 tầng vượt mức
        foreach (var (khu, nd) in new[] { ("A", 9), ("B", 12), ("C", 12), ("D", 14) })
            for (var d = 1; d <= nd; d++)
                for (var t = 1; t <= 7; t++)
                    for (var k = 1; k <= 4; k++)
                    {
                        var fill = khu == "A" ? 0.6 : khu == "D" ? 0.25 : 0.45;
                        if (rnd.NextDouble() > fill * (t <= 2 ? 1.3 : 1)) continue;
                        var m = (d * 3 + t + "ABCD".IndexOf(khu) * 5) % 14;
                        Put($"TG1.{khu}.{d:00}.{t}.{k}", m);
                        if (rnd.NextDouble() < 0.05) Put($"TG1.{khu}.{d:00}.{t}.{k}", (m + 1) % 14);
                    }
        Put("TG1.A.01.1.1", 9); Put("TG1.A.01.1.2", 11); Put("TG1.A.01.1.3", 12);   // tầng 1 dãy 1 khu A: 4 khoang nhưng > 4 pallet
        for (var j = 0; j < 40; j++) Put($"TG2.{"EFGH"[j % 4]}.{1 + j % 12:00}.{1 + j % 5}.{1 + j % 4}", j % 14);
        for (var j = 0; j < 5; j++) Put($"TG1.Z.01.1.{j + 1}", j + 2);
        wb.SaveAs(path);
    }
    var vt = s.ViTri; vt.Load(); vt.Import(vt.ReadFile(path));
    List<KhoLanh.Core.ViTri.ViTriService.Pick> P(params (int i, double q)[] x) => x.Select(t => new KhoLanh.Core.ViTri.ViTriService.Pick(t.i, t.q)).ToList();
    var y = DateTime.Today.AddDays(-1);
    vt.CreateSlip(P((0, 12), (3, 8), (9, 20)), true, "xuatxa", y, "");
    vt.CreateSlip(P((1, 15), (4, 6)), false, "thaythung", y, "");
    vt.CreateSlip(P((12, 10), (15, 5)), true, "xuatxa", y, "");
    vt.CreateSlip(P((20, 4)), false, "", y, "");
    vt.CreateSlip(P((2, 30), (5, 12), (8, 9), (11, 16)), true, "xuatxa", DateTime.Today, "Phiếu xả khu C");
    vt.CreateSlip(P((7, 10), (10, 6)), false, "thaythung", DateTime.Today, "");

    // Sơ đồ kho: quy cách cho phần lớn mã, khóa kiểm kê khu D dãy 3
    var sd = s.SoDo; sd.Load();
    var mas = sd.B.Pos.SelectMany(p => p.It).Select(x => (x.Ma, x.Ten)).Distinct().ToList();
    sd.SaveQc(mas.Take(mas.Count - 3).Select(x => (x.Ma, KhoLanh.Core.SoDo.SoDoCore.GoiY(x.Ten) is { } g && x.Ma.EndsWith("A1") ? "gói" : "kiện", KhoLanh.Core.SoDo.SoDoCore.GoiY(x.Ten)?.Gk ?? 0)));
    sd.AddLocks(new[] { ("TG1", "D", 3) }, "kiểm kê tháng 11");

    // Đối chiếu kiểm kê: tồn An An = tổng theo vị trí (+ vài chỗ lệch), 2 trang kiểm kê (TG1 A–B hôm qua, phần còn lại hôm nay),
    // vài ô đếm lệch, 1 mã gõ sai, 1 mã lạ, khu D dãy 13–14 chưa đếm; số kế toán dán tay.
    var ic = System.Globalization.CultureInfo.InvariantCulture;
    // tồn hiện tại theo vị trí (sau các phiếu xả), tính theo kiện
    vtDemo = sd.B.Pos.Where(p => !p.Z).SelectMany(p => p.It.Select(x => (p.Code, x.Ma.StartsWith("TPC-") ? x.Ma : "TPC-" + x.Ma, x.Ten, x.Lo, (int)Math.Round(KhoLanh.Core.SoDo.SoDoCore.KienOf(x.Sl, sd.QcOf(x.Ma))), x.Tl))).ToList();
    var stock = vtDemo.GroupBy(x => x.Ma).Select((g, i) => (Ma: g.Key, Ten: g.First().Ten, Ton: g.Sum(x => x.Sl) + (i == 2 ? 24 : i == 5 ? -10 : 0), Tl: g.First().Tl)).ToList();
    var headers = new[] { "Item ID", "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng" };
    var arr = new System.Text.Json.Nodes.JsonArray(stock.Select((r, i) => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
    {
        ["c0"] = (100 + i).ToString(), ["c1"] = r.Ma, ["c2"] = r.Ten, ["c3"] = "IQF", ["c4"] = "HD-2611", ["c5"] = "Thùng", ["c6"] = r.Ton.ToString(ic), ["c7"] = r.Tl.ToString(ic),
    }).ToArray());
    var meta = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(headers.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["fileName"] = "TON KHO AN AN 22.11.xlsx", ["dataDate"] = DateTime.Today.AddDays(-1).ToString("dd/MM/yyyy") };
    s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["LoadData"] = arr, ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + meta.ToJsonString() }) });

    var kkTpl = KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke");
    var typoMa = stock[7].Ma; var typoTo = typoMa[..^3] + "B" + typoMa[^2..];
    if (typoTo == typoMa) typoTo = typoMa[..^3] + "C" + typoMa[^2..];
    var typoDone = false;
    string[] Line((string Vt, string Ma, string Ten, string Lo, int Sl, double Tl) x, int idx)
    {
        var sl = x.Sl; var ma = x.Ma; var tl = x.Tl;
        if (idx % 97 == 5) sl -= 3; else if (idx % 131 == 11) sl += 2;
        if (!typoDone && ma == typoMa) { ma = typoTo; typoDone = true; }
        if (ma == stock[10].Ma && idx % 2 == 0) tl += 0.5;
        // 1.456: đặt theo TÊN cột của mẫu Kiểm kê hiện tại (từ 1.115 có Lô · Đặc tính trước Ghi chú — ghi theo thứ tự 1.62 thì Ghi chú / Ngày nhập lệch sang Lô / Đặc tính)
        return KkLine(x.Vt, ma, "", tl.ToString(ic), sl.ToString(), "lô " + x.Lo, DateTime.Today.ToString("dd/MM/yyyy"));
    }
    string[] KkLine(string vt, string ma, string size, string tl, string sl, string gc, string nn)
    {
        var r = new string[kkTpl.Columns.Count]; Array.Fill(r, "");
        void Put(string h, string v) { var i = kkTpl.Columns.FindIndex(c => c.Header == h); if (i >= 0) r[i] = v; }
        Put("Vị trí", vt); Put("Mã hàng", ma); Put("Size", size); Put("Trọng lượng", tl); Put("Số lượng", sl); Put("Ghi chú", gc); Put("Ngày nhập", nn);
        return r;
    }
    var all = vtDemo.Select((x, i) => (x, i)).ToList();
    bool Part1(string vt) => vt.StartsWith("TG1.A.") || vt.StartsWith("TG1.B.");
    bool Skip(string vt) => vt.StartsWith("TG1.D.14.6") || vt.StartsWith("TG1.D.14.7");
    var kp1 = s.Entry.Create($"Kiểm kê TG1 khu A-B {DateTime.Today.AddDays(-1):dd/MM/yyyy}", kkTpl);
    s.Entry.Save(kp1, kp1.Columns, all.Where(t => Part1(t.x.Vt)).Select(t => (IReadOnlyList<string>)Line(t.x, t.i)).ToList());
    var rest = all.Where(t => !Part1(t.x.Vt) && !Skip(t.x.Vt)).Select(t => (IReadOnlyList<string>)Line(t.x, t.i)).ToList();
    rest.Add(KkLine("TG1.C.05.6.4", "TPC-VRHLBTNXEC0006070IMA1", "60/70", "10", "18", "hàng lạ, chưa có mã", DateTime.Today.ToString("dd/MM/yyyy")));
    var kp2 = s.Entry.Create($"Kiểm kê TG1 C-D, TG2 {DateTime.Today:dd/MM/yyyy}", kkTpl);
    s.Entry.Save(kp2, kp2.Columns, rest);

    var kk = s.KiemKe; kk.Load();
    {   // 1.256: Đối chiếu kiểm kê không đọc module Tồn kho An An — nạp cùng dữ liệu vào nguồn riêng
        var kMeta = System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read("ton-kho-an-an", "LoadDataMeta")) as System.Text.Json.Nodes.JsonArray;
        var mj = kMeta is { Count: > 0 } && kMeta[0]?["data"]?.ToString() is { } md ? System.Text.Json.Nodes.JsonNode.Parse(md.StartsWith("__JSON__") ? md[8..] : md) : null;
        var hd = (mj?["headers"] as System.Text.Json.Nodes.JsonArray ?? new()).Select(x => x?.ToString() ?? "").ToList();
        var kData = (System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read("ton-kho-an-an", "LoadData")) as System.Text.Json.Nodes.JsonArray ?? new())
            .Select(o => Enumerable.Range(0, hd.Count).Select(i => o?["c" + i]?.ToString() ?? "").ToArray()).ToList();
        if (hd.Count > 0) kk.LoadStockFile(hd, kData, mj?["fileName"]?.ToString() ?? "Ton kho.xlsx", mj?["dataDate"]?.ToString() ?? "");
    }
    kk.SetChosen(new[] { kp1.Id, kp2.Id }, latestOnly: true);
    kk.SaveKeToan(stock.Select((r, i) => new KhoLanh.Core.KiemKe.KiemKeCore.KtRow(r.Ma, r.Ten, r.Tl.ToString(ic), r.Ton.ToString(ic), ((r.Ton + (i == 3 ? 15 : 0)) * r.Tl).ToString(ic))), "Dán từ file kế toán");
    kk.SetPeople(new[] { "Anh Tuấn", "Chị Hoa", "Anh Phúc" });
}

// Kết quả kháng sinh mẫu (giả lập): 3 ngày kiểm lần 1 (có phiếu PDF), vài lô kiểm lại "MKS chờ", vài lô có Oxy / Cipro / AOZ
{
    var rnd = new Random(5);
    var rules = KhoLanh.Core.KhangSinh.KhangSinhCore.DefaultRules();
    var rows = new System.Text.Json.Nodes.JsonArray();
    string[] ncc = { "PHI X2L1", "PHI X2L2", "THUẬN PHƯỚC", "MINH HẢI", "CÀ MAU 3" };
    var n = 0;
    for (var day = 3; day >= 1; day--)
    {
        var d = DateTime.Today.AddDays(-day); var iso = d.ToString("yyyy-MM-dd");
        for (var lo = 1; lo <= 16; lo++)
        {
            var inp = KhoLanh.Core.KhangSinh.KhangSinhCore.FieldKeys.ToDictionary(k => k, _ => "ND");
            var x = rnd.NextDouble();
            if (x < 0.18) inp["oxy"] = (rnd.Next(5, 40)).ToString();
            else if (x < 0.3) inp["cipro"] = (rnd.Next(2, 9) + 0.4).ToString(System.Globalization.CultureInfo.InvariantCulture);
            else if (x < 0.34) inp["enro"] = "3.1";
            if (day == 2 && lo == 7) inp["aoz"] = "0.4";
            if (day == 1 && lo == 11) inp["oxy"] = "95";
            var rule = KhoLanh.Core.KhangSinh.KhangSinhCore.PickBest(rules, inp);
            var rec = new System.Text.Json.Nodes.JsonObject
            {
                ["date"] = iso, ["batch"] = lo.ToString(), ["stt"] = null, ["savedAt"] = d.AddHours(15).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
                ["source"] = "lan1-import", ["dat"] = rule?.Dat ?? "", ["kyhieu"] = rule?.KyHieu ?? "", ["inputs"] = KhoLanh.Core.KhangSinh.KhangSinhCore.InputsJson(inp),
                ["note"] = ncc[(lo + day) % ncc.Length], ["mota"] = "",
                ["lan1Src"] = new System.Text.Json.Nodes.JsonObject { ["file"] = $"KQKS KHO ngày {d:dd.MM.yy}.pdf", ["ngayKiem"] = iso, ["stt"] = lo, ["trang"] = 1 + lo / 9, ["canhBao"] = new System.Text.Json.Nodes.JsonArray(), ["xacNhanTay"] = false, ["suaTay"] = false },
            };
            if (!inp.Values.All(v => v == "ND") && day >= 2 && inp["aoz"] == "ND")
            {
                var d2 = d.AddDays(1); var ok = KhoLanh.Core.KhangSinh.KhangSinhCore.FieldKeys.ToDictionary(k => k, _ => "ND");
                var r2 = KhoLanh.Core.KhangSinh.KhangSinhCore.PickBest(rules, ok);
                var l = new System.Text.Json.Nodes.JsonObject
                {
                    ["dat"] = r2?.Dat ?? "", ["kyhieu"] = r2?.KyHieu ?? "", ["kq1"] = rule?.KyHieu ?? "", ["inputs"] = KhoLanh.Core.KhangSinh.KhangSinhCore.InputsJson(ok), ["ghichu"] = "",
                    ["mau"] = $"MKS chờ {++n} ngày {d2:dd.MM} · LSX: 0{50 + n}/11 · Lô: {lo} ({d:dd.MM.yy})", ["group"] = "", ["date"] = d2.ToString("yyyy-MM-dd"),
                    ["so"] = $"{d2:dd}/KS {d2:MM}", ["file"] = $"KQKS MKS chờ ngày {d2:dd.MM.yy}.pdf", ["stt"] = n, ["trang"] = 1, ["xacNhanTay"] = false, ["suaTay"] = false,
                    ["savedAt"] = d2.AddHours(16).ToUniversalTime().ToString("yyyy-MM-dd'T'HH:mm:ss.fff'Z'"),
                };
                rec["lan2"] = l.DeepClone(); rec["lan2All"] = new System.Text.Json.Nodes.JsonArray(l);
            }
            rows.Add(new System.Text.Json.Nodes.JsonObject { ["key"] = $"s:batch:{iso}:{lo}:demo{day}{lo:00}", ["value"] = rec.ToJsonString() });
        }
    }
    s.Lan.Write(KhoLanh.Core.KhangSinh.KhangSinhService.Db, new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { [KhoLanh.Core.KhangSinh.KhangSinhService.Sheet] = rows });
}

// Phiếu xuất mẫu cho "Phiếu xuất hệ thống" (Tồn kho An An, Tồn kho gửi; Tồn theo vị trí đã có phiếu mẫu ở trên)
{
    var t0 = DateTime.Today;
    var slips = new System.Text.Json.Nodes.JsonArray();
    string[] tens = { "Tôm sú BTP IQF", "Tôm thẻ PD Semi", "Mực ống cắt khoanh", "Cá basa fillet" };
    for (var i = 0; i < 9; i++)
    {
        var lines = new System.Text.Json.Nodes.JsonArray();
        for (var k = 0; k <= i % 4; k++)
            lines.Add(new System.Text.Json.Nodes.JsonObject { ["maHang"] = $"TPC-VRHLBTNX{k}CR00{314 + i}IME1", ["tenHang"] = tens[k], ["size"] = new[] { "16/20", "21/25", "31/40", "U10" }[k], ["hopDong"] = $"HD{20 + i}", ["qty"] = 10 + i * 3 + k });
        var o = new System.Text.Json.Nodes.JsonObject { ["id"] = $"PX-{118 + i:0000}", ["createdAt"] = t0.AddDays(-i / 2.0).AddHours(8 + i).ToString("yyyy-MM-dd'T'HH:mm:ss"), ["nguoiTao"] = i % 3 == 0 ? "Lan" : "Nguyễn Văn An", ["ghiChu"] = i % 2 == 0 ? "Xuất container 40ft" : "", ["deducted"] = true, ["lines"] = lines };
        if (i % 3 == 0) { o["phoneId"] = "dt" + i; o["phoneMaPhieu"] = $"DT{t0:yyMMdd}-0{i}30"; }
        slips.Add(o);
    }
    s.Modules.WriteSheets("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["PhieuXuat"] = new() { new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + new System.Text.Json.Nodes.JsonObject { ["slips"] = slips, ["seq"] = 130 }.ToJsonString() } } });
    var heads = new System.Text.Json.Nodes.JsonArray(); var items = new System.Text.Json.Nodes.JsonArray();
    for (var i = 0; i < 5; i++)
    {
        heads.Add(new System.Text.Json.Nodes.JsonObject { ["id"] = (19 + i).ToString(), ["maPhieu"] = $"PX00{19 + i}", ["ngayTao"] = t0.AddDays(-i).AddHours(9).ToString("yyyy-MM-dd'T'HH:mm:ss"), ["nguon"] = i == 1 ? "Điện thoại" : "PC", ["nguoiTao"] = "Thắng", ["ghiChu"] = i == 0 ? "Xuất cho khách Bình Dương" : "" });
        for (var k = 0; k < 2 + i; k++)
            items.Add(new System.Text.Json.Nodes.JsonObject { ["phieuId"] = (19 + i).ToString(), ["maHang"] = $"G{k + 1}0{i}", ["tenHang"] = tens[k % 4] + " (gửi)", ["phieuNhap"] = $"PN{i}{k}", ["soLo"] = $"L{k}", ["size"] = "21/25", ["soKien"] = 100, ["soLuongXuat"] = 5 + k, ["trongLuongTru"] = (5 + k) * 10.8 });
    }
    s.Modules.WriteSheets("ton-kho-gui", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["PhieuXuat"] = heads, ["PhieuXuatItems"] = items });
}

// Dữ liệu mẫu In chứng từ kho (đúng định dạng app cũ lưu trong database "in-chung-tu-kho")
{
    var arr = new System.Text.Json.Nodes.JsonArray();
    string[] ten = { "Tôm sú, IQF, EU, Culinar, 10%, 31/40 (9 kg x 1 gói)", "Tôm thẻ PD, Semi, 21/25 (1.8 kg x 6 gói)", "Mực ống cắt khoanh, 2L30 (0.140 kg x 1 gói)", "Cá basa fillet, 5-7 oz (4.5 kg x 1 gói)" };
    for (var i = 0; i < 14; i++)
    {
        var d = DateTime.Today.AddDays(-(i / 5));
        arr.Add(new System.Text.Json.Nodes.JsonObject
        {
            ["maHang"] = $"TPC-VRHLBTNXECR00314{i % 4}IME1", ["tenHang"] = i % 5 == 3 ? ten[i % 4][..Math.Min(40, ten[i % 4].Length)] : ten[i % 4], ["size"] = "", ["soLuong"] = 5 + i * 2,
            ["ngayChungTu"] = d.ToString("dd/MM/yyyy"), ["ngayChungTuSort"] = new DateTimeOffset(d).ToUnixTimeMilliseconds(), ["trongLuong"] = new[] { 9, 10.8, 0.84, 4.5 }[i % 4],
            ["net"] = Math.Round((5 + i * 2) * new[] { 9, 10.8, 0.84, 4.5 }[i % 4], 2), ["tach"] = i == 6 ? 1 : "", ["goiY"] = i is 6 or 7 ? "markfood" : "",
        });
    }
    s.Modules.WriteSheets("in-chung-tu-kho", new Dictionary<string, System.Text.Json.Nodes.JsonArray?>
    {
        ["DuLieu_TBB"] = arr,
        ["TTB"] = new() { new System.Text.Json.Nodes.JsonObject { ["pxNhan"] = "Lê Văn Hùng", ["thuKhoXuat"] = "Trần Thị Bình", ["keToan"] = "Phạm Thu Hà", ["quanLyKho"] = "Nguyễn Văn An", ["giamDoc"] = "Võ Minh Tâm" } },
        ["CT_Meta"] = new() { new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + new System.Text.Json.Nodes.JsonObject { ["v"] = 1, ["mod"] = "tbb", ["files"] = new System.Text.Json.Nodes.JsonObject { ["tbb"] = "XUAT-KHO-T11.xlsx" }, ["form"] = new System.Text.Json.Nodes.JsonObject { ["fSoPhieu"] = "TBB-1123", ["fNgayLap"] = DateTime.Today.ToString("yyyy-MM-dd"), ["fLoaiChungTu"] = "Xuất Thay Thùng", ["fKho"] = "Kho Lạnh - An An", ["fMaBieuMau"] = "BM02/QT23", ["fSoBanMoiNgay"] = "2" } }.ToJsonString() } },
    });
}

// Phiếu xuất kho mẫu (đúng định dạng app cũ: database "phieu-nhap-xuat", sheet PNX_Phieu)
{
    var mk = new KhoLanh.Core.PhieuKho.Phieu { Id = "pxdemo1", Ngay = DateTime.Today.AddDays(-1).ToString("yyyy-MM-dd"), SoPhieu = $"03.{DateTime.Today:MM} XKAA 02", Lsx = "26.09.057", Khach = "WISMETTAC", HopDong = "WM-2611", O40 = "XK199", XuatLuc = "" };
    mk.Xe.TaiXe = "Nguyễn Văn Hùng"; mk.Xe.Sdt = "0903 456 789"; mk.Xe.SoXe = "51C-123.45"; mk.Xe.Cont = "MSKU1234567"; mk.Xe.Seal = "SL-889900"; mk.Xe.Booking = "BK2611";
    mk.Mh = new()
    {
        new KhoLanh.Core.PhieuKho.MatHang { Ten = "Tôm TCT cooked PDTO", Ma = "VRHLBTNXECR003140IME1", Lo = "L2611", Lsx = "26.09.057", DongList = new()
        {
            new() { Date = "10.11.2026", Size = "31/40", Packing = "1.0 kg x 5 x 2", Kien = "120", Mks = "40" }, new() { Date = "10.11.2026", Size = "41/50", Packing = "1.0 kg x 5 x 2", Kien = "80" },
            new() { Date = "11.11.2026", Size = "31/40", Packing = "1.0 kg x 5 x 2", Kien = "60" },
        } },
        new KhoLanh.Core.PhieuKho.MatHang { Ten = "Tôm sú tẩm bột", Ma = "PBTO0001ECR0031403IM", DongList = new() { new() { Date = "12.11.2026", Size = "U10", Packing = "24 oz x 12", Kien = "25" } } },
    };
    var other = KhoLanh.Core.PhieuKho.PhieuKhoCore.Clone(mk); other.Id = "pxdemo0"; other.SoPhieu = $"02.{DateTime.Today:MM} XKTP 01"; other.Ngay = DateTime.Today.AddDays(-5).ToString("yyyy-MM-dd"); other.Lsx = "26.08.071"; other.Khach = "SYSCO"; other.XuatLuc = "2026-11-18T01:00:00.000Z";
    mk.CapNhat = "2026-11-22T01:00:00.000Z"; other.CapNhat = "2026-11-18T01:00:00.000Z";
    var rowsPk = new System.Text.Json.Nodes.JsonArray();
    var olds = Enumerable.Range(1, 3).Select(k =>   // 1.82: thêm phiếu các tháng trước để thấy danh sách nhóm theo tháng
    {
        var o = KhoLanh.Core.PhieuKho.PhieuKhoCore.Clone(other); var d = DateTime.Today.AddMonths(-k).AddDays(-k);
        o.Id = "pxdemo-old" + k; o.Ngay = d.ToString("yyyy-MM-dd"); o.SoPhieu = $"{10 + k:00}.{d:MM} XKAA {20 + k}"; o.Khach = new[] { "UMIOS FOOD UK", "PACIFIC AMERICAN", "TOYO REIZO" }[k - 1]; o.Lsx = $"26.{d:MM}.0{40 + k}";
        return o;
    }).ToArray();
    foreach (var q in new[] { mk, other }.Concat(olds))
        rowsPk.Add(new System.Text.Json.Nodes.JsonObject { ["id"] = q.Id, ["loai"] = q.Loai, ["ngay"] = q.Ngay, ["soPhieu"] = q.SoPhieu, ["lsx"] = q.Lsx, ["khach"] = q.Khach, ["capNhat"] = q.CapNhat, ["data"] = "__JSON__" + KhoLanh.Core.PhieuKho.PhieuKhoCore.ToJson(q) });
    s.Modules.WriteSheets("phieu-nhap-xuat", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["PNX_Phieu"] = rowsPk });
}

// Kết quả kháng sinh + Cargo mẫu (Thuận Phước)
{
    var ksRows = new System.Text.Json.Nodes.JsonArray();
    void Ks(string date, string b, string ky, string dat) => ksRows.Add(new System.Text.Json.Nodes.JsonObject { ["key"] = $"s:batch:{date}:{b}:x{b}", ["value"] = new System.Text.Json.Nodes.JsonObject { ["date"] = date, ["batch"] = b, ["kyhieu"] = ky, ["dat"] = dat, ["savedAt"] = "2026-11-20T01:00:00.000Z", ["inputs"] = new System.Text.Json.Nodes.JsonObject() }.ToJsonString() });
    var nl = DateTime.Today.AddDays(-6).ToString("yyyy-MM-dd");
    Ks(nl, "16", "03.N-EU-H", "ĐẠT NHẬT, EU, HQ"); Ks(nl, "17", "07.N-AS1-H", "ĐẠT NHẬT, ASC-B, HQ");
    s.Modules.WriteSheets("ket-qua-khang-sinh", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["KhangSinh"] = ksRows });
    var cg = new KhoLanh.Core.PhieuKho.CargoRec { Id = "cgdemo1", Ngay = DateTime.Today.ToString("yyyy-MM-dd"), SoPhieu = $"05.{DateTime.Today:MM} XTP 46", Kho = "An An + Long An", NguoiNhan = "Nguyễn Văn Hùng ( 0903456789 )", ContXe = "51C-123.45 / MSKU1234567", Seal = "SL-889900" };
    var nlTxt = DateTime.Today.AddDays(-6).ToString("dd.MM.yy");
    cg.Blocks = new()
    {
        new KhoLanh.Core.PhieuKho.CargoBlock { Id = "b1", Loai = "ks", Ten = "HLSO", Lines = new()
        {
            new() { Loai = "BTP", Sn = "0040-6", Lo = nlTxt + " L16", Dai = new() { ["1"] = "62", ["2"] = "62", ["3"] = "30" } },
            new() { Loai = "BTP", Sn = "0030-6", Lo = nlTxt + " L17", Dai = new() { ["3"] = "32", ["4"] = "54" } },
            new() { Loai = "BTP", Sn = "0050-6", Lo = nlTxt + " L9", Dai = new() { ["5"] = "20" } },
        } },
        new KhoLanh.Core.PhieuKho.CargoBlock { Id = "b2", Loai = "khac", Ten = "TÔM VỤN", Lines = new() { new() { Size = "VỤN", Pack = "10.0 kg x 1", Dai = new() { ["5"] = "40" } } } },
    };
    cg.CapNhat = "2026-11-22T01:00:00.000Z";
    s.Modules.WriteSheets("phieu-nhap-xuat", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["PNX_Cargo"] = new() { new System.Text.Json.Nodes.JsonObject { ["id"] = cg.Id, ["ngay"] = cg.Ngay, ["soPhieu"] = cg.SoPhieu, ["kho"] = cg.Kho, ["kien"] = 300, ["capNhat"] = cg.CapNhat, ["data"] = "__JSON__" + KhoLanh.Core.PhieuKho.CargoCore.ToJson(cg) } } });
}

var main = new MainWindow { Width = 1440, Height = 880, WindowState = WindowState.Normal };
main.Show();
Snap(main, "03-man-hinh-chinh");
var small = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal };
small.Show();
Snap(small, "03c-man-hinh-1366");
{
    // menu ngang: mở nhóm "Tồn kho" (popup vẽ riêng rồi ghép vào ảnh cửa sổ)
    var gb = small.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("navtab") && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Tồn kho"));
    gb.Flyout!.ShowAt(gb); for (var i = 0; i < 10; i++) Pump();
    SnapFlyout(small, gb, "03d-menu-tha-xuong");
    gb.Flyout.Hide(); Pump();
}
small.Close();
// Rà nghiệp vụ (26/11): SHOTS_ONLY=audit — mọi mục menu × mọi tab (mọi cấp) ở 1366×768: ảnh + danh sách nút
// (nút trùng chữ cùng màn hình, nút bị cắt chữ, nút tràn ngoài cửa sổ) → audit.txt trong thư mục ảnh.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "audit")
{
    var aw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; aw.Show();
    var rep = new System.Text.StringBuilder();
    var keys = new[] { "lx", "m6", "m13", "m1", "m2", "m7", "m3sk", "m1vtb", "m8", "m4", "m5", "m9", "m7ck", "m3", "m3dm", "m10", "m24cc", "m25gc", "m12", "m11", "m14", "m15", "ghichu", "julian", "m19", "m21", "m22", "users", "ketnoi", "dongbo", "capnhat", "audit", "trangmau", "troly" };
    if (Environment.GetEnvironmentVariable("SMALL_KEYS") is { Length: > 0 } ak) keys = ak.Split(',');
    var seen = new HashSet<TabControl>();
    void Wait(int n) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    void Report(string name)
    {
        Snap(aw, name); CheckUnderNav(aw, name);
        var btns = aw.PageHost.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0).ToList();
        var labels = btns.Select(b => (b, t: (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? (b.Content as string) ?? "").Trim())).Where(x => x.t.Length > 0).ToList();
        rep.AppendLine($"== {name}: " + string.Join(" | ", labels.Select(x => x.t)));
        foreach (var g in labels.GroupBy(x => x.t).Where(g => g.Count() > 1 && g.Key.Length > 1))
            rep.AppendLine($"   [TRÙNG] '{g.Key}' x{g.Count()}");
        foreach (var (b, t) in labels)
        {
            var pt = b.TranslatePoint(new Point(0, 0), aw);
            if (pt is { } p0 && p0.X + b.Bounds.Width > aw.Bounds.Width + 1 && b.GetVisualAncestors().OfType<ScrollViewer>().All(sv => sv.Bounds.Width >= aw.Bounds.Width)) rep.AppendLine($"   [TRÀN] '{t}' x={p0.X:0} w={b.Bounds.Width:0}");
            if (b.Content is Control cc && cc.DesiredSize.Width > b.Bounds.Width + 2) rep.AppendLine($"   [CẮT] '{t}' cần {cc.DesiredSize.Width:0} có {b.Bounds.Width:0}");
        }
    }
    void Walk(string name, int depth)
    {
        Report(name);
        if (depth > 3) return;
        var tcs = aw.PageHost.GetVisualDescendants().OfType<TabControl>().Where(x => x.IsEffectivelyVisible && !seen.Contains(x)).ToList();
        if (tcs.Count == 0) return;
        var tc = tcs[0]; seen.Add(tc);
        var start = tc.SelectedIndex;
        for (var t = 0; t < tc.ItemCount; t++)
        {
            if (t == start) { Walk($"{name}.{t}", depth + 1); continue; }
            try { tc.SelectedIndex = t; Wait(20); Walk($"{name}.{t}", depth + 1); }
            catch (Exception e) { rep.AppendLine($"   [LỖI] {name}.{t}: {e.GetType().Name}: {e.Message}"); Console.WriteLine($"  [{name}.{t}] lỗi: {e}"); }
        }
        try { tc.SelectedIndex = start; Wait(5); } catch { }
    }
    foreach (var k in keys)
    {
        try { seen.Clear(); aw.Navigate(k); Wait(40); Walk("a-" + k, 0); }
        catch (Exception e) { rep.AppendLine($"   [LỖI] {k}: {e.GetType().Name}: {e.Message}"); Console.WriteLine($"  [{k}] lỗi: {e}"); }
    }
    File.WriteAllText(Path.Combine(outDir, "audit.txt"), rep.ToString());
    aw.Close(); s.Lan.Dispose(); Console.WriteLine("Xong (audit): " + outDir);
    return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "small")
{
    // rà màn hình nhỏ: mỗi module × mỗi tab cấp 1 (và tab cấp 2 trong tab đang mở)
    var sw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; sw.Show();
    var minBad = 0;
    var keys = new[] { "lx", "m6", "m13", "m1", "m2", "m7", "m3sk", "m1vtb", "m8", "m4", "m5", "m9", "m7ck", "m3", "m3dm", "m10", "m12", "m11", "m14", "m15", "m21", "m22" };
    if (Environment.GetEnvironmentVariable("SMALL_KEYS") is { Length: > 0 } sk) keys = sk.Split(',');
    foreach (var k in keys)
    {
        try
        {
            sw.Navigate(k); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
            var tc = sw.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
            var n = tc?.ItemCount ?? 1;
            for (var t = 0; t < n; t++)
            {
                if (tc is not null) { tc.SelectedIndex = t; for (var i = 0; i < 25; i++) { Thread.Sleep(30); Pump(); } }
                CheckUnderNav(sw, $"s-{k}-{t}"); Snap(sw, $"s-{k}-{t}"); CheckMinRows($"s-{k}-{t}");
                var inner = sw.PageHost.GetVisualDescendants().OfType<TabControl>().Where(x => x != tc && x.IsEffectivelyVisible).FirstOrDefault();
                if (inner is not null)
                    for (var u = 1; u < inner.ItemCount; u++) { inner.SelectedIndex = u; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } CheckUnderNav(sw, $"s-{k}-{t}-{u}"); Snap(sw, $"s-{k}-{t}-{u}"); CheckMinRows($"s-{k}-{t}-{u}"); }
            }
        }
        catch (Exception e) { Console.WriteLine($"  [{k}] lỗi: {e.Message}"); }
    }
    sw.Close(); s.Lan.Dispose(); Console.WriteLine("Xong (small): " + outDir);
    Console.WriteLine(minBad == 0 ? "[MIN8] OK: mọi bảng đang hiện đủ chiều cao tối thiểu" : $"[MIN8] {minBad} bảng thấp hơn tối thiểu");
    if (navBad.Count > 0) Console.WriteLine("HỎNG: nội dung trang chui lên thanh menu: " + string.Join(", ", navBad));
    if (minBad > 0 || navBad.Count > 0) Environment.ExitCode = 1;
    return;

    // 1.83: mọi bảng đang hiện phải cao ≥ chiều cao tối thiểu (8 dòng, bảng chỉ đọc ít dòng thì đủ dòng của nó)
    void CheckMinRows(string name)
    {
        foreach (var g in sw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible && x.Bounds.Width > 0))
        {
            var need = g.MinHeightFor(g.MinRowsEffective);
            var c = Avalonia.Layout.LayoutInformation.GetPreviousMeasureConstraint(g);
            var got = c is { } cs && !double.IsInfinity(cs.Height) ? Math.Min(g.Bounds.Height, cs.Height) : g.Bounds.Height;
            if (Environment.GetEnvironmentVariable("MIN8_DEBUG") == "1") Console.WriteLine($"  [dbg] {name}: min {g.MinHeight:0} bounds {g.Bounds.Height:0} constraint {c} deficit {sw.GetVisualDescendants().OfType<KhoLanh.App.Controls.FillScroll>().First().Deficit():0}");
            if (Environment.GetEnvironmentVariable("MIN8_DEBUG") == "1")
                for (Avalonia.Visual? a = g; a is not null && a is not KhoLanh.App.Controls.FillScroll; a = a.GetVisualParent())
                    if (a is Avalonia.Layout.Layoutable l) Console.WriteLine($"     {a.GetType().Name} y={a.TranslatePoint(new Point(0,0), sw)?.Y:0} h={a.Bounds.Height:0} des={l.DesiredSize.Height:0} min={l.MinHeight:0} hgt={l.Height} mc={Avalonia.Layout.LayoutInformation.GetPreviousMeasureConstraint(l)?.Height:0}");
            if (got + 1 < need) { minBad++; Console.WriteLine($"  [MIN8] {name}: bảng được chia {got:0} < {need:0} ({g.MinRowsEffective} dòng)"); }
        }
    }
}
// Lưu trữ cá nhân (1.60): SHOTS_ONLY=lt
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "lt")
{
    void WaitLt(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var lt = s.LuuTru.Store;
    var tmpDir = Path.Combine(Path.GetTempPath(), "kl-lt-demo"); Directory.CreateDirectory(tmpDir);
    var ngHd = lt.AddNgan("Hợp đồng & báo giá"); var ngSl = lt.AddNgan("Số liệu kho"); var ngCn = lt.AddNgan("Cá nhân");
    lt.AddNote(ngSl.Id, "Tồn cuối tháng 10 — đối chiếu kế toán", "HLSO 31/40: 1.240 kiện\nPD 41/50: 860 kiện\nChênh lệch: 12 kiện (đã báo kế toán 02/11)", new[] { "tồn kho", "tháng 10" });
    lt.AddNote(ngSl.Id, "Nhiệt độ kho mát tuần 47", "Kho 1: -18,5 °C · Kho 2: -19,2 °C · Kho 3: -20,1 °C\nĐã kiểm máy nén kho 2.", new[] { "nhiệt độ" });
    var pin = lt.AddNote(LtStoreDefault(), "Số tài khoản nhận tiền cước xe", "Vietcombank 0071 000 123 456 — CN Cần Thơ", new[] { "quan trọng" });
    lt.Edit(pin.Id, new KhoLanh.Core.LuuTru.LtStore.Patch(Pinned: true));
    lt.AddNote(ngHd.Id, "Bảng giá cước lạnh 2026", "Bảng giá mới: https://example.com/bang-gia-cuoc-lanh-2026", new[] { "báo giá" });
    var img = Path.Combine(tmpDir, "anh-pallet-kho-2.png");
    using (var bmp = new SkiaSharp.SKBitmap(640, 420))
    {
        using var cnv = new SkiaSharp.SKCanvas(bmp); cnv.Clear(new SkiaSharp.SKColor(214, 226, 238));
        using var p1 = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(31, 111, 214) }; using var p2 = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(150, 110, 70) };
        for (var i = 0; i < 4; i++) { cnv.DrawRect(40 + i * 150, 120, 120, 200, p1); cnv.DrawRect(30 + i * 150, 320, 140, 22, p2); }
        using var im = SkiaSharp.SKImage.FromBitmap(bmp); using var d = im.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90); File.WriteAllBytes(img, d.ToArray());
    }
    var pdf = Path.Combine(tmpDir, "Hop dong thue kho 2026.pdf"); File.WriteAllBytes(pdf, new byte[183_000]);
    var xls = Path.Combine(tmpDir, "Bao gia cuoc thang 11.xlsx"); File.WriteAllBytes(xls, new byte[42_000]);
    lt.AddFile(ngHd.Id, pdf); lt.AddFile(ngHd.Id, xls);
    var imgRec = lt.AddFile(ngSl.Id, img, "Pallet kho 2 sau khi xếp lại");
    lt.AddNote(ngCn.Id, "Việc cần nhớ", "- Gia hạn bảo hiểm xe nâng trước 30/11\n- Hẹn thợ kiểm tra cửa kho 3", new[] { "việc" });
    var cfg = s.LuuTru.Config; cfg.Email = "kholanh.anan@gmail.com"; cfg.Refresh = KhoLanh.Core.Services.Secret.Protect("demo"); cfg.LastOk = DateTime.Now.AddMinutes(-25);
    cfg.LastSeq = lt.D.Seq - 2;
    cfg.AddRun(DateTime.Now.AddDays(-1).AddHours(-3), true, "Google", "Đăng nhập kholanh.anan@gmail.com");
    cfg.AddRun(DateTime.Now.AddDays(-1).AddHours(-3), true, "Sao lưu", "Sao lưu: tải lên 3 tệp (225 KB)");
    cfg.AddRun(DateTime.Now.AddMinutes(-25), true, "Sao lưu", "Tự sao lưu: danh sách mục");
    s.LuuTru.SaveConfig(cfg);
    s.LuuTru.ClientOverride = new("123-demo.apps.googleusercontent.com", "demo");
    main.Navigate("m19"); WaitLt(800); Snap(main, "60-luu-tru-kho");
    var ltv = main.PageHost.GetVisualDescendants().OfType<LuuTruView>().First();
    var g = ltv.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    var rows = lt.Query();
    g.Select(rows.FindIndex(r => r.Id == imgRec.Id), 2); WaitLt(500); Snap(main, "60b-luu-tru-anh");
    var tcl = ltv.GetVisualDescendants().OfType<TabControl>().First();
    tcl.SelectedIndex = 1; WaitLt(600); Snap(main, "60c-luu-tru-sao-luu");
    s.Lan.Dispose(); Console.WriteLine("Xong (lt): " + outDir); return;
}
static string LtStoreDefault() => KhoLanh.Core.LuuTru.LtStore.DefaultNgan;
// Kiểm tra lỗi "ComboBox already has a visual parent WrapPanel" (Trợ lý 24/11): Tồn kho An An › bảng lọc — vẽ lại khung điều kiện
// nhiều lần (đổi bảng lọc + gọi lại RenderPl) phải không ném lỗi. SHOTS_ONLY=an-loc; thoát mã 1 nếu lỗi.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "an-loc")
{
    main.Navigate("m1"); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
    var anv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.AnAnView>().First();
    var plMod = (ComboBox)typeof(KhoLanh.App.Views.AnAnView).GetField("_plMod", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(anv)!;
    try
    {
        anv.RenderPl(); anv.RenderPl();
        var n = plMod.ItemCount;
        for (var k = 0; k < Math.Max(2, n) * 2; k++) { plMod.SelectedIndex = k % Math.Max(1, n); Pump(); anv.RenderPl(); }
        Console.WriteLine($"[AN-LOC] đạt: vẽ lại {Math.Max(2, n) * 2 + 2} lần");
        Snap(main, "an-loc");
    }
    catch (Exception ex) { Console.WriteLine("[AN-LOC] LỖI: " + ex.GetType().Name + ": " + ex.Message); s.Lan.Dispose(); Environment.Exit(1); }
    s.Lan.Dispose(); Console.WriteLine("Xong (an-loc): " + outDir); return;
}
// 1.69: chuột phải ở bảng có lọc báo "Specified cast is not valid" (menu tìm vạch ngăn theo vị trí). SHOTS_ONLY=menu-phai: mở menu chuột phải
// ở mọi bảng của Tồn kho gửi + Tồn kho An An (mọi tab); thoát mã 1 nếu lỗi.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "menu-phai")
{
    var n = 0;
    try { s.AnAn.AssignGroup(new[] { "IQF" }, KhoLanh.Core.TonKho.AnAnData.HlsoColumns[0]); } catch (Exception ex) { Console.WriteLine("[MENU-PHAI] gộp thử: " + ex.Message); }
    foreach (var key in new[] { "m2", "m1" })
    {
        main.Navigate(key); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
        var tabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        for (var t = 0; t < tabs.ItemCount; t++)
        {
            tabs.SelectedIndex = t; for (var i = 0; i < 15; i++) { Thread.Sleep(20); Pump(); }
            foreach (var sub in main.PageHost.GetVisualDescendants().OfType<TabControl>().Where(x => x != tabs && x.IsEffectivelyVisible).ToList())
                for (var u = 0; u < sub.ItemCount; u++)
                {
                    sub.SelectedIndex = u; for (var i = 0; i < 10; i++) { Thread.Sleep(20); Pump(); }
                    if (u == 0 && (tabs.Items[t] as TabItem)?.Header?.ToString() is { } th && th.Contains("Đặc", StringComparison.OrdinalIgnoreCase))
                        Snap(main, $"dac-tinh-khoa-{key}");   // 1.69: đặc tính đã gộp hiện mờ (khóa)
                    foreach (var g in main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).ToList())
                    {
                        var surf = g.GetVisualDescendants().OfType<Control>().FirstOrDefault(c => c.ContextMenu is not null);
                        if (surf?.ContextMenu is not { } cm) continue;
                        try
                        {
                            var op = false; cm.Opened += (_, _) => op = true;
                            surf.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs());   // như bấm chuột phải
                            Pump(); if (!op) cm.Open(surf); Pump(); cm.Close(); Pump(); n++;
                        }
                        catch (Exception ex) { Console.WriteLine($"[MENU-PHAI] LỖI ({key} tab {t}.{u}): {ex.GetType().Name}: {ex.Message}"); s.Lan.Dispose(); Environment.Exit(1); }
                    }
                }
        }
    }
    Console.WriteLine($"[MENU-PHAI] đạt: mở menu chuột phải {n} lần không lỗi");
    s.Lan.Dispose(); Console.WriteLine("Xong (menu-phai): " + outDir); return;
}
// 1.69: tab Báo Cáo (tab 2) của Tồn kho An An (Tổng Tồn + Tồn Kho Gửi + Đối Soát chung 1 tab, cảnh báo lệch) và Tồn kho gửi
// (Báo Cáo tab 2, Đối Soát có cảnh báo). SHOTS_ONLY=bc
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "bc")
{
    void W(int n) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    {   // Tồn kho gửi: 7 dòng mẫu (CKQ / ASCN chưa gộp đặc tính → cảnh báo)
        var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ton-kho-gui-bc 23.11.xlsx");
        using (var wbk = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wbk.AddWorksheet("Sheet1"); ws.Cell(1, 1).Value = "BÁO CÁO TỒN KHO GỬI";
            var hh = new[] { "Mã hàng", "Tên hàng", "Số lô", "Size", "Quy cách", "Ngày nhập kho", "Phiếu nhập", "Số kiện", "Trọng lượng", "Số kiện", "Trọng lượng" };
            for (var c = 0; c < hh.Length; c++) ws.Cell(2, c + 1).Value = hh[c];
            var gdata = new (string, string, string, string, double, double)[]
            {
                ("VRHLBTNXECR003140IME1", "TÔM TCT BTP50, BLOCK, 1.8Kg x 6, 0083", "L1", "BTP50", 10, 108), ("VRHLBTNXECR003141IME1", "TÔM TCT BTP35, IQF, 9Kg x 1, CKQ", "04.04.26 L12 NÂU", "BTP35", 5, 45),
                ("VRHLBTNXECR003142IME1", "TÔM ECU 41/50, BLOCK, 1.8Kg x 7, ASCN", "ECUADOR-01", "ECU41/50", 8, 100.8), ("VRHLBTNXECR003144IME1", "NL 105, BLOCK, 10kg x 1, 0083", "L5", "NL 105", 4, 40),
            };
            var rr = 3; foreach (var x in gdata) { ws.Cell(rr, 1).Value = x.Item1; ws.Cell(rr, 2).Value = x.Item2; ws.Cell(rr, 3).Value = x.Item3; ws.Cell(rr, 4).Value = x.Item4; ws.Cell(rr, 5).Value = "1.8Kg x 6"; ws.Cell(rr, 6).Value = new DateTime(2026, 11, 5); ws.Cell(rr, 7).Value = "PN" + rr; ws.Cell(rr, 8).Value = 99; ws.Cell(rr, 9).Value = 99; ws.Cell(rr, 10).Value = x.Item5; ws.Cell(rr, 11).Value = x.Item6; rr++; }
            wbk.SaveAs(fp);
        }
        s.Gui.Commit(s.Gui.Preview(fp));
        s.Gui.SaveManual(new[] { ("Tôm EU Nhật", "83.EU-H-M") }); s.Gui.MergeGroup(new[] { "83.EU-H-M" }, "EU");
    }
    {   // Tồn kho An An: 12 dòng Thành phẩm + 2 dòng không thuộc bảng nào (→ lệch Load Data); chưa nhập Bột + Sốt + Bếp
        var hs = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng", "Size" };
        var rowsA = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, 14).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
        { ["c0"] = i < 12 ? "Thành phẩm" : "", ["c1"] = i < 12 ? $"VRHLBTNXECR00{3140 + i}IME1" : $"ZZ-LA-{i}", ["c2"] = $"Tôm thẻ HLSO 31/40 mẫu {i}", ["c3"] = "IQF", ["c4"] = "HD-2611", ["c5"] = "Thùng", ["c6"] = (40 + i).ToString(), ["c7"] = "10", ["c8"] = "31/40" }).ToArray());
        var mt = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(hs.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["fileName"] = "TON KHO AN AN 23.11.xlsx", ["dataDate"] = DateTime.Today.ToString("yyyy-MM-dd") };
        s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["LoadData"] = rowsA, ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + mt.ToJsonString() }) });
    }
    foreach (var (win, tag) in new[] { (main, ""), (new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }, "-1366") })
    {
        if (win != main) win.Show();
        win.Navigate("audit"); win.Navigate("m1"); W(50);
        var at = win.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
        Console.WriteLine($"[BC] An An tab 2 = {(at.Items[1] as TabItem)?.Header} · tab 3 = {(at.Items[2] as TabItem)?.Header}");
        at.SelectedIndex = 1; W(30); Snap(win, "40b-an-an-bao-cao-doi-soat" + tag);
        Console.WriteLine($"[BC{tag}] nút hiện: " + string.Join(" | ", win.PageHost.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0).Select(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Where(t => t.Contains("Xuất") || t.Contains("Thêm"))));
        win.Navigate("m2"); W(50);
        var gt = win.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
        Console.WriteLine($"[BC] Gửi tab 2 = {(gt.Items[1] as TabItem)?.Header} · tab 7 = {(gt.Items[6] as TabItem)?.Header}");
        gt.SelectedIndex = 1; W(30); Snap(win, "41b-gui-bao-cao" + tag);
        Console.WriteLine($"[BC{tag}] Gửi nút hiện: " + string.Join(" | ", win.PageHost.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible && b.Bounds.Width > 0).Select(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Where(t => t.Contains("Xuất") || t.Contains("Thêm"))));
        gt.SelectedIndex = 5; W(30); Snap(win, "41c-gui-doi-soat" + tag);
        if (win != main) win.Close();
    }
    var bd = KhoLanh.Core.TonKho.BaoCaoTongTon.CanhBaoXuat(s.AnAn.D);
    Console.WriteLine($"[BC] cảnh báo xuất Excel: {bd.Count} · " + string.Join(" | ", bd));
    s.Lan.Dispose(); Console.WriteLine("Xong (bc): " + outDir); return;
}
// 1.72 (A3): đo thời gian mở module — lần đầu (dựng mới) và lần mở lại (giữ màn hình), không đổi dữ liệu giữa 2 lần
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "perf")
{
    KhoLanh.App.MainWindow.CacheEnabled = true; main.ClearPageCache();
    var keysP = new[] { "lx", "m1", "m2", "m7", "m8", "m6", "m3sk", "m13", "m9", "m3dm", "m4" };
    var firstMs = new Dictionary<string, double>();
    foreach (var k in keysP) { var sw = System.Diagnostics.Stopwatch.StartNew(); main.Navigate(k); Pump(); firstMs[k] = sw.Elapsed.TotalMilliseconds; for (var i = 0; i < 10; i++) { Thread.Sleep(20); Pump(); } }
    foreach (var k in keysP)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); main.Navigate(k); Pump(); var again = sw.Elapsed.TotalMilliseconds;
        Console.WriteLine($"[PERF] {k,-6} mở lần đầu {firstMs[k],7:0} ms · mở lại {again,6:0} ms");
        for (var i = 0; i < 5; i++) { Thread.Sleep(20); Pump(); }
    }
    // 1.136: sửa database KHÁC → quay lại Tồn kho An An vẫn giữ màn hình cũ (không dựng lại / không đọc lại); sửa chính database của nó → dựng lại
    {
        main.Navigate("m1"); Pump(); var pg = main.PageHost.Content; main.Navigate("lx"); Pump();
        s.Modules.WriteSheets("thu-hieu-nang", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["A"] = new() { new System.Text.Json.Nodes.JsonObject { ["x"] = 1 } } });
        var sw = System.Diagnostics.Stopwatch.StartNew(); main.Navigate("m1"); Pump(); var t1 = sw.Elapsed.TotalMilliseconds;
        var keep = ReferenceEquals(pg, main.PageHost.Content);
        main.Navigate("lx"); Pump();
        s.Modules.WriteSheets("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["ThuHieuNang"] = new() });
        main.Navigate("m1"); Pump(); var rebuilt = !ReferenceEquals(pg, main.PageHost.Content);
        Console.WriteLine($"[PERF-GIU] sửa db khác → giữ trang: {keep} ({t1:0} ms) · sửa db của trang → dựng lại: {rebuilt}");
        if (!keep || !rebuilt) { Console.WriteLine("[PERF-GIU] SAI"); Environment.ExitCode = 1; }
    }
    long busyAt = 0;
    if (Environment.GetEnvironmentVariable("PERF_STACK") == "1")
        new Thread(() =>
        {
            var pid = Environment.ProcessId; var done = 0L;
            while (true)
            {
                Thread.Sleep(100);
                var b = Interlocked.Read(ref busyAt);
                if (b == 0 || b == done || Environment.TickCount64 - b < 600) continue;
                done = b;
                var psi = new System.Diagnostics.ProcessStartInfo(Environment.GetEnvironmentVariable("HOME") + "/.dotnet/tools/dotnet-stack", $"report -p {pid}") { RedirectStandardOutput = true, RedirectStandardError = true };
                using var pr2 = System.Diagnostics.Process.Start(psi)!; var o = pr2.StandardOutput.ReadToEnd() + pr2.StandardError.ReadToEnd(); pr2.WaitForExit();
                File.WriteAllText(System.IO.Path.Combine(outDir, $"stack-{b}.txt"), o);
                Console.WriteLine("[PERF-STACK] đã ghi stack-" + b);
            }
        }) { IsBackground = true }.Start();
    void Jobs() { Interlocked.Exchange(ref busyAt, Environment.TickCount64); Dispatcher.UIThread.RunJobs(); Interlocked.Exchange(ref busyAt, 0); }
    if (Environment.GetEnvironmentVariable("PERF_M1") == "1")
        for (var r = 0; r < 8; r++)
        {
            main.Navigate("lx"); Pump();
            var gp = GC.GetTotalPauseDuration().TotalMilliseconds; var g2 = GC.CollectionCount(2);
            var sw = System.Diagnostics.Stopwatch.StartNew(); var v = new KhoLanh.App.Views.AnAnView(); var ctor = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); main.Show("m1", v); var show = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); Jobs(); var j1 = sw.Elapsed.TotalMilliseconds;
            sw.Restart(); for (var i = 0; i < 20; i++) { Thread.Sleep(25); Jobs(); } var j2 = sw.Elapsed.TotalMilliseconds - 500;
            Console.WriteLine($"[PERF-M1] dựng {ctor:0} ms · gắn {show:0} ms · việc chờ {j1:0} ms · sau đó {j2:0} ms · GC dừng {GC.GetTotalPauseDuration().TotalMilliseconds - gp:0} ms, GC2 +{GC.CollectionCount(2) - g2}");
        }
    // 1.136: dò lần đứng ~1,2 s (đồng hồ từ lúc mở + số lần GC thế hệ 2) — chạy thêm PERF_ROUNDS lượt mở lại
    var t0 = System.Diagnostics.Stopwatch.StartNew();
    var rounds = int.TryParse(Environment.GetEnvironmentVariable("PERF_ROUNDS"), out var pr) ? pr : 0;
    for (var r = 0; r < rounds; r++)
        foreach (var k in keysP)
        {
            var g2 = GC.CollectionCount(2); var sw = System.Diagnostics.Stopwatch.StartNew(); main.Navigate(k); Jobs(); var ms = sw.Elapsed.TotalMilliseconds;
            if (ms > 150) Console.WriteLine($"[PERF-DUNG] t={t0.Elapsed.TotalSeconds,5:0.0}s {k,-6} {ms,6:0} ms · GC2 +{GC.CollectionCount(2) - g2}");
            for (var i = 0; i < 10; i++) { Thread.Sleep(50); var sw2 = System.Diagnostics.Stopwatch.StartNew(); Jobs(); var j = sw2.Elapsed.TotalMilliseconds; if (j > 150) Console.WriteLine($"[PERF-DUNG] t={t0.Elapsed.TotalSeconds,5:0.0}s (việc chờ trên luồng giao diện) {j,6:0} ms sau {k}"); }
        }
    s.Lan.Dispose(); Console.WriteLine("Xong (perf)"); return;
}
// 1.388: SHOTS_ONLY=giu-trang — chuyển module rồi quay lại: dữ liệu trang đọc đã đổi (máy khác / chính trang vừa lưu) vẫn DÙNG LẠI trang
// (đọc lại tại chỗ) → giữ tab con, ô tìm; trang công cụ không đọc database giữ nguyên khi dữ liệu đổi. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "giu-trang")
{
    var ok = true;
    void Fail(string m) { ok = false; Console.WriteLine("[GIU-TRANG] HỎNG: " + m); }
    void J() { Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs(); }
    void Wait(int ms) { var t = System.Diagnostics.Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Thread.Sleep(20); J(); } }
    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "giutrang-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(tmp);
    var fp = System.IO.Path.Combine(tmp, "Ton theo vi tri 21.11.xlsx");
    using (var wbk = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wbk.AddWorksheet("Sheet1"); var hV = new[] { "Mã hàng", "Tên hàng", "Lô (Batch)", "Vị trí", "SL Tồn", "T.Lượng" };
        for (var c = 0; c < hV.Length; c++) ws.Cell(1, c + 1).Value = hV[c];
        for (var i = 0; i < 40; i++) { ws.Cell(i + 2, 1).Value = $"VRHLBTNXECR00{1000 + i}IME1"; ws.Cell(i + 2, 2).Value = "Tôm thẻ " + i; ws.Cell(i + 2, 3).Value = "01.05.26 L" + i; ws.Cell(i + 2, 4).Value = $"TG1.A.{i % 30 + 1:00}.1.1"; ws.Cell(i + 2, 5).Value = 5 + i; ws.Cell(i + 2, 6).Value = 10; }
        wbk.SaveAs(fp);
    }
    var vf = s.ViTri.ReadFile(fp); vf.Sha = "giu-1"; s.ViTri.Import(vf);
    KhoLanh.App.MainWindow.CacheEnabled = true;
    KhoLanh.App.MainWindow.DepWindow = TimeSpan.FromMilliseconds(500);
    main.ClearPageCache(); main.Navigate("lx"); Wait(500);
    foreach (var k in new[] { "m7", "m9", "m13" })
    {
        main.Navigate(k); Wait(1500);
        var page = main.PageHost.Content as Control;
        var tabs = page?.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t.ItemCount > 1);
        var tabIdx = tabs is null ? -1 : tabs.ItemCount - 1;
        if (tabs is not null) { tabs.SelectedIndex = tabIdx; Wait(600); }
        var box = page?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible && t.IsEnabled && !t.IsReadOnly && (t.PlaceholderText ?? "").Contains("Tìm", StringComparison.OrdinalIgnoreCase));   // ô tìm / lọc
        if (box is not null) { box.Text = "giu-tim-" + k; Wait(300); }
        main.Navigate("lx"); Wait(400);
        vf.Sha = "giu-" + k + DateTime.Now.Ticks; s.ViTri.Import(vf); Wait(300);
        main.Navigate(k); Wait(1500);
        var same = ReferenceEquals(main.PageHost.Content, page);
        Console.WriteLine($"[GIU-TRANG] {k}: cùng trang = {same} · dùng lại = {main.LastShowReused} · đọc lại tại chỗ = {main.LastShowReloaded} · tab {tabs?.SelectedIndex}/{tabIdx} · ô tìm «{box?.Text}»");
        if (!same) Fail($"{k}: quay lại bị dựng trang mới (mất thao tác đang làm)");
        if (tabs is not null && tabs.SelectedIndex != tabIdx) Fail($"{k}: mất tab con đang chọn");
        if (box is not null && box.Text != "giu-tim-" + k) Fail($"{k}: mất chữ đang gõ");
    }
    // 1.397 (người dùng): chọn vị trí xuất ở Tồn kho theo vị trí → sang Kiểm kê → quay lại: các vị trí đang chọn phải còn
    main.Navigate("m7"); Wait(1200);
    if (main.PageHost.Content is KhoLanh.App.Views.ViTriView vtv)
    {
        vtv.PickForTest(5); var before = vtv.DraftCount;
        main.Navigate("m9"); Wait(800);
        vf.Sha = "giu-pick" + DateTime.Now.Ticks; s.ViTri.Import(vf); Wait(300);   // dữ liệu vị trí đổi trong lúc ở Kiểm kê
        main.Navigate("m7"); Wait(1500);
        var after = (main.PageHost.Content as KhoLanh.App.Views.ViTriView)?.DraftCount ?? -1;
        Console.WriteLine($"[GIU-TRANG] m7 chọn vị trí: trước {before} · sau khi quay lại {after} · đọc lại tại chỗ = {main.LastShowReloaded}");
        if (before == 0 || after != before) Fail("m7: mất các vị trí đang chọn sau khi sang Kiểm kê rồi quay lại");
    }
    else Fail("m7: không mở được Tồn kho theo vị trí");
    // Trang công cụ không đọc database module: dữ liệu đổi vẫn giữ nguyên trang
    main.Navigate("m21"); Wait(1200);
    var tool = main.PageHost.Content;
    main.Navigate("lx"); Wait(300);
    vf.Sha = "giu-tool"; s.ViTri.Import(vf); Wait(300);
    main.Navigate("m21"); Wait(500);
    Console.WriteLine($"[GIU-TRANG] m21: cùng trang = {ReferenceEquals(main.PageHost.Content, tool)}");
    if (!ReferenceEquals(main.PageHost.Content, tool)) Fail("m21: trang công cụ bị dựng lại khi dữ liệu kho đổi");
    Console.WriteLine(ok ? "[GIU-TRANG] ĐẠT" : "[GIU-TRANG] HỎNG");
    if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.181: SHOTS_ONLY=napsan — nạp sẵn trang lúc rảnh: dữ liệu lớn (NAPSAN_ROWS, mặc định 8000) rồi so mở Tồn kho An An / Tồn theo vị trí
// lần đầu KHÔNG nạp sẵn với CÓ nạp sẵn (trang đã nạp phải được dùng lại, có dữ liệu, nhanh hơn); vòng nạp sẵn tự chọn trang hay mở;
// dữ liệu đổi sau khi nạp sẵn → dựng lại. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "napsan")
{
    var ok = true;
    void Fail(string m) { ok = false; Console.WriteLine("[NAPSAN] HỎNG: " + m); }
    var n = int.TryParse(Environment.GetEnvironmentVariable("NAPSAN_ROWS"), out var nn) ? nn : 8000;
    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "napsan-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(tmp);
    string Xl(string name, string[] head, int rows, Func<string, int, ClosedXML.Excel.XLCellValue> val)
    {
        var fp = System.IO.Path.Combine(tmp, name);
        using var wbk = new ClosedXML.Excel.XLWorkbook(); var ws = wbk.AddWorksheet("Sheet1");
        for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
        for (var i = 0; i < rows; i++) for (var c = 0; c < head.Length; c++) ws.Cell(i + 2, c + 1).Value = val(head[c], i);
        wbk.SaveAs(fp); return fp;
    }
    string MaOf(int i) => $"VRHLBTNXECR00{1000 + i % 9000}IME1";
    var hA = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Size", "Hợp đồng", "ĐVT", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng" };
    s.AnAn.Commit(s.AnAn.Preview(Xl("Ton kho An An 20.11.2026.xlsx", hA, n, (h, i) => h switch
    { "Mã hàng" => MaOf(i), "Tên hàng" => "Tôm thẻ mẫu " + i, "Đặc tính" => "IQF " + i % 40, "Size" => (30 + i % 40) + "/" + (40 + i % 40), "Hợp đồng" => "HD-" + i % 300, "ĐVT" => "Thùng", "Tồn cuối" => 20 + i % 90, "Tồn cuối (NET)" => (20 + i % 90) * 10, "Tình trạng" => "Thành phẩm", _ => 10 })));
    var hV = new[] { "Mã hàng", "Tên hàng", "Lô (Batch)", "Vị trí", "SL Tồn", "T.Lượng" };
    var vf = s.ViTri.ReadFile(Xl("Ton theo vi tri 21.11.xlsx", hV, n, (h, i) => h switch
    { "Mã hàng" => MaOf(i), "Tên hàng" => "Tôm thẻ mẫu " + i, "Lô (Batch)" => $"{i % 28 + 1:00}.05.26 L{i % 30}", "Vị trí" => $"TG{i % 4 + 1}.{(char)('A' + i % 6)}.{i / 40 % 30 + 1:00}.{i % 3 + 1}.{i % 2 + 1}", "SL Tồn" => 5 + i % 60, _ => 10 }));
    vf.Sha = "napsan"; s.ViTri.Import(vf);
    void J() { Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs(); }
    void Wait(int ms) { var t = System.Diagnostics.Stopwatch.StartNew(); while (t.ElapsedMilliseconds < ms) { Thread.Sleep(20); J(); } }
    int Rows() => main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(g => g.IsEffectivelyVisible).Select(g => g.Model.RowCount).DefaultIfEmpty(0).Max();
    // Đo thời gian luồng giao diện bận từ lúc bấm mở tới khi bảng có dữ liệu (≤ 15 giây) + 3 giây sau đó, trừ thời gian ngủ chờ.
    double Open(string k)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); double slept = 0;
        main.Navigate(k); J();
        for (var i = 0; i < 500 && k == "m1" && Rows() < n / 2; i++) { Thread.Sleep(30); slept += 30; J(); }
        for (var i = 0; i < 100; i++) { Thread.Sleep(30); slept += 30; J(); }   // + 3 giây: phần trang tự nạp nền rồi vẽ lên luồng giao diện
        return sw.Elapsed.TotalMilliseconds - slept;
    }
    KhoLanh.App.MainWindow.CacheEnabled = true;
    main.Navigate("lx"); Wait(300);
    foreach (var k in new[] { "m1", "m7" })
    {
        main.ClearPageCache(); main.Navigate("lx"); Wait(300);
        var cold = Open(k); var coldRows = Rows();
        main.Navigate("lx"); Wait(200); main.ClearPageCache(); Wait(200);
        var page = main.PreloadOne(k);
        if (page is null) { Fail($"{k}: không nạp sẵn được"); continue; }
        Wait(3000); main.EndPreload(); main.DropPre(page);
        var warm = Open(k); var warmRows = Rows();
        Console.WriteLine($"[NAPSAN] {k}: mở lần đầu không nạp sẵn {cold,6:0} ms ({coldRows} dòng) · có nạp sẵn {warm,6:0} ms ({warmRows} dòng) · dùng lại = {main.LastShowReused}");
        if (!main.LastShowReused) Fail($"{k}: trang nạp sẵn không được dùng lại");
        if (warmRows < coldRows) Fail($"{k}: trang nạp sẵn thiếu dữ liệu ({warmRows} so với {coldRows})");
        if (warm > cold * 0.7) Fail($"{k}: có nạp sẵn không nhanh hơn rõ ({warm:0} so với {cold:0} ms)");
    }
    // Dữ liệu trang đã đọc đổi sau khi nạp sẵn → mở là dựng lại (không dùng bản cũ)
    main.Navigate("lx"); Wait(200); main.ClearPageCache();
    var pg2 = main.PreloadOne("m7"); Wait(2500); main.EndPreload(); if (pg2 is not null) main.DropPre(pg2);
    vf.Sha = "napsan-2"; s.ViTri.Import(vf); Wait(200);
    Open("m7");
    Console.WriteLine($"[NAPSAN] dữ liệu đổi sau khi nạp sẵn → dùng lại = {main.LastShowReused}");
    if (main.LastShowReused) Fail("dữ liệu đã đổi mà vẫn dùng trang nạp sẵn");
    // Vòng nạp sẵn: chọn trang theo số lần mở (Tồn theo vị trí mở nhiều nhất → nạp trước), bỏ trang đang mở / hệ thống
    main.Navigate("lx"); Wait(200); main.ClearPageCache(); main.Preloaded.Clear();
    var cand = main.PreloadCandidates();
    Console.WriteLine($"[NAPSAN] trang sẽ nạp sẵn: {string.Join(", ", cand)}");
    if (cand.FirstOrDefault() != "m7") Fail("trang mở nhiều nhất (m7) không đứng đầu");
    if (cand.Contains("lx") || cand.Count > KhoLanh.App.MainWindow.PreloadMax) Fail("danh sách nạp sẵn sai");
    KhoLanh.App.MainWindow.PreloadStart = TimeSpan.FromMilliseconds(200);
    KhoLanh.App.MainWindow.PreloadIdle = TimeSpan.FromMilliseconds(300);
    KhoLanh.App.MainWindow.PreloadHold = TimeSpan.FromMilliseconds(1500);
    var loop = main.RunPreloadLoop();
    for (var i = 0; i < 1500 && !loop.IsCompleted; i++) { Thread.Sleep(20); J(); }
    Console.WriteLine($"[NAPSAN] vòng nạp sẵn xong = {loop.IsCompleted}, đã nạp: {string.Join(", ", main.Preloaded)}");
    if (!loop.IsCompleted || !main.Preloaded.SequenceEqual(cand)) Fail("vòng nạp sẵn không nạp đủ các trang");
    var tFirst = Open(cand[0]);
    Console.WriteLine($"[NAPSAN] sau vòng nạp sẵn mở {cand[0]}: {tFirst:0} ms · dùng lại = {main.LastShowReused}");
    if (!main.LastShowReused) Fail("sau vòng nạp sẵn trang không được dùng lại");
    // Trang đang nạp ngầm muốn hiện hộp thoại (vd lỗi lúc nạp) → không hiện, trang bị bỏ khỏi bộ giữ (mở thật dựng lại)
    main.Navigate("lx"); Wait(200); main.ClearPageCache();
    var pg3 = main.PreloadOne("m1");
    if (pg3 is null) Fail("không nạp sẵn được m1 (kiểm hộp thoại)");
    else
    {
        var inner = pg3.GetVisualDescendants().OfType<Control>().FirstOrDefault() ?? pg3;
        var msg = KhoLanh.App.Ui.Message(inner, "Lỗi giả lúc nạp sẵn");
        Wait(300);
        main.EndPreload();
        Console.WriteLine($"[NAPSAN] hộp thoại lúc nạp ngầm: xong ngay = {msg.IsCompleted}, cửa sổ con = {main.OwnedWindows.Count}, bỏ trang = {string.Join(",", main.PreloadDropped)}");
        if (!msg.IsCompleted || main.OwnedWindows.Count > 0) Fail("trang nạp ngầm vẫn hiện hộp thoại");
        if (!main.PreloadDropped.Contains("m1") || pg3.Parent is not null) Fail("trang nạp ngầm lỗi chưa bị bỏ");
        Open("m1");
        if (main.LastShowReused) Fail("trang nạp ngầm lỗi vẫn được dùng lại");
    }
    Console.WriteLine(ok ? "[NAPSAN] ĐẠT" : "[NAPSAN] HỎNG");
    if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.153: SHOTS_ONLY=perf2 — dữ liệu LỚN (PERF2_ROWS dòng, mặc định 8000) rồi mở từng module + bấm từng tab; thời gian luồng giao diện
// (dựng + bố cục + việc chờ). Quá PERF2_MAX_MS (mặc định 2500) → thoát mã 1. Dùng làm kiểm tra hiệu năng tự động.
// SHOTS_ONLY=perf50 — Nhập liệu 50.000 dòng: gõ ô, phím mũi tên, kiểm tra kiểm kê, lưu, sắp xếp, dán, gộp, Bảng dữ liệu
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "perf50")
{
    var n = int.TryParse(Environment.GetEnvironmentVariable("PERF50_ROWS"), out var nn5) ? nn5 : 50000;
    void J() { Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs(); }
    double T(string what, Action a) { var sw = System.Diagnostics.Stopwatch.StartNew(); a(); J(); var ms = sw.Elapsed.TotalMilliseconds; Console.WriteLine($"[P50] {ms,8:0} ms  {what}"); return ms; }
    void Stat(string what, List<double> xs) { xs.Sort(); Console.WriteLine($"[P50] {what}: trung vị {xs[xs.Count / 2]:0} ms · lớn nhất {xs[^1]:0} ms · {xs.Count} lần"); }
    var e = s.Entry; var kk = e.Templates().First(x => x.Id == "kiem-ke"); var nc = kk.Columns.Count;
    Console.WriteLine("[P50] cột: " + string.Join(", ", kk.Columns.Select((c, i) => i + "=" + c.Header)));
    int Col(string h) => kk.Columns.FindIndex(c => c.Header == h);
    int cVt = Col("Vị trí"), cMa = Col("Mã hàng"), cSl = Col("Số lượng"), cLo = Col("Lô");
    string[] Row(int i) { var a = new string[nc + 1]; Array.Fill(a, ""); a[cVt] = $"TG{i % 4 + 1}.{(char)('A' + i % 6)}.{i / 40 % 30 + 1:00}.{i % 3 + 1}.{i % 2 + 1}"; a[cMa] = $"VRHLBTNXECR00{1000 + i % 9000}IME1"; a[cSl] = (5 + i % 60).ToString(); if (cLo >= 0) a[cLo] = $"{i % 28 + 1:00}.05.26"; return a; }
    KhoLanh.Core.Entry.EntryService.PageInfo p1 = null!, p2 = null!;
    T($"Lõi: tạo + lưu trang kiểm kê {n} dòng", () => { p1 = e.Save(e.Create("KK perf A", kk), kk.Columns, Enumerable.Range(0, n).Select(Row).ToList()); });
    T($"Lõi: tạo + lưu trang thứ 2 {n} dòng", () => { p2 = e.Save(e.Create("KK perf B", kk), kk.Columns, Enumerable.Range(0, n).Select(i => Row(i + 7)).ToList()); });
    T("Lõi: đọc lại trang (LoadWithColors)", () => e.LoadWithColors(p1));
    T("Lõi: lưu lại trang không đổi", () => e.Save(p1, p1.Columns, e.LoadWithColors(p1)));
    KhoLanh.Core.Entry.EntryService.PageInfo gop = null!;
    T("Lõi: gộp 2 trang", () => gop = e.Merge(new[] { p1, p2 }, "KK perf gộp"));
    Console.WriteLine($"[P50] trang gộp: {gop.Rows} dòng (mong đợi {2 * n}), {gop.Columns.Count} cột");
    List<KhoLanh.Core.Entry.EntryService.Aggregated> agg = null!;
    T("Lõi: Bảng dữ liệu (gộp theo mẫu)", () => agg = e.AggregateByTemplate());
    Console.WriteLine($"[P50] Bảng dữ liệu kiểm kê: {agg.FirstOrDefault(a => a.TemplateId == "kiem-ke")?.Rows.Count} dòng (mong đợi {2 * n})");
    var mw = new MainWindow { Width = 1440, Height = 880, WindowState = WindowState.Normal }; mw.Show(); J();
    T("Mở module Nhập liệu", () => mw.Navigate("m6"));
    var ev = mw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    {   // 1.300: trang lớn mở ở nền — đo tổng thời gian tới khi có bảng + lần đứng giao diện dài nhất
        var fOpening = typeof(KhoLanh.App.Views.EntryView).GetField("_openingId", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
        var swo = System.Diagnostics.Stopwatch.StartNew(); double worstJ = 0;
        var sj = System.Diagnostics.Stopwatch.StartNew(); ev.OpenAt(p1.Id, 0); worstJ = sj.Elapsed.TotalMilliseconds;
        while (swo.Elapsed.TotalSeconds < 60) { Thread.Sleep(10); sj.Restart(); J(); worstJ = Math.Max(worstJ, sj.Elapsed.TotalMilliseconds); if (fOpening.GetValue(ev) is null && swo.Elapsed.TotalMilliseconds > 200) break; }
        for (var i = 0; i < 10; i++) { Thread.Sleep(20); sj.Restart(); J(); worstJ = Math.Max(worstJ, sj.Elapsed.TotalMilliseconds); }
        Console.WriteLine($"[P50] {swo.Elapsed.TotalMilliseconds,8:0} ms  Mở trang {n} dòng (đứng giao diện dài nhất {worstJ:0} ms)");
    }
    var fG = typeof(KhoLanh.App.Views.EntryView).GetField("_grid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    var g = (KhoLanh.App.Controls.SheetGrid)fG.GetValue(ev)!; var m = g.Model;
    Console.WriteLine($"[P50] lưới: {m.RowCount} dòng, {m.ColCount} cột");
    var ts = new List<double>();
    for (var k = 0; k < 15; k++) { var r = 1000 + k * 997; ts.Add(T("  gõ 1 ô Số lượng", () => m.Set(r, cSl, (k + 3).ToString()))); }
    Stat("Gõ 1 ô (đồng bộ, gồm tự điền + vẽ lại)", ts);
    ts.Clear(); for (var k = 0; k < 15; k++) { var r = 2000 + k * 991; ts.Add(T("  gõ 1 ô Mã hàng", () => m.Set(r, cMa, $"VRHLBTNXECR00{2000 + k}IME1"))); }
    Stat("Gõ 1 ô Mã hàng (tự điền Size / TL)", ts);
    ts.Clear(); for (var k = 0; k < 40; k++) { var r = 500 + k; ts.Add(T("  phím ↓", () => g.Select(r, cSl))); }
    Stat("Di chuyển ô (phím mũi tên)", ts);
    var rk = typeof(KhoLanh.App.Views.EntryView).GetMethod("RecheckKk", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    ts.Clear(); for (var k = 0; k < 5; k++) ts.Add(T("  kiểm tra kiểm kê (0,3 s sau mỗi lần gõ)", () => rk.Invoke(ev, null)));
    Stat("Kiểm tra kiểm kê toàn trang", ts);
    ts.Clear(); for (var k = 0; k < 5; k++) ts.Add(T("  chụp dữ liệu (đầu mỗi lần tự lưu, luồng giao diện)", () => m.Snapshot()));
    Stat("Chụp bảng khi tự lưu (luồng giao diện)", ts);
    var sv = typeof(KhoLanh.App.Views.EntryView).GetMethod("SaveAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    ts.Clear(); for (var k = 0; k < 3; k++) { m.Set(10 + k, cSl, "9" + k); J(); var sw = System.Diagnostics.Stopwatch.StartNew(); var tk = (Task<bool>)sv.Invoke(ev, new object[] { true })!; while (!tk.IsCompleted) { J(); Thread.Sleep(5); } J(); ts.Add(sw.Elapsed.TotalMilliseconds); Console.WriteLine($"[P50] {sw.Elapsed.TotalMilliseconds,8:0} ms  tự lưu cả trang (nền + giao diện)"); }
    Stat("Tự lưu cả trang (2 s sau lần gõ cuối)", ts);
    T("Sắp xếp theo Vị trí (A→Z)", () => g.CycleSort(cVt));
    ts.Clear(); for (var k = 0; k < 5; k++) { var r = 3000 + k * 13; ts.Add(T("  gõ ô khi đang sắp xếp", () => m.Set(r, cSl, (k + 40).ToString()))); }
    Stat("Gõ 1 ô khi đang sắp xếp", ts);
    var before = g.ToVisual(m.RowCount - 1);
    T("Gõ vào dòng trống cuối khi đang sắp xếp", () => m.Set(m.RowCount - 1, cVt, "TG1.A.01.1.1"));
    Console.WriteLine($"[P50] dòng vừa gõ: vị trí hiển thị trước {before} → sau {g.ToVisual(m.RowCount - 2)} / {g.ToVisual(m.RowCount - 1)} (tổng {m.RowCount})");
    T("Bỏ sắp xếp", () => { g.CycleSort(cVt); g.CycleSort(cVt); });
    T("Dán 2000 dòng × 3 cột", () => m.SetCells(Enumerable.Range(0, 2000).SelectMany(i => new[] { (100 + i, cVt, "TG2.B.03.1.1"), (100 + i, cMa, $"VRHLBTNXECR00{3000 + i % 900}IME1"), (100 + i, cSl, "7") })));
    T("Hoàn tác (Ctrl+Z) lần dán", () => m.Undo());
    T("Chọn cả cột Số lượng (tổng bôi đen)", () => { g.Select(0, cSl); g.Select(m.RowCount - 1, cSl, true); });
    var tabs = ev.GetVisualDescendants().OfType<TabControl>().First();
    var bdl = tabs.Items.OfType<TabItem>().First(t => (t.Header as string) == "Bảng dữ liệu");
    {
        var bm = (KhoLanh.Core.Grid.GridModel)typeof(KhoLanh.App.Views.EntryView).GetField("_bdlModel", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ev)!;
        var swb = System.Diagnostics.Stopwatch.StartNew(); var sjb = System.Diagnostics.Stopwatch.StartNew(); var l0 = bm.Loads;
        tabs.SelectedItem = bdl; double wb = sjb.Elapsed.TotalMilliseconds;
        while (swb.Elapsed.TotalSeconds < 90 && bm.Loads == l0) { Thread.Sleep(10); sjb.Restart(); J(); wb = Math.Max(wb, sjb.Elapsed.TotalMilliseconds); }
        Console.WriteLine($"[P50] {swb.Elapsed.TotalMilliseconds,8:0} ms  Mở tab Bảng dữ liệu: {bm.RowCount} dòng (đứng giao diện dài nhất {wb:0} ms)");
    }
    Console.WriteLine($"[P50] RAM tiến trình: {System.Diagnostics.Process.GetCurrentProcess().WorkingSet64 / 1048576} MB, GC dừng tổng {GC.GetTotalPauseDuration().TotalMilliseconds:0} ms");
    s.Lan.Dispose(); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "perf2")
{
    var n = int.TryParse(Environment.GetEnvironmentVariable("PERF2_ROWS"), out var nn) ? nn : 8000;
    var maxMs = int.TryParse(Environment.GetEnvironmentVariable("PERF2_MAX_MS"), out var mm) ? mm : 2500;
    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "perf2-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(tmp);
    var sw0 = System.Diagnostics.Stopwatch.StartNew();
    string Xl(string name, string[] head, int rows, Func<string, int, ClosedXML.Excel.XLCellValue> val)
    {
        var fp = System.IO.Path.Combine(tmp, name);
        using var wbk = new ClosedXML.Excel.XLWorkbook(); var ws = wbk.AddWorksheet("Sheet1");
        for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
        for (var i = 0; i < rows; i++) for (var c = 0; c < head.Length; c++) ws.Cell(i + 2, c + 1).Value = val(head[c], i);
        wbk.SaveAs(fp); return fp;
    }
    string MaOf(int i) => $"VRHLBTNXECR00{1000 + i % 9000}IME1";
    var hA = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Size", "Hợp đồng", "ĐVT", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng" };
    s.AnAn.Commit(s.AnAn.Preview(Xl("Ton kho An An 20.11.2026.xlsx", hA, n, (h, i) => h switch
    { "Mã hàng" => MaOf(i), "Tên hàng" => "Tôm thẻ mẫu " + i, "Đặc tính" => "IQF " + i % 40, "Size" => (30 + i % 40) + "/" + (40 + i % 40), "Hợp đồng" => "HD-" + i % 300, "ĐVT" => "Thùng", "Tồn cuối" => 20 + i % 90, "Tồn cuối (NET)" => (20 + i % 90) * 10, "Tình trạng" => "Thành phẩm", _ => 10 })));
    var hV = new[] { "Mã hàng", "Tên hàng", "Lô (Batch)", "Vị trí", "SL Tồn", "T.Lượng" };
    var vf = s.ViTri.ReadFile(Xl("Ton theo vi tri 21.11.xlsx", hV, n, (h, i) => h switch
    { "Mã hàng" => MaOf(i), "Tên hàng" => "Tôm thẻ mẫu " + i, "Lô (Batch)" => $"{i % 28 + 1:00}.05.26 L{i % 30}", "Vị trí" => $"TG{i % 4 + 1}.{(char)('A' + i % 6)}.{i / 40 % 30 + 1:00}.{i % 3 + 1}.{i % 2 + 1}", "SL Tồn" => 5 + i % 60, _ => 10 }));
    vf.Sha = "perf2"; s.ViTri.Import(vf);
    var hG = new[] { "Mã hàng", "Tên hàng", "Số lô", "Size", "Quy cách", "Ngày nhập kho", "Phiếu nhập", "Số kiện", "Trọng lượng", "Số kiện", "Trọng lượng" };
    try { s.Gui.Commit(s.Gui.Preview(Xl("ton-kho-gui perf.xlsx", hG, Math.Min(n, 3000), (h, i) => h switch
    { "Mã hàng" => MaOf(i), "Tên hàng" => "TÔM TCT BTP50, BLOCK, 1.8Kg x 6, 0083", "Số lô" => "L" + i % 50, "Size" => "BTP" + (30 + i % 40), "Quy cách" => "1.8Kg x 6", "Ngày nhập kho" => new DateTime(2026, 11, 1 + i % 25), "Phiếu nhập" => "PN" + i, _ => 8 + i % 20 }))); }
    catch (Exception ex) { Console.WriteLine("[PERF2] bỏ Tồn kho gửi: " + ex.Message); }
    try
    {
        var tpl = KhoLanh.Core.Entry.EntryService.BuiltIn[0]; var pg = s.Entry.Create("Nhập kho perf", tpl);
        s.Entry.Save(pg, tpl.Columns, Enumerable.Range(0, Math.Min(n, 6000)).Select(i => new[] { $"{1 + i % 28:00}/11/2026", MaOf(i), "HLSO 16/20", "16/20", (10 + i % 300).ToString(), "10", (100 + i % 3000).ToString(), $"K{i % 9}-{i % 30:00}", "AN AN", "" }).ToList());
    }
    catch (Exception ex) { Console.WriteLine("[PERF2] bỏ Nhập liệu: " + ex.Message); }
    try
    {
        s.SoKho.Load(); var sk = new List<KhoLanh.Core.SoKho.SkLine>();
        for (var i = 0; i < Math.Min(n, 5000); i++) sk.Add(new() { Id = "p" + i, Loai = "nhap", Ngay = $"2026-11-{1 + i % 25:00}", ChungTu = "PN" + i / 20, ViTri = "K" + i % 12, MaHang = "BOT" + i % 200, Size = "25kg", SoLuong = 10 + i % 50, Net = 250 + i % 50 * 25, HanDung = "2027-06-30", NgayNhap = $"2026-11-{1 + i % 25:00}" });
        s.SoKho.SavePhieu(sk, null, "nhap", "PERF");
    }
    catch (Exception ex) { Console.WriteLine("[PERF2] bỏ NXT Bột/Sốt: " + ex.Message); }
    Console.WriteLine($"[PERF2] nạp {n} dòng mỗi module trong {sw0.Elapsed.TotalSeconds:0.0} s: An An {s.AnAn.D.Rows.Count} · vị trí {s.ViTri.Rows.Count}");
    // KHOIDONG=<giây>: mô phỏng lúc mới mở app (cửa sổ chính thật + mọi việc nền) rồi ghi mọi lần luồng giao diện đứng > 150 ms
    if (int.TryParse(Environment.GetEnvironmentVariable("KHOIDONG"), out var bootSec) && bootSec > 0)
    {
        KhoLanh.App.MainWindow.CacheEnabled = true;
        var boot = new KhoLanh.App.MainWindow { Width = 1440, Height = 880, WindowState = WindowState.Normal };
        boot.Show();
        var t0b = System.Diagnostics.Stopwatch.StartNew(); double worst = 0, total = 0; var stalls = 0;
        var last = t0b.Elapsed.TotalMilliseconds;
        while (t0b.Elapsed.TotalSeconds < bootSec)
        {
            var a = t0b.Elapsed.TotalMilliseconds;
            Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs();
            var d = t0b.Elapsed.TotalMilliseconds - a;
            if (d > 150) { stalls++; total += d; worst = Math.Max(worst, d); Console.WriteLine($"[KHOIDONG] t={a / 1000,6:0.0}s  đứng {d,6:0} ms"); }
            Thread.Sleep(20);
        }
        Console.WriteLine($"[KHOIDONG] {bootSec} s đầu: {stalls} lần đứng > 150 ms, tổng {total:0} ms, dài nhất {worst:0} ms · đã nạp sẵn: {string.Join(",", boot.Preloaded)}");
        // 1.428: Trợ lý quét nhanh chạy NỀN trong lúc người dùng chuyển trang (cham.log máy thật: đứng 5–9 s ~100 s sau khi mở, cùng lúc Trợ lý quét)
        if (Environment.GetEnvironmentVariable("TROLY_NEN") is "1" or "0")
        {
            var scanT = Environment.GetEnvironmentVariable("TROLY_NEN") == "0" ? Task.FromResult(new KhoLanh.Core.TroLy.TroLyService.ScanResult()) : Task.Run(() => { using (KhoLanh.Core.Services.LowPriority.Scope()) return s.TroLy.Scan(false); });
            var tn = System.Diagnostics.Stopwatch.StartNew(); var keysN = new[] { "m7", "lx", "m1", "m2", "m7", "m3sk", "lx" }; var ki = 0; double worstN = 0;
            while (!scanT.IsCompleted || tn.Elapsed.TotalSeconds < 12)
            {
                var a = tn.Elapsed.TotalMilliseconds;
                if (ki < keysN.Length * 4 && tn.ElapsedMilliseconds > ki * 400) { try { boot.Navigate(keysN[ki % keysN.Length]); } catch (Exception ex) { Console.WriteLine("[TROLY_NEN] " + ex.Message); } ki++; }
                Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs();
                var d = tn.Elapsed.TotalMilliseconds - a; worstN = Math.Max(worstN, d);
                if (d > 300) Console.WriteLine($"[TROLY_NEN] t={a / 1000,6:0.0}s  đứng {d,6:0} ms (trang {keysN[(ki + keysN.Length - 1) % keysN.Length]})");
                Thread.Sleep(15);
            }
            {   // 1.428: StallWatch mô tả chỗ vừa bấm (thao tác cuối ghi kèm «Giao diện đứng»)
                var btn = boot.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.Content is string { Length: > 0 });
                var tb = boot.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(x => x.IsEffectivelyVisible && x.FindAncestorOfType<Button>() is not null);
                Console.WriteLine($"[TROLY_NEN] mô tả: «{KhoLanh.App.StallWatch.Describe(btn)}» · «{KhoLanh.App.StallWatch.Describe(tb)}» · «{KhoLanh.App.StallWatch.Describe(boot)}»");
            }
            Console.WriteLine($"[TROLY_NEN] quét {(scanT.IsCompletedSuccessfully ? scanT.Result.Ms + " ms: " + string.Join(" | ", scanT.Result.Steps.Where(x => x.Ms > 30).Select(x => $"{x.Name} {x.Ms} ms")) : "lỗi " + scanT.Exception?.InnerException?.Message)} · đứng dài nhất {worstN:0} ms");
        }
        {
            var gb0 = GC.GetTotalAllocatedBytes(true); var gp0 = GC.GetTotalPauseDuration().TotalMilliseconds; var sws = System.Diagnostics.Stopwatch.StartNew();
            try { var sr = s.TroLy.Scan(false); Console.WriteLine("[KHOIDONG] bước: " + string.Join(" | ", sr.Steps.Where(x => x.Ms > 30).Select(x => $"{x.Name} {x.Ms} ms"))); } catch (Exception ex) { Console.WriteLine("[KHOIDONG] Scan lỗi: " + ex.Message); }
            Console.WriteLine($"[KHOIDONG] Trợ lý quét nhanh: {sws.Elapsed.TotalSeconds:0.0} s, cấp phát {(GC.GetTotalAllocatedBytes(true) - gb0) / 1048576} MB, GC dừng {GC.GetTotalPauseDuration().TotalMilliseconds - gp0:0} ms");
            sws.Restart(); try { s.Backup.DailyAutoBackup(); } catch { }
            Console.WriteLine($"[KHOIDONG] sao lưu hằng ngày: {sws.Elapsed.TotalSeconds:0.0} s");
        }
        s.Lan.Dispose(); return;
    }
    KhoLanh.App.MainWindow.CacheEnabled = false;
    var all = new List<(double ms, string what)>();
    void Jobs2() { Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Dispatcher.UIThread.RunJobs(); }
    var keys2 = new[] { "lx", "m6", "m13", "m1", "m2", "m7", "m3sk", "m1vtb", "m8", "m4", "m5", "m9", "m7ck", "m3", "m3dm", "m10", "m24cc", "m12", "m11" };
    if (Environment.GetEnvironmentVariable("PERF2_KEYS") is { Length: > 0 } pk) keys2 = pk.Split(',');   // 1.300: đo riêng vài module
    foreach (var k in keys2)
    {
        var sw = System.Diagnostics.Stopwatch.StartNew(); double slept = 0;
        try { main.Navigate(k); } catch (Exception ex) { Console.WriteLine($"[PERF2] {k}: LỖI {ex.GetType().Name}: {ex.Message}"); continue; }
        Jobs2();
        for (var i = 0; i < 20; i++) { Thread.Sleep(30); slept += 30; Jobs2(); }
        all.Add((sw.Elapsed.TotalMilliseconds - slept, "mở " + k));
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(x => x.IsEffectivelyVisible && x.ItemCount > 1);
        if (tc is null) continue;
        for (var ti = 0; ti < tc.ItemCount; ti++)
        {
            var sw2 = System.Diagnostics.Stopwatch.StartNew(); tc.SelectedIndex = ti; for (var i = 0; i < 6; i++) Jobs2();
            all.Add((sw2.Elapsed.TotalMilliseconds, $"{k} › tab {(tc.Items[ti] as TabItem)?.Header ?? ti}"));
        }
    }
    foreach (var (ms, what) in all.OrderByDescending(x => x.ms).Take(25)) Console.WriteLine($"[PERF2] {ms,7:0} ms  {what}{(ms > maxMs ? "   <-- CHẬM" : "")}");
    var bad = all.Where(x => x.ms > maxMs).ToList();
    Console.WriteLine($"[PERF2] {all.Count} lượt đo, chậm hơn {maxMs} ms: {bad.Count}");
    if (bad.Count > 0) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.90: SHOTS_ONLY=lxtrung — LSX trùng lịch: cảnh báo ở tab Việc cần làm, hộp giữ 1 lịch / trùng hợp lệ; gộp xong hết báo. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "lxtrung")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; lx.Load();
    string D(int d) => KhoLanh.Core.LichXuat.LichXuatCore.Iso(DateTime.Today.AddDays(d));
    var a = lx.Add(new() { Ngay = D(1), Lsx = "26.09.020", Gio = "10:00", GhiChu = "sửa tay" });
    lx.Add(new() { Ngay = D(2), Lsx = "26.09.020" });
    lx.Load();
    var groups = lx.DupGroups();
    Console.WriteLine($"[Trùng] nhóm: {string.Join(" | ", groups.Select(g => g.Lsx + " ×" + g.Rows.Count))}");
    if (!groups.Any(g => g.Lsx == "26.09.020")) ok = false;
    main.Navigate("lx"); P(60);
    var tqv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    var todo = tqv.GetVisualDescendants().OfType<TabItem>().FirstOrDefault(t => (t.Header as string ?? "").StartsWith("Việc cần làm"));
    Console.WriteLine($"[Trùng] tab: {todo?.Header}");
    if (todo is not null) { todo.IsSelected = true; P(20); }
    Snap(main, "lx-trung-viec-can-lam");
    var t = tqv.OpenDupForTest(groups.First(g => g.Lsx == "26.09.020")); P(30);
    if (tqv.DupWindow is { } dw) { Snap(dw, "lx-trung-hop-giu-lich"); dw.Close(); P(10); } else ok = false;
    lx.ResolveDup(a.Id, groups.First(g => g.Lsx == "26.09.020").Rows.Select(r => r.Id)); lx.Load();
    if (lx.DupGroups().Any(g => g.Lsx == "26.09.020")) { Console.WriteLine("[Trùng] LỖI: gộp xong vẫn báo"); ok = false; }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (lxtrung) — ĐẠT: " : "Xong (lxtrung) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.125: SHOTS_ONLY=v225 — Tổng quan › Lịch xuất trong ngày ở 1366×768: các nút của dòng lịch (Đã có List · Đã có phiếu · Cont · ✎) cùng 1 hàng. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v225")
{
    var ok = true;
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; lx.Load();
    lx.Add(new() { Ngay = KhoLanh.Core.LichXuat.LichXuatCore.Iso(DateTime.Today), Lsx = "26.09.020", ContSo = "IAAU8692960", Gio = "10:00" });
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("lx"); P(60);
    var tqv = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    var edit = tqv.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => ToolTip.GetTip(b) as string == "Sửa lịch");
    var cont = tqv.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (ToolTip.GetTip(b) as string ?? "").StartsWith("Dán email"));
    if (edit is null || cont is null) { Console.WriteLine("[v225] LỖI: không thấy nút"); ok = false; }
    else
    {
        var ye = edit.TranslatePoint(new Point(0, 0), tqv)?.Y ?? -1; var yc = cont.TranslatePoint(new Point(0, 0), tqv)?.Y ?? -1;
        var xe = (edit.TranslatePoint(new Point(edit.Bounds.Width, 0), hw)?.X ?? 0);
        Console.WriteLine($"[v225] y Cont {yc:0} · y Sửa {ye:0} · mép phải Sửa {xe:0} / cửa sổ {hw.Bounds.Width:0}");
        if (Math.Abs(ye - yc) > 1) { Console.WriteLine("[v225] LỖI: nút Sửa rớt dòng"); ok = false; }
        if (xe > hw.Bounds.Width) { Console.WriteLine("[v225] LỖI: nút Sửa bị cắt"); ok = false; }
    }
    Snap(hw, "v225-lich-xuat-trong-ngay");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v225) — ĐẠT: " : "Xong (v225) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.326: SHOTS_ONLY=dongbo326 — nhãn trạng thái đồng bộ trên thanh menu (máy đơn: "Đã lưu trên máy này") + Trung tâm đồng bộ (bấm nhãn).
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dongbo326")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P(40);
    // 1.328: nhãn trạng thái + nút cập nhật KHÔNG còn ở thanh menu; Trung tâm đồng bộ = tab «Đồng bộ» của Trợ lý hệ thống.
    if (hw.GetVisualDescendants().Any(c => c is Control { Name: "LanPill" or "CheckUpdateButton" })) { Console.WriteLine("[dongbo326] LỖI: thanh menu còn nhãn đồng bộ / nút kiểm tra cập nhật"); ok = false; }
    hw.Navigate("troly"); P(60);
    var tc = hw.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Đồng bộ"));
    tc.SelectedItem = tc.Items.OfType<TabItem>().First(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Đồng bộ"); P(40);
    var tt = hw.PageHost.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Trung tâm đồng bộ");
    Console.WriteLine($"[dongbo326] tab Đồng bộ có Trung tâm đồng bộ: {tt}");
    if (!tt) { Console.WriteLine("[dongbo326] LỖI: tab Đồng bộ trống"); ok = false; }
    Snap(hw, "dongbo326-trung-tam");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (dongbo326) — ĐẠT: " : "Xong (dongbo326) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.148: SHOTS_ONLY=v248 — nút "Đã có List" / "Đã có phiếu" ở Lịch xuất trong ngày: dấu tích xanh lá (#1E7B4A). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v248")
{
    var ok = true;
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; lx.Load();
    lx.Add(new() { Ngay = KhoLanh.Core.LichXuat.LichXuatCore.Iso(DateTime.Today), Lsx = "26.09.021", ContSo = "IAAU8692961", Gio = "10:00" });
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("lx"); P(60);
    var tqv = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    var done = tqv.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("done")).ToList();
    var green = done.Count(b => b.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>().Any(p => p.Stroke is Avalonia.Media.ISolidColorBrush sb && sb.Color == Avalonia.Media.Color.Parse("#1E7B4A")));
    Console.WriteLine($"[v248] nút đã có: {done.Count}, dấu tích xanh lá: {green}");
    if (done.Count > 0 && green != done.Count) { Console.WriteLine("[v248] LỖI: dấu tích chưa xanh lá"); ok = false; }
    Snap(hw, "v248-da-co-list-phieu");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v248) — ĐẠT: " : "Xong (v248) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.128: SHOTS_ONLY=v228 — Phiếu xuất nội địa gợi ý theo phân loại Tồn kho An An: Danh mục có cột "Phân loại An An";
// Chọn từ tồn có nút lọc phân loại (mặc định theo Loại của mục); gõ ô Size-quy cách → gợi ý chỉ hàng còn tồn thuộc phân loại của Loại. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v228")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v228] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    // tồn An An mẫu: HLSO (Tạm, không khách) · Gia công (TÂN PHONG PHÚ) · Nguyên liệu (RHO) · Giám sát (Mạ băng)
    var hd = new[] { "Mã hàng", "Tên hàng", "Đặc tính", "Tồn cuối", "Trọng lượng", "Khách hàng", "Mạ băng", "Tình trạng" };
    string M(string pre, string size, string pack, int ks) => pre + size + pack + ks.ToString("0000");
    var anRows = new List<string[]>();
    foreach (var (sz, ks, ton) in new[] { ("0021", 3, 40), ("0026", 3, 55), ("0031", 7, 62), ("0040", 3, 80), ("0040", 7, 24), ("0050", 3, 33), ("0060", 12, 18) })
        anRows.Add(new[] { M("VRHLBTNXXXR00", sz, "IME1", ks), "Tôm HLSO", "", ton.ToString(), "10.8", "", "", "Tạm" });
    anRows.Add(new[] { M("VRHLBTNXXXR00", "0040", "IME1", 3), "Tôm HLSO", "", "15", "10.8", "TÂN PHONG PHÚ", "", "Tạm" });
    anRows.Add(new[] { M("VRHLBTNXXXR00", "0031", "IMF1", 7), "Tôm HLSO", "", "21", "12.6", "TÂN PHONG PHÚ", "", "Tạm" });
    foreach (var (sz, ton) in new[] { ("0130", 26), ("0150", 14) }) anRows.Add(new[] { M("VRHOITNXXXR00", sz, "JPA1", 3), "Tôm NL", "", ton.ToString(), "8", "", "", "Tạm" });
    anRows.Add(new[] { M("VRHLBTNXXXR00", "0040", "IME1", 7), "Tôm HLSO", "", "11", "10.8", "", "Tôm giám sát", "Tạm" });
    anRows.Add(new[] { "VRHLBTNSXNR008J41IME1MKS1", "Tôm thành phẩm", "", "120", "10.8", "TOYO", "", "Thành phẩm" });
    // 1.455: cột Hợp đồng (Chọn từ tồn hiện cột Hợp đồng; BTP40 KQ 3 có 2 hợp đồng)
    // 1.458: mỗi hợp đồng 1 dòng; hàng thành phẩm lấy Size / Quy cách theo cột của file, date theo hợp đồng
    var hdOf = new[] { "26.11.097-06/10", "26.11.097-06/10", "26.11.098-21/10", "26.11.097-07/10", "26.11.098-22/10", "", "26.11.098-22/10", "26.11.130-03/11", "26.11.130-03/11", "", "", "", "26.11.097-05/10" };
    anRows = anRows.Select((r, i) => r.Concat(new[] { i < hdOf.Length ? hdOf[i] : "", i == hdOf.Length - 1 ? "16/20" : "", i == hdOf.Length - 1 ? "10 x 1 kg" : "" }).ToArray()).ToList();
    anRows.Insert(4, new[] { M("VRHLBTNXXXR00", "0040", "IME1", 3), "Tôm HLSO", "", "30", "10.8", "", "", "Tạm", "26.11.097-08/10", "", "" });
    hd = hd.Concat(new[] { "Hợp đồng", "Size", "Quy cách" }).ToArray();
    var anArr = new System.Text.Json.Nodes.JsonArray(anRows.Select(r => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject(r.Select((v, i) => new KeyValuePair<string, System.Text.Json.Nodes.JsonNode?>("c" + i, v)))).ToArray());
    var anMeta = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(hd.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["fileName"] = "TON KHO 26.11.xlsx", ["dataDate"] = "26/11/2026" };
    s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["LoadData"] = anArr, ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + anMeta.ToJsonString() }) });

    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m13"); P(40);
    var top = hw.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    top.SelectedIndex = 1; P(20);   // Phiếu xuất nội địa (tab thứ 2 từ 1.96)
    var cg = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.CargoView>().First(x => x.IsEffectivelyVisible);
    s.Cargo.LoadRefs();
    Console.WriteLine("[v228] phân loại tồn: " + string.Join(", ", s.Cargo.StockRows.GroupBy(r => r.Nhom).Select(g => $"{KhoLanh.Core.KiemKe.PhanLoaiM1.LabelOf(g.Key)} {g.Count()}")));
    if (!s.Cargo.StockRows.Any(r => r.Nhom == "tomgc") || !s.Cargo.StockRows.Any(r => r.Nhom == "hlso")) Bad("chưa phân loại được tồn An An");

    // Danh mục: cột Phân loại An An
    var sub = cg.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    sub.SelectedIndex = sub.ItemCount - 1; P(25);
    var lgrid = cg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 3);
    Console.WriteLine("[v228] Danh mục › Loại hàng: " + string.Join(" | ", Enumerable.Range(0, lgrid.Model.RowCount).Select(r => string.Join(" · ", lgrid.Model.Row(r)))));
    if (lgrid.Model.Get(0, 2) != "Tôm HLSO") Bad("cột Phân loại An An của BTP không phải Tôm HLSO");
    Snap(hw, "v228-danh-muc-phan-loai");
    sub.SelectedIndex = 0; P(20);

    // mở cont đầu, mục 1 có 1 dòng BTP → Chọn từ tồn lọc sẵn Tôm HLSO
    var lg = cg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    lg.Select(1, 0); lg.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!)); P(25);
    var cur = (KhoLanh.Core.PhieuKho.CargoRec)typeof(KhoLanh.App.Views.CargoView).GetField("_cur", bf)!.GetValue(cg)!;
    var b0 = cur.Blocks.First(b => b.Loai != "khac");
    var bi = cur.Blocks.IndexOf(b0);
    b0.Lines = new() { new KhoLanh.Core.PhieuKho.CargoLine { Loai = "BTP", Sn = "0040-6", Lo = "", Dai = new() { ["1"] = "20" } } };
    typeof(KhoLanh.App.Views.CargoView).GetMethod("ShowEditor", bf)!.Invoke(cg, null); P(15);
    var task = (Task)typeof(KhoLanh.App.Views.CargoView).GetMethod("PickFromStock", bf)!.Invoke(cg, new object[] { cur, bi })!;
    P(30);
    var pw = cg.PickerWindow; var seg = cg.PickerSeg;
    if (pw is null || seg is null) Bad("không có cửa sổ Chọn từ tồn / nút lọc phân loại");
    else
    {
        var pg = pw.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        var vis = pg.ShownRows.Where(r => r < pg.Model.RowCount && pg.Model.Get(r, 0).Length > 0).Select(r => pg.Model.Get(r, 12)).Distinct().ToList();
        Console.WriteLine($"[v228] Chọn từ tồn: nút lọc đang chọn {seg.Selected}, phân loại đang hiện: {string.Join(", ", vis)}");
        if (vis.Count != 1 || vis[0] != "Tôm HLSO") Bad("mặc định chưa lọc theo Tôm HLSO");
        Snap(pw, "v228-chon-tu-ton-loc-phan-loai");
        // 1.458: gõ LSX ở cột Hợp đồng → chỉ ra đúng LSX đó (mỗi hợp đồng 1 dòng), không lẫn LSX gần giống
        seg.Selected = 0; pg.SetFilter(12, setAllowed: true, allowed: null); pg.SetFilter(3, "26.11.097"); P(15);
        var hds = pg.ShownRows.Where(r => r < pg.Model.RowCount && pg.Model.Get(r, 0).Length > 0).Select(r => pg.Model.Get(r, 3)).ToList();
        Console.WriteLine($"[v228] lọc LSX 26.11.097: {hds.Count} dòng — {string.Join(", ", hds.Distinct())}");
        if (hds.Count == 0 || hds.Any(h => !h.StartsWith("26.11.097"))) Bad("lọc LSX 26.11.097 ra cả LSX khác");
        var tpr = Enumerable.Range(0, pg.Model.RowCount).FirstOrDefault(r => pg.Model.Get(r, 12) == "Thành Phẩm Chính", -1);
        if (tpr < 0 || pg.Model.Get(tpr, 0) != "16/20" || pg.Model.Get(tpr, 4).Length == 0 || pg.Model.Get(tpr, 1).Length == 0) Bad("dòng Thành phẩm chính chưa có Size / Date / Mặt hàng theo file");
        else Console.WriteLine("[v228] Thành phẩm chính: " + string.Join(" · ", pg.Model.Row(tpr).Take(7)));
        Snap(pw, "v228-chon-tu-ton-loc-lsx");
        pw.Close(); P(10);
    }
    for (var i = 0; i < 100 && !task.IsCompleted; i++) P(1);

    // gõ ô Size-quy cách dòng 2 (Loại TGC → hàng Tôm Gia Công) và dòng 1 (BTP)
    var bg = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount > 40 && x.Model.Columns[1].Header.StartsWith("Size-quy cách"));
    var pop = (Avalonia.Controls.Primitives.Popup)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_sug", bf)!.GetValue(bg)!;
    var ed = (TextBox)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_editor", bf)!.GetValue(bg)!;
    List<KhoLanh.App.Controls.SheetGrid.GridSuggestion> Sug() => (List<KhoLanh.App.Controls.SheetGrid.GridSuggestion>)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_sugItems", bf)!.GetValue(bg)!;
    string Items() => string.Join(" | ", Sug().Select(x => x.Label + " (" + x.Detail + ")"));
    void Esc() { ed.RaiseEvent(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.Escape, RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent }); P(3); }
    bg.Model.Set(1, 0, "BTP"); P(5);
    bg.Select(1, 1); bg.BeginEdit("40"); P(8);
    Console.WriteLine("[v228] BTP gõ 40: " + Items());
    if (!pop.IsOpen || Sug().Count == 0) Bad("không mở gợi ý Size-quy cách");
    else if (Sug().Any(x => !x.Detail.Contains("Tôm HLSO"))) Bad("gợi ý BTP có hàng ngoài Tôm HLSO");
    if (pop.IsOpen && pop.Child is Control ch) SnapPopup(hw, ch, ed, "v228-goi-y-size-quy-cach");
    Esc(); Esc();
    bg.Model.Set(2, 0, "TGC"); P(5);
    bg.Select(2, 1); bg.BeginEdit(""); bg.BeginEdit("3"); P(8);
    Console.WriteLine("[v228] TGC gõ 3: " + Items());
    if (Sug().Count == 0 || Sug().Any(x => !x.Detail.Contains("Tôm Gia Công"))) Bad("gợi ý TGC sai phân loại");
    // chọn gợi ý đầu → Loại theo mã tồn (TGC chưa có tiền tố → BTP)
    typeof(KhoLanh.App.Controls.SheetGrid).GetMethod("PickSuggest", bf)!.Invoke(bg, new object[] { 0 }); P(8);
    Console.WriteLine($"[v228] sau khi chọn: dòng 3 Loại {bg.Model.Get(2, 0)}, Size-quy cách {bg.Model.Get(2, 1)}");
    if (bg.Model.Get(2, 1).Length == 0) Bad("chọn gợi ý không điền Size-quy cách");
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v228) — ĐẠT: " : "Xong (v228) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.533: SHOTS_ONLY=so533 — Phiếu xuất kho xếp theo số phiếu trong tháng (lưu lộn thứ tự, cùng ngày / khác ngày). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "so533")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    s.PhieuKho.Load(); foreach (var old in s.PhieuKho.List.ToList()) s.PhieuKho.Delete(old.Id);
    foreach (var (so, ngay, lsx) in new[] { ("35.12 XKAA 35", "2026-12-31", "26.12.077"), ("30.12 XKAA 30", "2026-12-29", "26.12.100"), ("9.12 XKAA 09", "2026-12-30", "26.12.050"), ("29.12 XKAA 29", "2026-12-29", "26.12.046"), ("10.12 XKAA 10", "2026-12-08", "26.12.051"), ("34.12 XKAA 34", "2026-12-31", "27.01.083") })
    { var p = s.PhieuKho.NewPhieu(); p.SoPhieu = so; p.Ngay = ngay; p.Lsx = lsx; s.PhieuKho.Save(p); }
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m13"); P(40);
    var v = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.PhieuKhoView>().First();
    var lm = (KhoLanh.Core.Grid.GridModel)typeof(KhoLanh.App.Views.PhieuKhoView).GetField("_lm", bf)!.GetValue(v)!;
    var got = string.Join(" ", Enumerable.Range(0, lm.RowCount).Select(r => lm.Get(r, 0).Trim()).Where(x => x.Contains("XKAA")).Select(x => x.Split('.')[0]));
    var ok = got == "35 34 30 29 10 9"; Console.WriteLine($"[so533] {got}: {(ok ? "ĐẠT" : "HỎNG")}"); Snap(hw, "533-theo-so-phieu");
    hw.Close(); s.Lan.Dispose(); if (!ok) Environment.Exit(1); return;
}
// 1.513: SHOTS_ONLY=loai513 — Phiếu xuất kho: menu sổ «Loại phiếu» ở 2 tab, chọn từng loại → đúng tab + đúng danh sách, về lại Xuất khẩu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "loai513")
{
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[loai513] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m13"); P(40);
    var top = hw.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    KhoLanh.App.Controls.LoaiPhieuMenu Nut() => hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.LoaiPhieuMenu>().First(x => x.IsEffectivelyVisible);
    MenuFlyout Mo() { var f = (MenuFlyout)typeof(KhoLanh.App.Controls.LoaiPhieuMenu).GetMethod("Mo", bf)!.Invoke(Nut(), null)!; P(8); return f; }
    void Chon(string k)
    {
        var f = Mo(); var mi = f.Items.OfType<MenuItem>().First(x => (string?)x.Tag == k);
        mi.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); f.Hide(); P(30);
    }
    var f0 = Mo(); Check(f0.IsOpen && f0.Items.OfType<MenuItem>().Count() == 5, "menu mở, đủ 5 loại phiếu"); Snap(hw, "513a-menu-loai-phieu"); f0.Hide(); P(5);
    foreach (var pr in KhoLanh.Core.PhieuKho.CargoCore.Profiles.Reverse())
    {
        Chon(pr.Key);
        var cg = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.CargoView>().FirstOrDefault(x => x.IsEffectivelyVisible);
        Check(top.SelectedIndex == 1 && cg is not null && typeof(KhoLanh.App.Views.CargoView).GetField("_prof", bf)!.GetValue(cg) == (object)pr && Nut().Dang == pr.Key, "chọn " + KhoLanh.App.Controls.LoaiPhieuMenu.Ten(pr.Key));
        if (pr.Key == "cargogk") Snap(hw, "513b-noi-dia-gui-kho");
    }
    Chon("xk"); Check(top.SelectedIndex == 0 && Nut().Dang == "xk", "về lại Xuất khẩu");
    Chon("cargo"); Check(top.SelectedIndex == 1 && Nut().Dang == "cargo", "chọn lại đúng loại nội địa đang mở sẵn vẫn sang tab");
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (loai513) — ĐẠT: " : "Xong (loai513) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.529: SHOTS_ONLY=dunglai529 — Tồn kho An An › Lịch sử nạp: chọn file cũ, «Dùng lại file này» → tồn cũ về, hoàn tác → tồn mới. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dunglai529")
{
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[dunglai529] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    void P(int n = 40) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    KhoLanh.Core.NapGoc.NapGocService.Current = s.NapGoc;
    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "dl529-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(tmp);
    void Nap(string ten, int dong, int ton)
    {
        var fp = System.IO.Path.Combine(tmp, ten);
        using (var wbk = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wbk.AddWorksheet("Sheet1"); var h = new[] { "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Size", "Tồn cuối", "Trọng lượng", "Tồn cuối (NET)" };
            for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
            for (var i = 0; i < dong; i++) { ws.Cell(i + 2, 1).Value = $"VSHMVBNXXXR{i:000}L20BAA1"; ws.Cell(i + 2, 2).Value = "Tôm TCT sushi mẫu " + i; ws.Cell(i + 2, 3).Value = "MKS"; ws.Cell(i + 2, 4).Value = "XXX"; ws.Cell(i + 2, 5).Value = "Ctn"; ws.Cell(i + 2, 6).Value = "3L20"; ws.Cell(i + 2, 7).Value = ton + i; ws.Cell(i + 2, 8).Value = 10; ws.Cell(i + 2, 9).Value = (ton + i) * 10; }
            wbk.SaveAs(fp);
        }
        s.AnAn.Load(); s.AnAn.Commit(s.AnAn.Preview(fp)); s.NapGoc.Last.Wait(); Thread.Sleep(30);
    }
    Nap("TON KHO 27.12.xlsx", 40, 100); Nap("TON KHO 28.12.xlsx", 38, 90); Nap("TON KHO 29.12.xlsx", 36, 80);
    Directory.Delete(tmp, true);   // file trên máy không còn — chỉ còn bản lưu ở máy chủ
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m1"); P(60);
    var av = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.AnAnView>().First();
    IEnumerable<Button> Nut(Visual d, string t) => d.GetVisualDescendants().OfType<Button>().Where(b => b.IsVisible && b.Content is not null && KhoLanh.App.Controls.Icon.TextOf(b.Content)?.Trim() == t);
    void Bam(Visual d, string t) { Nut(d, t).First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(); }
    Bam(av, "Lịch sử nạp"); var hs = hw.OwnedWindows.Last();
    var gr = hs.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(); gr.Select(2, 1); P(10);
    Snap(hs, "529a-lich-su-nap");
    Bam(hs, "Dùng lại file này"); var xt = hw.OwnedWindows.Last(); Check(xt != hs, "mở hộp xem trước"); Snap(xt, "529b-xem-truoc");
    Bam(xt, "Vẫn nạp"); P(40);
    if (hw.OwnedWindows.Count > 0) { Snap(hw.OwnedWindows.Last(), "529x-hop-khac"); }
    Snap(hw, "529c-ton-cu");
    Check(s.AnAn.D.Rows.Count == 40 && s.AnAn.D.TonCu && s.AnAn.D.FileName == "TON KHO 27.12.xlsx", "tồn về đúng file 27.12");
    Bam(av, "Lịch sử nạp"); hs = hw.OwnedWindows.Last(); Bam(hs, "Hoàn tác đợt đang dùng"); Bam((Visual?)hs.OwnedWindows.LastOrDefault() ?? hw.OwnedWindows.Last(), "Hoàn tác"); P(40);
    Check(s.AnAn.D.Rows.Count == 36 && !s.AnAn.D.TonCu, "hoàn tác về lại tồn 29.12");
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (dunglai529) — ĐẠT: " : "Xong (dunglai529) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.525: SHOTS_ONLY=list525 — List trống tạo từ lịch xuất + phiếu trống, rồi tồn mới có hàng → mở lại Phiếu xuất kho là List và phiếu có số. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "list525")
{
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[list525] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Ton(params (string Hd, string Size, int Q)[] rows)
    {
        var hd = new[] { "Mã hàng", "Tên hàng", "Size", "Hợp đồng", "Khách hàng", "Tồn cuối", "Trọng lượng", "ĐVT", "Tình trạng" };
        s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?>
        {
            ["LoadData"] = new System.Text.Json.Nodes.JsonArray(rows.Select(r => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject(new[] { "TPC-VRHLPDXXHAP00" + r.Size.Replace("/", "") + "IQF1", "Tôm thẻ PD hấp IQF", r.Size, r.Hd, "KHÁCH A", r.Q.ToString(), "10", "Kiện", "Thành phẩm" }.Select((v, i) => new KeyValuePair<string, System.Text.Json.Nodes.JsonNode?>("c" + i, v)))).ToArray()),
            ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(hd.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["napId"] = Guid.NewGuid().ToString("N") }.ToJsonString() }),
        });
    }
    Ton(("26.12.001-01/12", "31/40", 7));
    s.LichXuat.Auto = true;
    var ngay = DateTime.Today.ToString("yyyy-MM-dd");
    var li = s.LichXuat.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = ngay, Lsx = "27.01.083" });
    var ph = s.LichXuat.CreatePhieu(new[] { li.Id }).Phieu;
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m13"); P(60);
    s.PhieuKho.Load(); Check(s.PhieuKho.FindList("27.01.083")!.Data.Rows.Count == 0, "trước khi có tồn: List trống");
    Ton(("26.12.001-01/12", "31/40", 5), ("27.01.083-20/12", "31/40", 1200), ("27.01.083-21/12", "31/40", 800), ("27.01.083-21/12", "41/50", 493));
    hw.Navigate("tongquan"); P(40); hw.Navigate("m13"); P(80);
    var v = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.PhieuKhoView>().First();
    var top = v.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    top.SelectedIndex = 2; P(60);
    s.PhieuKho.Load();
    Check(s.PhieuKho.FindList("27.01.083")!.Data.Rows.Count == 2, "mở lại màn hình: List có 2 ngày, không cần bấm Quét");
    Snap(hw, "525a-list-theo-ton");
    top.SelectedIndex = 0; P(20);
    var shown = (List<KhoLanh.Core.PhieuKho.Phieu>)typeof(KhoLanh.App.Views.PhieuKhoView).GetField("_shown", bf)!.GetValue(v)!;
    var moi = shown.First(p => p.Id == ph.Id);
    Check(moi.Mh.SelectMany(m => m.DongList).Sum(d => double.TryParse(d.Kien, out var k) ? k : 0) == 2493, "phiếu trong danh sách đang hiện có đủ 2,493 kiện");
    var op = (Task)typeof(KhoLanh.App.Views.PhieuKhoView).GetMethod("OpenPhieu", bf)!.Invoke(v, new object[] { moi })!; for (var i = 0; i < 100 && !op.IsCompleted; i++) P(1); P(30);
    Snap(hw, "525b-phieu-co-hang");
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (list525) — ĐẠT: " : "Xong (list525) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.453: SHOTS_ONLY=cargotp453 — Phiếu xuất nội địa › Thành phẩm: lấy hàng theo LSX từ tồn, chia date, sửa Tổng xuất, cont hỗn hợp (TP + TP tạm + BTP), xem trước + xuất Excel. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cargotp453")
{
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[cargotp453] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Views.CargoView);
    var hd = new[] { "Mã hàng", "Tên hàng", "Size", "Hợp đồng", "Khách hàng", "Tồn cuối", "Trọng lượng", "NSX", "ĐVT", "Tình trạng", "Mạ băng" };
    var anRows = new List<string[]>();
    foreach (var (sz, dd, ton) in new[] { ("31/40", "02/12", 40), ("31/40", "05/12", 60), ("31/40", "09/12", 35), ("41/50", "02/12", 25), ("41/50", "09/12", 80), ("41/50", "12/12", 50), ("51/60", "05/12", 30), ("51/60", "12/12", 45) })
        anRows.Add(new[] { "TPC-VRHLPDXXHAP00" + sz.Replace("/", "") + "IQF1", "Tôm thẻ PD hấp IQF", sz, "26.12.045-" + dd, "KHÁCH NỘI ĐỊA A", ton.ToString(), "10", "", "Kiện", "Thành phẩm" });
    anRows.Add(new[] { "TPC-VRHLPDXXHAP003140IQF1", "Tôm thẻ PD hấp IQF", "31/40", "26.12.051-11/12", "KHÁCH B", "70", "10", "", "Kiện", "Thành phẩm" });
    anRows.Add(new[] { "VRHLPDXXTAM003140IQF2", "Tôm PD tạm", "31/40", "26.12.045-03/12", "KHÁCH NỘI ĐỊA A", "18", "5", "", "Kiện", "Tạm" });
    anRows.Add(new[] { "VRHLPDXXTAM004150IQF2", "Tôm PD tạm", "41/50", "26.12.045", "KHÁCH NỘI ĐỊA A", "6", "5", "", "Kiện", "Tạm" });
    var anArr = new System.Text.Json.Nodes.JsonArray(anRows.Select(r => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject(r.Select((v, i) => new KeyValuePair<string, System.Text.Json.Nodes.JsonNode?>("c" + i, v)))).ToArray());
    var anMeta = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(hd.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["fileName"] = "TON KHO 18.12.xlsx", ["dataDate"] = "18/12/2026" };
    s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["LoadData"] = anArr, ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + anMeta.ToJsonString() }) });

    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m13"); P(40);
    var top = hw.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    top.SelectedIndex = 1; P(20);
    var cg = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.CargoView>().First(x => x.IsEffectivelyVisible);
    Check(KhoLanh.App.Controls.LoaiPhieuMenu.CacLoai.Contains("cargotp"), "menu loại phiếu có «Thành phẩm»");
    var prof = KhoLanh.Core.PhieuKho.CargoCore.Profiles.Single(p => p.Tp);
    var sw = (Task)T.GetMethod("SwitchProfile", bf)!.Invoke(cg, new object[] { prof })!; for (var i = 0; i < 200 && !sw.IsCompleted; i++) P(1); P(20);
    var nt = (Task)T.GetMethod("NewCont", bf)!.Invoke(cg, null)!; for (var i = 0; i < 100 && !nt.IsCompleted; i++) P(1); P(20);
    var cur = (KhoLanh.Core.PhieuKho.CargoRec)T.GetField("_cur", bf)!.GetValue(cg)!;
    cur.Ngay = "2026-12-18"; cur.NguoiNhan = "Khách nội địa A (0903 000 000)"; cur.ContXe = "51C-123.45"; cur.Seal = "SL-889900";
    var b0 = cur.Blocks[0]; b0.TpSrc.Add("26.12.045");
    var msg = (string)T.GetMethod("Pull", bf)!.Invoke(cg, new object[] { b0 })!;
    Console.WriteLine("[cargotp453] " + msg);
    Console.WriteLine("[cargotp453] tồn thành phẩm: " + string.Join(", ", s.Cargo.TpStock.GroupBy(x => x.Nhom).Select(x => x.Key + " " + x.Count())) + " · mọi dòng: " + string.Join(", ", s.Cargo.StockRows.Select(x => x.Nhom)));
    Check(KhoLanh.Core.PhieuKho.CargoTp.Kien(b0) == 365, "lấy đủ 365 kiện của LSX 26.12.045 (không lấy LSX khác)");
    var tam = new KhoLanh.Core.PhieuKho.CargoBlock { Loai = KhoLanh.Core.PhieuKho.CargoTp.LoaiTpTam, Id = "bt" }; tam.TpSrc.Add("26.12.045");
    T.GetMethod("Pull", bf)!.Invoke(cg, new object[] { tam }); cur.Blocks.Add(tam);
    cur.Blocks.Add(new KhoLanh.Core.PhieuKho.CargoBlock { Loai = "ks", Id = "bk", Ten = "HLSO", Lines = new() { new KhoLanh.Core.PhieuKho.CargoLine { Loai = "BTP", Sn = "0040-6", Lo = "22.11.26 L16", KsTay = "3", Dai = new() { ["1"] = "20" } } } });
    T.GetField("_dirty", bf)!.SetValue(cg, true);
    T.GetMethod("ShowEditor", bf)!.Invoke(cg, null); P(25);
    var g = cg.TpGrids;
    Check(g is not null, "mục Thành phẩm có 2 bảng (Tổng theo size + Cargo theo date)");
    if (g is { } gg)
    {
        Console.WriteLine("[cargotp453] Tổng theo size: " + string.Join(" | ", Enumerable.Range(0, gg.Sizes.RowCount).Select(r => string.Join(" · ", gg.Sizes.Row(r)))));
        gg.Sizes.Set(0, 5, "120"); P(15);
        gg.Sizes.Set(2, 5, "90"); P(15);
        var it = KhoLanh.Core.PhieuKho.CargoTp.Items(b0);
        Check(it[0].Kien == 120 && b0.TpLines.Where(l => l.Key == it[0].Key).Select(l => l.Kien).SequenceEqual(new double[] { 40, 60, 20 }), "sửa Tổng xuất 31/40 = 120 → bớt 15 ở date mới nhất (09/12)");
        Check(it[2].Thieu == 15, "51/60 gõ 90 > tồn 75 → báo thiếu 15");
        var g2 = cg.TpGrids!.Value;
        Console.WriteLine("[cargotp453] Cargo theo date: " + string.Join(" | ", Enumerable.Range(0, g2.Dates.RowCount).Select(r => string.Join(" · ", g2.Dates.Row(r).Take(7)))));
    }
    Snap(hw, "453a-cargo-thanh-pham");
    T.GetField("_openBlock", bf)!.SetValue(cg, 2); T.GetMethod("ShowMain", bf)!.Invoke(cg, null); P(20);
    Snap(hw, "453b-cont-hon-hop-btp");
    var prev = (Avalonia.Controls.Primitives.ToggleButton)T.GetField("_previewBtn", bf)!.GetValue(cg)!;
    prev.IsChecked = true; P(20);
    Snap(hw, "453c-xem-truoc-phieu");
    prev.IsChecked = false; P(10);
    var d = KhoLanh.Core.PhieuKho.CargoTp.Build(s.Cargo.Cfg, cur, s.Cargo.Ks);
    Console.WriteLine($"[cargotp453] cont: {d.Kien} kiện · {d.Kg} kg · lỗi {d.Problems.Count} · cảnh báo: {string.Join(" / ", d.Warnings)}");
    Check(d.Kien == 350 + 24 + 20, "tổng cont = 350 thành phẩm + 24 TP tạm + 20 BTP");
    var path = Path.Combine(outDir, "453-cargo-thanh-pham.xlsx");
    try { s.Cargo.Export(prof, cur, path); } catch (Exception ex) { Console.WriteLine("[cargotp453] xuất Excel lỗi: " + ex.Message); }
    if (File.Exists(path))
    {
        using var wb = new ClosedXML.Excel.XLWorkbook(path);
        Check(wb.Worksheets.Select(w => w.Name).SequenceEqual(new[] { "Cargo", "Phiếu xuất kho" }), "Excel có 2 sheet Cargo + Phiếu xuất kho");
        Console.WriteLine("[cargotp453] Cargo: " + string.Join(" | ", wb.Worksheet("Cargo").RowsUsed().Take(14).Select(r => string.Join(" · ", r.Cells(1, 9).Select(c => c.GetFormattedString()).Where(x => x.Length > 0)))));
    }
    else Check(false, "xuất được file Excel");
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (cargotp453) — ĐẠT: " : "Xong (cargotp453) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.154: SHOTS_ONLY=v250 — module Công cụ có tab "Đã lưu" + ô tích "Tự lưu file vào Lưu trữ cá nhân": xuất file → vào danh sách; tích → chép vào Lưu trữ cá nhân. Thoát mã 1 nếu hỏng.
// 1.172: SHOTS_ONLY=v251 — chọn 1 phiếu trong danh sách bên trái của NXT Bột/Sốt không được báo lỗi "Cannot change source while update is in progress"
// (SelectionChanged của danh sách nổi lên TabControl cha → bị hiểu nhầm là đổi tab → Reload() gán lại ItemsSource giữa lúc danh sách đang xử lý chọn). Thoát mã 1 nếu hỏng.
// 1.378: SHOTS_ONLY=v378 — xem trước khi nạp file: Báo cáo rã đông (cột Net đổi tên lạ → không đoán, hỏi chọn cột) · NXT Bột/Sốt (tên cột đồng nghĩa, cột bỏ qua, Loại lạ = dòng lỗi). Sai → thoát mã 1.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v378")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v378] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    List<string> Texts(Window w) => w.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text ?? "").ToList();
    string Xlsx(string name, string[] h, params object[][] rows)
    {
        var path = Path.Combine(data, name);
        using var wb = new ClosedXML.Excel.XLWorkbook(); var ws = wb.AddWorksheet("S");
        for (var i = 0; i < h.Length; i++) ws.Cell(1, i + 1).Value = h[i];
        for (var r = 0; r < rows.Length; r++) for (var c = 0; c < rows[r].Length; c++)
            ws.Cell(r + 2, c + 1).Value = rows[r][c] switch { DateTime t => t, double d => d, int n => n, var o => o?.ToString() ?? "" };
        wb.SaveAs(path); return path;
    }
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show(); P();
    // --- Rã đông
    var rdPath = Xlsx("ra-dong-doi-ten.xlsx", new[] { "Mã hàng", "Tên hàng", "Ngày SX", "Ngày chứng từ", "Số kiện", "KG xuất" },
        new object[] { "TPC-VRHLBTNXECR003140IME1", "Tôm", new DateTime(2026, 10, 1), new DateTime(2026, 12, 1), 10, 108.0 },
        new object[] { "VRHLBTNXXXTGS0010IME1", "Tôm", new DateTime(2026, 10, 2), new DateTime(2026, 12, 1), 3, 36.0 });
    w.Navigate("m4"); P(40);
    var rv = w.PageHost.Content!;
    var t1 = (Task)rv.GetType().GetMethod("DocCoXemTruoc", bf)!.Invoke(rv, new object[] { rdPath, false, false })!; P(40);
    var d1 = w.OwnedWindows.LastOrDefault();
    if (d1 is null) Bad("rã đông: không mở hộp xem trước");
    else
    {
        var tx = Texts(d1);
        if (!tx.Any(x => x == "Ngày chứng từ")) Bad("rã đông: cột Ngày không phải «Ngày chứng từ»");
        if (!tx.Any(x => x.Contains("CHƯA NHẬN"))) Bad("rã đông: không báo thiếu cột Net");
        var go = d1.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Content as string == "Nạp");
        if (go is null || go.IsEnabled) Bad("rã đông: nút Nạp phải bị khóa khi chưa có cột Net");
        Snap(d1, "v378-ra-dong-xem-truoc");
        d1.Close(); for (var i = 0; i < 40 && !t1.IsCompleted; i++) P(1);
    }
    {   // 1.530: file tổng nhiều loại chứng từ → chỉ lấy Xuất xả
        var ngay = new DateTime(2026, 12, 31);
        var p530 = Xlsx("nhap-xuat-trong-ngay.xlsx", new[] { "Loại chứng từ", "Mã hàng", "Tên hàng", "Số lượng", "Ngày chứng từ", "Trọng lượng", "Net" },
            new object[] { "Xuất thay bao bì", "TPC-VBTOITPE2SF251620JRA1", "Tôm", 4, ngay, 9, 36 }, new object[] { "Xuất thay bao bì", "TPC-VBTOITPE2SF252125JRA1", "Tôm", 4, ngay, 9, 36 },
            new object[] { "Xuất xả_x000d_\n", "TPC-VRHOITNXXXR000170JPA1", "Tôm", 150, ngay, 8, 1200 }, new object[] { "Xuất xả_x000d_\n", "TPC-VRHLBTNXAIR003140JAE1", "Tôm", 75, ngay, 12, 900 });
        var t530 = (Task)rv.GetType().GetMethod("DocCoXemTruoc", bf)!.Invoke(rv, new object[] { p530, false, false })!; P(40);
        var d530 = w.OwnedWindows.LastOrDefault();
        if (d530 is null) Bad("rã đông 1.530: không mở hộp xem trước");
        else
        {
            if (!Texts(d530).Any(x => x.Contains("lấy 2 dòng; bỏ qua Xuất thay bao bì (2 dòng)"))) Bad("rã đông 1.530: không ghi loại đã lấy / bỏ qua");
            Snap(d530, "530-ra-dong-xuat-xa");
            d530.Close(); for (var i = 0; i < 40 && !t530.IsCompleted; i++) P(1);
        }
    }
    // --- NXT Bột/Sốt
    s.SoKho.Load();
    var skPath = Xlsx("so-kho-doi-ten.xlsx", new[] { "Ngày CT", "Loại phiếu", "Vị trí", "Mã hàng (Code)", "Số lượng (kiện)", "Tổng Net", "Người nhận" },
        new object[] { "01/12/2026", "Nhập", "A1", "BOT-01", 10, 250.0, "An" },
        new object[] { "02/12/2026", "Xuất bán", "A1", "BOT-01", 2, 50.0, "Bình" });
    w.Navigate("m3sk"); P(40);
    var skTabs = w.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    var tabSc = skTabs.Items.OfType<TabItem>().FirstOrDefault(t => (t.Header as string ?? "").StartsWith("Sổ cái"));
    if (tabSc is not null) { skTabs.SelectedItem = tabSc; P(20); }
    var sc = tabSc?.Content as Control ?? w.PageHost.GetVisualDescendants().FirstOrDefault(c => c.GetType().Name == "SoCaiPanel");
    if (sc is null) Bad("NXT: không thấy panel Sổ cái");
    else
    {
        var nd = s.SoKho.DocFile(skPath, "nhap");
        var t2 = (Task)sc.GetType().GetMethod("XemTruoc", bf)!.Invoke(sc, new object[] { nd })!; P(40);
        var d2 = w.OwnedWindows.LastOrDefault();
        if (d2 is null) Bad("NXT: không mở hộp xem trước");
        else
        {
            var tx = Texts(d2);
            if (!tx.Any(x => x.Contains("Người nhận"))) Bad("NXT: không liệt kê cột bỏ qua");
            if (!tx.Any(x => x.Contains("Xuất bán"))) Bad("NXT: không báo Loại lạ");
            if (!tx.Any(x => x.Contains("Mã hàng ← “Mã hàng (Code)”"))) Bad("NXT: không nhận «Mã hàng (Code)»");
            var go = d2.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string ?? "").StartsWith("Nạp "));
            if (go is null || go.IsEnabled) Bad("NXT: nút Nạp phải bị khóa khi còn dòng lỗi");
            Snap(d2, "v378-nxt-xem-truoc");
            d2.Close(); for (var i = 0; i < 40 && !t2.IsCompleted; i++) P(1);
        }
    }
    w.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v378) — ĐẠT: " : "Xong (v378) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v251")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v251] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.SoKho.Load();
    var sk0 = new List<KhoLanh.Core.SoKho.SkLine>();
    for (var i = 0; i < 6; i++) sk0.Add(new() { Id = "q" + i, Loai = "nhap", Ngay = $"2026-11-{1 + i / 3:00}", ChungTu = "NL-" + i / 3, ViTri = "K1", MaHang = "BOT" + i, Size = "25kg", SoLuong = 10 + i, Net = 25 * (10 + i) });
    s.SoKho.SavePhieu(sk0, null, "nhap", "v251");
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show(); P();
    w.Navigate("m3sk"); P(40);
    var lb = w.PageHost.GetVisualDescendants().OfType<ListBox>().FirstOrDefault(l => l.IsEffectivelyVisible && l.ItemCount >= 2);
    if (lb is null) Bad("không thấy danh sách phiếu");
    else
        foreach (var idx in new[] { 0, 1, 0 })
        {
            try { lb.SelectedIndex = idx; P(10); } catch (Exception ex) { Bad($"chọn phiếu {idx}: {ex.GetType().Name}: {ex.Message}"); }
        }
    Snap(w, "v251-nxt-chon-phieu");
    w.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v251) — ĐẠT: " : "Xong (v251) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.175: SHOTS_ONLY=v253 — Kết quả kháng sinh › Tôm nhập khẩu: nạp phiếu (dữ liệu giả giống phiếu MNSF-155 có 2 mẫu nhiễm), gõ "TP143 size 31/35" → thẻ kết quả, danh sách + các mẫu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v253")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v253] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.KhangSinh.Load();
    string[] ky = { "enro", "cipro", "oxy", "doxy", "sulfo", "aoz", "cap" };
    KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.Phieu MkPhieu(string so, string inv, string ct, string tp, params (string size, int n, int bad)[] sizes)
    {
        var ph = new KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.Phieu { File = so + ".pdf", So = so, Date = "2024-11-19", Country = "Ấn Độ", Invoice = inv, Contract = ct, Tp = tp };
        var stt = 0;
        foreach (var (size, n, bad) in sizes)
            for (var i = 1; i <= n; i++)
            {
                stt++; var isBad = i > n - bad;
                var m = new KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.Mau { Stt = stt, Ten = "Tôm HLSO " + size + " nhập khẩu", NgayNhap = "2024-11-18", Kien = 50,
                    Kq = isBad ? "ĐẠT NHẬT, ASC-A,B, MỸ, HQ" : "ĐẠT MKS", DatTinh = isBad ? "10.N-AS2-M-H" : "23.MKS", GhiChu = isBad ? "Doxy: 7,52" : "" };
                foreach (var k in ky) m.Inputs[k] = isBad && k == "doxy" ? "7,52" : "ND";
                ph.Mau.Add(m);
            }
        return ph;
    }
    s.KhangSinh.ImportNhapKhau(new[] { MkPhieu("19/KS 11", "MNSF-155/2024-25", "TP-143/24-MAA", "143", ("31/35", 30, 2)), MkPhieu("02/KS 11", "000086452", "TR3007-05", "", ("41/50", 33, 0)), MkPhieu("11/KS 02", "F37AQ25111000208", "TP-219/24-ITC", "219", ("31/40", 16, 0), ("51/60", 6, 0)) });
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show(); P();
    w.Navigate("m10"); P(40);
    var tabs = w.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.IsEffectivelyVisible && t.Items.OfType<TabItem>().Any(i => (i.Header as string) == "Tôm nhập khẩu"));
    tabs.SelectedIndex = 6; P(30);
    var box = w.PageHost.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => (t.PlaceholderText ?? "").StartsWith("Tìm — VD: TP143"));
    if (box is null) Bad("không thấy ô tìm Tôm nhập khẩu");
    else
    {
        P(20); Snap(w, "v253-tom-nhap-khau-danh-sach");
        box.Text = "TP143 size 31/35"; for (var i = 0; i < 30; i++) P(5);
        var texts = w.PageHost.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        if (!texts.Any(t => t.Contains("mẫu nhiễm 10.N-AS2-M-H") && t.Contains("28 mẫu 23.MKS"))) Bad("thẻ kết quả không nói 28 mẫu đạt + 2 mẫu nhiễm: " + string.Join(" | ", texts.Where(t => t.Contains("mẫu"))));
        if (!texts.Any(t => t.Contains("Doxy 7,52") && t.Contains("Doxy 7,52"))) Bad("thẻ không ghi chỉ tiêu nhiễm");
        Snap(w, "v253-tom-nhap-khau-tp143-size-31-35");
        box.Text = "TP219 size 31/40"; for (var i = 0; i < 30; i++) P(5);
        texts = w.PageHost.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        if (!texts.Any(t => t.Contains("16/16 mẫu 23.MKS"))) Bad("TP219 31/40 phải 16/16 mẫu 23.MKS");
        box.Text = "TP219 size 99/99"; for (var i = 0; i < 30; i++) P(5);
        texts = w.PageHost.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? "").ToList();
        if (!texts.Any(t => t.Contains("chỉ có Size 31/40, 51/60"))) Bad("không gợi ý Size có trong TP219");
    }
    // 1.182: nạp NHIỀU file cùng lúc (ảnh người dùng: hộp xác nhận cao hơn màn hình, khuất nút) + mẫu "Ngày 02.02, 60 kiện, Mẫu N :" không ghi Size
    var many = new List<KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.Phieu>();
    for (var i = 0; i < 12; i++) many.Add(MkPhieu($"{i + 1:00}/KS 0{i % 9 + 1}", $"F37AQ2611100{i:0000}", $"TP-{230 + i}/25-ITC", (230 + i).ToString(), ("31/40", 28, i == 3 ? 1 : 0)));
    foreach (var j in new[] { 29, 30, 31, 32 })
        many[0].Mau.Add(new KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.Mau { Stt = j, Ten = $"Ngày 02.02, 60 kiện, Mẫu {j} :", Kien = 60, Kq = "ĐẠT MKS", DatTinh = "23.MKS", Inputs = ky.ToDictionary(k => k, _ => "ND") });
    KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.FillMissingSize(many[0]);
    KhoLanh.Core.KhangSinh.KhangSinhNhapKhau.Check(many[0]);
    if (many[0].BySize().Count != 1) Bad("mẫu \"Ngày 02.02 …\" vẫn tách thành Size riêng");
    var ksv = w.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.KhangSinhView>().First();
    var pend = ksv.NkConfirm(many); P(40);
    var dlg = KhoLanh.App.Views.KhangSinhView.LastNkDialog;
    if (dlg is null) Bad("không mở hộp xác nhận nạp");
    else
    {
        Snap(dlg, "v253-nap-nhieu-file-tom-nhap-khau");
        var napBtn = dlg.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string ?? KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").StartsWith("Nạp"));
        var gridNk = dlg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().FirstOrDefault();
        Console.WriteLine($"[v253] hộp nạp nhiều file: {dlg.Bounds.Width:0}×{dlg.Bounds.Height:0}, bảng {gridNk?.Model.RowCount} dòng, nút Nạp {(napBtn is null ? "KHÔNG THẤY" : napBtn.TranslatePoint(new Point(0, napBtn.Bounds.Height), dlg)?.Y.ToString("0"))}");
        if (dlg.Bounds.Height > 768) Bad("hộp xác nhận cao hơn màn hình 768");
        if (napBtn is null || (napBtn.TranslatePoint(new Point(0, napBtn.Bounds.Height), dlg)?.Y ?? 9999) > dlg.Bounds.Height) Bad("nút Nạp nằm ngoài hộp");
        if (gridNk?.Model.RowCount != 12) Bad($"bảng phải 12 dòng (mỗi Size 1 dòng), có {gridNk?.Model.RowCount}");
        // 1.183: kiểm soát trước khi nạp — tình trạng, duyệt, sửa ô, dòng đỏ không nạp được
        if (gridNk is not null)
        {
            var tt = Enumerable.Range(0, gridNk.Model.RowCount).Select(r => gridNk.Model.Get(r, 0)).ToList();
            Console.WriteLine($"[v255] tình trạng: {tt.Count(x => x.StartsWith("✔"))} xanh · {tt.Count(x => x.StartsWith("⚠"))} vàng · {tt.Count(x => x.StartsWith("✖"))} đỏ; đã tích {gridNk.CheckedRows.Count}");
            if (gridNk.CheckedRows.Count == 0) Bad("dòng đọc đủ phải được tích sẵn");
            // sửa ô INVOICE dòng 1 → ghi nhận ô đã sửa, tình trạng đỏ khi xóa INVOICE
            var inv0 = gridNk.Model.Get(1, 5);
            gridNk.Model.Set(1, 5, ""); P(20);
            if (!gridNk.Model.Get(1, 0).StartsWith("✖")) Bad("xóa INVOICE phải thành đỏ, có: " + gridNk.Model.Get(1, 0));
            gridNk.SetChecked(new[] { 1 }, true); P(10);
            if (gridNk.CheckedRows.Contains(1)) Bad("dòng đỏ không được tích");
            gridNk.Model.Set(1, 5, "INV-SUA-TAY"); P(20);
            if (gridNk.Model.Get(1, 0).StartsWith("✖")) Bad("điền INVOICE xong không còn đỏ");
            Snap(dlg, "v255-nap-tom-nhap-khau-kiem-soat");
        }
        dlg.Close(); P(10);
    }
    if (!pend.IsCompleted || pend.Result is not null) Bad("đóng hộp phải trả về không nạp");
    // 1.524: nạp Excel ngay ở tab Tôm nhập khẩu
    box!.Text = ""; tabs.SelectedIndex = 6; for (var i = 0; i < 20; i++) P(3);
    var napX = w.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && (b.Content as string ?? KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Contains("Nạp Excel"));
    if (napX is null) Bad("tab Tôm nhập khẩu không thấy nút Nạp Excel");
    Snap(w, "v523-tom-nhap-khau-nut-nap-excel");
    var fx = Path.Combine(Path.GetTempPath(), "tom-nhap-khau-523.xlsx");
    KhoLanh.Core.KhangSinh.KhangSinhNhapKhauExcel.GhiMau(fx);
    using (var wbx = new ClosedXML.Excel.XLWorkbook(fx))
    {
        var dich = wbx.Worksheet("Tôm nhập khẩu");
        for (var i = 0; i < 6; i++) { wbx.Worksheet("Hướng dẫn").Range("A2:V2").CopyTo(dich.Cell(i + 2, 1)); dich.Cell(i + 2, 10).Value = i % 3 + 1; if (i > 2) { dich.Cell(i + 2, 1).Value = ""; dich.Cell(i + 2, 4).Value = "INV-002/2026"; dich.Cell(i + 2, 6).Value = ""; } }
        dich.Cell(3, 18).Value = 0.11; wbx.Save();
    }
    KhoLanh.App.Views.KhangSinhView.LastNkDialog = null;
    var napTask = ksv.NkLoadExcel(fx); for (var i = 0; i < 200 && KhoLanh.App.Views.KhangSinhView.LastNkDialog is null; i++) P(2); P(30);
    var dx = KhoLanh.App.Views.KhangSinhView.LastNkDialog;
    if (dx is null) Bad("nạp Excel không mở hộp xác nhận");
    else
    {
        var gx = dx.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        if (gx.Model.RowCount != 2 || !gx.Model.Get(0, 0).StartsWith("✔") || !gx.Model.Get(1, 0).StartsWith("⚠")) Bad($"hộp xác nhận Excel: {gx.Model.RowCount} dòng, {gx.Model.Get(0, 0)} / {gx.Model.Get(1, 0)}");
        gx.SetChecked(new[] { 0, 1 }, true); P(10);
        Snap(dx, "v523-tom-nhap-khau-xac-nhan-excel");
        var truoc = s.KhangSinh.NhapKhau.Count;
        dx.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string ?? KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").StartsWith("Nạp")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 100 && s.KhangSinh.NhapKhau.Count < truoc + 2; i++) P(2); P(20);
        if (s.KhangSinh.NhapKhau.Count != truoc + 2) Bad($"nạp Excel: {truoc} → {s.KhangSinh.NhapKhau.Count} dòng, phải thêm 2");
        w.OwnedWindows.LastOrDefault()?.Close(); P(20);
        Snap(w, "v523-tom-nhap-khau-sau-nap");
    }
    // Hộp thông báo chữ dài: phần chữ cuộn, nút Đóng không bị đẩy khuất
    var msg = KhoLanh.App.Ui.Message(w, string.Join("\n", Enumerable.Range(1, 80).Select(i => $"Dòng thông báo dài số {i}"))); P(30);
    var mw = w.OwnedWindows.LastOrDefault();
    if (mw is null) Bad("không mở hộp thông báo dài");
    else
    {
        Snap(mw, "v253-thong-bao-dai-cuon");
        Console.WriteLine($"[v253] hộp thông báo 80 dòng cao {mw.Bounds.Height:0}");
        if (mw.Bounds.Height > 640) Bad("hộp thông báo chữ dài vẫn cao hơn 640");
        mw.Close(); P(10);
    }
    w.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v253) — ĐẠT: " : "Xong (v253) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.177: SHOTS_ONLY=v254 — Vị Trí Bột 2 ngăn: ngăn NXT (đưa từ sổ kho) + ngăn Excel (nạp file, nhận diện cột Vị trí / Mã bột / Số lượng), công tắc, cột Nguồn, đối chiếu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v254")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v254] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var v = s.Vtb; v.Load();
    v.Push(new List<KhoLanh.Core.SoKho.VtbService.PushRow> { new("A.13.5.4", "BE6FD", "25kg", 30, 750), new("A.13.5.5", "WBC1", "", 12, 300) }, "2026-11-27");
    var aoa = new List<IReadOnlyList<object?>> { new object?[] { "NGÀY:", new DateTime(2026, 11, 7) }, new object?[] { "STT", "Vị trí", "Mã bột", "Số lượng", "Ghi chú lạ" },
        new object?[] { 1, "A.13.5.4", "BE6FD", 8.0, "" }, new object?[] { 2, "A.13.6.1", "WBC1", 30.0, "" }, new object?[] { 3, "A.13.6.2", "WBC1", 0.0, "" } };
    var p = KhoLanh.Core.SoKho.VtbService.ParseSheet(aoa, "VỊ TRÍ BỘT", true);
    if (!p.Ok || p.Rows.Count != 2) Bad("không nhận diện cột Vị trí / Mã bột / Số lượng");
    else v.LoadExcel(p, "VỊ TRÍ BỘT.xlsx");
    if (v.Overlaps().Count != 1) Bad("đối chiếu không thấy dòng trùng");
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show(); P();
    w.Navigate("m1vtb"); P(40);
    Snap(w, "v254-vi-tri-bot-2-ngan");
    var cb = w.PageHost.GetVisualDescendants().OfType<CheckBox>().Where(c => c.IsEffectivelyVisible).ToList();
    if (cb.Count < 2) Bad("không thấy 2 công tắc ngăn");
    w.Navigate("m3sk"); P(40);
    var tabs = w.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.IsEffectivelyVisible);
    tabs.SelectedIndex = 3; P(30);
    if (!w.PageHost.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("Nạp Excel Vị Trí Bột")))) Console.WriteLine("[v254] nút nạp Excel nằm trong ⋯ Thêm hoặc không hiện — xem ảnh");
    Snap(w, "v254-nxt-ton-kho");
    w.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v254) — ĐẠT: " : "Xong (v254) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.174: SHOTS_ONLY=v252 — NXT Bột/Sốt › Phiếu xuất: "Chọn hàng từ tồn…" mở bảng tồn theo lô, tích dòng → SL = tồn, Xong → dòng vào phiếu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v252")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v252] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.SoKho.Load();
    var sk0 = new List<KhoLanh.Core.SoKho.SkLine>();
    for (var i = 0; i < 6; i++) sk0.Add(new() { Id = "q" + i, Loai = "nhap", Ngay = "2026-11-01", ChungTu = "NL-1", ViTri = "K1", MaHang = "BOT" + i, Size = "25kg", SoLuong = 10 + i, Net = 25 * (10 + i) });
    s.SoKho.SavePhieu(sk0, null, "nhap", "v252");
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show(); P();
    w.Navigate("m3sk"); P(40);
    var tabs = w.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.IsEffectivelyVisible);
    tabs.SelectedIndex = 1; P(20);
    var btn = w.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && b.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("Chọn hàng từ tồn")));
    if (btn is null) { Bad("không thấy nút Chọn hàng từ tồn"); }
    else
    {
        btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(40);
        var dlg = w.OwnedWindows.LastOrDefault();
        var grid = dlg?.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().FirstOrDefault();
        if (dlg is null || grid is null) Bad("không mở được cửa sổ chọn hàng");
        else
        {
            grid.SetChecked(new[] { 0, 2 }, true); P(10);
            if (grid.Model.Get(0, 8) != "10" || grid.Model.Get(2, 8) != "12") Bad($"tích dòng không điền SL: '{grid.Model.Get(0, 8)}' / '{grid.Model.Get(2, 8)}'");
            Snap(dlg, "v252-nxt-chon-hang-xuat");
            dlg.Close(); P(40);
            var g2 = w.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).ToList();
            if (!g2.Any(x => x.Model.ColCount > 1 && Enumerable.Range(0, x.Model.RowCount).Count(r => x.Model.Get(r, 1).StartsWith("BOT")) == 2)) Bad("2 lô đã chọn không vào dòng phiếu");
        }
    }
    Snap(w, "v252-nxt-phieu-xuat");
    w.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v252) — ĐẠT: " : "Xong (v252) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v250")
{
    var ok = true; void Bad(string m) { Console.WriteLine("[v250] LỖI: " + m); ok = false; }
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var tmpd = Path.Combine(Path.GetTempPath(), "kl-v250-" + Guid.NewGuid().ToString("N")); Directory.CreateDirectory(tmpd);
    var f1 = Path.Combine(tmpd, "Hop-dong-ban-scan.pdf"); File.WriteAllText(f1, "pdf");
    var f2 = Path.Combine(tmpd, "Anh-trang-1.jpg"); File.WriteAllText(f2, "jpg");
    var cw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; cw.Show(); P();
    cw.Navigate("m15"); P(40);
    KhoLanh.App.Controls.CongCuFiles.Exported(cw, "Scan tài liệu", f1); P(10);
    var tabs = cw.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => (i.Header as string) == "Đã lưu"));
    tabs.SelectedIndex = 1; P(40);
    var box = cw.PageHost.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => (c.Content as string)?.StartsWith("Tự lưu file") == true);
    if (box is null) Bad("không có ô tích tự lưu"); else { box.IsChecked = true; P(10); }
    if (!s.CongCuFiles.SyncOn) Bad("ô tích không được nhớ");
    KhoLanh.App.Controls.CongCuFiles.Exported(cw, "Scan tài liệu", f2); P(10);
    for (var i = 0; i < 100 && s.CongCuFiles.List("Scan tài liệu").Count(f => f.Sync != "") == 0; i++) P(5);
    var l = s.CongCuFiles.List("Scan tài liệu");
    Console.WriteLine("[v250] " + string.Join(" | ", l.Select(f => f.Name + ":" + f.Sync + ":" + f.Note)));
    if (l.Count != 2) Bad("danh sách đã lưu phải có 2 mục"); else if (l.First(f => f.Path == f2).Sync == "") Bad("file xuất sau khi tích chưa đồng bộ");
    // 1.158: tài liệu scan lưu để sửa tiếp hiện chung trong tab Đã lưu (bỏ hộp "Tài liệu đã lưu"); Mở → về tab Làm việc với đúng tài liệu
    var px = new KhoLanh.Core.Scan.RgbaImage(40, 60); Array.Fill(px.Px, (byte)230);
    var sd = new KhoLanh.Core.Scan.ScanDoc { Id = KhoLanh.Core.Scan.ScanStore.NewId(), Name = "XX 26.11" };
    sd.Pages.Add(new KhoLanh.Core.Scan.ScanPage { Source = KhoLanh.App.Controls.ScanImaging.EncodeJpeg(px) });
    s.Scan.Save(sd); KhoLanh.App.Controls.CongCuFiles.Notify(); P(20);
    if (cw.PageHost.GetVisualDescendants().OfType<Button>().Any(b2 => KhoLanh.App.Controls.Icon.TextOf(b2.Content) == "Tài liệu đã lưu")) Bad("còn nút “Tài liệu đã lưu”");
    var dg = tabs.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(g => g.IsEffectivelyVisible);
    var rows = Enumerable.Range(0, dg.Model.RowCount).Select(r => dg.Model.Get(r, 0)).ToList();
    Console.WriteLine("[v250] Đã lưu: " + string.Join(" | ", rows));
    if (rows.Count != 3 || rows[0] != "XX 26.11") Bad("tab Đã lưu phải có tài liệu scan XX 26.11 (đầu bảng) + 2 file");
    P(20); Snap(cw, "v250-scan-da-luu");
    dg.Select(0, 0); P(5);
    var openBtn = tabs.GetVisualDescendants().OfType<Button>().First(b2 => KhoLanh.App.Controls.Icon.TextOf(b2.Content) == "Mở file" && b2.IsEffectivelyVisible);
    openBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(40);
    var nameBox = cw.PageHost.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Text == "XX 26.11");
    if (tabs.SelectedIndex != 0 || nameBox is null) Bad($"Mở tài liệu scan phải về tab Làm việc với tên XX 26.11 (tab {tabs.SelectedIndex}, ô tên {(nameBox is null ? "không thấy" : "ok")})");
    P(20); Snap(cw, "v250-scan-mo-tai-lieu");
    foreach (var (k, hd) in new[] { ("m14", "4  Đã lưu"), ("m21", "Đã lưu"), ("m22", "Đã lưu") })
    {
        cw.Navigate(k); P(40);
        if (!cw.PageHost.GetVisualDescendants().OfType<TabItem>().Any(i => (i.Header as string) == hd)) Bad("module " + k + " thiếu tab Đã lưu");
    }
    cw.Close(); s.Lan.Dispose(); try { Directory.Delete(tmpd, true); } catch { }
    Console.WriteLine((ok ? "Xong (v250) — ĐẠT: " : "Xong (v250) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.149: SHOTS_ONLY=v249 — cỡ chữ 90–130 %: thanh menu (44px) phải nằm đúng mép trên cửa sổ, không bị đẩy lên / cắt, ở mọi màn hình. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v249")
{
    var ok = true;
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var zw = new MainWindow { Width = int.Parse(Environment.GetEnvironmentVariable("WIN_W") ?? "1366"), Height = int.Parse(Environment.GetEnvironmentVariable("WIN_H") ?? "768"), WindowState = WindowState.Normal }; zw.Show(); P();
    var keys = new[] { "lx", "m6", "m13", "m1", "m2", "m3sk", "m8", "m4", "m5", "m9", "m3", "m3dm", "m12", "m11", "m14", "m15", "ghichu", "julian", "m19", "m21", "m22", "users", "ketnoi", "dongbo", "capnhat", "troly" };
    if (Environment.GetEnvironmentVariable("SMALL_KEYS") is { Length: > 0 } zk) keys = zk.Split(',');
    var scales = (Environment.GetEnvironmentVariable("ZOOMS") ?? "1,1.1,1.2,1.3").Split(',').Select(x => double.Parse(x, System.Globalization.CultureInfo.InvariantCulture)).ToArray();
    foreach (var sc in scales)
    {
        AppTheme.Apply(AppTheme.Current, sc); zw.GetType().GetMethod("ApplyZoom", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(zw, null); P(10);
        foreach (var k in keys)
        {
            zw.Navigate(k); P(40);
            var tcs = zw.PageHost.GetVisualDescendants().OfType<TabControl>().Where(x => x.IsEffectivelyVisible).Take(1).ToList();
            for (var t = 0; t < Math.Max(1, tcs.Count > 0 ? tcs[0].ItemCount : 1); t++)
            {
                if (tcs.Count > 0) { tcs[0].SelectedIndex = t; P(20); }
                var nav = zw.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Height == 44);
                var ny = nav?.TranslatePoint(new Point(0, 0), zw)?.Y ?? 999;
                var pa = zw.PageArea.TranslatePoint(new Point(0, 0), zw)?.Y ?? 999;
                var top = zw.PageHost.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Height > 0 && c is TextBlock or Button or TextBox or ComboBox)
                    .Select(c => c.TranslatePoint(new Point(0, 0), zw)?.Y ?? 999).DefaultIfEmpty(999).Min();
                if (ny < -0.5 || pa < 43.5 * sc - 1 || top < 43.5 * sc - 1) { Console.WriteLine($"[v249] LỖI zoom {sc} {k}.{t}: menu y={ny:0.#} · trang y={pa:0.#} · nội dung y={top:0.#}"); ok = false; Snap(zw, $"v249-{sc}-{k}-{t}"); }
            }
        }
    }
    AppTheme.Apply(AppTheme.Current, 1);
    zw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v249) — ĐẠT: " : "Xong (v249) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.127: SHOTS_ONLY=v227 — In chứng từ kho › "Sửa thông tin" (InfoLine) ở 1366×768: khung không bị cắt (FlyoutPresenter mặc định MaxWidth 456),
// mọi ô + 5 cột người ký nằm trọn trong khung và trong cửa sổ, không cuộn ngang — cả 3 loại phiếu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v227")
{
    var ok = true;
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    hw.Navigate("m12"); P(60);
    var ctv = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.ChungTuView>().First();
    var kinds = ctv.GetVisualDescendants().OfType<TabControl>().First();
    for (var k = 0; k < kinds.ItemCount; k++)
    {
        kinds.SelectedIndex = k; P(40);
        var line = ctv.GetVisualDescendants().OfType<KhoLanh.App.Controls.InfoLine>().First(l => l.IsEffectivelyVisible);
        var btn = line.GetVisualDescendants().OfType<Button>().First(b => b.Flyout is not null);
        btn.Flyout!.ShowAt(btn); P(20);
        var sv = (ScrollViewer)((Flyout)btn.Flyout).Content!;
        var pres = sv.GetVisualAncestors().OfType<FlyoutPresenter>().First();
        var grid = sv.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        var gridNeed = grid.Model.Columns.Sum(c => c.Width) + 72 + 18; // cột số dòng + thanh cuộn dọc
        var kind = (kinds.Items[k] as TabItem)?.Header;
        Console.WriteLine($"[v227] {kind}: khung {pres.Bounds.Width:0}×{pres.Bounds.Height:0} · nội dung {sv.Extent.Width:0} / thấy {sv.Viewport.Width:0} · bảng người ký {grid.Bounds.Width:0} (cần ~{gridNeed:0})");
        if (pres.Bounds.Width > hw.Bounds.Width - 20) { Console.WriteLine("[v227] LỖI: khung rộng hơn cửa sổ"); ok = false; }
        if (sv.Extent.Width > sv.Viewport.Width + 1) { Console.WriteLine("[v227] LỖI: nội dung bị cắt ngang"); ok = false; }
        if (grid.Bounds.Width < gridNeed) { Console.WriteLine("[v227] LỖI: bảng người ký phải cuộn ngang"); ok = false; }
        // ghép khung vào ảnh, canh phải theo nút (BottomEdgeAlignedRight)
        Pump();
        using (var frame = hw.CaptureRenderedFrame()!)
        {
            var pt = btn.TranslatePoint(new Point(btn.Bounds.Width, btn.Bounds.Height), hw) ?? new Point(0, 0);
            var ps = new PixelSize((int)Math.Ceiling(pres.Bounds.Width), (int)Math.Ceiling(pres.Bounds.Height));
            using var pop = new Avalonia.Media.Imaging.RenderTargetBitmap(ps); pop.Render(pres);
            using var all = new Avalonia.Media.Imaging.RenderTargetBitmap(frame.PixelSize);
            using (var ctx = all.CreateDrawingContext())
            {
                ctx.DrawImage(frame, new Rect(0, 0, frame.Size.Width, frame.Size.Height));
                ctx.DrawImage(pop, new Rect(pt.X - ps.Width, pt.Y + 2, ps.Width, ps.Height));
            }
            if (pt.X - ps.Width < 0) { Console.WriteLine("[v227] LỖI: khung tràn trái"); ok = false; }
            all.Save(Path.Combine(outDir, $"v227-sua-thong-tin-{k}.png"));
        }
        btn.Flyout.Hide(); P(10);
    }
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v227) — ĐẠT: " : "Xong (v227) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.74: SHOTS_ONLY=v174 — hộp Email mở được (trước lỗi NullReference), đổi giao diện Tối → Sáng bằng hộp "Giao diện & cỡ chữ",
// màu thanh tiêu đề Windows theo giao diện. Thoát mã 1 nếu kiểm tra hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v174")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    main.Navigate("lx"); P(60);
    var tqv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    Exception? emailErr = null;
    var et = tqv.OpenEmailForTest(); P(30);
    if (et.IsFaulted) emailErr = et.Exception?.GetBaseException();
    var ew = tqv.EmailWindow;
    Console.WriteLine($"[Email] mở hộp: {(ew is not null && emailErr is null ? "được" : "LỖI " + emailErr?.Message)}");
    if (ew is null || emailErr is not null) ok = false;
    else
    {
        Snap(ew, "v174-email");
        var tabs = ew.GetVisualDescendants().OfType<TabControl>().First(); tabs.SelectedIndex = 2; P(); Snap(ew, "v174-email-cai-dat");
        ew.Close(); P(10);
    }
    // Giao diện: Tối → Sáng qua chính hộp thoại
    void ThemeTo(bool dark)
    {
        main.OpenThemeForTest(); P(20);
        var tw = main.ThemeWindow!;
        var rb = tw.GetVisualDescendants().OfType<RadioButton>().ToList();
        (dark ? rb[1] : rb[0]).IsChecked = true; P(10);
        Console.WriteLine($"[Giao diện] chọn {(dark ? "Tối" : "Sáng")} → đang {AppTheme.Current} · nền thẻ {AppTheme.Brush("#FFFFFF").Color} · thanh tiêu đề {KhoLanh.App.TitleBar.ColorsFor(main).Caption}");
        if (AppTheme.Current != (dark ? AppTheme.Mode.Dark : AppTheme.Mode.Light)) ok = false;
        // 1.78: thanh tiêu đề cửa sổ CHÍNH theo giao diện (Sáng = không bật chế độ tối → thanh trắng; Tối = thanh tối)
        if (KhoLanh.App.TitleBar.ColorsFor(main).Dark != dark) { Console.WriteLine("[Thanh tiêu đề] LỖI: cửa sổ chính không theo giao diện"); ok = false; }
        tw.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Lưu").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(20);
    }
    ThemeTo(true); Snap(main, "v174-toi");
    ThemeTo(false); Snap(main, "v174-sang");
    if (AppTheme.Brush("#FFFFFF").Color.R < 200) { Console.WriteLine("[Giao diện] LỖI: về Sáng mà nền vẫn tối"); ok = false; }
    var dlg = new Window(); var (cap, txt, dk) = KhoLanh.App.TitleBar.ColorsFor(dlg);
    Console.WriteLine($"[Thanh tiêu đề] hộp thoại (Sáng): nền {cap} chữ {txt} tối={dk} · COLORREF chính = 0x{KhoLanh.App.TitleBar.ColorRef(KhoLanh.App.TitleBar.ColorsFor(main).Caption):X6}");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v174) — ĐẠT: " : "Xong (v174) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.411: SHOTS_ONLY=xe411 — thư «Thông tin xe» tiêu đề không có LSX: hiện ở Chờ duyệt với ô chọn lịch, gán & duyệt → số cont vào lịch. Thoát mã 1 nếu hỏng.
// 1.414: SHOTS_ONLY=hieuung — đổi trang / tab / mở hộp thoại: hiện dần (Opacity 0 → 1) rồi trả lại như cũ; tắt thì hiện ngay.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "hieuung")
{
    var ok = true;
    void P(int n) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Pump(); } }
    // bộ hẹn giờ ở chế độ không màn hình chạy trễ thất thường (CI) → chờ tối đa 5 giây cho tới khi hiệu ứng tự gỡ
    void Wait(Func<bool> done) { for (var i = 0; i < 40 && !done(); i++) P(1); }
    KhoLanh.App.Motion.ForceOff = false; KhoLanh.App.Motion.Enabled = true;
    main.Navigate("m1"); var pg = main.PageHost.Content as Control;
    var o0 = pg?.Opacity ?? -1; P(3); var oMid = pg?.Opacity ?? -1; P(10); Wait(() => pg?.Transitions is null && pg?.RenderTransform is null); var o1 = pg?.Opacity ?? -1;
    Console.WriteLine($"[hieuung] trang: ngay khi mở {o0:0.00} · giữa {oMid:0.00} · sau {o1:0.00} · còn hiệu ứng={pg?.Transitions is not null} · còn dịch={pg?.RenderTransform is not null}");
    if (o0 > 0.01 || o1 < 0.999 || pg?.Transitions is not null || pg?.RenderTransform is not null) ok = false;
    // gọi 2 lần liền (trang dựng lại ngay khi đang hiện dần) — xong vẫn phải trả lại như cũ
    if (pg is not null) { KhoLanh.App.Motion.FadeIn(pg); Pump(); KhoLanh.App.Motion.FadeIn(pg); P(10); Wait(() => pg.Transitions is null && pg.RenderTransform is null); }
    Console.WriteLine($"[hieuung] gọi 2 lần liền: sau {pg?.Opacity:0.00} · còn dịch={pg?.RenderTransform is not null} · còn hiệu ứng={pg?.Transitions is not null}");
    if (pg is null || pg.Opacity < 0.999 || pg.RenderTransform is not null || pg.Transitions is not null) ok = false;
    var tc = pg?.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t.ItemCount > 1);
    if (tc is not null)
    {
        tc.SelectedIndex = 1; Pump();
        var host = tc.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().FirstOrDefault(x => x.Name == "PART_SelectedContentHost");
        var t0 = host?.Opacity ?? -1; P(20); var t1 = host?.Opacity ?? -1;
        Console.WriteLine($"[hieuung] tab: ngay khi đổi {t0:0.00} · sau {t1:0.00}");
        if (t0 > 0.01 || t1 < 0.999) ok = false;
    }
    else Console.WriteLine("[hieuung] (trang không có tab để thử)");
    var dlg = KhoLanh.App.Ui.Dialog("Thử", new TextBlock { Text = "Hộp thoại thử" }, 300); dlg.Show(); Pump();
    var d0 = (dlg.Content as Visual)?.Opacity ?? -1; P(20); var d1 = (dlg.Content as Visual)?.Opacity ?? -1; dlg.Close();
    Console.WriteLine($"[hieuung] hộp thoại: ngay khi mở {d0:0.00} · sau {d1:0.00}");
    if (d0 > 0.01 || d1 < 0.999) ok = false;
    KhoLanh.App.Motion.Enabled = false; main.Navigate("lx"); var pg2 = main.PageHost.Content as Control;
    Console.WriteLine($"[hieuung] tắt hiệu ứng: trang hiện ngay {pg2?.Opacity:0.00}");
    if ((pg2?.Opacity ?? 0) < 0.999) ok = false;
    Console.WriteLine(ok ? "[hieuung] ĐẠT" : "[hieuung] HỎNG"); Environment.Exit(ok ? 0 : 1);
}
// 1.430: SHOTS_ONLY=nap430 — hộp «Cột đã nhận» khi thêm file Excel vào trang Kiểm kê (cột khác tên được nhận theo tên đồng nghĩa) +
// hộp «Cột chưa nhận được» của Chấm công. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "nap430")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var cols = new[] { "Vị trí", "Mã hàng", "Size", "Trọng lượng", "Số lượng", "Ghi chú", "Lô", "Đặc tính" }.Select((h, i) => new KhoLanh.Core.Grid.GridColumn("c" + i, h)).ToList();
    var defs = KhoLanh.Core.Entry.EntryService.CotNapCua(cols);
    var heads = new List<string> { "STT", "VT", "Mã HH", "Tên hàng", "SL tồn", "Số lô", "Ghi chú KK" };
    var rows = new List<string[]> { new[] { "1", "TG2.E.04.2.4", "VRHL13CTRXAI0RMF0080D", "Tôm HLSO", "48", "5RO-010192", "" } };
    var auto = KhoLanh.Core.Entry.EntryService.KhopCot(heads, defs, null);
    Console.WriteLine("[nap430] tự nhận: " + string.Join(", ", defs.Select((d, i) => $"{d.Label}={(auto[i] < 0 ? "-" : heads[auto[i]])}")));
    if (auto[0] != 1 || auto[1] != 2 || auto[4] != 4 || auto[6] != 5) ok = false;
    _ = KhoLanh.App.Controls.EntryNapCot.Ask(main, defs, heads, rows, auto); P(40);
    var w1 = main.OwnedWindows.LastOrDefault();
    if (w1 is null) { Console.WriteLine("[nap430] LỖI: không mở được hộp Cột đã nhận"); ok = false; } else { Snap(w1, "430a-cot-da-nhan-kiem-ke"); w1.Close(); P(10); }
    _ = KhoLanh.App.Controls.CotNapBox.Ask(main, "Nhận cột cho file chấm công", KhoLanh.Core.ChamCong.ChamCongService.Db,
        new[] { "Mã NV", "Tên nhân viên", "Ngày", "In", "Out" }, KhoLanh.Core.ChamCong.ChamCongService.CotBatBuoc); P(40);
    var w2 = main.OwnedWindows.LastOrDefault();
    if (w2 is null) { Console.WriteLine("[nap430] LỖI: không mở được hộp chọn cột Chấm công"); ok = false; } else { Snap(w2, "430b-cham-cong-chon-cot"); w2.Close(); P(10); }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (nap430) — ĐẠT: " : "Xong (nap430) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "xe411")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; var hom = DateTime.Today.ToString("yyyy-MM-dd");
    lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = hom, Lsx = "26.12.035" });
    var b = lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = hom, Lsx = "26.12.073" });
    var xe = "Dear All!\n\nThông tin xe lô 26.12.073:\nHọ tên tài xế: Nguyễn Văn A\nSố điện thoại: 0900000000\nSố xe: 50E-88725\nSố cont: OTPU6805770\nSố seal: SL123456\nSố booking: BK0001\nNhiệt độ cài đặt cont: -18℃\n\nThanks!";
    lx.ProcessMessages(new() { new("x411", "le", DateTime.Now.AddMinutes(-20), "Điều độ <dd@vd.vn>", "Thong tin xe chieu nay", xe) }, new KhoLanh.Core.LichXuat.MailConfig { Days = 7 });
    main.Navigate("lx"); P(60);
    var tqv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    _ = tqv.OpenEmailForTest(); P(30);
    var ew = tqv.EmailWindow;
    if (ew is null) { Console.WriteLine("[xe411] LỖI: không mở được hộp Email"); ok = false; }
    else
    {
        ew.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 0; P(30); Snap(ew, "411a-cho-duyet-gan-lich");
        var cb = ew.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault(c => (c.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().Any(o => o.ToString()!.Contains("26.12.073")) == true);
        Console.WriteLine($"[xe411] ô chọn lịch: {(cb is null ? "KHÔNG THẤY" : $"chọn sẵn «{cb.SelectedItem}»")}");
        if (cb is null || cb.SelectedItem?.ToString()?.Contains("26.12.073") != true) ok = false;
        var btn = ew.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Content?.ToString()?.Contains("Gán & duyệt") == true || x.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text?.Contains("Gán & duyệt") == true));
        if (btn is null) { Console.WriteLine("[xe411] LỖI: không thấy nút Gán & duyệt"); ok = false; }
        else
        {
            btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(80);
            lx.Load(); var cont = lx.Rows.First(r => r.Id == b.Id).ContSo;
            Console.WriteLine($"[xe411] sau khi gán: cont lịch 26.12.073 = «{cont}»");
            if (cont != "OTPU6805770") ok = false;
            var tabs = ew.GetVisualDescendants().OfType<TabControl>().First(); tabs.SelectedIndex = 1; P(); Snap(ew, "411b-da-xu-ly");
        }
        ew.Close(); P(10);
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (xe411) — ĐẠT: " : "Xong (xe411) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.477: SHOTS_ONLY=nhamlsx477 — nút «✉ Cont»: thư ghi nhầm LSX đứng đầu, gán → cont vào lịch đúng, hoàn tác. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "nhamlsx477")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; var hom = DateTime.Today.ToString("yyyy-MM-dd"); var gio = DateTime.Now;
    var b = lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = hom, Lsx = "27.01.061" });
    lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = hom, Lsx = "26.12.081" });
    string Xe(string cont, string xe) => $"Thông tin xe:\nHọ tên tài xế: Nguyễn Văn A\nSố điện thoại: 0900000000\nSố xe: {xe}\nSố cont: {cont}\nSố seal: SL123456\nSố booking: BK0001";
    lx.ProcessMessages(new()
    {
        new("n1", "c1", gio.AddMinutes(-50), "Điều độ <dd@vd.vn>", "Re: AN AN: LOADING CGC - LSX 26.01.061 - CONT 20FT - TOKYO", Xe("OTPU6805770", "50E-54241")),
        new("n2", "c2", gio.AddMinutes(-20), "Điều độ <dd@vd.vn>", "Re: AN AN: LOADING CGC - LSX 26.12.081 - CONT 20FT", Xe("TEMU9190015", "51C-62872")),
        new("n3", "c3", gio.AddMinutes(-10), "Điều độ <dd@vd.vn>", "Thong tin xe chieu nay", Xe("FBIU5295068", "77H-09023")),
    }, new KhoLanh.Core.LichXuat.MailConfig { Days = 7 });
    var ql = Environment.GetEnvironmentVariable("SHOTS_ROLE") == "ql";   // 1.480: tài khoản Quản lý cũng gán được, không có hộp Email
    if (ql) { s.Auth.CreateUser("ql480", "Quản lý thử", "matkhau480", KhoLanh.Core.Models.Roles.Manager); s.Auth.Login("ql480", "matkhau480"); }
    main.Navigate("lx"); P(60);
    var tqv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    _ = tqv.OpenContMailForTest(new() { b.Id }); P(30);
    var ew = tqv.ContMailWindow!; var lb = ew.GetVisualDescendants().OfType<ListBox>().First();
    Snap(ew, "477a-chon-thu-ghi-nham");
    Button? Nut(string t) => ew.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.Content?.ToString() == t && x.IsVisible);
    if (lb.SelectedIndex != 0 || lb.ItemCount != 3) { Console.WriteLine($"[nhamlsx477] LỖI: chọn sẵn {lb.SelectedIndex} / {lb.ItemCount} thư"); ok = false; }
    Nut("Gán thư này")!.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(80);
    Snap(ew, "477b-da-gan"); lx.Load(); var cont = lx.Rows.First(r => r.Id == b.Id).ContSo;
    Console.WriteLine($"[nhamlsx477] sau khi gán: «{cont}»"); if (cont != "OTPU6805770") ok = false;
    if (Nut("Hoàn tác") is { } ht) { ht.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(80); lx.Load(); cont = lx.Rows.First(r => r.Id == b.Id).ContSo; Console.WriteLine($"[nhamlsx477] sau hoàn tác: «{cont}»"); if (cont != "") ok = false; }
    else { Console.WriteLine("[nhamlsx477] LỖI: không có nút Hoàn tác"); ok = false; }
    ew.Close(); P(10);
    if (!ql) { _ = tqv.OpenEmailForTest(); P(30); tqv.EmailWindow!.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 0; P(30); Snap(tqv.EmailWindow!, "477c-cho-duyet"); tqv.EmailWindow!.Close(); P(10); }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (nhamlsx477) — ĐẠT: " : "Xong (nhamlsx477) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.512: SHOTS_ONLY=khacmau512 — thư «Thông tin xe» khác mẫu: chờ duyệt, xem / sửa rồi gán, dán thư → 7 ô → lưu cả seal. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "khacmau512")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    void Bam(Window w, string t) => w.GetVisualDescendants().OfType<Button>().First(x => x.Content?.ToString() == t && x.IsVisible).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    var lx = s.LichXuat; var hom = DateTime.Today.ToString("yyyy-MM-dd"); var gio = DateTime.Now;
    var a = lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = hom, Lsx = "26.12.097" });
    var b = lx.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = hom, Lsx = "26.12.098" });
    lx.ProcessMessages(new() { new("k1", "c1", gio.AddMinutes(-5), "Người khác <nk@vd.vn>", "Re: AN AN - LSX 26.12.097 - KEO DONG", "Dear All\nCont YMLU1234567\nSeal YMAW111222\nThanks") }, new KhoLanh.Core.LichXuat.MailConfig { Days = 7 });
    main.Navigate("lx"); P(60);
    var tqv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    _ = tqv.OpenEmailForTest(); P(30); tqv.EmailWindow!.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 0; P(20); Snap(tqv.EmailWindow!, "512c-cho-duyet"); tqv.EmailWindow!.Close(); P(10);
    _ = tqv.OpenContMailForTest(new() { a.Id }); P(30);
    var ew = tqv.ContMailWindow!; ew.GetVisualDescendants().OfType<ListBox>().First().SelectedIndex = 0; P(5);
    Bam(ew, "Xem / sửa rồi gán…"); P(30);
    var sw = tqv.SuaXeWindow!; Snap(sw, "512b-sua-roi-gan"); Bam(sw, "Gán thông tin này"); P(80);
    lx.Load(); var d1 = lx.BuildHome(hom).Today.First(x => x.Ids.Contains(a.Id)); if (d1.Cont != "YMLU1234567" || d1.Seal != "YMAW111222") ok = false;
    ew.Close(); P(10);
    _ = tqv.OpenContMailForTest(new() { b.Id }); P(30); ew = tqv.ContMailWindow!;
    var ex = ew.GetVisualDescendants().OfType<Expander>().First(); ex.IsExpanded = true; P(20);
    var tb = ex.GetVisualDescendants().OfType<TextBox>().First(t => t.AcceptsReturn);
    tb.Text = "Dear All!\nThông tin xe:\n- Xe: 51c12399\n- ĐT 0900000010\n- TX nguyen van a\n- Cont: TEMU7654321\n- Seal: YMAW333444\n- Nhiệt độ: -18oC\nThanks!"; P(20);
    Snap(ew, "512a-dan-thu-khac-mau"); Bam(ew, "Lưu thông tin xe"); P(80);
    lx.Load(); var d2 = lx.BuildHome(hom).Today.First(x => x.Ids.Contains(b.Id)); if (d2.Cont != "TEMU7654321" || d2.Seal != "YMAW333444" || d2.Xe != "51C12399") ok = false;
    Snap(main, "512d-lich");
    Console.WriteLine($"[khacmau512] {d1.Cont} / {d1.Seal} · {d2.Cont} / {d2.Seal} / {d2.Xe}");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (khacmau512) — ĐẠT: " : "Xong (khacmau512) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.417: SHOTS_ONLY=loc415 — loi.log 1.408: ô lọc cột đang mở + khung «Chi tiết» mở, đổi trang (bảng gỡ khỏi cây) không văng
// «Visual is atached to visual tree but root could not be found»; quay lại trang thì khung chi tiết vẫn vẽ đủ. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "loc415")
{
    var ok = true;
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var errs = new List<string>();
    Avalonia.Threading.Dispatcher.UIThread.UnhandledException += (_, e) => { errs.Add(e.Exception.GetType().Name + ": " + e.Exception.Message); };
    main.Navigate("m3dm"); P(80);
    var dp = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.DetailPane>().First();
    dp.SetOpen(true, save: false); P(10);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First();
    Console.WriteLine($"[loc415] bảng {g.Model.RowCount} dòng");
    g.ShowFilterEditor(1); P(5);
    var fe = g.GetVisualDescendants().OfType<TextBox>().First(t => t.IsVisible);
    fe.Text = "zzz-khong-co"; fe.Focus(); P(3);
    try { main.Navigate("lx"); P(30); }
    catch (Exception e) { errs.Add(e.GetType().Name + ": " + e.Message); }
    main.Navigate("m3dm"); P(40);
    var body = dp.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible);
    Console.WriteLine($"[loc415] lỗi: {(errs.Count == 0 ? "không" : string.Join(" | ", errs))} · khung chi tiết {body} chữ · lọc cột 1 = «{g.FilterOf(1)?.Text}»");
    if (errs.Count > 0 || body == 0) ok = false;
    Snap(main, "415-loc-doi-trang");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (loc415) — ĐẠT: " : "Xong (loc415) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.76: SHOTS_ONLY=v176 — Hệ thống › Tài khoản › tab Điện thoại (tài khoản PC dùng chung trên điện thoại, quyền điện thoại riêng)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v176")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.Auth.CreateUser("thang", "Thắng", "thang123", Roles.Staff);
    s.Auth.CreateUser("lan", "Lan", "lan12345", Roles.Manager);
    s.PhoneAccounts.SaveRights(new[]
    {
        new KhoLanh.Core.PhoneSync.PhoneAccounts.Entry { Ten = "thang", Bat = true, VaiTro = "xuat", Kho = new() { "M01", "M02", "LX" } },
        new KhoLanh.Core.PhoneSync.PhoneAccounts.Entry { Ten = "admin", Bat = true, VaiTro = "quantri" },
    });
    var pl = s.PhoneAccounts.List(); var ln = pl.FirstOrDefault(e => e.Ten == "lan"); if (ln is not null) { ln.Hash = ""; }
    main.Navigate("users"); P(40);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = tc.ItemCount - 1; P(20);
    Snap(main, "v176-tai-khoan-dien-thoai");
    Console.WriteLine($"[Điện thoại] tab: {((TabItem)tc.Items[tc.ItemCount - 1]!).Header} · {s.PhoneAccounts.List().Count(e => e.Bat)} tài khoản bật");
    s.Lan.Dispose(); Console.WriteLine("Xong (v176): " + outDir); return;
}
// 1.489: SHOTS_ONLY=duphong489 — Đồng bộ & sao lưu › Máy chủ: dòng trạng thái + hộp cài Database dự phòng (Supabase). Không gọi mạng (thời gian nền chưa tới lượt).
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "duphong489")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.DuPhong.Luu("https://abcdefghijklmnopqrst.supabase.co", "sb_publishable_anh_chup_mau_0000", true);
    s.DuPhong.DatTaiKhoanGhi(new[] { s.Session.Username });
    foreach (var (tk, ten) in new[] { ("thukho1", "Thủ kho ca ngày"), ("thukho2", "Thủ kho ca đêm"), ("ketoan", "Kế toán kho") })
        if (s.Auth.UsersForPhone().All(u => u.Username != tk)) s.Auth.CreateUser(tk, ten, "mau123456", KhoLanh.Core.Models.Roles.Staff);
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show();
    var mv = new KhoLanh.App.Views.MayChuView(); w.Show("lan", mv); P(40);
    Snap(w, "489-may-chu-du-phong");
    _ = (Task)typeof(KhoLanh.App.Views.MayChuView).GetMethod("DuPhongDialog", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(mv, null)!; P(20);
    var hop = w.OwnedWindows.LastOrDefault();
    if (hop is null) { Console.WriteLine("HỎNG: không mở được hộp"); Environment.Exit(1); }
    Snap(hop!, "489-hop-du-phong");
    hop!.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content is string t && t.StartsWith("Tất cả")).IsChecked = true; P(10);
    Snap(hop!, "496-hop-tat-ca-tai-khoan");
    hop!.Close(); P(5);
    // 1.490: máy con khi máy chủ tắt, đang dùng bản dự phòng
    var maNoi = s.Lan.ConnectionCode();
    KhoLanh.Core.Lan.LanService.Configure(s.Settings, s.Session, KhoLanh.Core.Lan.LanService.RoleClient, maNoi);
    s.ReloadLan(start: false);
    s.Settings.Set("lan_offline_src", KhoLanh.Core.Lan.LanService.NguonDuPhong + " (Supabase) · máy chủ chép lần cuối 17:02 25/12/2026");
    s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["ThuMayChu"] = new() { new System.Text.Json.Nodes.JsonObject { ["ma"] = "a" } } });
    var mc2 = new KhoLanh.App.Views.MayChuView(); w.Show("lan", mc2); P(40);
    Snap(w, "490-may-con-du-phong");
    if (mc2.State != "may-don-du-phong") { Console.WriteLine("HỎNG: máy con hiện " + mc2.State); Environment.Exit(1); }
    // 1.491: máy con được phép lưu khi máy chủ tắt, 1 bảng đã sang bản dự phòng, 1 bảng trùng dòng
    s.Settings.Set(KhoLanh.Core.DuPhong.DuPhongService.KeyCon, KhoLanh.Core.Services.Secret.Protect("https://abcdefghijklmnopqrst.supabase.co sb_publishable_anh_chup_mau_0000 " + Convert.ToBase64String(System.Text.Encoding.UTF8.GetBytes($"[\"{s.Session.Username}\"]"))));
    s.Lan.Write("ton-kho-gui", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["ThuMayChu2"] = new() { new System.Text.Json.Nodes.JsonObject { ["ma"] = "b" } } });
    using (var c = s.Db.Open()) { var q = c.CreateCommand(); q.CommandText = "UPDATE lan_pending SET dem_op = op_id WHERE sheet = 'ThuMayChu'"; q.ExecuteNonQuery(); }
    var mc3 = new KhoLanh.App.Views.MayChuView(); w.Show("lan", mc3); P(40);
    Snap(w, "491-may-con-luu-dem");
    if (mc3.State != "may-don-luu-dem") { Console.WriteLine("HỎNG: máy con hiện " + mc3.State); Environment.Exit(1); }
    // 1.532: Tổng quan đang mở mà bảng Lịch xuất phải giữ bản cũ vì trùng dòng → báo
    w.Navigate("lx"); P(60);
    typeof(KhoLanh.Core.DuPhong.DuPhongService).GetField("_bangTrung", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.SetValue(s.DuPhong, new[] { ("lichxuat", "LichXuatCont") });
    typeof(MainWindow).GetMethod("ShowLan", System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic)!.Invoke(w, null); P(40);
    Snap(w, "532-bang-giu-ban-cu");
    if (!KhoLanh.App.Ui.LastNotify.Contains("đang hiện bản cũ")) { Console.WriteLine("HỎNG: không báo bảng giữ bản cũ: " + KhoLanh.App.Ui.LastNotify); Environment.Exit(1); }
    s.Lan.Dispose(); Console.WriteLine("Xong (duphong489): " + outDir); return;
}
// 1.80: SHOTS_ONLY=v180 — Dữ liệu & sao lưu › Máy chủ LAN ở 1366×768: bảng "Trùng sửa / tự gộp" không bị cắt, cuộn được. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v180")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show(); P(20);
    // 1.121: LanView không còn nằm trong Đồng bộ & sao lưu (tab Máy chủ = MayChuView; LanView mở bằng «Mở danh sách đầy đủ») → hiện thẳng
    var lv = new KhoLanh.App.Views.LanView();
    w.Show("lan", lv); P(40);
    var cg = lv.FindControl<DataGrid>("ConflictsGrid")!;
    var sv = cg.GetVisualAncestors().OfType<ScrollViewer>().FirstOrDefault();
    Console.WriteLine($"[LAN] bảng Trùng sửa cao {cg.Bounds.Height:0} px · trong vùng cuộn: {sv is not null} · vùng cuộn {sv?.Extent.Height:0}/{sv?.Viewport.Height:0}");
    Snap(w, "v180-lan-trung-sua");
    sv?.ScrollToEnd(); P(10); Snap(w, "v180-lan-trung-sua-cuon");
    var ok = cg.Bounds.Height >= 250 && sv is not null;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v180) — ĐẠT: " : "Xong (v180) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.81: SHOTS_ONLY=v181 — phím ESC quay lại màn hình trước (tối đa 3), hết thì về Tổng quan; đang gõ ô chữ thì ESC đầu chỉ rời ô. Thoát mã 1 nếu hỏng.
// 1.85: SHOTS_ONLY=v184 — mỗi bảng tối thiểu 8 dòng: Phiếu xuất nội địa › Danh mục ở 1366×768 (2 bảng xếp dọc) → trang cuộn dọc,
// bảng Size-quy cách đủ 8 dòng, không đè lên chữ phía trên. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v184")
{
    void P(int n = 15) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show();
    w.Navigate("m13"); P(40);
    var tc = w.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tc.SelectedIndex = 1;   // 1.96: Phiếu xuất nội địa là tab thứ 2 P(25);
    var inner = w.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x != tc && x.IsEffectivelyVisible); inner.SelectedIndex = 1; P(30);
    Snap(w, "47-bang-toi-thieu-8-dong");
    var fs = w.GetVisualDescendants().OfType<KhoLanh.App.Controls.FillScroll>().First();
    var ok = true;
    var grids = w.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(g => g.IsEffectivelyVisible).ToList();
    foreach (var g in grids)
    {
        var need = g.MinHeightFor(8);
        Console.WriteLine($"[v184] bảng cao {g.Bounds.Height:0} (cần {need:0})");
        if (g.Bounds.Height + 1 < need) ok = false;
    }
    if (grids.Count == 2)
    {
        var y0 = grids[0].TranslatePoint(new Point(0, 0), w)!.Value.Y; var y1 = grids[1].TranslatePoint(new Point(0, 0), w)!.Value.Y;
        Console.WriteLine($"[v184] bảng 1 y={y0:0}..{y0 + grids[0].Bounds.Height:0} · bảng 2 y={y1:0}");
        if (y1 < y0 + grids[0].Bounds.Height) ok = false;   // đè nhau
    }
    Console.WriteLine($"[v184] trang cuộn: cao nội dung {fs.Extent.Height:0} / khung {fs.Viewport.Height:0} · thiếu còn {fs.Deficit():0}");
    if (fs.Extent.Height <= fs.Viewport.Height + 1 || fs.Deficit() > 1) ok = false;
    fs.Offset = new Vector(0, fs.Extent.Height); P(15);
    Snap(w, "47b-bang-toi-thieu-8-dong-cuon");
    w.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v184) — ĐẠT: " : "Xong (v184) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v181")
{
    void P(int n = 15) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    void Esc() { main.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null); main.KeyRelease(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null); P(); }
    var ok = true;
    foreach (var k in new[] { "lx", "m1", "m2", "m7", "m8" }) { main.Navigate(k); P(25); }
    Console.WriteLine($"[ESC] đang {main.CurrentKey} · lịch sử {string.Join(" > ", main.BackHistory)}");
    var seen = new List<string>();
    for (var i = 0; i < 5; i++) { main.PageHost.Focus(); P(3); Esc(); seen.Add(main.CurrentKey); }
    Console.WriteLine($"[ESC] 5 lần ESC → {string.Join(" > ", seen)}");
    if (string.Join(",", seen) != "m7,m2,m1,lx,lx") ok = false;
    main.Navigate("m1"); P(25);
    var tb = main.PageHost.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsEffectivelyVisible);
    if (tb is not null)
    {
        tb.Focus(); P(3); Esc();
        Console.WriteLine($"[ESC] đang gõ ô chữ → ESC đầu: vẫn ở {main.CurrentKey}");
        if (main.CurrentKey != "m1") ok = false;
        Esc(); Console.WriteLine($"[ESC] ESC lần 2 → {main.CurrentKey}");
        if (main.CurrentKey != "lx") ok = false;
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v181) — ĐẠT: " : "Xong (v181) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.526: SHOTS_ONLY=nutx526 — dấu X trên mọi nút đóng / bỏ màu đỏ, cả nút viết bằng chữ «✕» / «×» (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "nutx526")
{
    void W(int ms = 450) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[X526] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    int Dem(Visual v, string ten)
    {
        var dau = v.GetVisualDescendants().OfType<Button>().SelectMany(b => b.GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Path>()).Where(p => p.Width == 24 && p.Data is not null && p.Data.Bounds == new Rect(6, 6, 12, 12)).ToList();
        var mauDo = Avalonia.Application.Current!.TryGetResource("Danger", null, out var r) ? ((Avalonia.Media.ISolidColorBrush)r!).Color : default;
        var con = v.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).Count(t => t.Text is { } s2 && (s2.Contains('✕') || s2.Trim() == "×"));
        Check(dau.Count > 0 && dau.All(p => p.Stroke is Avalonia.Media.ISolidColorBrush b && b.Color == mauDo) && con == 0, $"{ten}: {dau.Count} dấu X đều đỏ {mauDo}, {con} dấu X còn dạng chữ");
        return dau.Count;
    }
    MainWindow.CacheEnabled = true; main.Close();
    var mw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; mw.Show(); W();
    foreach (var k in new[] { "m1", "m7", "m9" }) { mw.Navigate(k); W(900); }
    Dem(mw.TabBand, "thanh tab"); Snap(mw, "526a-thanh-tab");
    var pn = new StackPanel { Margin = new Thickness(16), Spacing = 8 };
    foreach (var t in new[] { "✕ Đóng phiếu", "✕ Đóng trang", "✕", "×", "LSX 26.11.097  ✕" }) pn.Children.Add(new Button { Content = t });
    var d = new Window { Width = 260, Height = 230, Content = pn }; d.Show(); W();
    Check(Dem(d, "các kiểu nút") == 5, "đủ 5 kiểu nút"); 
    Check(pn.Children.OfType<Button>().Select(b => KhoLanh.App.Controls.Icon.TextOf(b.Content)).SequenceEqual(new[] { "Đóng phiếu", "Đóng trang", null, null, "LSX 26.11.097" }), "chữ trên nút giữ nguyên");
    Snap(d, "526b-cac-kieu-nut"); d.Close();
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (nutx526): " : "HỎNG (nutx526): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.476: SHOTS_ONLY=tab476 — thanh tab module: mở / đổi / đóng, giữ việc đang làm, hỏi khi chưa lưu, tối đa 8 tab, nhớ tab. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "tab476")
{
    void W(int ms = 450) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[TAB476] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Key(MainWindow w, Avalonia.Input.Key k, Avalonia.Input.PhysicalKey p, Avalonia.Input.RawInputModifiers m) { w.KeyPress(k, m, p, null); w.KeyRelease(k, m, p, null); W(); }
    var ctrl = Avalonia.Input.RawInputModifiers.Control; var shift = Avalonia.Input.RawInputModifiers.Shift;
    void Bam(Window d, string nut) { d.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).Trim() == nut).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(); }
    s.Settings.Set("ui_tab:" + s.Session.Username.ToLowerInvariant(), "");
    MainWindow.CacheEnabled = true; main.Close();
    var mw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; mw.Show(); W();
    Check(mw.OpenTabs.SequenceEqual(new[] { "lx" }) && !mw.TabBand.IsVisible, "chỉ Tổng quan → ẩn thanh tab");
    mw.Navigate("m1"); W(900); mw.Navigate("m7"); W(900); mw.Navigate("m9"); W(900);
    Check(mw.OpenTabs.SequenceEqual(new[] { "lx", "m1", "m7", "m9" }) && mw.TabBand.IsVisible, "mỗi module 1 tab");
    mw.Navigate("m1"); W(); Check(mw.OpenTabs.Count == 4 && mw.CurrentKey == "m1", "mở lại từ menu → về đúng tab đang có");

    // kéo thẻ sang trái / phải để đổi chỗ
    void Keo(string k, string toi, double lech, string? anh = null)
    {
        Border O(string x) => mw.TabPanel.Children.OfType<Border>().First(b => (string?)b.Tag == x);
        var a = O(k).TranslatePoint(new Point(20, 12), mw)!.Value; var b = O(toi).TranslatePoint(new Point(20 + lech, 12), mw)!.Value; var giu = Avalonia.Input.RawInputModifiers.LeftMouseButton;
        mw.MouseMove(a); mw.MouseDown(a, Avalonia.Input.MouseButton.Left);
        for (var i = 1; i <= 6; i++) mw.MouseMove(new Point(a.X + (b.X - a.X) * i / 6, a.Y + 2), giu);
        W(300); if (anh is not null) Snap(mw, anh);
        mw.MouseUp(b, Avalonia.Input.MouseButton.Left); W();
    }
    var dang = mw.CurrentKey;
    Keo("m9", "m1", 0, "500-keo-doi-cho-tab"); Check(mw.OpenTabs.SequenceEqual(new[] { "lx", "m9", "m1", "m7" }) && mw.CurrentKey == dang && mw.CuaSo.Count == 0, "kéo thẻ sang trái → đổi chỗ, không đổi màn hình, không tách cửa sổ");
    Keo("m9", "lx", 0); Check(mw.OpenTabs[0] == "lx" && mw.OpenTabs[1] == "m9", "không chen trước Tổng quan");
    Check(s.Settings.Get("ui_tab:" + s.Session.Username.ToLowerInvariant(), "") == "m9,m1,m7", "nhớ thứ tự");
    Keo("m9", "m7", 60); Check(mw.OpenTabs.SequenceEqual(new[] { "lx", "m1", "m7", "m9" }), "kéo thẻ sang phải → về cuối");
    Keo("m7", "m7", 5); Check(mw.OpenTabs.SequenceEqual(new[] { "lx", "m1", "m7", "m9" }) && mw.CurrentKey == "m7", "bấm hơi rung tay = mở tab, không đổi chỗ");
    Check(MainWindow.ChoTha(new[] { (0.0, 90.0), (92.0, 200.0), (294.0, 60.0) }, 1, 154, 1) == 2 && MainWindow.ChoTha(new[] { (0.0, 90.0), (92.0, 60.0), (154.0, 200.0) }, 2, 92, 1) == 1, "thẻ dài đổi chỗ được với thẻ ngắn");
    mw.ChonTab(dang); W();

    // trang mở sẵn từ nơi khác + phiếu soạn dở: sang tab khác rồi quay về vẫn còn
    var pv = new PhieuKhoView(1); mw.Show("m13", pv); W(900);
    _ = (Task)typeof(PhieuKhoView).GetMethod("NewPhieu", BF)!.Invoke(pv, null)!; W(900);
    Check(pv.HasUnsaved, "đang soạn phiếu mới");
    mw.ChonTab("m7"); W(900); W(2200);
    Border Hop(string k) => mw.TabPanel.Children.OfType<Border>().First(b => (string?)b.Tag == k);
    Check(Hop("m13").GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Any(), "tab có dấu chưa lưu");
    Check(!Hop("m1").GetVisualDescendants().OfType<Avalonia.Controls.Shapes.Ellipse>().Any(), "tab khác không có dấu");
    Snap(mw, "476a-thanh-tab");
    mw.ClearPageCache(); mw.ChonTab("m13"); W(900);
    Check(ReferenceEquals(mw.PageHost.Content, pv) && pv.HasUnsaved, "quay lại tab: phiếu soạn dở còn nguyên (kể cả sau khi xóa bộ giữ trang)");

    Key(mw, Avalonia.Input.Key.Tab, Avalonia.Input.PhysicalKey.Tab, ctrl); Check(mw.CurrentKey == "lx", "Ctrl + Tab ở tab cuối → về tab đầu");
    Key(mw, Avalonia.Input.Key.Tab, Avalonia.Input.PhysicalKey.Tab, ctrl | shift); Check(mw.CurrentKey == "m13", "Ctrl + Shift + Tab lùi 1 tab");

    Key(mw, Avalonia.Input.Key.W, Avalonia.Input.PhysicalKey.W, ctrl);
    var dlg = mw.OwnedWindows.LastOrDefault(); Check(dlg is not null && mw.OpenTabs.Contains("m13"), "Ctrl + W khi chưa lưu → hỏi");
    if (dlg is not null) { Snap(dlg, "476b-hoi-chua-luu"); Bam(dlg, "Đóng"); }
    Check(mw.OpenTabs.Contains("m13") && mw.CurrentKey == "m13" && pv.HasUnsaved, "bấm Đóng ở hộp hỏi → giữ tab");
    var dong = false; mw.Closed += (_, _) => dong = true;
    _ = mw.HoiRoiDongAsync(); W(); dlg = mw.OwnedWindows.LastOrDefault(); Check(dlg is not null, "tắt app khi chưa lưu → hỏi"); if (dlg is not null) Bam(dlg, "Đóng"); Check(!dong, "chọn ở lại → app không đóng");
    _ = mw.DongTabAsync("m13"); W(); dlg = mw.OwnedWindows.LastOrDefault(); if (dlg is not null) Bam(dlg, "Bỏ phần chưa lưu"); W();
    Check(!mw.OpenTabs.Contains("m13") && mw.CurrentKey == "m9", "đồng ý → đóng tab, sang tab bên cạnh");
    mw.Navigate("m13"); W(900); Check(!ReferenceEquals(mw.PageHost.Content, pv), "mở lại tab đã đóng → màn hình mới");

    // Kiểm kê tự lưu: đóng tab lúc vừa gõ không hỏi, không mất
    var kkp = s.Entry.Create("Tab tự lưu", s.Entry.Templates().First(t => t.Id == "kiem-ke"));
    mw.ChonTab("m9"); W(600); var kv = (KiemKeView)mw.PageHost.Content!; kv.OpenEntry(kkp.Id, 0); W(900);
    var ev = kv.GetVisualDescendants().OfType<EntryView>().First(); var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    g.Model.Set(0, 1, "TAB476"); Pump(); Check(ev.IsDirty, "vừa gõ ở Kiểm kê");
    var td = mw.DongTabAsync("m9"); for (var i = 0; i < 60 && !td.IsCompleted; i++) W(60);
    Check(td.IsCompleted && !mw.OpenTabs.Contains("m9") && mw.OwnedWindows.Count == 0, "đóng tab Kiểm kê: tự lưu, không hỏi");
    Check(s.Entry.Load(s.Entry.Pages().First(p => p.Id == kkp.Id)).Any(r => r.Contains("TAB476")), "phần vừa gõ đã lưu");

    foreach (var k in new[] { "m2", "m8", "m4", "m5", "m3", "julian", "m22" }) { mw.Navigate(k); W(500); }
    Check(mw.OpenTabs.Count == MainWindow.TabMax && mw.OpenTabs[0] == "lx" && !mw.OpenTabs.Contains("m1") && mw.OpenTabs.Contains("m22"), "tối đa 8 tab, gỡ tab lâu không xem (" + string.Join(",", mw.OpenTabs) + ")");
    W(6500); Snap(mw, "476c-tam-tab-1366");
    mw.DoiChoTab(mw.OpenTabs[^1], 1); W();
    var nho = mw.OpenTabs; mw.Close(); W();
    var m2 = new MainWindow { Width = 1100, Height = 700, WindowState = WindowState.Normal }; m2.Show(); W(900);
    Check(m2.OpenTabs.SequenceEqual(nho) && m2.CurrentKey == "lx", "mở lại app: nhớ các tab, đang ở Tổng quan");
    var giu = (System.Collections.IDictionary)typeof(MainWindow).GetField("_cache", BF)!.GetValue(m2)!; Check(giu.Count == 1, "các tab khác chưa tải");
    m2.ChonTab(m2.OpenTabs[^1]); W(700);
    var cuoi = m2.TabPanel.Children[^1]; var pt = cuoi.TranslatePoint(new Point(cuoi.Bounds.Width, 0), m2); Check(pt is { } q && q.X <= 1100, "cửa sổ hẹp: tab đang xem cuộn vào khung");
    Snap(m2, "476d-cua-so-hep");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (tab476) — ĐẠT: " : "Xong (tab476) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.483: SHOTS_ONLY=cuaso483 — tách tab thành cửa sổ riêng: giữ việc đang làm, mỗi module 1 nơi, cạnh nhau, tự đọc lại, phím, hỏi chưa lưu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cuaso483")
{
    void W(int ms = 450) { var het = Environment.TickCount64 + ms; var n = 0; while (n++ < 3 || Environment.TickCount64 < het) { Thread.Sleep(15); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[CS483] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Key(Window w, Avalonia.Input.Key k, Avalonia.Input.PhysicalKey p, Avalonia.Input.RawInputModifiers m = Avalonia.Input.RawInputModifiers.None) { w.KeyPress(k, m, p, null); if (w.IsVisible) w.KeyRelease(k, m, p, null); W(); }
    var ctrl = Avalonia.Input.RawInputModifiers.Control;
    void Bam(Window d, string nut) { d.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).Trim() == nut).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(); }
    s.Settings.Set("ui_tab:" + s.Session.Username.ToLowerInvariant(), "");
    MainWindow.CacheEnabled = true; main.Close();
    var mw = new MainWindow { Width = 1366, Height = 728, WindowState = WindowState.Normal }; mw.Show(); W();
    mw.Navigate("m1"); W(900); mw.Navigate("m7"); W(900); mw.Navigate("m9"); W(900);
    Border Hop(string k) => mw.TabPanel.Children.OfType<Border>().First(b => (string?)b.Tag == k);

    Check(mw.TachTab("lx", MainWindow.Kieu.TaiCho) is null, "Tổng quan không tách");
    // tab đang xem: giữ đúng trang
    var trang = (Control)mw.PageHost.Content!; var w9 = mw.TachTab("m9", MainWindow.Kieu.NhuCuaSoChinh)!; W(900);
    Check(ReferenceEquals(w9.Trang, trang) && trang.IsEffectivelyVisible && !mw.OpenTabs.Contains("m9") && mw.CurrentKey != "m9", "tách tab đang xem: đúng trang cũ, cửa sổ chính sang tab bên cạnh");
    Check(w9.Owner is null && w9.ShowInTaskbar && w9.Title!.Contains(" — Kho Lạnh") && mw.Title!.EndsWith(" — Kho Lạnh"), "có mục riêng ở Alt + Tab, tên module đứng trước (" + w9.Title + " | " + mw.Title + ")");
    mw.Navigate("m9"); W(); Check(!mw.OpenTabs.Contains("m9") && mw.CurrentKey != "m9" && w9.IsActive, "mở lại từ menu → đưa cửa sổ riêng lên, không mở 2 nơi");
    Check(ReferenceEquals(MainWindow.Of(trang), mw), "trang ở cửa sổ riêng vẫn gọi được cửa sổ chính");

    // kéo tab ra bằng chuột
    var hop = Hop("m1"); var tu = hop.TranslatePoint(new Point(20, 10), mw)!.Value;
    mw.MouseDown(tu, Avalonia.Input.MouseButton.Left); mw.MouseMove(new Point(tu.X + 30, tu.Y + 10), Avalonia.Input.RawInputModifiers.LeftMouseButton); Check(!mw.TabHint.IsVisible, "kéo trong thanh tab: chưa tách");
    mw.MouseMove(new Point(500, 400), Avalonia.Input.RawInputModifiers.LeftMouseButton); W(60); Check(mw.TabHint.IsVisible, "kéo ra ngoài: có dòng nhắc"); Snap(mw, "483a-keo-tab");
    mw.MouseUp(new Point(500, 400), Avalonia.Input.MouseButton.Left); W(900);
    Check(mw.CuaSo.ContainsKey("m1") && !mw.OpenTabs.Contains("m1") && !mw.TabHint.IsVisible, "thả ra ngoài → cửa sổ riêng");
    var w1 = mw.CuaSo["m1"];

    // phím
    Key(w1, Avalonia.Input.Key.W, Avalonia.Input.PhysicalKey.W, ctrl); Check(!mw.CuaSo.ContainsKey("m1") && mw.OpenTabs.Contains("m1"), "Ctrl + W ở cửa sổ riêng → về lại thanh tab");
    w9.Activate(); W(); Key(w9, Avalonia.Input.Key.Tab, Avalonia.Input.PhysicalKey.Tab, ctrl); Check(mw.IsActive, "Ctrl + Tab ở cửa sổ riêng → cửa sổ kế tiếp");
    var kv = (KiemKeView)w9.Trang!; var outer = kv.GetVisualDescendants().OfType<TabControl>().First();
    s.Entry.Create("CS 1", s.Entry.Templates().First(t => t.Id == "kiem-ke")); W();
    outer.SelectedIndex = KiemKeView.TTon; W(); var truoc = mw.CurrentKey;
    kv.OpenEntry(s.Entry.Pages().First(p => p.Name == "CS 1").Id, 0); W(900); w9.RoiO();
    Key(w9, Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape); Check(outer.SelectedIndex == KiemKeView.TTon && mw.CurrentKey == truoc, "Esc lùi trong cửa sổ riêng, cửa sổ chính đứng yên");
    Key(w9, Avalonia.Input.Key.Escape, Avalonia.Input.PhysicalKey.Escape); Check(w9.IsVisible && mw.CurrentKey == truoc, "Esc hết bước lùi: không đóng, không đổi module");

    // tự đọc lại: Kiểm kê thêm trang ở cửa sổ chính (giả lập nơi khác ghi) → cửa sổ riêng đọc lại, giữ tab con
    mw.Navigate("m7"); W(); mw.Activate(); W(6600);
    mw.NhipCuaSo(); w9.ReloadAt = DateTime.MinValue;   // bỏ khoảng nghỉ 10 giây của lần trước
    var docLai = w9.ReloadAt; s.Entry.Create("CS 2", s.Entry.Templates().First(t => t.Id == "kiem-ke")); W(1700); mw.NhipCuaSo(); W();   // không màn hình: DispatcherTimer không chạy đều → gọi nhịp trực tiếp
    Check(w9.ReloadAt > docLai && ReferenceEquals(w9.Trang, kv) && outer.SelectedIndex == KiemKeView.TTon, $"dữ liệu đổi → cửa sổ bên cạnh tự đọc lại, giữ tab con (chờ {w9.Late.Count})");
    var l0 = w9.ReloadAt; W(1700); mw.NhipCuaSo(); W(); Check(w9.ReloadAt == l0, "không đổi thì không đọc lại");
    Check((mw.PageHost.Content as Control)?.IsEffectivelyVisible == true, "cửa sổ chính còn trang");

    // cạnh nhau
    mw.XepCanhNhau(w9); W(900);
    var wa = mw.Screens.Primary!.WorkingArea;
    Check(mw.Position == wa.Position && w9.Position.X == wa.X + wa.Width / 2 && Math.Abs(mw.Width - wa.Width / 2.0) < 1 && Math.Abs(w9.Width - wa.Width / 2.0) < 1.01, $"cạnh nhau: chia đôi màn hình {wa}");
    mw.Width = w9.Width = 683; mw.Height = w9.Height = 700; W(900);   // màn hình 1366 × 768 của người dùng
    Snap(mw, "483b-canh-nhau-trai"); Snap(w9, "483c-canh-nhau-phai");
    var nutPhai = w9.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).Trim() == "Về thanh tab").TranslatePoint(new Point(0, 0), w9);
    Check(nutPhai is { X: > 150 and < 683 }, "nút của cửa sổ riêng vừa bề ngang 683");

    var (pT, cT) = CuaSoRieng.NuaManHinh(new PixelRect(0, 0, 1366, 728), false, 1, 8, 31); var (pP, cP) = CuaSoRieng.NuaManHinh(new PixelRect(0, 0, 1366, 728), true, 1, 8, 31);
    Check(pT == new PixelPoint(-8, 0) && pP == new PixelPoint(675, 0) && cT == new Size(683, 697) && cP == cT, "nửa màn hình trên Windows: bù viền vô hình 8 px, 2 cửa sổ sát nhau");
    var (pS, cS) = CuaSoRieng.NuaManHinh(new PixelRect(1920, 0, 1920, 1040), true, 1.25, 8, 31); Check(pS == new PixelPoint(2870, 0) && cS == new Size(768, 801), "màn hình thứ 2, tỷ lệ 125%");

    // chưa lưu
    mw.Width = 1366; var pv = new PhieuKhoView(1); mw.Show("m13", pv); W(900); _ = (Task)typeof(PhieuKhoView).GetMethod("NewPhieu", BF)!.Invoke(pv, null)!; W(900);
    var w13 = mw.TachTab("m13", MainWindow.Kieu.TaiCho)!; W(2300); Check(ReferenceEquals(w13.Trang, pv) && pv.HasUnsaved && w13.Title!.StartsWith("●"), "phiếu soạn dở sang cửa sổ riêng còn nguyên, tên có dấu chưa lưu");
    var dong = false; mw.Closed += (_, _) => dong = true;
    _ = mw.HoiRoiDongAsync(); W(); var dlg = mw.OwnedWindows.LastOrDefault(); Check(dlg is not null, "tắt app khi cửa sổ riêng chưa lưu → hỏi"); if (dlg is not null) { Snap(dlg, "483d-hoi"); Bam(dlg, "Đóng"); }
    Check(!dong && mw.CuaSo.Count == 2, "chọn ở lại → còn nguyên");
    _ = mw.LamMoiCuaSoAsync(w13); W(); dlg = w13.OwnedWindows.LastOrDefault(); Check(dlg is not null && mw.OwnedWindows.Count == 0, "Làm mới khi chưa lưu → hỏi ở đúng cửa sổ đó");
    _ = mw.HoiRoiDongAsync(); W(); Check(!dong && mw.OwnedWindows.Count == 0, "cửa sổ riêng đang mở hộp thoại → chưa tắt app"); if (dlg is not null) Bam(dlg, "Đóng");
    var xong = new ManualResetEventSlim(); var ban = Ui.Busy(w13, "Thử", _ => { xong.Wait(); return 1; }); W(300);
    Check(!((Control)mw.Content!).IsEnabled && !((Control)w9.Content!).IsEnabled, "đang chạy việc nặng → khóa các cửa sổ khác"); xong.Set(); W(900);
    Check(ban.IsCompleted && ((Control)mw.Content!).IsEnabled && ((Control)w9.Content!).IsEnabled && ((Control)w13.Content!).IsEnabled, "xong → mở lại hết");
    w13.Close(); W(600); mw.ChonTab("m13"); W(900); Check(ReferenceEquals(mw.PageHost.Content, pv) && pv.HasUnsaved, "đóng cửa sổ riêng → về tab, phiếu soạn dở còn nguyên");

    // giao diện + nhớ
    typeof(MainWindow).GetMethod("ReloadPage", BF)!.Invoke(mw, null); W(900); Check(!ReferenceEquals(w9.Trang, kv) && w9.Trang is KiemKeView, "đổi giao diện → dựng lại cả cửa sổ riêng");
    _ = mw.DongTabAsync("m13"); W(); dlg = mw.OwnedWindows.LastOrDefault(); if (dlg is not null) Bam(dlg, "Bỏ phần chưa lưu"); W();
    var w9dong = false; w9.Closed += (_, _) => w9dong = true; mw.Close(); W(); Check(dong && w9dong, "đóng app → cửa sổ riêng đóng theo");
    var m2 = new MainWindow { Width = 1100, Height = 700, WindowState = WindowState.Normal }; m2.Show(); W(900);
    Check(m2.OpenTabs.Contains("m9") && m2.CuaSo.Count == 0, "mở lại app: module từng tách nằm ở thanh tab"); m2.Close();
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (cuaso483) — ĐẠT: " : "Xong (cuaso483) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.473: SHOTS_ONLY=esc473 — ESC lùi từng tab đã mở chi tiết trong màn hình (Ui.MoTab), hết mới sang màn hình trước. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "esc473")
{
    void W(int ms = 450) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    void Esc() { main.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null); main.KeyRelease(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null); W(); }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[ESC473] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var kkTpl = s.Entry.Templates().First(t => t.Id == "kiem-ke");
    foreach (var n in new[] { "ESC 1", "ESC 2" }) s.Entry.Create(n, kkTpl);
    KiemKeView kv = null!; TabControl outer = null!, tabs = null!; EntryView ev = null!;
    void Mo()   // mở Kiểm kê từ menu; trang có thể dựng lại nên tìm lại control
    {
        main.Navigate("m9"); W(900);
        kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
        outer = kv.GetVisualDescendants().OfType<TabControl>().First();
        outer.SelectedIndex = KiemKeView.TNhap; W();
        ev = kv.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
        tabs = ev.FindControl<TabControl>("Tabs")!;
    }
    main.Navigate("lx"); W(); Mo();
    void MoTrang() => typeof(EntryView).GetMethod("OnOpenPage", BF)!.Invoke(ev, new object?[] { null, new Avalonia.Interactivity.RoutedEventArgs() });
    KhoLanh.App.Controls.SheetGrid Luoi() => ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);

    tabs.SelectedIndex = 1; W(); Luoi().Select(0, 0); W(); MoTrang(); W(); Luoi().Focus(); W(90);
    Check(tabs.SelectedIndex == 0, "mở trang từ Danh sách trang");
    Esc(); Check(main.CurrentKey == "m9" && tabs.SelectedIndex == 1, "ESC về Danh sách trang, vẫn ở Kiểm kê");
    Snap(main, "473-esc-ve-danh-sach-trang");
    Esc(); Check(main.CurrentKey == "lx", "ESC lần 2 sang màn hình trước (Tổng quan)");

    Mo(); tabs.SelectedIndex = 1; W(); MoTrang(); W();
    tabs.SelectedIndex = 2; W(); Check(tabs.IsEffectivelyVisible && tabs.SelectedIndex == 2, "tự bấm sang tab Bảng dữ liệu"); Esc(); Check(main.CurrentKey == "lx", "tự bấm sang tab khác → bước lùi cũ bỏ qua");

    Mo(); tabs.SelectedIndex = 1; W(); MoTrang(); W();
    main.Navigate("lx"); W(); Mo(); tabs.SelectedIndex = 0; W();
    Esc(); Check(main.CurrentKey == "lx", "mở lại từ menu → không còn bước lùi lần trước");

    Mo(); outer.SelectedIndex = KiemKeView.TTon; W(); tabs.SelectedIndex = 1;
    kv.OpenEntry(s.Entry.Pages().First(p => p.Name == "ESC 2").Id, 0); W(900);
    Check(outer.SelectedIndex == KiemKeView.TNhap && tabs.SelectedIndex == 0, "mở trang từ tab khác của Kiểm kê");
    Esc(); Check(main.CurrentKey == "m9" && outer.SelectedIndex == KiemKeView.TTon, "ESC về đúng tab đã bấm mở");

    outer.SelectedIndex = KiemKeView.TNhap; W(); tabs.SelectedIndex = 1; W(); MoTrang(); W();
    var g = Luoi(); g.Focus(); g.Select(0, 1); main.KeyPress(Avalonia.Input.Key.F2, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.F2, null); W(90);
    var ed = (TextBox)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_editor", BF)!.GetValue(g)!;
    Check(ed.IsEffectivelyVisible, "đang sửa ô");
    Esc(); Check(tabs.SelectedIndex == 0 && !ed.IsEffectivelyVisible, "ESC khi đang sửa ô chỉ hủy sửa ô");
    Esc(); Check(tabs.SelectedIndex == 1, "ESC tiếp theo về Danh sách trang");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (esc473) — ĐẠT: " : "Xong (esc473) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// Giai đoạn 5: SHOTS_ONLY=v203 — Trợ lý › Các máy (dữ liệu mẫu 3 máy, 1 máy mất liên lạc) + Lịch sử 7 / 30 ngày, 1440×880 và 1366×768.
// Tự kiểm: bảng đủ 3 máy, nhãn "Mất liên lạc", khung phải có cảnh báo, biểu đồ đủ cao, không control nào tràn ngang trang. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v203")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var now = DateTime.Now; var ok = true;
    // máy này: quét thật + ghi tình trạng thật; 2 máy khác: ghi thẳng vào database dùng chung như khi nhận qua LAN / Drive
    s.TroLy.Scan(false); s.TroLy.PublishStatus();
    var store = s.TroLy.MayStore;
    KhoLanh.Core.TroLy.PerfStore.Sample Smp(double cpu, double ram, double free) => new(now.AddMinutes(-3), cpu, 4, ram, 512, free, 237.9, 9, 120);
    store.Write(KhoLanh.Core.TroLy.TroLyMay.Build("may-kho-02", "KHO-LANH-02", "1.101.0", "Máy con LAN", now.AddMinutes(-7), now.AddHours(-2),
        2, 3, 11, new[] { ("do", "Đồng bộ", "Máy con mất kết nối máy chủ LAN 25 phút"), ("do", "Phần mềm", "Lỗi phần mềm: Object reference not set to an instance of an object."),
            ("vang", "Hiệu năng", "RAM gần đầy kéo dài: trung bình 88% trong 30 phút"), ("vang", "Sao lưu", "Bản sao lưu cũ hơn 2 ngày"), ("vang", "Tồn kho An An", "Mã hợp lệ nhưng chưa có trong Danh sách mã hàng") },
        Smp(76, 91, 8.4), 54, 83));
    store.Write(KhoLanh.Core.TroLy.TroLyMay.Build("may-vp-03", "VAN-PHONG", "1.99.0", "Xem từ xa (Drive)", now.AddHours(-5), now.AddDays(-1),
        0, 1, 14, new[] { ("vang", "Kết nối", "Gmail lịch xuất mất kết nối") }, Smp(18, 52, 120), 22, 48));
    // lịch sử máy này 30 ngày
    var rnd = new Random(5);
    for (var d = 29; d >= 1; d--)
        if (d % 6 != 3)
            for (var k = 0; k < 1 + rnd.Next(3); k++)
                s.TroLy.LichSu.Add(new KhoLanh.Core.TroLy.TroLyLichSu.Scan(now.Date.AddDays(-d).AddHours(8 + 3 * k), k == 0, Math.Max(0, (d % 9 == 0 ? 3 : 1) - rnd.Next(2)),
                    2 + rnd.Next(6), 8 + rnd.Next(4), rnd.Next(3), d % 11 == 0 ? 1 : 0, rnd.Next(2)));
    KhoLanh.App.Views.TroLyMayView Open(MainWindow w)
    {
        w.Navigate("troly"); P(40);
        var tc = w.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Các máy"));
        tc.SelectedItem = tc.Items.OfType<TabItem>().First(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Các máy"); P(40);
        var v = w.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TroLyMayView>().First();
        v.Refresh(); P(20);
        return v;
    }
    bool Check(MainWindow w, KhoLanh.App.Views.TroLyMayView v, string tag)
    {
        var good = true;
        var g = v.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        var rows = g.Model.RowCount;
        var lost = Enumerable.Range(0, rows).Count(r => g.Model.Get(r, 4).StartsWith("Mất liên lạc", StringComparison.Ordinal));
        var det = v.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible && t.Text is "NẶNG" or "CẦN XEM");
        var pageW = w.PageHost.Bounds.Width;
        var over = v.GetVisualDescendants().OfType<Control>().Where(c => c.IsEffectivelyVisible && c.Bounds.Width > 0)
            .Count(c => c.TranslatePoint(new Point(c.Bounds.Width, 0), w.PageHost) is { } pt && pt.X > pageW + 2 && c is not TextBlock);
        Console.WriteLine($"[v203 {tag}] máy {rows} · mất liên lạc {lost} · cảnh báo ở khung phải {det} · lưới {g.Bounds.Width:0}×{g.Bounds.Height:0} · trang rộng {pageW:0} · tràn ngang {over}");
        if (rows != 3 || lost != 1 || det < 1 || g.Bounds.Height < 200 || over > 0) good = false;
        return good;
    }
    var mv = Open(main);
    ok &= Check(main, mv, "1440");
    Snap(main, "v203-cac-may");
    // chọn máy có cảnh báo Nặng
    var grid = mv.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var r2 = Enumerable.Range(0, grid.Model.RowCount).First(r => grid.Model.Get(r, 0).StartsWith("KHO-LANH-02", StringComparison.Ordinal));
    grid.Select(r2, 0); P(10);
    var nang = mv.GetVisualDescendants().OfType<TextBlock>().Count(t => t.IsEffectivelyVisible && t.Text == "NẶNG");
    Console.WriteLine($"[v203] chọn KHO-LANH-02 → {nang} cảnh báo Nặng ở khung phải");
    if (nang != 2) ok = false;
    Snap(main, "v203-cac-may-chon");
    mv.Tabs.SelectedIndex = 1; P(30);
    Control Chart(KhoLanh.App.Views.TroLyMayView v) => v.GetVisualDescendants().OfType<Control>().First(c => c.GetType().Name == "DayChart");
    var chart = Chart(mv);
    Console.WriteLine($"[v203] biểu đồ lịch sử {chart.Bounds.Width:0}×{chart.Bounds.Height:0}");
    if (chart.Bounds.Height < 200 || chart.Bounds.Width < 400) ok = false;
    Snap(main, "v203-lich-su-7");
    var seg = mv.GetVisualDescendants().OfType<KhoLanh.App.Controls.Seg>().First(); seg.Selected = 1;
    mv.PaintHistory(); P(15);
    Snap(main, "v203-lich-su-30");
    // 1366×768: dùng cửa sổ nhỏ `small` đã mở sẵn ở đầu công cụ (headless không vẽ lại khi đổi cỡ cửa sổ / mở cửa sổ mới về sau)
    var sw2 = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; sw2.Show(); P(20);
    var mv2 = Open(sw2);
    ok &= Check(sw2, mv2, "1366");
    Snap(sw2, "v203-cac-may-1366");
    mv2.Tabs.SelectedIndex = 1; P(30);
    var c2 = mv2.GetVisualDescendants().OfType<Control>().First(c => c.GetType().Name == "DayChart");
    Console.WriteLine($"[v203 1366] biểu đồ lịch sử {c2.Bounds.Width:0}×{c2.Bounds.Height:0}");
    if (c2.Bounds.Width < 400 || c2.Bounds.Height < 200) ok = false;
    // đổi tab con bằng SelectedIndex (như bấm) phải tự vẽ lịch sử
    var hInfo = mv2.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains("lần quét trong") == true);
    Console.WriteLine($"[v203 1366] dòng tóm tắt lịch sử: {(hInfo ? "có" : "KHÔNG")}");
    if (!hInfo) ok = false;
    Snap(sw2, "v203-lich-su-1366");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v203) — ĐẠT: " : "Xong (v203) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.100: SHOTS_ONLY=v200 — Trợ lý › Hiệu năng (dữ liệu mẫu 24 giờ + mốc + thao tác chậm), Sáng và Tối. Thoát mã 1 nếu hỏng.
// 1.121: SHOTS_ONLY=v213 — Đồng bộ & sao lưu: 3 tab Máy chủ · Điện thoại · Sao lưu; tab Máy chủ ở các tình huống dựng được: máy chủ có máy nối
// trong kho + qua Internet + 1 mục trùng sửa, lọc Qua Internet; máy con mất máy chủ có thay đổi chờ gửi; máy đơn dùng bản Drive; máy đơn chưa bật LAN.
// Khóa cũ lan / drive / dulieu / phone / saoluu / dcn mở đúng tab. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v213")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Bad(string m) { Console.WriteLine("        HỎNG: " + m); ok = false; }
    var code = s.Lan.ConnectionCode();
    System.Text.Json.Nodes.JsonObject Beat(string id, string name, string user, int pend) => new()
    { ["k"] = KhoLanh.Core.Lan.LanService.ParseCode(code).Item2, ["op"] = "beat", ["m"] = id, ["mn"] = name, ["r"] = KhoLanh.Core.Lan.LanService.RoleClient, ["u"] = user, ["pend"] = pend,
      ["ver"] = id == "m-kho1" ? typeof(KhoLanh.Core.Lan.LanService).Assembly.GetName().Version!.ToString(3) : id == "m-kho2" ? "1.480.0" : null,
      ["a"] = new System.Text.Json.Nodes.JsonArray(id == "m-kho1" ? "192.168.1.20:47820" : "192.168.1.21:47820") };
    s.Lan.Handle(Beat("m-kho1", "MAY-KHO-1", "thang", 0));
    s.Lan.Handle(Beat("m-kho2", "MAY-KETOAN", "lan", 2));
    s.Lan.Handle(Beat("m-nha", "LAPTOP-NHA", "khoa", 0), "", netIp: "113.161.40.12");
    // giả lập đã nối Google Sheet chung + kế hoạch LAN (kế hoạch cũ còn ghi máy dự phòng — 1.131 không hiện) — không gọi mạng khi chỉ mở trang
    var sec = (Func<string, string>)KhoLanh.Core.Services.Secret.Protect;
    s.Settings.Set("acct_url", "https://script.google.com/macros/s/DEMO/exec"); s.Settings.Set("acct_token", sec("demo-token"));
    var lp = new KhoLanh.Core.Lan.LanPlan { On = true, Key = "demo", Port = s.Lan.Port };
    lp.Chu = new KhoLanh.Core.Lan.LanPlan.Slot(s.Lan.MachineId, "MAY-CHU-KHO", new() { "192.168.1.10:47820", "https://kho.kcenter.xyz" }, "", "admin");
    lp.DuPhong = new KhoLanh.Core.Lan.LanPlan.Slot("x", "MAY-VAN-PHONG", new() { "192.168.1.11:47820" }, "", "quanly");
    s.Settings.Set("lan_plan", lp.ToJson());
    KhoLanh.Core.Lan.LanService.SetPublicUrl(s.Settings, "kho.kcenter.xyz");
    KhoLanh.App.Views.MayChuView? Mc() => (main.PageHost.Content as DongBoView)?.MayChu;

    // --- a) máy chủ
    main.Navigate("audit"); P(5); main.Navigate("dongbo"); P(40);
    if (main.PageHost.Content is not DongBoView dv) { Bad("dongbo không mở DongBoView"); s.Lan.Dispose(); Environment.Exit(1); return; }
    var heads = string.Join("|", dv.Tabs.Items.OfType<TabItem>().Select(t => KhoLanh.App.Controls.Icon.TextOf(t.Header)));
    var mc = dv.MayChu;
    Console.WriteLine($"[v213] tab: {heads} · tình huống: {mc.State} · máy đang nối {mc.MachineRows} · trùng sửa {mc.ConflictRows}");
    if (heads != "Máy chủ|Điện thoại|Sao lưu") Bad("cần đúng 3 tab Máy chủ · Điện thoại · Sao lưu");
    if (mc.State != "may-chu") Bad("máy chủ phải hiện tình huống may-chu");
    if (mc.MachineRows != 3) Bad("bảng Máy đang nối cần 3 máy (2 trong kho + 1 Internet)");
    if (mc.ConflictRows < 1) Bad("cần khung Trùng sửa cần xem (có 1 mục chờ)");
    var allTxt = string.Join("\n", mc.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Inlines is { Count: > 0 } il ? string.Concat(il.OfType<Avalonia.Controls.Documents.Run>().Select(r => r.Text)) : t.Text ?? ""));
    if (System.Text.RegularExpressions.Regex.IsMatch(allTxt, @"47\d\d\d|Cổng|cổng|mã LAN")) Bad("tab Máy chủ không được hiện cổng / mã LAN");
    if (allTxt.Contains("MAY-VAN-PHONG") || allTxt.Contains("dự phòng")) Bad("1.131: tab Máy chủ không còn hiện máy dự phòng (kế hoạch cũ còn ghi vẫn ẩn)");
    if (!allTxt.Contains("Máy chủ tắt")) Bad("1.131: thiếu dòng Máy chủ tắt → máy con làm riêng");
    CheckUnderNav(main, "v213-may-chu"); Snap(main, "v213-may-chu");
    mc.MachineFilter.Selected = 2; mc.Render(); P(10);
    Console.WriteLine($"[v213] lọc Qua Internet: {mc.MachineRows} máy");
    if (mc.MachineRows != 1) Bad("lọc Qua Internet cần 1 máy");
    Snap(main, "v213-may-chu-loc-internet");
    mc.MachineFilter.Selected = 0; mc.Render(); P(5);
    var more = mc.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "⋯ Thêm" && b.Flyout is MenuFlyout);
    if (more is null) Bad("thiếu nút ⋯ Thêm (Quản trị)");
    else
    {
        var items = ((MenuFlyout)more.Flyout!).Items.OfType<MenuItem>().Select(i => i.Header?.ToString()).ToList();
        Console.WriteLine($"[v213] ⋯ Thêm: {string.Join(" · ", items)}");
        if (!items.Contains("Địa chỉ Internet của máy chủ…") || !items.Contains("Nhật ký nối máy")) Bad("⋯ Thêm thiếu mục");
        more.Flyout!.ShowAt(more); P(10); SnapFlyout(main, more, "v213-may-chu-them"); more.Flyout.Hide(); P(5);
    }
    if (!mc.GetVisualDescendants().OfType<Button>().Any(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Tắt máy chủ" && b.Classes.Contains("danger"))) Bad("thiếu nút Tắt máy chủ (danger)");
    foreach (var (key, tab) in new[] { ("lan", "Máy chủ"), ("drive", "Máy chủ"), ("dulieu", "Máy chủ"), ("phone", "Điện thoại"), ("saoluu", "Sao lưu"), ("dcn", "Sao lưu") })
    {
        main.Navigate("audit"); P(5); main.Navigate(key); P(15);
        var h = (main.PageHost.Content as DongBoView)?.Tabs.SelectedItem is TabItem ti ? KhoLanh.App.Controls.Icon.TextOf(ti.Header) : null;
        Console.WriteLine($"[v213] khóa cũ \"{key}\" → {h}");
        if (h != tab) Bad($"khóa {key} mở {h}, cần {tab}");
    }

    // --- c) máy con mất máy chủ, có thay đổi chờ gửi
    KhoLanh.Core.Lan.LanService.Configure(s.Settings, s.Session, KhoLanh.Core.Lan.LanService.RoleClient, code);
    s.Settings.Set("lan_synced_at", DateTime.Now.AddMinutes(-47).ToString("s", System.Globalization.CultureInfo.InvariantCulture));
    s.ReloadLan(start: false);
    s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["ThuMayChu"] = new() { new System.Text.Json.Nodes.JsonObject { ["ma"] = "a" } } });
    main.Navigate("audit"); P(5); main.Navigate("dongbo"); P(30);
    Console.WriteLine($"[v213] máy con mất máy chủ: {Mc()?.State} · chờ gửi {s.Lan.PendingCount()}");
    if (Mc()?.State != "may-don-cho") Bad("máy con mất máy chủ có chờ gửi phải hiện may-don-cho");
    if (Mc()?.GetVisualDescendants().OfType<Button>().Any(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Nối lại ngay" && b.Classes.Contains("primary")) != true) Bad("thiếu nút Nối lại ngay");
    CheckUnderNav(main, "v213-may-don-cho"); Snap(main, "v213-may-don-cho");

    // --- d) máy đơn dùng bản Drive cá nhân của máy chủ
    s.Settings.Set("lan_offline_src", "MAY-CHU-KHO · sao lưu 26/11 22:00");
    main.Navigate("audit"); P(5); main.Navigate("dongbo"); P(30);
    Console.WriteLine($"[v213] máy đơn dùng bản Drive: {Mc()?.State}");
    if (Mc()?.State != "may-don-drive") Bad("máy đơn dùng bản Drive phải hiện may-don-drive");
    Snap(main, "v213-may-don-drive");
    s.Settings.Set("lan_offline_src", "");

    // --- e) máy đơn chưa bật LAN
    s.Settings.Set("lan_role", ""); s.Settings.Set("lan_serving", ""); s.ReloadLan(start: false);
    main.Navigate("audit"); P(5); main.Navigate("dongbo"); P(30);
    Console.WriteLine($"[v213] máy đơn: {Mc()?.State}");
    if (Mc()?.State != "may-don") Bad("máy đơn phải hiện may-don");
    if (Mc()?.GetVisualDescendants().OfType<Button>().Any(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Bật máy chủ trên máy này") != true) Bad("Quản trị cần nút Bật máy chủ trên máy này");
    CheckUnderNav(main, "v213-may-don"); Snap(main, "v213-may-don");
    if (navBad.Count > 0) ok = false;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v213) — ĐẠT: " : "Xong (v213) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.119: SHOTS_ONLY=v212 — chép chữ: chuột phải vào chữ thường → menu "Chép chữ này / Chép cả khung"; chữ trong nút không bật menu; hộp thông báo bôi đen được. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v212")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    var lv = new KhoLanh.App.Views.LanView();
    main.Show("lan", lv); P(40);
    bool Right(TextBlock t) { var e = new Avalonia.Input.ContextRequestedEventArgs { RoutedEvent = Control.ContextRequestedEvent }; t.RaiseEvent(e); P(5); return e.Handled; }
    var plain = main.PageHost.GetVisualDescendants().OfType<TextBlock>().First(t => t.IsEffectivelyVisible && t is not SelectableTextBlock && (t.Text?.Length ?? 0) > 3 && KhoLanh.App.Controls.CopyText.Eligible(t));
    var inBtn = main.PageHost.GetVisualDescendants().OfType<Button>().SelectMany(b => b.GetVisualDescendants().OfType<TextBlock>()).First(t => (t.Text?.Length ?? 0) > 0);
    var h1 = Right(plain); var h2 = Right(inBtn);
    Console.WriteLine($"[v212] chuột phải chữ «{plain.Text}» → menu chép: {h1} · chữ trong nút «{inBtn.Text}» → không menu: {!h2}");
    if (!h1 || h2) ok = false;
    Snap(main, "v212-chep-chu");
    Window? dlg = null;
    Window.WindowOpenedEvent.AddClassHandler<Window>((w, _) => { if (w.Title == "Thông báo thử") dlg = w; }, Avalonia.Interactivity.RoutingStrategies.Direct);
    _ = KhoLanh.App.Ui.Message(main, "Câu báo thử: mã LSX 26.09.020 — bôi đen để chép.", "Thông báo thử"); P(30);
    var sel = dlg?.GetVisualDescendants().OfType<SelectableTextBlock>().Any(t => t.Text?.Contains("26.09.020") == true) == true;
    Console.WriteLine($"[v212] hộp thông báo có chữ bôi đen được: {sel}");
    if (!sel) ok = false;
    dlg?.Close();
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v212) — ĐẠT: " : "Xong (v212) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.118: SHOTS_ONLY=v211 — Máy chủ LAN › Máy đang nối: 2 bảng (trong mạng LAN / qua Internet), có cột Tài khoản. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v211")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    System.Text.Json.Nodes.JsonObject Beat(string id, string name, string user) => new()
    { ["k"] = KhoLanh.Core.Lan.LanService.ParseCode(s.Lan.ConnectionCode()).Item2, ["op"] = "beat", ["m"] = id, ["mn"] = name, ["r"] = KhoLanh.Core.Lan.LanService.RoleClient, ["u"] = user, ["pend"] = 0,
      ["a"] = new System.Text.Json.Nodes.JsonArray("192.168.1.20:47820") };
    s.Lan.Handle(Beat("m-kho1", "MAY-KHO-1", "thang"));
    s.Lan.Handle(Beat("m-kho2", "MAY-KETOAN", "lan"));
    s.Lan.Handle(Beat("m-nha", "LAPTOP-NHA", "khoa"), "", netIp: "113.161.40.12");
    var lv = new KhoLanh.App.Views.LanView();
    main.Show("lan", lv); P(40);
    var g1 = lv.FindControl<DataGrid>("MachinesGrid")!; var g2 = lv.FindControl<DataGrid>("NetMachinesGrid")!;
    int N(DataGrid g) => (g.ItemsSource as System.Collections.IEnumerable)?.Cast<object>().Count() ?? 0;
    var t2 = lv.FindControl<TextBlock>("NetMachinesTitle")!.Text;
    Console.WriteLine($"[v211] LAN: {N(g1)} máy · Internet: {N(g2)} máy · {t2}");
    if (N(g1) != 2 || N(g2) != 1 || t2?.Contains("1 máy") != true) ok = false;
    Snap(main, "v211-may-dang-noi-2-loai");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v211) — ĐẠT: " : "Xong (v211) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.117: SHOTS_ONLY=v210 — Nhập liệu › Danh sách trang: viền từng dòng + ô tích / chọn tất cả; Mẫu: cột hệ thống (Size, Đặc tính…) khóa cứng, chỉ đổi tên. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v210")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    var kk = KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke");
    foreach (var n in new[] { "Kho 2 E dãy 01 25-11-2026", "Kho 2 E dãy 02 25-11-2026", "Kho 2 E dãy 03 25-11-2026", "Kiểm kê 25/11/2026" }) s.Entry.Create(n, kk);
    main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    var tabs = ev.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "Tabs");
    tabs.SelectedIndex = 1; P(30);
    var pg = (KhoLanh.App.Controls.SheetGrid)typeof(KhoLanh.App.Views.EntryView).GetField("_pg", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ev)!;
    var items = ((System.Collections.Generic.List<KhoLanh.App.Views.EntryView.Item>)typeof(KhoLanh.App.Views.EntryView).GetField("_shown", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ev)!).ToList();
    var del = ev.GetVisualDescendants().OfType<Button>().First(b => b.Name == "DeleteButton");
    // 1.309: danh sách trang là SheetGrid — tích 2 dòng bằng API lưới → nút Xóa ghi 2 trang; tích hết → n trang; có dòng tìm theo cột
    pg.SetChecked(new[] { 1, 2 }, true); P(5);
    Console.WriteLine($"[v210] lưới danh sách: {pg.Model.RowCount} dòng · {pg.Model.ColCount} cột · tích 2 dòng → nút: {del.Content}");
    if (pg.Model.RowCount != items.Count || del.Content?.ToString() != "Xóa 2 trang" || items.Count(i => i.Checked) != 2) ok = false;
    Snap(main, "v210-danh-sach-tich");
    pg.SetChecked(Enumerable.Range(0, items.Count), true); P(5);
    Console.WriteLine($"[v210] chọn tất cả: {items.Count(i => i.Checked)}/{items.Count} · nút: {del.Content}");
    if (items.Any(i => !i.Checked)) ok = false;
    pg.SetChecked(Enumerable.Range(0, items.Count), false); P(3);
    main.Navigate("trangmau"); P(30);   // 1.504: tab Mẫu → Hệ thống › Trang mẫu
    var mg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(g => g.IsEffectivelyVisible);
    _ = ((TrangMauView)main.PageHost.Content!).Chon("kk", "kiem-ke"); P(10);
    var mm = mg.Model;
    int Row(string h) => Enumerable.Range(0, mm.RowCount).First(r => mm.Get(r, 0) == h);
    var size = Row("Size");
    mm.SetCells(new[] { (size, 3, ""), (size, 1, "Số") }); P(3);
    mm.DeleteRows(Row("Đặc tính"), Row("Đặc tính")); P(3);
    mm.Set(size, 0, "Size hàng"); P(3);
    var kept = mm.Get(size, 3); var stillDt = Enumerable.Range(0, mm.RowCount).Any(r => mm.Get(r, 0) == "Đặc tính");
    Console.WriteLine($"[v210] Size: tự điền = {kept} · kiểu = {mm.Get(size, 1)} · tên = {mm.Get(size, 0)} · Đặc tính còn = {stillDt}");
    if (kept.Length == 0 || mm.Get(size, 1) != "Chữ" || mm.Get(size, 0) != "Size hàng" || !stillDt) ok = false;
    mg.Select(size, 3); P(3); mg.BeginEdit(null, force: true); P(5);
    var ed = mg.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsVisible);
    Console.WriteLine($"[v210] nhấn đúp ô Tự điền hệ thống: mở sửa = {ed is not null}");
    if (ed is not null) ok = false;
    Snap(main, "v210-mau-cot-he-thong");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v210) — ĐẠT: " : "Xong (v210) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.293: SHOTS_ONLY=v293 — lọc theo màu nền / màu chữ như Excel (SheetGrid.SetColorFilter). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v293")
{
    var gm = new KhoLanh.Core.Grid.GridModel();
    gm.Load(new[] { new KhoLanh.Core.Grid.GridColumn { Header = "A", Width = 100 }, new KhoLanh.Core.Grid.GridColumn { Header = "B", Width = 100 } },
        Enumerable.Range(0, 30).Select(r => new[] { "a" + r, "b" + r }));
    var gr = new KhoLanh.App.Controls.SheetGrid(gm)
    {
        CellBackground = (r, c) => c == 0 && r % 3 == 0 ? KhoLanh.App.AppTheme.Brush("#FFE680") : c == 0 && r % 3 == 1 ? KhoLanh.App.AppTheme.Brush("#E3F4EA") : null,
        CellForeground = (r, c) => c == 0 && r < 5 ? KhoLanh.App.AppTheme.Brush("#B42318") : null,
    };
    var okc = true;
    gr.SetColorFilter(0, false, "#FFE680");
    Console.WriteLine($"[v293] màu nền vàng: {gr.ShownRows.Count} dòng (cần 10)"); okc &= gr.ShownRows.Count == 10 && gr.ShownRows.All(r => r % 3 == 0);
    gr.SetColorFilter(0, false, "");
    Console.WriteLine($"[v293] không màu: {gr.ShownRows.Count} dòng (cần 10)"); okc &= gr.ShownRows.Count == 10 && gr.ShownRows.All(r => r % 3 == 2);
    gr.SetColorFilter(0, true, "#B42318");
    Console.WriteLine($"[v293] chữ đỏ: {gr.ShownRows.Count} dòng (cần 5)"); okc &= gr.ShownRows.Count == 5;
    gr.SetColorFilter(0, false, null);
    Console.WriteLine($"[v293] bỏ lọc: {gr.ShownRows.Count} dòng (cần 30)"); okc &= gr.ShownRows.Count == 30 && !gr.IsFiltered;
    if (!okc) { Console.WriteLine("[v293] HỎNG"); Environment.Exit(1); }
    Environment.Exit(0);
}
// 1.368: SHOTS_ONLY=menu368 — menu chuột phải gọn như Excel: Lọc theo ô, Ẩn / Hiện dòng + cột, Độ rộng cột, dán chuyển vị. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "menu368")
{
    var gm = new KhoLanh.Core.Grid.GridModel();
    gm.Load(new[] { new KhoLanh.Core.Grid.GridColumn { Header = "A", Width = 100 }, new KhoLanh.Core.Grid.GridColumn { Header = "B", Width = 100 }, new KhoLanh.Core.Grid.GridColumn { Header = "C", Width = 100 } },
        Enumerable.Range(0, 30).Select(r => new[] { "a" + (r % 3), "b" + r, "c" + r }));
    var gr = new KhoLanh.App.Controls.SheetGrid(gm);
    var okm = true;
    void Chk(string t, bool v) { Console.WriteLine($"[menu368] {t}: {(v ? "đạt" : "HỎNG")}"); okm &= v; }
    gr.Select(1, 0); gr.FilterByCellValue();
    Chk("lọc theo ô a1 → 10 dòng", gr.ShownRows.Count == 10 && gr.ShownRows.All(r => r % 3 == 1));
    gr.ClearFilters();
    gr.Select(2, 0); gr.Select(4, 0, extend: true); gr.HideSelection();
    Chk("ẩn dòng 2–4 → 27 dòng", gr.ShownRows.Count == 27 && !gr.ShownRows.Contains(3));
    gr.UnhideAll();
    Chk("hiện lại → 30 dòng", gr.ShownRows.Count == 30 && !gr.IsFiltered);
    gr.Select(0, 1); gr.Select(29, 1, extend: true); gr.HideSelection();
    Chk("ẩn cột B", gm.Columns[1].Width == 0 && gr.ShownRows.Count == 30);
    gr.UnhideAll();
    Chk("hiện cột B lại 100", Math.Abs(gm.Columns[1].Width - 100) < 0.5);
    Chk("chuyển vị 2×3 → 3×2", KhoLanh.App.Controls.SheetGrid.TransposeTsv("1\t2\t3\n4\t5\t6") == "1\t4\n2\t5\n3\t6");
    var surf = (Avalonia.Controls.Control)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(gr)!;
    var heads = surf.ContextMenu!.Items.OfType<Avalonia.Controls.MenuItem>().Select(i => i.Header as string ?? "").ToList();
    Console.WriteLine("[menu368] " + string.Join(" | ", heads));
    Chk("menu có Cắt, Dán đặc biệt, Lọc, Ẩn, Hiện, Khác và không ghi phím tắt", new[] { "Cắt", "Dán đặc biệt", "Lọc", "Ẩn", "Hiện", "Khác" }.All(heads.Contains) && surf.ContextMenu!.Items.OfType<Avalonia.Controls.MenuItem>().All(i => i.InputGesture is null));
    if (!okm) { Console.WriteLine("[menu368] HỎNG"); Environment.Exit(1); }
    Environment.Exit(0);
}
// 1.422: SHOTS_ONLY=luoi422 — Nhập kiểm kê: Ctrl+D 1 dòng nhiều cột chép cả dòng trên; bôi đen tất cả rồi kéo viền 1 cột / 1 dòng (chuột thật)
// → mọi cột đang chọn cùng rộng, cả bảng cùng cao. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "luoi422")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Chk(string n, bool c) { Console.WriteLine($"[luoi422] {(c ? "ĐẠT" : "HỎNG")} {n}"); ok &= c; }
    const Avalonia.Input.RawInputModifiers No = Avalonia.Input.RawInputModifiers.None;
    void Key(Avalonia.Input.Key k, Avalonia.Input.RawInputModifiers md, Avalonia.Input.PhysicalKey pk) { main.KeyPress(k, md, pk, null); main.KeyRelease(k, md, pk, null); P(10); }
    s.Entry.Create("Lưới 422", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    var combo = ev.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "PageCombo");
    combo.SelectedItem = combo.ItemsSource!.Cast<object>().First(i => i.ToString()!.Contains("Lưới 422")); P(30);
    var grid = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    var m = grid.Model;
    int Col(string h) => Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == h);
    int vt = Col("Vị trí"), ma = Col("Mã hàng"), sz = Col("Size");
    m.Set(0, vt, "TG4.L.12.7.3"); m.Set(0, ma, "VRHLITYXXXR003140JRA1"); m.Set(0, sz, "31/40"); P(10);
    // Ctrl+D: chọn dòng 2 (trống), từ Vị trí đến Size
    grid.Select(1, vt); grid.Select(1, sz, extend: true); P(5);
    var sv = (Avalonia.Visual)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(grid)!;
    ((Avalonia.Input.IInputElement)sv).Focus(); P(3);
    Key(Avalonia.Input.Key.D, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.D);
    Chk("Ctrl+D 1 dòng × 3 cột chép cả dòng trên", m.Get(1, vt) == "TG4.L.12.7.3" && m.Get(1, ma) == "VRHLITYXXXR003140JRA1" && m.Get(1, sz) == "31/40");
    // Ctrl+C / Ctrl+V vùng 2 dòng × 3 cột → dán vào dòng 3
    grid.Select(0, vt); grid.Select(1, sz, extend: true); P(3);
    Key(Avalonia.Input.Key.C, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.C);
    grid.Select(2, vt); P(3);
    Key(Avalonia.Input.Key.V, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.V); P(10);
    Chk("Ctrl+C / Ctrl+V vùng 2 × 3", m.Get(2, vt) == "TG4.L.12.7.3" && m.Get(3, ma) == "VRHLITYXXXR003140JRA1" && m.Get(3, sz) == "31/40");
    // bôi đen tất cả rồi kéo viền phải cột Mã hàng
    Key(Avalonia.Input.Key.A, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.A);
    Avalonia.Point At(double x, double y) => sv.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    var bx = grid.ColX(ma) + m.Columns[ma].Width; var by = KhoLanh.App.Controls.SheetGrid.HeadH / 2;
    var w0 = m.Columns[ma].Width;
    main.MouseMove(At(bx, by), No); main.MouseDown(At(bx, by), Avalonia.Input.MouseButton.Left, No); P(3);
    main.MouseMove(At(bx + 40, by), Avalonia.Input.RawInputModifiers.LeftMouseButton); P(3);
    main.MouseUp(At(bx + 40, by), Avalonia.Input.MouseButton.Left, No); P(10);
    var vis = Enumerable.Range(0, m.ColCount).Where(c => m.Columns[c].Width >= 4).ToList();
    Console.WriteLine($"[luoi422] rộng: {string.Join(", ", vis.Select(c => m.Columns[c].Width))}");
    Chk("bôi đen tất cả + kéo 1 cột → mọi cột cùng rộng", vis.All(c => Math.Abs(m.Columns[c].Width - (w0 + 40)) < 0.6));
    // kéo viền dưới dòng 3 ở cột số dòng xuống 10 px × 3
    var rh0 = grid.RH; var ry = grid.TopH + 3 * rh0; var rx = grid.NumW / 2;
    main.MouseMove(At(rx, ry), No); main.MouseDown(At(rx, ry), Avalonia.Input.MouseButton.Left, No); P(3);
    main.MouseMove(At(rx, ry + 30), Avalonia.Input.RawInputModifiers.LeftMouseButton); P(3);
    main.MouseUp(At(rx, ry + 30), Avalonia.Input.MouseButton.Left, No); P(10);
    Console.WriteLine($"[luoi422] cao dòng {rh0} → {grid.RH}");
    Chk("kéo viền dòng → cả bảng cao thêm 10", Math.Abs(grid.RH - (rh0 + 10)) < 0.6);
    Chk("dữ liệu không đổi khi kéo", m.Get(0, vt) == "TG4.L.12.7.3" && m.Get(3, sz) == "31/40");
    Snap(main, "422-chon-tat-ca-keo-cot-dong");
    grid.RowHeightOverride = double.NaN; P(5);
    Chk("bỏ chiều cao riêng → về mặc định", Math.Abs(grid.RH - rh0) < 0.1);
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (luoi422) — ĐẠT: " : "Xong (luoi422) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.307: SHOTS_ONLY=keodien307 — Nhập kiểm kê: kéo ô vuông góc cột Vị trí xuống DÒNG TRỐNG (chuột thật) → điền tăng dần. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "keodien307")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.Entry.Create("Kéo điền vị trí", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    var combo = ev.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "PageCombo");
    combo.SelectedItem = combo.ItemsSource!.Cast<object>().First(i => i.ToString()!.Contains("Kéo điền vị trí")); P(30);
    var grid = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    var m = grid.Model;
    var vt = Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == "Vị trí");
    m.Set(0, vt, "TG2.E.04.2.3"); m.Set(1, vt, "TG2.E.04.2.4"); grid.Select(1, vt); P(10);
    var rows0 = m.RowCount;
    var sv = (Avalonia.Visual)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(grid)!;
    var hx = grid.ColX(vt) + m.Columns[vt].Width - 1; var hy = grid.TopH + (grid.VR - grid.TopRow + 1) * KhoLanh.App.Controls.SheetGrid.RowH - 1;
    Avalonia.Point At(double x, double y) => sv.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    var to = At(hx - 20, hy + KhoLanh.App.Controls.SheetGrid.RowH * 4 - 4);
    const Avalonia.Input.RawInputModifiers No = Avalonia.Input.RawInputModifiers.None;
    main.MouseMove(At(hx, hy), No); main.MouseDown(At(hx, hy), Avalonia.Input.MouseButton.Left, No); P(3);
    main.MouseMove(to, Avalonia.Input.RawInputModifiers.LeftMouseButton); P(3);
    main.MouseUp(to, Avalonia.Input.MouseButton.Left, No); P(10);
    var got = string.Join(", ", Enumerable.Range(2, 4).Select(r => m.Get(r, vt)));
    var ok = rows0 == 2 && m.RowCount == 6 && got == "TG2.E.04.2.5, TG2.E.04.2.6, TG2.E.04.2.7, TG2.E.04.2.8";
    Console.WriteLine($"[keodien307] {rows0} → {m.RowCount} dòng: {got}");
    Snap(main, "keo-dien-vi-tri-dong-trong");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (keodien307) — ĐẠT: " : "Xong (keodien307) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.243: SHOTS_ONLY=v260 — Nhập liệu: xóa 1 dòng giữa bảng → lưới ở lại đúng vị trí (không nhảy xuống cuối). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v260")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    s.Entry.Create("Xóa dòng giữ vị trí", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    var combo = ev.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "PageCombo");
    combo.SelectedItem = combo.ItemsSource!.Cast<object>().First(i => i.ToString()!.Contains("Xóa dòng giữ")); P(30);
    var grid = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    var m = grid.Model;
    int Col(string h) => Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == h);
    m.SetCells(Enumerable.Range(0, 80).Select(r => (r, Col("Ghi chú"), "dòng " + r))); P(10);
    grid.TopRow = 30; grid.Select(40, Col("Ghi chú")); P(10);
    var top0 = grid.TopRow;
    typeof(KhoLanh.App.Controls.SheetGrid).GetMethod("DeleteSelectedRows", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(grid, null);
    P(20);
    var save = (Task)typeof(KhoLanh.App.Views.EntryView).GetMethod("SaveAsync", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(ev, new object[] { true })!;
    while (!save.IsCompleted) { Thread.Sleep(20); Pump(); }   // DispatcherTimer không chạy ở công cụ chụp → gọi thẳng lượt tự lưu
    P(100);
    Console.WriteLine($"[v260] trước: TopRow {top0}, dòng 40 · sau: TopRow {grid.TopRow}, dòng chọn {grid.Selection.R1}, nội dung '{m.Get(grid.Selection.R1, Col("Ghi chú"))}'");
    if (grid.Selection.R1 != 40 || Math.Abs(grid.TopRow - top0) > 1 || m.Get(40, Col("Ghi chú")) != "dòng 41") ok = false;
    // kiểu 2: chọn NGUYÊN dòng (bấm số dòng) rồi xóa; kiểu 3: bảng đang sắp xếp
    void Del() { typeof(KhoLanh.App.Controls.SheetGrid).GetMethod("DeleteSelectedRows", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(grid, null); P(10); }
    grid.TopRow = 20; grid.Select(30, 0); grid.Select(30, m.ColCount - 1, extend: true); P(5);
    grid.OffsetX = 0; grid.UpdateScrollPublic(); P(3); var t1 = grid.TopRow; Del();
    Console.WriteLine($"[v260] nguyên dòng: TopRow {t1} → {grid.TopRow}, dòng chọn {grid.Selection.R1}, OffsetX {grid.OffsetX}, cột {grid.Selection.C1}");
    if (grid.Selection.R1 != 30 || Math.Abs(grid.TopRow - t1) > 1 || grid.OffsetX > 1 || grid.Selection.C1 != 0) ok = false;
    grid.SetSort(Col("Ghi chú"), false); P(10);
    grid.TopRow = 20; grid.Select(30, Col("Ghi chú")); P(5);
    var t2 = grid.TopRow; var r2 = grid.VR; Del();
    Console.WriteLine($"[v260] đang sắp xếp: TopRow {t2} → {grid.TopRow}, dòng nhìn thấy {r2} → {grid.VR}");
    if (grid.VR != r2 || Math.Abs(grid.TopRow - t2) > 1) ok = false;
    grid.SetSort(-1, null); P(5);
    grid.TopRow = 100000; grid.UpdateScrollPublic(); P(5);   // cuộn hết cỡ xuống đáy (kể cả dòng trống dự phòng)
    var t3 = grid.TopRow; grid.Select(grid.TopRow + 3, Col("Ghi chú")); P(5); var r3 = grid.VR; Del();
    Console.WriteLine($"[v260] cuộn đáy: TopRow {t3} → {grid.TopRow}, dòng nhìn thấy {r3} → {grid.VR}");
    if (grid.VR != r3 || grid.TopRow < t3 - 1) ok = false;
    // chèn dòng (menu chuột phải): dòng trống chèn đúng chỗ, các dòng dưới dời xuống
    grid.Select(10, Col("Ghi chú")); P(3);
    var n0 = m.RowCount; var g10 = m.Get(10, Col("Ghi chú"));
    var surf = (Avalonia.Controls.Control)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(grid)!;
    var ins = surf.ContextMenu!.Items.OfType<Avalonia.Controls.MenuItem>().First(i => (i.Header as string) == "Chèn dòng phía trên");
    ins.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Avalonia.Controls.MenuItem.ClickEvent)); P(60);
    Console.WriteLine($"[v260] chèn dòng: {n0} → {m.RowCount} dòng, ô cũ ở dòng 10 '{g10}' → dòng 10 '{m.Get(10, Col("Ghi chú"))}' · dòng 11 '{m.Get(11, Col("Ghi chú"))}'");
    if (m.RowCount != n0 + 1 || m.Get(10, Col("Ghi chú")) != "" || m.Get(11, Col("Ghi chú")) != g10) ok = false;
    // 1.247: Ctrl + "+" chèn dòng dưới, Alt + Delete xóa dòng, kéo ô vuông góc cột Vị trí → tăng số cuối
    void Key(Avalonia.Input.Key k, Avalonia.Input.RawInputModifiers md, Avalonia.Input.PhysicalKey pk) { main.KeyPress(k, md, pk, null); main.KeyRelease(k, md, pk, null); P(10); }
    grid.Focus(); grid.Select(5, Col("Ghi chú")); P(3);
    var n1 = m.RowCount; var g6 = m.Get(6, Col("Ghi chú"));
    grid.TopRow = 0; grid.OffsetX = 0; grid.UpdateScrollPublic(); grid.Select(5, 0); grid.Select(5, m.ColCount - 1, extend: true); grid.OffsetX = 0; grid.UpdateScrollPublic(); P(3);   // chọn nguyên dòng
    Key(Avalonia.Input.Key.OemPlus, Avalonia.Input.RawInputModifiers.Control | Avalonia.Input.RawInputModifiers.Shift, Avalonia.Input.PhysicalKey.Equal);
    P(10); Console.WriteLine($"[v260] chèn khi chọn nguyên dòng: OffsetX {grid.OffsetX}, cột {grid.Col}");
    if (grid.OffsetX > 1 || grid.Col != 0) ok = false;
    Console.WriteLine($"[v260] Ctrl + \"+\": {n1} → {m.RowCount} dòng, dòng 6 '{m.Get(6, Col("Ghi chú"))}', dòng 7 '{m.Get(7, Col("Ghi chú"))}'");
    if (m.RowCount != n1 + 1 || m.Get(6, Col("Ghi chú")) != "" || m.Get(7, Col("Ghi chú")) != g6) ok = false;
    grid.Select(6, Col("Ghi chú")); P(3);
    Key(Avalonia.Input.Key.Delete, Avalonia.Input.RawInputModifiers.Alt, Avalonia.Input.PhysicalKey.Delete);
    Console.WriteLine($"[v260] Alt + Delete: {m.RowCount} dòng, dòng 6 '{m.Get(6, Col("Ghi chú"))}'");
    if (m.RowCount != n1 || m.Get(6, Col("Ghi chú")) != g6) ok = false;
    var vt = Col("Vị trí");
    m.Set(60, vt, "TG2.E.01.1.1"); grid.TopRow = 55; grid.Select(60, vt); P(5);
    grid.FillTo(1, grid.VR + 3); P(5);
    var got = string.Join(", ", Enumerable.Range(61, 3).Select(r => m.Get(r, vt)));
    Console.WriteLine($"[v260] kéo Vị trí: {got}");
    if (got != "TG2.E.01.1.2, TG2.E.01.1.3, TG2.E.01.1.4") ok = false;
    m.Set(60, Col("Ghi chú"), "IMA1"); grid.Select(60, Col("Ghi chú")); P(3); grid.FillTo(1, grid.VR + 2); P(3);
    if (m.Get(62, Col("Ghi chú")) != "IMA1") { ok = false; Console.WriteLine("[v260] cột khác phải chép, không tăng"); }
    // kéo bằng chuột thật: ô vuông góc dưới phải → xuống 2 dòng
    m.Set(70, vt, "E.01.1.1"); grid.TopRow = 62; grid.OffsetX = 0; grid.UpdateScrollPublic(); grid.Select(70, vt); P(5);
    var sv = (Avalonia.Visual)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_surface", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(grid)!;
    var hx = grid.ColX(vt) + m.Columns[vt].Width - 1; var hy = grid.TopH + (grid.VR - grid.TopRow + 1) * KhoLanh.App.Controls.SheetGrid.RowH - 1;
    Avalonia.Point At(double x, double y) => sv.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    const Avalonia.Input.RawInputModifiers No = Avalonia.Input.RawInputModifiers.None;
    main.MouseMove(At(hx, hy), No); main.MouseDown(At(hx, hy), Avalonia.Input.MouseButton.Left, No); P(3);
    main.MouseMove(At(hx - 20, hy + KhoLanh.App.Controls.SheetGrid.RowH * 2 - 4), Avalonia.Input.RawInputModifiers.LeftMouseButton); P(3);
    main.MouseUp(At(hx - 20, hy + KhoLanh.App.Controls.SheetGrid.RowH * 2 - 4), Avalonia.Input.MouseButton.Left, No); P(10);
    var got2 = string.Join(", ", Enumerable.Range(71, 3).Select(r => m.Get(r, vt)));
    Console.WriteLine($"[v260] kéo chuột thật: {got2}");
    if (!got2.Contains("E.01.1.2, ") || !got2.Contains("E.01.1.3")) ok = false;   // «E.01.1.1» được chuẩn hóa theo kho dòng trên (TG2.…)
    Snap(main, "v260-xoa-dong-giu-vi-tri");
    // 1.248: tab Danh sách trang có nút Gộp trang + Xuất Excel
    ev.GetVisualDescendants().OfType<TabControl>().First(t => t.Name == "Tabs").SelectedIndex = 1; P(20);
    var btns = ev.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Name).ToList();
    Console.WriteLine($"[v260] nút Danh sách trang: {string.Join(", ", btns.Where(n => n is not null))}");
    if (!btns.Contains("MergeButton") || !btns.Contains("ExportPagesButton") || !btns.Contains("LuuTruButton")) ok = false;
    Snap(main, "v260-danh-sach-trang");
    {   // 1.256: mở module = bảng trống như Excel (không tự mở trang cũ); gõ vào mới tạo trang
        var bfD = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var nPages = s.Entry.Pages().Count;
        main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
        var ev2 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
        var pg0 = typeof(KhoLanh.App.Views.EntryView).GetField("_page", bfD)!.GetValue(ev2);
        var draft = (bool)typeof(KhoLanh.App.Views.EntryView).GetField("_draft", bfD)!.GetValue(ev2)!;
        var g2 = ev2.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        Console.WriteLine($"[v260] mở module: trang đang mở {(pg0 is null ? "(không)" : "CÓ")} · bảng trống {draft} · {g2.Model.ColCount - 1} cột · {nPages} trang");
        if (pg0 is not null || !draft) ok = false;
        Snap(main, "v260-mo-bang-trong");
        g2.Model.SetCells(new[] { (0, 0, "E.01.1.1"), (0, 1, "5") }); P(30);
        var pg1n = typeof(KhoLanh.App.Views.EntryView).GetField("_page", bfD)!.GetValue(ev2) as KhoLanh.Core.Entry.EntryService.PageInfo;
        P(120);
        Console.WriteLine($"[v260] gõ vào bảng trống → trang «{pg1n?.Name}» · {s.Entry.Pages().Count} trang");
        if (pg1n is null || s.Entry.Pages().Count != nPages + 1) ok = false;
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v260) — ĐẠT: " : "Xong (v260) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.116: SHOTS_ONLY=v209 — Nhập liệu kiểm kê: gõ lô "22.05 L16" → "22.05.<năm> L16"; ô tự điền (Ngày nhập) khóa tạm: gõ không sửa, nhấn đúp mới sửa. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v209")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    s.Entry.Create("Kiểm kê khóa tạm", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    var combo = ev.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "PageCombo");
    combo.SelectedItem = combo.ItemsSource!.Cast<object>().First(i => i.ToString()!.Contains("khóa tạm")); P(30);
    var grid = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    var m = grid.Model;
    int Col(string h) => Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == h);
    m.SetCells(new[] { (0, Col("Vị trí"), "TG1.A.01.1.1"), (0, Col("Mã hàng"), "VRHLBTNXECR00162IMA1"), (0, Col("Số lượng"), "5") }); P(5);
    m.Set(0, Col("Lô"), "22.05 L16"); P(5);
    var lo = m.Get(0, Col("Lô")); var ngay = m.Get(0, Col("Ngày nhập"));
    Console.WriteLine($"[v209] lô: {lo} · ngày nhập tự điền: {ngay}");
    if (lo != $"22.05.{(new DateTime(DateTime.Today.Year, 5, 22) > DateTime.Today ? DateTime.Today.Year - 1 : DateTime.Today.Year)} L16" || ngay.Length == 0) ok = false;
    grid.Select(0, Col("Ngày nhập")); P(5);
    grid.BeginEdit("x"); P(5);                       // như gõ phím
    var editor = grid.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsVisible);
    var status = ev.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "StatusText").Text ?? "";
    Console.WriteLine($"[v209] gõ vào ô tự điền: mở sửa = {editor is not null} · {status}");
    if (editor is not null || !status.Contains("nhấn đúp")) ok = false;
    Snap(main, "v209-o-tu-dien-khoa-tam");
    grid.BeginEdit(null, force: true); P(5);           // như nhấn đúp
    editor = grid.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsVisible);
    Console.WriteLine($"[v209] nhấn đúp: mở sửa = {editor is not null} · nội dung {editor?.Text}");
    if (editor is null || editor.Text != ngay) ok = false;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v209) — ĐẠT: " : "Xong (v209) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.115: SHOTS_ONLY=v208 — Nhập liệu: mẫu Kiểm kê có Lô · Đặc tính trước Ghi chú; nút "Đóng trang" đóng trang đang mở (không tự mở trang khác). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v208")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    var pg = s.Entry.Create("Kiểm kê thử 26-11-2026", KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    var heads = string.Join(" | ", pg.Columns.Select(c => c.Header));
    Console.WriteLine("[v208] cột: " + heads);
    if (!heads.Contains("Tổng Net(kg) | Lô | Đặc tính | Ghi chú")) ok = false;
    main.Show("m6", new KhoLanh.App.Views.EntryView()); P(40);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    var combo = ev.GetVisualDescendants().OfType<ComboBox>().First(c => c.Name == "PageCombo");
    var item = combo.ItemsSource!.Cast<object>().FirstOrDefault(i => i.ToString()!.Contains("Kiểm kê thử"));
    if (item is not null) { combo.SelectedItem = item; P(30); }
    var close = ev.GetVisualDescendants().OfType<Button>().First(b => b.Name == "CloseButton");
    var grid = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    Console.WriteLine($"[v208] trang mở: lưới hiện {grid.IsVisible} · nút Đóng trang hiện {close.IsVisible}");
    if (!grid.IsVisible || !close.IsVisible) ok = false;
    Snap(main, "v208-kiem-ke-lo-dac-tinh");
    close.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(30);
    var empty = ev.GetVisualDescendants().OfType<TextBlock>().First(t => t.Name == "EmptyText");
    Console.WriteLine($"[v208] sau Đóng trang: lưới hiện {grid.IsVisible} · ô trang = {combo.SelectedItem?.ToString() ?? "(trống)"} · {empty.Text}");
    if (grid.IsVisible || combo.SelectedItem is not null || !empty.IsVisible || close.IsVisible) ok = false;
    Snap(main, "v208-dong-trang");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v208) — ĐẠT: " : "Xong (v208) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.114: SHOTS_ONLY=v207 — khôi phục 2 chế độ: máy đã tách riêng thấy nút "Nối lại mạng LAN" (Giữa các máy › Chỉ máy này); máy chủ LAN bị khóa khôi phục. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v207")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    s.Settings.Set("lan_role", ""); s.Settings.Set("lan_serving", ""); s.ReloadLan(start: false);   // như máy vừa khôi phục ngoài LAN: tách riêng
    s.Settings.Set(KhoLanh.Core.Services.BackupService.DetachedKey, "1");
    main.Navigate("lan"); P(40);
    var cards = main.PageHost.GetVisualDescendants().OfType<Button>().ToList();
    var choose = main.PageHost.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "Chỉ máy này");
    if (choose?.GetVisualAncestors().OfType<Button>().FirstOrDefault() is { } cb) { cb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(30); }
    else if (choose?.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Cursor is not null) is { } bb)
    {
        var pt = bb.TranslatePoint(new Avalonia.Point(20, 10), main)!.Value;
        main.MouseDown(pt, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); main.MouseUp(pt, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); P(30);
    }
    var rejoin = main.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Nối lại mạng LAN" && b.IsEffectivelyVisible);
    Console.WriteLine($"[v207] nút Nối lại mạng LAN: {rejoin is not null}");
    if (rejoin is null) ok = false;
    Snap(main, "v207-noi-lai-lan");
    s.Settings.Set(KhoLanh.Core.Services.BackupService.DetachedKey, "");
    int Free() { var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); var p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    KhoLanh.Core.Lan.LanService.Configure(s.Settings, s.Session, KhoLanh.Core.Lan.LanService.RoleServer, null, Free());
    s.ReloadLan(start: true);
    for (var i = 0; i < 100 && !s.Lan.Serving; i++) P(5);
    var lockMsg = KhoLanh.Core.AppServices.RestoreLock(s.Lan) ?? "";
    Console.WriteLine($"[v207] máy chủ: {s.Lan.Serving} · khóa: {lockMsg}");
    if (!lockMsg.Contains("MÁY CHỦ")) ok = false;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v207) — ĐẠT: " : "Xong (v207) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.113: SHOTS_ONLY=v204 — Máy chủ từ xa (Cloudflare Tunnel): ô "Địa chỉ từ xa" ở Đồng bộ & sao lưu › Giữa các máy › Máy chủ LAN, mã LAN chứa địa chỉ,
// "Kiểm tra nối từ xa" qua HTTP thật (127.0.0.1 thay cho Cloudflare). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v204")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    int Free() { var l = new System.Net.Sockets.TcpListener(System.Net.IPAddress.Loopback, 0); l.Start(); var p = ((System.Net.IPEndPoint)l.LocalEndpoint).Port; l.Stop(); return p; }
    var tcp = Free(); var hp = Free();
    s.Settings.Set("lan_http_port", hp.ToString());
    KhoLanh.Core.Lan.LanService.Configure(s.Settings, s.Session, KhoLanh.Core.Lan.LanService.RoleServer, null, tcp);
    KhoLanh.Core.Lan.LanService.SetPublicUrl(s.Settings, $"http://127.0.0.1:{hp}");
    s.ReloadLan(start: true);
    for (var i = 0; i < 100 && !s.Lan.Serving; i++) P(5);
    var test = "";
    // chặn luồng giao diện như Trợ lý quét nền: máy chủ đường hầm phải trả lời được (không bám luồng giao diện)
    try { test = Task.Run(() => s.Lan.TestPublicAsync()).GetAwaiter().GetResult(); } catch (Exception ex) { test = "LỖI " + ex.Message; }
    var (addrs, _) = KhoLanh.Core.Lan.LanService.ParseCode(s.Lan.ConnectionCode());
    Console.WriteLine($"[v204] máy chủ: {s.Lan.Serving} · mã LAN: {string.Join(" ; ", addrs)} · tự thử: {test}");
    if (!test.Contains("đang làm máy chủ") || !addrs.Contains($"http://127.0.0.1:{hp}")) ok = false;
    KhoLanh.Core.Lan.LanService.SetPublicUrl(s.Settings, "kho.kcenter.xyz");
    main.Show("lan", new KhoLanh.App.Views.LanView()); P(40);   // 1.121: khung cũ chỉ còn trong cửa sổ «Mở danh sách đầy đủ» (tab Máy chủ có hộp Địa chỉ Internet)
    var inner = main.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t.Items.OfType<TabItem>().Any(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Máy chủ LAN"));
    if (inner is not null) { inner.SelectedItem = inner.Items.OfType<TabItem>().First(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Máy chủ LAN"); P(30); }
    var lv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.LanView>().FirstOrDefault();
    var box = lv?.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.Name == "RemoteUrlBox");
    var card = lv?.GetVisualDescendants().OfType<Border>().FirstOrDefault(b => b.Name == "RemoteCard");
    Console.WriteLine($"[v204] khung Máy chủ từ xa: {card?.IsEffectivelyVisible} · ô địa chỉ: {box?.Text}");
    if (card?.IsEffectivelyVisible != true || box?.Text != "https://kho.kcenter.xyz") ok = false;
    Snap(main, "v204-may-chu-tu-xa");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v204) — ĐẠT: " : "Xong (v204) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.102: SHOTS_ONLY=v202 — Trợ lý giai đoạn 4: nút "Sửa nhanh" ở khung chi tiết (sao lưu ngay → quét lại hết cảnh báo), thông báo góc màn hình cho cảnh báo Nặng mới. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v202")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    var sl = KhoLanh.Core.Data.ThuMucDuLieu.SaoLuuDir(KhoLanh.App.App.DataFolder); Directory.CreateDirectory(sl); foreach (var f in Directory.GetFiles(sl)) File.Delete(f);
    var r0 = s.TroLy.Scan(false);
    var fx = r0.Findings.Where(f => f.Fix.Length > 0).ToList();
    Console.WriteLine("[v202] có Sửa nhanh: " + string.Join(" · ", fx.Select(f => f.Title + " → " + f.FixLabel)));
    main.Navigate("troly"); P(40);
    var tv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TroLyView>().First();
    var row = tv.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text == "Chưa có bản sao lưu");
    var hit = row?.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Cursor is not null) as Control ?? row;
    if (hit is not null)
    {
        var pt = hit.TranslatePoint(new Avalonia.Point(hit.Bounds.Width - 20, hit.Bounds.Height / 2), main)!.Value;
        main.MouseMove(pt, Avalonia.Input.RawInputModifiers.None); main.MouseDown(pt, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); main.MouseUp(pt, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); P(20);
    }
    var btn = tv.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => KhoLanh.App.Controls.Icon.TextOf(b.Content)?.StartsWith("⚡ Sửa nhanh") == true || (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Contains("Sửa nhanh"));
    Console.WriteLine($"[v202] dòng Chưa có bản sao lưu: {row is not null} · nút: {(btn is null ? "(không)" : KhoLanh.App.Controls.Icon.TextOf(btn.Content))}");
    Snap(main, "v202-sua-nhanh");
    if (btn is null) ok = false;
    else
    {
        btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(120);
        var still = s.TroLy.Last!.Findings.Any(f => f.Title == "Chưa có bản sao lưu");
        var n = Directory.GetFiles(KhoLanh.Core.Data.ThuMucDuLieu.SaoLuuDir(KhoLanh.App.App.DataFolder)).Length;
        Console.WriteLine($"[v202] sau Sửa nhanh: {n} bản sao lưu · còn cảnh báo: {still} · thông báo: {KhoLanh.App.Ui.LastNotify}");
        if (n == 0 || still) ok = false;
        Snap(main, "v202-sau-sua-nhanh");
    }
    // thông báo cảnh báo Nặng mới
    var res = new KhoLanh.Core.TroLy.TroLyService.ScanResult { At = DateTime.Now, Do = 1 };
    var hot = KhoLanh.Core.TroLy.TroLyChecks.Mk("csdl", "do", "CSDL", "Kiểm tra toàn vẹn database THẤT BẠI", "x"); hot.Q = "moi";
    res.Findings.Add(hot);
    typeof(MainWindow).GetMethod("NotifyFindings", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(main, new object[] { res }); P(30);
    var cards = main.GetVisualDescendants().OfType<Avalonia.Controls.Notifications.NotificationCard>().Where(c => c.IsVisible).ToList();
    var txt = string.Join(" | ", cards.SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)));
    Console.WriteLine($"[v202] thông báo Nặng: {cards.Count} · {txt}");
    if (!txt.Contains("Kiểm tra toàn vẹn database")) ok = false;
    Snap(main, "v202-thong-bao-nang");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v202) — ĐẠT: " : "Xong (v202) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v200")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var st = new KhoLanh.Core.TroLy.PerfStore(Path.Combine(KhoLanh.App.App.DataFolder, KhoLanh.Core.TroLy.PerfStore.FileName));
    var now = DateTime.Now; var rnd = new Random(7);
    for (var i = 24 * 60; i >= 0; i -= 2)
    {
        var t = now.AddMinutes(-i); var h = t.Hour + t.Minute / 60.0;
        var work = h is >= 7.5 and <= 17 ? 1.0 : 0.25;
        var cpu = Math.Clamp(12 + 30 * work + 18 * Math.Sin(i / 37.0) * work + rnd.NextDouble() * 10 + (i is > 300 and < 330 ? 45 : 0), 2, 99);
        st.Add(new KhoLanh.Core.TroLy.PerfStore.Sample(t, Math.Round(cpu, 1), Math.Round(cpu * 0.22 + rnd.NextDouble() * 2, 1), Math.Round(58 + 14 * work + rnd.NextDouble() * 4, 1),
            Math.Round(380 + 120 * work, 1), 41.3, 237.9, i % 10 == 0 ? 8 + rnd.NextDouble() * 6 : null, i % 10 == 0 ? 85 + rnd.NextDouble() * 60 : null));
    }
    foreach (var (k, ms) in new[] { ("mo-app", 3400.0), ("mo-app", 2900), ("mo-app", 3100), ("dang-nhap", 1450), ("dang-nhap", 980), ("dong-bo-lan", 420), ("dong-bo-lan", 610), ("dong-bo-drive", 5200), ("dong-bo-dien-thoai", 2700) })
        st.AddMark(k, ms, now.AddMinutes(-rnd.Next(30, 3000)));
    KhoLanh.Core.TroLy.Perf.Record("Mở module", "Tồn kho An An", 4800, 0); KhoLanh.Core.TroLy.Perf.Record("Mở module", "Tồn kho An An", 3600, 0);
    KhoLanh.Core.TroLy.Perf.Record("Đọc file Excel", "Tồn theo vị trí (chi tiết)", 9200, 55000);
    KhoLanh.Core.TroLy.Perf.Record("Đồng bộ thư mục / Drive", "", 12600, 0);
    KhoLanh.Core.TroLy.Perf.Record("Lưu trang Nhập liệu", "Kiểm kê TG1", 2300, 327);
    main.Navigate("troly"); P(40);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Hiệu năng"));
    tc.SelectedItem = tc.Items.OfType<TabItem>().First(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Hiệu năng"); P(40);
    var hv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.HieuNangView>().First();
    hv.Refresh(); P(20);
    var kpis = hv.GetVisualDescendants().OfType<Border>().Count(b => b.Width == 250);
    var chart = hv.GetVisualDescendants().OfType<KhoLanh.App.Controls.PerfChart>().First();
    var bars = hv.GetVisualDescendants().OfType<TextBlock>().Count(t => t.Text?.Contains(" lần") == true);
    Console.WriteLine($"[v200] thẻ số {kpis} · biểu đồ {chart.Bounds.Width:0}×{chart.Bounds.Height:0} · dòng có số lần {bars} · mẫu {st.Count()}");
    Snap(main, "v200-hieu-nang");
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Dark, 1.0); hv.Refresh(); P(30); Snap(main, "v200-hieu-nang-toi");
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Light, 1.0); P(10);
    var ok = kpis == 4 && chart.Bounds.Height > 200 && bars >= 4;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v200) — ĐẠT: " : "Xong (v200) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.99: SHOTS_ONLY=v199 — xuất file xong không tự mở: chỉ hiện thông báo "Đã lưu file" góc phải dưới (bấm = mở thư mục). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v199")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    main.Navigate("m1"); P(30);
    var f = Path.Combine(outDir, "Bao-cao-tong-ton.xlsx"); File.WriteAllText(f, "x");
    KhoLanh.App.Ui.Exported(main, f); P(20);
    var mgrs = main.GetVisualDescendants().OfType<Avalonia.Controls.Notifications.WindowNotificationManager>().ToList();
    Console.WriteLine($"[v199] manager: {mgrs.Count} · {string.Join(",", mgrs.Select(m => m.Bounds.ToString()))}");
    var cards = main.GetVisualDescendants().OfType<Avalonia.Controls.Notifications.NotificationCard>().Where(c => c.IsVisible).ToList();
    var txt = string.Join(" | ", cards.SelectMany(c => c.GetVisualDescendants().OfType<TextBlock>()).Select(t => t.Text).Where(t => !string.IsNullOrEmpty(t)));
    Console.WriteLine($"[v199] thông báo: {cards.Count} · {txt}");
    Snap(main, "v199-da-luu-file");
    var ok = cards.Count == 1 && txt.Contains("Bao-cao-tong-ton.xlsx");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v199) — ĐẠT: " : "Xong (v199) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.384: SHOTS_ONLY=v384 — Phiếu xuất khẩu loại «Xe» (không có cont): khung Thông tin xe bỏ Số cont / Số booking; đổi về 40RF thì hiện lại. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v384")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.PhieuKho.Load();
    var src = s.PhieuKho.List.First(x => x.Id == "pxdemo1");
    var xp = KhoLanh.Core.PhieuKho.PhieuKhoCore.Clone(src); xp.Id = ""; xp.SoPhieu = "05.12 XKAA 05"; xp.Lsx = "26.12.014"; xp.Khach = "UMIOS FOOD UK"; xp.O40 = "XK 403";
    xp.LoaiCont = "Xe"; xp.Xe.Cont = ""; xp.Xe.Booking = ""; xp.Xe.SoXe = "63C.06463"; xp.Xe.Sdt = "+84988056727"; xp.Xe.Seal = "NMTS ANAN 00132";
    var saved = s.PhieuKho.Save(xp);
    main.Width = 1366; main.Height = 768; P(10);
    main.Show("m13", new PhieuKhoView(0, saved.Id)); P(60);
    string Labels() => string.Join(" | ", main.PageHost.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
    var sv = main.PageHost.GetVisualDescendants().OfType<ScrollViewer>().Where(x => x.IsEffectivelyVisible && x.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Thông tin xe")).LastOrDefault();
    if (sv is not null) { sv.Offset = new Vector(0, 330); P(10); }
    var l1 = Labels();
    var ok = l1.Contains("Nhiệt độ cài đặt xe") && !l1.Contains("Số cont") && !l1.Contains("Số booking") && l1.Contains("Xe đến") && l1.Contains("Mã sau nhãn");
    Console.WriteLine($"[v384] loại Xe: {(ok ? "đạt" : "HỎNG")} · có Số cont: {l1.Contains("Số cont")} · có Xe đến: {l1.Contains("Xe đến")}");
    Snap(main, "v384-phieu-xuat-loai-xe");
    var cb = main.PageHost.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemsSource is IEnumerable<string> it && it.Contains("Xe"));
    cb.SelectedItem = "40RF"; P(20);
    var l2 = Labels();
    var ok2 = l2.Contains("Số cont") && l2.Contains("Số booking") && l2.Contains("Cont đến") && l2.Contains("Mã sau nhãn 40RF");
    Console.WriteLine($"[v384] đổi về 40RF: {(ok2 ? "đạt" : "HỎNG")}");
    Snap(main, "v384-phieu-xuat-doi-ve-40rf");
    s.Lan.Dispose(); Console.WriteLine((ok && ok2 ? "Xong (v384) — ĐẠT: " : "Xong (v384) — HỎNG: ") + outDir); if (!(ok && ok2)) Environment.Exit(1); return;
}
// 1.462: SHOTS_ONLY=v462 — Phiếu xuất khẩu: ô số dãy «Đã kiểm tra hình ảnh» + nhắc nhở sau khi lưu (không chặn). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v462")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.PhieuKho.Load();
    var xp = KhoLanh.Core.PhieuKho.PhieuKhoCore.Clone(s.PhieuKho.List.First(x => x.Id == "pxdemo1")); xp.Id = ""; xp.SoPhieu = "15.12 XKAA 15"; xp.Gc = new();
    var saved = s.PhieuKho.Save(xp);
    main.Width = 1366; main.Height = 768; P(10);
    var view = new PhieuKhoView(0, saved.Id); main.Show("m13", view); P(60);
    void Cuon() { var sv = view.GetVisualDescendants().OfType<ScrollViewer>().LastOrDefault(x => x.IsEffectivelyVisible && x.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Cuối phiếu")); if (sv is not null) { sv.Offset = new Vector(0, 420); P(10); } }
    Cuon(); Snap(main, "v462a-o-so-day-trong");
    var luu = view.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && b.Classes.Contains("primary"));
    void Bam() { luu.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(60); }
    Window? Hop() => main.OwnedWindows.FirstOrDefault();
    var tb = view.GetVisualDescendants().OfType<TextBox>().First(t => (ToolTip.GetTip(t) as string)?.StartsWith("Nhập số dãy") == true);
    Bam();
    var ok = Hop() is not null && s.PhieuKho.List.Any(x => x.Id == saved.Id);
    if (Hop() is { } h) { Snap(h, "v462b-nhac-nho"); h.Close(); P(10); }
    tb = view.GetVisualDescendants().OfType<TextBox>().First(t => (ToolTip.GetTip(t) as string)?.StartsWith("Nhập số dãy") == true);
    tb.Text = "22"; P(10);
    foreach (var cb in view.GetVisualDescendants().OfType<ComboBox>().Where(c => c.ItemsSource is System.Collections.IEnumerable && c.SelectedIndex == 0 && c.ItemCount == 3 && c.IsEffectivelyVisible).TakeLast(2)) cb.SelectedIndex = 1;
    P(10); Cuon(); Snap(main, "v462c-da-nhap");
    Bam();
    var sau = s.PhieuKho.List.First(x => x.Id == saved.Id).Gc;
    var ok2 = Hop() is null && sau.HinhAnh == "Đã kiểm tra hình ảnh: 22 dãy. Có hình ảnh bên ngoài" && sau.Sole == "co" && sau.NhietKe == "co";
    Console.WriteLine($"[v462] nhắc khi trống: {ok} · đủ thì không nhắc: {ok2} · «{sau.HinhAnh}» sole={sau.Sole} nk={sau.NhietKe}");
    s.Lan.Dispose(); if (!(ok && ok2)) Environment.Exit(1); return;
}
// 1.497: SHOTS_ONLY=cuon497 — Tổng quan › Lịch xuất gần đây / dự kiến: một bảng cuộn, tiêu đề đứng yên, trang không phải cuộn. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cuon497")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; lx.Load(); var t0 = DateTime.Today;
    for (var i = 0; i < 30; i++) lx.Add(new() { Ngay = KhoLanh.Core.LichXuat.LichXuatCore.Iso(t0.AddDays(-(i % Math.Max(1, t0.Day)))), Lsx = $"26.12.{300 + i}", ContSo = $"HMMU54{i:00000}" });
    for (var i = 0; i < 14; i++) lx.Add(new() { Ngay = KhoLanh.Core.LichXuat.LichXuatCore.Iso(t0.AddDays(1 + i / 2)), Lsx = $"27.01.{100 + i}" });
    lx.Mutate(l => { foreach (var r in l) if (string.CompareOrdinal(r.Ngay, KhoLanh.Core.LichXuat.LichXuatCore.Iso(t0)) <= 0) r.TrangThai = "ok"; });
    lx.Load();
    var hw = new MainWindow { Width = 1366, Height = 728, WindowState = WindowState.Normal }; hw.Show(); P(30);
    hw.Navigate("lx"); P(60);
    var tqv = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    var t4 = tqv.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => (i.Header as string ?? "").StartsWith("Việc cần làm")));
    var ok = true; void Kt(string ten, bool d) { Console.WriteLine($"[cuon497] {ten}: {(d ? "đạt" : "HỎNG")}"); ok &= d; }
    foreach (var (w, h) in new[] { (1366, 728), (1920, 1040), (1100, 640) })
    {
        hw.Width = w; hw.Height = h; P(15);
        foreach (var (ix, ten) in new[] { (2, "gan-day"), (3, "du-kien") })
        {
            t4.SelectedIndex = ix; P(20);
            var head = tqv.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "Khách hàng" && t.IsEffectivelyVisible);
            var sv = tqv.GetVisualDescendants().OfType<ScrollViewer>().First(v => v.Content is StackPanel sp && sp.Children.Count > 5 && sp.Children[0] is Border { Child: Grid g } && g.ColumnDefinitions.Count == 9);
            var trang = sv.GetVisualAncestors().OfType<ScrollViewer>().First(); var rows = ((StackPanel)sv.Content!).Children;
            var y0 = head.TranslatePoint(default, tqv)!.Value.Y; var hx = head.TranslatePoint(default, tqv)!.Value.X;
            Console.WriteLine($"[cuon497] {w}x{h} {ten}: {rows.Count} dòng, bảng {sv.Bounds.Height:0}/{sv.Extent.Height:0}, trang {trang.Extent.Height:0}/{trang.Viewport.Height:0}");
            Kt("đủ dòng", rows.Count >= (ix == 2 ? 30 : 14));
            if (h > 700) Kt("trang không phải cuộn", trang.Extent.Height <= trang.Viewport.Height + 0.5);
            // cột Tấn (vị trí từ mép phải) phải thẳng với tiêu đề
            var hTan = head.GetVisualParent<Grid>()!.Children[5].TranslatePoint(default, tqv)!.Value.X; var rTan = ((Grid)((Border)rows[0]).Child!).Children.OfType<TextBlock>().First(t => Grid.GetColumn(t) == 5).TranslatePoint(default, tqv)!.Value.X;
            Kt("cột thẳng tiêu đề", Math.Abs(hTan - rTan) < 1);
            if (h == 728) Snap(hw, "v497a-" + ten);
            sv.ScrollToEnd(); P(10);
            Kt("cuộn tới dòng cuối, tiêu đề đứng yên", Math.Abs(head.TranslatePoint(default, tqv)!.Value.Y - y0) < 0.5 && rows[^1].TranslatePoint(default, sv)!.Value.Y < sv.Bounds.Height && Math.Abs(sv.Offset.Y - (sv.Extent.Height - sv.Viewport.Height)) < 1);
            var off = sv.Offset.Y; lx.Mutate(_ => { }); P(15); Kt("tự cập nhật giữ chỗ đang xem", Math.Abs(sv.Offset.Y - off) < 1);
            Snap(hw, $"v497b-{w}-{ten}-cuoi");
        }
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (cuon497) — ĐẠT: " : "Xong (cuon497) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}

// 1.467: SHOTS_ONLY=seal467 — Lịch xuất: 4 tab trong 1 khung + cột Số seal (trong ngày, dự kiến, theo tháng) ở 1366×768. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "seal467")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; lx.Load();
    var hn = KhoLanh.Core.LichXuat.LichXuatCore.Iso(DateTime.Today);
    var seals = new[] { "IAAJ420482", "NMTS ANAN 00132", "" };
    for (var i = 0; i < 3; i++)
    {
        var l0 = lx.Add(new() { Ngay = hn, Lsx = "26.12.20" + (i + 1), ContSo = "HMMU540029" + i });
        if (i == 2) continue;
        var (p0, _, _) = lx.CreatePhieu(new[] { l0.Id });
        s.PhieuKho.Load(); var px = s.PhieuKho.List.First(z => z.Id == p0.Id); px.Xe.Cont = "HMMU540029" + i; px.Xe.SoXe = "50E-887.2" + i; px.Xe.Seal = seals[i]; s.PhieuKho.Save(px);
    }
    var nk = KhoLanh.Core.LichXuat.LichXuatCore.Iso(DateTime.Today.AddDays(DateTime.Today.Day == 1 ? 1 : -1));   // 1.534: thêm ngày thứ hai cùng tháng
    for (var i = 0; i < 3; i++) lx.Add(new() { Ngay = nk, Lsx = "26.12.30" + (i + 1), ContSo = "TEMU540030" + i });
    lx.Load();
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P(30);
    hw.Navigate("lx"); P(60);
    var tqv = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    string Txt() => string.Join(" | ", tqv.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
    var k = Txt(); var ok = k.Contains("Số seal") && k.Contains("IAAJ420482") && k.Contains("NMTS ANAN 00132");
    Console.WriteLine($"[seal467] trong ngày: {(ok ? "đạt" : "HỎNG")}");
    var sc = tqv.GetVisualDescendants().OfType<TextBlock>().First(t => t.Text == "NMTS ANAN 00132"); sc.BringIntoView(); P(10);
    Snap(hw, "v467a-lich-xuat-seal");
    foreach (var sv in tqv.GetVisualDescendants().OfType<ScrollViewer>()) sv.ScrollToHome();
    // 4 tab trong 1 khung: gần đây / dự kiến / quay lại gần đây đều có bảng; về trong ngày vẫn còn thẻ lịch
    var t4 = tqv.GetVisualDescendants().OfType<TabControl>().First(t => t.Items.OfType<TabItem>().Any(i => (i.Header as string ?? "").StartsWith("Việc cần làm")));
    var ok4 = t4.Items.Count == 4;
    foreach (var (ix, ten, co) in new[] { (1, "viec", false), (2, "gan-day", true), (3, "du-kien", true), (2, "", true), (3, "", true), (0, "", false) })
    {
        t4.SelectedIndex = ix; P(20); var x4 = Txt();
        if (x4.Contains("Khách hàng") != co || ix == 0 && !x4.Contains("Đang đóng") || ix == 3 && !x4.Contains("chưa xuất, ngày gần nhất") || ix == 2 && x4.Contains("chưa xuất, ngày gần nhất")) { Console.WriteLine($"[seal467] LỖI tab {ix}"); ok4 = false; }
        if (ten.Length > 0) Snap(hw, "v467b-" + ten);
    }
    Console.WriteLine($"[seal467] 4 tab: {(ok4 ? "đạt" : "HỎNG")}");
    var tabs = tqv.GetVisualDescendants().OfType<TabControl>().First(); tabs.SelectedIndex = 1; P(30);
    var ok2 = Txt().Contains("NMTS ANAN 00132");
    Console.WriteLine($"[seal467] theo tháng: {(ok2 ? "đạt" : "HỎNG")}");
    // 1.534: số thứ tự chạy liền từ dưới lên: trên cùng = lớn nhất, dưới cùng = 1
    var so = tqv.GetVisualDescendants().OfType<TextBlock>().Where(z => z.IsEffectivelyVisible && z.Parent is Grid && Grid.GetColumn(z) == 0 && int.TryParse(z.Text, out _))
        .OrderBy(z => z.TranslatePoint(new Point(0, 0), tqv)?.Y ?? 0).Select(z => int.Parse(z.Text!)).ToList();
    var ok5 = so.Count >= 6 && so.SequenceEqual(Enumerable.Range(1, so.Count).Reverse());
    Console.WriteLine($"[seal467] số chạy liền từ dưới lên: {string.Join(",", so)} {(ok5 ? "đạt" : "HỎNG")}");
    Snap(hw, "v467c-thang-seal");
    ok = ok && ok2 && ok4 && ok5;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (seal467) — ĐẠT: " : "Xong (seal467) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}

// 1.538: SHOTS_ONLY=tk536 — Tổng quan › Thống kê (số kg theo phiếu xuất kho, không theo tồn ghi trên lịch). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "tk536")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(20); Pump(); } }
    var ok = true; void Kt(string ten, bool d) { Console.WriteLine($"[tk536] {ten}: {(d ? "đạt" : "HỎNG")}"); ok &= d; }
    var nam = DateTime.Today.Year - 1; var khs = new[] { "UMIOS FOOD UK", "CGC JAPAN", "NORDIC SEAFOOD A/S", "PACIFIC TRADING CO., LTD", "HANWA", "OCEAN GARDEN", "SEAFRESH EU", "LOTTE", "MARUHA", "TESCO" };
    s.LichXuat.Mutate(l => { l.RemoveAll(r => r.Ngay.StartsWith(nam + "-")); for (var m = 1; m <= 12; m++) for (var c = 0; c < 4 + m % 4 && m > 2; c++) l.Add(new() { Id = $"tk{m}-{c}", Ngay = $"{nam}-{m:00}-{3 + c * 3:00}", Lsx = $"{nam % 100}.{m:00}.{c + 1:000}", Khach = khs[(m * 3 + c * c) % 10] + " · EU", TrangThai = "ok", Kg = 999999 }); });
    s.PhieuKho.Load(); double tong;
    for (var m = 3; m <= 12; m++) for (var c = 0; c < 4 + m % 4; c++)
    {
        if (m == 5 && c == 1) continue;   // 1 chuyến chưa có phiếu
        var p = s.PhieuKho.NewPhieu(); p.Ngay = $"{nam}-{m:00}-{3 + c * 3:00}"; p.Lsx = $"{nam % 100}.{m:00}.{c + 1:000}"; if (c == 3) p.LoaiCont = "Xe";
        var kien = 850 + (m * 137 + c * 211) % 400;
        p.Mh = new() { new() { Ten = "TÔM SÚ PTO", Ma = m % 3 == 0 && c == 0 ? "PTOM" : "VTOM", DongList = new() { new() { Date = $"01.{m:00}.{nam}", Size = "16/20", Packing = "1.0 kg x 10", Kien = kien.ToString() } } } };
        s.PhieuKho.Save(p);
    }
    tong = s.PhieuKho.List.Where(p => p.Loai == "xuat_khau" && p.Ngay.StartsWith(nam + "-")).Sum(p => KhoLanh.Core.PhieuKho.PhieuKhoCore.TotalsOf(p).Kg);   // gồm cả phiếu mẫu có sẵn
    void Chup(int w, int h, string ten, Action<KhoLanh.App.Views.TongQuanView>? lam = null)
    {
        var hw = new MainWindow { Width = w, Height = h, WindowState = WindowState.Normal }; hw.Show(); P(25); hw.Navigate("lx"); P(40);
        var v = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First(); v.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 2; P(15);
        v.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && ToolTip.GetTip(b) as string == "Năm trước").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(15);
        lam?.Invoke(v); P(10); Snap(hw, ten); hw.Close(); P(5);
    }
    string Txt(Visual v) => string.Join(" | ", v.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
    Chup(1366, 768, "536a-thong-ke", v => { var t = Txt(v); Kt("tổng tấn = tổng phiếu", t.Contains((tong / 1000).ToString("#,0.00", System.Globalization.CultureInfo.InvariantCulture))); Kt("nhắc chuyến chưa có phiếu", t.Contains("1 chuyến đã xuất chưa có đủ số kg")); Kt("không lấy kg tồn", !t.Contains("999.99") && !t.Contains("1,000.00")); });
    Chup(1366, 1150, "536b-thong-ke-chon-thang", v =>
    {
        var w = TopLevel.GetTopLevel(v)!; var cot = v.GetVisualDescendants().OfType<Border>().First(b => b.Tag as string == "tk-cot9"); var q = cot.TranslatePoint(new Point(cot.Bounds.Width / 2, 150), w)!.Value;
        w.MouseDown(q, Avalonia.Input.MouseButton.Left); w.MouseUp(q, Avalonia.Input.MouseButton.Left); P(10);
        Kt("bấm tháng 10 → khách hàng tháng 10", Txt(v).Contains($"Tháng 10/{nam} · tấn và tỷ trọng"));
    });
    Chup(760, 1000, "536c-thong-ke-hep");
    Chup(1366, 1150, "536d-thong-ke-chuyen", v => { var b = v.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(x => x.Content as string == "Chuyến"); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(10); Kt("đổi sang chuyến", Txt(v).Contains("Số chuyến xuất theo tháng")); });
    Chup(1366, 768, "536e-thong-ke-toi", _ => { KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Dark, 1.0); P(20); });
    Console.WriteLine((ok ? "Xong (tk536) — ĐẠT: " : "Xong (tk536) — HỎNG: ") + outDir); s.Lan.Dispose(); if (!ok) Environment.Exit(1); return;
}
// 1.396: SHOTS_ONLY=v395 — Lịch xuất: thống kê tách Cont / Xe (thẻ Xuất tháng ở Tổng quan, Lịch xuất theo tháng, Thống kê năm). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v395")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var lx = s.LichXuat; lx.Load();
    var t0 = DateTime.Today; string D(int d) => KhoLanh.Core.LichXuat.LichXuatCore.Iso(new DateTime(t0.Year, t0.Month, Math.Clamp(t0.Day + d, 1, DateTime.DaysInMonth(t0.Year, t0.Month))));
    lx.Add(new() { Ngay = D(-3), Lsx = "26.12.101", ContSo = "IAAU8692960" });
    lx.Add(new() { Ngay = D(-2), Lsx = "26.12.102", ContSo = "SEGU9001234" });
    var xe1 = lx.Add(new() { Ngay = D(-1), Lsx = "26.12.103" });
    var xe2 = lx.Add(new() { Ngay = D(1), Lsx = "26.12.104" });
    lx.Add(new() { Ngay = D(2), Lsx = "26.12.105" });
    lx.Mutate(l => { foreach (var r in l) if (string.CompareOrdinal(r.Ngay, KhoLanh.Core.LichXuat.LichXuatCore.Iso(t0)) < 0) r.TrangThai = "ok"; });
    lx.Load();
    foreach (var id in new[] { xe1.Id, xe2.Id })
    {
        var (p0, _, _) = lx.CreatePhieu(new[] { id });
        s.PhieuKho.Load(); var px = s.PhieuKho.List.First(z => z.Id == p0.Id); px.LoaiCont = "Xe"; px.Xe.Cont = ""; px.Xe.SoXe = "63C.06463"; s.PhieuKho.Save(px);
    }
    lx.Load();
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P(30);
    hw.Navigate("lx"); P(60);
    var tqv = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.TongQuanView>().First();
    string Txt() => string.Join(" | ", tqv.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
    var k = Txt();
    var ok = k.Contains("XUẤT THÁNG") && k.Contains(" cont") && k.Contains("/ 2 xe");
    Console.WriteLine($"[v395] thẻ Xuất tháng: {(ok ? "đạt" : "HỎNG")}");
    Snap(hw, "v395a-tong-quan-cont-xe");
    var tabs = tqv.GetVisualDescendants().OfType<TabControl>().First();
    tabs.SelectedIndex = 1; P(30);
    var m = Txt(); var ok2 = m.Contains("2 xe (đã xuất 1 · dự kiến 1)") && m.Contains("Xe 63C.06463");
    Console.WriteLine($"[v395] Lịch xuất theo tháng: {(ok2 ? "đạt" : "HỎNG")}");
    Snap(hw, "v395b-lich-thang-cont-xe");
    tabs.SelectedIndex = 2; P(30);
    var st = Txt(); var ok3 = st.Contains("Xe đã xuất") && st.Contains("Xe dự kiến");
    Console.WriteLine($"[v395] Thống kê năm: {(ok3 ? "đạt" : "HỎNG")}");
    Snap(hw, "v395c-thong-ke-cont-xe");
    ok = ok && ok2 && ok3;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v395) — ĐẠT: " : "Xong (v395) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.96: SHOTS_ONLY=v196 — Phiếu xuất kho: tab Phiếu xuất nội địa đứng thứ 2 (mở theo số tab cũ vẫn đúng); Tồn kho An An › Báo Cáo: bấm dòng Bột + Sốt + Bếp / Tồn Kho Gửi → Tổng Hợp › Báo cáo ngoài sổ sách. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v196")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    string Heads(TabControl t) => string.Join(" | ", t.Items.OfType<TabItem>().Select(i => KhoLanh.App.Controls.Icon.TextOf(i.Header)));
    main.Show("m13", new PhieuKhoView(PhieuKhoView.TabNd)); P(40);
    var pt = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    Console.WriteLine($"[v196] Phiếu xuất kho: {Heads(pt)} · mở tab Nội địa → đang ở “{KhoLanh.App.Controls.Icon.TextOf(((TabItem)pt.SelectedItem!).Header)}”");
    if (!Heads(pt).StartsWith("Phiếu xuất khẩu (theo LSX) | Phiếu xuất nội địa | List sản xuất") || pt.SelectedIndex != 1) ok = false;
    Snap(main, "30d-phieu-xuat-tab-noi-dia-thu-2");
    main.Show("m13", new PhieuKhoView(PhieuKhoView.TabLsx)); P(30);
    pt = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    if (pt.SelectedIndex != 2) { ok = false; Console.WriteLine("[v196] mở tab List sản xuất sai: " + pt.SelectedIndex); }
    main.Navigate("m1"); P(40);
    var at = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); at.SelectedIndex = 1; P(30);
    var bg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 2 && x.Model.Columns[0].Header == "Tên hàng");
    var rows = Enumerable.Range(0, bg.Model.RowCount).Select(r => bg.Model.Get(r, 0)).ToList();
    Console.WriteLine("[v196] Báo cáo tổng tồn: " + string.Join(" · ", rows.Where(x => x.Contains('↗'))));
    Snap(main, "40e-an-an-bao-cao-lien-ket");
    var rKg = rows.FindIndex(x => x.StartsWith("Tồn Kho Gửi"));
    bg.RowClicked!(rKg); P(20);
    var inner = main.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t != at && t.IsEffectivelyVisible && t.Items.OfType<TabItem>().Any(i => KhoLanh.App.Controls.Icon.TextOf(i.Header) == "Báo cáo ngoài sổ sách"));
    var foc = main.FocusManager?.GetFocusedElement() as TextBox;
    Console.WriteLine($"[v196] bấm dòng Tồn Kho Gửi → tab {at.SelectedIndex} / {at.ItemCount - 1}, tab con {(inner is null ? "?" : KhoLanh.App.Controls.Icon.TextOf(((TabItem)inner.SelectedItem!).Header))}, ô đang chọn = {foc?.Text ?? "(không)"}");
    if (at.SelectedIndex != at.ItemCount - 1 || inner is null || inner.SelectedIndex != 2 || rows.Count(x => x.Contains('↗')) != 2) ok = false;
    Snap(main, "40f-an-an-ngoai-so-sach");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v196) — ĐẠT: " : "Xong (v196) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.223: SHOTS_ONLY=v259 — bôi đen từ 2 ô số trở lên → ô «Tổng · TB · n ô» nổi ở góc bảng; 1 ô thì ẩn. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v259")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Controls.SheetGrid);
    var ok = true;
    main.Navigate("m6"); P(40);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.RowCount > 3);
    var col = -1;
    for (var c = 0; c < g.Model.ColCount && col < 0; c++)
        if (g.Model.Columns[c].Width >= 4 && Enumerable.Range(0, 3).All(r => KhoLanh.Core.Grid.GridFilter.TryNumber(g.CellTextForTest(r, c), out _))) col = c;
    if (col < 0) { Console.WriteLine("[v259] không có cột số để thử"); Environment.Exit(1); }
    var badge = (Avalonia.Controls.Border)T.GetField("_selBadge", bf)!.GetValue(g)!;
    var text = (Avalonia.Controls.TextBlock)T.GetField("_selText", bf)!.GetValue(g)!;
    g.SelectRange(new KhoLanh.Core.Grid.CellRange(0, col, 2, col)); P(5);
    Console.WriteLine($"[v259] bôi 3 ô số cột {col}: hiện={badge.IsVisible} “{text.Text}”");
    if (!badge.IsVisible || text.Text is not { } t1 || !t1.Contains("Tổng") || !t1.Contains("3 ô")) ok = false;
    Snap(main, "20h-bo-den-tinh-tong");
    g.Select(0, col); P(5);
    Console.WriteLine($"[v259] chọn 1 ô: hiện={badge.IsVisible}");
    if (badge.IsVisible) ok = false;
    Environment.Exit(ok ? 0 : 1);
}
// 1.94: SHOTS_ONLY=v194 — bấm chuột thật ở Nhập liệu: tiêu đề cột = bôi đen cả cột (không sắp xếp), số dòng = bôi đen cả dòng, Ctrl+C chép cả dòng; bảng Nhập liệu không ô tích. Thoát mã 1 nếu hỏng.
// 1.271: SHOTS_ONLY=loc271 — nút ở tiêu đề cột = sắp xếp (A→Z → Z→A → bỏ), nút lọc ▾ nằm ở dòng tìm kiếm. Thoát mã 1 nếu hỏng.
// 1.275: SHOTS_ONLY=keo275 — Hệ thống › Trang mẫu: giữ chuột ở số dòng rồi kéo = đổi chỗ cột của mẫu (chuột thật). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "keo275")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Controls.SheetGrid); var ok = true;
    main.Navigate("trangmau"); P(40);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.AllowRowMove);
    double topH = (double)T.GetProperty("TopH", bf)!.GetValue(g)!, rowH = (double)T.GetProperty("RowH", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    var surf = g.GetVisualDescendants().OfType<Control>().First(x => x.GetType().Name == "GridSurface");
    Avalonia.Point At(double x, double y) => surf.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    var none = Avalonia.Input.RawInputModifiers.None; var lb = Avalonia.Input.RawInputModifiers.LeftMouseButton;
    string Order() => string.Join(" | ", Enumerable.Range(0, 6).Select(r => g.Model.Get(r, 0)));
    var before = Order();
    var from = At(10, topH + rowH * 0.5); var mid = At(10, topH + rowH * 2.0); var to = At(10, topH + rowH * 3.5);
    main.MouseMove(from, none); main.MouseDown(from, Avalonia.Input.MouseButton.Left, none); P(3);
    main.MouseMove(mid, lb); P(3); main.MouseMove(to, lb); P(5);
    Snap(main, "20m-keo-doi-cho-cot-mau");
    main.MouseUp(to, Avalonia.Input.MouseButton.Left, none); P(8);
    var after = Order();
    Console.WriteLine($"[keo275] trước: {before}\n[keo275] sau  : {after}");
    if (before == after || g.Model.Get(3, 0) != before.Split(" | ")[0]) ok = false;   // cột đầu phải xuống vị trí 4
    g.Model.Undo(); P(3);
    if (Order() != before) ok = false;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (keo275) — ĐẠT: " : "Xong (keo275) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.272: SHOTS_ONLY=chon272 — chọn nhiều dòng rời nhau bằng Ctrl + bấm số dòng (như Excel): SelectedRows, chép, xóa nội dung, xóa dòng. Thoát mã 1 nếu hỏng.
// 1.274: SHOTS_ONLY=an274 — tài khoản (trừ Quản trị) tự ẩn / mở module khỏi menu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "an274")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.MainWindow); var ok = true;
    var btn = (System.Collections.IDictionary)T.GetField("_buttons", bf)!.GetValue(main)!;
    var hid = T.GetField("_hid", bf)!;
    var canHide = (bool)T.GetProperty("CanHideModules", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    Console.WriteLine($"[an274] tài khoản hiện tại = {s.Session.Username} ({s.Session.Role}), được ẩn module = {canHide}, nút menu = {btn.Count}");
    if (canHide == string.Equals(s.Session.Username, "admin", StringComparison.OrdinalIgnoreCase)) ok = false;   // chỉ tài khoản admin không được ẩn
    var h = (HashSet<string>)hid.GetValue(main)!; h.Add("m13"); T.GetMethod("BuildNav", bf)!.Invoke(main, null); P(3);   // thử cơ chế ẩn (bỏ qua vai trò)
    Console.WriteLine($"[an274] ẩn Phiếu xuất kho → còn nút m13 = {btn.Contains("m13")}, nút Tổng quan = {btn.Contains("lx")}");
    if (btn.Contains("m13") || !btn.Contains("lx")) ok = false;
    h.Clear(); T.GetMethod("BuildNav", bf)!.Invoke(main, null); P(3);
    if (!btn.Contains("m13")) ok = false;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (an274) — ĐẠT: " : "Xong (an274) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.344: SHOTS_ONLY=menu344 — sắp xếp menu: nạp bố cục cũ + ghim, hộp «Sắp xếp menu…» kéo thả bằng chuột thật + menu ⋮, lưu, thanh menu tràn vào «⋯ Thêm». Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "menu344")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.MainWindow); var ok = true;
    var bc = s.BoCuc; var me = s.Session.Username;
    void Chk(bool c, string msg) { Console.WriteLine((c ? "[menu344] đạt: " : "[menu344] HỎNG: ") + msg); if (!c) ok = false; }
    List<string> Heads() => main.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("navtab") && b.IsEffectivelyVisible).Select(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).Trim()).ToList();
    void Rebuild() { T.GetMethod("BuildNav", bf)!.Invoke(main, null); P(6); }
    main.Navigate("lx"); P(30); bc.ResetOwn(me); Rebuild();
    var h0 = Heads(); Console.WriteLine("[menu344] mặc định: " + string.Join(" | ", h0));
    // 1) nạp bố cục cũ: ghim kiểu 1.302 → nút ngay sau Tổng quan
    s.UserPrefs.Set(me, "ui_ghim_menu", "m9,m8"); Rebuild();
    var h1 = Heads(); Console.WriteLine("[menu344] ghim cũ: " + string.Join(" | ", h1));
    Chk(h1.Count > 2 && h1[1].StartsWith("Kiểm kê") && h1[2].StartsWith("Sơ đồ kho"), "ghim cũ nạp đúng, đứng sau Tổng quan");
    bc.ResetOwn(me); Rebuild();
    // 2) dữ liệu hỏng → mặc định
    bc.SetOwn(me, KhoLanh.Core.Services.BoCuc.KMenu2, "{hỏng"); Rebuild(); Chk(Heads().SequenceEqual(h0), "dữ liệu hỏng → quay về mặc định, không lỗi"); bc.ResetOwn(me); Rebuild();
    // 3) hộp Sắp xếp menu — mở thật
    typeof(KhoLanh.App.MainWindow).GetMethod("OnSapXepMenu", bf)!.Invoke(main, new object?[] { main, new Avalonia.Interactivity.RoutedEventArgs() }); P(20);
    var dlg = main.OwnedWindows.OfType<Window>().FirstOrDefault(); Chk(dlg is not null, "hộp mở được");
    if (dlg is null) { s.Lan.Dispose(); Environment.Exit(1); return; }
    P(10); Snap(dlg, "03g-sap-xep-menu-hop");
    var none = Avalonia.Input.RawInputModifiers.None; var lb = Avalonia.Input.RawInputModifiers.LeftMouseButton;
    Control? Handle(string label) => dlg.GetVisualDescendants().OfType<Border>().Where(t => t.Child is TextBlock { Text: "⠿" }).FirstOrDefault(h => h.Parent is Grid g && g.GetVisualDescendants().OfType<TextBlock>().Any(x => x.Text == label));
    Border? RowOf(string label) => Handle(label)?.GetVisualAncestors().OfType<Border>().FirstOrDefault(b => b.Child is Grid);
    Avalonia.Point Pt(Control c, double fx, double fy) => c.TranslatePoint(new Avalonia.Point(c.Bounds.Width * fx, c.Bounds.Height * fy), dlg)!.Value;
    void Drag(string from, string to, double fy)
    {
        var hs = Handle(from); var tr = RowOf(to); if (hs is null || tr is null) { Chk(false, $"không thấy dòng «{from}» / «{to}»"); return; }
        var a = Pt(hs, .5, .5); var z = Pt(tr, .5, fy);
        dlg.MouseMove(a, none); dlg.MouseDown(a, Avalonia.Input.MouseButton.Left, none); P(3);
        dlg.MouseMove(new Avalonia.Point(a.X + 5, (a.Y + z.Y) / 2), lb); P(3); dlg.MouseMove(z, lb); P(4);
        if (from == "Phiếu xuất kho") Snap(dlg, "03h-sap-xep-menu-dang-keo");
        dlg.MouseUp(z, Avalonia.Input.MouseButton.Left, none); P(8);
    }
    Drag("Phiếu xuất kho", "Tồn kho", .6);                     // thả vào giữa dòng cụm → vào cụm
    Drag("Tồn kho gửi", "Tổng quan", .2);                      // thả nửa trên dòng nút → ra thanh chính, trước Tổng quan
    // ⋮ → Đưa ra thanh menu chính (module trong cụm Công cụ)
    var more = RowOf("Scan tài liệu")?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => Convert.ToString(b.Content) == "⋮");
    var mf = more?.Flyout as MenuFlyout; var outItem = mf?.Items.OfType<MenuItem>().FirstOrDefault(m => Convert.ToString(m.Header) == "Đưa ra thanh menu chính");
    Chk(outItem is not null, "menu ⋮ có «Đưa ra thanh menu chính»");
    outItem?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(MenuItem.ClickEvent)); P(8);
    Snap(dlg, "03i-sap-xep-menu-sau-keo");
    var save = dlg.GetVisualDescendants().OfType<Button>().First(b => Convert.ToString(b.Content) == "Lưu");
    save.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(25);
    var lay = bc.EffectiveMenu(me, (KhoLanh.Core.Services.MenuPlan.Layout)T.GetMethod("DefaultLayout", bf)!.Invoke(main, null)!);
    var keys0 = lay.Tops.Select(t => t is KhoLanh.Core.Services.MenuPlan.ModTop m ? m.Key : "[" + ((KhoLanh.Core.Services.MenuPlan.GrpTop)t).Id + "]").ToList(); Console.WriteLine("[menu344] bố cục đã lưu: " + string.Join(" ", keys0));
    Chk(keys0[0] == "m2" && keys0[1] == "lx", "Tồn kho gửi ra thanh chính trước Tổng quan");
    Chk(lay.Tops.OfType<KhoLanh.Core.Services.MenuPlan.GrpTop>().First(g => g.Id == "TỒN KHO").Keys[0] == "m13", "Phiếu xuất kho vào đầu cụm Tồn kho");
    Chk(keys0.Contains("m15") && !lay.Tops.OfType<KhoLanh.Core.Services.MenuPlan.GrpTop>().Any(g => g.Keys.Contains("m15")), "Scan tài liệu ra thanh chính");
    Chk(KhoLanh.Core.Services.MenuPlan.AllKeys(lay).Count() == KhoLanh.Core.Services.MenuPlan.AllKeys(lay).Distinct().Count(), "không module nào trùng");
    var h2 = Heads(); Console.WriteLine("[menu344] sau lưu: " + string.Join(" | ", h2));
    Chk(h2[0].StartsWith("Tồn kho gửi") && h2[1].StartsWith("Tổng quan") && h2.Any(x => x.StartsWith("Scan tài liệu")), "thanh menu đổi ngay sau khi Lưu");
    main.Navigate("m15"); P(40);
    Chk(((Button)((System.Collections.IDictionary)T.GetField("_buttons", bf)!.GetValue(main)!)["m15"]!).Classes.Contains("active"), "nút đã chuyển sáng khi mở module");
    Snap(main, "03j-thanh-menu-da-sap-xep");
    // 4) thanh quá chật → nút cuối vào «⋯ Thêm»
    var win0 = main.Width; main.Width = 900; P(30);
    var h3 = Heads(); Console.WriteLine("[menu344] cửa sổ 900 px: " + string.Join(" | ", h3));
    Chk(h3.Any(x => x.StartsWith("⋯")) && h3.Count < h2.Count + 1, "thanh hẹp: có «⋯ Thêm», không tràn");
    var navScroll = main.FindControl<ScrollViewer>("NavScroll")!; var navPanel = main.FindControl<StackPanel>("NavPanel")!;
    Chk(navPanel.Bounds.Width <= navScroll.Bounds.Width + 1, $"nút không vượt thanh ({navPanel.Bounds.Width:0}/{navScroll.Bounds.Width:0})");
    Snap(main, "03k-thanh-menu-hep-them"); main.Width = win0; P(20);
    // 5) đặt lại
    bc.ResetMenu(me); Rebuild(); Chk(Heads().SequenceEqual(h0), "Đặt lại → về mặc định đủ nút");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (menu344) — ĐẠT: " : "Xong (menu344) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.285: SHOTS_ONLY=phim285 — phím tắt / điền / tìm thay / bảng màu kiểu Excel trong Nhập liệu (phím + chuột thật). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "phim285")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Controls.SheetGrid);
    var ok = true;
    void Chk(string what, bool good) { Console.WriteLine($"[phim285] {(good ? "ĐẠT" : "HỎNG")} — {what}"); if (!good) ok = false; }
    main.Navigate("m6"); P(40);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount >= 3 && x.Filterable && !x.Model.ReadOnly);
    double topH = (double)T.GetProperty("TopH", bf)!.GetValue(g)!, rowH = (double)T.GetProperty("RowH", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    var surf = g.GetVisualDescendants().OfType<Control>().First(x => x.GetType().Name == "GridSurface");
    Avalonia.Point At(double x, double y) => surf.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    var none = Avalonia.Input.RawInputModifiers.None; var ctl = Avalonia.Input.RawInputModifiers.Control; var sh = Avalonia.Input.RawInputModifiers.Shift;
    void Click(Avalonia.Point pt, Avalonia.Input.RawInputModifiers m) { main.MouseMove(pt, m); main.MouseDown(pt, Avalonia.Input.MouseButton.Left, m); main.MouseUp(pt, Avalonia.Input.MouseButton.Left, m); P(5); }
    void Key(Avalonia.Input.Key k, Avalonia.Input.RawInputModifiers m, Avalonia.Input.PhysicalKey pk = Avalonia.Input.PhysicalKey.None) { main.KeyPress(k, m, pk, null); main.KeyRelease(k, m, pk, null); P(5); }
    var wc = Enumerable.Range(0, g.Model.ColCount).First(c => !g.Model.Columns[c].ReadOnly && g.Model.Columns[c].Width > 20);
    Avalonia.Point Cell(int r, int c) => At(g.ColX(c) + 12, topH + rowH * (r + 0.5));
    for (var r = 0; r < 10; r++) g.Model.SetCells(new[] { (r, wc, "v" + r) }); P(5);

    // 2. Ctrl + Space / Shift + Space
    Click(Cell(2, wc), none);
    Key(Avalonia.Input.Key.Space, ctl, Avalonia.Input.PhysicalKey.Space);
    Chk($"Ctrl+Space chọn cả cột (dòng {g.VSel.R1}–{g.VSel.R2}, cột {g.VSel.C1}–{g.VSel.C2})", g.VSel.R1 == 0 && g.VSel.R2 >= 9 && g.VSel.C1 == wc && g.VSel.C2 == wc);
    Click(Cell(2, wc), none);
    Key(Avalonia.Input.Key.Space, sh, Avalonia.Input.PhysicalKey.Space);
    Chk($"Shift+Space chọn cả dòng (cột {g.VSel.C1}–{g.VSel.C2}, dòng {g.VSel.R1})", g.VSel.C1 == 0 && g.VSel.C2 == g.Model.ColCount - 1 && g.VSel.R1 == 2 && g.VSel.R2 == 2);

    // 6. Ctrl + ; = ngày hôm nay
    Click(Cell(3, wc), none);
    Key(Avalonia.Input.Key.OemSemicolon, ctl, Avalonia.Input.PhysicalKey.Semicolon);
    Chk($"Ctrl+; điền ngày hôm nay → “{g.Model.Get(3, wc)}”", g.Model.Get(3, wc) == DateTime.Today.ToString("dd/MM/yyyy"));
    Key(Avalonia.Input.Key.OemSemicolon, ctl | sh, Avalonia.Input.PhysicalKey.Semicolon);
    Chk($"Ctrl+Shift+; điền giờ → “{g.Model.Get(3, wc)}”", System.Text.RegularExpressions.Regex.IsMatch(g.Model.Get(3, wc), @"^\d\d:\d\d$"));
    g.Model.Set(3, wc, "v3");

    // 3. Ctrl + Enter: điền cùng giá trị vào mọi ô đang chọn
    Click(Cell(5, wc), none); Click(Cell(7, wc), sh);
    g.BeginEdit("zz"); P(3);
    Key(Avalonia.Input.Key.Enter, ctl, Avalonia.Input.PhysicalKey.Enter);
    Chk($"Ctrl+Enter điền 3 ô: “{g.Model.Get(5, wc)}”, “{g.Model.Get(6, wc)}”, “{g.Model.Get(7, wc)}”; ô ngoài vùng giữ “{g.Model.Get(8, wc)}”", g.Model.Get(5, wc) == "zz" && g.Model.Get(6, wc) == "zz" && g.Model.Get(7, wc) == "zz" && g.Model.Get(8, wc) == "v8");

    // 8. Ctrl + - xóa dòng
    Click(At(10, topH + rowH * 8.5), none);
    var next = g.Model.Get(9, wc);
    Key(Avalonia.Input.Key.OemMinus, ctl, Avalonia.Input.PhysicalKey.Minus);
    Chk($"Ctrl+- xóa dòng 9: dòng 9 nay = “{g.Model.Get(8, wc)}” (trước là dòng 10 “{next}”)", g.Model.Get(8, wc) == next);

    // 18 + 20. kéo ô vuông góc LÊN bằng chuột thật; chuỗi "Tuần n" giảm dần
    g.Model.SetCells(new[] { (6, wc, "Tuần 5") }); P(3);
    Click(Cell(6, wc), none);
    var x2 = g.ColX(wc) + g.Model.Columns[wc].Width; var y2 = topH + rowH * 7;
    var hp = At(x2, y2);
    main.MouseMove(hp, none); main.MouseDown(hp, Avalonia.Input.MouseButton.Left, none);
    main.MouseMove(At(x2 - 20, topH + rowH * 4.5), Avalonia.Input.RawInputModifiers.LeftMouseButton); P(3);
    Snap(main, "20m-keo-o-vuong-len");
    main.MouseUp(At(x2 - 20, topH + rowH * 4.5), Avalonia.Input.MouseButton.Left, none); P(5);
    Chk($"kéo ô vuông góc lên 2 dòng: “{g.Model.Get(4, wc)}”, “{g.Model.Get(5, wc)}”, “{g.Model.Get(6, wc)}”", g.Model.Get(5, wc) == "Tuần 4" && g.Model.Get(4, wc) == "Tuần 3" && g.Model.Get(6, wc) == "Tuần 5");
    g.Model.Undo(); P(3);
    Chk("Ctrl+Z hoàn lại cả lần kéo", g.Model.Get(5, wc) == "zz");
    // kéo sang phải (cột kế): chọn ô wc rồi FillTo(3, wc + 1) với chuỗi ngày
    var wc2 = Enumerable.Range(wc + 1, g.Model.ColCount - wc - 1).FirstOrDefault(c => !g.Model.Columns[c].ReadOnly && g.Model.Columns[c].Width > 20, -1);
    if (wc2 > 0)
    {
        g.Model.SetCells(new[] { (1, wc, "02/12/2026"), (1, wc2, "") }); Click(Cell(1, wc), none);
        g.FillTo(3, wc2); P(3);
        Chk($"điền sang phải: “{g.Model.Get(1, wc2)}” (1 ô ngày kéo ngang tăng 1 ngày như Excel)", g.Model.Get(1, wc2) == "03/12/2026");
    }

    // 16 + 17. nhiều vùng: Ctrl + R, dán
    g.Model.SetCells(new[] { (1, wc, "A"), (3, wc, "x"), (5, wc, "y") }); P(3);
    Click(Cell(1, wc), none); Click(Cell(3, wc), ctl); Click(Cell(5, wc), ctl);
    T.GetMethod("PasteMulti", bf)!.Invoke(g, new object[] { "Q" }); P(3);
    Chk($"dán 1 giá trị vào 3 vùng rời: “{g.Model.Get(1, wc)}”, “{g.Model.Get(3, wc)}”, “{g.Model.Get(5, wc)}”", g.Model.Get(1, wc) == "Q" && g.Model.Get(3, wc) == "Q" && g.Model.Get(5, wc) == "Q" && g.Model.Get(2, wc) == "v2");

    // 10. Ctrl + H: thay tất cả
    g.Model.SetCells(new[] { (0, wc, "abc"), (1, wc, "xabcx"), (2, wc, "ABC") }); P(3);
    Click(Cell(0, wc), none);
    Key(Avalonia.Input.Key.H, ctl, Avalonia.Input.PhysicalKey.H); P(10);
    var fw = typeof(KhoLanh.App.Controls.SheetGrid).GetField("_findWin", bf)!.GetValue(g) as Window;
    Chk("Ctrl+H mở hộp Tìm và thay thế", fw is not null);
    if (fw is not null)
    {
        var tbs = fw.GetVisualDescendants().OfType<TextBox>().ToList();
        tbs[0].Text = "abc"; tbs[1].Text = "ĐÃ"; P(3);
        Snap(fw, "20n-tim-thay-the");
        var all = fw.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string) == "Thay tất cả");
        all.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(5);
        Chk($"Thay tất cả (không phân biệt hoa thường): “{g.Model.Get(0, wc)}”, “{g.Model.Get(1, wc)}”, “{g.Model.Get(2, wc)}”", g.Model.Get(0, wc) == "ĐÃ" && g.Model.Get(1, wc) == "xĐÃx" && g.Model.Get(2, wc) == "ĐÃ");
        g.Model.Undo(); P(3);
        Chk("Ctrl+Z hoàn lại cả lượt thay", g.Model.Get(1, wc) == "xabcx");
        fw.Close(); P(3);
    }
    Key(Avalonia.Input.Key.F, ctl, Avalonia.Input.PhysicalKey.F); P(10);
    var fw2 = typeof(KhoLanh.App.Controls.SheetGrid).GetField("_findWin", bf)!.GetValue(g) as Window;
    if (fw2 is not null)
    {
        var tb = fw2.GetVisualDescendants().OfType<TextBox>().First(); tb.Text = "xabcx"; P(3);
        fw2.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string) == "Tìm tiếp").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(5);
        Chk($"Ctrl+F › Tìm tiếp nhảy tới dòng {g.VR + 1}", g.VR == 1 && g.Col == wc);
        fw2.Close(); P(3);
    }

    // Bảng màu như Excel
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().FirstOrDefault();
    if (ev is not null)
    {
        var cb = ev.GetVisualDescendants().OfType<Button>().First(b => b.Name == "ColorButton");
        var pal = (Control)((Flyout)cb.Flyout!).Content!;
        var hostW = new Window { Width = 300, Height = 420, Content = new Border { Padding = new Thickness(10), Background = Avalonia.Media.Brushes.White, Child = pal } };
        hostW.Show(); P(8); Snap(hostW, "20o-bang-mau-nhu-excel");
        var swatches = pal.GetVisualDescendants().OfType<Button>().Count();
        Chk($"bảng màu có {swatches} nút (7 nhanh + 10 chủ đề + 50 sắc độ + 10 chuẩn + Màu khác + Bỏ màu = 79)", swatches >= 79);
        hostW.Content = null; hostW.Close();
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (phim285) — ĐẠT: " : "Xong (phim285) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "chon272")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Controls.SheetGrid);
    var ok = true;
    main.Navigate("m6"); P(40);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount >= 3 && x.Filterable && !x.Model.ReadOnly);
    double topH = (double)T.GetProperty("TopH", bf)!.GetValue(g)!, rowH = (double)T.GetProperty("RowH", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    var surf = g.GetVisualDescendants().OfType<Control>().First(x => x.GetType().Name == "GridSurface");
    Avalonia.Point At(double x, double y) => surf.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    void Click(Avalonia.Point p, Avalonia.Input.RawInputModifiers m) { main.MouseMove(p, m); main.MouseDown(p, Avalonia.Input.MouseButton.Left, m); main.MouseUp(p, Avalonia.Input.MouseButton.Left, m); P(5); }
    for (var r = 0; r < 8; r++) g.Model.SetCells(new[] { (r, 0, "v" + r), (r, 1, "" + (r + 1)) });
    P(5);
    var none = Avalonia.Input.RawInputModifiers.None; var ctl = Avalonia.Input.RawInputModifiers.Control;
    Click(At(10, topH + rowH * 0.5), none);            // dòng 1
    Click(At(10, topH + rowH * 2.5), ctl);             // + dòng 3
    Click(At(10, topH + rowH * 4.5), ctl);             // + dòng 5
    var rows = string.Join(",", g.SelectedRows);
    Console.WriteLine($"[chon272] Ctrl + bấm số dòng 1, 3, 5 → SelectedRows = {rows} · nhiều vùng = {g.MultiSelect}");
    if (rows != "0,2,4" || !g.MultiSelect) ok = false;
    Snap(main, "20l-chon-nhieu-dong-roi-nhau");
    var cp = (string)T.GetMethod("CopyMulti", bf)!.Invoke(g, null)!;
    Console.WriteLine($"[chon272] chép: “{cp.Replace("\t", " | ").Replace("\r\n", " ⏎ ").Replace("\n", " ⏎ ")}”");
    if (!cp.Contains("v0") || !cp.Contains("v2") || !cp.Contains("v4") || cp.Contains("v1") || cp.Contains("v3")) ok = false;
    T.GetMethod("ClearSelection", bf)!.Invoke(g, null); P(3);
    Console.WriteLine($"[chon272] Delete → ô dòng 1,3,5 = “{g.Model.Get(0, 0)}”,“{g.Model.Get(2, 0)}”,“{g.Model.Get(4, 0)}” · dòng 2,4 = “{g.Model.Get(1, 0)}”,“{g.Model.Get(3, 0)}”");
    if (g.Model.Get(0, 0) != "" || g.Model.Get(2, 0) != "" || g.Model.Get(4, 0) != "" || g.Model.Get(1, 0) != "v1" || g.Model.Get(3, 0) != "v3") ok = false;
    Click(At(10, topH + rowH * 2.5), ctl);             // 1.273: Ctrl + bấm lại dòng 3 = bỏ riêng dòng 3
    Console.WriteLine($"[chon272] Ctrl + bấm lại dòng 3 → {string.Join(",", g.SelectedRows)} · nhiều vùng = {g.MultiSelect}");
    if (string.Join(",", g.SelectedRows) != "0,4" || !g.MultiSelect) ok = false;
    Click(At(10, topH + rowH * 4.5), ctl);             // bỏ tiếp dòng 5 (vùng đang chọn) → còn dòng 1, hết nhiều vùng
    Console.WriteLine($"[chon272] Ctrl + bấm lại dòng 5 → {string.Join(",", g.SelectedRows)} · nhiều vùng = {g.MultiSelect}");
    if (string.Join(",", g.SelectedRows) != "0" || g.MultiSelect) ok = false;
    Click(At(10, topH + rowH * 1.5), ctl); Click(At(10, topH + rowH * 3.5), ctl);   // thêm lại dòng 2, 4
    Click(At(10, topH + rowH * 6.5), none);            // bấm thường = bỏ nhiều vùng
    Console.WriteLine($"[chon272] bấm thường → nhiều vùng = {g.MultiSelect}, chọn {string.Join(",", g.SelectedRows)}");
    if (g.MultiSelect || string.Join(",", g.SelectedRows) != "6") ok = false;
    // 1.284: Ctrl + D khi chọn nhiều vùng rời nhau → chép vùng trên cùng sang các vùng còn lại
    for (var r = 0; r < 8; r++) g.Model.SetCells(new[] { (r, 0, "w" + r), (r, 1, "k" + r) });
    P(3);
    Click(At(10, topH + rowH * 1.5), none); Click(At(10, topH + rowH * 4.5), ctl); Click(At(10, topH + rowH * 6.5), ctl);   // dòng 2 (nguồn), 5, 7
    T.GetMethod("FillDownSelection", bf)!.Invoke(g, null); P(3);
    Console.WriteLine($"[chon272] Ctrl+D nhiều vùng → dòng 5 = {g.Model.Get(4, 0)}/{g.Model.Get(4, 1)}, dòng 7 = {g.Model.Get(6, 0)}, dòng 3 giữ {g.Model.Get(2, 0)}");
    if (g.Model.Get(4, 0) != "w1" || g.Model.Get(4, 1) != "k1" || g.Model.Get(6, 0) != "w1" || g.Model.Get(2, 0) != "w2") ok = false;
    // 1.304: Ctrl + D nhiều vùng tới DÒNG TRỐNG cuối bảng (chưa có trong dữ liệu) — người dùng ảnh Nhập kiểm kê
    var rc0 = g.Model.RowCount;
    Click(At(10, topH + rowH * 7.5), none); Click(At(10, topH + rowH * (rc0 + 0.5)), ctl); Click(At(10, topH + rowH * (rc0 + 2.5)), ctl);
    T.GetMethod("FillDownSelection", bf)!.Invoke(g, null); P(3);
    Console.WriteLine($"[chon272] Ctrl+D tới dòng trống → số dòng {rc0} → {g.Model.RowCount}, dòng {rc0 + 1} = {g.Model.Get(rc0, 0)}, dòng {rc0 + 3} = {g.Model.Get(rc0 + 2, 0)}");
    if (g.Model.RowCount < rc0 + 3 || g.Model.Get(rc0, 0) != "w7" || g.Model.Get(rc0 + 2, 0) != "w7") ok = false;
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (chon272) — ĐẠT: " : "Xong (chon272) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "loc271")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Controls.SheetGrid);
    var ok = true;
    main.Navigate("m6"); P(40);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount >= 3 && x.Filterable && x.Sortable);
    double numW = (double)T.GetProperty("NumW", bf)!.GetValue(g)!;
    var surf = g.GetVisualDescendants().OfType<Control>().First(x => x.GetType().Name == "GridSurface");
    Avalonia.Point At(double x, double y) => surf.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    void Click(Avalonia.Point p) { main.MouseMove(p, Avalonia.Input.RawInputModifiers.None); main.MouseDown(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); main.MouseUp(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); P(5); }
    int SortCol() => (int)T.GetProperty("SortCol", bf)!.GetValue(g)!;
    var showRow = (bool)T.GetProperty("ShowFilterRow", bf)!.GetValue(g)!;
    double x1 = numW + g.Model.Columns[0].Width + g.Model.Columns[1].Width - 9;
    Console.WriteLine($"[loc271] dòng tìm kiếm: {showRow}");
    if (!showRow) ok = false;
    Snap(main, "20i-nut-sap-xep-o-tieu-de");
    Click(At(x1, 12)); var a1 = (SortCol(), g.SortDesc);
    Click(At(x1, 12)); var a2 = (SortCol(), g.SortDesc);
    Click(At(x1, 12)); var a3 = SortCol();
    Console.WriteLine($"[loc271] bấm nút tiêu đề cột 2 ba lần: A→Z {a1} · Z→A {a2} · bỏ {a3}");
    if (a1 != (1, false) || a2 != (1, true) || a3 != -1) ok = false;
    Click(At(x1, 12)); P(3); Snap(main, "20j-sap-xep-a-z");
    g.ClearSort();
    Click(At(x1, 28 + 13)); P(10);   // nút lọc ▾ ở dòng tìm kiếm → mở danh sách lọc
    Snap(main, "20k-nut-loc-o-dong-tim-kiem");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (loc271) — ĐẠT: " : "Xong (loc271) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v194")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.Controls.SheetGrid);
    var ok = true;
    main.Navigate("m6"); P(40);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.RowCount > 3);
    var tick = (bool)T.GetProperty("HasCheck", bf)!.GetValue(g)!;
    double topH = (double)T.GetProperty("TopH", bf)!.GetValue(g)!, rowH = (double)T.GetProperty("RowH", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null)!;
    double numW = (double)T.GetProperty("NumW", bf)!.GetValue(g)!;
    var surf = g.GetVisualDescendants().OfType<Control>().First(x => x.GetType().Name == "GridSurface");
    Avalonia.Point At(double x, double y) => surf.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
    void Click(Avalonia.Point p) { main.MouseMove(p, Avalonia.Input.RawInputModifiers.None); main.MouseDown(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); main.MouseUp(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); P(5); }
    // 1) tiêu đề cột 2 (Mã hàng)
    var c1 = g.Model.Columns[0].Width; var before0 = g.Model.Get(0, 1);
    Click(At(numW + c1 + 30, 12));
    var sel = g.Selection; var sortCol = (int)T.GetProperty("SortCol", bf)!.GetValue(g)!;
    Console.WriteLine($"[v194] ô tích ở Nhập liệu: {tick} · bấm tiêu đề cột 2 → chọn dòng {sel.R1}..{sel.R2} cột {sel.C1}..{sel.C2} / {g.Model.RowCount} dòng · sắp xếp cột {sortCol}");
    if (tick || sel.C1 != 1 || sel.C2 != 1 || sel.R1 != 0 || sel.R2 < g.Model.RowCount - 1 || sortCol >= 0) ok = false;
    Snap(main, "20f-nhap-lieu-chon-cot");
    // 2) số dòng 3
    Click(At(10, topH + rowH * 2.5));
    sel = g.Selection;
    Console.WriteLine($"[v194] bấm số dòng 3 → chọn dòng {sel.R1}..{sel.R2} cột {sel.C1}..{sel.C2} / {g.Model.ColCount} cột");
    if (sel.R1 != 2 || sel.R2 != 2 || sel.C1 != 0 || sel.C2 != g.Model.ColCount - 1) ok = false;
    var txt = (string)T.GetMethod("CopyTextOf", bf)!.Invoke(g, new object[] { T.GetProperty("VSel", bf)!.GetValue(g)! })!;
    Console.WriteLine($"[v194] chép: “{txt.TrimEnd()}”");
    if (!txt.Contains(g.Model.Get(2, 0)) || !txt.Contains(g.Model.Get(2, 1)) || txt.Split('\t').Length < 3) ok = false;
    Snap(main, "20g-nhap-lieu-chon-dong");
    // 4) bấm đúp viền phải tiêu đề cột → vừa dữ liệu (Mã hàng đang cắt chữ → rộng ra; Ghi chú thừa chỗ → hẹp lại)
    void DblBorder(int col)
    {
        double x = numW; for (var i = 0; i <= col; i++) x += g.Model.Columns[i].Width;
        var p = At(x, 12); main.MouseMove(p, Avalonia.Input.RawInputModifiers.None);
        for (var k = 0; k < 2; k++) { main.MouseDown(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); main.MouseUp(p, Avalonia.Input.MouseButton.Left, Avalonia.Input.RawInputModifiers.None); }
        P(5);
    }
    int ColOf(string h) => Enumerable.Range(0, g.Model.ColCount).First(i => g.Model.Columns[i].Header == h);
    int cMa = ColOf("Mã hàng"), cGc = ColOf("Ghi chú");
    double ma0 = g.Model.Columns[cMa].Width, gc0 = g.Model.Columns[cGc].Width;
    DblBorder(cMa); DblBorder(cGc);
    double ma1 = g.Model.Columns[cMa].Width, gc1 = g.Model.Columns[cGc].Width;
    Console.WriteLine($"[v194] bấm đúp viền cột: Mã hàng {ma0:0} → {ma1:0} px · Ghi chú {gc0:0} → {gc1:0} px");
    if (ma1 <= ma0 || gc1 >= gc0) ok = false;
    g.Select(0, 0); Snap(main, "20h-nhap-lieu-co-gian-cot");
    // 3) sắp xếp vẫn được qua SetSort (nút ▾ / chuột phải)
    g.SetSort(1, true); P(3);
    Console.WriteLine($"[v194] sắp xếp Z→A cột Mã hàng: dòng đầu đang hiện = {g.Model.Get((int)T.GetMethod("ToModel", bf)!.Invoke(g, new object[] { 0 })!, 1)}");
    g.ClearSort();
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v194) — ĐẠT: " : "Xong (v194) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.93: SHOTS_ONLY=v193 — ô tích chọn dòng: In chứng từ tích ngày in (ô tiêu đề = tích hết), bảng sửa được có ô tích, bảng chỉ xem không. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v193")
{
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    bool Tick(KhoLanh.App.Controls.SheetGrid g) => (bool)typeof(KhoLanh.App.Controls.SheetGrid).GetProperty("HasCheck", bf)!.GetValue(g)!;
    var ok = true;
    main.Navigate("m12"); P(40);
    var gg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount > 0 && x.Model.Columns[0].Header == "Số phiếu");
    var view = main.PageHost.Content!;
    int Sel() => ((System.Collections.IEnumerable)view.GetType().GetMethod("Selected", bf)!.Invoke(view, null)!).Cast<object>().Count();
    gg.SetChecked(new[] { 0, 2 }, true); P(5);
    var info = main.PageHost.GetVisualDescendants().OfType<TextBlock>().FirstOrDefault(t => t.Text?.StartsWith("Đã tích") == true)?.Text ?? "";
    Console.WriteLine($"[v193] In chứng từ: ô tích = {Tick(gg)}, {gg.Model.RowCount} ngày, tích 2 → in / gộp {Sel()} phiếu · “{info}”");
    if (!Tick(gg) || Sel() != 2 || !info.Contains("Đã tích 2 ngày")) ok = false;
    Snap(main, "29b-in-chung-tu-tich-ngay");
    gg.SetChecked(Enumerable.Range(0, gg.Model.RowCount), true); P(3);
    Console.WriteLine($"[v193] tích hết → {Sel()} / {gg.Model.RowCount}");
    if (Sel() != gg.Model.RowCount) ok = false;
    gg.SetChecked(gg.CheckedRows, false); P(3);
    Console.WriteLine($"[v193] bỏ tích → theo dòng đang chọn: {Sel()}");
    if (Sel() != 1) ok = false;
    foreach (var (k, wantEdit) in new[] { ("m6", false), ("m4", true), ("m13", false) })   // 1.94: Nhập liệu tắt ô tích (RowChecks = false)
    {
        main.Navigate(k); P(40);
        var grids = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible && x.Model.ColCount > 0).ToList();
        var bad = grids.Where(x => Tick(x) == x.Model.ReadOnly && x.CheckCol < 0 && x.RowChecks is null).ToList();
        Console.WriteLine($"[v193] {k}: {grids.Count} bảng · " + string.Join(" · ", grids.Select(x => $"{(x.Model.ReadOnly ? "chỉ xem" : "sửa được")} ô tích={Tick(x)}")));
        if (bad.Count > 0 || (wantEdit && !grids.Any(x => !x.Model.ReadOnly && Tick(x)))) ok = false;
        if (k == "m6") Snap(main, "20d-nhap-lieu-o-tich");
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v193) — ĐẠT: " : "Xong (v193) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.83: SHOTS_ONLY=v183 — header gọn: 1 thanh 44px + hàng tên trang 36px có tab cấp 1 (1366×768). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v183")
{
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    var ok = true;
    var navSv = hw.NavPanel.Parent as Control;
    Console.WriteLine($"[v183] menu rộng {hw.NavPanel.Bounds.Width:0} / chỗ {navSv?.Bounds.Width:0}");
    if (navSv is not null && hw.NavPanel.Bounds.Width > navSv.Bounds.Width + 1) ok = false;
    foreach (var (k, n, tabs) in new[] { ("m4", "v183-ra-dong", true), ("m13", "v183-phieu-xuat", true), ("m1", "v183-an-an", true), ("m2", "v183-gui", true),
        ("m7", "v183-vi-tri", false), ("m8", "v183-so-do", false), ("lx", "v183-tong-quan", false), ("m6", "v183-nhap-lieu", false), ("m9", "v183-kiem-ke", false), ("m10", "v183-khang-sinh", false), ("users", "v183-tai-khoan", false), ("m3sk", "v183-nxt", false) })
    {
        hw.Navigate(k); P(40);
        var tc = hw.PageTabs;
        var y = tc is null ? -1 : tc.TranslatePoint(new Avalonia.Point(0, 0), hw)?.Y ?? -1;
        var content = hw.PageHost.TranslatePoint(new Avalonia.Point(0, 0), hw)?.Y ?? -1;
        Console.WriteLine($"[v183] {k}: tab chung hàng = {(tc is null ? "không" : $"có ({tc.ItemCount} tab, y={y:0})")} · nội dung từ y={content:0}");
        if (tc is not null) Console.WriteLine("        tab: " + string.Join(" ", tc.Items.OfType<TabItem>().Select(t => $"{t.Bounds.Height:0}@{t.TranslatePoint(new Avalonia.Point(0, 0), hw)?.Y:0}")) + $" · cls={string.Join(",", tc.Classes)} · host margin={hw.PageHost.Margin}");
        if (tabs && (tc is null || y > 45)) ok = false;
        if (tc is not null && tc.Items.OfType<TabItem>().Any(t => t.IsVisible && (t.TranslatePoint(new Avalonia.Point(0, 0), hw)?.Y ?? 99) > 46)) { Console.WriteLine("        HỎNG: tab không nằm trên hàng tên trang"); ok = false; }
        P(20); hw.InvalidateMeasure(); hw.InvalidateVisual(); P(10);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(3); P(5);
        Snap(hw, n);
    }
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v183) — ĐẠT: " : "Xong (v183) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.84: SHOTS_ONLY=v184 — mẫu chuẩn module (thanh công cụ 1 hàng, tab con = nút gạt kéo vào thanh, bảng ≥ 8 dòng) ở 1366×768.
// V184_KEYS=m4,m12 để chụp riêng. In số dòng bảng lớn nhất thấy được; dưới 8 dòng → thoát mã 1.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v184")
{
    void P(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var hw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; hw.Show(); P();
    var ok = true;
    var only = (Environment.GetEnvironmentVariable("V184_KEYS") ?? "").Split(',', StringSplitOptions.RemoveEmptyEntries).ToHashSet();
    var scenes = new List<(string Key, string Name, int[] Path)>
    {
        ("m4", "v184-ra-dong", new int[0]), ("m4", "v184-ra-dong-da-luu", new[] { 1 }),
        ("m12", "v184-chung-tu", new int[0]), ("m12", "v184-chung-tu-bang", new[] { -1, 1 }),
        ("m9", "v184-kiem-ke", new[] { 0 }), ("m9", "v184-kiem-ke-ke-toan", new[] { 2 }),
        ("m1", "v184-an-an", new int[0]), ("m1", "v184-an-an-bao-cao", new[] { 1 }), ("m1", "v184-an-an-tong-hop", new[] { 5 }),
        ("m2", "v184-gui", new int[0]), ("m2", "v184-gui-phieu", new[] { 2 }), ("m2", "v184-gui-dac-tinh", new[] { 4 }),
        ("m7", "v184-vi-tri", new int[0]), ("m3sk", "v184-nxt", new int[0]), ("m3sk", "v184-nxt-so-cai", new[] { 6 }),
        ("m8", "v184-so-do", new int[0]), ("m8", "v184-so-do-phieu-in", new[] { 4 }),
        ("m5", "v184-doi-chieu", new int[0]), ("m7ck", "v184-cuoi-ky", new int[0]), ("m3", "v184-tong-hop", new[] { 1 }), ("m3", "v184-tong-hop-anh-xa", new[] { 2 }),
        ("m3dm", "v184-danh-muc", new int[0]), ("m10", "v184-khang-sinh", new int[0]), ("m10", "v184-khang-sinh-excel", new[] { 3 }),
        ("m11", "v184-pxht", new int[0]), ("m1vtb", "v184-vtb", new int[0]), ("m6", "v184-nhap-lieu", new int[0]), ("m13", "v184-phieu-xuat", new int[0]),
        ("m14", "v184-c3d", new int[0]), ("m22", "v184-so-sanh", new int[0]), ("audit", "v184-nhat-ky", new int[0]), ("dulieu", "v184-du-lieu", new int[0]),
    };
    foreach (var (k, n, path) in scenes)
    {
        if (only.Count > 0 && !only.Contains(k)) continue;
        hw.Navigate(k); P(40);
        // path: chỉ số tab cấp 1, rồi cấp 2… (-1 = giữ nguyên cấp đó)
        var level = 0; Control scope = hw.PageHost;
        foreach (var idx in path)
        {
            var tcs = scope.GetVisualDescendants().OfType<TabControl>().Where(t => t.IsEffectivelyVisible).ToList();
            var tc = tcs.FirstOrDefault();
            if (tc is null) break;
            if (idx >= 0 && idx < tc.ItemCount) { tc.SelectedIndex = idx; P(30); }
            scope = tc.GetVisualDescendants().OfType<Avalonia.Controls.Presenters.ContentPresenter>().FirstOrDefault(p => p.Name == "PART_SelectedContentHost" && p.TemplatedParent == tc) ?? (Control)tc;
            level++;
        }
        P(20); hw.InvalidateMeasure(); hw.InvalidateVisual(); P(10);
        Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(3); P(5);
        var grids = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(g => g.IsEffectivelyVisible && g.Bounds.Height > 0).ToList();
        var big = grids.OrderByDescending(g => g.Bounds.Height * g.Bounds.Width).FirstOrDefault();
        var rows = big is null ? -1 : (int)((big.Bounds.Height - KhoLanh.App.Controls.SheetGrid.HeadH - 26 - 30) / KhoLanh.App.Controls.SheetGrid.RowH);
        var gy = big?.TranslatePoint(new Avalonia.Point(0, 0), hw)?.Y ?? -1;
        var trs = hw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.ToolRow>().Where(t => t.IsEffectivelyVisible).Select(t => $"{t.Bounds.Height:0}@{t.TranslatePoint(new Avalonia.Point(0, 0), hw)?.Y:0}").ToList();
        Console.WriteLine($"[v184] {n}: bảng lớn y={gy:0} cao={big?.Bounds.Height:0} ≈ {rows} dòng · thanh công cụ: {string.Join(" ", trs)}");
        if (big is not null && rows < 8 && big.Model.RowCount > rows) { Console.WriteLine("        HỎNG: bảng dưới 8 dòng"); ok = false; }
        Snap(hw, n);
    }
    hw.Close(); s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v184) — ĐẠT: " : "Xong (v184) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v206")
{
    // 1.106: LAN theo tài khoản — Giữa các máy › Mạng LAN: không cài tay IP / mã, Quản trị bật / tắt máy chủ.
    void Wait6(int n = 40) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.Settings.Set("acct_url", KhoLanh.Core.Services.PhoneWebApp.DefaultUrl); s.Settings.Set("acct_token", KhoLanh.Core.Services.Secret.Protect("mau"));
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show();
    w.Navigate("lan"); Wait6(60);
    var lv = w.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.LanView>().FirstOrDefault();
    var ok6 = lv is not null && lv.ClaimButton.IsVisible;
    Console.WriteLine($"[v206] Mạng LAN: nút \"{lv?.ClaimButton.Content}\" {(lv?.ClaimButton.IsVisible == true ? "hiện" : "ẩn")}");
    if (lv is not null) { lv.LanTabs.SelectedIndex = 1; Wait6(30); }
    CheckUnderNav(w, "v206-lan-theo-tai-khoan"); Snap(w, "v206-lan-theo-tai-khoan");
    s.Lan.Dispose();
    if (!ok6 || Environment.ExitCode != 0) { Console.WriteLine("Xong (v206) — CHƯA ĐẠT"); Environment.Exit(1); }
    Console.WriteLine("Xong (v206) — ĐẠT: " + outDir); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v205")
{
    // 1.105 (phương án A): Hệ thống › Kết nối + Đồng bộ & sao lưu (4 tab) + Cài đặt máy gọn, khóa menu cũ mở đúng tab. Tự kiểm, thoát mã 1 nếu hỏng.
    var ok = true;
    void Bad(string m) { Console.WriteLine("        HỎNG: " + m); ok = false; }
    void Wait(int n = 40) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    void Connected(bool on)
    {
        s.Settings.Set(KhoLanh.Core.Services.PhoneWebApp.KeyToken, on ? KhoLanh.Core.Services.Secret.Protect("mau") : "");
        s.Settings.Set("acct_url", on ? KhoLanh.Core.Services.PhoneWebApp.DefaultUrl : ""); s.Settings.Set("acct_token", on ? KhoLanh.Core.Services.Secret.Protect("mau") : "");
        s.Settings.Set("acct_last_pull", on ? DateTime.Now.AddMinutes(-12).ToString("yyyy-MM-dd HH:mm:ss") : "");
    }
    Directory.CreateDirectory(s.Backup.AutoBackupFolder);
    s.Backup.ManualBackup(Path.Combine(s.Backup.AutoBackupFolder, $"tu-dong_{DateTime.Today:yyyy-MM-dd}.db"));
    s.Audit.Log("admin", "Đồng bộ điện thoại: Đẩy lên", "m1 1284 dòng, m2 312 dòng, m7 2410 dòng");
    s.Audit.Log("admin", "Đồng bộ điện thoại: Nhận phiếu", "m1 1 phiếu, m7 1 phiếu");
    s.Audit.Log("admin", "Kết nối tài khoản dùng chung", "tải về 6 tài khoản");
    s.Audit.Log("admin", "Tự nhận vai LAN", "máy chủ chính");
    var w = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; w.Show();
    foreach (var on in new[] { true, false })
    {
        Connected(on);
        w.Navigate("audit"); Wait(10); w.Navigate("ketnoi"); Wait();
        if (w.PageHost.Content is not KetNoiView kv) { Bad("ketnoi không mở KetNoiView"); continue; }
        var sheet = kv.Shown.FirstOrDefault(x => x.Name == "Google Sheet chung");
        Console.WriteLine($"[v205] Kết nối ({(on ? "đã nối" : "chưa nối")}): {string.Join(" | ", kv.Shown.Select(x => x.Name + "=" + x.State))}");
        if (sheet.State != (on ? "ok" : "off")) Bad($"Google Sheet chung = {sheet.State}");
        CheckUnderNav(w, "v205-ket-noi");
        Snap(w, on ? "v205-ket-noi" : "v205-ket-noi-chua");
        if (!on)
        {
            _ = kv.WizardForTest(); Wait(20);
            if (KetNoiView.LastWizard is { } wz) { Snap(wz, "v205-ket-noi-lan-dau"); wz.Close(); Wait(10); } else Bad("không mở được hộp Kết nối lần đầu");
        }
    }
    Connected(true);
    w.Navigate("dongbo"); Wait();
    if (w.PageHost.Content is DongBoView dv)
    {
        var heads = dv.Tabs.Items.OfType<TabItem>().Select(t => t.Header?.ToString()).ToList();
        Console.WriteLine($"[v205] Đồng bộ & sao lưu: tab {string.Join(" · ", heads)} · Máy chủ: {dv.MayChu.State}");
        if (string.Join("|", heads) != "Máy chủ|Điện thoại|Sao lưu") Bad("cần 3 tab Máy chủ · Điện thoại · Sao lưu (1.121)");
        string[] names = { "v205-may-chu", "v205-dien-thoai", "v205-sao-luu" };
        for (var t = 0; t < dv.Tabs.ItemCount; t++)
        {
            dv.Tabs.SelectedIndex = t; Wait(30);
            CheckUnderNav(w, names[t]); Snap(w, names[t]);
            foreach (var g in w.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(g => g.IsEffectivelyVisible))
                Console.WriteLine($"   [{names[t]}] bảng cao {g.Bounds.Height:0}");
        }
    }
    else Bad("dongbo không mở DongBoView");
    foreach (var (key, tab) in new[] { ("phone", "Điện thoại"), ("dcn", "Sao lưu"), ("lan", "Máy chủ"), ("drive", "Máy chủ"), ("dulieu", "Máy chủ"), ("saoluu", "Sao lưu") })
    {
        w.Navigate("audit"); Wait(10); w.Navigate(key); Wait(20);
        var h = (w.PageHost.Content as DongBoView)?.Tabs.SelectedItem is TabItem ti ? ti.Header?.ToString() : null;
        Console.WriteLine($"[v205] khóa cũ \"{key}\" → {h}");
        if (h != tab) Bad($"khóa {key} mở {h}, cần {tab}");
    }
    w.Navigate("capnhat"); Wait();
    CheckUnderNav(w, "v205-cap-nhat"); Snap(w, "v205-cap-nhat");
    if (navBad.Count > 0) ok = false;
    w.Close();
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v205) — ĐẠT: " : "Xong (v205) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.387: bỏ Cài đặt máy — Máy này + Khởi động cùng Windows ở Kết nối; Cập nhật phần mềm menu riêng. SHOTS_ONLY=v387 (1366×768); thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v387")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[v387] SAI: " + m); }
    void W(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(20); Pump(); } }
    main.Width = 1366; main.Height = 768; W();
    string Texts() => string.Join(" | ", main.PageHost.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
    main.Navigate("ketnoi"); W(40);
    if (main.PageHost.Content is not KetNoiView) Bad("không mở được Kết nối");
    foreach (var t in new[] { "Máy này", "Tên kho", "Khởi động cùng Windows" }) if (!Texts().Contains(t)) Bad("Kết nối thiếu «" + t + "»");
    CheckUnderNav(main, "v387-ket-noi"); Snap(main, "v387a-ket-noi-may-nay");
    main.Navigate("lx"); W(10); main.Navigate("backup"); W(30);
    if (main.PageHost.Content is not KetNoiView) Bad("khóa cũ backup không mở Kết nối");
    main.Navigate("capnhat"); W(40);
    if (main.PageHost.Content is not CapNhatView) Bad("không mở được Cập nhật phần mềm");
    foreach (var t in new[] { "Đang dùng bản", "Cập nhật phần mềm" }) if (!Texts().Contains(t)) Bad("Cập nhật thiếu «" + t + "»");
    if (Texts().Contains("Đã chuyển đi chỗ khác")) Bad("còn khối Đã chuyển đi chỗ khác");
    CheckUnderNav(main, "v387-cap-nhat"); Snap(main, "v387b-cap-nhat");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v387) — ĐẠT: " : "Xong (v387) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.391: ô tìm cột Mã hàng — gõ chữ vẫn thấy nút lọc ▾ + danh sách mã tương tự để chọn. SHOTS_ONLY=v391; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v391")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[v391] SAI: " + m); }
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(20); Pump(); } }
    var gm = new KhoLanh.Core.Grid.GridModel { ReadOnly = true };
    var codes = new[] { "HLSO-1620", "HLSO-2125", "HLSO-1620-BL", "PD-1620", "PTO-1620", "HLSO-3140", "PDTO-2630", "SQ-0810" };
    gm.Load(new[] { new KhoLanh.Core.Grid.GridColumn("v", "Vị trí kệ cũ", 130), new KhoLanh.Core.Grid.GridColumn("m", "Mã hàng", 240), new KhoLanh.Core.Grid.GridColumn("s", "Size", 80), new KhoLanh.Core.Grid.GridColumn("k", "SL chờ (kiện)", 110, "number") },
        Enumerable.Range(0, 40).Select(i => new[] { $"A{i % 6 + 1}-{i % 9 + 1:00}", codes[i % codes.Length], (16 + i % 5).ToString(), (10 + i * 3).ToString() }));
    var g = new KhoLanh.App.Controls.SheetGrid(gm) { SpareRows = 0 };
    var w = new Window { Width = 900, Height = 520, Content = new Border { Padding = new Thickness(12), Child = g } };
    w.Show(); W();
    var ed = (TextBox)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_fEditor", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(g)!;
    var pop = (Avalonia.Controls.Primitives.Popup)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_fHint", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(g)!;
    void Key(Avalonia.Input.Key k) { ed.RaiseEvent(new Avalonia.Input.KeyEventArgs { Key = k, RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent }); W(5); }
    g.TypeFilterForTest(1, "1620"); W(20);
    Console.WriteLine("[v391] gõ 1620 → " + string.Join(", ", g.FilterHintsForTest.Select(h => $"{h.Value}({h.Count})")));
    if (g.FilterHintsForTest.Count < 4 || !pop.IsOpen) Bad("không hiện gợi ý mã khi gõ 1620");
    if (ed.Bounds.Width > gm.Columns[1].Width - 10) Bad($"ô gõ còn che nút lọc ▾ (rộng {ed.Bounds.Width:0})");
    if (pop.IsOpen && pop.Child is Control ch1) SnapPopup(w, ch1, ed, "v391a-go-ma-goi-y"); else Snap(w, "v391a-go-ma-goi-y");
    g.TypeFilterForTest(1, "HLS0 1620"); W(20);   // gõ nhầm chữ O thành số 0
    Console.WriteLine("[v391] gõ HLS0 1620 → " + string.Join(", ", g.FilterHintsForTest.Select(h => h.Value)));
    if (g.FilterHintsForTest.Count > 0 || pop.IsOpen) Bad("1.399: gõ sai vẫn hiện gợi ý gần giống");
    g.TypeFilterForTest(1, "HLSO-1620"); W(20);
    if (pop.IsOpen && pop.Child is Control ch2) SnapPopup(w, ch2, ed, "v391b-go-ma-dung"); else Snap(w, "v391b-go-ma-dung");
    Key(Avalonia.Input.Key.Down); Key(Avalonia.Input.Key.Enter); W(20);
    var ft = g.FilterOf(1)?.Text ?? "";
    Console.WriteLine($"[v391] chọn gợi ý → lọc «{ft}», còn {g.VCount} dòng, ô gõ {(ed.IsVisible ? "mở" : "đóng")}, gợi ý {(pop.IsOpen ? "mở" : "đóng")}");
    if (ft != "=HLSO-1620" || g.VCount != 5 || ed.IsVisible || pop.IsOpen || g.VCount == 0) Bad("chọn gợi ý không lọc đúng");
    Snap(w, "v391c-da-loc-van-co-nut");
    // 1.501: cột vị trí gõ thì lọc luôn, không hiện danh sách gợi ý
    g.SetFilter(1, ""); g.TypeFilterForTest(0, "A1"); W(40);
    if (g.FilterHintsForTest.Count > 0 || pop.IsOpen) Bad("1.501: cột vị trí còn hiện gợi ý");
    Key(Avalonia.Input.Key.Enter);   // chụp không màn hình: DispatcherTimer không chạy → Enter để áp lọc
    if (g.VCount == 0 || g.VCount >= 40) Bad($"1.501: gõ ở cột vị trí không lọc (còn {g.VCount} dòng)");
    Console.WriteLine($"[v391] cột vị trí gõ A1 → còn {g.VCount} dòng, gợi ý {(pop.IsOpen ? "mở" : "đóng")}");
    Snap(w, "v391d-cot-vi-tri-khong-goi-y");
    w.Close();
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v391) — ĐẠT: " : "Xong (v391) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.139: Hẹn giờ tắt máy — SHOTS_ONLY=hg: trang ở 1366×768, trước / sau khi có hẹn giờ (chỉ ghi settings, KHÔNG gọi lệnh shutdown thật); thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "hg")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[HG] SAI: " + m); }
    void W(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(20); Pump(); } }
    main.Width = 1366; main.Height = 768; W();
    main.Navigate("hengio"); W(40);
    var v = main.PageHost.GetVisualDescendants().OfType<HenGioView>().FirstOrDefault();
    if (v is null) { Bad("không mở được trang Hẹn giờ tắt máy"); s.Lan.Dispose(); Environment.Exit(1); }
    string Texts() => string.Join(" | ", v!.GetVisualDescendants().OfType<Avalonia.Controls.TextBlock>().Where(t => t.IsEffectivelyVisible).Select(t => t.Text ?? ""));
    if (!Texts().Contains("Chưa hẹn giờ tắt máy")) Bad("trạng thái đầu không đúng: " + Texts());
    CheckUnderNav(main, "hg-1366");
    Snap(main, "hg1-chua-hen");
    s.Settings.Set(KhoLanh.Core.HenGio.HenGioService.Key, DateTime.Now.AddMinutes(95).ToString("o"));
    main.Navigate("lx"); W(10); main.Navigate("hengio"); W(40);
    v = main.PageHost.GetVisualDescendants().OfType<HenGioView>().FirstOrDefault();
    if (v is null || !Texts().Contains("Máy tắt lúc") || !Texts().Contains("Còn 1 giờ")) Bad("không hiện đếm ngược: " + (v is null ? "" : Texts()));
    var huy = v!.GetVisualDescendants().OfType<Avalonia.Controls.Button>().FirstOrDefault(b => (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Contains("Hủy hẹn giờ"));
    if (huy is null || !huy.IsEnabled) Bad("nút Hủy hẹn giờ không bật khi đang hẹn");
    Snap(main, "hg2-dang-hen");
    s.Settings.Set(KhoLanh.Core.HenGio.HenGioService.Key, "");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (hg) — ĐẠT: " : "Xong (hg) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.129: Chấm công — dữ liệu GIẢ (tên giả) theo đúng dạng file "Chi tiết chấm công" của máy chấm công; tự kiểm tính giờ + sửa tay qua lưới.
// SHOTS_ONLY=cc; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cc")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[CC] SAI: " + m); }
    void W(int n = 30) { for (var i = 0; i < n; i++) { Thread.Sleep(20); Pump(); } }
    var fp = System.IO.Path.Combine(outDir, "cham-cong-mau.xlsx");
    using (var wbk = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wbk.AddWorksheet("Sheet1");
        ws.Cell(1, 1).Value = "CHI TIẾT CHẤM CÔNG"; ws.Cell(2, 1).Value = "Từ ngày 01/10/2026 đến ngày 31/10/2026";
        var hh = new[] { "Mã nhân viên", "Tên nhân viên", "Phòng ban", "Chức vụ", "Ngày", "Thứ", "Giờ vào", "Giờ ra", "Công", "Giờ", "Tên ca" };
        for (var c = 0; c < hh.Length; c++) ws.Cell(3, c + 1).Value = hh[c];
        var ten = new[] { ("9001", "Trần Văn An"), ("9002", "Lê Thị Bình"), ("9003", "Phạm Minh Cường"), ("9004", "Võ Thanh Dũng"), ("9005", "Đặng Hữu Em"), ("9006", "Bùi Quốc Phong"), ("9007", "Ngô Văn Giàu") };
        var rnd = new Random(7); var r = 4;
        foreach (var (ma, tn) in ten)
            for (var d = 1; d <= 31; d++)
            {
                var day = new DateTime(2026, 10, d);
                ws.Cell(r, 1).Value = ma; ws.Cell(r, 2).Value = tn; ws.Cell(r, 3).Value = "Kho"; ws.Cell(r, 5).Value = day; ws.Cell(r, 5).Style.DateFormat.Format = "M/d/yy";
                ws.Cell(r, 6).Value = day.DayOfWeek == DayOfWeek.Sunday ? "CN" : "T." + ((int)day.DayOfWeek + 1); ws.Cell(r, 11).Value = "HC";
                if (rnd.Next(10) > 0)
                {
                    ws.Cell(r, 7).Value = $"{6 + rnd.Next(2):00}:{rnd.Next(60):00}";
                    var ra = rnd.Next(5) == 0 ? 19 * 60 + rnd.Next(60) : 16 * 60 + 25 + rnd.Next(40);
                    if (!(ma == "9003" && d == 9)) ws.Cell(r, 8).Value = $"{ra / 60:00}:{ra % 60:00}";   // quên bấm ra
                }
                if (ma == "9004" && d == 1) ws.Cell(r, 7).Value = "00:51";                               // lần bấm ra của đêm trước
                r++;
            }
        for (var d = 1; d <= 31; d++) { ws.Cell(r, 1).Value = "8001"; ws.Cell(r, 2).Value = "Công nhân khác"; ws.Cell(r, 3).Value = "Công Nhân"; ws.Cell(r, 5).Value = new DateTime(2026, 10, d); ws.Cell(r, 7).Value = "06:00"; ws.Cell(r, 8).Value = "14:00"; r++; }
        wbk.SaveAs(fp);
    }
    var cc = s.ChamCong; cc.Load();
    var kq = cc.Commit(KhoLanh.Core.ChamCong.ChamCongService.ReadFile(fp), new[] { "Kho" });
    if (kq.Dong != 7 * 31 || kq.NvMoi != 7) Bad($"nạp {kq.Dong} dòng / {kq.NvMoi} người");
    var nvl = cc.NhanVien.ToList();
    for (var i = 0; i < nvl.Count; i++) nvl[i].Nhom = i < 3 ? "XUẤT" : i < 6 ? "NHẬP" : "VP";
    nvl.Add(new KhoLanh.Core.ChamCong.CcNhanVien { Ten = "Lý Văn Lộc (làm thay)", Nhom = "XUẤT", PhongBan = "Kho" });
    cc.SaveNhanVien(nvl); cc.Load();
    var loc = cc.NhanVien[^1];
    cc.SaveSua("2026-10", new[] { 5, 6, 7 }.Select(d => new KhoLanh.Core.ChamCong.CcSua { Nv = loc.Id, Ngay = new DateOnly(2026, 10, d), ChepTu = cc.NhanVien[0].Id })
        .Append(new KhoLanh.Core.ChamCong.CcSua { Nv = cc.NhanVien[0].Id, Ngay = new DateOnly(2026, 10, 2), VSom = 1, GhiChu = "đóng cont trưa" }));
    main.Navigate("m24cc"); W(60);
    var v = main.PageHost.GetVisualDescendants().OfType<ChamCongView>().FirstOrDefault();
    if (v is null) { Bad("không mở được trang Chấm công"); s.Lan.Dispose(); Environment.Exit(1); }
    var t = cc.Tinh("2026-10");
    var a1 = t.Dong[(cc.NhanVien[0].Id, new DateOnly(2026, 10, 5))]; var l1 = t.Dong[(loc.Id, new DateOnly(2026, 10, 5))];
    if (l1.Vao != a1.Vao || l1.Chot != a1.Chot) Bad($"chép giờ: {l1.Vao}/{l1.Chot} ≠ {a1.Vao}/{a1.Chot}");
    var c9 = t.Dong[(cc.NhanVien[2].Id, new DateOnly(2026, 10, 9))];
    if (!c9.CanhBao.StartsWith("Chỉ có 1 lần chấm")) Bad("thiếu cảnh báo quên bấm ra: " + c9.CanhBao);
    // nghỉ có phép: chọn 1 ngày nghỉ (0 giờ chốt) đang được bù của người thứ 2 → đánh dấu phép → ngày đó không còn được bù
    var nv2 = cc.NhanVien[1];
    var bu = t.Ngays.FirstOrDefault(d => t.Dong[(nv2.Id, d)].Chot == 0 && t.Dong[(nv2.Id, d)].Nhan.Count > 0);
    if (bu != default)
    {
        cc.SaveSua("2026-10", new[] { new KhoLanh.Core.ChamCong.CcSua { Nv = nv2.Id, Ngay = bu, Loai = "P" } });
        t = cc.Tinh("2026-10");
        var dp = t.Dong[(nv2.Id, bu)];
        Console.WriteLine($"[CC] nghỉ phép {bu:dd/MM}: sau sang {dp.SauSang} giờ, nhận {dp.Nhan.Count} lần");
        if (dp.SauSang != 0 || dp.Nhan.Count > 0) Bad("ngày nghỉ có phép vẫn được bù");
    }
    else Bad("dữ liệu mẫu không có ngày nghỉ được bù để thử nghỉ phép");
    Console.WriteLine($"[CC] {t.Nvs.Count} người · tổng {t.Nvs.Sum(t.TongGio):0.##} giờ · cần xem {t.Rows.Count(x => x.CanhBao.Length > 0)} · đã sửa {t.Rows.Count(x => x.DaSua)} · sang công {t.SangList.Count} lần / {t.SangList.Sum(x => x.Lan.Gio):0.##} giờ");
    if (t.SangList.Count == 0) Bad("không có lần sang công nào");
    // sang công chỉ dời giờ giữa các ngày: tổng giờ không đổi; giờ dư chưa dùng vẫn nằm trên ngày làm dư (> 8 tiếng = tăng ca)
    foreach (var n in t.Nvs)
    {
        if (Math.Abs(t.TongSau(n) - t.TongGio(n)) > 1e-6) Bad($"sang công làm đổi tổng giờ: {n.Ten} {t.TongSau(n)} ≠ {t.TongGio(n)}");
        var du = t.Ngays.Sum(d => Math.Max(0, t.Dong[(n.Id, d)].SauSang - 8));
        if (Math.Abs(du - t.DuCon[n.Id]) > 1e-6) Bad($"giờ dư còn lại lệch: {n.Ten} {du} ≠ {t.DuCon[n.Id]}");
        if (t.DuCon[n.Id] > 0 && t.Ngays.Any(d => t.Dong[(n.Id, d)].SauSang < 8)) Bad($"{n.Ten} còn giờ dư mà vẫn có ngày chưa đủ 8 tiếng");
    }
    // 1.129 lễ / Tết / công tác: ngày 20/10 = lễ chung (Cấu hình), người thứ 4 công tác ngày 21 + 22 (không giờ chấm)
    {
        var cfg = cc.CauHinh; cfg.NgayLe[new DateOnly(2026, 10, 20)] = ("L", "Lễ thử (dữ liệu giả)"); cc.SaveCauHinh(cfg);
        var nv4 = cc.NhanVien[3];
        cc.SaveSua("2026-10", new[] { 21, 22 }.Select(d => new KhoLanh.Core.ChamCong.CcSua { Nv = nv4.Id, Ngay = new DateOnly(2026, 10, d), Loai = "CT", Vao = "", Ra = "" }));
        t = cc.Tinh("2026-10");
        var le = new DateOnly(2026, 10, 20);
        foreach (var n in t.Nvs)
        {
            var dl = t.Dong[(n.Id, le)];
            if (dl.Loai != "L" || dl.TenLe.Length == 0) Bad($"{n.Ten} ngày 20 chưa là lễ chung ({dl.Loai})");
            if (dl.Nhan.Count > 0 || dl.Cho.Count > 0) Bad($"{n.Ten} ngày lễ vẫn sang công");
            if (dl.DuCong && (Math.Abs(dl.SauSang - 8) > 1e-9 || dl.GioLe != 0)) Bad($"{n.Ten} nghỉ lễ: sau sang {dl.SauSang} (cần 8), giờ lễ {dl.GioLe} (cần 0)");
            if (!dl.DuCong && Math.Abs(dl.GioLe - dl.Chot) > 1e-9) Bad($"{n.Ten} đi làm ngày lễ: giờ lễ {dl.GioLe} ≠ chốt {dl.Chot}");
        }
        foreach (var d in new[] { 21, 22 })
        {
            var dc = t.Dong[(nv4.Id, new DateOnly(2026, 10, d))];
            if (dc.Loai != "CT" || !dc.DuCong || Math.Abs(dc.SauSang - 8) > 1e-9 || dc.Nhan.Count > 0 || dc.CanhBao.Length > 0) Bad($"công tác ngày {d}: loại {dc.Loai} đủ công {dc.DuCong} sau sang {dc.SauSang} nhận {dc.Nhan.Count} cảnh báo \"{dc.CanhBao}\"");
        }
        Console.WriteLine($"[CC] lễ 20/10: {t.Nvs.Count(n => !t.Dong[(n.Id, le)].DuCong)} người đi làm, {t.Nvs.Count(n => t.Dong[(n.Id, le)].DuCong)} người nghỉ đủ công (giờ lễ {t.Nvs.Sum(t.GioLe):0.##}) · công tác {t.NgayLoai(nv4, "CT")} ngày · nghỉ phép {t.Nvs.Sum(t.NgayPhep)} ngày");
        v!.Reload(); W();
    }
    Snap(main, "cc1-bang-cong");
    // sửa tay qua lưới Chi tiết: ngày 9 người thứ 3 quên bấm ra → gõ 17:00
    v!._tabs.SelectedIndex = 1; W();
    var cbo = v.GetVisualDescendants().OfType<ComboBox>().First(x => x.ItemCount == t.Nvs.Count + 1);
    cbo.SelectedIndex = 3; W();
    var row = Enumerable.Range(0, v._cm.RowCount).FirstOrDefault(i => v._cm.Get(i, 4) == "09/10/2026");
    v._cm.SetCells(new[] { (row, 9, "17:00") }); W(5);
    v.SaveChiTiet().GetAwaiter().GetResult(); W(10);
    var c9b = cc.Tinh("2026-10").Dong[(cc.NhanVien[2].Id, new DateOnly(2026, 10, 9))];
    Console.WriteLine($"[CC] sửa giờ ra ngày 9: {c9b.Vao}-{c9b.Ra} → chốt {c9b.Chot} (sửa tay {c9b.SuaRa})");
    if (!c9b.SuaRa || c9b.Ra != "17:00" || c9b.Chot <= 0) Bad("sửa giờ ra qua lưới không lưu");
    // 1.159: tăng ca buổi trưa — gõ "x" (cả buổi) vào ô TC trưa ngày 12 → không trừ nghỉ trưa, công tăng đúng bằng nghỉ trưa của bộ phận
    var r12 = Enumerable.Range(0, v._cm.RowCount).FirstOrDefault(i => v._cm.Get(i, 4) == "12/10/2026");
    var c12a = cc.Tinh("2026-10").Dong[(cc.NhanVien[2].Id, new DateOnly(2026, 10, 12))];
    v._cm.SetCells(new[] { (r12, 11, "x") }); W(5);
    v.SaveChiTiet().GetAwaiter().GetResult(); W(10);
    var c12b = cc.Tinh("2026-10").Dong[(cc.NhanVien[2].Id, new DateOnly(2026, 10, 12))];
    var trua = cc.CauHinh.NghiTruaOf(c12b.Nv.Nhom);
    Console.WriteLine($"[CC] tăng ca trưa ngày 12: nghỉ {c12a.Ket.Nghi}→{c12b.Ket.Nghi} phút, công {c12a.Ket.Cong}→{c12b.Ket.Cong} phút (nghỉ trưa {c12b.Nv.Nhom} {trua})");
    if (c12a.Ket.Nghi < trua || c12b.TcTrua is null || c12b.Ket.TcTrua != trua || c12b.Ket.Cong - c12a.Ket.Cong != trua) Bad("tăng ca trưa cả buổi không cộng đúng vào công");
    v._cg.Select(r12, 11); W();
    Snap(main, "cc2-chi-tiet");
    cbo.SelectedIndex = 4; W();   // người thứ 4: công tác 21–22, lễ chung 20
    var r21 = Enumerable.Range(0, v._cm.RowCount).FirstOrDefault(i => v._cm.Get(i, 4) == "21/10/2026");
    v._cg.Select(r21, 0); W(); Snap(main, "cc2b-chi-tiet-le-cong-tac");
    v._tabs.SelectedIndex = 2; W(); Snap(main, "cc3-nhan-vien");
    v._tabs.SelectedIndex = 3; W(); Snap(main, "cc4-cau-hinh");
    // 1.201: tab Quên chấm — liệt kê ngày có giờ vào thiếu giờ ra / ngược lại
    v._tabs.SelectedIndex = 4; W();
    { var qg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).ToList();
      var th = KhoLanh.App.Controls.Icon.TextOf(((TabItem)v._tabs.Items[4]!).Header);
      Console.WriteLine($"[CC] tab Quên chấm: '{th}' · dòng {(qg.Count > 0 ? qg[0].Model.RowCount : -1)}"); }
    Snap(main, "cc5-quen-cham");
    var xl = System.IO.Path.Combine(outDir, "ChamCong_2026-10.xlsx");
    KhoLanh.Core.ChamCong.ChamCongService.Export(cc.Tinh("2026-10"), xl);
    Console.WriteLine("[CC] xuất " + xl);
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (cc) — ĐẠT: " : "Xong (cc) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.130: Nhập liệu gõ vị trí nhanh + phép tính như Excel · Đối chiếu kiểm kê chỉ ra lệch ở vị trí nào. SHOTS_ONLY=v230; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v230")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[V230] SAI: " + m); }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    s.SoDo.Load();
    // ---- (1)(2) Nhập liệu: trang kiểm kê mới, gõ tắt vị trí / để trống vị trí / phép tính
    var kk = KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke");
    var pg = s.Entry.Create("Kiểm kê thử gõ nhanh " + DateTime.Today.ToString("dd-MM-yyyy"), kk);
    main.Navigate("m6"); P(30);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First();
    ev.OpenAt(pg.Id, 0); P(30);
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var m = g.Model; var cSl = Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == "Số lượng"); var cGc = Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == "Ghi chú");
    var ma = s.ViTri.Rows.Select(r => r.Ma).First(x => x.Length > 0);
    m.SetCells(new[] { (0, 0, "TG1.A.01.1.1"), (0, 1, ma), (0, cSl, "10") }); P(5);
    m.SetCells(new[] { (1, 0, "a0112"), (1, 1, ma) }); P(5);
    m.SetCells(new[] { (2, 1, ma) }); P(5);
    m.SetCells(new[] { (2, cSl, "5+5+5") }); P(5);
    m.SetCells(new[] { (1, cSl, "3x12"), (1, cGc, "=2+3") }); P(10);
    Console.WriteLine($"[V230] Nhập liệu: dòng 2 vị trí “{m.Get(1, 0)}” · dòng 3 vị trí “{m.Get(2, 0)}” · SL 5+5+5 → {m.Get(2, cSl)} · 3x12 → {m.Get(1, cSl)} · Ghi chú =2+3 → {m.Get(1, cGc)}");
    if (m.Get(1, 0) != "TG1.A.01.1.2") Bad("gõ tắt a0112 chưa thành TG1.A.01.1.2");
    if (m.Get(2, 0) != "TG1.A.01.1.2") Bad("dòng mới chưa lấy vị trí dòng trên");
    if (m.Get(2, cSl) != "15" || m.Get(1, cSl) != "36" || m.Get(1, cGc) != "5") Bad("phép tính chưa ra kết quả");
    g.Select(2, cSl); P(10);
    Snap(main, "v230-nhap-lieu-go-nhanh");
    // ---- (3) Đối chiếu kiểm kê: 1 mã thiếu ở 1 ô, đúng số đó thừa ở ô trống bên cạnh → nghi để nhầm chỗ
    var pos = s.SoDo.B.Pos.First(p => !p.Z && p.It.Count == 1 && p.It[0].Sl >= 4);
    var empty = s.SoDo.B.Pos.First(p => !p.Z && p.It.Count == 0 && p.Kho == pos.Kho && p.Khu == pos.Khu);
    var it0 = pos.It[0];
    var rows = new List<IReadOnlyList<string>>
    {
        new[] { pos.Code, it0.Ma, "", "", (it0.Sl - 2).ToString(System.Globalization.CultureInfo.InvariantCulture) },
        new[] { empty.Code, it0.Ma, "", "", "2" },
    };
    var kp = s.Entry.Create("Kiểm kê thử lệch vị trí " + DateTime.Today.ToString("dd-MM-yyyy"), kk);
    var cols = kp.Columns; var full = rows.Select(r => (IReadOnlyList<string>)r.Concat(Enumerable.Repeat("", cols.Count - r.Count)).ToArray()).ToList();
    s.Entry.Save(kp, cols, full);
    s.KiemKe.Load(); s.KiemKe.SetChosen(new[] { kp.Id }, false); s.KiemKe.Load();
    main.Navigate("m9"); P(60);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    kv._tabs.SelectedIndex = KiemKeView.TAn; P(20);
    var key = KhoLanh.Core.SoDo.SoDoCore.KeyMa(it0.Ma);
    var ri = kv._aRows.FindIndex(r => KhoLanh.Core.SoDo.SoDoCore.KeyMa(r.Ma) == key);
    if (ri < 0) Bad("không thấy mã ở Đối chiếu An An");
    else { kv._ag.Select(ri, 0); P(20); }
    var det = string.Join("\n", kv._det.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").Where(t => t.Length > 0));
    Console.WriteLine("[V230] chi tiết mã:\n  " + string.Join("\n  ", det.Split('\n').Where(l => l.Contains("vị trí") || l.Contains("nhầm") || l.Contains("TG"))));
    if (!det.Contains("Nghi để nhầm chỗ")) Bad("thiếu dòng nghi để nhầm chỗ");
    if (!det.Contains(pos.Code) || !det.Contains(empty.Code)) Bad("thiếu vị trí lệch");
    Snap(main, "v230-doi-chieu-lech-vi-tri");
    var go = kv._det.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (b.Content as string ?? "").StartsWith(empty.Code));
    if (go is null) Bad("thiếu nút mở vị trí thừa");
    else
    {
        go.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(40);
        var ev2 = main.PageHost.GetVisualDescendants().OfType<EntryView>().FirstOrDefault();
        var g2 = ev2?.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().FirstOrDefault(x => x.IsEffectivelyVisible);
        Console.WriteLine($"[V230] bấm {empty.Code} → Nhập liệu dòng {(g2?.Row ?? -1) + 1}: “{(g2 is null ? "" : g2.Model.Get(g2.Row, 0))}”");
        if (g2 is null || g2.Model.Get(g2.Row, 0) != empty.Code) Bad("bấm vị trí không mở đúng dòng Nhập liệu");
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v230) — ĐẠT: " : "Xong (v230) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.132: Tồn theo vị trí › Tra cứu đã xuất (mã / size / vị trí, tồn hiện tại ở vị trí, mở phiếu). SHOTS_ONLY=v232; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v232")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[V232] SAI: " + m); }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var vt = s.ViTri; vt.Load();
    var idx = Enumerable.Range(0, vt.Rows.Count).Where(i => vt.Rows[i].Sl >= 6).Take(4).ToList();
    var a = vt.CreateSlip(new() { new(idx[0], 3), new(idx[1], 2) }, false, "xuatxa", DateTime.Today, "Phiếu thử A");
    var b = vt.CreateSlip(new() { new(idx[2], vt.Rows[idx[2]].Sl), new(idx[3], 1) }, false, "xuatxa", DateTime.Today, "Phiếu thử B");
    var ma = vt.Rows[idx[0]].Ma;
    main.Navigate("m7"); P(40);
    var v = main.PageHost.GetVisualDescendants().OfType<ViTriView>().First();
    var tabs = v.GetVisualDescendants().OfType<TabControl>().First();
    tabs.SelectedIndex = 5; P(30);
    Console.WriteLine($"[V232] tất cả: {v._xRows.Count} dòng");
    if (v._xRows.Count < 4) Bad("thiếu dòng hàng đã xuất");
    v._xq.Text = ma; P(20);
    Console.WriteLine($"[V232] tìm “{ma}”: {v._xRows.Count} dòng · tồn hiện tại ở vị trí {string.Join(", ", v._xRows.Select(x => x.TonVt))}");
    if (v._xRows.Count == 0 || v._xRows.Any(x => x.Ma != ma && x.MaGoc != ma)) Bad("tìm theo mã sai");
    v._xq.Text = ""; P(10);
    Snap(main, "v232-tra-cuu-da-xuat");
    // bấm đúp dòng của phiếu B → tab Phiếu xuất chọn đúng phiếu B
    var rb = v._xRows.FindIndex(x => x.SlipId == b.Id);
    v._xg!.Select(rb, 0); P(5);
    v._xg.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!)); P(40);
    Console.WriteLine($"[V232] bấm đúp phiếu {b.Id} → tab {tabs.SelectedIndex}");
    if (tabs.SelectedIndex != 1) Bad("bấm đúp không mở tab Phiếu xuất");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v232) — ĐẠT: " : "Xong (v232) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.135: bôi đen + chép chữ như web (chuột thật: kéo 1 dòng, Ctrl+C, kéo qua nhiều dòng, bấm đúp 1 từ, nút vẫn bấm được). SHOTS_ONLY=v233; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v233")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[V233] SAI: " + m); }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    const Avalonia.Input.RawInputModifiers No = Avalonia.Input.RawInputModifiers.None;
    main.Navigate("dongbo"); P(40);
    var mc = (main.PageHost.Content as DongBoView)!.MayChu;
    string T(TextBlock t) => KhoLanh.App.Controls.TextSelect.TextOf(t);
    var tbs = mc.GetVisualDescendants().OfType<TextBlock>().Where(t => KhoLanh.App.Controls.TextSelect.Selectable(t) && T(t).Length >= 20).ToList();
    Console.WriteLine($"[V233] ô chữ bôi đen được trên tab Máy chủ: {tbs.Count} (vd “{(tbs.Count > 0 ? T(tbs[0]) : "")}”)");
    if (tbs.Count < 2) { Bad("không đủ ô chữ để thử"); s.Lan.Dispose(); Environment.Exit(1); return; }
    Avalonia.Point At(TextBlock t, double fx) => t.TranslatePoint(new Avalonia.Point(t.Padding.Left + Math.Max(4, t.TextLayout.Width * fx), t.Padding.Top + 8), main)!.Value;
    void Drag(Avalonia.Point a, Avalonia.Point b)
    {
        main.MouseMove(a, No); main.MouseDown(a, Avalonia.Input.MouseButton.Left, No); P(2);
        main.MouseMove(new Avalonia.Point((a.X + b.X) / 2, (a.Y + b.Y) / 2), Avalonia.Input.RawInputModifiers.LeftMouseButton); P(2);
        main.MouseMove(b, Avalonia.Input.RawInputModifiers.LeftMouseButton); main.MouseUp(b, Avalonia.Input.MouseButton.Left, No); P(5);
    }
    string Sel() => KhoLanh.App.Controls.TextSelect.SelectedText();
    // 1) kéo trong 1 dòng chữ
    var t1 = tbs[0]; var t2 = tbs[1];
    Drag(At(t1, 0.01), At(t1, 0.6));
    Console.WriteLine($"[V233] kéo 1 dòng → “{Sel()}”");
    if (Sel().Length < 5 || !T(t1).Contains(Sel())) Bad("kéo trong 1 dòng không bôi đen đúng chữ");
    Snap(main, "v233-boi-den-1-dong");
    // 2) Ctrl+C → khay chép
    var want = Sel();
    main.KeyPress(Avalonia.Input.Key.C, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.C, "c");
    main.KeyRelease(Avalonia.Input.Key.C, Avalonia.Input.RawInputModifiers.Control, Avalonia.Input.PhysicalKey.C, "c"); P(10);
    string? clip = null;
    try { var task = Avalonia.Input.Platform.ClipboardExtensions.TryGetTextAsync(main.Clipboard!); for (var i = 0; i < 50 && !task.IsCompleted; i++) P(1); clip = task.Result; } catch (Exception e) { Console.WriteLine("[V233] (không đọc được khay chép ở chế độ không màn hình: " + e.GetType().Name + ")"); }
    Console.WriteLine($"[V233] Ctrl+C → khay chép “{clip}”");
    if (clip is not null && clip != want) Bad("Ctrl+C chưa chép đúng phần bôi đen");
    // tab Máy chủ tự vẽ lại theo chu kỳ (ô chữ mới) → lấy lại ô trước mỗi bước
    void Fresh() { var l = mc.GetVisualDescendants().OfType<TextBlock>().Where(t => KhoLanh.App.Controls.TextSelect.Selectable(t) && T(t).Length >= 20).ToList(); t1 = l[0]; t2 = l[1]; }
    // 3) kéo qua 2 dòng
    Fresh();
    Drag(At(t1, 0.3), At(t2, 0.5));
    Console.WriteLine($"[V233] kéo qua 2 dòng → “{Sel().Replace("\n", " ⏎ ")}”");
    if (!Sel().Contains('\n')) Bad("kéo qua 2 dòng chưa chọn được cả 2");
    Snap(main, "v233-boi-den-nhieu-dong");
    // 4) bấm đúp = 1 từ
    Fresh();
    var pw = At(t1, 0.3);
    main.MouseMove(pw, No);
    for (var k = 0; k < 2; k++) { main.MouseDown(pw, Avalonia.Input.MouseButton.Left, No); main.MouseUp(pw, Avalonia.Input.MouseButton.Left, No); }
    P(5);
    Console.WriteLine($"[V233] bấm đúp → “{Sel()}”");
    if (Sel().Length == 0 || Sel().Contains(' ')) Bad("bấm đúp chưa chọn đúng 1 từ");
    // 5) bấm nút vẫn chạy + bỏ vùng chọn
    var more = mc.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "⋯ Thêm");
    var pm = more.TranslatePoint(new Avalonia.Point(more.Bounds.Width / 2, more.Bounds.Height / 2), main)!.Value;
    main.MouseMove(pm, No); main.MouseDown(pm, Avalonia.Input.MouseButton.Left, No); main.MouseUp(pm, Avalonia.Input.MouseButton.Left, No); P(15);
    var open = more.Flyout is { } fl && fl.IsOpen;
    Console.WriteLine($"[V233] bấm nút ⋯ Thêm → menu mở {open} · vùng chọn còn “{Sel()}”");
    if (!open) Bad("bấm nút không còn chạy");
    if (Sel().Length > 0) Bad("bấm chỗ khác chưa bỏ vùng chọn");
    more.Flyout?.Hide(); P(5);
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v233) — ĐẠT: " : "Xong (v233) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.184: bôi đen kéo NGẮN (người dùng: muốn bôi 1 chữ mà phải kéo 3–4 chữ mới được). Chuột thật, ở cỡ chữ 100 % và 130 %:
// nhấn nửa trái ký tự k, thả nửa phải ký tự k (kéo ~nửa ký tự) → đúng ký tự k; kéo trọn 1 từ ngắn → đúng từ; kéo ngược → đúng ký tự. SHOTS_ONLY=v256; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v256")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[V256] SAI: " + m); }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    const Avalonia.Input.RawInputModifiers No = Avalonia.Input.RawInputModifiers.None;
    main.Navigate("dongbo"); P(40);
    string T(TextBlock t) => KhoLanh.App.Controls.TextSelect.TextOf(t);
    string Sel() => KhoLanh.App.Controls.TextSelect.SelectedText();
    foreach (var zoomKeys in new[] { 0, 3 })
    {
        for (var z = 0; z < zoomKeys; z++) { main.MouseWheel(new Avalonia.Point(400, 300), new Avalonia.Vector(0, 1), Avalonia.Input.RawInputModifiers.Alt); P(5); }   // 1.247: phóng to = Alt + con lăn
        P(15);
        var mc = (main.PageHost.Content as DongBoView)!.MayChu;
        TextBlock Find() => ((main.PageHost.Content as DongBoView)!.MayChu).GetVisualDescendants().OfType<TextBlock>().First(t => KhoLanh.App.Controls.TextSelect.Selectable(t) && T(t).Length >= 20 && !T(t).Contains('\n'));
        var t1 = Find();
        var text = T(t1); var tag = zoomKeys == 0 ? "100%" : "130%";
        Console.WriteLine($"[V256/{tag}] ô thử: “{text}”");
        double L(int i) => t1.TextLayout.HitTestTextRange(i, 1).First().X + t1.Padding.Left;
        double R(int i) { var r = t1.TextLayout.HitTestTextRange(i, 1).First(); return r.X + r.Width + t1.Padding.Left; }
        Avalonia.Point At(double x) => t1.TranslatePoint(new Avalonia.Point(x, t1.Padding.Top + 6), main) ?? (t1 = Find()).TranslatePoint(new Avalonia.Point(x, t1.Padding.Top + 6), main)!.Value;
        void Drag(Avalonia.Point a, Avalonia.Point b, int steps)
        {
            main.MouseMove(a, No); main.MouseDown(a, Avalonia.Input.MouseButton.Left, No); P(2);
            for (var i = 1; i <= steps; i++) { main.MouseMove(new Avalonia.Point(a.X + (b.X - a.X) * i / steps, a.Y + (b.Y - a.Y) * i / steps), Avalonia.Input.RawInputModifiers.LeftMouseButton); P(1); }
            main.MouseUp(b, Avalonia.Input.MouseButton.Left, No); P(4);
        }
        foreach (var k in new[] { 1, 4, 8, 12 })
        {
            var w = R(k) - L(k);
            Drag(At(L(k) + w * 0.25), At(L(k) + w * 0.75), 2);
            Console.WriteLine($"[V256/{tag}] kéo nửa ký tự {k} “{text[k]}” → “{Sel()}”");
            if (Sel() != text[k].ToString()) Bad($"{tag}: kéo ~nửa ký tự {k} được “{Sel()}” (cần “{text[k]}”)");
        }
        var w1 = text.IndexOf(' ');
        Drag(At(L(0) + 0.5), At(R(w1 - 1) - 0.5), 4);
        Console.WriteLine($"[V256/{tag}] kéo trọn từ đầu → “{Sel()}” (cần “{text[..w1]}”)");
        if (Sel() != text[..w1]) Bad($"{tag}: kéo trọn 1 từ chưa đúng");
        Drag(At(L(4) + (R(4) - L(4)) * 0.75), At(L(4) + (R(4) - L(4)) * 0.25), 2);
        Console.WriteLine($"[V256/{tag}] kéo ngược 1 ký tự → “{Sel()}”");
        if (Sel().Length != 1) Bad($"{tag}: kéo ngược 1 ký tự chưa được");
        // 1.185: kéo từ giữa dòng sang phải, vượt mép ô → phải bôi tới hết chữ cuối dòng (trước nhảy sang ô cạnh / mất)
        var last = text.Length - 1;
        var tr = t1.TranslatePoint(new Avalonia.Point(t1.Bounds.Width, 0), main)!.Value;
        Drag(At(L(last - 12) + 1), new Avalonia.Point(tr.X + 60, At(0).Y), 5);
        Console.WriteLine($"[V256/{tag}] kéo vượt mép phải → “{Sel()}”");
        if (!text.EndsWith(Sel()) || Sel().Length < 10) Bad($"{tag}: kéo vượt mép phải chưa bôi tới cuối dòng");
        Snap(main, "v256-boi-den-ngan-" + tag.TrimEnd('%'));
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v256) — ĐẠT: " : "Xong (v256) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.187: Báo cáo rã đông › Số liệu nạp › Dòng gốc: thêm mã hàng chỉ bằng Mã + Số lượng, gợi ý từ Tồn kho An An, app tự ánh xạ. SHOTS_ONLY=v257; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "v257")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[V257] SAI: " + m); }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    main.Navigate("m4"); P(40);
    var v = (KhoLanh.App.Views.RaDongView)main.PageHost.Content!;
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.Static;
    T F<T>(string n) => (T)typeof(KhoLanh.App.Views.RaDongView).GetField(n, bf)!.GetValue(v)!;
    Button Find(string text) => v.GetVisualDescendants().OfType<Button>().First(b => (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Contains(text));
    var before = s.RaDong.Bang1.Rows.Count;
    Console.WriteLine($"[V257] dòng gốc trước: {before}");
    Find("Thêm mã hàng").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    P(80);
    var box = F<Border>("_raBox"); var ma = F<AutoCompleteBox>("_raMa"); var sl = F<TextBox>("_raSl");
    if (!box.IsVisible) Bad("khung Thêm mã hàng không mở");
    var stock = (List<KhoLanh.Core.Entry.MaGoiY.Sug>?)typeof(KhoLanh.App.Views.RaDongView).GetField("_stock", bf)!.GetValue(null);
    Console.WriteLine($"[V257] gợi ý từ Tồn kho An An: {stock?.Count ?? 0} mã");
    if (stock is null || stock.Count == 0) { Bad("không có gợi ý từ tồn kho An An"); }
    else
    {
        var g = stock[0];
        if (!KhoLanh.Core.Entry.MaGoiY.Match(g, g.Ma[..Math.Min(8, g.Ma.Length)])) Bad("gõ 1 đoạn mã không khớp gợi ý");
        ma.Text = g.Ma; sl.Text = "7"; P(10);
        Console.WriteLine("[V257] xem trước: " + F<TextBlock>("_raInfo").Text);
        Snap(main, "v257-them-ma-1");
        box.GetVisualDescendants().OfType<Button>().First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(30);
        var after = s.RaDong.Bang1.Rows.Count;
        Console.WriteLine($"[V257] dòng gốc sau: {after} · mã đã thêm {g.Ma} SL 7");
        if (after != before + 1) Bad("chưa thêm được dòng");
        else if (!s.RaDong.Bang1.Rows[^1].ContainsKey("__tay")) Bad("dòng thêm chưa đánh dấu nhập tay");
        if (!string.IsNullOrEmpty(ma.Text) || !string.IsNullOrEmpty(sl.Text)) Bad("ô nhập chưa được xóa sau khi thêm");
        Console.WriteLine("[V257] trạng thái: " + F<TextBlock>("_status").Text);
        Snap(main, "v257-them-ma-2");
        s.RaDong.UndoBang2();
    }
    // sửa kèm: tích 3 dòng → thao tác xóa phải thấy 3 dòng (trước chỉ đọc vùng bôi đen = 1 dòng)
    {
        var rg = F<KhoLanh.App.Controls.SheetGrid>("_rGrid");
        rg.SetChecked(new[] { 0, 2, 4 }, true);
        var pr = (List<int>)typeof(KhoLanh.App.Views.RaDongView).GetMethod("PickedRows", bf)!.Invoke(null, new object[] { rg })!;
        Console.WriteLine($"[V257] tích 3 dòng → thao tác thấy {pr.Count} dòng ({string.Join(",", pr)})");
        if (pr.Count != 3) Bad("tích 3 dòng mà thao tác chỉ thấy " + pr.Count);
        rg.SetChecked(new[] { 0, 2, 4 }, false);
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (v257) — ĐẠT: " : "Xong (v257) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.129: máy chủ chạy ẩn — đóng cửa sổ = ẩn xuống khay, máy chủ vẫn chạy. SHOTS_ONLY=chayan; thoát mã 1 nếu sai.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "chayan")
{
    var ok = true; void Bad(string m) { ok = false; Console.WriteLine("[CHAYAN] SAI: " + m); }
    void P(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    const WindowCloseReason Nut = WindowCloseReason.WindowClosing;
    // quy tắc: chỉ người dùng tự bấm đóng trên máy chủ (đang bật chạy ẩn) mới ẩn
    var cases = new (string Ten, bool Ket, bool Can)[]
    {
        ("bấm ✕ trên máy chủ", KhoLanh.App.ChayAn.ShouldHide(Nut, false, false, true, true, false), true),
        ("Close() trong mã", KhoLanh.App.ChayAn.ShouldHide(Nut, true, false, true, true, false), false),
        ("đăng xuất", KhoLanh.App.ChayAn.ShouldHide(Nut, false, true, true, true, false), false),
        ("máy không phải máy chủ", KhoLanh.App.ChayAn.ShouldHide(Nut, false, false, false, true, false), false),
        ("đã tắt chạy ẩn", KhoLanh.App.ChayAn.ShouldHide(Nut, false, false, true, false, false), false),
        ("Thoát hẳn ở khay", KhoLanh.App.ChayAn.ShouldHide(Nut, false, false, true, true, true), false),
        ("tự cập nhật (tắt app)", KhoLanh.App.ChayAn.ShouldHide(WindowCloseReason.ApplicationShutdown, false, false, true, true, false), false),
        ("tắt Windows", KhoLanh.App.ChayAn.ShouldHide(WindowCloseReason.OSShutdown, false, false, true, true, false), false),
    };
    foreach (var c in cases) { Console.WriteLine($"[CHAYAN] {c.Ten}: {(c.Ket ? "ẩn" : "thoát")}"); if (c.Ket != c.Can) Bad(c.Ten); }
    KhoLanh.App.ChayAn.Install(main);   // công cụ chụp tạo nhiều cửa sổ chính (main, small…) — app thật chỉ 1
    Console.WriteLine($"[CHAYAN] máy chủ = {KhoLanh.App.ChayAn.IsServer} · chạy ẩn bật = {KhoLanh.App.ChayAn.Enabled} · khay = {KhoLanh.App.ChayAn.TrayShown}");
    if (!KhoLanh.App.ChayAn.IsServer) Bad("máy chụp phải là máy chủ");
    if (!KhoLanh.App.ChayAn.Enabled) Bad("chạy ẩn phải bật mặc định");
    if (!KhoLanh.App.ChayAn.TrayShown) Bad("máy chủ phải có biểu tượng ở khay");
    s.Settings.Set("may_chu_chay_an_bao", "1");
    KhoLanh.App.ChayAn.HideToTray(main).GetAwaiter().GetResult(); P();
    Console.WriteLine($"[CHAYAN] sau khi đóng: cửa sổ hiện = {main.IsVisible}, máy chủ còn chạy = {s.Lan.Serving}");
    if (main.IsVisible) Bad("đóng cửa sổ phải ẩn");
    if (!s.Lan.Serving) Bad("ẩn cửa sổ không được tắt máy chủ");
    KhoLanh.App.ChayAn.ShowMain(); P();
    if (!main.IsVisible) Bad("bấm khay phải hiện lại cửa sổ");
    // ⋯ Thêm ở tab Máy chủ có mục bật / tắt
    main.Navigate("dongbo"); P(40);
    var mc = (main.PageHost.Content as DongBoView)?.MayChu;
    var more = mc?.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "⋯ Thêm" && b.Flyout is MenuFlyout);
    var items = ((more?.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().Select(i => i.Header?.ToString() ?? "").ToList()) ?? new();
    Console.WriteLine("[CHAYAN] ⋯ Thêm: " + string.Join(" · ", items));
    if (!items.Any(x => x.StartsWith("Tắt chạy ẩn"))) Bad("⋯ Thêm thiếu mục Tắt chạy ẩn");
    if (more is not null) { more.Flyout!.ShowAt(more); P(10); SnapFlyout(main, more, "chayan-may-chu-them"); more.Flyout.Hide(); P(5); }
    // tắt chạy ẩn → bỏ khay; bật lại → có khay
    s.Settings.Set(KhoLanh.App.ChayAn.Key, "0"); KhoLanh.App.ChayAn.Sync();
    if (KhoLanh.App.ChayAn.TrayShown) Bad("tắt chạy ẩn mà khay còn");
    if (KhoLanh.App.ChayAn.ShouldHide(Nut, false, false, KhoLanh.App.ChayAn.IsServer, KhoLanh.App.ChayAn.Enabled, false)) Bad("tắt chạy ẩn mà vẫn ẩn");
    s.Settings.Set(KhoLanh.App.ChayAn.Key, "1"); KhoLanh.App.ChayAn.Sync();
    if (!KhoLanh.App.ChayAn.TrayShown) Bad("bật lại chạy ẩn mà không có khay");
    {   // 1.209: mở máy cùng Windows (--tu-khoi-dong) → ẩn ĐÚNG 1 lần; bấm khay / mở exe lần 2 → hiện lên và Ở LẠI (trước: Opened bắn lại → tự ẩn)
        var prog = typeof(KhoLanh.App.WindowsStartup).Assembly.GetType("KhoLanh.App.Program")!;
        var prop = prog.GetProperty("Args")!; var old = prop.GetValue(null);
        prop.SetValue(null, new[] { "--tu-khoi-dong" });
        try
        {
            var mw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; mw.Show(); P(30);
            Console.WriteLine($"[CHAYAN] mở cùng Windows: cửa sổ hiện = {mw.IsVisible}");
            if (mw.IsVisible) Bad("mở cùng Windows trên máy chủ phải tự ẩn");
            KhoLanh.App.ChayAn.ShowMain(); P(40);
            if (!mw.IsVisible) Bad("bấm khay xong cửa sổ lại tự ẩn (lỗi 'hiện lên rồi thu lại')");
            KhoLanh.App.ChayAn.HideToTray(mw).GetAwaiter().GetResult(); P(); KhoLanh.App.ChayAn.ShowMain(); P(40);
            if (!mw.IsVisible) Bad("mở lần 2 cũng bị tự ẩn lại");
            mw.Close();
        }
        finally { prop.SetValue(null, old); }
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (chayan) — ĐẠT: " : "Xong (chayan) — CHƯA ĐẠT: ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "he")
{
    // 1.68: "dulieu" = Dữ liệu & sao lưu (tab Đồng bộ: chỉ máy này / Drive dùng chung / LAN · tab Sao lưu: trên máy / Drive cá nhân Gmail)
    foreach (var (k, n) in new[] { ("users", "he-tai-khoan"), ("capnhat", "he-cap-nhat"), ("ketnoi", "he-ket-noi"), ("dongbo", "he-dong-bo"), ("lan", "he-mang-lan"), ("drive", "he-drive"), ("saoluu", "he-sao-luu"), ("dcn", "he-drive-ca-nhan"), ("phone", "he-dien-thoai"), ("audit", "he-nhat-ky"), ("troly", "he-tro-ly") })
    {
        if (k == "troly")
        {
            // Giai đoạn 3: dữ liệu mẫu cho tab Cảnh báo — cấu hình kết nối hỏng (Web App trỏ nhầm, PC_TOKEN sai, Gmail ✖) + lỗi cùng nguyên nhân ở nhiều nơi
            s.Settings.Set("acct_url", "https://script.google.com/macros/s/MAU-TAI-KHOAN/exec"); s.Settings.Set("acct_token", KhoLanh.Core.Services.Secret.Protect("mau"));
            KhoLanh.Core.Services.ConnErrorLog.Note(s.Settings, KhoLanh.Core.Services.ConnErrorLog.Acct, "Đường dẫn ở Cài đặt máy › Tài khoản dùng chung (Google Sheet) đang trỏ tới Web App của APP ĐIỆN THOẠI, không phải Web App tài khoản.", KhoLanh.Core.Services.ConnErrorLog.KindPhoneScript);
            s.Settings.Set(KhoLanh.Core.Services.PhoneWebApp.KeyToken, KhoLanh.Core.Services.Secret.Protect("mau"));
            KhoLanh.Core.Services.ConnErrorLog.Note(s.Settings, KhoLanh.Core.Services.ConnErrorLog.Phone, "Mã truy cập không đúng. → Mã PC_TOKEN ở Đồng bộ điện thoại › Kết nối không khớp mã PC_TOKEN trong Apps Script.", KhoLanh.Core.Services.ConnErrorLog.KindAuth);
            s.Settings.Set("lx_mail_email", "kho.anan@gmail.com"); s.Settings.Set("lx_mail_pass", KhoLanh.Core.Services.Secret.Protect("mau"));
            s.Settings.Set("lx_mail_status", $"✖ {DateTime.Now:HH:mm dd/MM} · Gmail từ chối đăng nhập (mật khẩu ứng dụng sai hoặc đã bị thu hồi).");
            Directory.CreateDirectory(Path.GetDirectoryName(s.TroLy.ErrorLogFile)!);
            const string Root = "Tên người dùng hoặc mã truy cập không đúng, hoặc tài khoản đã bị khóa. Liên hệ người quản lý app PC.";
            string Unobs(string fn) => $"System.AggregateException: A Task's exception(s) were not observed either by Waiting on the Task or accessing its Exception property. ({Root})\n ---> KhoLanh.Core.Services.BusinessException: {Root}\n   at KhoLanh.Core.Services.AccountSyncService.{fn}()\n   --- End of inner exception stack trace ---\n\n";
            File.AppendAllText(s.TroLy.ErrorLogFile,
                $"{DateTime.Now.AddHours(-5):yyyy-MM-dd HH:mm:ss} bản 1.98.0 [Tác vụ nền]\n" + Unobs("CallAsync") +
                $"{DateTime.Now.AddHours(-3):yyyy-MM-dd HH:mm:ss} bản 1.98.0 [Tác vụ nền]\n" + Unobs("PullAsync") +
                $"{DateTime.Now.AddHours(-1):yyyy-MM-dd HH:mm:ss} bản 1.98.0\nKhoLanh.Core.Services.BusinessException: {Root}\n   at KhoLanh.App.Views.UsersView.OnSave()\n\n");
            try { s.TroLy.Scan(false); } catch (Exception e) { Console.WriteLine("[troly] quét lỗi: " + e.Message); }
            var cfg = s.TroLy.Last?.Findings.Where(f => f.Cat == "ket-noi" && f.Sev != "xanh").ToList() ?? new();
            var grp = s.TroLy.Last?.Findings.FirstOrDefault(f => f.Cat == "loi-app" && f.Title.Contains("Tên người dùng"));
            Console.WriteLine($"[troly] cấu hình kết nối: {cfg.Count} cảnh báo ({string.Join(" | ", cfg.Select(f => f.Sev + " " + f.Title + " → " + f.Go))}) · lỗi gộp: {grp?.Detail}");
            var tw = new MainWindow { Width = 1366, Height = 768, WindowState = WindowState.Normal }; tw.Show();
            tw.Navigate(k); for (var i = 0; i < 60; i++) { Thread.Sleep(30); Pump(); } Snap(tw, n + "-1366");
            tw.Close();
        }
        main.Navigate(k); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); } Snap(main, n);
        if (k is "users")
        {
            var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
            tc.SelectedIndex = 1;   // 1.437: một màn hình — tab con «Quyền trên máy tính» của tài khoản đang chọn for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, n + "-2");
        }
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (he): " + outDir); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ui")
{
    foreach (var (k, n) in new[] { ("m6", "ui-nhap-lieu"), ("m7", "ui-vi-tri"), ("m1", "ui-an-an"), ("m2", "ui-gui"), ("m3sk", "ui-nxt") })
    {
        main.Navigate(k); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); } Snap(main, n);
        if (k == "m6") SnapSuggest(main, "ui-nhap-lieu-goi-y");
        if (k == "m7" && main.PageHost.Content is ViTriView vv)
        {
            _ = vv.OpenPickerForTest(); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
            var pw = vv.PickerWindow!; var g = pw.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.Model.ColCount == 12);
            g.Model.SetCells(new[] { (0, 8, "6"), (1, 8, "x"), (2, 8, "10"), (4, 8, "4"), (6, 8, "3") });
            for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); } Snap(pw, "ui-vi-tri-chon");
            pw.Close(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); } Snap(main, "ui-vi-tri-phieu");
        }
        foreach (var sg in main.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>())
        {
            var tb = typeof(KhoLanh.App.Controls.SheetGrid).GetField("_totals", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(sg) as Control;
            var sa = (double?[])typeof(KhoLanh.App.Controls.SheetGrid).GetField("_sumAll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(sg)!;
            Console.WriteLine($"   [{n}] grid h={sg.Bounds.Height:0} cols={sg.Model.ColCount} totals vis={tb!.IsVisible} h={tb.Bounds.Height:0} sums={string.Join(",", sa.Select(x => x?.ToString() ?? "-"))}");
        }
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (ui): " + outDir); return;
}
// 1.72 (luồng 2): SHOTS_ONLY=l2 — B4 số "Cần xử lý" Danh mục trên menu + chuột phải "Thêm vào danh mục"; B1 Sơ đồ kho › kết quả kiểm kê
// (+ mở Nhập liệu đúng dòng); B2 Phiếu xuất nội địa › "Chọn từ tồn" theo size + đặc tính. Thoát mã 1 nếu kiểm tra hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "l2")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    void Fail(string m) { Console.WriteLine("[L2] LỖI: " + m); s.Lan.Dispose(); Environment.Exit(1); }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var sf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
    // ---------- B4: mã lạ ở Nhập liệu → chuột phải "Thêm vào danh mục mã hàng"
    var known = s.ViTri.Rows.Select(r => r.Ma).Where(m => m.Length > 0).Distinct().Take(3).ToList();
    var maLa = "VRHLBTNXXXR00" + "0099" + "IME1";
    var pg = s.Entry.Create("Kiểm kê thử mã lạ " + DateTime.Today.ToString("dd/MM/yyyy"), KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    s.Entry.Save(pg, pg.Columns, known.Select((m, i) => (IReadOnlyList<string>)new[] { $"TG1.A.0{i + 1}.1.1", m, "", "", "10", "", "", "" }).Append(new[] { "TG1.A.04.1.1", maLa, "", "", "5", "", "", "" }).ToList());
    main.RefreshDmBadge(); W(300);
    var badgeN = (Dictionary<string, int>)typeof(MainWindow).GetField("_badgeN", bf)!.GetValue(main)!;
    for (var i = 0; i < 200 && !badgeN.ContainsKey("m3dm"); i++) W(60);
    var n0 = badgeN.GetValueOrDefault("m3dm", -1);
    Console.WriteLine($"[L2] số Cần xử lý Danh mục trên menu: {n0}");
    if (n0 < 0) Fail("chưa tính số Cần xử lý");
    var gb = main.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("navtab") && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Chức năng"));
    gb.Flyout!.ShowAt(gb); W(300);
    SnapFlyout(main, gb, "47-danh-muc-can-xu-ly-tren-menu");
    gb.Flyout.Hide(); W(100);

    main.Navigate("m6"); W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First();
    for (var i = 0; i < 150 && typeof(EntryView).GetField("_lookup", sf)!.GetValue(null) is null; i++) W(60);
    ev.OpenAt(pg.Id, 3); W(500);
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var mc = Enumerable.Range(0, g.Model.ColCount).First(c => g.Model.Columns[c].Header == "Mã hàng");
    g.Select(3, mc); W(200);
    main.Height = 1020; W(300);   // menu chuột phải dài — cửa sổ cao hơn để ảnh không cắt
    var surf = g.GetVisualDescendants().OfType<Control>().First(c => c.ContextMenu is not null);
    var cm = surf.ContextMenu!;
    surf.RaiseEvent(new Avalonia.Input.ContextRequestedEventArgs()); W(300);
    if (!cm.IsOpen) cm.Open(surf); W(300);
    var dmItem = cm.Items.OfType<MenuItem>().FirstOrDefault(x => x.IsVisible && (x.Header as string ?? "").Contains("danh mục mã hàng"));
    var mapItem = cm.Items.OfType<MenuItem>().FirstOrDefault(x => x.IsVisible && (x.Header as string ?? "").Contains("sơ đồ kho"));
    Console.WriteLine($"[L2] chuột phải ô mã lạ: “{dmItem?.Header}” · “{mapItem?.Header}”");
    if (dmItem is null) Fail("không có mục Thêm vào danh mục");
    Snap(main, "47b-nhap-lieu-them-vao-danh-muc");   // ảnh headless có sẵn lớp popup (menu chuột phải)
    cm.Close(); main.Height = 880; W(200);
    var tAdd = (Task)typeof(EntryView).GetMethod("AddToDanhMuc", bf)!.Invoke(ev, null)!;
    for (var i = 0; i < 300 && !tAdd.IsCompleted; i++) W(30);
    W(1500);
    s.DanhMuc.Load(); var inDm = s.DanhMuc.Rows.Any(r => r.Code == maLa);
    Console.WriteLine($"[L2] sau khi thêm: mã có trong danh mục = {inDm}; số Cần xử lý = {badgeN.GetValueOrDefault("m3dm")}");
    if (!inDm) Fail("mã chưa vào danh mục");
    g.Select(3, mc); W(200);
    Snap(main, "47c-nhap-lieu-da-them-danh-muc");

    // ---------- B1: Sơ đồ kho › kết quả kiểm kê
    s.SoDo.Load();
    var kp0 = s.SoDo.KkPages().OrderByDescending(p => p.Rows).First(p => p.Name.StartsWith("Kiểm kê TG1 khu A-B"));
    // trang thử 2 dãy (A 01–02): bỏ 2 vị trí có hàng (→ thiếu), thêm hàng vào 1 ô trống (→ thừa); các dãy khác = chưa đếm
    var kRows = s.Entry.Load(kp0).Where(r => r[0].StartsWith("TG1.A.01.") || r[0].StartsWith("TG1.A.02.")).ToList();
    var drop = kRows.Select(r => r[0]).Distinct().Skip(3).Take(2).ToHashSet();
    var emptyPos = s.SoDo.B.Pos.First(p => p.Kho == "TG1" && p.Khu == "A" && p.D == 2 && p.It.Count == 0).Code;
    var kNew = kRows.Where(r => !drop.Contains(r[0])).Select(r => (IReadOnlyList<string>)r.Take(kp0.Columns.Count).ToArray()).ToList();
    var extra = new string[kp0.Columns.Count]; Array.Fill(extra, ""); extra[0] = emptyPos; extra[1] = kRows[0][1]; extra[4] = "12"; kNew.Add(extra);
    var kkp = s.Entry.Create("Kho 1 A dãy 01-02 kiểm kê " + DateTime.Today.ToString("dd-MM-yyyy"), KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    kkp = s.Entry.Save(kkp, kp0.Columns, kNew);
    var mapRes = s.SoDo.KkMapOf(kkp.Id);
    Console.WriteLine("[L2] kiểm kê trên sơ đồ: " + string.Join(", ", mapRes.N.Select(kv => $"{kv.Key} {kv.Value}")) + $" · {mapRes.Kho} khu {mapRes.Khu} (1 khu: {mapRes.OneKhu})");
    var lechCode = mapRes.St.FirstOrDefault(kv => kv.Value == KhoLanh.Core.KiemKe.KiemKeCore.KkLech).Key ?? mapRes.St.First(kv => kv.Value != "chua").Key;
    main.Show("m8", new SoDoView(kkp.Id, lechCode)); W(2500);
    Snap(main, "25h-so-do-ket-qua-kiem-ke");
    var sd = main.PageHost.GetVisualDescendants().OfType<SoDoView>().First();
    var tOpen = (Task)typeof(SoDoView).GetMethod("KkOpenEntry", bf)!.Invoke(sd, new object[] { s.SoDo.B.ByCode[lechCode] })!;
    for (var i = 0; i < 300 && !tOpen.IsCompleted; i++) W(30);
    W(1200);
    var ev2 = main.PageHost.GetVisualDescendants().OfType<EntryView>().FirstOrDefault();
    var g2 = ev2?.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    Console.WriteLine($"[L2] bấm ô {lechCode} → Nhập liệu dòng {(g2?.Row ?? -1) + 1}: vị trí “{(g2 is null ? "" : g2.Model.Get(g2.Row, 0))}”");
    if (g2 is null || KhoLanh.Core.SoDo.SoDoCore.Parse(g2.Model.Get(g2.Row, 0))?.Code != lechCode) Fail("không mở đúng dòng ở Nhập liệu");
    Snap(main, "25i-so-do-mo-dong-nhap-lieu");

    // ---------- B2: Phiếu xuất nội địa › Chọn từ tồn
    main.Navigate("m13"); W(1200);
    var top = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    top.SelectedIndex = 2; W(500);
    var cg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.CargoView>().First(x => x.IsEffectivelyVisible);
    var lg = cg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    lg.Select(1, 0); lg.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!)); W(800);   // dòng 0 = dòng nhóm tháng (1.82)
    var cur = (KhoLanh.Core.PhieuKho.CargoRec)typeof(KhoLanh.App.Views.CargoView).GetField("_cur", bf)!.GetValue(cg)!;
    cur.DayCap = Enumerable.Range(1, 20).ToDictionary(d => d.ToString(), _ => "63");   // KIỆN / DÃY 20 × 63
    typeof(KhoLanh.App.Views.CargoView).GetMethod("ShowEditor", bf)!.Invoke(cg, null); W(400);
    var task = (Task)typeof(KhoLanh.App.Views.CargoView).GetMethod("PickFromStock", bf)!.Invoke(cg, new object[] { cur, 0 })!;
    W(900);
    var pw = cg.PickerWindow;
    if (pw is null) Fail("không mở được cửa sổ Chọn từ tồn");
    var pg2 = pw!.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    Console.WriteLine($"[L2] Chọn từ tồn: {pg2.Model.RowCount} nhóm size + đặc tính; 3 nhóm đầu: " + string.Join(" | ", Enumerable.Range(0, Math.Min(3, pg2.Model.RowCount)).Select(r => string.Join(" · ", pg2.Model.Row(r).Take(11)))));
    var okRows = Enumerable.Range(0, pg2.Model.RowCount).Where(r => pg2.Model.Get(r, 6).Length > 0).Take(2).ToList();
    pg2.SetChecked(okRows, true); W(200);
    double LeftOf(int r) => double.Parse(pg2.Model.Get(r, 10).Replace(",", ""), System.Globalization.CultureInfo.InvariantCulture);
    var r3 = Enumerable.Range(0, pg2.Model.RowCount).Where(r => !okRows.Contains(r) && pg2.Model.Get(r, 6).Length > 0).OrderBy(LeftOf).First();
    pg2.Model.SetCells(okRows.Select(r => (r, 11, "40")).ToList()); W(100);
    pg2.Model.Set(r3, 11, (LeftOf(r3) + 20).ToString(System.Globalization.CultureInfo.InvariantCulture)); W(300);
    Snap(pw, "31e-phieu-noi-dia-chon-tu-ton");
    var add = pw.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Thêm vào phiếu");
    add.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(300);
    for (var i = 0; i < 300 && !task.IsCompleted; i++) W(30);
    W(800);
    var b0 = cur.Blocks[0];
    Console.WriteLine($"[L2] sau Thêm vào phiếu: mục 1 có {b0.Lines.Count} dòng; dòng cuối: Loại {b0.Lines[^1].Loai}, Sn {b0.Lines[^1].Sn}, KQ tay {b0.Lines[^1].KsTay}, Lô “{b0.Lines[^1].Lo}”, dãy {string.Join(",", b0.Lines[^1].Dai.Select(kv => kv.Key + ":" + kv.Value))}");
    if (b0.Lines.Count < 3) Fail("chưa thêm dòng vào mục");
    var blockGrid = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible && x.Model.ColCount > 40).First();
    W(400);
    Snap(main, "31f-phieu-noi-dia-da-them-tu-ton");
    s.Lan.Dispose(); Console.WriteLine("Xong (l2): " + outDir); return;
}
// 1.73 (luồng 2): SHOTS_ONLY=l3 — N3 cảnh báo file đổi mẫu (An An, Tồn theo vị trí) · K2 báo trùng / lỗi khi nhập kiểm kê. Tự kiểm, sai → thoát mã 1.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "l3")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    void Fail(string m) { Console.WriteLine("[L3] LỖI: " + m); s.Lan.Dispose(); Environment.Exit(1); }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var sf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static;
    Window? Dlg(Func<Task> start, out Task t)
    {
        t = start(); W(700);
        return main.OwnedWindows.LastOrDefault();
    }
    void CloseDlg(Window w, Task t) { w.Close(); for (var i = 0; i < 40 && !t.IsCompleted; i++) W(30); }
    List<string> Texts(Window w) => w.GetVisualDescendants().OfType<TextBlock>().Select(x => x.Text ?? "").ToList();

    // ---------- N3 · Tồn kho An An: nạp file 20/11 (lưu mẫu) → xem trước file 19/11 đổi tên cột, thêm cột, ít dòng hơn
    string AnXlsx(string name, string[] head, int rows)
    {
        var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), name);
        using var wbk = new ClosedXML.Excel.XLWorkbook(); var ws = wbk.AddWorksheet("TonKho");
        for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
        for (var i = 0; i < rows; i++)
            for (var c = 0; c < head.Length; c++)
                ws.Cell(i + 2, c + 1).Value = head[c] switch
                {
                    "Mã hàng" => $"VRHLBTNXECR00{3140 + i}IME1", "Tên hàng" => $"Tôm thẻ mẫu {i}", "Đặc tính" => "IQF", "Size" => "31/40", "Hợp đồng" => "HD-2611", "ĐVT" => "Thùng",
                    "Tồn cuối" => 20 + i * 3, "Tồn cuối (NET)" => (20 + i * 3) * 10, "Tình trạng" => "Thành phẩm", "Ghi chú" => "", _ => (ClosedXML.Excel.XLCellValue)10,
                };
        wbk.SaveAs(fp); return fp;
    }
    var h1 = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Size", "Hợp đồng", "ĐVT", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng" };
    var h2 = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Size", "Hợp đồng", "ĐVT", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng (kg)", "Ghi chú" };
    var pv1 = s.AnAn.Preview(AnXlsx("Ton kho An An 20.11.2026.xlsx", h1, 20));
    s.AnAn.Commit(pv1);
    var mau = KhoLanh.Core.TonKho.MauFile.Doc(s.Lan, KhoLanh.Core.TonKho.AnAnStore.Db);
    Console.WriteLine($"[L3] mẫu An An đã lưu: {mau?.Headers.Count} cột · {mau?.Rows} dòng · ngày {mau?.DataDate}");
    if (mau is null || mau.Headers.Count != h1.Length || mau.Rows != 20) Fail("chưa lưu mẫu file An An sau khi nạp");
    main.Navigate("m1"); W(900);
    var anv = main.PageHost.GetVisualDescendants().OfType<AnAnView>().First();
    var pv2 = s.AnAn.Preview(AnXlsx("Ton kho An An 19.11.2026.xlsx", h2, 13));
    var cb = KhoLanh.Core.TonKho.MauFile.SoSanh(mau, KhoLanh.Core.TonKho.MauFile.Of(pv2), KhoLanh.Core.TonKho.MauFile.BatBuocAnAn, s.AnAn.D.DataDate);
    Console.WriteLine("[L3] An An so mẫu: " + string.Join(" | ", cb.Select(x => $"{x.Muc}:{x.Key}")));
    foreach (var k in new[] { "thieu:trongluong", "them", "ngay-cu", "sodong" }) if (!cb.Any(x => x.Key == k)) Fail("thiếu cảnh báo " + k);
    var dA = Dlg(() => (Task)typeof(AnAnView).GetMethod("ReviewDialog", bf)!.Invoke(anv, new object[] { pv2 })!, out var tA);
    if (dA is null) Fail("không mở hộp xem trước An An");
    var goA = dA!.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("primary"));
    Console.WriteLine($"[L3] hộp xem trước An An: nút “{goA?.Content}” · có khung khác mẫu: {Texts(dA).Any(t => t.Contains("KHÁC MẪU"))}");
    if (goA?.Content as string != "Vẫn nạp" || !Texts(dA).Any(t => t.Contains("KHÁC MẪU"))) Fail("hộp xem trước An An chưa báo khác mẫu / nút chưa đổi Vẫn nạp");
    Snap(dA, "40d-an-an-file-khac-mau");
    CloseDlg(dA, tA);

    // ---------- N3 · Tồn theo vị trí: nạp file (lưu mẫu) → file cùng tên, đổi thứ tự cột + thêm cột, nội dung khác
    string VtXlsx(string[] head, int rows, int shift)
    {
        var dir = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kholanh-l3-" + shift); System.IO.Directory.CreateDirectory(dir);
        var fp = System.IO.Path.Combine(dir, "Ton theo vi tri 21.11.xlsx");
        using var wbk = new ClosedXML.Excel.XLWorkbook(); var ws = wbk.AddWorksheet("ViTri");
        for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
        var src = s.ViTri.Rows.Where(r => r.Vt.Length > 0).Take(rows).ToList();
        for (var i = 0; i < src.Count; i++)
            for (var c = 0; c < head.Length; c++)
                ws.Cell(i + 2, c + 1).Value = head[c] switch
                {
                    "Mã hàng" => src[i].MaGoc, "Tên hàng" => src[i].Ten, "Vị trí" => src[i].Vt, "SL Tồn" => src[i].Sl + shift, "T.Lượng" => src[i].Tl, "Lô (Batch)" => src[i].Lo, _ => "",
                };
        wbk.SaveAs(fp); return fp;
    }
    var vtN = Math.Min(40, s.ViTri.Rows.Count);
    var f1 = s.ViTri.ReadFile(VtXlsx(new[] { "Mã hàng", "Tên hàng", "Lô (Batch)", "Vị trí", "SL Tồn", "T.Lượng" }, vtN, 0));
    f1.Sha = "lan-1"; s.ViTri.Import(f1);
    var f2 = s.ViTri.ReadFile(VtXlsx(new[] { "Vị trí", "Mã hàng", "Tên hàng", "Lô (Batch)", "SL Tồn", "T.Lượng", "Kho" }, vtN, 1)); f2.Sha = "lan-2";
    main.Navigate("m7"); W(900);
    var vv = main.PageHost.GetVisualDescendants().OfType<ViTriView>().First();
    var dV = Dlg(() => (Task<bool>)typeof(ViTriView).GetMethod("ConfirmImport", bf)!.Invoke(vv, new object[] { f2, $"Nạp {f2.Rows.Count:#,0} dòng từ “{f2.FileName}” (sheet {f2.Sheet}) thay cho số liệu hiện tại?" })!, out var tV);
    if (dV is null) Fail("không mở hộp nạp Tồn theo vị trí");
    var tv = Texts(dV!);
    Console.WriteLine($"[L3] hộp nạp vị trí: thứ tự cột = {tv.Any(t => t.Contains("Thứ tự cột"))} · cột mới = {tv.Any(t => t.Contains("Cột mới"))} · cùng tên khác nội dung = {tv.Any(t => t.Contains("nội dung đã khác"))}");
    if (!tv.Any(t => t.Contains("Thứ tự cột")) || !tv.Any(t => t.Contains("Cột mới")) || !tv.Any(t => t.Contains("nội dung đã khác"))) Fail("hộp nạp vị trí thiếu cảnh báo mẫu");
    Snap(dV!, "24d-vi-tri-nap-file-doi-mau");
    CloseDlg(dV!, tV);

    // ---------- K2 · Nhập liệu kiểm kê: trùng / vị trí lạ / mã lạ / số lỗi
    var maCol = s.AnAn.D.Headers.FindIndex(h => h == "Mã hàng");
    var known = s.AnAn.D.Rows.Select(r => r[maCol]).Where(m => m.Length > 0).Distinct().Take(4).ToList();
    var codes = s.SoDo.AllCodes().Where(c => c.StartsWith("TG1.A.01.")).OrderBy(c => c).Take(6).ToList();
    if (known.Count < 4 || codes.Count < 6) Fail($"dữ liệu mẫu thiếu (mã {known.Count}, vị trí {codes.Count})");
    var pg = s.Entry.Create("Kiểm kê thử báo lỗi " + DateTime.Today.ToString("dd/MM/yyyy"), KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    var cot = KhoLanh.Core.KiemKe.KkKiemTra.Cols(pg.Columns.Select(c => c.Header))!;
    string[] Row(string vt, string ma, string sl, string xs = "") { var a = new string[pg.Columns.Count]; Array.Fill(a, ""); a[cot.Vt] = vt; a[cot.Ma] = ma; a[cot.Sl] = sl; if (cot.SlXuat >= 0) a[cot.SlXuat] = xs; return a; }
    var rowsK = new List<IReadOnlyList<string>>
    {
        Row(codes[0], known[0], "12"), Row(codes[1], known[1], "8", "3"), Row(codes[0], known[0], "4"),          // dòng 1 & 3 trùng
        Row("TG1.A.99.1.1", known[2], "6"), Row(codes[2], "VRHLBTNXXXR000099IME1", "5"),                         // vị trí ngoài sơ đồ · mã lạ
        Row(codes[3], known[3], "1O"), Row(codes[4], known[1], "5", "7"), Row(codes[5], known[2], "-2"),           // số lỗi
    };
    pg = s.Entry.Save(pg, pg.Columns, rowsK);
    main.Navigate("m6"); W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First();
    for (var i = 0; i < 150 && (typeof(EntryView).GetField("_lookupKk", sf)!.GetValue(null) is null || typeof(EntryView).GetField("_vtCodes", sf)!.GetValue(null) is null); i++) W(60);
    ev.OpenAt(pg.Id, 0); W(800);
    var kk = (KhoLanh.Core.KiemKe.KkKiemTra.KetQua)typeof(EntryView).GetField("_kk", bf)!.GetValue(ev)!;
    Console.WriteLine($"[L3] kiểm kê: {kk.TomTat()} · đỏ = {kk.CoDo}");
    if (kk.TrungDong != 0 || kk.ViTriLa != 1 || kk.MaLa != 1 || kk.SoLoi != 3) Fail("đếm sai (cần 0 trùng · 1 vị trí lạ · 1 mã lạ · 3 số lỗi)");
    var btn = ev.GetVisualDescendants().OfType<Button>().First(b => b.Name == "KkCheckButton");
    if (!btn.IsVisible || !(KhoLanh.App.Controls.Icon.TextOf(btn.Content) ?? "").Contains("2 dòng trùng")) Fail("dòng tóm tắt dưới lưới chưa hiện");
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    g.Select(1, 0);
    btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(200);
    Console.WriteLine($"[L3] bấm tóm tắt từ dòng 2 → ô dòng {g.Row + 1}, cột {g.Col + 1}");
    if (g.Row != 2) Fail("bấm tóm tắt không nhảy tới ô lỗi kế tiếp (dòng 3)");
    btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(100);
    btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(300);   // → dòng 4 vị trí lạ
    Snap(main, "20e-nhap-lieu-kiem-tra-kiem-ke");
    // gõ sửa → tính lại sau khi ngừng gõ
    g.Model.Set(5, cot.Sl, "10"); W(700);
    kk = (KhoLanh.Core.KiemKe.KkKiemTra.KetQua)typeof(EntryView).GetField("_kk", bf)!.GetValue(ev)!;
    Console.WriteLine($"[L3] sửa “1O” → 10: {kk.TomTat()}");
    if (kk.SoLoi != 2) Fail("không tính lại sau khi sửa ô");
    s.Lan.Dispose(); Console.WriteLine("Xong (l3): " + outDir); return;
}
// Nhập liệu 1.62: SHOTS_ONLY=nl — mẫu Kiểm kê mới (dán mã → tự điền), tô màu ô
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "nl")
{
    void WaitNl(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var codes = s.ViTri.Rows.Select(r => r.Ma).Where(m => m.Length > 0).Distinct().Take(6).ToList();
    var pg = s.Entry.Create("Kiểm kê kho 1 " + DateTime.Today.ToString("dd/MM/yyyy"), KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke"));
    main.Navigate("m6"); WaitNl(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First();
    for (var i = 0; i < 100 && typeof(EntryView).GetField("_lookup", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null) is null; i++) WaitNl(60);
    var combo = ev.GetVisualDescendants().OfType<ComboBox>().First();
    combo.SelectedItem = combo.Items.Cast<object>().First(o => o.ToString() == pg.Name); WaitNl(400);
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var m = g.Model;
    m.Paste(new KhoLanh.Core.Grid.CellRange(0, 1, 0, 1), string.Join("\r\n", codes));          // dán cột Mã hàng → Size / Trọng lượng / Ngày nhập tự điền
    m.Paste(new KhoLanh.Core.Grid.CellRange(0, 0, 0, 0), string.Join("\r\n", codes.Select((_, i) => $"TG1.A.0{i + 1}.1.1")));
    m.Paste(new KhoLanh.Core.Grid.CellRange(0, 4, 0, 4), string.Join("\r\n", codes.Select((_, i) => (12 + i * 7).ToString())));
    g.Select(1, 0); g.Select(2, 5, extend: true);
    var paint = typeof(EntryView).GetMethod("PaintSelection", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    paint.Invoke(ev, new object[] { "y", false });
    g.Select(4, 4); g.Select(4, 5, extend: true); paint.Invoke(ev, new object[] { "r", false });
    g.Select(0, 1); WaitNl(300);
    Snap(main, "20-nhap-lieu");
    Console.WriteLine("   dòng 1: " + string.Join(" | ", m.Row(0)));
    s.Lan.Dispose(); Console.WriteLine("Xong (nl): " + outDir); return;
}
// Tồn theo vị trí — tìm đúng nhãn size + lọc vị trí đang chọn; Sơ đồ kho — Phiếu In 2 tab (1.63): SHOTS_ONLY=vt
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "vt")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    main.Navigate("m7"); W(900);
    var vv = (ViTriView)main.PageHost.Content!;
    _ = vv.OpenPickerForTest(); W(600);
    var pw = vv.PickerWindow!;
    var g = pw.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.Model.ColCount == 12);
    // vị trí có ≥ 2 mã, lấy nhãn size của 1 mã trong đó
    var vtRows = s.ViTri.Rows;
    var multi = vtRows.Where(r => r.Vt.Length > 0 && r.Sl > 0 && s.ViTri.GopLabel(r) is not null).GroupBy(r => r.Vt).First(gr => gr.Select(r => r.Ma).Distinct().Count() >= 2);
    var label = s.ViTri.GopLabel(multi.First())!;
    var q = pw.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText?.StartsWith("Tìm: BTP") == true);
    q.Text = label; W(400);
    var r0 = Enumerable.Range(0, g.Model.RowCount).First(i => g.Model.Row(i)[0] == multi.Key);
    g.Model.SetCells(new[] { (r0, 8, "x") }); W(300); g.Select(r0, 8);
    Console.WriteLine($"   tìm “{label}”: {g.Model.RowCount} dòng, các size: {string.Join(", ", Enumerable.Range(0, g.Model.RowCount).Select(i => g.Model.Row(i)[3]).Distinct())}");
    Snap(pw, "24b1-vi-tri-tim-dung-size");
    var pos = pw.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Lọc vị trí đang chọn");
    pos.IsChecked = true; W(400);
    Snap(pw, "24b2-vi-tri-loc-vi-tri-dang-chon");
    pw.Close(); W(300);
    main.Navigate("m8"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = 4; W(600);
    Snap(main, "25f-so-do-phieu-in");
    var sub = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t != tc && t.Items.Count == 2 && t.IsEffectivelyVisible);
    sub.SelectedIndex = 1; W(600);
    Snap(main, "25g-so-do-phieu-in-vi-tri-trong");
    s.Lan.Dispose(); Console.WriteLine("Xong (vt): " + outDir); return;
}
// 1.199: Tổng quan 3 thẻ + lối tắt mở thẳng tab: SHOTS_ONLY=loitat (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "loitat")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    bool Open(string key, string tab)
    {
        main.OpenTab(key, tab); W(1200);
        var tcs = main.PageHost.GetVisualDescendants().OfType<TabControl>().Where(t => t.IsEffectivelyVisible).ToList();
        var okk = tcs.Any(t => t.SelectedItem is TabItem ti && KhoLanh.App.Controls.Icon.TextOf(ti.Header) == tab);
        Console.WriteLine($"[LOITAT] {key} › {tab}: {(okk ? "ĐẠT" : "HỎNG")}"); return okk;
    }
    main.Navigate("lx"); W(1200);
    Snap(main, "05b-tong-quan-3-the");
    var good = Open("m2", "Đối Soát") & Open("m1", "Báo Cáo") & Open("m13", "List sản xuất");
    // sửa lối tắt: bật chế độ sửa, chụp
    main.Navigate("lx"); W(900);
    var eb = main.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content).Contains("Sửa lối tắt"));
    if (eb is null) { Console.WriteLine("[LOITAT] không thấy nút Sửa lối tắt — HỎNG"); good = false; }
    else
    {
        eb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(500); Snap(main, "05c-tong-quan-sua-loi-tat");
        // 1.202: đổi vị trí — bấm › của lối tắt đầu → "Tồn kho An An" xuống vị trí 2; thứ tự lưu riêng theo tài khoản
        var key = "home_loitat|" + App.Services.Session.Username;
        var nx = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "›");
        nx.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(500);
        var saved = App.Services.Settings.Get(key);
        var okOrder = saved.IndexOf("m2", StringComparison.Ordinal) is var i2 and >= 0 && saved.IndexOf("m1", StringComparison.Ordinal) is var i1 and >= 0 && i2 < i1;
        Console.WriteLine($"[LOITAT] đổi vị trí lưu theo tài khoản {App.Services.Session.Username}: {(okOrder ? "ĐẠT" : "HỎNG")}"); if (!okOrder) good = false;
        Snap(main, "05d-tong-quan-doi-vi-tri");
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (loitat): " + outDir); if (!good) Environment.Exit(1); return;
}
// 1.527: Tồn vị trí › Lập phiếu xuất — «Gộp dòng» 3 mục (không / theo Size / theo Size, tách quy cách): SHOTS_ONLY=gop527 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "gop527")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var f = Path.Combine(Path.GetTempPath(), "gop527.xlsx");
    using (var wb = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wb.AddWorksheet("Sheet1"); var h = KhoLanh.Core.ViTri.ViTriService.TemplateColumns;
        for (var c = 0; c < h.Length; c++) ws.Cell(1, c + 1).Value = h[c];
        var rr = 2;
        foreach (var (m, t, vt, sl, tl) in new[] { ("E1", "Tôm TCT BTP (1.8 kg x 6 gói) - MKS - 26.12.011", "TG1.A.04.6.1", 50, 10.8), ("E1", "Tôm TCT BTP (1.8 kg x 6 gói) - NAU - 26.12.015", "TG1.A.04.6.1", 20, 10.8), ("D1", "Tôm TCT BTP (1.8 kg x 5 gói) - MKS - 26.12.011", "TG1.A.04.6.1", 30, 9.0), ("D1", "Tôm TCT BTP (1.8 kg x 5 gói) - NAU - 26.12.020", "TG1.A.04.6.1", 10, 9.0) })
        { ws.Cell(rr, 1).Value = rr; ws.Cell(rr, 2).Value = "TPC-VRHLBTNXXXR000050IM" + m; ws.Cell(rr, 3).Value = t; ws.Cell(rr, 4).Value = "Thùng"; ws.Cell(rr, 5).Value = "L" + rr; ws.Cell(rr, 6).Value = vt; ws.Cell(rr, 7).Value = sl; ws.Cell(rr, 8).Value = tl; ws.Cell(rr, 9).Value = sl * tl; rr++; }
        wb.SaveAs(f);
    }
    s.ViTri.Load(); s.ViTri.Import(s.ViTri.ReadFile(f));
    main.Width = 1366; main.Height = 726; main.Navigate("m7"); W(900);
    var vv = (ViTriView)main.PageHost.Content!; var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var dr = (Dictionary<int, double>)typeof(ViTriView).GetField("_draft", bf)!.GetValue(vv)!;
    for (var i = 0; i < 4; i++) dr[i] = 5 + i;
    var cb = (ComboBox)typeof(ViTriView).GetField("_gop", bf)!.GetValue(vv)!; var okg = true;
    main.PageHost.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 1; W(500);
    foreach (var (ix, want) in new[] { (1, 1), (0, 4), (2, 2) })
    {
        cb.SelectedIndex = ix; W(300);
        var view = (List<KhoLanh.Core.ViTri.ViTriService.ViewItem>)typeof(ViTriView).GetMethod("DraftView", bf)!.Invoke(vv, null)!;
        var hien = main.PageHost.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text?.Contains($" {want} dòng phiếu") == true);
        Console.WriteLine($"[GOP527] {cb.SelectedItem}: {string.Join(" | ", view.Select(v => v.Ma + " = " + v.X))} · dòng tổng {(hien ? "đúng" : "SAI")}"); okg &= view.Count == want && hien;
    }
    Snap(main, "527a-gop-tach-quy-cach");
    typeof(ViTriView).GetMethod("ImageDraft", bf)!.Invoke(vv, null); W(600);
    var dlg = main.OwnedWindows.LastOrDefault(); if (dlg is not null) Snap(dlg, "527b-anh-phieu"); else okg = false;
    s.Lan.Dispose(); Console.WriteLine("Xong (gop527): " + outDir); if (!okg) Environment.Exit(1); return;
}
// 1.191: Tồn theo vị trí — ô đã xuất hết ở phiếu trước vẫn hiện, KHÓA, SL tồn 0, SL xuất = SL đã xuất: SHOTS_ONLY=vtkhoa (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "vtkhoa")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var vr = s.ViTri.Rows; var i0 = Enumerable.Range(0, vr.Count).First(i => vr[i].Sl >= 1 && vr[i].Vt.Length > 0);
    var key = vr[i0].Ma + "|" + vr[i0].Vt; var qty = vr[i0].Sl;
    s.ViTri.CreateSlip(new List<KhoLanh.Core.ViTri.ViTriService.Pick> { new(i0, qty) }, false, "", DateTime.Today, "");
    main.Navigate("m7"); W(900);
    var vv = (ViTriView)main.PageHost.Content!;
    _ = vv.OpenPickerForTest(); W(600);
    var g = vv.PickerWindow!.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.Model.ColCount == 12);
    var r = Enumerable.Range(0, g.Model.RowCount).FirstOrDefault(i => g.Model.Row(i)[1] == vr[i0].Ma && g.Model.Row(i)[0] == vr[i0].Vt, -1);
    var okv = r >= 0 && g.Model.Get(r, 7) is "0" or "" && g.Model.Get(r, 8) == g.Model.Get(r, 9) && g.Model.Get(r, 8).Length > 0 && g.Model.IsLocked(r, 8);
    Console.WriteLine($"[VTKHOA] ô {key}: hiện={(r >= 0)} · tồn={(r >= 0 ? g.Model.Get(r, 7) : "")} · SL xuất={(r >= 0 ? g.Model.Get(r, 8) : "")} · khóa={(r >= 0 && g.Model.IsLocked(r, 8))} {(okv ? "ĐẠT" : "HỎNG")}");
    // 1.192: dòng đã làm phiếu = khóa mờ: không ô tích, không tính "đã chọn", SL xuất không cộng vào Tổng
    var lockedRow = r >= 0 && g.RowLocked?.Invoke(r) == true && !g.IsChecked(r);
    var sumAll = Enumerable.Range(0, g.Model.RowCount).Where(i => g.RowLocked?.Invoke(i) != true).Sum(i => double.TryParse(g.Model.Get(i, 8), System.Globalization.NumberStyles.Any, System.Globalization.CultureInfo.InvariantCulture, out var d) ? d : 0);
    g.SetChecked(new[] { r }, true); var stillOff = !g.IsChecked(r);
    Console.WriteLine($"[VTKHOA2] khóa mờ={lockedRow} · bấm tích không ăn={stillOff} · tổng SL xuất (trừ dòng khóa)={sumAll}");
    if (!lockedRow || !stillOff) okv = false;
    if (r >= 0) g.Select(r, 8);
    Snap(vv.PickerWindow!, "24c-vi-tri-o-da-xuat-het-khoa");
    s.Lan.Dispose(); Console.WriteLine("Xong (vtkhoa): " + outDir); if (!okv) Environment.Exit(1); return;
}
// 1.89: Phiếu In vị trí — chọn Khu / Dãy ở CẢ 2 tab con phải giữ đúng lựa chọn (trước luôn về Khu A · Dãy 01): SHOTS_ONLY=kkchon (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "kkchon")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var bfk = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    main.Navigate("m8"); W(900);
    var sdk = (SoDoView)main.PageHost.Content!;
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = 4; W(600);
    var cKhu = (ComboBox)typeof(SoDoView).GetField("_kKhu", bfk)!.GetValue(sdk)!;
    var cDay = (KhoLanh.App.Controls.ChonNhieu)typeof(SoDoView).GetField("_kDay", bfk)!.GetValue(sdk)!;
    void ChonDay(params int[] ds) { cDay.MoBang(); W(200); cDay.Tich(ds.Length == 0 ? cDay.Items.ToArray() : ds); cDay.Bang!.Hide(); W(400); }
    var sub = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t != tc && t.Items.Count == 3 && t.IsEffectivelyVisible);
    (string Khu, int D) Cur() { var k = typeof(SoDoView).GetField("_k", bfk)!.GetValue(sdk); return k is null ? ("", -1) : ((string)k.GetType().GetField("Khu")!.GetValue(k)!, (int)k.GetType().GetProperty("D")!.GetValue(k)!); }
    var ok = true;
    foreach (var tab in new[] { 0, 1 })
    {
        sub.SelectedIndex = tab; W(500);
        cKhu.SelectedIndex = 1; W(400);
        var khu = (cKhu.SelectedItem as string ?? "").Replace("Khu ", "");
        ChonDay(3);
        var day = cDay.Text.Replace(" ▾", "");
        var cur = Cur();
        var pass = cur.Khu == khu && cur.D == 3 && cKhu.SelectedIndex == 1 && cDay.Chon.SequenceEqual(new[] { 3 }) && day == "Dãy 03";
        Console.WriteLine($"[KKCHON] tab {tab}: chọn Khu {khu} · {day} → phiếu Khu {cur.Khu} · Dãy {cur.D:00} · ô {cKhu.SelectedItem} / {cDay.Text} {(pass ? "ĐẠT" : "HỎNG")}");
        ok &= pass;
        ChonDay();
        var all = Cur(); var pAll = all.Khu == khu && all.D == 0 && cDay.Chon.Count == 0;
        Console.WriteLine($"[KKCHON] tab {tab}: Tất cả dãy → Khu {all.Khu} · D={all.D} {(pAll ? "ĐẠT" : "HỎNG")}");
        ok &= pAll;
        ChonDay(2);
        Snap(main, tab == 0 ? "25j-phieu-in-chon-khu-day" : "25k-phieu-in-trong-chon-khu-day");
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (kkchon): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.380: Nhập kiểm kê › popup «Chọn vị trí trên sơ đồ (F4)» (F4) — điền dòng đang chọn + chọn nhiều thêm dòng; Sơ đồ kho bỏ nút «Chuyển sang Nhập liệu».
// SHOTS_ONLY=sodo380 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "sodo380")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var bfk = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Press(Button b) => typeof(Button).GetMethod("OnClick", bfk)!.Invoke(b, null);
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[SODO380] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    main.Navigate("m8"); W(900);
    var tcs = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tcs.SelectedIndex = 4; W(600);
    Check(!main.PageHost.GetVisualDescendants().OfType<Button>().Any(b => b.Content as string is "Chuyển sang Nhập liệu" or "Rà soát chênh lệch"), "Sơ đồ kho › Phiếu In vị trí không còn nút «Chuyển sang Nhập liệu» / «Rà soát chênh lệch» (1.381)");
    main.Navigate("m9"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = KiemKeView.TNhap; W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
    var btn = ev.FindControl<Button>("SoDoButton")!;
    Check(btn.IsVisible, "nút «Chọn vị trí trên sơ đồ (F4)» hiện ở Nhập kiểm kê");
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var vt = KhoLanh.Core.Entry.EntryRules.VtCol(g.Model.Columns);
    g.Select(0, Math.Max(0, vt));
    var n0 = main.OwnedWindows.Count;
    Press(btn); W(1500);
    var dlg = main.OwnedWindows.Count > n0 ? main.OwnedWindows.Last() : null;
    Check(dlg is not null, "bấm nút → popup sơ đồ hiện");
    if (dlg is not null)
    {
        W(400);
        Snap(dlg, "26q-kiem-ke-popup-so-do");
        var cells = dlg.GetVisualDescendants().OfType<Button>().Where(b => (ToolTip.GetTip(b) as string ?? "").StartsWith("TG", StringComparison.Ordinal)).ToList();
        Check(cells.Count > 0, $"popup có {cells.Count} ô vị trí");
        var full = cells.FirstOrDefault(b => !(ToolTip.GetTip(b) as string ?? "").Contains("Trống theo sổ")) ?? cells.First();
        var code = (ToolTip.GetTip(full) as string ?? "").Split('\n')[0];
        Press(full); W(500);
        Check(g.Model.Get(0, vt) == code, $"bấm ô {code} → dòng 1 cột Vị trí = «{g.Model.Get(0, vt)}»");
        var ma = KhoLanh.Core.Entry.EntryRules.VtCol(g.Model.Columns) >= 0 ? g.Model.Columns.FindIndex(c => c.Header == "Mã hàng") : -1;
        Check(ma >= 0 && g.Model.Get(0, ma).Length > 0, $"kèm hàng theo sổ → Mã hàng «{(ma >= 0 ? g.Model.Get(0, ma) : "")}»");
        Check(g.Row > 0, $"con trỏ xuống dòng {g.Row + 1}");
        {   // 1.383: chữ «lô» của tồn vị trí bỏ hẳn (không vào Lô / Đặc tính / Ghi chú); Đặc tính = đặc tính theo tên hàng ở tồn vị trí
            int cLo = g.Model.Columns.FindIndex(c => c.Header == "Lô"), cDt = g.Model.Columns.FindIndex(c => c.Header == "Đặc tính"), cGc = g.Model.Columns.FindIndex(c => c.Header == "Ghi chú");
            var it = s.SoDo.B.ByCode.GetValueOrDefault(code)?.It.FirstOrDefault();
            var dtWant = KhoLanh.Core.SoDo.SoDoChon.DacTinh(it?.Ten);
            string At(int c) => c >= 0 ? g.Model.Get(0, c) : "";
            Check(At(cLo).Length == 0 && At(cGc).Length == 0 && (it is null || it.Lo.Length == 0 || !At(cDt).Contains(it.Lo)) && (dtWant.Length == 0 || At(cDt) == dtWant),
                $"lô sổ «{it?.Lo}» bỏ hẳn; Lô «{At(cLo)}» · Ghi chú «{At(cGc)}» trống; Đặc tính «{At(cDt)}» = đặc tính tồn vị trí «{dtWant}»");
        }
        Press(full); W(300);   // bấm lại ô đã có → cảnh báo, chưa điền
        var dupRows = Enumerable.Range(0, g.Model.RowCount).Count(r => g.Model.Get(r, vt) == code);
        Check(dupRows >= 1 && dlg.GetVisualDescendants().OfType<TextBlock>().Any(t => (t.Text ?? "").Contains("đã có ở dòng")), "bấm ô đã có trên trang → cảnh báo trùng");
        Snap(dlg, "26r-kiem-ke-popup-canh-bao-trung");
        var many = dlg.GetVisualDescendants().OfType<RadioButton>().First(r => (r.Content as string ?? "").StartsWith("Chọn nhiều"));
        many.IsChecked = true; W(300);
        var before = g.Model.UsedRows();
        Press(dlg.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Chọn cả dãy")); W(300);
        Snap(dlg, "26s-kiem-ke-popup-chon-ca-day");
        Press(dlg.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string ?? "").StartsWith("Thêm "))); W(500);
        var after = g.Model.UsedRows();
        var codes = Enumerable.Range(0, g.Model.RowCount).Select(r => g.Model.Get(r, vt)).Where(x => x.Length > 0).ToList();
        Check(after > before, $"Chọn cả dãy → thêm {after - before} dòng (từ {before} lên {after})");
        Check(codes.Count(x => x == code) == dupRows, $"vị trí đã có ({code}) không bị thêm lần nữa");
        dlg.Close(); W(400);
        Snap(main, "26t-kiem-ke-sau-khi-lay-vi-tri");
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (sodo380): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.537: SHOTS_ONLY=menu537 — menu chính ngang / dọc gọn / dọc rộng: đổi kiểu ngay, đủ module, sáng đúng nút, số việc, bố cục riêng, cửa sổ hẹp, «⋯ Thêm», lưu theo tài khoản, hộp Giao diện. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "menu537")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.MainWindow); var ok = true; var me = s.Session.Username;
    void Chk(bool c, string msg) { Console.WriteLine((c ? "[menu537] đạt: " : "[menu537] HỎNG: ") + msg); if (!c) ok = false; }
    void Kieu(string k) { KhoLanh.App.AppTheme.SetNavMode(k); T.GetMethod("DoiKieuMenu", bf)!.Invoke(main, null); P(12); }
    Dictionary<string, Button> Btns() => (Dictionary<string, Button>)T.GetField("_buttons", bf)!.GetValue(main)!;
    HashSet<string> Keys() => ((System.Collections.IEnumerable)T.GetField("_navEntries", bf)!.GetValue(main)!).Cast<object>().SelectMany(e => (string[])e.GetType().GetProperty("Keys")!.GetValue(e)!).ToHashSet();
    List<Button> Sang() => main.NavPanel.GetVisualDescendants().OfType<Button>().Where(b => b.Classes.Contains("active") && b.IsEffectivelyVisible).ToList();
    Button Dau(string ten) => main.NavPanel.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && !b.Classes.Contains("navcon") && b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == ten));
    bool TrongKhung() => main.NavRight.Children.OfType<Button>().Where(b => b.IsVisible).All(b => b.TranslatePoint(default, main) is { } p && p.Y >= 0 && p.Y + b.Bounds.Height <= main.Bounds.Height + 1 && p.X + b.Bounds.Width <= (main.KieuNav == "ngang" ? main.Bounds.Width : main.NavBar.Bounds.Width) + 1);
    main.Width = 1366; main.Height = 768; main.Navigate("lx"); P(30); main.Navigate("m9"); P(50);
    main.SetBadge("m3dm", 7); main.SetBadge("m9", 120);
    var page = main.PageHost.Content; var all = Keys();
    Chk(main.KieuNav == "ngang" && main.NavBar.Bounds.Height == 36, "mặc định vẫn nằm ngang, cao 36");
    Snap(main, "537a-ngang");
    Kieu("gon");
    Chk(main.NavBar.Bounds.Width == 64 && main.NavBar.Bounds.Height > 760, $"dọc gọn: rộng {main.NavBar.Bounds.Width:0}, suốt chiều cao");
    Chk(Keys().SetEquals(all), "dọc gọn: đủ module"); Chk(ReferenceEquals(page, main.PageHost.Content), "đổi kiểu không dựng lại trang đang mở");
    Chk(Sang().Count == 1 && ReferenceEquals(Sang()[0], Dau("Chức năng")), "dọc gọn: sáng đúng cụm Chức năng"); Chk(TrongKhung(), "dọc gọn: nút dưới cùng nằm trọn trong khung");
    Chk(main.PageArea.TranslatePoint(default, main)!.Value.X == 64, "trang bắt đầu ngay sau menu");
    Snap(main, "537b-doc-gon");
    var tk = Dau("Tồn kho"); tk.Flyout!.ShowAt(tk); P(8);
    Chk(tk.Flyout is MenuFlyout { Placement: PlacementMode.RightEdgeAlignedTop, Items.Count: 8 }, "dọc gọn: cụm Tồn kho bung sang phải, 8 module"); Snap(main, "537c-doc-gon-ton-kho"); tk.Flyout.Hide(); P(4);
    main.Height = 480; P(12);
    Chk(main.NavPanel.Bounds.Height <= main.NavScroll.Bounds.Height + 1 && TrongKhung(), $"cửa sổ thấp 480: menu {main.NavPanel.Bounds.Height:0}/{main.NavScroll.Bounds.Height:0}, không tràn");
    Chk(Btns().Values.Any(b => b.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Thêm")), "cửa sổ thấp: có «Thêm»"); Snap(main, "537d-doc-gon-thap"); main.Height = 768; P(12);
    Kieu("rong");
    Chk(main.NavBar.Bounds.Width == 208 && Keys().SetEquals(all), "dọc rộng: 208, đủ module"); Chk(TrongKhung(), "dọc rộng: nút dưới cùng nằm trọn trong khung");
    Chk(Sang().Count == 1 && ReferenceEquals(Sang()[0], Btns()["m9"]), "dọc rộng: mở cụm Chức năng, sáng dòng Kiểm kê"); Snap(main, "537e-doc-rong");
    void Bam(Button b) { b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); P(6); }
    Bam(Dau("Tồn kho"));
    Chk(Btns()["m7"].IsEffectivelyVisible && !Btns()["m9"].IsEffectivelyVisible && Sang().Count == 1 && ReferenceEquals(Sang()[0], Dau("Chức năng")), "bấm Tồn kho: cụm khác gập lại, Chức năng sáng vì đang ở Kiểm kê"); Snap(main, "537f-doc-rong-ton-kho");
    Bam(Dau("Tồn kho")); Chk(!Btns()["m7"].IsEffectivelyVisible, "bấm lần nữa: gập");
    Bam(Dau("Tồn kho")); Bam(Btns()["m7"]); P(40);
    Chk(main.PageHost.Content is ViTriView && ReferenceEquals(Sang().Single(), Btns()["m7"]), "bấm Tồn vị trí trong menu: mở đúng, sáng đúng");
    main.Width = 900; P(20); Chk(main.KieuNav == "gon", "cửa sổ 900: tự thu về dọc gọn"); main.Width = 1366; P(20); Chk(main.KieuNav == "rong", "nới lại 1366: về dọc rộng");
    // bố cục riêng + tên tự đặt
    s.BoCuc.SetOwn(me, KhoLanh.Core.Services.BoCuc.KMenu2, "{\"v\":2,\"t\":[{\"k\":\"m\",\"i\":\"lx\"},{\"k\":\"m\",\"i\":\"m9\"},{\"k\":\"g\",\"i\":\"TỒN KHO\",\"n\":\"Kho của tôi\",\"m\":[\"m8\",\"m1\",\"m2\"]}],\"l\":{\"m9\":\"Kiểm đếm\"}}");
    foreach (var k in new[] { "ngang", "gon", "rong" }) { Kieu(k); T.GetMethod("BuildNav", bf)!.Invoke(main, null); P(8); Chk(Dau("Kho của tôi") is not null && Dau("Kiểm đếm") is not null && Keys().SetEquals(all), k + ": theo đúng «Sắp xếp menu…» của tài khoản"); }
    s.BoCuc.ResetOwn(me); T.GetMethod("BuildNav", bf)!.Invoke(main, null); P(8);
    // lưu theo tài khoản
    KhoLanh.App.AppTheme.SaveFor(me); KhoLanh.App.AppTheme.SetNavMode("ngang"); KhoLanh.App.AppTheme.LoadFor(me); Chk(KhoLanh.App.AppTheme.NavMode == "rong", "lưu và nạp lại theo tài khoản");
    KhoLanh.App.AppTheme.LoadFor("nguoi-khac"); Chk(KhoLanh.App.AppTheme.NavMode == "ngang", "tài khoản khác vẫn ngang"); KhoLanh.App.AppTheme.LoadFor(me);
    // màn hình kho (chữ lớn), nền tối
    foreach (var k in new[] { "gon", "rong" })
    {
        Kieu(k); T.GetMethod("SetKhoMode", bf)!.Invoke(main, new object[] { true, false }); P(20);
        var z = KhoLanh.App.AppTheme.Scale; var duoi = main.NavRight.TranslatePoint(new Point(0, main.NavRight.Bounds.Height), main)!.Value.Y;
        Chk(duoi <= main.Bounds.Height + 1 && main.NavScroll.Bounds.Height > 100, $"{k} + Màn hình kho ×{z}: {main.KieuNav}, không tràn"); Snap(main, "537g-man-hinh-kho-" + k);
        T.GetMethod("SetKhoMode", bf)!.Invoke(main, new object[] { false, false }); P(10);
    }
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Dark, 1); KhoLanh.App.AppTheme.SetNavMode("gon"); T.GetMethod("DoiKieuMenu", bf)!.Invoke(main, null); P(12); Snap(main, "537h-doc-gon-toi");
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Light, 1); Kieu("ngang");
    Chk(main.NavBar.Bounds.Height == 36 && Sang().Count == 1 && TrongKhung() && main.NavPanel.Bounds.Width <= main.NavScroll.Bounds.Width + 1, $"về lại ngang: như cũ (cao {main.NavBar.Bounds.Height:0}, sáng {Sang().Count}, trong khung {TrongKhung()}, nút {main.NavPanel.Bounds.Width:0}/{main.NavScroll.Bounds.Width:0})"); Snap(main, "537i-ngang-lai");
    // hộp Giao diện & cỡ chữ: chọn xem trước ngay, Đóng thì trả lại
    main.OpenThemeForTest(); P(12); var tw = main.ThemeWindow!;
    var cb = tw.GetVisualDescendants().OfType<ComboBox>().First(c => c.ItemCount == 3 && c.Items[0]!.ToString()!.StartsWith("Nằm ngang"));
    cb.SelectedIndex = 1; P(10); Chk(main.KieuNav == "gon", "chọn trong hộp: đổi ngay"); Snap(tw, "537j-hop-giao-dien");
    tw.Close(); P(15); Chk(main.KieuNav == "ngang", "đóng không lưu: về kiểu cũ");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (menu537) — ĐẠT: " : "Xong (menu537) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.400: SHOTS_ONLY=menu400 — bỏ «Mẫu bố cục theo vai»; Gia công nằm trong cụm Tồn kho; bố cục riêng cũ (v2) có Gia công là nút riêng → tự về Tồn kho. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "menu400")
{
    void P(int n = 10) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var T = typeof(KhoLanh.App.MainWindow); var ok = true; var bc = s.BoCuc; var me = s.Session.Username;
    void Chk(bool c, string msg) { Console.WriteLine((c ? "[menu400] đạt: " : "[menu400] HỎNG: ") + msg); if (!c) ok = false; }
    void Rebuild() { T.GetMethod("BuildNav", bf)!.Invoke(main, null); P(6); }
    List<string[]> Entries() => ((System.Collections.IEnumerable)T.GetField("_navEntries", bf)!.GetValue(main)!).Cast<object>()
        .Select(e => (string[])e.GetType().GetProperty("Keys")!.GetValue(e)!).ToList();
    bool InTonKho() => Entries().Any(k => k.Contains("m25gc") && k.Contains("m1")) && !Entries().Any(k => k.Length == 1 && k[0] == "m25gc");
    main.Navigate("lx"); P(30); bc.ResetOwn(me); Rebuild();
    Chk(InTonKho(), "mặc định: Gia công trong cụm Tồn kho, không còn nút riêng");
    var acc = main.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Name == "UserButton");
    var accItems = (acc?.Flyout as MenuFlyout)?.Items.OfType<MenuItem>().Select(m => m.Header?.ToString() ?? "").ToList() ?? new();
    Chk(accItems.Contains("Sắp xếp menu…") && !accItems.Any(h => h.Contains("Mẫu bố cục")), "menu tài khoản: còn «Sắp xếp menu…», không còn «Mẫu bố cục theo vai…»");
    // bố cục riêng lưu ở 1.395–1.398: Gia công là nút riêng, Tồn kho đã đổi tên + xếp lại
    var cu = "{\"v\":2,\"t\":[{\"k\":\"m\",\"i\":\"lx\"},{\"k\":\"m\",\"i\":\"m25gc\"},{\"k\":\"m\",\"i\":\"m13\"},{\"k\":\"g\",\"i\":\"TỒN KHO\",\"n\":\"Kho của tôi\",\"m\":[\"m8\",\"m1\",\"m2\"]}],\"l\":{}}";
    bc.SetOwn(me, KhoLanh.Core.Services.BoCuc.KMenu2, cu); Rebuild();
    Chk(InTonKho(), "bố cục cũ có Gia công ở nút riêng → tự vào cụm Tồn kho, không lỗi");
    var tk = Entries().First(k => k.Contains("m25gc"));
    Chk(tk.Take(3).SequenceEqual(new[] { "m8", "m1", "m2" }), "thứ tự đã xếp trong cụm giữ nguyên: " + string.Join(",", tk));
    main.Navigate("m25gc"); P(40);
    Chk(main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.GiaCongView>().Any(), "mở được Gia công từ cụm Tồn kho");
    main.Navigate("lx"); P(20);
    var head = main.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("navtab") && b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content).Contains("Kho của tôi"));
    Chk(head is not null, "cụm đổi tên «Kho của tôi» vẫn giữ");
    bc.ResetOwn(me); Rebuild();
    var head2 = main.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.Classes.Contains("navtab") && b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content).Trim().StartsWith("Tồn kho", StringComparison.OrdinalIgnoreCase));
    if (head2 is not null) { head2.Flyout!.ShowAt(head2); P(10); SnapFlyout(main, head2, "400-gia-cong-trong-ton-kho"); head2.Flyout.Hide(); }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (menu400) — ĐẠT: " : "Xong (menu400) — HỎNG: ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.406: Điều kiện lọc (tab riêng) + quy tắc phân bổ tự lập ở Tồn kho An An / Tồn kho gửi: SHOTS_ONLY=dkpl406 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dkpl406")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[DKPL406] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var an = s.AnAn;
    {   // file mẫu đủ cột phân loại: mỗi bảng mặc định vài dòng + 3 dòng khách HÀN QUỐC (mặc định rơi vào Thành Phẩm Tạm / HLSO)
        var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Ton kho An An 10.12.2026.xlsx");
        var head = new[] { "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Tồn cuối (NET)", "Trọng lượng", "Tình trạng", "Khách hàng", "Mạ băng", "Size" };
        var rows = new (string Ma, string Ten, string Tt, string Kh, string Mb, string Size)[]
        {
            ("VRHLBTNXECR003140IME1", "Tôm thẻ PD IQF 31/40", "Thành phẩm", "", "", "31/40"), ("VRHLBTNXECR003141IME1", "Tôm thẻ PD IQF 26/30", "Thành phẩm", "", "", "26/30"),
            ("VRHLBTNXECR003142IME1", "Tôm thẻ BTP 50", "Tạm", "", "", "50"), ("VRHLBTNXECR003143IME1", "Tôm thẻ BTP 35", "Tạm", "", "", "35"),
            ("VRHOBTNXECR003144IME1", "Tôm nguyên liệu 105", "Tạm", "", "", "105"), ("VRBRBTNXECR003145IME1", "Tôm BM 41/50", "Tạm", "", "", "41/50"),
            ("VRHLBTNXECR003146IME1", "Tôm gia công BTP 40", "Tạm", "TÂN PHONG PHÚ", "", "40"), ("VXXXBTNXECR003147IME1", "Tôm Ecuador 41/50", "Tạm", "ECUADOR", "", "41/50"),
            ("VRHLBTNXECR003148IME1", "Tôm giám sát 31/40", "Tạm", "", "Tôm giám sát", "31/40"),
            ("VXXXBTNXKOR003149IME1", "Tôm Hàn Quốc 21/25", "Tạm", "HÀN QUỐC", "", "21/25"), ("VXXXBTNXKOR003150IME1", "Tôm Hàn Quốc 26/30", "Tạm", "HÀN QUỐC", "", "26/30"),
            ("VRHLBTNXKOR003151IME1", "Tôm Hàn Quốc BTP 60", "Tạm", "KOREA", "", "60"), ("MAURHL0001", "Mã mẫu thử", "Tạm", "", "", "70"),
        };
        using (var wbk = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wbk.AddWorksheet("TonKho");
            for (var c = 0; c < head.Length; c++) ws.Cell(1, c + 1).Value = head[c];
            for (var i = 0; i < rows.Length; i++)
            {
                var x = rows[i];
                object?[] v = { x.Ma, x.Ten, "IQF", "HD-2612", "Thùng", 20 + i * 3, (20 + i * 3) * 10, 10, x.Tt, x.Kh, x.Mb, x.Size };
                for (var c = 0; c < v.Length; c++) ws.Cell(i + 2, c + 1).Value = v[c] switch { int n => n, string t => t, _ => "" };
            }
            wbk.SaveAs(fp);
        }
        an.Commit(an.Preview(fp));
    }
    an.Load(); var D = an.D;
    Check(D.HasData, $"Tồn kho An An có dữ liệu ({D.Rows.Count} dòng)");
    var before = D.BaseRows("tomnk").Count;
    var kc = D.Col("Khách hàng");
    var src = Enumerable.Range(0, D.Rows.Count).Where(i => D.Cell(i, kc) is "HÀN QUỐC" or "KOREA").ToList();
    an.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Tôm Hàn Quốc vào Nhập Khẩu", Target = "tomnk", Conds = { new() { ColLabel = "Khách hàng", Op = "in", Value = "HÀN QUỐC; KOREA" }, new() { ColLabel = "Tình trạng", Op = "contains", Value = "Tạm" } } });
    an.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Hàng mẫu Ấn Độ vào Nhập Khẩu", Target = "tomnk", On = false, Conds = { new() { ColLabel = "Tên hàng", Op = "contains", Value = "ẤN ĐỘ" } } });
    an.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Bỏ mã mẫu thử", Kind = "out", Target = "hlso", Conds = { new() { ColLabel = "Mã hàng", Op = "startswith", Value = "MAU" } } });
    an.Load(); D = an.D;
    Check(D.Rules.Count == 3, "lưu + đọc lại 3 quy tắc (sheet QuyTacPhanBo)");
    Check(src.All(i => D.BaseRows("tomnk").Contains(i)) && D.BaseRows("tomnk").Count >= before + src.Count, $"Tôm Nhập Khẩu {before} → {D.BaseRows("tomnk").Count} dòng, các dòng khớp đã vào");
    Check(src.Count == 3 && src.All(i => !D.BaseRows("tptam").Contains(i) && !D.BaseRows("hlso").Contains(i)), "dòng khớp rời bảng mặc định");
    var mau = Enumerable.Range(0, D.Rows.Count).First(i => D.Cell(i, D.Col("Mã hàng")).StartsWith("MAU"));
    Check(!D.BaseRows("hlso").Contains(mau) && D.BaseRows("tptam").Contains(mau), "Loại khỏi nhóm: mã mẫu rời HLSO về Thành Phẩm Tạm");
    main.Navigate("audit"); main.Navigate("m1"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    Check((tc.Items[6] as TabItem)?.Header?.ToString() == "Điều kiện lọc", "tab cuối (thứ 7) = Điều kiện lọc");
    tc.SelectedIndex = 6; W(400);
    var dk = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
    dk.Select("tomnk"); W(900);
    var texts = dk.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
    Console.WriteLine("[DKPL406] chữ: " + string.Join(" | ", texts.Where(t => t.Contains("khớp") || t.Contains("·"))));
    Check(texts.Any(t => t.Contains("Tôm Hàn Quốc vào Nhập Khẩu")) && texts.Any(t => t.Contains("Đang tắt")), "thẻ quy tắc (bật + tắt) hiện");
    var fg = dk.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    Check(fg.Model.RowCount >= 3 && fg.Model.Get(0, 0).Contains("Mặc định") && Enumerable.Range(0, fg.Model.RowCount).Any(r => fg.Model.Get(r, 0) == "Quy tắc"), $"bảng bước lọc: {fg.Model.RowCount} bước, có Mặc định (khóa) + Quy tắc");
    Snap(main, "406a-an-an-dieu-kien-loc");
    {   // 1.407: ví dụ XAI / XTC — quy tắc cụ thể hơn tự đặt lên trên; bị che thì báo + nút «Đưa lên trên»
        an.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Hàn Quốc size 21/25 vào Gia Công", Target = "tomgc", Conds = { new() { ColLabel = "Khách hàng", Op = "eq", Value = "HÀN QUỐC" }, new() { ColLabel = "Size", Op = "eq", Value = "21/25" }, new() { ColLabel = "Mã hàng", Op = "startswith", Value = "V" } } });   // 1.409: nhắc cột Mã hàng → bỏ điều kiện mã RHL mặc định của Gia Công
        Check(an.D.Rules[0].Ten.StartsWith("Hàn Quốc size"), "quy tắc mới cụ thể hơn tự đặt lên trên quy tắc chung (số 1)");
        var spec = an.D.Rules[0].Id;
        an.MoveRule(spec, 1); W(300);
        dk.Select("tomgc"); W(900);
        var warnTxt = dk.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").FirstOrDefault(t => t.Contains("lấy trước")) ?? "";
        Check(warnTxt.Contains("quy tắc số 1"), "đưa xuống dưới → báo bị che: " + warnTxt);
        Snap(main, "407a-quy-tac-bi-che");
        var up = dk.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString()?.StartsWith("Đưa lên trên") == true);
        typeof(Button).GetMethod("OnClick", bf)!.Invoke(up, null); W(900);
        Check(an.D.Rules[0].Id == spec && an.D.RulesResult().Stats[spec].Shadowed == 0, "bấm «Đưa lên trên» → hết bị che");
        Snap(main, "407b-sau-khi-dua-len");
        dk.Select("tomnk"); W(600);
    }
    var edit = typeof(KhoLanh.App.Views.DieuKienLocPanel).GetMethod("Edit", bf)!;
    var t1 = (Task)edit.Invoke(dk, new object?[] { D.Rules[0], "tomnk" })!; W(700);
    var dlg = main.OwnedWindows.LastOrDefault();
    Check(dlg is not null, "mở hộp Sửa quy tắc");
    if (dlg is not null)
    {
        var tryB = dlg.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString() == "Thử ngay");
        typeof(Button).GetMethod("OnClick", bf)!.Invoke(tryB, null); W(900);
        var pv = dlg.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").FirstOrDefault(t => t.StartsWith("Thử ngay:")) ?? "";
        Check(pv.Contains("dòng khớp"), "Thử ngay: " + pv);
        Snap(dlg, "406b-hop-quy-tac"); dlg.Close(); W(200);
    }
    {   // 1.408: cột đoạn mã theo 10 tổ hợp của Tổng hợp — gõ tên «Hàn Quốc» = ký hiệu KO ở ký tự 9–10 của Mã hàng
        var mh = System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read("tong-hop", "MaHoa")) as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray();
        mh.Add(new System.Text.Json.Nodes.JsonObject { ["Tổ hợp"] = 6, ["Mã"] = "KO", ["Tên"] = "Hàn Quốc" });
        mh.Add(new System.Text.Json.Nodes.JsonObject { ["Tổ hợp"] = 6, ["Mã"] = "EC", ["Tên"] = "Ecuador" });
        s.Lan.Write("tong-hop", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["MaHoa"] = mh });
        var segKh = KhoLanh.Core.TonKho.QuyTacPhanBo.SegCols.First(c => c.Seg == 6).Label;
        an.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Khách Hàn Quốc (theo mã) vào Gia Công", Target = "tomgc", Conds = { new() { ColLabel = segKh, Op = "eq", Value = "Hàn Quốc" }, new() { ColLabel = "Khách hàng", Op = "notempty", Value = "" }, new() { ColLabel = "Mã hàng", Op = "notempty", Value = "" } } });   // 1.409: thay điều kiện mặc định Khách hàng / mã RHL
        an.Load(); D = an.D;
        { var id8 = D.Rules.First(r => r.Ten.StartsWith("Khách Hàn Quốc")).Id; if (D.Rules[0].Id != id8) an.MoveRuleBefore(id8, D.Rules[0].Id); an.Load(); D = an.D; }   // các quy tắc Hàn Quốc khác đứng trên sẽ lấy trước → đưa lên đầu
        var kor = Enumerable.Range(0, D.Rows.Count).Where(i => D.Cell(i, D.Col("Mã hàng")).Length >= 10 && D.Cell(i, D.Col("Mã hàng")).Substring(8, 2) == "KO").ToList();
        Check(D.MaHoa.GetValueOrDefault(6)?.Any(k => k.Ma == "KO") == true, "đọc bảng tổ hợp của Tổng hợp (KO = Hàn Quốc)");
        Check(kor.Count == 3 && kor.All(i => D.BaseRows("tomgc").Contains(i)), $"gõ tên «Hàn Quốc» → so ký hiệu KO ở ký tự 9–10: {kor.Count} dòng vào Gia Công");
        main.Navigate("audit"); main.Navigate("m1"); W(900);
        var tc8 = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tc8.SelectedIndex = 6; W(400);
        var dk8 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
        dk8.Select("tomgc"); W(700);
        var rule8 = D.Rules.First(r => r.Ten.StartsWith("Khách Hàn Quốc"));
        var t8 = (Task)edit.Invoke(dk8, new object?[] { rule8, "tomgc" })!; W(700);
        var dlg8 = main.OwnedWindows.LastOrDefault();
        Check(dlg8 is not null, "mở hộp quy tắc đoạn mã");
        if (dlg8 is not null)
        {
            var colBox = dlg8.GetVisualDescendants().OfType<ComboBox>().First(c => (c.SelectedItem as string ?? "").StartsWith("Mã hàng ·"));
            var items = (colBox.ItemsSource as IEnumerable<string>)?.ToList() ?? new();
            Check(items.Count(x => x.StartsWith("Mã hàng ·")) == 10, $"ô cột có 10 cột đoạn mã ({colBox.SelectedItem})");
            var vb = dlg8.GetVisualDescendants().OfType<AutoCompleteBox>().First();
            var sug = (vb.ItemsSource as IEnumerable<string>)?.ToList() ?? new();
            Check(sug.Contains("KO — Hàn Quốc"), "gợi ý «KO — Hàn Quốc»: " + string.Join(", ", sug.Take(5)));
            var tryB8 = dlg8.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString() == "Thử ngay");
            typeof(Button).GetMethod("OnClick", bf)!.Invoke(tryB8, null); W(900);
            Snap(dlg8, "408a-quy-tac-doan-ma"); dlg8.Close(); W(200);
        }
    }
    {   // 1.410: mã chuyển nhóm nhớ bền (thay chuyển tay theo số dòng) — An An
        an.Load(); D = an.D;
        var mc = D.Col("Mã hàng");
        var i0 = Enumerable.Range(0, D.Rows.Count).First(i => D.Cell(i, mc) == "VRHLBTNXECR003140IME1");
        an.AddChuyen(new[] { i0 }, "bm"); an.Load(); D = an.D;
        Check(D.BaseRows("bm").Contains(i0) && !D.BaseRows("tpc").Contains(i0), "An An: chuyển mã (Mã + Đặc tính + Hợp đồng) → Bao mạ");
        var fp2 = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Ton kho An An 10.12.2026.xlsx");
        an.Commit(an.Preview(fp2)); an.Load(); D = an.D;   // nạp lại file → vẫn nhớ
        var j0 = Enumerable.Range(0, D.Rows.Count).First(i => D.Cell(i, D.Col("Mã hàng")) == "VRHLBTNXECR003140IME1");
        Check(D.BaseRows("bm").Contains(j0) && D.ChuyenMa.Count == 1, "nạp lại file: mã chuyển vẫn áp");
        main.Navigate("audit"); main.Navigate("m1"); W(900);
        var tcx = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tcx.SelectedIndex = 6; W(400);
        Check(!main.PageHost.GetVisualDescendants().OfType<Button>().Any(b => b.Content?.ToString()?.StartsWith("Chuyển dòng chọn") == true), "bỏ nút «Chuyển dòng chọn sang…» ở Phân Loại");
        var dkx = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
        dkx.Select(KhoLanh.App.Views.DieuKienLocPanel.ChuyenId); W(700);
        Snap(main, "410a-an-an-ma-chuyen");
        var pick = typeof(KhoLanh.App.Views.DieuKienLocPanel).GetMethod("Pick", bf)!;
        var tp = (Task)pick.Invoke(dkx, null)!; W(800);
        var pd = main.OwnedWindows.LastOrDefault();
        Check(pd is not null, "mở hộp chọn mã để chuyển");
        if (pd is not null) { var box = pd.GetVisualDescendants().OfType<TextBox>().First(); box.Text = "Hàn Quốc"; W(400); Snap(pd, "410b-hop-chon-ma"); pd.Close(); W(200); }
    }
    {   // 1.418: điều kiện CHÍNH + PHỤ, phần phụ «Tất cả» / «Một trong»
        an.Load(); D = an.D;
        var segKh6 = KhoLanh.Core.TonKho.QuyTacPhanBo.SegCols.First(c => c.Seg == 6).Label;
        var q = new KhoLanh.Core.TonKho.QuyTac { Ten = "Hàn Quốc 21/25 hoặc 26/30 bỏ khỏi HLSO", Kind = "out", Target = "hlso",
            Conds = { new() { ColLabel = segKh6, Op = "eq", Value = "Hàn Quốc" } },
            Phu = { new() { ColLabel = "Size", Op = "eq", Value = "21/25" }, new() { ColLabel = "Size", Op = "eq", Value = "26/30" } } };
        var nAll = D.Preview(q)?.Rows.Count ?? -1;
        q.PhuAny = true; var nAny = D.Preview(q)?.Rows.Count ?? -1;
        var q0 = q.Clone(); q0.Phu.Clear(); var nMain = D.Preview(q0)?.Rows.Count ?? -1;
        Check(nAll == 0 && nAny == 2 && nMain == 3, $"chính KO = {nMain} dòng · phụ «Tất cả» (21/25 và 26/30) = {nAll} · phụ «Một trong» = {nAny}");
        an.SaveRule(q); an.Load(); D = an.D;
        var saved = D.Rules.FirstOrDefault(r => r.Ten == q.Ten);
        Check(saved is { PhuAny: true } && saved.Phu.Count == 2 && saved.Conds.Count == 1, "lưu + đọc lại quy tắc có 2 điều kiện phụ, chế độ «Một trong»");
        main.Navigate("audit"); main.Navigate("m1"); W(900);
        var tcp = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tcp.SelectedIndex = 6; W(400);
        var dkp = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
        dkp.Select("hlso"); W(700);
        Snap(main, "416a-the-quy-tac-chinh-phu");
        var tq = (Task)edit.Invoke(dkp, new object?[] { saved, "hlso" })!; W(700);
        var dq = main.OwnedWindows.LastOrDefault();
        Check(dq is not null, "mở hộp quy tắc chính / phụ");
        if (dq is not null)
        {
            var radios = dq.GetVisualDescendants().OfType<RadioButton>().ToList();
            Check(radios.Any(rb => rb.Content?.ToString() == "Một trong các điều kiện phụ" && rb.IsChecked == true && rb.IsEffectivelyVisible), "hộp quy tắc: chọn sẵn «Một trong các điều kiện phụ»");
            var tryQ = dq.GetVisualDescendants().OfType<Button>().First(b => b.Content?.ToString() == "Thử ngay");
            typeof(Button).GetMethod("OnClick", bf)!.Invoke(tryQ, null); W(900);
            var pvq = dq.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").FirstOrDefault(t => t.StartsWith("Thử ngay:")) ?? "";
            Check(pvq.Contains("2 dòng khớp"), "Thử ngay (chính + phụ): " + pvq);
            Snap(dq, "416b-hop-chinh-phu"); dq.Close(); W(200);
        }
    }
    {   // 1.419: NHÓM PHÂN LOẠI TỰ THÊM — tên + quy tắc «Đưa vào», hiện ở Phân Loại / Báo cáo / Excel (sheet riêng) / điện thoại
        var nid = an.AddNhom("Tôm Hàn Quốc");
        an.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Khách Hàn Quốc", Target = nid, Conds = { new() { ColLabel = "Khách hàng", Op = "in", Value = "HÀN QUỐC; KOREA" } } });
        an.Load(); D = an.D;
        var nRows = D.BaseRows(nid).Count;
        Check(KhoLanh.Core.TonKho.AnAnData.FilterOrder.Contains(nid) && D.Nhom.Count == 1 && nRows == 3, $"An An: nhóm mới lưu + đọc lại, {nRows} dòng vào nhóm qua quy tắc");
        Check(D.TongTonRows().Any(r => r.Label == "Tôm Hàn Quốc"), "Báo cáo tổng tồn có dòng nhóm mới");
        Check(KhoLanh.Core.TonKho.AnAnExport.BaoCaoAll(D, "12/12/2026")!.Sheets.Any(x => x.Name == "Tôm Hàn Quốc"), "file Excel báo cáo có sheet riêng «Tôm Hàn Quốc»");
        Check(KhoLanh.Core.PhoneSync.PhoneSyncService.PhanLoaiM01(D)["loai"]!.AsArray().Any(l => l!["name"]?.ToString() == "Tôm Hàn Quốc" || l!["id"]?.ToString() == nid), "đồng bộ điện thoại (Phân loại AA) có nhóm mới");
        bool dup = false; try { an.AddNhom("tôm hlso"); } catch (KhoLanh.Core.Services.BusinessException) { dup = true; }
        Check(dup, "không cho tên trùng nhóm có sẵn");
        main.Navigate("audit"); main.Navigate("m1"); W(900);
        var tcn = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tcn.SelectedIndex = 6; W(400);
        var dkn = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
        dkn.Select(nid); W(900);
        var tn = dkn.GetVisualDescendants().OfType<TextBlock>().Select(t => t.Text ?? "").ToList();
        Check(tn.Any(t => t == "Nhóm tự thêm") && tn.Any(t => t.Contains("Thêm nhóm mới")) && tn.Any(t => t.Contains("Xóa nhóm")), "Điều kiện lọc: nút Thêm nhóm mới + thẻ nhóm tự thêm (Đổi tên / Xóa nhóm)");
        Snap(main, "419a-an-an-nhom-tu-them");
        tcn.SelectedIndex = 2; W(700);
        var pv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.AnAnView>().First();
        var plMod = (ComboBox)typeof(KhoLanh.App.Views.AnAnView).GetField("_plMod", bf)!.GetValue(pv)!;
        var labs = (plMod.ItemsSource as System.Collections.IEnumerable)!.Cast<object>().Select(o => o.ToString()).ToList();
        Check(labs.Contains("Tôm Hàn Quốc"), "Phân Loại: ô chọn bảng có nhóm mới");
        plMod.SelectedIndex = labs.IndexOf("Tôm Hàn Quốc"); W(900);
        Snap(main, "419b-an-an-phan-loai-nhom-moi");
        {   // 1.427: nhóm tự thêm = cụm Size riêng ở Bảng Tổng Hợp HLSO
            var dtc = D.Col("Đặc tính");
            if (dtc != -1) D.AssignGroup(D.BaseRows(nid).Select(i => D.Cell(i, dtc).Trim()).Where(x => x.Length > 0).Distinct().ToList(), "NHẬT, ASC, HQ, MỸ");   // gộp tạm (không lưu) để cụm có số theo thị trường (màn hình + Excel) → đối soát HLSO khớp tổng tồn
            Check(D.HlsoRows().Any(r => r.Label == "TÔM HÀN QUỐC" && r.Kind == "group-title") && D.HlsoRows().Any(r => r.Mod == nid && r.Kind == "group-size") && KhoLanh.Core.TonKho.AnAnExport.HlsoSummary(D, "12/12/2026").Sheets[0].Aoa.Any(r => r[0] as string == "TÔM HÀN QUỐC"), "1.427: Bảng Tổng Hợp HLSO + Excel có cụm Size của nhóm tự thêm");
            tcn.SelectedIndex = 1; W(700);
            var sub = main.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t != tcn && t.IsEffectivelyVisible && t.Items.OfType<TabItem>().Any(i => i.Header?.ToString() == "Bảng Tổng Hợp HLSO"));
            if (sub is not null) { sub.SelectedIndex = 1; W(800); Snap(main, "424-hlso-nhom-tu-them"); sub.SelectedIndex = 0; W(300); }
            else Check(false, "1.425: không tìm thấy tab Bảng Tổng Hợp HLSO");
        }
        an.RenameNhom(nid, "Tôm Hàn Quốc (KR)"); an.Load();
        Check(KhoLanh.Core.TonKho.AnAnData.LabelOf(nid) == "Tôm Hàn Quốc (KR)" && an.D.Rules.Any(r => r.Target == nid), "đổi tên nhóm, quy tắc giữ nguyên");
    }
    // Tồn kho gửi
    var gs = s.Gui; gs.Load();
    if (!gs.D.HasData)
    {
        var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ton-kho-gui-dk 23.11.xlsx");
        using (var wbk = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wbk.AddWorksheet("Sheet1"); ws.Cell(1, 1).Value = "BÁO CÁO TỒN KHO GỬI";
            var hh = new[] { "Mã hàng", "Tên hàng", "Số lô", "Size", "Quy cách", "Ngày nhập kho", "Phiếu nhập", "Số kiện", "Trọng lượng", "Số kiện", "Trọng lượng" };
            for (var c = 0; c < hh.Length; c++) ws.Cell(2, c + 1).Value = hh[c];
            var gdata = new (string, string, string, string, double, double)[]
            {
                ("VRHLBTNXECR003140IME1", "TÔM TCT BTP50, BLOCK, 1.8Kg x 6, 0083", "L1", "BTP50", 10, 108), ("VRHLBTNXECR003141IME1", "TÔM TCT BTP35, IQF, 9Kg x 1, CKQ", "ADX 04.04.26", "BTP35", 5, 45),
                ("VRHLBTNXECR003142IME1", "TÔM ECU 41/50, BLOCK, 1.8Kg x 7, ASCN", "ECUADOR-01", "ECU41/50", 8, 100.8), ("VRHLBTNXECR003144IME1", "NL 105, BLOCK, 10kg x 1, 0083", "L5", "NL 105", 4, 40),
                ("VRHLBTNXECR003145IME1", "TÔM AD 31/40, BLOCK, 1.8Kg x 6, 0083", "AD-07", "31/40", 6, 64.8), ("VRHLBTNXECR003146IME1", "TÔM TGS 26/30, IQF, 10kg x 1, 0083", "TGS 12", "26/30", 3, 30),
            };
            var rr = 3; foreach (var x in gdata) { ws.Cell(rr, 1).Value = x.Item1; ws.Cell(rr, 2).Value = x.Item2; ws.Cell(rr, 3).Value = x.Item3; ws.Cell(rr, 4).Value = x.Item4; ws.Cell(rr, 5).Value = "1.8Kg x 6"; ws.Cell(rr, 6).Value = new DateTime(2026, 11, 5); ws.Cell(rr, 7).Value = "PN" + rr; ws.Cell(rr, 8).Value = 99; ws.Cell(rr, 9).Value = 99; ws.Cell(rr, 10).Value = x.Item5; ws.Cell(rr, 11).Value = x.Item6; rr++; }
            wbk.SaveAs(fp);
        }
        gs.Commit(gs.Preview(fp)); gs.Load();
    }
    var adBefore = gs.D.GroupRows("ad").Count;
    gs.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Lô ADX là HLSO, không phải Ấn Độ", Target = "5", Conds = { new() { ColLabel = "Số lô", Op = "startswith", Value = "ADX" } } });
    gs.Load();
    var adAfter = gs.D.GroupRows("ad").Count;
    Check(gs.D.Rules.Count == 1 && gs.D.GroupRows("5").Any(r => r.SoLo.StartsWith("ADX")) && !gs.D.GroupRows("ad").Any(r => r.SoLo.StartsWith("ADX")), $"Kho gửi: quy tắc lô ADX → HLSO (Ấn Độ {adBefore} → {adAfter})");
    main.Navigate("audit"); main.Navigate("m2"); W(900);
    var gt = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    Check((gt.Items[7] as TabItem)?.Header?.ToString() == "Điều kiện lọc", "Kho gửi: tab cuối (thứ 8) = Điều kiện lọc");
    gt.SelectedIndex = 7; W(400);
    var dk2 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
    dk2.Select("5"); W(700);
    Snap(main, "406c-kho-gui-dieu-kien-loc");
    {   // 1.410: mã chuyển nhóm nhớ bền — Kho gửi
        var r0 = gs.D.Rows.First(r => r.SoLo == "L1");
        gs.AddChuyen(new[] { r0 }, "ad"); gs.Load();
        Check(gs.D.GroupRows("ad").Any(r => r.SoLo == "L1") && !gs.D.GroupRows("5").Any(r => r.SoLo == "L1"), "Kho gửi: mã chuyển (Mã + Đặc tính + Số lô) → Ấn Độ");
        dk2.Select(KhoLanh.App.Views.DieuKienLocPanel.ChuyenId); W(700);
        Snap(main, "410c-kho-gui-ma-chuyen");
    }
    {   // 1.419: Kho gửi — nhóm tự thêm
        var gid = gs.AddNhom("Tôm lô AD riêng");
        gs.SaveRule(new KhoLanh.Core.TonKho.QuyTac { Ten = "Lô AD-", Target = gid, Conds = { new() { ColLabel = "Số lô", Op = "startswith", Value = "AD-" } } });
        gs.Load();
        Check(gs.D.GroupRows(gid).Count == 1 && !gs.D.GroupRows("ad").Any(r => r.SoLo.StartsWith("AD-")), "Kho gửi: nhóm mới nhận lô AD- qua quy tắc");
        Check(KhoLanh.Core.TonKhoGui.GuiExport.TuChon(gs.D, "12/12/2026", true, new[] { gid })!.Sheets.Any(x => x.Name == "Tôm lô AD riêng"), "Kho gửi: xuất Excel có sheet riêng của nhóm mới");
        Check(KhoLanh.Core.TonKhoGui.GuiData.Groups.Any(g => g.Id == gid && g.Cat == "TÔM LÔ AD RIÊNG"), "Kho gửi: Bảng Tổng Hợp liệt kê nhóm mới (mục TÔM LÔ AD RIÊNG)");
        main.Navigate("audit"); main.Navigate("m2"); W(900);
        var gt2 = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        gt2.SelectedIndex = 7; W(400);
        var dk3 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DieuKienLocPanel>().First(x => x.IsEffectivelyVisible);
        dk3.Select(gid); W(700);
        Snap(main, "419c-kho-gui-nhom-tu-them");
        gt2.SelectedIndex = 3; W(700);
        var plTabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(t => t.Items.OfType<TabItem>().Any(i => i.Header?.ToString() == "HLSO"));
        Check(plTabs is not null && plTabs.Items.OfType<TabItem>().Any(i => i.Header?.ToString() == "lô AD riêng"), "Kho gửi: Phân Loại có tab nhóm mới");
        gs.RemoveNhom(gid); gs.Load();
        Check(!KhoLanh.Core.TonKhoGui.GuiData.GroupOrder.Contains(gid) && gs.D.Rules.All(r => r.Target != gid) && gs.D.GroupRows("ad").Any(r => r.SoLo.StartsWith("AD-")), "Kho gửi: xóa nhóm → bỏ quy tắc, dòng về nhóm mặc định");
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (dkpl406): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.421: ô tích chọn dòng ở Gộp đặc tính (Tồn kho An An › Đặc Tính, Tồn kho gửi › Gộp đặc tính): SHOTS_ONLY=dt420 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dt420")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[DT420] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    KhoLanh.App.Controls.SheetGrid? Grid(string tabHeader)
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        var k = tc.Items.OfType<TabItem>().ToList().FindIndex(t => t.Header?.ToString() == tabHeader);
        if (k < 0) return null;
        tc.SelectedIndex = k; W(600);
        return main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().FirstOrDefault(x => x.IsEffectivelyVisible);
    }
    void Test(string nav, string tab, string name)
    {
        main.Navigate("audit"); main.Navigate(nav); W(900);
        var g = Grid(tab);
        Check(g is not null, $"{name}: có bảng đặc tính");
        if (g is null) return;
        Check(g.HasCheck, $"{name}: có cột ô tích");
        var n = Math.Min(3, g.Model.RowCount);
        Check(n >= 2, $"{name}: bảng có ≥ 2 dòng ({g.Model.RowCount})");
        var pick = Enumerable.Range(0, g.Model.RowCount).Where(r => r % 2 == 0).Take(n).ToList();
        g.SetChecked(pick, true); W(200);
        Check(g.PickedRows.SequenceEqual(pick), $"{name}: dòng gộp = dòng đã tích ({string.Join(",", g.PickedRows)})");
        Snap(main, $"420-{name}-o-tich");
        g.SetChecked(pick, false); W(100);
        Check(g.CheckedRows.Count == 0, $"{name}: bỏ tích → về cách bôi đen cũ");
    }
    {   // dữ liệu mẫu: 6 đặc tính An An (1 đã gộp = khóa), 5 đặc tính Kho gửi nhập tay (1 đã gộp)
        s.AnAn.Load(); var ad = s.AnAn.D;
        // 1.423: bảng chỉ hiện đặc tính CÓ trong file → nạp file mẫu: 6 dòng tôm (Tạm, RHL) + 2 dòng Thành phẩm chính + 1 dòng Thành phẩm tạm
        var labs = new[] { "ASCNNA", "CML2 MKS", "DAT EU", "DEUNN", "EU-H", "MKS LON", "TP-KD", "TP-EU", "TAM-XX" };
        var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "Ton kho An An 14.12.2026.xlsx");
        using (var wbk = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wbk.AddWorksheet("Sheet1"); var hd = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Size", "Hợp đồng", "Khách hàng", "ĐVT", "Tồn cuối", "Trọng lượng" };
            for (var c = 0; c < hd.Length; c++) ws.Cell(1, c + 1).Value = hd[c];
            for (var i = 0; i < labs.Length; i++)
            {
                var tt = i < 6 ? "Tạm" : i < 8 ? "Thành phẩm" : "Khác"; var ma = i < 8 ? $"VRHLBTNXECR00{1000 + i}IME1" : $"VZZZBTNXECR00{1000 + i}IME1";
                object[] v = { tt, ma, "Tôm mẫu " + i, labs[i], "16/20", "HD-" + i, "", "Thùng", 10 + i, 100 + i * 10 };
                for (var c = 0; c < v.Length; c++) ws.Cell(i + 2, c + 1).Value = v[c] is int n ? n : (string)v[c];
            }
            wbk.SaveAs(fp);
        }
        s.AnAn.Commit(s.AnAn.Preview(fp), keepUndo: false); ad = s.AnAn.D;
        foreach (var l in labs.Take(6)) { var k = KhoLanh.Core.TonKho.AnAnData.LabelKey(l); if (!ad.DtLabel.ContainsKey(k)) ad.DtKeys.Add(k); ad.DtLabel[k] = l; }
        foreach (var l in new[] { "CU-KHONG-CON" }) { var k = KhoLanh.Core.TonKho.AnAnData.LabelKey(l); if (!ad.DtLabel.ContainsKey(k)) ad.DtKeys.Add(k); ad.DtLabel[k] = l; }
        s.AnAn.SaveDacTinh(); s.AnAn.AssignGroup(new[] { "DEUNN", "CU-KHONG-CON" }, "EU");
        s.Gui.Load();
        s.Gui.SaveManual(new[] { ("0021", "21.MKS"), ("0023", "23.EU-H-M"), ("0083", "83.EU-H-M"), ("0090", "90.ASC"), ("0091", "91.NHAT") });
        s.Gui.Load(); s.Gui.D.UniqueDacTinh(); s.Gui.MergeGroup(new[] { "90.ASC" }, KhoLanh.Core.TonKhoGui.GuiData.DtGroups[0]);
    }
    Test("m1", "Đặc Tính", "an-an");
    {   // 1.423: đặc tính không còn trong file (kể cả đã gộp) ẩn; không lấy từ Thành phẩm chính / tạm
        var ad = s.AnAn.D; var labels = ad.DacTinhBreakdown(out _).Select(r => r.Label).ToHashSet();
        Check(!labels.Contains("CU-KHONG-CON") && ad.GroupOf("CU-KHONG-CON") == "EU", "an-an: đặc tính đã gộp không còn trong file → ẩn, vẫn giữ nhóm");
        var dci = ad.Col("Đặc tính");
        var tp = ad.BaseRows("tpc").Concat(ad.BaseRows("tptam")).Select(i => ad.Cell(i, dci).Trim()).Where(x => x.Length > 0).ToHashSet();
        var tomL = KhoLanh.Core.TonKho.AnAnData.HlsoGroupsAll.SelectMany(g => ad.BaseRows(g.Mod)).Select(i => ad.Cell(i, dci).Trim()).ToHashSet();
        Check(labels.All(tomL.Contains) && !labels.Any(l => tp.Contains(l) && !tomL.Contains(l)), $"an-an: không lấy đặc tính Thành phẩm chính / tạm ({tp.Count} đặc tính TP bị bỏ)");
        Snap(main, "423-an-an-dac-tinh-file-hien-tai");
    }
    Test("m2", "Đặc Tính", "kho-gui");
    s.Lan.Dispose(); Console.WriteLine("Xong (dt420): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.475: Gia công — Hợp đồng lấy theo Sơ đồ kho (F4, điền ô còn trống): SHOTS_ONLY=gcbaocao475 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "gcbaocao475")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var bfk = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Press(Button b) => typeof(Button).GetMethod("OnClick", bfk)!.Invoke(b, null);
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[GC475] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var vdb = KhoLanh.Core.ViTri.ViTriService.Db; var vsh = KhoLanh.Core.ViTri.ViTriService.SheetRows;
    var arr = System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read(vdb, vsh)) as System.Text.Json.Nodes.JsonArray ?? new();
    var n = 0;
    foreach (var o in arr.OfType<System.Text.Json.Nodes.JsonObject>())
    {
        if ((o["Vị trí"]?.ToString() ?? "").Contains(".Z.") || n >= 12) continue;
        o["Tên hàng"] = $"Tôm HLSO 31/40 - CKQ - MAT-EX-00{(n++ < 7 ? 1 : 2)}/26"; o["Lô (Batch)"] = $"5RO-0200{n:00} NSX/14";   // 1.486: có số RO để ra Loại nhập
    }
    var roArr = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(1, n).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject { ["Số lệnh"] = $"5RO-0200{i:00}", ["Ngày nhập"] = "2026-12-05", ["Loại nhập"] = i <= 7 ? "Nhập khẩu" : "Nhập sản xuất" }).ToArray());
    s.Lan.Write(vdb, new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { [vsh] = arr, [KhoLanh.Core.ViTri.NgayNhapRo.Sheet] = roArr }); s.SoDo.ReloadForRead();
    var gc = s.GiaCongNhap; var p1 = gc.Create("Gia công 23/12/2026", KhoLanh.Core.Entry.EntryService.GiaCongTpl);
    main.Navigate("m25gc"); W(1200);
    var view = main.PageHost.GetVisualDescendants().OfType<GiaCongView>().First();
    _ = view.Entry.OpenPageById(p1.Id); W(900);
    var g = view.Entry.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    int C(string h) => g.Model.Columns.FindIndex(c => c.Header == h);
    Press(view.Entry.FindControl<Button>("SoDoButton")!); W(1500);
    var dlg = main.OwnedWindows.Last();
    T Find<T>(string name) where T : Control => dlg.GetVisualDescendants().OfType<T>().First(x => x.Name == name);
    Press(Find<Button>("SdViewList")); W(500);
    dlg.GetVisualDescendants().OfType<ComboBox>().First(x => x.IsEffectivelyVisible && x.ItemsSource is IEnumerable<string> it && it.FirstOrDefault() == "Tất cả kho").SelectedIndex = 0; W(400);
    var q = Find<TextBox>("SdLQ"); q.Text = "MAT-EX";
    q.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter }); W(500);
    var lg = dlg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    Check(lg.Model.RowCount == n && lg.Model.Columns.Any(c => c.Header == "INV"), $"Danh sách vị trí có cột Hợp đồng, tìm được theo hợp đồng ({lg.Model.RowCount}/{n} dòng)");
    Press(Find<Button>("SdLAll")); W(300); Press(Find<Button>("SdLAll")); W(300);   // chạy không màn hình: hẹn giờ ô tìm chỉ nổ ở lần vẽ sau → nạp lại, mất tích lần đầu
    Snap(dlg, "475a-danh-sach-vi-tri-hop-dong");
    Press(Find<Button>("SdLAdd")); W(700);
    foreach (var ask in dlg.OwnedWindows.ToList()) { Snap(ask, "475x-hoi"); ask.Close(); }
    dlg.Close(); W(300);
    var hs = Enumerable.Range(0, n).Select(r => g.Model.Get(r, C("INV"))).ToList();
    Check(hs.All(h => h.StartsWith("MAT-EX-00")), "dòng thêm từ sơ đồ có Hợp đồng: " + string.Join(", ", hs));
    var ls = Enumerable.Range(0, n).Select(r => g.Model.Get(r, C("Loại nhập"))).ToList();
    Check(ls.Count(l => l == "Nhập khẩu") == 7 && ls.Count(l => l == "Nhập sản xuất") == n - 7, "dòng thêm từ sơ đồ có Loại nhập (1.486): " + string.Join(", ", ls));
    // trang nhập từ trước: chưa có Loại nhập, cũng không lưu số RO → tìm theo Vị trí + Mã hàng
    var cBg = g.Model.Columns.FindIndex(c => c.Key == "_bg");
    g.Model.SetCells(Enumerable.Range(0, n).SelectMany(r => new[] { (r, C("Loại nhập"), ""), (r, cBg, "") }).ToList(), force: true);
    // trang nhập từ trước: xóa trống Hợp đồng rồi điền lại
    g.Model.SetCells(Enumerable.Range(0, n - 1).Select(r => (r, C("INV"), "")).ToList()); g.Model.Set(n - 1, C("INV"), "GIỮ NGUYÊN"); W(200);
    var w0 = main.OwnedWindows.Count; _ = view.Entry.DienTheoTon(); W(1200);
    Check(main.OwnedWindows.Count == w0 + 1, "báo kết quả điền Hợp đồng"); if (main.OwnedWindows.Count > w0) { Snap(main.OwnedWindows.Last(), "475x-dien-hop-dong"); main.OwnedWindows.Last().Close(); W(200); }
    Check(Enumerable.Range(0, n - 1).All(r => g.Model.Get(r, C("INV")) == hs[r]) && g.Model.Get(n - 1, C("INV")) == "GIỮ NGUYÊN", "điền lại đúng hợp đồng, không đụng ô đã có chữ");
    Check(Enumerable.Range(0, n - 1).All(r => g.Model.Get(r, C("Loại nhập")) == ls[r]) && g.Model.Get(n - 1, C("Loại nhập")) == "", "điền lại đúng Loại nhập; dòng INV khác tồn thì để trống (1.486)");
    g.Model.Set(n - 1, C("INV"), hs[n - 1]); g.Model.Set(n - 1, C("Loại nhập"), ls[n - 1]);
    for (var r = 0; r < n; r++) g.Model.Set(r, C("Ngày nhập"), hs[r].Contains("001") ? "05/12/2026" : "15/12/2026");
    _ = view.Entry.FlushAsync(); W(900);
    Snap(main, "475b-trang-nhap-hop-dong");
    g.Select(0, C("Loại nhập")); g.Refresh(); W(300); Snap(main, "486a-nhap-loai-nhap");
    Check(!view.Entry.IsDirty, "trang đã lưu");
    var pg = gc.Pages().First(x => x.Id == p1.Id); var r0 = KhoLanh.Core.GiaCong.GcNxt.Rows(pg.Id, pg.Name, pg.Columns, gc.Load(pg));
    gc.XuatDong(new[] { new KhoLanh.Core.Entry.EntryService.XuatItem(p1.Id, r0[0].Row, "1", new Dictionary<string, string> { ["lsx"] = "LSX 25-118" }) }, DateTime.Today.ToString("dd/MM/yyyy"));
    GiaCongView.RaiseChanged(); W(1200);
    main.PageHost.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 2; W(1200);
    Check(view.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content is not null && (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Contains("Xuất báo cáo")), "tab Tồn có nút «Xuất báo cáo»");
    Snap(main, "475c-ton-xuat-bao-cao");
    var snap = GiaCongView.ReadSnap(true); var f = System.IO.Path.Combine(outDir, "475-bao-cao.xlsx");
    var bc = KhoLanh.Core.GiaCong.GcNxt.TonAsOf(snap.Pages, snap.So, DateTime.Today);
    bc.AddRange(bc.Take(3).Select((r, i) => r with { Loai = "tp", Lsx = i < 2 ? "26.12.001-20/12" : "26.12.002-22/12", Hd = "" }).ToList());   // 1.481: có cả thành phẩm
    KhoLanh.Core.GiaCong.GcBaoCaoXlsx.Save(f, bc, DateTime.Today);
    Check(System.IO.File.Exists(f), "ghi được file báo cáo");
    s.Lan.Dispose(); Console.WriteLine("Xong (gcbaocao475): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.423: Gia công làm theo Kiểm kê (3 tab Nhập · Xuất · Tồn, trang riêng ở database «gia-cong-nxt»): SHOTS_ONLY=giacong423 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "giacong423")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[GIACONG423] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var gc = s.GiaCongNhap; var tpl = KhoLanh.Core.Entry.EntryService.GiaCongTpl;
    string D(int back) => DateTime.Today.AddDays(-back).ToString("dd/MM/yyyy");
    main.Navigate("m25gc"); W(900);
    for (var i = 0; i < 300 && !GiaCongView.SrcLoaded; i++) W(60);
    var live = GiaCongView.Live.Values.Where(l => l.Tl > 0 && l.Kien >= 4).OrderBy(l => l.Ma, StringComparer.Ordinal).ToList();
    Check(live.Count >= 5, $"đọc Tồn kho An An ({GiaCongView.Live.Count} khóa, {live.Count} có kg / kiện)");
    // trang nguyên liệu (lấy từ Tồn kho An An, nhập 12 ngày trước) + trang thành phẩm (nhập 1 ngày trước)
    var p1 = gc.Create("Gia công nguyên liệu", tpl);
    var r1 = KhoLanh.Core.GiaCong.GcNxt.RowsFromSrc(live.Take(3), "nl", p1.Columns, DateTime.Today.AddDays(-12));
    p1 = gc.Save(p1, p1.Columns, r1.Select(r => (IReadOnlyList<string>)r).ToList());
    var p2 = gc.Create("Gia công thành phẩm", tpl);
    var r2 = KhoLanh.Core.GiaCong.GcNxt.RowsFromSrc(live.Skip(3).Take(2), "tp", p2.Columns, DateTime.Today.AddDays(-1));
    var cLsx = p2.Columns.FindIndex(c => c.Header == "LSX"); r2[0][cLsx] = "LSX 25-118"; r2[1][cLsx] = "LSX 25-121";
    p2 = gc.Save(p2, p2.Columns, r2.Select(r => (IReadOnlyList<string>)r).ToList());
    KhoLanh.Core.Entry.EntryService.XuatItem X(int row, double sl, string lsx) => new(p1.Id, row, sl.ToString(System.Globalization.CultureInfo.InvariantCulture), new Dictionary<string, string> { ["lsx"] = lsx });
    var half = Math.Floor(live[0].Kien / 2);
    gc.XuatDong(new[] { X(0, half, "LSX 25-118"), X(1, live[1].Kien, "LSX 25-118") }, D(5));   // dòng 0 xuất một phần → tách dòng còn lại
    gc.SoDongBo(new[] { p1.Id }, nguonTang: KhoLanh.Core.Entry.EntryService.NguonXacNhan);
    var pg = gc.Pages().First(p => p.Id == p1.Id);
    var rows = KhoLanh.Core.GiaCong.GcNxt.Rows(pg.Id, pg.Name, pg.Columns, gc.Load(pg));
    var row3 = rows.First(r => r.Ma == live[2].Ma && !r.DaXuat).Row;
    gc.XuatDong(new[] { X(row3, Math.Floor(live[2].Kien / 2), "LSX 25-121") }, D(2));
    gc.SoDongBo(new[] { p1.Id }, nguonTang: KhoLanh.Core.Entry.EntryService.NguonXacNhan);
    GiaCongView.RaiseChanged(); W(1200);
    var view = main.PageHost.GetVisualDescendants().OfType<GiaCongView>().First();
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    Check(tc.Items.OfType<TabItem>().Select(t => t.Header?.ToString()).SequenceEqual(new[] { "Nhập", "Xuất", "Tồn" }), "3 tab: " + string.Join(" · ", tc.Items.OfType<TabItem>().Select(t => t.Header)));
    KhoLanh.App.Controls.SheetGrid Vis() => tc.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var entryTabs = view.Entry.GetVisualDescendants().OfType<TabControl>().First();
    entryTabs.SelectedIndex = 1; W(500);
    Check(gc.Pages().Count == 2 && s.Entry.Pages().All(p => p.Name != "Gia công nguyên liệu"), "trang Gia công ở database riêng (Nhập liệu không thấy)");
    Check(view.Entry.GetVisualDescendants().OfType<Button>().Any(b => b.IsEffectivelyVisible && b.Content?.ToString() == "Lấy từ Tồn kho An An…"), "nút «Lấy từ Tồn kho An An…» ở Danh sách trang");
    Snap(main, "423a-nhap-danh-sach");
    _ = view.Entry.OpenPageById(p1.Id); W(900);
    Snap(main, "423b-nhap-trang");
    tc.SelectedIndex = 1; W(1200);
    var g = Vis();
    Check(g.Model.RowCount == 3 && g.Model.Columns[1].Header == "LSX", $"Xuất: 3 dòng đã xuất ({g.Model.RowCount}), cột LSX");
    Check(Enumerable.Range(0, g.Model.RowCount).Count(r => g.Model.Get(r, 1) == "LSX 25-118") == 2, "LSX ghi vào dòng đã xuất");
    Snap(main, "423c-xuat");
    tc.SelectedIndex = 2; W(1200); g = Vis();
    var conNl = live[0].Kien - half + live[2].Kien - Math.Floor(live[2].Kien / 2);
    double SumCol(KhoLanh.App.Controls.SheetGrid gg, string h, string loai) { var c = gg.Model.Columns.ToList().FindIndex(x => x.Header == h); return Enumerable.Range(0, gg.Model.RowCount).Where(r => gg.Model.Get(r, 0) == loai).Sum(r => double.Parse(gg.Model.Get(r, c), System.Globalization.CultureInfo.InvariantCulture)); }
    Check(Math.Abs(SumCol(g, "Còn lại (kiện)", "Nguyên liệu") - conNl) < 1e-6, $"Tồn hôm nay: nguyên liệu còn {conNl} kiện");
    Snap(main, "423d-ton-theo-ngay");
    var sub = tc.GetVisualDescendants().OfType<TabControl>().First(x => !ReferenceEquals(x, tc) && x.IsEffectivelyVisible);
    Check(sub.Items.OfType<TabItem>().Select(t => t.Header?.ToString()).SequenceEqual(new[] { "Tồn theo ngày", "Định mức theo LSX" }), "Tồn có 2 tab con, không còn «Sổ xuất» (1.484)");
    sub.SelectedIndex = 1; W(500); g = Vis();
    Check(g.Model.RowCount == 2 && Enumerable.Range(0, 2).All(r => g.Model.Get(r, 5).Length > 0), "Định mức theo LSX: 2 LSX có định mức");
    Snap(main, "423f-dinh-muc");
    sub.SelectedIndex = 0;
    // 1.484: «Hoàn xuất» → LSX do bước xuất điền không còn ở Tồn theo ngày
    var daXuat = GiaCongView.ReadSnap(true).Rows.Where(r => r.Loai == "nl" && r.DaXuat).ToList();
    gc.HoanXuat(daXuat.Select(r => (r.PageId, r.Row)), "thử"); GiaCongView.RaiseChanged(); W(1200); g = Vis();
    var cL = g.Model.Columns.ToList().FindIndex(c => c.Header == "LSX");
    Check(daXuat.Count == 3 && Enumerable.Range(0, g.Model.RowCount).Where(r => g.Model.Get(r, 0) == "Nguyên liệu").All(r => g.Model.Get(r, cL) == ""), "hoàn xuất: nguyên liệu không còn LSX của lần xuất (1.484)");
    Snap(main, "484-hoan-xuat");
    s.Lan.Dispose(); Console.WriteLine("Xong (giacong423): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.474: SHOTS_ONLY=khuat474 — rà phần đầu trang bị khuất (thanh công cụ / nút / ô nhập bị cắt mép trên) ở mọi module × mọi tab, nhiều cỡ cửa sổ (WINS=1366x768,1100x700),
// cả sau khi đổi bề rộng cửa sổ, bấm vào bảng, cuộn rồi đổi tab, quay lại trang đã giữ. SMALL_KEYS=m25gc,m9 chạy riêng module. Thoát mã 1 nếu còn chỗ bị cắt.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "khuat474")
{
    var bad = new List<string>(); var nCheck = 0;
    void W(int ms) { var t0 = Environment.TickCount64; do { Dispatcher.UIThread.RunJobs(); Avalonia.Headless.AvaloniaHeadlessPlatform.ForceRenderTimerTick(1); Thread.Sleep(8); } while (Environment.TickCount64 - t0 < ms); Dispatcher.UIThread.RunJobs(); }
    KhoLanh.App.AppTheme.SetNavMode(Environment.GetEnvironmentVariable("NAV")); KhoLanh.App.AppTheme.SaveFor(s.Session.Username);   // 1.537: NAV=gon|rong — rà với menu dọc
    KhoLanh.App.MainWindow.CacheEnabled = true;
    // Gia công: 1 trang nguyên liệu nhiều dòng để dòng tổng dài như thật
    {
        var gc = s.GiaCongNhap; var tpl = KhoLanh.Core.Entry.EntryService.GiaCongTpl; var p1 = gc.Create("Gia công nguyên liệu", tpl);
        var live = Enumerable.Range(0, 40).Select(i => new KhoLanh.Core.GiaCong.GcLive($"TPC-VRHLBTNXECR0{3140 + i}IME1", "Tôm sú", "16/20", "IME", "HD25", "TG1.A.01.1.1", 1234 + i, 9 * (1234 + i))).ToList();
        gc.Save(p1, p1.Columns, KhoLanh.Core.GiaCong.GcNxt.RowsFromSrc(live, "nl", p1.Columns, DateTime.Today.AddDays(-12)).Select(r => (IReadOnlyList<string>)r).ToList());
    }
    main.Close();
    foreach (var win in (Environment.GetEnvironmentVariable("WINS") ?? "1366x768,1100x700").Split(','))
    {
        var wh = win.Split('x'); double w0 = double.Parse(wh[0]), h0 = double.Parse(wh[1]);
        var mw = new MainWindow { Width = w0, Height = h0, WindowState = WindowState.Normal }; mw.Show(); W(400);
        var fs = mw.GetVisualDescendants().OfType<KhoLanh.App.Controls.FillScroll>().First();
        // phần của control thật sự nhìn thấy theo chiều dọc (cắt theo khung cha + dải tên trang)
        void Look(string name)
        {
            nCheck++; var found = new List<string>();
            var band = mw.PageArea.TranslatePoint(new Point(0, 30), mw)!.Value.Y;
            foreach (var c in mw.PageHost.GetVisualDescendants().OfType<Control>())
            {
                if (c is not (Button or TextBox or ComboBox or CheckBox or CalendarDatePicker or TabItem) || !c.IsEffectivelyVisible || c.Bounds.Height < 8 || c.Bounds.Width < 4 || c.TemplatedParent is not null and not Avalonia.Controls.Presenters.ContentPresenter) continue;
                if (c.GetVisualAncestors().TakeWhile(a => a != fs).Any(a => a is ScrollViewer or KhoLanh.App.Controls.SheetGrid)) continue;   // khung cuộn riêng bên trong: cắt là bình thường
                if (c.TranslatePoint(new Point(0, 0), mw) is not { } p || p.X < -500) continue;
                double top = p.Y, bot = p.Y + c.Bounds.Height, ct = 0, cb = h0; string by = "";
                foreach (var a in c.GetVisualAncestors().OfType<Control>())
                {
                    if (!a.ClipToBounds || a.TranslatePoint(new Point(0, 0), mw) is not { } ap) continue;
                    if (ap.Y > ct) { ct = ap.Y; by = a.GetType().Name; } cb = Math.Min(cb, ap.Y + a.Bounds.Height);
                }
                var pageTab = c is TabItem && mw.PageTabs is { } pt && c.GetVisualAncestors().OfType<TabControl>().First() == pt;
                if (!pageTab && band > ct) { ct = band; by = "dải tên trang"; }
                if (pageTab && fs.Offset.Y > 0.5) continue;
                var cut = ct - top;
                var label = c is TextBox tb ? tb.PlaceholderText ?? tb.Text : c is Avalonia.Controls.Primitives.HeaderedContentControl hc ? hc.Header?.ToString() : KhoLanh.App.Controls.Icon.TextOf((c as ContentControl)?.Content) ?? c.GetType().Name;
                if (cut > 1.5) found.Add($"{c.GetType().Name} «{label}» khuất trên {cut:0.#}/{c.Bounds.Height:0} ({by})");
                else if (bot - cb > 1.5 && top < band + 60) found.Add($"{c.GetType().Name} «{label}» khuất dưới {bot - cb:0.#}/{c.Bounds.Height:0}");
            }
            if (Environment.GetEnvironmentVariable("KHUAT_ANH") == "2" && !name.Contains('+')) Snap(mw, $"m-{win}-{name}");
            if (found.Count == 0) return;
            bad.Add(win + " " + name);
            Console.WriteLine($"[KHUAT] {win} {name}: cuộn={fs.Offset.Y:0.#} thêm={fs.Extent.Height - fs.Viewport.Height:0.#} lềtrên={mw.PageHost.Margin.Top:0.#} · {found.Count} · " + string.Join(" ; ", found.Take(4)));
            if (Environment.GetEnvironmentVariable("KHUAT_ANH") != "0") Snap(mw, $"k-{win}-{name}");
        }
        void Focus1(string name)
        {
            var g = mw.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().FirstOrDefault(x => x.IsEffectivelyVisible && x.Bounds.Height > 20);
            if (g is null) return;
            g.Focus(); W(60); Look(name + "+bấm-bảng"); fs.Offset = default; W(20);
        }
        var seen = new HashSet<TabControl>();
        void Walk(string name, int depth)
        {
            Look(name); Focus1(name);
            mw.Width = w0 - 170; W(120); Look(name + "+hẹp"); mw.Width = w0; W(120); Look(name + "+rộng-lại");
            if (depth > 3) return;
            var tc = mw.PageHost.GetVisualDescendants().OfType<TabControl>().FirstOrDefault(x => x.IsEffectivelyVisible && !seen.Contains(x)); if (tc is null) return;
            seen.Add(tc); var start = tc.SelectedIndex;
            for (var t = 0; t < tc.ItemCount; t++)
            {
                if (t == start) { Walk($"{name}.{t}", depth + 1); continue; }
                try { tc.SelectedIndex = t; W(350); Walk($"{name}.{t}", depth + 1); } catch (Exception e) { Console.WriteLine($"  [{name}.{t}] lỗi: {e.Message}"); }
            }
            try { tc.SelectedIndex = start; W(200); Look(name + "+về-tab"); } catch { }
        }
        var keys = (Environment.GetEnvironmentVariable("SMALL_KEYS") ?? "lx,m6,m13,m1,m2,m7,m3sk,m1vtb,m8,m4,m5,m9,m9vt,m7ck,m3,m3dm,m10,m24cc,m25gc,m12,m11,m14,m15,ghichu,julian,m19,m21,m22,users,ketnoi,dongbo,capnhat,napgoc,hengio,audit,troly").Split(',');
        foreach (var k in keys)
            try { seen.Clear(); mw.Navigate(k); W(600); Walk(k, 0); mw.Navigate("lx"); W(150); mw.Navigate(k); W(400); Look(k + "+mở-lại"); }
            catch (Exception e) { Console.WriteLine($"  [{k}] lỗi: {e.Message}"); }
        mw.Close();
    }
    s.Lan.Dispose(); Console.WriteLine($"Xong (khuat474) — {nCheck} lượt kiểm, {(bad.Count == 0 ? "ĐẠT" : bad.Count + " chỗ bị khuất")}: {outDir}");
    if (bad.Count > 0) Environment.Exit(1); return;
}
// 1.448: thứ tự trang Kiểm kê › Danh sách trang (tên tự nhiên + tự xếp): SHOTS_ONLY=thutu448 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "thutu448")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[THUTU448] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var kkTpl = s.Entry.Templates().First(t => t.Id == "kiem-ke");
    foreach (var n in new[] { "NSX 10/12", "KHO 4 Z", "Kho 2 G", "DỜI VỊ TRÍ", "NSX 4/12", "KHO 2 E", "KHO 4 - K", "KHO 3 J", "KHO 2 Z", "NSX 9/12" })
        s.Entry.Create(n, kkTpl);
    s.Entry.ResetOrder();
    main.Navigate("m9"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = KiemKeView.TNhap; W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
    ev.FindControl<TabControl>("Tabs")!.SelectedIndex = 1; W(800);
    var pg = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    List<string> Names() => Enumerable.Range(0, pg.Model.RowCount).Select(r => pg.Model.Get(r, 0)).Where(x => x.Length > 0).ToList();
    var names = Names(); Console.WriteLine("[THUTU448] " + string.Join(" | ", names));
    int Ix(string n) => names.IndexOf(n);
    Check(Ix("DỜI VỊ TRÍ") < Ix("KHO 2 E") && Ix("KHO 2 E") < Ix("Kho 2 G") && Ix("Kho 2 G") < Ix("KHO 2 Z") && Ix("KHO 4 Z") < Ix("NSX 4/12") && Ix("NSX 9/12") < Ix("NSX 10/12"), "mặc định theo tên tự nhiên (NSX 9/12 trước NSX 10/12)");
    Snap(main, "448a-ten-tu-nhien");
    // chọn DỜI VỊ TRÍ, Alt+↓ 3 lần
    pg.Select(Ix("DỜI VỊ TRÍ"), 0);
    var mv = typeof(EntryView).GetMethod("MovePages", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
    for (var i = 0; i < 3; i++) { mv.Invoke(ev, new object[] { 1 }); W(200); }
    names = Names();
    Check(Ix("DỜI VỊ TRÍ") == 3 && s.Entry.Pages().Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).ToList().FindIndex(p => p.Name == "DỜI VỊ TRÍ") == 3, "Xuống 3 bậc → DỜI VỊ TRÍ đứng thứ 4, đã lưu");
    // kéo số dòng: NSX 10/12 lên đầu
    Check(pg.MoveRowTo(Ix("NSX 10/12"), 0), "kéo số dòng NSX 10/12 lên đầu");
    W(300); names = Names();
    Check(names.FirstOrDefault() == "NSX 10/12", "NSX 10/12 đứng đầu sau khi kéo");
    s.Entry.Create("KHO 2 H", kkTpl);
    typeof(EntryView).GetMethod("ReloadList", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(ev, new object?[] { null }); W(400);
    names = Names(); Console.WriteLine("[THUTU448] " + string.Join(" | ", names));
    Check(Ix("KHO 2 H") == Ix("Kho 2 G") + 1, "trang mới KHO 2 H tự chèn sau Kho 2 G");
    var ob = ev.FindControl<Button>("OrderButton")!;
    Check(ob.IsEffectivelyVisible, "nút «Thứ tự ▾» có trên thanh công cụ");
    ob.Flyout!.ShowAt(ob); W(300); SnapFlyout(main, ob, "448b-menu-thu-tu"); ob.Flyout.Hide(); W(100);
    s.Entry.ResetOrder();
    s.Lan.Dispose(); Console.WriteLine("Xong (thutu448): " + outDir); if (!ok) Environment.Exit(1); return;
}

// 1.451: bỏ ô Số lệnh → Tìm tổng hợp + lọc theo cột (SHOTS_ONLY=tim451). 1.446: «Chọn vị trí trên sơ đồ (F4)» › ô Số lệnh (tìm hàng nhập sau kiểm kê từ Tồn theo vị trí) + kiểu chọn «2. Danh sách vị trí» + «Chọn tất cả»: SHOTS_ONLY=solenh446 (tự kiểm, thoát mã 1)
// (thay cảnh nhapsau389 / nhapsau445 của cửa sổ F6 đã bỏ)
// 1.452: SHOTS_ONLY=dc452 — cột đối chiếu (Đặc tính · Hợp đồng · Lô · Ngày nhập · Loại nhập) ở «Chọn dòng xuất» + «Chờ xử lý» của Kiểm kê
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dc452")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[DC452] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    if (s.KiemKe.Locked) s.KiemKe.MoChot("demo");
    var kkp = s.Entry.Pages(false).Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).First(x => x.Rows > 0);
    Console.WriteLine("[DC452] trang " + kkp.Name + ": " + string.Join(" | ", kkp.Columns.Select(c => c.Header)));
    var pc = KhoLanh.Core.KiemKe.KiemKeCore.PageCols(kkp.Columns.Select(c => c.Header));
    var rws = s.Entry.LoadWithColors(kkp); var mc = KhoLanh.Core.Entry.XuatKk.MaCol(kkp.Columns);
    var n = 0;
    for (var i = 0; i < rws.Count; i++)
    {
        if (mc < 0 || rws[i][mc].Trim().Length == 0) continue;
        if (pc.TryGetValue("lo", out var lc) && n < 60) rws[i][lc] = $"5RO-0102{n % 3 + 8:00} NSX/{n + 1}/C1/";
        if (pc.TryGetValue("dt", out var dc) && n < 60) rws[i][dc] = n % 2 == 0 ? "IME" : "IMF";
        if (pc.TryGetValue("hd", out var hc) && rws[i][hc].Trim().Length == 0) rws[i][hc] = $"HD{25 + n % 3}/2026";
        // 1.518: 3 dòng đầu đã xuất hết, dòng 4 xuất 1 kiện (còn lại chọn được)
        var xq = KhoLanh.Core.Entry.EntryRules.XuatQtyCol(kkp.Columns); var nxc = KhoLanh.Core.Entry.XuatKk.NgayCol(kkp.Columns); var slc = kkp.Columns.FindIndex(c => c.Header.Trim() == "Số lượng");
        if (n < 4 && xq >= 0 && nxc >= 0 && slc >= 0) { rws[i][xq] = n < 3 ? rws[i][slc] : "1"; rws[i][nxc] = $"0{n + 3}/12/2026"; }
        n++;
    }
    s.Entry.Save(kkp, kkp.Columns, rws.Select(r => (IReadOnlyList<string>)r).ToList());
    var ro = new System.Text.Json.Nodes.JsonArray();
    for (var k = 8; k <= 10; k++) ro.Add(new System.Text.Json.Nodes.JsonObject { ["Số lệnh"] = $"5RO-0102{k:00}", ["Ngày nhập"] = $"2026-12-0{k - 6}", ["Loại nhập"] = k == 9 ? "Nhập chuyển nội bộ" : "Nhập sản xuất" });
    s.Lan.Write(KhoLanh.Core.ViTri.ViTriService.Db, new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { [KhoLanh.Core.ViTri.NgayNhapRo.Sheet] = ro });
    main.Navigate("m3"); main.Navigate("m9"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = KiemKeView.TXuat; W(1200);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    var task = kv.XuatPickForTest(); W(1500);
    var pw = kv.XuatPickerWindow;
    Check(pw is not null, "mở cửa sổ Chọn dòng xuất");
    if (pw is not null)
    {
        var pg = pw.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        var hs = pg.Model.Columns.Select(c => c.Header).ToList();
        Console.WriteLine("[DC452] cột: " + string.Join(" | ", hs));
        Check(hs.SequenceEqual(new[] { "Vị trí", "Mã hàng", "Size", "Ngày xuất", "Đặc tính", "Hợp đồng", "Lô", "Ngày nhập", "Loại nhập", "Số lượng", "Net(kg)", "SL hạ chờ" }), "đủ 5 cột đối chiếu, SL hạ chờ ở cuối");
        Check(pg.CheckCol == 11, "ô tích điền cột SL hạ chờ");
        var coNx = Enumerable.Range(0, pg.Model.RowCount).Where(r => pg.Model.Get(r, 3).Length > 0).ToList();
        Check(new[] { "03/12/2026", "04/12/2026", "05/12/2026" }.All(d => coNx.Any(r => pg.Model.Get(r, 3) == d && pg.RowLocked?.Invoke(r) == true)), $"1.518 dòng đã xuất hết có Ngày xuất ({coNx.Count} dòng có ngày)");
        Check(coNx.Any(r => pg.Model.Get(r, 3) == "06/12/2026"), "1.518 dòng xuất một phần có Ngày xuất");
        Check(Enumerable.Range(0, pg.Model.RowCount).Any(r => pg.RowLocked?.Invoke(r) != true && pg.Model.Get(r, 3).Length == 0), "1.518 dòng chưa xuất để trống Ngày xuất");
        var withNn = Enumerable.Range(0, pg.Model.RowCount).Count(r => pg.Model.Get(r, 7).Length > 0);
        Console.WriteLine($"[DC452] {withNn}/{pg.Model.RowCount} dòng có Ngày nhập");
        Console.WriteLine($"[DC452] (thông tin) RO đã nạp: {s.Entry.DcNguon().Ro.Count} · lô mẫu: " + string.Join(", ", Enumerable.Range(0, Math.Min(pg.Model.RowCount, 400)).Select(r => pg.Model.Get(r, 6)).Where(x => x.Length > 0).Distinct().Take(5)) + $" · đã sửa {n} dòng");
        Check(!pc.ContainsKey("lo") || withNn > 0, "Ngày nhập theo số RO");
        var r0 = Enumerable.Range(0, pg.Model.RowCount).FirstOrDefault(i => pg.RowLocked?.Invoke(i) != true && pg.Model.Get(i, 7).Length > 0, -1);
        if (r0 >= 0) { pg.SetChecked(Enumerable.Range(r0, pg.Model.RowCount - r0).Where(i => pg.RowLocked?.Invoke(i) != true).Take(3), true); pg.Select(Math.Min(pg.Model.RowCount - 1, r0 + 25), 0); W(200); pg.Select(r0, 0); }
        W(300);
        Snap(pw, "452a-chon-dong-xuat-doi-chieu");
        pw.Width = 1066; pw.Height = 566; W(300); if (coNx.Count > 0) pg.Select(coNx[0], 1); W(200); Snap(pw, "518-chon-dong-xuat-ngay-xuat");
        var go = pw.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith("Đưa"));
        go.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        for (var i = 0; i < 80 && !task.IsCompleted; i++) { Thread.Sleep(50); Pump(); }
        W(1200);
        var chg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First();
        var ch = chg.Model.Columns.Select(c => c.Header).ToList();
        Console.WriteLine("[DC452] Chờ xử lý cột: " + string.Join(" | ", ch) + $" · {chg.Model.RowCount} dòng");
        Check(ch.Contains("Đặc tính") && ch.Contains("Hợp đồng") && ch.Contains("Ngày nhập") && ch.Contains("Loại nhập") && chg.Model.RowCount >= 1, "Chờ xử lý có cột đối chiếu");
        Check(chg.Model.RowCount >= 1 && chg.Model.Get(0, ch.IndexOf("Ngày nhập")).Length > 0, "Chờ xử lý: Ngày nhập có giá trị");
        Snap(main, "452b-cho-xu-ly-doi-chieu");
        Check(!main.PageHost.GetVisualDescendants().OfType<TextBlock>().Any(t => t.IsEffectivelyVisible && t.Text is "Khoảng xuất" or "Tệp Excel gồm") && chg.Bounds.Width > kv.Bounds.Width - 60, $"1.519 bỏ khung Khoảng xuất, bảng hết bề ngang ({chg.Bounds.Width:0}/{kv.Bounds.Width:0})");
        {   // 1.502: hộp «Xác nhận đã xuất» — tích dòng = hết số chờ, sửa tay giữ nguyên, bỏ nút Hết / ½
            chg.SetChecked(Enumerable.Range(0, chg.Model.RowCount), true); W(200);
            main.PageHost.GetVisualDescendants().OfType<Button>().First(b => (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").StartsWith("Xác nhận xuất")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(1500);
            var dlg = kv.ChoDialog; Check(dlg is not null, "1.502 mở hộp Xác nhận đã xuất");
            if (dlg is not null)
            {
                var dg = dlg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(); var gm = dg.Model; var cnt = gm.RowCount;
                var btns = dlg.GetVisualDescendants().OfType<Button>().Select(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").ToList();
                Check(cnt >= 2 && !btns.Any(b => b.StartsWith("Hết") || b.StartsWith("½")), $"1.502 không còn nút Hết / ½ ({cnt} dòng chờ)");
                Button Go() => dlg.GetVisualDescendants().OfType<Button>().First(b => (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").StartsWith("Xác nhận xuất"));
                Check(Enumerable.Range(0, cnt).All(r => gm.Get(r, 3) == "") && !Go().IsEnabled, "1.502 mở ra ô Thực xuất trống");
                double So(int r, int c) => KhoLanh.App.Ui.TryParseNumber(gm.Get(r, c), out var v) ? v : 0;
                dg.SetChecked(new[] { 0 }, true); W(100);
                Check(So(0, 3) > 0 && So(0, 3) == So(0, 2) && So(1, 3) == 0 && Go().IsEnabled, "1.502 tích 1 dòng = hết số chờ của dòng đó");
                gm.Set(0, 3, "1"); W(100);
                dg.SetChecked(Enumerable.Range(0, cnt), true); W(100);
                Check(gm.Get(0, 3) == "1" && Enumerable.Range(1, cnt - 1).All(r => So(r, 3) == So(r, 2)), "1.502 tích hết: số đã sửa tay giữ nguyên");
                Snap(dlg, "502-tich-la-het-so-luong");
                dg.SetChecked(new[] { 1 }, false); W(100);
                Check(gm.Get(1, 3) == "", "1.502 bỏ tích = xóa số");
                dlg.Close(); W(200);
            }
        }
    }
    Console.WriteLine(ok ? "[DC452] TẤT CẢ ĐẠT" : "[DC452] CÓ MỤC HỎNG");
    if (!ok) Environment.ExitCode = 1;
    return;
}
// 1.509: SHOTS_ONLY=xk509 — Đối chiếu hàng ngày: liên kết file Xuất kiểm, xem trước rồi ghi
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "xk509")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[XK509] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    KhoLanh.Core.DoiChieu.XuatKiem.Group G(int d, string ma, double sl, double tl, string size) => new() { Ngay = $"2026-11-{d:00}", Ma = ma, Ten = "Tôm PD luộc đông IQF " + size, Sl = sl, Tlg = tl, Net = sl * tl, Size = size, Hopdong = "26.10.044", NDong = 1 };
    KhoLanh.Core.DoiChieu.XuatKiem.Result R(params KhoLanh.Core.DoiChieu.XuatKiem.Group[] g) => new() { Ok = true, Groups = g.ToList(), NRows = g.Length, NKiem = g.Length, TotSl = g.Sum(x => x.Sl), TotNet = g.Sum(x => x.Net) };
    const string m1 = "VTOTICEGIDR00G150CAO1", m2 = "VNTOVCPEMGR00G125EAN1", m3 = "VCPDICEEFXF205160HIH1";
    var xk = Path.Combine(data, "XK.T11.xlsx"); KhoLanh.Core.DoiChieu.XuatKiem.Export(R(G(17, m1, 2, 3.6, "15gr"), G(18, m2, 12, 5, "12.5gr")), xk);
    main.Width = 1366; main.Height = 768; main.Navigate("m5"); W(1200);
    var v = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DoiChieuView>().First();
    var tabs = (TabControl)typeof(KhoLanh.App.Views.DoiChieuView).GetField("_tabs", bf)!.GetValue(v)!;
    void Goi(string m) => typeof(KhoLanh.App.Views.DoiChieuView).GetMethod(m, bf)!.Invoke(v, null);
    bool Co(string t) => v.GetVisualDescendants().OfType<TextBlock>().Any(x => x.IsEffectivelyVisible && (x.Text ?? "").Contains(t));
    tabs.SelectedIndex = 2; W(400);
    Check(Co("Xuất kiểm  (app ghi thẳng") && Co("Chưa liên kết. Chưa có file"), "có mục Xuất kiểm, chưa liên kết");
    s.DoiChieu.LinkFile("kho3", xk); Goi("RenderAll"); W(400);
    Check(Co("2 dòng có mã"), "liên kết xong đọc được 2 dòng"); 
    ((ScrollViewer)((TabItem)tabs.Items[2]!).Content!).Offset = new Avalonia.Vector(0, 260); W(300);
    Snap(main, "509a-lien-ket-xuat-kiem");
    var res = R(G(17, m1, 2, 3.6, "15gr"), G(18, m2, 15, 5, "12.5gr"), G(20, m3, 20, 10, "51/60"));
    typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xk", bf)!.SetValue(v, res); typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xkFile", bf)!.SetValue(v, "Nhap xuat chi tiet.xlsx");
    {   // 1.528: đã liên kết → tab Xuất kiểm tự hiện danh sách trong file, không cần chọn file gốc
        tabs.SelectedIndex = 1; W(500);
        var xg = (KhoLanh.App.Controls.SheetGrid)typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xkg", bf)!.GetValue(v)!;
        Check(xg.Model.RowCount == 2 && xg.Model.Get(0, 2) == m1 && Co("File đã liên kết: XK.T11.xlsx"), "tab Xuất kiểm tự mở danh sách file đã liên kết"); Snap(main, "528a-xem-file-lien-ket");
        var r2 = (RadioButton)typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xkR2", bf)!.GetValue(v)!; r2.IsChecked = true; W(300);
        Check(xg.Model.RowCount == 3, "bấm «File gốc» → bảng file gốc");
        Goi("RenderAll"); W(200); Check(xg.Model.RowCount == 3, "vẽ lại vẫn giữ chế độ đang xem");
    }
    tabs.SelectedIndex = 1; W(500); Snap(main, "509b-tab-xuat-kiem");
    var t = (Task<bool>)typeof(KhoLanh.App.Views.DoiChieuView).GetMethod("GhiKiem", bf)!.Invoke(v, new object[] { res, "Nhap xuat chi tiet.xlsx" })!; W(900);
    var dlg = main.OwnedWindows.LastOrDefault(); Check(dlg is not null, "mở hộp xem trước");
    if (dlg is not null)
    {
        Snap(dlg, "509c-xem-truoc");
        var cbs = dlg.GetVisualDescendants().OfType<CheckBox>().Where(x => x.Content is null).ToList(); Check(cbs.Count == 2, "2 ngày ghi được, ngày giống không có ô tích"); foreach (var c in cbs) c.IsChecked = true; W(100);
        dlg.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("primary")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(1200);
    }
    Check(t.IsCompleted && t.Result && s.DoiChieu.KhoHas(3, "2026-11-20", m3) == 20 && s.DoiChieu.KhoHas(3, "2026-11-18", m2) == 15, "đã ghi vào file Excel Xuất kiểm");
    Snap(main, "509d-da-ghi"); tabs.SelectedIndex = 3; W(300); Snap(main, "509e-lich-su");
    {   // 1.521: đổi tên trong bảng rồi «Ghi vào file» — số giống hết vẫn ghi được tên
        tabs.SelectedIndex = 1; W(300);
        foreach (var g in res.Groups) { g.Ten = "Tôm TCT PTO tẩm bột (An An), IQF, Chính, Có HC, EU, " + g.Size; g.NDong = 2; }
        var rn = (HashSet<string>)typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xkRenamed", bf)!.GetValue(v)!; foreach (var g in res.Groups) rn.Add(g.Ngay + "|" + g.Ma); Goi("XkRender"); W(400);
        var t2 = (Task<bool>)typeof(KhoLanh.App.Views.DoiChieuView).GetMethod("GhiKiem", bf)!.Invoke(v, new object[] { res, "Nhap xuat chi tiet.xlsx" })!; W(900);
        var dt2 = main.OwnedWindows.LastOrDefault(); Check(dt2?.Title == "Ghi tên hàng vào file Xuất kiểm", "số giống hết → mở thẳng hộp ghi tên hàng");
        if (dt2 is not null) { Snap(dt2, "521a-ghi-ten"); dt2.GetVisualDescendants().OfType<Button>().First(b => b.Classes.Contains("primary")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(1200); }
        Check(t2.IsCompleted && t2.Result && s.DoiChieu.P3.Kho!.Res.Rows.All(x => x.Ten.StartsWith("Tôm TCT PTO")), "tên mới đã nằm trong file Excel");
        Snap(main, "521b-tab-xuat-kiem");
    }
    {   // file gốc chung có đủ 3 loại → hộp xem trước 3 cột
        var gp = Path.Combine(data, "goc-3-loai.xlsx");
        using (var wb = new ClosedXML.Excel.XLWorkbook())
        {
            var ws = wb.AddWorksheet("S"); var h = new[] { "Ngày chứng từ", "Mã hàng", "Tên hàng", "Số lượng", "Net", "Loại chứng từ", "Hợp đồng" }; for (var i = 0; i < h.Length; i++) ws.Cell(1, i + 1).Value = h[i];
            var r = 2; foreach (var d in new[] { 18, 20, 21 }) foreach (var (ma, loai) in new[] { (m1, "Xuất thay bao bì"), (m2, "Xuất xả"), (m3, "Xuất kiểm hàng") })
            { ws.Cell(r, 1).Value = new DateTime(2026, 11, d); ws.Cell(r, 2).Value = ma; ws.Cell(r, 3).Value = "Tôm"; ws.Cell(r, 4).Value = 1200 + d; ws.Cell(r, 5).Value = (1200 + d) * 10; ws.Cell(r, 6).Value = loai; ws.Cell(r, 7).Value = "26.10.044"; r++; }
            wb.SaveAs(gp);
        }
        var goc = s.DoiChieu.ReadGoc(gp); Check(goc.CoKiem && goc.KiemLoi.Length == 0 && goc.NKiem == 3, "file gốc chung tách được phần Xuất kiểm");
        var dt = typeof(KhoLanh.App.Views.DoiChieuView).GetNestedType("GocDialog", System.Reflection.BindingFlags.NonPublic)!;
        var w3 = (Window)Activator.CreateInstance(dt, goc)!; w3.Show(main); W(500); Snap(w3, "509f-file-goc-3-loai"); w3.Close();
    }
    Console.WriteLine(ok ? "[XK509] TẤT CẢ ĐẠT" : "[XK509] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.531: SHOTS_ONLY=ton531 — cột «Tồn» ở Danh sách trang: bấm công tắc thật, Tồn kiểm kê bỏ trang tắt, Xuất kiểm kê / Số liệu tổng hợp vẫn đủ
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ton531")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[TON531] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    if (s.KiemKe.Locked) s.KiemKe.MoChot("demo");
    main.Width = 1366; main.Height = 768; main.Navigate("m9"); W(900);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    T F<T>(string n) => (T)typeof(KiemKeView).GetField(n, bf)!.GetValue(kv)!;
    var tabs = F<TabControl>("_tabs"); var tg = F<KhoLanh.App.Controls.SheetGrid>("_tng"); var cap = F<TextBlock>("_tnCap"); var tatT = F<TextBlock>("_tnTatText");
    tabs.SelectedIndex = KiemKeView.TTon; W(1500);
    int tong = tg.Model.RowCount; Check(tong > 0 && !tatT.IsEffectivelyVisible, $"mặc định mở: {tong} dòng, không có dòng báo trang tắt");
    tabs.SelectedIndex = KiemKeView.TNhap; W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
    ev.FindControl<TabControl>("Tabs")!.SelectedIndex = 1; W(800);
    var pg = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    Check(pg.Model.Columns[1].Header == "Tồn" && Enumerable.Range(0, pg.Model.RowCount).All(r => pg.Model.Get(r, 1) == "Mở"), "cột «Tồn» sau Tên trang, mọi trang đang Mở");
    void Bam(int row, int lan = 1)
    {
        double x = pg.RowHeadW + pg.Model.Columns[0].Width + 45, y = pg.TopH + (row - pg.TopRow + 0.5) * pg.RH; var at = pg.TranslatePoint(new Avalonia.Point(x, y), main)!.Value;
        for (var i = 0; i < lan; i++) { main.MouseMove(at); main.MouseDown(at, Avalonia.Input.MouseButton.Left); main.MouseUp(at, Avalonia.Input.MouseButton.Left); W(60); }
        W(400);
    }
    var pages = s.Entry.Pages().Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).ToList();
    var ix = Enumerable.Range(0, pages.Count).First(i => pages[i].Rows > 3); var ten = pages[ix].Name;
    var moTrang = pg.Selection.R1;
    Bam(ix);
    Check(s.Entry.Pages().Single(p => p.Id == pages[ix].Id).TonTat && pg.Model.Get(ix, 1) == "Tắt", $"bấm công tắc → «{ten}» tắt");
    Check(ev.FindControl<TabControl>("Tabs")!.SelectedIndex == 1 && pg.Selection.R1 == moTrang, "bấm công tắc không mở / đổi trang đang chọn");
    Bam(ix, 2);
    Check(s.Entry.Pages().Single(p => p.Id == pages[ix].Id).TonTat && ev.FindControl<TabControl>("Tabs")!.SelectedIndex == 1, "bấm nhanh 2 lần = mở rồi tắt, không nhảy sang bảng nhập");
    var yBang = pg.TranslatePoint(default, main)!.Value.Y; Bam(ix); Check(Math.Abs(pg.TranslatePoint(default, main)!.Value.Y - yBang) < 0.5, "bấm công tắc không làm bảng xê dịch"); Bam(ix);
    Snap(main, "531a-cot-ton");
    var tb = ev.FindControl<Button>("TonButton")!; pg.SetChecked(new[] { 0 }, true); W(200);
    tb.Flyout!.ShowAt(tb); W(300); SnapFlyout(main, tb, "531b-menu-ton"); tb.Flyout.Hide(); pg.SetChecked(new[] { 0 }, false); W(100);
    tabs.SelectedIndex = KiemKeView.TTon; W(1500);
    var src = F<List<(string PageId, int Row)>>("_tnSrc");
    Check(tg.Model.RowCount < tong && tg.Model.RowCount > 0 && src.All(x => x.PageId != pages[ix].Id), $"Tồn kiểm kê còn {tg.Model.RowCount} / {tong} dòng: {cap.Text}");
    Check(tatT.IsEffectivelyVisible && tatT.Text!.Contains(ten), tatT.Text ?? "");
    Check(F<List<KhoLanh.Core.Entry.EntryService.PageInfo>>("_xtPages").Any(p => p.Id == pages[ix].Id) && s.KiemKe.Pages.Any(p => p.Id == pages[ix].Id), "Xuất kiểm kê và Số liệu tổng hợp vẫn có trang này");
    Snap(main, "531c-ton-kiem-ke");
    typeof(EntryView).GetMethod("MoTrangTat", bf)!.Invoke(ev, null); tabs.SelectedIndex = KiemKeView.TNhap; W(600);
    Check(pg.Model.RowCount == 1 && pg.Model.Get(0, 0) == ten, "«Xem trang tắt» chỉ hiện trang tắt");
    Bam(0);
    Check(pg.Model.RowCount == pages.Count && s.Entry.Pages().All(p => !p.TonTat), "mở lại trang cuối cùng đang tắt → hiện lại đủ danh sách");
    tabs.SelectedIndex = KiemKeView.TTon; W(1500);
    Check(tg.Model.RowCount == tong && !tatT.IsEffectivelyVisible, "mở lại → đủ dòng như cũ");
    Console.WriteLine(ok ? "[TON531] TẤT CẢ ĐẠT" : "[TON531] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.539: SHOTS_ONLY=in539 — Tồn kiểm kê › Xuất Excel › bản in kiểm tra, mã rút gọn
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "in539")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[IN539] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    main.Width = 1366; main.Height = 768; main.Navigate("m9"); W(900);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    object? F(string n) => typeof(KiemKeView).GetField(n, bf)!.GetValue(kv);
    object? M(string n, params object[] a) => typeof(KiemKeView).GetMethod(n, bf)!.Invoke(kv, a);
    ((TabControl)F("_tabs")!).SelectedIndex = KiemKeView.TTon; W(1500);
    var tg = (KhoLanh.App.Controls.SheetGrid)F("_tng")!; var nut = (Button)F("_tnBtnXls")!;
    nut.Flyout!.ShowAt(nut); W(500); Snap(main, "539a-menu-xuat"); nut.Flyout.Hide(); W(200);
    var het = (List<KhoLanh.Core.KiemKe.TonKkIn.Dong>)M("TonInDong")!;
    Check(het.Count == tg.Model.RowCount && het.Count > 0, $"không lọc: đủ {het.Count} dòng");
    var fx = Path.Combine(outDir, "539-ban-in.xlsx");
    ((Func<Task>)M("TonInGhi", fx, het, DateTime.Today, "")!)().GetAwaiter().GetResult();
    using (var wb = new ClosedXML.Excel.XLWorkbook(fx))
    {
        var ws = wb.Worksheet(1); var ten = Enumerable.Range(4, het.Count).Select(r => ws.Cell(r, 2).GetString()).ToList();
        Check(ten.Any(t => t.Length is > 0 and < 15), "có mã rút gọn: " + string.Join(" | ", ten.Distinct().Take(8)));
        Check(ws.Cell(4 + het.Count, 4).GetDouble() == het.Sum(d => double.TryParse(d.ConLai, out var v) ? v : 0), "tổng còn lại khớp");
    }
    var ma = het.First(d => d.Ma.Length > 0).Ma; tg.SetFilter(1, ma, null, false); W(400);
    var loc = (List<KhoLanh.Core.KiemKe.TonKkIn.Dong>)M("TonInDong")!;
    Check(loc.Count > 0 && loc.Count < het.Count && loc.All(d => d.Ma == ma), $"lọc cột Mã hàng: {loc.Count} dòng");
    Console.WriteLine(ok ? "[IN539] TẤT CẢ ĐẠT" : "[IN539] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.540: SHOTS_ONLY=tlt540 — In chứng từ kho › ⋯ › Thiết lập trang in (chỉnh tay lề / tỷ lệ, lưu theo máy). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "tlt540")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[TLT540] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    main.Width = 1366; main.Height = 768; main.Navigate("m12"); W(1200);
    var cv = main.PageHost.GetVisualDescendants().OfType<ChungTuView>().First();
    var gm = (KhoLanh.Core.Grid.GridModel)typeof(ChungTuView).GetField("_gm", bf)!.GetValue(cv)!;
    Check(gm.RowCount > 0 && !gm.Get(0, 2).Contains("chỉnh tay"), "lúc đầu tự thu gọn: " + gm.Get(0, 2));
    _ = (Task)typeof(ChungTuView).GetMethod("PageSetupDialog", bf)!.Invoke(cv, null)!;
    Window? d = null; for (var i = 0; i < 60 && main.OwnedWindows.Count == 0; i++) W(30); d = main.OwnedWindows.LastOrDefault();
    Check(d is not null && d.Title == "Thiết lập trang in", "mở hộp Thiết lập trang in");
    if (d is null) { s.Lan.Dispose(); Environment.Exit(1); }
    W(300); Snap(d!, "540a-thiet-lap-trang-tu-dong");
    var tay = d!.GetVisualDescendants().OfType<RadioButton>().First(r => (r.Content as string)?.StartsWith("Chỉnh tay") == true);
    tay.IsChecked = true; W(200);
    var nums = d.GetVisualDescendants().OfType<NumericUpDown>().ToList();
    Check(nums.Count == 3 && nums.All(n => n.IsEffectivelyEnabled), "chọn Chỉnh tay → mở 3 ô lề / tỷ lệ");
    nums[0].Value = 8; nums[1].Value = 7; nums[2].Value = 95; W(300);
    Snap(d, "540b-thiet-lap-trang-chinh-tay");
    d.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string) == "Lưu").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(800);
    var saved = KhoLanh.Core.ChungTu.ThietLapTrang.Load(s.Settings);
    Check(saved.Tay && saved.LeTren == 8 && saved.LeTrai == 7 && saved.TyLe == 95, $"đã lưu theo máy: {saved.MoTa}");
    Check(gm.Get(0, 2).Contains("chỉnh tay"), "cột Số trang in ghi (chỉnh tay): " + gm.Get(0, 2));
    Snap(main, "540c-danh-sach-chinh-tay");
    Console.WriteLine(ok ? "[TLT540] TẤT CẢ ĐẠT" : "[TLT540] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.541: SHOTS_ONLY=cho541 — Tổng quan › thẻ «Chỗ trống trong kho» + bảng theo khu. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cho541")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[CHO541] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    main.Width = 1366; main.Height = 768; main.Navigate("lx"); W(2500);
    var tq = main.PageHost.GetVisualDescendants().OfType<TongQuanView>().First();
    var kq = (KhoLanh.Core.SoDo.ChoTrong.KetQua?)typeof(TongQuanView).GetField("_choKq", bf)!.GetValue(tq);
    var card = (StackPanel)typeof(TongQuanView).GetField("_cho", bf)!.GetValue(tq)!;
    s.SoDo.Load(); var tk = KhoLanh.Core.SoDo.ChoTrong.Tinh(s.SoDo.B);
    Check(kq is { Co: true } && card.IsVisible, $"thẻ hiện: còn {kq?.Tong.ChoCon} / {kq?.Tong.SucChua} chỗ pallet, {kq?.Tong.TangTrong} tầng trống, {kq?.Tong.TangVuot} tầng vượt");
    Check(kq is not null && kq.Tong == tk.Tong, "số trên thẻ khớp Sơ đồ kho");
    Check(kq is not null && kq.Tong.ChoCon == kq.Khu.Sum(d => d.ChoCon) && kq.Kho.Count == kq.Khu.Select(d => d.Kho).Distinct().Count(), "cộng theo khu = cộng theo kho");
    Snap(main, "541a-tong-quan-cho-trong");
    _ = (Task)typeof(TongQuanView).GetMethod("ChoTrongDialog", bf)!.Invoke(tq, null)!;
    Window? d = null; for (var i = 0; i < 60 && main.OwnedWindows.Count == 0; i++) W(30); d = main.OwnedWindows.LastOrDefault();
    Check(d is not null && d.Title.StartsWith("Chỗ trống theo khu"), "mở bảng Chỗ trống theo khu");
    if (d is not null) { W(400); Snap(d, "541b-cho-trong-theo-khu"); d.Close(); W(200); }
    // tài khoản không có quyền Sơ đồ kho: thẻ ẩn
    typeof(TongQuanView).GetField("_choKq", bf)!.SetValue(tq, null); typeof(TongQuanView).GetMethod("PaintCho", bf)!.Invoke(tq, null);
    Check(!card.IsVisible, "không có số liệu sơ đồ → ẩn thẻ");
    Console.WriteLine(ok ? "[CHO541] TẤT CẢ ĐẠT" : "[CHO541] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.542: SHOTS_ONLY=cot542 — Nhập kiểm kê: «Thứ tự cột của tôi…» (theo tài khoản, trang lưu giữ thứ tự chung), chiều cao dòng nhớ theo tài khoản, hộp «Định dạng ô…». Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "cot542")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[COT542] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    if (s.KiemKe.Locked) s.KiemKe.MoChot("demo");
    main.Width = 1366; main.Height = 768; main.Navigate("m9"); W(900);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    var tabs = (TabControl)typeof(KiemKeView).GetField("_tabs", bf)!.GetValue(kv)!;
    tabs.SelectedIndex = KiemKeView.TNhap; W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
    var svc = (KhoLanh.Core.Entry.EntryService)typeof(EntryView).GetProperty("Svc", bf | System.Reflection.BindingFlags.Public)!.GetValue(ev)!;
    var grid = (KhoLanh.App.Controls.SheetGrid)typeof(EntryView).GetField("_grid", bf)!.GetValue(ev)!;
    var page = svc.Pages().Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).First(p => p.Rows > 3);
    _ = ev.OpenPageById(page.Id); W(1500);
    var truoc = grid.Model.Columns.Where(c => c.Key != KhoLanh.Core.Entry.EntryService.ColorKey).Select(c => c.Header).ToList();
    Window? Dlg(string title) { for (var i = 0; i < 80 && !main.OwnedWindows.Any(w => w.Title == title); i++) W(30); return main.OwnedWindows.LastOrDefault(w => w.Title == title); }
    void Bam(Window w, string text) { var b = w.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == text); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(150); }
    // 1) thứ tự cột riêng
    _ = (Task)typeof(EntryView).GetMethod("ThuTuCotDialog", bf)!.Invoke(ev, null)!;
    var d = Dlg("Thứ tự cột của tôi");
    Check(d is not null, "mở hộp «Thứ tự cột của tôi»");
    var iMa = truoc.FindIndex(h => h.Trim().Equals("Mã hàng", StringComparison.OrdinalIgnoreCase));
    if (d is not null)
    {
        var lb = d.GetVisualDescendants().OfType<ListBox>().First();
        lb.SelectedIndex = iMa; W(100); Bam(d, "Lên đầu");
        W(300); Snap(d, "542a-thu-tu-cot-cua-toi");
        Bam(d, "Lưu"); W(600);
    }
    var sau = grid.Model.Columns.Where(c => c.Key != KhoLanh.Core.Entry.EntryService.ColorKey).Select(c => c.Header).ToList();
    Check(iMa > 0 && sau[0] == truoc[iMa] && sau.Count == truoc.Count, $"«{truoc[iMa]}» lên đầu bảng: {string.Join(" · ", sau.Take(5))}");
    var luu = KhoLanh.Core.Entry.ThuTuCot.Doc(s.UserPrefs.Get(s.Session.Username, KhoLanh.Core.Entry.ThuTuCot.Khoa(svc.TenModule, page.Template)));
    Check(luu.Count == truoc.Count && luu[0] == truoc[iMa], "lưu theo tài khoản (UserPrefs bocuc.cot:…)");
    Check(svc.Pages().Single(p => p.Id == page.Id).Columns.Select(c => c.Header).SequenceEqual(truoc), "trang lưu vẫn giữ thứ tự chung");
    // sửa 1 ô ở cột đầu (đang là Mã hàng) rồi lưu → dữ liệu vào đúng cột Mã hàng của trang
    var cuMa = grid.Model.Get(0, 0);
    var tenCol = sau.FindIndex(h => h.Trim().Equals("Ghi chú", StringComparison.OrdinalIgnoreCase));
    if (tenCol < 0) tenCol = sau.Count - 1;
    grid.Model.SetCells(new List<(int, int, string)> { (1, tenCol, "thử 542") }, force: true); W(100);
    _ = (Task<bool>)typeof(EntryView).GetMethod("SaveAsync", bf)!.Invoke(ev, new object[] { true })!; W(1500);
    var moi = svc.Pages().Single(p => p.Id == page.Id);
    var rows = svc.LoadWithColors(moi);
    var goc = truoc.IndexOf(sau[tenCol]);
    Check(moi.Columns.Select(c => c.Header).SequenceEqual(truoc) && rows.Count > 1 && rows[1][goc] == "thử 542" && rows[0][iMa] == cuMa, $"lưu xong: «thử 542» nằm ở cột «{truoc[goc]}» của trang, Mã hàng dòng 1 giữ nguyên");
    W(300); Snap(main, "542b-bang-theo-thu-tu-rieng");
    // 2) chiều cao dòng theo tài khoản
    grid.RowHeightOverride = 40; W(100); var dem = s.UserPrefs.Get(s.Session.Username, KhoLanh.Core.Entry.ThuTuCot.KhoaCaoDong(svc.TenModule));
    Check(dem != "40", "đặt bằng code (đang kéo) chưa lưu");
    typeof(KhoLanh.App.Controls.SheetGrid).GetMethod("NoteRowHeightChanged", bf)!.Invoke(grid, null); W(100);
    Check(s.UserPrefs.Get(s.Session.Username, KhoLanh.Core.Entry.ThuTuCot.KhoaCaoDong(svc.TenModule)) == "40", "chiều cao dòng 40 lưu theo tài khoản");
    grid.RowHeightOverride = double.NaN; typeof(KhoLanh.App.Controls.SheetGrid).GetMethod("NoteRowHeightChanged", bf)!.Invoke(grid, null); W(100);
    Check(s.UserPrefs.Get(s.Session.Username, KhoLanh.Core.Entry.ThuTuCot.KhoaCaoDong(svc.TenModule)) == "", "về mặc định → xóa");
    // 3) Định dạng ô
    grid.Select(2, 1); grid.Select(4, 3, extend: true); W(200);
    var fmt = typeof(EntryView).GetField("_fmt", bf)!.GetValue(ev)!;
    _ = (Task)fmt.GetType().GetMethod("FormatDialog", bf)!.Invoke(fmt, null)!;
    var f = Dlg("Định dạng ô");
    Check(f is not null, "mở hộp «Định dạng ô»");
    if (f is not null)
    {
        f.GetVisualDescendants().OfType<CheckBox>().First(c => c.Content as string == "Đậm").IsChecked = true;
        var vang = f.GetVisualDescendants().OfType<Button>().First(b => ToolTip.GetTip(b) as string == "Vàng");
        vang.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        var doChu = f.GetVisualDescendants().OfType<Button>().Where(b => (ToolTip.GetTip(b) as string ?? "").StartsWith("Đỏ ")).Last();
        doChu.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(300);
        Snap(f, "542c-dinh-dang-o");
        Bam(f, "Áp dụng"); W(300);
    }
    var cc = grid.Model.Columns.FindIndex(c => c.Key == KhoLanh.Core.Entry.EntryService.ColorKey);
    bool Ok(int r, int c) { var v = grid.Model.Get(r, cc); var k = grid.Model.Columns[c].Key; return (KhoLanh.Core.Entry.CellColors.StyleFlags(v, k) & 1) != 0 && KhoLanh.Core.Entry.CellColors.Codes(v).TryGetValue(k, out var n) && n == "y" && KhoLanh.Core.Entry.CellColors.FgHex(v, k) is not null; }
    Check(Ok(2, 1) && Ok(4, 3) && Ok(3, 2), "3×3 ô đang chọn: đậm + nền vàng + chữ đỏ");
    Check(!Ok(5, 1) && !Ok(2, 4), "ô ngoài vùng chọn không đổi");
    W(300); Snap(main, "542d-sau-dinh-dang");
    s.UserPrefs.Set(s.Session.Username, KhoLanh.Core.Entry.ThuTuCot.Khoa(svc.TenModule, page.Template), "");
    Console.WriteLine(ok ? "[COT542] TẤT CẢ ĐẠT" : "[COT542] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.508: SHOTS_ONLY=ton508 — Tồn kiểm kê: nút «Ẩn mã đã xuất» chỉ ẩn dòng đã xuất hết
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ton508")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[TON508] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    if (s.KiemKe.Locked) s.KiemKe.MoChot("demo");
    var pg = s.Entry.Pages(false).Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).First(x => x.Rows > 3);
    {   // 1 dòng xuất hết + 1 dòng xuất một phần
        var rw = s.Entry.LoadWithColors(pg); int x = KhoLanh.Core.Entry.EntryRules.XuatQtyCol(pg.Columns), nx = KhoLanh.Core.Entry.XuatKk.NgayCol(pg.Columns), m0 = KhoLanh.Core.Entry.XuatKk.MaCol(pg.Columns);
        var sl = pg.Columns.ToList().FindIndex(c => c.Header.Trim().Equals("Số lượng", StringComparison.OrdinalIgnoreCase));
        var hai = Enumerable.Range(0, rw.Count).Where(i => rw[i][m0].Trim().Length > 0 && double.TryParse(rw[i][sl], out var q) && q > 1).Take(2).ToList();
        rw[hai[0]][x] = rw[hai[0]][sl]; rw[hai[1]][x] = "1"; foreach (var i in hai) rw[i][nx] = DateTime.Today.ToString("dd/MM/yyyy");
        s.Entry.Save(pg, pg.Columns, rw.Select(r => (IReadOnlyList<string>)r).ToList()); s.Entry.SoDongBo(new[] { pg.Id });
    }
    main.Width = 1366; main.Height = 768; main.Navigate("m3"); main.Navigate("m9"); W(900);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    ((TabControl)typeof(KiemKeView).GetField("_tabs", bf)!.GetValue(kv)!).SelectedIndex = KiemKeView.TTon; W(1500);
    var tg = (KhoLanh.App.Controls.SheetGrid)typeof(KiemKeView).GetField("_tng", bf)!.GetValue(kv)!;
    var an = (Button)typeof(KiemKeView).GetField("_tnAn", bf)!.GetValue(kv)!;
    var cap = (TextBlock)typeof(KiemKeView).GetField("_tnCap", bf)!.GetValue(kv)!;
    bool Het(int r) => KhoLanh.Core.Entry.XuatKk.Het(tg.Model.Columns, c => tg.Model.Get(r, c));
    int Dem(Func<int, bool> f) => Enumerable.Range(0, tg.Model.RowCount).Count(f);
    bool MotPhan(int r) => tg.Model.Get(r, 5).Length > 0 && !Het(r);
    int tong = tg.Model.RowCount, het = Dem(Het), phan = Dem(MotPhan);
    void Bam() { var at = an.TranslatePoint(new Avalonia.Point(an.Bounds.Width / 2, an.Bounds.Height / 2), main)!.Value; main.MouseMove(at); main.MouseDown(at, Avalonia.Input.MouseButton.Left); main.MouseUp(at, Avalonia.Input.MouseButton.Left); W(600); }
    Check(het > 0 && phan > 0, $"dữ liệu có {het} dòng xuất hết, {phan} dòng xuất một phần / {tong} dòng");
    Snap(main, "508a-hien-tat-ca");
    Bam();
    Check(tg.Model.RowCount == tong - het && Dem(Het) == 0, $"bấm nút → còn {tg.Model.RowCount} dòng, không còn dòng xuất hết");
    Check(Dem(MotPhan) == phan, "dòng xuất một phần vẫn hiện");
    Check(cap.Text!.Contains($"đang ẩn {het:#,0} dòng"), "tiêu đề: " + cap.Text);
    Snap(main, "508b-an-ma-da-xuat");
    typeof(KiemKeView).GetField("_tnMode", bf)!.SetValue(kv, 1); typeof(KiemKeView).GetMethod("TonShow", bf)!.Invoke(kv, null); W(300);
    Check(!an.IsVisible && tg.Model.RowCount > 0, "Sổ xuất: không có nút, vẫn đủ dòng sổ");
    typeof(KiemKeView).GetField("_tnMode", bf)!.SetValue(kv, 0); typeof(KiemKeView).GetMethod("TonShow", bf)!.Invoke(kv, null); W(300);
    Bam();
    Check(tg.Model.RowCount == tong, "bấm lần nữa → hiện lại đủ");
    Console.WriteLine(ok ? "[TON508] TẤT CẢ ĐẠT" : "[TON508] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
// 1.503: SHOTS_ONLY=ton503 — Tồn kiểm kê: nhấn đúp 1 dòng → mở trang gốc đúng dòng / cột; sửa xong ESC quay lại, số liệu mới, bộ lọc còn nguyên
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ton503")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[TON503] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    if (s.KiemKe.Locked) s.KiemKe.MoChot("demo");
    var pg = s.Entry.Pages(false).Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).First(x => x.Rows > 3);
    {   // 1 dòng đã xuất để thử tab con «Sổ xuất»
        var rw = s.Entry.LoadWithColors(pg); int x = KhoLanh.Core.Entry.EntryRules.XuatQtyCol(pg.Columns), nx = KhoLanh.Core.Entry.XuatKk.NgayCol(pg.Columns), m0 = KhoLanh.Core.Entry.XuatKk.MaCol(pg.Columns);
        var i = rw.FindIndex(r => r[m0].Trim().Length > 0); rw[i][x] = "1"; rw[i][nx] = DateTime.Today.ToString("dd/MM/yyyy");
        s.Entry.Save(pg, pg.Columns, rw.Select(r => (IReadOnlyList<string>)r).ToList()); s.Entry.SoDongBo(new[] { pg.Id });
    }
    main.Navigate("m3"); main.Navigate("m9"); W(900);
    var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
    var tc = (TabControl)typeof(KiemKeView).GetField("_tabs", bf)!.GetValue(kv)!;
    var tg = (KhoLanh.App.Controls.SheetGrid)typeof(KiemKeView).GetField("_tng", bf)!.GetValue(kv)!;
    var ev = (EntryView)typeof(KiemKeView).GetField("_entry", bf)!.GetValue(kv)!;
    var eg = (KhoLanh.App.Controls.SheetGrid)typeof(EntryView).GetField("_grid", bf)!.GetValue(ev)!;
    void Dup(int r, int c)
    {
        var sf = (Control)typeof(KhoLanh.App.Controls.SheetGrid).GetField("_surface", bf)!.GetValue(tg)!;
        tg.Select(r, c); W(200);
        var pt = Enumerable.Range(0, 900).Select(y => new Avalonia.Point(tg.ColX(c) + 20, tg.TopH + 3 + y)).First(p => { var h = tg.HitCell(p); return h.r == tg.ToVisual(r) && h.c == c; });
        var at = sf.TranslatePoint(new Avalonia.Point(pt.X, pt.Y + 5), main)!.Value;
        main.MouseMove(at); for (var k = 0; k < 2; k++) { main.MouseDown(at, Avalonia.Input.MouseButton.Left); main.MouseUp(at, Avalonia.Input.MouseButton.Left); }
        W(1500);
    }
    string E(string h) { var c = eg.Model.Columns.ToList().FindIndex(x => x.Header.Trim().Equals(h, StringComparison.OrdinalIgnoreCase)); return c < 0 ? "(không có cột " + h + ")" : eg.Model.Get(eg.Row, c); }
    tc.SelectedIndex = KiemKeView.TTon; W(1500);
    var cho = Enumerable.Range(0, tg.Model.RowCount).Where(r => tg.Model.Get(r, 0).Length > 0 && tg.Model.Get(r, 1).Length > 0 && tg.Model.Get(r, 5).Length == 0).ToList();
    var r1 = cho[cho.Count / 2]; var vt = tg.Model.Get(r1, 0); var ma = tg.Model.Get(r1, 1); var sl = tg.Model.Get(r1, 4);
    tg.SetFilter(1, ma, null, false); W(300);
    var hien = tg.VCount;
    Snap(main, "503a-ton-kiem-ke");
    eg.SetFilter(Math.Max(0, eg.Model.Columns.ToList().FindIndex(x => x.Header == "Vị trí")), "khong co dong nao", null, false);   // trang gốc đang lọc che mất dòng
    Dup(r1, 4);
    Check(tc.SelectedIndex == KiemKeView.TNhap, "nhấn đúp → tab Nhập kiểm kê");
    Check(E("Vị trí") == vt && E("Mã hàng") == ma && E("Số lượng") == sl, $"đúng dòng {vt} · {ma} · {sl} (đang ở {E("Vị trí")} · {E("Mã hàng")} · {E("Số lượng")})");
    Check(eg.Model.Columns[eg.Col].Header == "Số lượng", "con trỏ ở cột Số lượng (" + eg.Model.Columns[eg.Col].Header + ")");
    Snap(main, "503b-trang-goc");
    eg.Model.SetCells(new[] { (eg.Row, eg.Col, "777") }); W(300);
    main.KeyPress(Avalonia.Input.Key.Escape, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.Escape, null); W(3000);
    Check(tc.SelectedIndex == KiemKeView.TTon, "ESC → quay lại Tồn kiểm kê");
    Check(tg.Model.Get(r1, 0) == vt && tg.Model.Get(r1, 4) == "777", "số vừa sửa có ngay ở Tồn kiểm kê (" + tg.Model.Get(r1, 4) + ")");
    Check(tg.IsFiltered && tg.VCount == hien, $"bộ lọc còn nguyên ({tg.VCount}/{hien} dòng)");
    tg.ClearFilters();
    typeof(KiemKeView).GetField("_tnMode", bf)!.SetValue(kv, 1); typeof(KiemKeView).GetMethod("TonShow", bf)!.Invoke(kv, null); W(500);
    Check(tg.Model.RowCount > 0, "sổ xuất có dòng");
    if (tg.Model.RowCount > 0)
    {
        var (sv, sm) = (tg.Model.Get(0, 1), tg.Model.Get(0, 2)); Dup(0, 2);
        Check(tc.SelectedIndex == KiemKeView.TNhap && E("Vị trí") == sv && E("Mã hàng") == sm, $"Sổ xuất: mở đúng dòng {sv} · {sm}");
    }
    Console.WriteLine(ok ? "[TON503] TẤT CẢ ĐẠT" : "[TON503] CÓ MỤC HỎNG"); if (!ok) Environment.ExitCode = 1;
    s.Lan.Dispose(); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") is "solenh446" or "tim451")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var bfk = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Press(Button b) => typeof(Button).GetMethod("OnClick", bfk)!.Invoke(b, null);
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[SOLENH446] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    s.SoDo.ReloadForRead();
    string SoOf(string lo) => KhoLanh.Core.KiemKe.NhapSauKk.SoOf(lo);
    var sos = s.SoDo.B.Pos.Where(p => !p.Z).SelectMany(p => p.It).Select(it => SoOf(it.Lo)).Where(x => x.Length > 0).Distinct().ToList();
    if (sos.Count == 0)
    {   // dữ liệu mẫu chưa có lô 5RO → gán lô cho vài dòng Tồn theo vị trí (nhiều khu)
        var vdb = KhoLanh.Core.ViTri.ViTriService.Db; var vsh = KhoLanh.Core.ViTri.ViTriService.SheetRows;
        var arr = System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read(vdb, vsh)) as System.Text.Json.Nodes.JsonArray ?? new();
        var n = 0;
        foreach (var o in arr.OfType<System.Text.Json.Nodes.JsonObject>())
        {
            var v = o["Vị trí"]?.ToString() ?? ""; if (v.Contains(".Z.") || n >= 30) continue;
            o["Lô (Batch)"] = $"5RO-0102{(n++ % 3 + 8):00} NSX/{n}/C1/";
        }
        s.Lan.Write(vdb, new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { [vsh] = arr });
        s.SoDo.ReloadForRead();
        sos = s.SoDo.B.Pos.Where(p => !p.Z).SelectMany(p => p.It).Select(it => SoOf(it.Lo)).Where(x => x.Length > 0).Distinct().ToList();
    }
    {   // 1.495: 2 số lệnh đầu có ngày nhập, số còn lại chưa có trong file RO (Ngày nhập trống)
        var ro = new Dictionary<string, KhoLanh.Core.ViTri.NgayNhapRo.Info>(); var i0 = 0;
        foreach (var x in sos.OrderBy(x => x, StringComparer.Ordinal).Take(2)) ro[x] = new(i0++ == 0 ? "2026-12-22" : "2026-12-23", "Nhập sản xuất");
        KhoLanh.Core.ViTri.NgayNhapRo.Save(s.Lan, ro); s.SoDo.ReloadForRead();
    }
    var so1 = sos.OrderBy(x => x, StringComparer.Ordinal).First();
    var cells1 = s.SoDo.B.Pos.Where(p => !p.Z && p.It.Any(it => SoOf(it.Lo) == so1)).Select(p => p.Code).Distinct().ToList();
    var want = s.SoDo.B.Pos.Where(p => !p.Z).SelectMany(p => p.It.Where(it => SoOf(it.Lo) == so1).Select(it => p.Code + "|" + it.Ma)).Distinct().Count();
    Console.WriteLine($"[SOLENH446] {sos.Count} số lệnh trong Tồn theo vị trí · tìm {so1}: {cells1.Count} ô, {want} dòng mong đợi");
    main.Navigate("m9"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = KiemKeView.TNhap; W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
    Check(!ev.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "NhapSauButton"), "không còn nút «Thêm hàng nhập sau kiểm kê (F6)»");
    var btn = ev.FindControl<Button>("SoDoButton")!;
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var vt = KhoLanh.Core.Entry.EntryRules.VtCol(g.Model.Columns); var cGc = g.Model.Columns.FindIndex(c => c.Header == "Ghi chú");
    var cNd = KhoLanh.Core.KiemKe.NhapSauKk.NgayNhapCol(g.Model.Columns.Select(c => c.Header));
    Window? Open()
    {
        var n0 = main.OwnedWindows.Count; Press(btn); W(1600);
        return main.OwnedWindows.Count > n0 ? main.OwnedWindows.Last() : null;
    }
    var dlg = Open();
    Check(dlg is not null, "bấm «Chọn vị trí trên sơ đồ (F4)» → popup hiện");
    if (dlg is not null)
    {
        W(300);
        T Find<T>(string name) where T : Control => dlg.GetVisualDescendants().OfType<T>().First(x => x.Name == name);
        // 1.451: bỏ ô Số lệnh → ô Tìm tổng hợp + lọc theo cột ở Danh sách vị trí
        Check(!dlg.GetVisualDescendants().OfType<TextBox>().Any(x => x.Name == "SdSo"), "1.451: không còn ô «Số lệnh»");
        Press(Find<Button>("SdViewList")); W(600);
        var lg = dlg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        Check(lg.Filterable, "bảng Danh sách vị trí có dòng tìm / lọc theo cột");
        var hide = dlg.GetVisualDescendants().OfType<CheckBox>().First(x => x.Name == "SdLHide");
        var lKho = dlg.GetVisualDescendants().OfType<ComboBox>().First(x => x.IsEffectivelyVisible && x.ItemsSource is IEnumerable<string> it && it.FirstOrDefault() == "Tất cả kho");
        lKho.SelectedIndex = 0; W(600);
        var q = Find<TextBox>("SdLQ");
        void Enter() { q.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter }); W(500); }
        var num = so1[(so1.LastIndexOf('-') + 1)..].TrimStart('0');
        var wantLines = s.SoDo.B.Pos.Where(p => !p.Z).SelectMany(p => p.It).Count(it => it.Lo.Contains(num, StringComparison.OrdinalIgnoreCase));
        hide.IsChecked = false; W(300);   // 1.472: dữ liệu mẫu có trang khác đã đếm các dòng này → tắt «Ẩn» khi so số dòng tìm được
        q.Text = num; Enter();
        var colLo = lg.Model.Columns.FindIndex(c => c.Header == "Lô");
        Console.WriteLine($"[SOLENH446] (thông tin) Tìm tổng hợp «{num}» (Tất cả kho): {lg.Model.RowCount} dòng, mong đợi {wantLines}");
        Check(lg.Model.RowCount == wantLines && Enumerable.Range(0, lg.Model.RowCount).All(r => lg.Model.Get(r, colLo).Contains(num)), "Tìm tổng hợp theo số lệnh → đúng các dòng có lô đó");
        Snap(dlg, "451a-tim-tong-hop");
        var so2 = sos.OrderBy(x => x, StringComparer.Ordinal).Skip(1).FirstOrDefault();
        if (so2 is not null)
        {
            var num2 = so2[(so2.LastIndexOf('-') + 1)..].TrimStart('0');
            var n1 = lg.Model.RowCount; q.Text = num + ", " + num2; Enter();
            Check(lg.Model.RowCount > n1, $"«{num}, {num2}» → hàng của cả 2 số lệnh ({lg.Model.RowCount} dòng)");
        }
        q.Text = ""; hide.IsChecked = true; Enter();
        var nAll = lg.Model.RowCount;
        var nZ = s.SoDo.B.Pos.Where(p => p.Z).Sum(p => p.It.Count);
        var zRows = Enumerable.Range(0, nAll).Where(r => lg.Model.Get(r, 0).Contains(".Z.")).ToList();
        Console.WriteLine($"[SOLENH446] (thông tin) Tất cả kho + Tất cả khu: {nAll} dòng, khu Z {zRows.Count}/{nZ}");
        Check(zRows.Count == nZ && (nZ == 0 || zRows.All(r => lg.RowLocked?.Invoke(r) != true)), "1.454: «Tất cả khu» có cả hàng khu Z, tích được");
        if (nZ > 0) { lg.Select(zRows[0], 0); W(200); Snap(dlg, "452-tat-ca-khu-co-z"); }
        var colMa = lg.Model.Columns.FindIndex(c => c.Header == "Mã hàng");
        var ma1 = Enumerable.Range(0, nAll).Select(r => lg.Model.Get(r, colMa)).GroupBy(x => x).OrderByDescending(x => x.Count()).First().Key;
        lg.SetFilter(colMa, allowed: new HashSet<string> { ma1 }, setAllowed: true); W(400);
        var shown = lg.ShownRows.Count;
        Console.WriteLine($"[SOLENH446] (thông tin) lọc cột Mã hàng = {ma1}: {shown}/{nAll} dòng");
        Check(shown > 0 && shown < nAll, "lọc theo cột Mã hàng → bớt dòng");
        Press(Find<Button>("SdLAll")); W(300);
        Snap(dlg, "451b-loc-theo-cot");
        var b2 = g.Model.UsedRows(); var tick = lg.CheckedRows.Count();
        var vtA = lg.CheckedRows.Select(r => lg.Model.Get(r, 0)).First();
        Press(Find<Button>("SdLAdd")); W(500);
        var added = g.Model.UsedRows() - b2;
        Console.WriteLine($"[SOLENH446] (thông tin) trước khi thêm: hiện {shown}, tích {tick}, thêm {added}");
        Check(added == tick && tick > 0, $"«Chọn tất cả» khi đang lọc cột → chỉ thêm {shown} dòng đang hiện (thêm {added})");
        Check(Enumerable.Range(b2, Math.Max(0, added)).All(r => g.Model.Get(r, KhoLanh.Core.SoDo.SoDoChon.Cot.Of(g.Model.Columns.Select(c => c.Header)).Ma) == ma1), "dòng thêm đúng mã đang lọc");
        if (cNd >= 0) Console.WriteLine($"[SOLENH446] (thông tin) Ngày nhập dòng thêm đầu: «{g.Model.Get(b2, cNd)}» (theo số RO, trống nếu chưa nạp file RO)");
        // 1.472: dòng vừa thêm ẩn đi; bỏ «Ẩn» → hiện vàng, ghi «dòng N»; chọn lại → hỏi trước khi thêm trùng; ô Vị trí bị sửa → vẫn nhận ra theo mã / RO
        {
            var colOn = lg.Model.Columns.FindIndex(c => c.Header == "Đã thêm");
            string On(int r) => lg.Model.Get(r, colOn);
            Check(!Enumerable.Range(0, lg.Model.RowCount).Any(r => On(r).StartsWith("dòng ")), "1.472: dòng đã thêm được ẩn");
            hide.IsChecked = false; W(500);
            var da = Enumerable.Range(0, lg.Model.RowCount).Where(r => On(r).StartsWith("dòng ")).ToList();
            Check(da.Count >= tick && da.All(r => lg.CellBackground?.Invoke(r, 0) is not null), $"1.472: bỏ «Ẩn» → {da.Count} dòng đã thêm tô vàng");
            Snap(dlg, "472a-dong-da-them");
            lg.SetChecked(da.Take(1), true); W(200);
            var b3 = g.Model.UsedRows(); var w3 = dlg.OwnedWindows.Count;
            Press(Find<Button>("SdLAdd")); W(500);
            Check(dlg.OwnedWindows.Count == w3 + 1 && g.Model.UsedRows() == b3, "1.472: thêm lại dòng đã thêm → hỏi trước, chưa ghi");
            if (dlg.OwnedWindows.Count > w3) { var ask = dlg.OwnedWindows.Last(); Snap(ask, "472b-hoi-trung"); ask.Close(); W(300); }
            Check(g.Model.UsedRows() == b3, "1.472: bấm Đóng → không thêm");
            Press(Find<Button>("SdLNone")); W(200);
            var rowA = Enumerable.Range(b2, tick).First(r => g.Model.Get(r, vt) == vtA);
            g.Model.Set(rowA, vt, ""); Enter();
            var tt = Enumerable.Range(0, lg.Model.RowCount).Where(r => lg.Model.Get(r, 0) == vtA && lg.Model.Get(r, colMa) == ma1).Select(On).ToList();
            Console.WriteLine($"[SOLENH446] (thông tin) xóa ô Vị trí {vtA}: " + string.Join(" | ", tt));
            Check(tt.Any(t => t.Contains("đã đủ") || t.Contains("đã thêm") || t.Contains("mã đã có")), "1.472: xóa ô Vị trí → vẫn nhận ra theo mã / RO");
            g.Model.Undo(); hide.IsChecked = true; W(400);
        }
        lg.ClearFilters(); W(300);
        // 1.495: lọc Ngày nhập dạng lịch, bấm 1 ngày → dòng trống ngày cũng ẩn; tích lại «(Trống)» thì hiện
        {
            hide.IsChecked = false; W(400);
            var cNn = lg.Model.Columns.FindIndex(c => c.Header == "Ngày nhập");
            string Nn(int r) => lg.Model.Get(r, cNn);
            Check(Enumerable.Range(0, lg.Model.RowCount).Any(r => Nn(r) == "") && Enumerable.Range(0, lg.Model.RowCount).Any(r => Nn(r) == "23/12/2026"), "1.495: dữ liệu thử có cả dòng trống ngày và dòng 23/12");
            var lay = Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(dlg)!;
            CheckBox Trong() => lay.GetVisualDescendants().OfType<CheckBox>().First(x => x.IsEffectivelyVisible && x.Content as string == "(Trống)");
            void Btn(string t) { Press(lay.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == t)); W(400); }
            void Click(Visual v) { var p = v.TranslatePoint(new Point(v.Bounds.Width / 2, v.Bounds.Height / 2), dlg)!.Value; dlg.MouseMove(p); dlg.MouseDown(p, Avalonia.Input.MouseButton.Left); dlg.MouseUp(p, Avalonia.Input.MouseButton.Left); W(300); }
            void Day(int d) => Click(lay.GetVisualDescendants().OfType<Border>().First(b => b.IsEffectivelyVisible && b.Tag is DateTime t && t == new DateTime(2026, 12, d)));
            lg.Col = cNn; lg.OpenFilterMenu(cNn); W(900);
            Check(Trong().IsChecked == true, "1.495: chưa lọc → (Trống) đang tích");
            Day(23);
            Check(Trong().IsChecked == false, "1.495: bấm ngày 23 → (Trống) tự bỏ tích");
            Snap(dlg, "495a-loc-ngay-bo-trong");
            Btn("Áp dụng");
            Check(lg.ShownRows.Count > 0 && lg.ShownRows.All(r => Nn(r) == "23/12/2026"), $"1.495: chỉ còn dòng 23/12 ({lg.ShownRows.Count} dòng)");
            Snap(dlg, "495b-chi-con-ngay-chon");
            lg.OpenFilterMenu(cNn); W(900);
            Check(Trong().IsChecked == false, "1.495: mở lại bộ lọc → (Trống) vẫn bỏ tích");
            Click(Trong()); Check(Trong().IsChecked == true, "1.495: tích lại (Trống)");
            Btn("Áp dụng");
            Check(lg.ShownRows.Any(r => Nn(r) == "") && lg.ShownRows.Any(r => Nn(r) == "23/12/2026") && lg.ShownRows.All(r => Nn(r) is "" or "23/12/2026"), "1.495: tích lại (Trống) → dòng 23/12 + dòng trống");
            lg.OpenFilterMenu(cNn); W(900);
            Day(22); Check(Trong().IsChecked == true, "1.495: đang lọc mà chọn thêm ngày → giữ (Trống) người dùng đã tích");
            Btn("Hôm qua"); Check(Trong().IsChecked == false, "1.495: nút nhanh → ô (Trống) hiện đúng là đã bỏ");
            Btn("Tất cả"); Check(Trong().IsChecked == true, "1.495: nút Tất cả → tích lại (Trống)");
            Btn("Hủy"); lg.ClearFilters(); hide.IsChecked = true; W(400);
        }
        // 1.471: phóng to cửa sổ → bảng chiếm hết bề ngang + chiều cao còn trống; thu nhỏ → về bề rộng gốc
        {
            double Cols() => lg.Model.Columns.Sum(c => c.Width);
            var (w0, h0) = (dlg.Width, dlg.Height);
            foreach (var (ww, hh) in new[] { (1366d, 726d), (1900d, 1000d), (900d, 600d), (1366d, 726d) })
            {
                dlg.Width = ww; dlg.Height = hh; W(500);
                var foot = dlg.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Đóng");
                var add = Find<Button>("SdLAdd");
                var gap = foot.TranslatePoint(new Point(0, 0), dlg)!.Value.Y - add.TranslatePoint(new Point(0, add.Bounds.Height), dlg)!.Value.Y;
                var freeW = lg.Bounds.Width - Cols();
                Console.WriteLine($"[SOLENH446] (thông tin) cửa sổ {ww}×{hh}: bảng {lg.Bounds.Width:0}×{lg.Bounds.Height:0}, tổng cột {Cols():0}, trống dưới bảng {gap:0}");
                Check(gap < 70,   // gồm ô thông báo «Đã thêm … dòng» dưới bảng
                     $"1.471: {ww}×{hh} không còn khoảng trống dưới bảng");
                if (ww > 1300) Check(freeW is > 0 and < 110, $"1.471: {ww}×{hh} cột chiếm hết bề ngang");
                if (ww > 1300) Snap(dlg, $"471-danh-sach-{ww:0}");
            }
            dlg.Width = w0; dlg.Height = h0; W(300);
        }
        lKho.SelectedIndex = 1; W(400);
        dlg.Close(); W(300);
        dlg = Open();   // 1.471: mở lại đang ở kiểu Danh sách → cửa sổ rộng hơn, đủ cột
        Check(dlg is not null, "1.471: mở lại popup");
        if (dlg is not null)
        {
            var g2 = dlg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
            Console.WriteLine($"[SOLENH446] (thông tin) mở thẳng Danh sách: cửa sổ {dlg.ClientSize.Width:0}×{dlg.ClientSize.Height:0}, bảng {g2.Bounds.Width:0}×{g2.Bounds.Height:0}");
            Check(dlg.ClientSize.Width > 1000 && g2.Model.Columns.Sum(c => c.Width) < g2.Bounds.Width, "1.471: mở thẳng Danh sách → rộng hơn 1000, thấy đủ cột không cuộn ngang");
            Snap(dlg, "471-mo-thang-danh-sach");
            Press(Find<Button>("SdViewMap")); W(300); Snap(dlg, "471-ve-so-do");
            dlg.Close(); W(300);
        }
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (solenh446): " + outDir); if (!ok) Environment.Exit(1); return;
}

// 1.386: popup «Chọn vị trí trên sơ đồ» — nút «⚡ Chuyển vị trí nhanh»: SHOTS_ONLY=sodo386 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "sodo386")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var bfk = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Press(Button b) => typeof(Button).GetMethod("OnClick", bfk)!.Invoke(b, null);
    var ok = true; void Check(bool c, string what) { Console.WriteLine($"[SODO386] {what}: {(c ? "ĐẠT" : "HỎNG")}"); ok &= c; }
    main.Navigate("m9"); W(900);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = KiemKeView.TNhap; W(600);
    var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().First(e => e.IsEffectivelyVisible);
    var g = ev.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var vt = KhoLanh.Core.Entry.EntryRules.VtCol(g.Model.Columns);
    var cGc = g.Model.Columns.FindIndex(c => c.Header == "Ghi chú");
    var r0 = g.Model.UsedRows(); g.Select(r0, Math.Max(0, vt));
    var n0 = main.OwnedWindows.Count;
    Press(ev.FindControl<Button>("SoDoButton")!); W(1500);
    var dlg = main.OwnedWindows.Count > n0 ? main.OwnedWindows.Last() : null;
    Check(dlg is not null, "popup sơ đồ hiện");
    if (dlg is not null)
    {
        Button Mv() => dlg.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SdMove");
        Check(dlg.GetVisualDescendants().OfType<Button>().Any(b => b.Name == "SdMove"), "popup có nút «⚡ Chuyển vị trí nhanh»");
        // tìm dãy có đề xuất chuyển (nút có số)
        var found = Mv().IsEnabled;
        foreach (var kh in new[] { 0, 1, 2, 3 })
        {
            if (found) break;
            var khu = dlg.GetVisualDescendants().OfType<ComboBox>().ElementAt(1);
            if (kh >= khu.ItemCount) break;
            if (kh > 0) { khu.SelectedIndex = kh; W(300); }
            var days = dlg.GetVisualDescendants().OfType<WrapPanel>().SelectMany(w => w.Children.OfType<Button>()).Where(b => b.Content is string t && t.Length <= 3 && int.TryParse(t, out _)).ToList();
            foreach (var d in days) { Press(d); W(150); if (Mv().IsEnabled) { found = true; break; } }
        }
        Check(found, "có dãy có đề xuất chuyển");
        if (found)
        {
            W(200); Snap(dlg, "386a-popup-de-xuat-chuyen");
            Press(Mv()); W(400);
            Snap(dlg, "386b-popup-da-chuyen-nhanh");
            var dst = dlg.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => (ToolTip.GetTip(b) as string ?? "").Contains("Đã chuyển tới từ"));
            Check(dst is not null && !Mv().IsEnabled, "sau khi chuyển: có ô «Đã chuyển tới», nút chuyển mờ");
            if (dst is not null)
            {
                var code = (ToolTip.GetTip(dst) as string ?? "").Split('\n')[0];
                Press(dst); W(400);
                var rows = Enumerable.Range(0, g.Model.RowCount).Where(r => g.Model.Get(r, vt) == code).ToList();
                Check(rows.Count > 0 && cGc >= 0 && rows.Any(r => g.Model.Get(r, cGc).StartsWith("chuyển từ ")), $"bấm ô đích {code} → dòng có Ghi chú «{(rows.Count > 0 && cGc >= 0 ? g.Model.Get(rows[0], cGc) : "")}»");
            }
            Press(dlg.GetVisualDescendants().OfType<Button>().First(b => b.Name == "SdUndo")); W(300);
            Check(Mv().IsEnabled && !dlg.GetVisualDescendants().OfType<Button>().Any(b => (ToolTip.GetTip(b) as string ?? "").Contains("Đã chuyển tới từ")), "Hoàn tác → ô về theo sổ, nút chuyển bật lại");
        }
        dlg.Close(); W(300);
    }
    s.Lan.Dispose(); Console.WriteLine("Xong (sodo386): " + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.258: Sơ đồ kho bố cục mới — hàng chung cố định (Kho / Khu menu, không thẻ số) + Phiếu In theo tầng: SHOTS_ONLY=sodo258 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "sodo258")
{
    void W(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var bfk = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    T F<T>(object o, string n) => (T)o.GetType().GetField(n, bfk)!.GetValue(o)!;
    main.Navigate("m8"); W(900);
    var sd = (SoDoView)main.PageHost.Content!;
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    var kho = F<ComboBox>(sd, "_khoCb"); var khu = F<ComboBox>(sd, "_khuCb"); var kpi = F<WrapPanel>(sd, "_kpi");
    var ok = kho.ItemCount > 0 && khu.ItemCount > 1 && !kpi.IsVisible;
    Console.WriteLine($"[SODO258] Kho menu {kho.ItemCount} mục ({kho.SelectedItem}) · Khu menu {khu.ItemCount} mục · thẻ số ẩn={!kpi.IsVisible}");
    var xs = new List<string>();
    for (var t = 0; t < 5; t++)
    {
        tc.SelectedIndex = t; W(500);
        var pk = kho.TranslatePoint(new Point(0, 0), main); var pu = khu.TranslatePoint(new Point(0, 0), main);
        xs.Add($"{pk?.X:0},{pk?.Y:0}|{pu?.X:0},{pu?.Y:0}");
        if (t is 0 or 4) Snap(main, t == 0 ? "25-so-do-kho" : "25f-phieu-in-vi-tri");
    }
    var fixedPos = xs.Distinct().Count() == 1;
    Console.WriteLine($"[SODO258] vị trí Kho / Khu qua 5 tab: {string.Join("  ", xs)} {(fixedPos ? "ĐẠT (đứng yên)" : "HỎNG (nhảy)")}");
    ok &= fixedPos;
    tc.SelectedIndex = 4; W(500);
    var theo = F<ComboBox>(sd, "_kTheo"); var tang = F<KhoLanh.App.Controls.ChonNhieu>(sd, "_kTang"); var day = F<KhoLanh.App.Controls.ChonNhieu>(sd, "_kDay");
    theo.SelectedIndex = 1; W(500);
    var k = typeof(SoDoView).GetField("_k", bfk)!.GetValue(sd) as KhoLanh.Core.SoDo.SoDoService.KkSheet;
    var pAll = k is { Tang: true, T: 0 } && k.Pages.All(p => p.Tang) && tang.IsVisible && day.IsVisible && day.Chon.Count == 0;
    Console.WriteLine($"[SODO258] In theo tầng: {k?.Pages.Count} trang ({string.Join(", ", k?.Pages.Select(KhoLanh.Core.SoDo.SoDoService.PageName) ?? Array.Empty<string>())}) · ô Tầng hiện={tang.IsVisible} · ô Dãy: {day.Text} {(pAll ? "ĐẠT" : "HỎNG")}");
    ok &= pAll;
    tang.MoBang(); W(300); tang.Tich(tang.Items[^1]); tang.Bang!.Hide(); W(500);
    k = typeof(SoDoView).GetField("_k", bfk)!.GetValue(sd) as KhoLanh.Core.SoDo.SoDoService.KkSheet;
    var tn = tang.Items[^1];
    var p1 = k is { Tang: true } && k.T == tn && k.Pages.Count == 1 && k.Pages[0].N == tn;
    Console.WriteLine($"[SODO258] chọn {tang.Text}: phiếu T={k?.T} · {k?.Pages.Count} trang {(p1 ? "ĐẠT" : "HỎNG")}");
    ok &= p1;
    Snap(main, "25l-phieu-in-theo-tang");
    // 1.259: Gộp size ▾ = 3 kiểu
    var bm = F<Button>(sd, "_bMerge");
    var bmEnabled = bm.IsEffectivelyEnabled;
    var wins0 = main.OwnedWindows.Count;
    typeof(Button).GetMethod("OnClick", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(bm, null); W(800);   // 1.262: bấm thật → hộp chọn phải hiện
    var dlg = main.OwnedWindows.Count > wins0 ? main.OwnedWindows.LastOrDefault() : null;
    var kinds = dlg?.GetVisualDescendants().OfType<ComboBox>().FirstOrDefault()?.Items.Cast<object>().Select(x => x?.ToString() ?? "").Where(t => t.StartsWith("Gộp ")).ToList() ?? new();
    var pMerge = bmEnabled && dlg is not null && kinds.Count >= 3;
    Console.WriteLine($"[SODO258] Gộp size: hộp chọn hiện={dlg is not null} · {string.Join(" | ", kinds)} {(pMerge ? "ĐẠT" : "HỎNG")}");
    if (dlg is not null) Snap(dlg, "25m-gop-size-hop-chon");
    dlg?.Close(); W(300);
    ok &= pMerge;
    s.Lan.Dispose(); Console.WriteLine("Xong (sodo258): " + outDir); if (!ok) Environment.Exit(1); return;
}
static double HeadHFit(int rows) => KhoLanh.App.Controls.SheetGrid.FitHeight(rows) + 80;
// Phiếu xuất kho (1.61, danh sách / nhập liệu tách tab): SHOTS_ONLY=px
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "px")
{
    main.Navigate("m13"); for (var i = 0; i < 60; i++) { Thread.Sleep(30); Pump(); }
    PxScene(); s.Lan.Dispose(); Console.WriteLine("Xong (px): " + outDir); return;
}
// 1.62: popup kéo giãn / phóng to, Tồn kho gửi 1 tab Load Data, Báo cáo rã đông tích ngày gộp ảnh: SHOTS_ONLY=bt
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "bt")
{
    BtScene(); s.Lan.Dispose(); Console.WriteLine("Xong (bt): " + outDir); return;
}
// 1.482: SHOTS_ONLY=quyen482 — quyền nhạy cảm: Quản trị thấy khung riêng; Quản lý được quyền tạo tài khoản không thấy, không tự nâng quyền; nút xóa / hủy chốt ẩn.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "quyen482")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var nhay = Perm.Items.Where(i => i.NhayCam).Select(i => i.Key).ToList();
    s.Auth.CreateUser("khoa", "Trương Nhật Khoa", "khoa1234", Roles.Manager, Perm.Serialize(new Dictionary<string, string>(Perm.Defaults(Roles.Manager)) { ["taikhoan"] = Perm.Edit }));
    s.Auth.CreateUser("thang", "Nguyễn Văn Thắng", "thang123", Roles.Manager, Perm.Serialize(new Dictionary<string, string>(Perm.Defaults(Roles.Manager)) { [Perm.XoaHet] = Perm.Edit }));
    UsersView Mo(string user)
    {
        main.Navigate("users"); W(40);
        var v = main.PageHost.GetVisualDescendants().OfType<UsersView>().First();
        v.ListButtons[user].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(15);
        v.DetailTabs.SelectedIndex = 1; W(25);
        return v;
    }
    var uv = Mo("thang");
    Check(nhay.All(uv.Pickers.ContainsKey), "Quản trị thấy đủ quyền nhạy cảm");
    uv.Pickers[Perm.XoaHet].BringIntoView(); W(15);
    Snap(main, "v482a-quan-tri-thay");

    s.Auth.Login("khoa", "khoa1234"); main.ClearPageCache(); main.Navigate("lx"); W(20);
    uv = Mo("thang");
    Check(!nhay.Any(uv.Pickers.ContainsKey) && uv.Pickers.Count == Perm.Items.Count(i => !i.LaViec && !i.NhayCam), "Quản lý không thấy quyền nhạy cảm");
    uv.Pickers["phone"].BringIntoView(); W(15);
    Snap(main, "v482b-quan-ly-khong-thay");
    uv.Pickers["m2"].Nut(MucQuyen.View).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(5);
    uv.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(40);
    var th = s.Auth.ListUsers().First(u => u.Username == "thang");
    Check(Perm.Level(th, "m2") == Perm.Export && !uv.HasUnsaved, "Quản lý sửa quyền người khác: lưu được, không báo lỗi email Google");
    Check(Perm.Has(th, Perm.XoaHet, Perm.Edit), "quyền nhạy cảm Quản trị đã cấp vẫn còn");
    bool CoNut(string key, string chu)
    {
        main.Navigate(key); W(40);
        string Chu(object? o) => o switch { string t => t, TextBlock t => t.Text ?? "", Panel p => string.Concat(p.Children.Select(Chu)), ContentControl c => Chu(c.Content), _ => "" };
        // nút có thể đang nằm trong «⋯ Thêm» (không có trên cây hiển thị) → đọc thẳng Children của ToolRow
        return main.GetVisualDescendants().OfType<Panel>().SelectMany(p => p.Children).OfType<Button>().Any(b => b.IsVisible && Chu(b).Contains(chu))
            || main.GetVisualDescendants().OfType<KhoLanh.App.Controls.ToolRow>().SelectMany(p => p.Children).OfType<Button>().Any(b => Chu(b).Contains(chu));
    }
    Check(!CoNut("m7ck", "Xóa dữ liệu kỳ"), "Quản lý: Cuối kỳ không có nút xóa dữ liệu kỳ");
    Check(!CoNut("ketnoi", "Đổi nơi lưu dữ liệu"), "Quản lý: Kết nối không có nút đổi nơi lưu");
    s.Auth.Login("admin", "matkhau1"); main.ClearPageCache(); main.Navigate("lx"); W(20);
    Check(CoNut("m7ck", "Xóa dữ liệu kỳ"), "Quản trị: Cuối kỳ có nút xóa dữ liệu kỳ");
    Check(CoNut("ketnoi", "Đổi nơi lưu dữ liệu"), "Quản trị: Kết nối có nút đổi nơi lưu");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (quyen482): " : "HỎNG (quyen482): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.517: SHOTS_ONLY=quyen517 — phân quyền từng việc trong màn hình: ô tích dưới mỗi màn hình, bỏ tích → nút ẩn. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "quyen517")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    void Bam(Control c) { c.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(5); }
    s.Auth.CreateUser("khoa", "Trương Nhật Khoa", "khoa1234", Roles.Manager, Perm.Serialize(new Dictionary<string, string>(Perm.Defaults(Roles.Manager)) { ["m2"] = Perm.View }));
    main.Navigate("users"); W(40);
    var uv = main.PageHost.GetVisualDescendants().OfType<UsersView>().First();
    Bam(uv.ListButtons["khoa"]); W(15); uv.DetailTabs.SelectedIndex = 1; W(25);
    Check(Perm.Items.Where(i => i.LaViec && i.Key != Perm.XoaGoc).All(i => uv.Viecs.ContainsKey(i.Key)) && !uv.HasUnsaved, "đủ nút tắt riêng từng việc, mở ra chưa báo sửa");
    Check(uv.Pickers["m2"].Muc == MucQuyen.View && uv.Viecs["m2.file"].Muc == MucQuyen.Tat && !uv.Viecs["m2.nap"].Editable, "mức Xem cũ → View, xuất file đang tắt");
    Check(uv.Pickers["m7"].Muc == MucQuyen.Full && uv.Pickers["m4"].Muc == MucQuyen.Full, "mức Sửa cũ → Full");
    Bam(uv.Pickers["m2"].Nut(MucQuyen.Full));
    Check(uv.Viecs["m2.nap"].Muc == MucQuyen.Full && uv.Viecs["m2.file"].Muc == MucQuyen.Full, "bấm Full → bật đủ mọi việc");
    foreach (var k in new[] { "m7", "lx" }) Bam(uv.MoreButtons[k]);
    Check(uv.Viecs["m7.nap"].IsEffectivelyVisible && !uv.Viecs["m1.nap"].IsEffectivelyVisible, "Chi tiết mở đúng màn hình");
    foreach (var k in new[] { "m7.nap", "m7.xoa", "m7.file", "lx.them" }) Bam(uv.Viecs[k].Nut(MucQuyen.Tat));
    W(10); Snap(main, "v517a-quyen-tung-viec");
    Bam(uv.SaveButton); W(40);
    var kh = s.Auth.ListUsers().First(u => u.Username == "khoa");
    Check(!Perm.Has(kh, "m7.nap", Perm.Edit) && Perm.Has(kh, "m7.phieu", Perm.Edit) && Perm.Has(kh, "m2.nap", Perm.Edit) && !Perm.Has(kh, "m7", Perm.Export) && Perm.Has(kh, "m1", Perm.Export) && !uv.HasUnsaved, "lưu đúng từng việc");
    uv.PermSearch.Text = "kiem ke"; W(10); Check(uv.Pickers["m9"].IsEffectivelyVisible && !uv.Pickers["m13"].IsEffectivelyVisible, "ô Tìm lọc màn hình"); uv.PermSearch.Text = ""; W(10);
    main.Width = 1366; main.Height = 768; W(20); uv.Pickers["m7"].BringIntoView(); W(15); Snap(main, "v517b-quyen-tung-viec-1366");
    main.Width = 1440; main.Height = 900;
    string Chu(object? o) => o switch { string t => t, TextBlock t => t.Text ?? "", Panel p => string.Concat(p.Children.Select(Chu)), ContentControl c => Chu(c.Content), _ => "" };
    bool CoNut(string chu) => main.GetVisualDescendants().OfType<Panel>().SelectMany(p => p.Children).OfType<Button>().Any(b => b.IsVisible && Chu(b).Contains(chu));
    foreach (var (ten, mk, co) in new[] { ("khoa", "khoa1234", false), ("admin", "matkhau1", true) })
    {
        s.Auth.Login(ten, mk); main.ClearPageCache(); main.Navigate("m14"); W(15);
        main.Navigate("lx"); W(40);
        Check(CoNut("Nhập nhanh") == co && CoNut("+ Thêm lịch") == co, $"{ten}: nút Nhập nhanh / Thêm lịch " + (co ? "có" : "ẩn"));
        main.Navigate("m7"); W(50);
        var tab = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); var thay = false;
        for (var i = 0; i < tab.ItemCount; i++) { tab.SelectedIndex = i; W(15); thay |= CoNut("Nạp file Tồn vị trí"); }
        Check(thay == co, $"{ten}: nút Nạp file Tồn vị trí " + (co ? "có" : "ẩn"));
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (quyen517): " : "HỎNG (quyen517): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.437: SHOTS_ONLY=taikhoan437 — Hệ thống › Tài khoản một màn hình (danh sách trái, chi tiết phải, 3 tab con). Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "taikhoan437")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var mgr = Perm.Defaults(Roles.Manager);
    string Flip(string k) => mgr[k] == Perm.Edit ? Perm.View : Perm.Edit;
    var custom = new Dictionary<string, string>(mgr) { ["m1"] = Flip("m1"), ["m4"] = Flip("m4"), ["m8"] = Flip("m8") };
    s.Auth.CreateUser("khoa", "Trương Nhật Khoa", "khoa1234", Roles.Manager, Perm.Serialize(custom));
    s.Auth.CreateUser("thang", "Nguyễn Văn Thắng", "thang123", Roles.Staff);
    var phuc = s.Auth.CreateUser("phuc", "Lê Hoàng Phúc", "phuc1234", Roles.Staff);
    s.Auth.UpdateUser(phuc.Id, phuc.FullName, phuc.Role, false);
    s.PhoneAccounts.SaveRights(new[]
    {
        new KhoLanh.Core.PhoneSync.PhoneAccounts.Entry { Ten = "thang", Bat = true, VaiTro = "xuat", Kho = new() { "M01", "M02", "LX" } },
        new KhoLanh.Core.PhoneSync.PhoneAccounts.Entry { Ten = "admin", Bat = true, VaiTro = "quantri" },
    });
    main.Navigate("users"); W(40);
    var uv = main.PageHost.GetVisualDescendants().OfType<UsersView>().First();
    var n = s.Auth.ListUsers().Count;
    Check(uv.ListButtons.Count == n, $"danh sách trái có {uv.ListButtons.Count}/{n} tài khoản");
    Check(!main.PageHost.GetVisualDescendants().OfType<TextBlock>().Any(t => System.Text.RegularExpressions.Regex.IsMatch(t.Text ?? "", @"\bM\d\d\b")), "không hiện mã M01… trên màn hình");
    void Pick(string user) { uv.ListButtons[user].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(15); }

    // a) quyền riêng của Quản lý
    Pick("khoa"); uv.DetailTabs.SelectedIndex = 1; W(25);
    Check(uv.ListButtons["khoa"].Classes.Contains("sel"), "khoa đang được chọn");
    Check(main.PageHost.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "quyền riêng"), "khoa: có nhãn quyền riêng");
    Check(custom.All(kv => !uv.Pickers.ContainsKey(kv.Key) || uv.Pickers[kv.Key].Muc == MucQuyen.Doc(Perm.Find(kv.Key)!, custom).Muc), "khoa: mức từng màn hình đúng quyền riêng đã lưu");
    var cols = uv.GetVisualDescendants().OfType<Border>().Where(b => b.Classes.Contains("card") && b.Child is StackPanel && uv.Pickers.Values.Any(p => p.GetVisualAncestors().Contains(b))).Select(b => Math.Round(b.TranslatePoint(new Point(0, 0), uv)?.X ?? 0)).Distinct().Count();
    Console.WriteLine($"  · số cột nhóm quyền: {cols}");
    Check(cols == 2, "nhóm quyền xếp 2 cột ở 1440 px");
    Snap(main, "v437a-quyen-may-tinh");

    // sửa 1 mức → chưa lưu → Lưu → đã ghi
    var key = "m2"; var before = uv.Pickers[key].Muc;
    var target = before == MucQuyen.Full ? MucQuyen.View : MucQuyen.Full;
    var tb = uv.Pickers[key].Nut(target);
    tb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(5);
    Check(uv.Pickers[key].Muc == target && uv.HasUnsaved, "đổi mức 1 màn hình → báo chưa lưu");
    uv.SaveButton.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(40);
    var saved = Perm.Parse(s.Auth.ListUsers().First(u => u.Username == "khoa").Permissions);
    Check(saved.GetValueOrDefault(key) == (target == MucQuyen.Full ? Perm.Edit : Perm.Export) && !uv.HasUnsaved, "bấm Lưu → quyền riêng mới đã ghi");

    // b) Thông tin của Nhân viên đã khóa
    Pick("phuc"); uv.DetailTabs.SelectedIndex = 0; W(20);
    Check(main.PageHost.GetVisualDescendants().OfType<TextBlock>().Any(t => t.Text == "Đã khóa"), "phuc: hiện nhãn Đã khóa");
    Snap(main, "v437b-thong-tin");

    // c) Quyền điện thoại
    Pick("thang"); uv.DetailTabs.SelectedIndex = 2; W(25);
    Check(uv.PhoneOnSwitch.IsChecked == true, "thang: bật dùng trên điện thoại");
    Check(uv.PhoneKho.Count(k => k.Value.IsChecked == true) == 3, "thang: 3 kho được chọn");
    Check(!uv.SaveButton.IsVisible, "tab điện thoại: ẩn nút Lưu đầu trang (có nút Lưu và đẩy riêng)");
    Snap(main, "v437c-quyen-dien-thoai");

    // d) màn hẹp 1366 → vẫn đọc được
    main.Width = 1366; main.Height = 768; Pick("khoa"); uv.DetailTabs.SelectedIndex = 1; W(30);
    Snap(main, "v437d-quyen-may-tinh-1366");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (taikhoan437): " : "HỎNG (taikhoan437): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.504: SHOTS_ONLY=mau504 — Hệ thống › Trang mẫu (mẫu cột Kiểm kê · Gia công · NXT Bột/Sốt) thay tab «Mẫu» trong module. Thoát mã 1 nếu hỏng.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "mau504")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    KhoLanh.App.Controls.SheetGrid Luoi(Visual v) => v.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    IEnumerable<Button> Nut(Visual v) => v.GetVisualDescendants().OfType<Button>();
    void Bam(Visual v, string chu) { var b = Nut(v).First(x => (KhoLanh.App.Controls.Icon.TextOf(x.Content) ?? "").Contains(chu)); b.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(); }
    Window Hop() { for (var i = 0; i < 200 && main.OwnedWindows.Count == 0; i++) W(1); if (main.OwnedWindows.Count == 0) { Snap(main, "504-khong-co-hop"); Console.WriteLine("  không thấy hộp thoại · " + string.Join(" | ", main.PageHost.GetVisualDescendants().OfType<TextBlock>().Where(t => t.IsEffectivelyVisible && t.FontSize == 12).Select(t => t.Text).Take(6))); } return main.OwnedWindows.Last(); }
    main.Width = 1366; main.Height = 768; MainWindow.CacheEnabled = true;   // giữ trang như app thật
    var kkTpl = s.Entry.Templates().First(t => t.Id == "kiem-ke");
    s.Entry.SaveTemplate("Kiểm kê kho 2", kkTpl.Columns);
    // a) module: không còn tab Mẫu, việc của trang ở «⋯ Thêm»
    main.Navigate("m25gc"); W(60); Snap(main, "504a-gia-cong-bo-tab-mau");
    var gv = (GiaCongView)main.PageHost.Content!;
    Check(!gv.GetVisualDescendants().OfType<TabItem>().Any(t => t.Header as string == "Mẫu"), "Gia công không còn tab «Mẫu»");
    Check(new[] { "Cột của trang đang mở", "Lưu trang đang mở thành mẫu", "Sửa mẫu Gia công" }.All(x => Nut(gv).Any(b => (KhoLanh.App.Controls.Icon.TextOf(b.Content) ?? "").Contains(x))), "3 việc về mẫu nằm trên thanh / ⋯ Thêm");
    // b) «Sửa mẫu Gia công…» mở đúng mẫu
    Bam(gv, "Sửa mẫu Gia công");
    var tv = main.PageHost.Content as TrangMauView; Check(tv is not null, "nút «Sửa mẫu…» mở Trang mẫu"); if (tv is null) Environment.Exit(1);
    bool Sel(string k) => tv!.ListButtons[k].Classes.Contains("sel");
    Check(Sel("gc/gia-cong") && Luoi(tv!).Model.Get(0, 0) == "Loại", "đúng mẫu Gia công");
    Check(tv!.ListButtons.Count == 2 + 1 + 1 + 4, "danh sách có đủ mẫu 3 module: " + string.Join(" ", tv.ListButtons.Keys));
    Snap(main, "504b-trang-mau-gia-cong");
    // c) thêm cột vào mẫu Gia công, lưu → bảng trống bên Gia công có cột mới
    var m = Luoi(tv).Model; m.Set(m.RowCount, 0, "Ca làm"); W(5);
    Check(tv.HasUnsaved, "sửa mẫu → có phần chưa lưu");
    tv.ListButtons["kk/kiem-ke"].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W();
    Hop().Close(); W(); Check(Sel("gc/gia-cong") && tv.HasUnsaved, "đổi mẫu khi chưa lưu → hỏi, đóng hộp thì ở lại");
    Bam(tv, "Lưu mẫu"); Check(!tv.HasUnsaved && s.GiaCongNhap.Templates()[0].Columns.Any(c => c.Header == "Ca làm"), "lưu mẫu Gia công");
    main.Navigate("m25gc"); W(40); gv = (GiaCongView)main.PageHost.Content!; Check(Luoi(main.PageHost).Model.Columns.Any(c => c.Header == "Ca làm"), "bảng trống ở Gia công theo mẫu mới");
    // d) áp dụng cho trang đã tạo khi trang đó đang mở ở Gia công
    var goc = s.GiaCongNhap.Create("Trang gia công cũ", KhoLanh.Core.Entry.EntryService.GiaCongTpl);
    _ = gv.MoTrangMoi(goc.Id); W(40);
    Luoi(main.PageHost).Model.Set(0, 2, "VRHLBTNXECR001000IME1");   // còn gõ dở, chưa tự lưu
    main.Navigate("trangmau"); W(); tv = (TrangMauView)main.PageHost.Content!; Check(Sel("gc/gia-cong"), "quay lại Trang mẫu vẫn ở mẫu đang xem"); Bam(tv, "Áp dụng cho trang đã tạo"); var h = Hop(); W(); Snap(h, "504c-ap-dung"); Bam(h, "Áp dụng"); W(40);
    var gt = s.GiaCongNhap.Pages().First(p => p.Id == goc.Id);
    Check(gt.Columns.Any(c => c.Header == "Ca làm") && s.GiaCongNhap.Load(gt)[0].Contains("VRHLBTNXECR001000IME1"), "áp dụng mẫu: trang có cột mới, ô đang gõ còn nguyên");
    main.Navigate("m25gc"); W(40); gv = (GiaCongView)main.PageHost.Content!; Check(Luoi(main.PageHost).Model.Columns.Any(c => c.Header == "Ca làm") && Luoi(main.PageHost).Model.Get(0, 2).Length > 0, "trang đang mở ở Gia công đọc lại theo cột mới");
    // e) Kiểm kê: mẫu tự tạo → tạo trang, mở đúng trang
    main.Navigate("trangmau"); W(); tv = (TrangMauView)main.PageHost.Content!; _ = tv.Chon("kk", s.Entry.Templates().First(t => t.Name == "Kiểm kê kho 2").Id); W(); Snap(main, "504d-trang-mau-kiem-ke");
    Bam(tv, "Tạo trang từ mẫu"); var hp = Hop(); W(); hp.GetVisualDescendants().OfType<TextBox>().First().Text = "Trang từ mẫu 504";
    Nut(hp).First(b => b.IsDefault || b.Classes.Contains("primary")).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(80);
    Check(main.CurrentKey == "m9" && main.PageHost.GetVisualDescendants().OfType<ComboBox>().Any(c => c.SelectedItem?.ToString() == "Trang từ mẫu 504"), "tạo trang từ mẫu → mở trang ở Kiểm kê");
    // f) NXT Bột/Sốt: phiếu đang gõ dở vẫn còn khi mẫu cột đổi
    main.Navigate("m3sk"); W(60); var pg = Luoi(main.PageHost).Model; pg.Set(0, pg.Columns.FindIndex(c => c.Key == "maHang"), "BOT-504"); W(5);
    main.Navigate("trangmau"); W(); tv = (TrangMauView)main.PageHost.Content!; _ = tv.Chon("sk", "nhap"); W(); var sm = Luoi(tv).Model;
    int Dong(string k) => Enumerable.Range(0, sm.RowCount).First(r => sm.Get(r, 4) == k);
    sm.Set(Dong("hanDung"), 3, "x"); sm.Set(Dong("ghiChu"), 0, "Ghi chú kho"); sm.Set(Dong("maHang"), 1, "Số"); W(5);
    Check(sm.Get(Dong("maHang"), 1) == "Chữ", "cột dựng sẵn khóa kiểu"); Snap(main, "504e-trang-mau-bot-sot");
    Bam(tv, "Lưu mẫu"); var nh = s.SoKho.DocMau();
    Check(nh.Count == 2 && s.SoKho.TemplateFor("nhap").Columns.First(c => c.Key == "hanDung").Hidden && !s.SoKho.TemplateFor("xuat").Columns.First(c => c.Key == "hanDung").Hidden, "mẫu riêng phiếu nhập, phiếu xuất vẫn theo mẫu chung");
    main.Navigate("m3sk"); W(60); pg = Luoi(main.PageHost).Model;
    Check(pg.Columns.All(c => c.Key != "hanDung") && pg.Columns.Any(c => c.Header == "Ghi chú kho") && Enumerable.Range(0, pg.RowCount).Any(r => pg.Get(r, pg.Columns.FindIndex(c => c.Key == "maHang")) == "BOT-504"), "phiếu đang gõ dở giữ dòng, theo cột mới");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (mau504): " : "HỎNG (mau504): ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "napgoc") { NapGocScene(); s.Lan.Dispose(); Console.WriteLine("Xong (chỉ File đã nạp): " + outDir); return; }
void NapGocScene()
{   // 1.436: file Excel gốc của mọi lần nạp — màn hình Hệ thống › File đã nạp + cột «File gốc» ở Lịch sử nạp
    void W(int n) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ng = s.NapGoc; KhoLanh.Core.NapGoc.NapGocService.Current = ng;
    var now = DateTime.UtcNow;
    byte[] B(string x) => System.Text.Encoding.UTF8.GetBytes(x.PadRight(180_000, '.'));
    var mau = new (string Db, string Ten, string Perm, string File, double Gio, string User)[]
    {
        ("ton-kho-an-an", "Tồn kho An An", "m1", "TON KHO AN AN 16.12.2026.xlsx", 2, "admin"),
        ("ton-kho-gui", "Tồn kho gửi", "m2", "NXT KHO GUI T12.xlsx", 5, "admin"),
        ("cham-cong", "Chấm công", "m24cc", "Chi tiet cham cong 11-2026.xlsx", 26, "admin"),
        ("bao-cao-ra-dong", "Báo cáo rã đông", "m4", "Ke hoach ra dong 15.12.xlsx", 30, "admin"),
        ("ton-kho-an-an", "Tồn kho An An", "m1", "TON KHO AN AN 15.12.2026.xlsx", 50, "admin"),
        ("so-lieu-kiem-ke", "Kiểm kê · file kế toán", "m9", "So ke toan T11.xlsx", 120, "admin"),
    };
    foreach (var m in mau) ng.Save(B(m.File), m.File, 180_000, m.Db, m.Ten, m.Perm, m.User, now.AddHours(-m.Gio));
    var x = ng.Save(B("cu"), "TON KHO AN AN 20.10.2026.xlsx", 180_000, "ton-kho-an-an", "Tồn kho An An", "m1", "admin", now.AddDays(-20));
    ng.Xoa(x);
    main.Navigate("napgoc"); W(60);
    Snap(main, "v436a-file-da-nap");
}
// 1.449: SHOTS_ONLY=ro449 — Tồn vị trí: nạp file «Loại chứng từ · Ngày chứng từ · Số lệnh» → cột Ngày nhập / Loại nhập theo số RO đầu Lô (cả Sơ đồ kho).
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ro449")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ro449-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(tmp);
    var fp = System.IO.Path.Combine(tmp, "Ton theo vi tri 18.12.2026.xlsx");
    using (var wbk = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wbk.AddWorksheet("Sheet1"); var hV = new[] { "Mã hàng", "Tên hàng", "Lô (Batch)", "Vị trí", "SL Tồn", "T.Lượng" };
        for (var c = 0; c < hV.Length; c++) ws.Cell(1, c + 1).Value = hV[c];
        for (var i = 0; i < 30; i++)
        {
            var lo = i == 29 ? "LOT-KHAC" : $"5RO-{10200 + i % 12:000000} NSX/{14 + i % 3}/C1";
            ws.Cell(i + 2, 1).Value = $"VRHLBTNXECR00{1000 + i}IME1"; ws.Cell(i + 2, 2).Value = $"Tôm thẻ HLSO mẫu {i} - Xanh - HD{25 + i % 4}";
            ws.Cell(i + 2, 3).Value = lo; ws.Cell(i + 2, 4).Value = $"TG1.A.{i / 8 + 1:00}.{i % 4 + 1}.{i % 2 + 1}"; ws.Cell(i + 2, 5).Value = 20 + i; ws.Cell(i + 2, 6).Value = 10;
        }
        wbk.SaveAs(fp);
    }
    var vf = s.ViTri.ReadFile(fp); vf.Sha = "ro449"; s.ViTri.Import(vf);
    var rf = System.IO.Path.Combine(tmp, "grdflexData-RO.xlsx");
    using (var wbk = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wbk.AddWorksheet("Sheet"); ws.Cell(1, 1).Value = "Báo cáo - Kho - 08-Nhập xuất trong ngày";
        ws.Cell(3, 1).Value = "Loại chứng từ"; ws.Cell(3, 2).Value = "Ngày chứng từ"; ws.Cell(3, 3).Value = "Số  lệnh ";
        var r = 4;
        for (var i = 0; i < 11; i++)   // thiếu RO 10211 → dòng đó chưa có ngày
        {
            if (i == 0) ws.Cell(r++, 1).Value = "Nhập sản xuất ";
            for (var k = 0; k < 3; k++) { ws.Cell(r, 1).Value = i % 4 == 3 ? "Nhập gởi kho" : "Nhập sản xuất"; ws.Cell(r, 2).Value = new DateTime(2026, 12, 1).AddDays(i); ws.Cell(r, 3).Value = $"5RO-{10200 + i:000000}"; r++; }
        }
        ws.Column(2).Style.NumberFormat.Format = "dd/MM/yyyy";
        wbk.SaveAs(rf);
    }
    var kq = s.ViTri.ReadRoFile(rf); var plan = s.ViTri.PlanRo(kq);
    Check(kq.Phieus.Count == 11 && plan.Moi == 11, $"đọc file RO: {kq.Phieus.Count} số RO, mới {plan.Moi}");
    s.ViTri.ImportRo(kq, plan);
    var r0 = s.ViTri.Rows.First(x => x.Lo.StartsWith("5RO-010203"));
    Check(s.ViTri.NgayNhap(r0) == "04/12/2026" && s.ViTri.LoaiNhap(r0) == "Nhập gởi kho", "Lô 5RO-010203 → 04/12/2026 · Nhập gởi kho");
    main.Width = 1366; main.Height = 768;
    main.Navigate("m7"); W(80);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    tc.SelectedIndex = 1; W(40);
    // tài khoản quản trị: tab 1 = Lập phiếu xuất (bảng tồn nằm trong hộp «Chọn hàng từ tồn») → kiểm bảng tồn qua mô hình, chụp bảng phiếu có vài dòng
    var vtv = main.PageHost.GetVisualDescendants().OfType<ViTriView>().First();
    var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var gm = (KhoLanh.Core.Grid.GridModel)typeof(ViTriView).GetField("_gm", BF)!.GetValue(vtv)!;
    var cn = gm.Columns.ToList().FindIndex(c => c.Header == "Ngày nhập");
    Check(cn >= 0 && Enumerable.Range(0, gm.RowCount).Count(rr => gm.Get(rr, cn).Length > 0) >= 20, $"bảng tồn có cột Ngày nhập đã điền ({(cn < 0 ? 0 : Enumerable.Range(0, gm.RowCount).Count(rr => gm.Get(rr, cn).Length > 0))}/{gm.RowCount})");
    var dr = (Dictionary<int, double>)typeof(ViTriView).GetField("_draft", BF)!.GetValue(vtv)!;
    foreach (var i in new[] { 0, 3, 7, 12, 29 }) dr[i] = 5;
    typeof(ViTriView).GetMethod("RenderDraftGrid", BF)!.Invoke(vtv, null); W(20);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsVisible && x.Model.Columns.Any(c => c.Header == "Ngày nhập"));
    g.Select(0, g.Model.Columns.Count - 1); W(10);
    Snap(main, "v449a-ton-vi-tri-ngay-nhap");
    tc.SelectedIndex = 0; W(40);
    Snap(main, "v449b-nap-file-ro");
    main.Navigate("m8"); W(100);
    var sdTc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); sdTc.SelectedIndex = 1; W(40);
    var sg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().FirstOrDefault(x => x.IsVisible && x.Model.Columns.Any(c => c.Header == "Ngày nhập"));
    Check(sg is not null && sg.Model.RowCount > 0, "Sơ đồ kho › danh sách vị trí có cột Ngày nhập");
    Snap(main, "v449c-so-do-ngay-nhap");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (ro449): " : "HỎNG (ro449): ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ktvt438")
{   // 1.438: Tồn kho › Kiểm tra vị trí — vị trí kiểm kê thực tế ↔ Tồn theo vị trí, liệt kê dòng sai vị trí để chuyển trên phần mềm kho
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var tmp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ktvt-" + Guid.NewGuid().ToString("N")[..6]); Directory.CreateDirectory(tmp);
    var fp = System.IO.Path.Combine(tmp, "Ton theo vi tri 15.12.2026.xlsx");
    // phần mềm kho: (vị trí, mã, tên, lô, số kiện)
    var pm = new List<(string Vt, string Ma, string Ten, string Lo, int Sl)>();
    string Ma(int i) => $"VRHLBTNXECR00{1000 + i}IME1";
    for (var i = 0; i < 24; i++) pm.Add(($"TG1.A.{i / 8 + 1:00}.{i % 4 + 1}.{i % 2 + 1}", Ma(i), "Tôm thẻ HLSO mẫu " + i, $"L2512-{i + 1:00}", 20 + i));
    for (var i = 24; i < 36; i++) pm.Add(($"TG2.E.{(i - 24) / 6 + 1:00}.{i % 3 + 1}.{i % 4 + 1}", Ma(i), "Tôm PD mẫu " + i, $"L2511-{i - 20:00}", 30 + i % 9));
    pm.Add(("TG2.Z.01.1.1", Ma(40), "Tôm PD tạm 41/50 mẫu", "L2512-40", 61));
    pm.Add(("TG1.Z.01.1.1", Ma(41), "Tôm HLSO 16/20 mẫu", "L2512-41", 55));
    using (var wbk = new ClosedXML.Excel.XLWorkbook())
    {
        var ws = wbk.AddWorksheet("Sheet1"); var hV = new[] { "Mã hàng", "Tên hàng", "Lô (Batch)", "Vị trí", "SL Tồn", "T.Lượng" };
        for (var c = 0; c < hV.Length; c++) ws.Cell(1, c + 1).Value = hV[c];
        for (var i = 0; i < pm.Count; i++) { var x = pm[i]; ws.Cell(i + 2, 1).Value = x.Ma; ws.Cell(i + 2, 2).Value = x.Ten; ws.Cell(i + 2, 3).Value = x.Lo; ws.Cell(i + 2, 4).Value = x.Vt; ws.Cell(i + 2, 5).Value = x.Sl; ws.Cell(i + 2, 6).Value = 10; }
        wbk.SaveAs(fp);
    }
    var vf = s.ViTri.ReadFile(fp); vf.Sha = "ktvt438"; s.ViTri.Import(vf);
    // thực tế: đa số đúng chỗ; vài mã nằm ô khác, 1 mã còn ở Z trên phần mềm, 1 ô thiếu số, 1 ô thừa
    var tt = pm.Where(x => !x.Vt.Contains(".Z.")).Select(x => (x.Vt, x.Ma, x.Lo, x.Sl)).ToList();
    void Move(int i, string to) { var x = tt[i]; tt[i] = (to, x.Ma, x.Lo, x.Sl); }
    Move(2, "TG1.A.01.4.2"); Move(9, "TG1.A.03.1.1"); Move(26, "TG2.E.02.3.4");
    Move(0, "TG1.A.01.1.2");                                                                          // 1.439: đổi khoang cùng tầng → không tính sai
    { var x = tt[14]; tt[14] = (x.Vt, x.Ma, x.Lo, 30); tt.Add(("TG1.A.03.4.2", x.Ma, x.Lo, 4)); }   // 34 kiện: 30 đúng chỗ, 4 ở ô khác
    { var x = tt[5]; tt[5] = (x.Vt, x.Ma, x.Lo, x.Sl - 5); }                                       // thiếu 5 kiện
    tt.Add(("TG2.E.01.2.1", Ma(40), "L2512-40", 61));                                                // phần mềm còn ở Z
    tt.Add(("TG2.E.02.1.1", Ma(50), "L2512-50", 16));                                                // thừa, phần mềm không có
    foreach (var old in s.Entry.Pages()) s.Entry.Delete(old.Id, forever: true);   // bỏ trang mẫu của cảnh khác → ảnh chỉ có đợt này
    var kkTpl = KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke");
    var page = s.Entry.Create($"Kiểm kê TG1 A, TG2 E {DateTime.Today:dd/MM/yyyy}", kkTpl);
    var cols = page.Columns.Select(c => c.Header).ToList();
    string[] Row((string Vt, string Ma, string Lo, int Sl) x)
    {
        var r = new string[cols.Count];
        for (var c = 0; c < cols.Count; c++) r[c] = cols[c] switch { "Vị trí" => x.Vt, "Mã hàng" => x.Ma, "Lô" => x.Lo, "Trọng lượng" => "10", "Số lượng" => x.Sl.ToString(), "Ngày nhập" => DateTime.Today.ToString("dd/MM/yyyy"), _ => "" };
        return r;
    }
    s.Entry.Save(page, page.Columns, tt.Select(x => (IReadOnlyList<string>)Row(x)).ToList());
    Console.WriteLine("  · cột trang kiểm kê: " + string.Join(", ", cols));
    var svc = s.KiemTraViTri; svc.Load();
    Console.WriteLine($"  · sai vị trí {svc.R.SaiViTri.Count} · lệch {svc.R.LechSl.Count} · đúng {svc.R.NDung} · ô {svc.R.NCells} · dãy {svc.R.NDays}");
    foreach (var x in svc.R.SaiViTri) Console.WriteLine($"    {x.Ma} {x.Lo} {x.Tu} → {x.Den} {x.Kien} {x.Note}");
    foreach (var x in svc.R.LechSl.Take(20)) Console.WriteLine($"    lệch {x.Ma} {x.Vt} {x.PhanMem}/{x.ThucTe} {x.Chenh}");
    Check(svc.R.SaiViTri.Any(x => x.Tu == "TG2.Z" && x.Den == "TG2.E.01.2.1" && x.Kien == 61), "mã còn ở Z trên phần mềm → gợi ý TG2.Z → TG2.E.01.2.1");
    Check(svc.R.SaiViTri.Any(x => x.Ma == Ma(2) && x.Den == "TG1.A.01.4.2"), "mã nằm ô khác → 1 dòng sai vị trí");
    Check(svc.R.SaiViTri.Any(x => x.Ma == Ma(14) && x.Kien == 4), "34 kiện: 4 kiện ở ô khác");
    Check(!svc.R.SaiViTri.Any(x => x.Ma == Ma(0)) && !svc.R.LechSl.Any(x => x.Ma == Ma(0)), "đổi khoang cùng tầng (TG1.A.01.1.1 → .1.2) không tính sai");
    Check(svc.R.LechSl.Any(x => x.Ma == Ma(5) && x.Chenh == -5) && svc.R.LechSl.Any(x => x.Ma == Ma(50) && x.Chenh == 16), "thiếu 5 / thừa 16 → Lệch số lượng");
    main.Width = 1366; main.Height = 768;
    main.Navigate("m9vt"); W(80);
    var v = main.PageHost.GetVisualDescendants().OfType<KiemTraViTriView>().FirstOrDefault();
    Check(v is not null, "mở được Tồn kho › Kiểm tra vị trí");
    var grids = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().ToList();
    Check(grids.Count == 2 && grids[0].Model.RowCount == svc.R.SaiViTri.Count && grids[1].Model.RowCount == svc.R.LechSl.Count, "2 bảng đủ dòng");
    Snap(main, "v438a-kiem-tra-vi-tri");
    var tim = main.PageHost.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText == "Tìm mã, vị trí…");
    tim.Text = "TG2"; W(20);
    Check(grids[0].Model.RowCount < svc.R.SaiViTri.Count && grids[0].Model.RowCount > 0, "tìm «TG2» lọc bảng");
    Check(Enumerable.Range(0, grids[0].Model.RowCount).All(r => Enumerable.Range(0, grids[0].Model.Columns.Count).Any(c => grids[0].Model.Get(r, c).Contains("TG2"))), "dòng còn lại đều có «TG2»");
    Snap(main, "v438b-kiem-tra-vi-tri-tim");
    var xp = System.IO.Path.Combine(tmp, "kiem-tra-vi-tri.xlsx"); svc.Export(xp, "", "");
    using (var wb = new ClosedXML.Excel.XLWorkbook(xp)) Check(wb.Worksheets.Count == 2 && wb.Worksheet(1).LastRowUsed()!.RowNumber() == 3 + svc.R.SaiViTri.Count, "Excel 2 sheet, đủ dòng sai vị trí");
    {   // 1.459: làm phiếu xuất (trừ Tồn theo vị trí) ở ô đã đếm đúng → Kiểm tra vị trí vẫn so với tồn FILE GỐC, không sinh lệch
        var (nSai, nLech) = (svc.R.SaiViTri.Count, svc.R.LechSl.Count);
        s.ViTri.Load(); var ix = s.ViTri.Rows.FindIndex(r => r.MaGoc == Ma(3));
        s.ViTri.CreateSlip(new() { new(ix, 10) }, false, "xuatxa", DateTime.Today, "");
        s.ViTri.Load(); Check(s.ViTri.Rows[ix].Sl == pm[3].Sl - 10, "phiếu xuất đã trừ Tồn theo vị trí 10 kiện");
        svc.Load();
        Console.WriteLine("  · nguồn: " + svc.NguonText);
        Check(svc.R.SaiViTri.Count == nSai && svc.R.LechSl.Count == nLech && !svc.R.LechSl.Any(x => x.Ma == Ma(3)), "(1.459) so với tồn file gốc: phiếu xuất không làm lệch ô đã đếm");
        Check(svc.NPhieuCong == 1 && svc.SlCong == 10 && svc.NguonText.Contains("cộng lại 1 phiếu"), "(1.459) dòng nguồn ghi đã cộng lại 1 phiếu xuất");
        main.Navigate("tongquan"); W(20); main.Navigate("m9vt"); W(80);
        Snap(main, "v459-kiem-tra-vi-tri-file-goc");
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (ktvt438): " : "HỎNG (ktvt438): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.469: tab Báo Cáo An An bảng lớn tính ở luồng nền, app không đứng: SHOTS_ONLY=baocao469 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "baocao469")
{
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    main.Width = 1366; main.Height = 768; main.Navigate("m1"); W(60);
    var v = main.PageHost.GetVisualDescendants().OfType<AnAnView>().First(); var tabs = v.GetVisualDescendants().OfType<TabControl>().First();
    var d = s.AnAn.D; var mau = d.Rows.ToList();
    while (d.Rows.Count < 12000) d.Rows.AddRange(mau.Select(r => r.ToArray()));
    d.Invalidate(); tabs.SelectedIndex = 0; W(5);
    var sw = System.Diagnostics.Stopwatch.StartNew(); tabs.SelectedIndex = 1; var bam = sw.ElapsedMilliseconds;
    Check(v.DangTinhBc && !d.BaoCaoNong && !tabs.IsEnabled, $"bấm tab Báo Cáo trả lại ngay ({bam} ms), đang tính ở nền");
    Snap(main, "v469a-dang-tinh");
    for (var i = 0; i < 400 && v.DangTinhBc; i++) { Thread.Sleep(25); Pump(); }
    W(10); Check(!v.DangTinhBc && d.BaoCaoNong && tabs.IsEnabled && tabs.SelectedIndex == 1, $"tính xong, mở khóa trang ({sw.ElapsedMilliseconds} ms)");
    Snap(main, "v469b-bao-cao");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (baocao469): " : "HỎNG (baocao469): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.468: đồng bộ LAN xong có thay đổi → trang đang mở tự đọc lại tại chỗ: SHOTS_ONLY=dongbo468 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dongbo468")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    void Input(DateTime at) => typeof(MainWindow).GetField("_lastInput", BF)!.SetValue(main, at);
    main.Width = 1366; main.Height = 768;
    MainWindow.CacheEnabled = true;
    foreach (var (key, db) in new[] { ("m1", "ton-kho-an-an"), ("m2", "ton-kho-gui"), ("lx", "tong-quan") })
    {
        main.Navigate(key); W(60);
        if (main.PageHost.Content is not Control page || main.CurrentKey != key) { Console.WriteLine("  (bỏ qua " + key + ")"); continue; }
        var reload = 0; page.AttachedToVisualTree += (_, _) => reload++;
        var tabs = page.GetVisualDescendants().OfType<TabControl>().FirstOrDefault();
        if (tabs is not null && tabs.ItemCount > 1 && key != "m2") { tabs.SelectedIndex = 1; W(); }   // m2: dữ liệu mẫu không có tồn gửi → trang luôn về tab nạp file
        var tab = tabs?.SelectedIndex;
        var deps = ((IEnumerable<string>)typeof(MainWindow).GetMethod("DepsOf", BF)!.Invoke(main, new object[] { key })!).ToList();
        var d = deps.Contains(db) ? db : deps.First();
        s.Modules.WriteSheets(d, new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["zz-468"] = new() });
        Input(DateTime.UtcNow);
        typeof(MainWindow).GetMethod("OnDuLieuMoi", BF)!.Invoke(main, new object[] { new[] { d } }); W(5);
        Check(reload == 0, $"{key}: đang bấm / gõ thì chưa đọc lại");
        Input(DateTime.UtcNow.AddSeconds(-10));
        Check(main.TryReloadLate(), $"{key}: đọc lại khi ngừng gõ ({d})"); W(60);
        Check(reload == 1 && main.LastShowReloaded && ReferenceEquals(main.PageHost.Content, page) && tabs?.SelectedIndex == tab, $"{key}: đọc lại đúng 1 lần, giữ trang và tab đang mở ({reload} lần, tab {tab} → {tabs?.SelectedIndex})");
        Check(!main.TryReloadLate(), $"{key}: không lặp lại");
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (dongbo468): " : "HỎNG (dongbo468): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.463: Công cụ › Ngày Julian: SHOTS_ONLY=julian463 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "julian463")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    main.Width = 1366; main.Height = 768; main.Navigate("julian"); W(40);
    var v = main.PageHost.GetVisualDescendants().OfType<JulianView>().First();
    Check(v.Nam == DateTime.Today.Year && v.KetQua.StartsWith("Hôm nay"), v.KetQua);
    v.TraBox.Text = "26138"; W();
    Check(v.Nam == 2026 && v.KetQua == "Thứ hai 18/05/2026 = 138", v.KetQua);
    Snap(main, "v463a-ngay-julian");
    v.TraBox.Text = "29/2/2028"; W(); Check(v.Nam == 2028 && v.KetQua.EndsWith("= 060"), v.KetQua);
    v.TraBox.Text = "29/2/2026"; W(); Check(v.KetQua.Contains("không có thật"), v.KetQua);
    v.TraBox.Text = "26138"; W();
    {   // 1.535: rê chuột (thật) → sáng cả dòng ngày + tên tháng; rời đi thì trả nền cũ
        string Nen(int r, int m) => v.OBang(r, m).Background?.ToString() ?? "";
        void Toi(int r, int m) { var o = v.OBang(r, m); main.MouseMove(o.TranslatePoint(new Avalonia.Point(o.Bounds.Width / 2, o.Bounds.Height / 2), main)!.Value); W(4); }
        string goc12 = Nen(12, 3), gocTd = Nen(0, 9), vang = Nen(18, 5);
        Toi(12, 9); Check(v.DangRe == (12, 9) && Nen(12, 3) != goc12 && Nen(12, 0) == Nen(12, 3) && Nen(0, 9) == Nen(12, 3) && Nen(12, 9) != Nen(12, 3), "rê 12/9 → sáng dòng 12 + Tháng 9, ô dưới chuột đậm hơn");
        W(30); Snap(main, "v535-re-chuot-theo-dong");
        Toi(18, 9); Check(Nen(12, 3) == goc12 && Nen(18, 3) != goc12 && Nen(18, 5) == vang, "sang dòng 18 → dòng 12 trả nền cũ, ô đang tra vẫn vàng");
        Toi(30, 2); Check(v.DangRe == (30, 2), "ô trống 30/2 vẫn sáng dòng 30, không lỗi");
        main.MouseMove(new Avalonia.Point(5, 5)); W(4); Check(v.DangRe == (0, 0) && Nen(18, 3) == goc12 && Nen(0, 9) == gocTd, "chuột rời bảng → hết sáng");
    }
    var tabs = v.GetVisualDescendants().OfType<TabControl>().First(); tabs.SelectedIndex = 1; W();
    var g = v.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    Check(g.Model.RowCount == 365 && g.Model.Get(137, 1) == "18/05/2026", $"danh sách {g.Model.RowCount} dòng, dòng 138 = {g.Model.Get(137, 1)}");
    Snap(main, "v463b-ngay-julian-danh-sach");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (julian463): " : "HỎNG (julian463): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.494: Tổng quan — dòng tra kháng sinh + popup: SHOTS_ONLY=traks494 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "traks494")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    {   // 12 lô mẫu: lô 7 có 2 đợt, một đợt kiểm lại (MKS chờ 2); lô 11 không đạt
        var ds = KhoLanh.Core.KhangSinh.KhangSinhCore.DefaultRules(); var rows = new System.Text.Json.Nodes.JsonArray();
        (string Dat, string Ky, System.Text.Json.Nodes.JsonObject In) Tinh(string k, string v)
        {
            var i = KhoLanh.Core.KhangSinh.KhangSinhCore.FieldKeys.ToDictionary(x => x, x => x == k ? v : "ND"); var r = KhoLanh.Core.KhangSinh.KhangSinhCore.PickBest(ds, i)!;
            return (r.Dat, r.KyHieu, KhoLanh.Core.KhangSinh.KhangSinhCore.InputsJson(i));
        }
        void Lo(int lo, int truoc, string k, string v, (string k, string v)? lai = null)
        {
            var d = DateTime.Today.AddDays(-truoc); var a = Tinh(k, v);
            var j = new System.Text.Json.Nodes.JsonObject { ["date"] = d.ToString("yyyy-MM-dd"), ["batch"] = lo.ToString(), ["note"] = lo % 3 == 0 ? "MINH HẢI" : "", ["dat"] = a.Dat, ["kyhieu"] = a.Ky, ["inputs"] = a.In, ["source"] = "lan1-import" };
            if (lai is { } l) { var b = Tinh(l.k, l.v); j["lan2"] = new System.Text.Json.Nodes.JsonObject { ["mau"] = $"MKS chờ 2 · Lô: {lo} ({d:dd.MM.yy})", ["date"] = d.AddDays(2).ToString("yyyy-MM-dd"), ["stt"] = 2, ["dat"] = b.Dat, ["kyhieu"] = b.Ky, ["inputs"] = b.In }; }
            rows.Add(new System.Text.Json.Nodes.JsonObject { ["key"] = $"s:batch:{d:yyyy-MM-dd}:{lo}:t{truoc}", ["value"] = j.ToJsonString() });
        }
        for (var i = 5; i <= 14; i++) Lo(i, i < 10 ? 4 : 3, i == 11 ? "aoz" : i % 2 == 0 ? "oxy" : "enro", i == 11 ? "1.4" : i == 7 ? "12.5" : i % 2 == 0 ? "6" : "4.2", i == 7 ? ("enro", "8.1") : null);
        Lo(7, 34, "cap", "ND"); Lo(16, 20, "sulfo", "7.5");
        s.Modules.WriteSheets(KhoLanh.Core.KhangSinh.KhangSinhService.Db, new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { [KhoLanh.Core.KhangSinh.KhangSinhService.Sheet] = rows });
    }
    main.Width = 1366; main.Height = 768; main.Navigate("lx"); W(60);
    TextBox Tim() => main.PageHost.GetVisualDescendants().OfType<TextBox>().First(t => (t.PlaceholderText ?? "").StartsWith("Tra kháng sinh"));
    void Phim(Avalonia.Input.Key k) { main.KeyPress(k, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null); W(4); }
    Snap(main, "v494a-dong-tra-khang-sinh");
    Tim().Focus(); Tim().Text = "7"; W(2); Phim(Avalonia.Input.Key.Enter); W(20);
    var p = TraKhangSinh.DangMo; Check(p is not null && p.KetQua.Count == 2 && p.KetQua.All(r => r.Batch == "7"), $"gõ 7 + Enter → popup {p?.KetQua.Count} lô 7");
    Check(p!.OTim.IsFocused, "con trỏ ở ô tìm trong popup");
    Phim(Avalonia.Input.Key.Down); W(4); Snap(main, "v494b-popup-theo-lo");
    p.OTim.Text = ""; W(6); Check(p.KetQua.Count == 8, "xóa ô tìm → 8 lô mới nhất"); Snap(main, "v494c-popup-moi-nhat");
    p.OTim.Text = "mks2"; W(6); Check(p.KetQua.Count == 1, $"mks2 → {p.KetQua.Count} lô");
    p.ChonKieu(false); W(6); p.OChiTieu[0].Text = "8"; p.OChiTieu[5].Text = "0.3"; W(6);
    Check(p.KetQuaChiTieu?.KyHieu == "03.N-EU-H", "Enro 8 · AOZ 0.3 → " + p.KetQuaChiTieu?.KyHieu); Snap(main, "v494d-popup-chi-tieu");
    Phim(Avalonia.Input.Key.Escape); W(4);
    Check(TraKhangSinh.DangMo is null && main.PageHost.GetVisualDescendants().OfType<TongQuanView>().Any() && Tim().IsFocused && Tim().Text == "", "Esc đóng popup, vẫn ở Tổng quan, con trỏ về dòng tìm");
    // 1.498: không bấm Enter — gõ từng phím thật, ngừng gõ là popup tự mở, gõ tiếp vào ô trong popup; nút Tìm
    var ng = DateTime.Today.AddDays(-34); main.KeyTextInput("L7"); W(3); Check(TraKhangSinh.DangMo is null, "đang gõ → chưa mở"); main.KeyTextInput($" {ng:d.M}"); W(40);
    p = TraKhangSinh.DangMo; Check(p?.KetQua.Count == 1 && p.OTim.IsFocused, $"ngừng gõ «L7 {ng:d.M}» → tự mở, {p?.KetQua.Count} lô"); main.KeyTextInput($".{ng:yyyy}"); W(6);
    Check(p?.OTim.Text == $"L7 {ng:d.M.yyyy}" && p.KetQua.Count == 1, $"gõ tiếp trong popup → «{p?.OTim.Text}»");
    p!.OTim.Text = "L7 22.5.2020"; W(6); Check(p.KetQua.Count == 2, "sai ngày → gợi ý 2 ngày khác của lô 7"); Snap(main, "v498-goi-y");
    Phim(Avalonia.Input.Key.Escape); W(40); Check(TraKhangSinh.DangMo is null && Tim().Text == "", "Esc đóng, không tự mở lại");
    Tim().Text = "16"; Snap(main, "v498-dong-tim"); { var nt = Tim().GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Tìm"); var q = nt.TranslatePoint(new Avalonia.Point(nt.Bounds.Width / 2, nt.Bounds.Height / 2), main)!.Value; main.MouseDown(q, Avalonia.Input.MouseButton.Left); main.MouseUp(q, Avalonia.Input.MouseButton.Left); W(4); }
    Check(TraKhangSinh.DangMo?.KetQua.Count == 1, "bấm nút Tìm → mở"); Phim(Avalonia.Input.Key.Escape); W(4);
    Phim(Avalonia.Input.Key.Enter); W(10); Check(TraKhangSinh.DangMo is not null, "Enter trống → mở");
    main.MouseDown(new Avalonia.Point(20, 740), Avalonia.Input.MouseButton.Left); main.MouseUp(new Avalonia.Point(20, 740), Avalonia.Input.MouseButton.Left); W(4);
    Check(TraKhangSinh.DangMo is null, "bấm ra ngoài → đóng");
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Dark, 1); W(10); Phim(Avalonia.Input.Key.Enter); W(20); Snap(main, "v494e-popup-toi");
    TraKhangSinh.DangMo?.Dong(); KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Light, 1); main.Width = 700; W(20); Snap(main, "v494f-cua-so-hep");
    Phim(Avalonia.Input.Key.Enter); W(20); Snap(main, "v494g-popup-hep");
    TraKhangSinh.DangMo?.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Mở Kết quả kháng sinh").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(40);
    Check(TraKhangSinh.DangMo is null && main.PageHost.GetVisualDescendants().OfType<KhangSinhView>().Any(), "«Mở Kết quả kháng sinh» → sang module, popup đóng");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (traks494): " : "HỎNG (traks494): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.470: Tồn vị trí › Phiếu xuất › «Tách mã ra phiếu mới» — tích dòng = SL tách tự điền đủ, sửa tay được: SHOTS_ONLY=tachma470 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "tachma470")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var vt = s.ViTri; vt.Load(); var P = vt.Rows.Select((r, i) => (r, i)).Where(x => x.r.Sl >= 40 && x.r.Vt.Length > 0).Select(x => x.i).Take(8).ToList();
    var id = vt.CreateSlip(P.Select((k, n) => new KhoLanh.Core.ViTri.ViTriService.Pick(k, 10 + n)).ToList(), false, "xuatxa", DateTime.Today, "").Id;
    main.Width = 1366; main.Height = 768; main.Navigate("m7"); W(60);
    var v = main.PageHost.GetVisualDescendants().OfType<ViTriView>().First();
    v.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 2; W(30);
    v.GetVisualDescendants().OfType<KhoLanh.App.Controls.DanhSachChiTiet>().First(x => x.IsEffectivelyVisible).GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First().Select(0, 0); W(10);
    _ = (Task)typeof(ViTriView).GetMethod("SplitLines", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(v, null)!; W(20);
    var d = main.OwnedWindows.Last(); var g = d.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(); var m = g.Model;
    void Tick(int r) { var q = g.TranslatePoint(new Avalonia.Point(57, g.TopH + 26 * r + 13), d)!.Value; d.MouseDown(q, Avalonia.Input.MouseButton.Left); d.MouseUp(q, Avalonia.Input.MouseButton.Left); W(4); }
    Check(m.RowCount == 8 && Enumerable.Range(0, 8).All(r => m.Get(r, 4) == ""), "mở hộp: 8 dòng, SL tách trống");
    Tick(1); Tick(2); Tick(4);
    Check(new[] { 1, 2, 4 }.All(r => m.Get(r, 4) == m.Get(r, 3) && m.Get(r, 3) != "") && m.Get(0, 4) == "", $"tích dòng → SL tách = SL phiếu ({m.Get(1, 4)}, {m.Get(2, 4)}, {m.Get(4, 4)})");
    Tick(4); Check(m.Get(4, 4) == "", "bỏ tích → SL tách xóa");
    m.SetCells(new[] { (2, 4, "3") }.ToList()); W(4); Check(m.Get(2, 4) == "3" && g.CheckedRows.SequenceEqual(new[] { 1, 2 }), "sửa tay 3: giữ số, dòng vẫn tích");
    Snap(d, "v470-tach-ma");
    var btn = d.GetVisualDescendants().OfType<Button>().First(b => b.Content as string == "Tách ra phiếu mới"); var p = btn.TranslatePoint(new Avalonia.Point(0, btn.Bounds.Height), d)!.Value;
    Check(p.Y <= d.ClientSize.Height, $"nút Tách không bị cắt ({p.Y:0} / {d.ClientSize.Height:0})");
    double want = double.Parse(m.Get(1, 3), System.Globalization.CultureInfo.InvariantCulture) + 3;
    btn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(20);
    var ns = vt.Slips.FirstOrDefault(x => x.Id != id && x.GhiChu.StartsWith("Tách từ"));
    Check(ns is not null && Math.Abs(ns.TongSl - want) < 1e-6, $"phiếu mới SL {ns?.TongSl} (cần {want})");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (tachma470): " : "HỎNG (tachma470): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.507: Sơ đồ kho › Phiếu In vị trí — in kèm vị trí trống, bỏ nút khóa, tab Lưu trữ: SHOTS_ONLY=luutru507 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "luutru507")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    main.Width = 1366; main.Height = 726; main.Navigate("m8"); W(40);
    var v = (SoDoView)main.PageHost.Content!;
    T F<T>(string n) => (T)typeof(SoDoView).GetField(n, bf)!.GetValue(v)!;
    IEnumerable<string> Nut() => main.PageHost.GetVisualDescendants().OfType<Button>().Where(b => b.IsEffectivelyVisible).Select(b => b.Content as string ?? "");
    Check(!Nut().Any(t => t.Contains("Khóa kiểm kê")), "không còn nút «Khóa kiểm kê…»");
    Check(Nut().Any(t => t.StartsWith("Mở khóa")), "phần đã khóa từ trước vẫn có nút «Mở khóa…»");
    main.PageHost.GetVisualDescendants().OfType<TabControl>().First().SelectedIndex = 4; W();
    var k = F<KhoLanh.Core.SoDo.SoDoService.KkSheet>("_k"); var trong = k.EmptyCount;
    Check(trong > 0 && F<TextBlock>("_kInfo").Text!.Contains($"kèm {trong} vị trí trống"), $"dòng thông tin: {F<TextBlock>("_kInfo").Text}");
    Snap(main, "507a-phieu-in");
    var f = Path.Combine(outDir, "507-phieu.xlsx"); s.SoDo.ExportKk(f, k);
    void Luu(string cach) { var t = (Task)typeof(SoDoView).GetMethod("LtLuu", bf)!.Invoke(v, new object[] { F<KhoLanh.Core.SoDo.SoDoService.KkSheet>("_k"), cach })!; for (var i = 0; i < 200 && !t.IsCompleted; i++) W(1); }
    Luu("In"); Luu("Excel");
    // chọn nhiều dãy + nhiều tầng khi in theo tầng (bấm chuột thật vào ô chọn để chắc bảng mở được)
    F<ComboBox>("_kTheo").SelectedIndex = 1; W();
    var cd = F<KhoLanh.App.Controls.ChonNhieu>("_kDay"); var ct = F<KhoLanh.App.Controls.ChonNhieu>("_kTang");
    Check(cd.Chon.Count == 0, "sang «In theo tầng» → mọi dãy");
    // 1.514: bấm chuột thật vào TÊN từng mục (không gán IsChecked) → bảng không đóng, chọn được nhiều
    void Bam(Control c, double x) { var top = TopLevel.GetTopLevel(c)!; var pt = c.TranslatePoint(new Avalonia.Point(x, c.Bounds.Height / 2), top)!.Value; top.MouseDown(pt, Avalonia.Input.MouseButton.Left); top.MouseUp(pt, Avalonia.Input.MouseButton.Left); W(6); }
    void BamTen(KhoLanh.App.Controls.ChonNhieu c, int n) { var o = c.O.First(x => (int)x.Tag! == n); Bam(o, o.Bounds.Width - 8); Check(c.Bang is { IsOpen: true } && o.IsChecked == true, $"bấm chữ «{o.Content}» → tích, bảng vẫn mở"); }
    Bam(ct, ct.Bounds.Width / 2); BamTen(ct, 3); BamTen(ct, 4); Bam(ct.Xong, 10); W();
    Check(ct.Chon.SequenceEqual(new[] { 3, 4 }), "chọn 2 tầng: " + ct.Text);
    var q = cd.TranslatePoint(new Avalonia.Point(cd.Bounds.Width / 2, cd.Bounds.Height / 2), main)!.Value; main.MouseDown(q, Avalonia.Input.MouseButton.Left); main.MouseUp(q, Avalonia.Input.MouseButton.Left); W(12);
    Check(cd.Bang is { IsOpen: true }, "bấm chuột mở bảng chọn dãy"); BamTen(cd, 1); BamTen(cd, 2); BamTen(cd, 3); Snap(main, "507d-chon-nhieu-day");
    foreach (var t in main.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.OverlayPopupHost>()) Console.WriteLine("  popup " + t.Bounds);
    Bam(cd.Xong, 10); W(); k = F<KhoLanh.Core.SoDo.SoDoService.KkSheet>("_k");
    Check(k.PhamVi == "Tầng 3, 4 · Dãy 01-03" && k.Pages.Count == 2, "phiếu: " + k.PhamVi); var gs = main.PageHost.GetVisualDescendants().OfType<CheckBox>().First(x => x.IsEffectivelyVisible && x.Content as string == "Gộp 1 sheet");
    Bam(gs, gs.Bounds.Width - 8); Check(gs.IsChecked == true && F<bool>("_gopSheet"), "tích «Gộp 1 sheet»"); Snap(main, "507e-nhieu-day-nhieu-tang"); Luu("In");
    s.SoDo.ExportKk(Path.Combine(outDir, "515-gop.xlsx"), k, gop: true); File.Copy(KhoLanh.Core.Services.XlsxHtml.WritePage(Path.Combine(outDir, "515-gop.xlsx"), "Phiếu", outDir), Path.Combine(outDir, "515-gop.html"), true);
    var sub = F<TabControl>("_kSub");
    sub.SelectedIndex = 1; W(); Luu("In");
    sub.SelectedIndex = 2; W(40);
    var ds = F<KhoLanh.App.Controls.SheetGrid>("_ltg");
    Check(ds.Model.RowCount == 3, $"Lưu trữ có 3 phiếu (thấy {ds.Model.RowCount})");
    ds.Select(1, 0); W(8); Check(F<List<CheckBox>>("_gopO").All(x => x.IsChecked == true), "Lưu trữ cũng đang tích Gộp 1 sheet"); Snap(main, "507b-luu-tru");
    Check(F<KhoLanh.App.Controls.SheetGrid>("_ltdg").Model.RowCount == k.Pages.Sum(p => k.PrintRows(p).Count), "chi tiết đủ dòng như lúc in, gồm vị trí trống");
    F<KhoLanh.App.Controls.DanhSachChiTiet>("_ltSplit").SetMode(0); W(8); Snap(main, "507c-luu-tru-danh-sach"); F<KhoLanh.App.Controls.DanhSachChiTiet>("_ltSplit").SetMode(1);
    sub.SelectedIndex = 0; W(); Check(F<KhoLanh.App.Controls.SheetGrid>("_kg").IsEffectivelyVisible && F<KhoLanh.Core.SoDo.SoDoService.KkSheet>("_k").Mode == "so", "về lại tab Vị trí có hàng");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (luutru507): " : "HỎNG (luutru507): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.485: Tồn vị trí — tự đưa phiếu hôm nay vào Lưu trữ theo ngày rồi đưa về: SHOTS_ONLY=luutru485 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "luutru485")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var vt = s.ViTri; vt.Load(); var P = vt.Rows.Select((r, i) => (r, i)).Where(x => x.r.Sl >= 40 && x.r.Vt.Length > 0).Select(x => x.i).ToList();
    string Tao(int tu, int n, int ngay) => vt.CreateSlip(Enumerable.Range(tu, n).Select(k => new KhoLanh.Core.ViTri.ViTriService.Pick(P[k % P.Count], 2)).ToList(), false, "xuatxa", DateTime.Today.AddDays(ngay), "").Id;
    Tao(0, 5, -1); var a = Tao(5, 6, 0); var b = Tao(12, 4, 0); var gop = vt.Merge(new() { a, b }).Id;
    main.Width = 1366; main.Height = 706; main.Navigate("m7"); W(60);
    var v = main.PageHost.GetVisualDescendants().OfType<ViTriView>().First();
    var tabs = v.GetVisualDescendants().OfType<TabControl>().First();
    // bấm chuột thật vào tên tab (không gán SelectedIndex) để chắc tab mở được
    void Tab(int i) { var t = (TabItem)tabs.Items[i]!; var q = t.TranslatePoint(new Avalonia.Point(t.Bounds.Width / 2, t.Bounds.Height / 2), main)!.Value; main.MouseDown(q, Avalonia.Input.MouseButton.Left); main.MouseUp(q, Avalonia.Input.MouseButton.Left); W(20); Check(tabs.SelectedIndex == i, $"bấm chuột mở tab «{t.Header}»"); }
    KhoLanh.App.Controls.SheetGrid DanhSach() => v.GetVisualDescendants().OfType<KhoLanh.App.Controls.DanhSachChiTiet>().First(x => x.IsEffectivelyVisible).GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    void Bam(string chu)
    {
        var n = v.GetVisualDescendants().OfType<Button>().FirstOrDefault(x => x.IsEffectivelyVisible && (x.Content as string ?? "") == chu); Check(n is not null, $"thấy nút «{chu}»"); if (n is null) return;
        n.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(12);
        var w = main.OwnedWindows.LastOrDefault(); Check(w is not null, "hộp hỏi lại hiện"); if (w is null) return;
        Snap(w, "v485-hoi-" + (chu.Contains("về") ? "ve" : "vao"));
        w.GetVisualDescendants().OfType<Button>().First(x => x.Classes.Contains("primary") || x.IsDefault).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(20);
    }
    Tab(2); var g = DanhSach(); g.SetChecked(new[] { 0 }, true); W(5); Snap(main, "v485-phieu");
    Bam("Đưa vào Lưu trữ");
    Check(vt.OpenSlips().All(x => x.Id != gop), $"phiếu {gop} rời danh sách Phiếu xuất");
    Tab(3); Snap(main, "v485-luu-tru"); g = DanhSach();
    Check(g.Model.RowCount >= 2 && g.Model.Get(0, 0) == DateTime.Today.ToString("dd/MM/yyyy"), $"Lưu trữ có dòng hôm nay ({g.Model.Get(0, 0)}, {g.Model.RowCount} dòng)");
    g.Select(0, 0); W(5); Bam("Đưa về Phiếu xuất");
    Check(vt.OpenSlips().Any(x => x.Id == gop), "đưa về lại Phiếu xuất");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (luutru485): " : "HỎNG (luutru485): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.465: Tồn vị trí › Phiếu xuất / Lưu trữ theo ngày — danh sách trái, chi tiết phải, không kéo trang: SHOTS_ONLY=chitiet465 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "chitiet465")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var vt = s.ViTri; vt.Load(); var P = vt.Rows.Select((r, i) => (r, i)).Where(x => x.r.Sl >= 40 && x.r.Vt.Length > 0).Select(x => x.i).ToList();
    var id = new List<string>();
    for (var d = 0; d < 14; d++)
        id.Add(vt.CreateSlip(Enumerable.Range(0, 6 + d * 5).Select(k => P[(d * 3 + k) % P.Count]).Distinct().Select((k, n) => new KhoLanh.Core.ViTri.ViTriService.Pick(k, 1 + n % 3)).ToList(), false, d % 4 == 2 ? "thaythung" : "xuatxa", DateTime.Today.AddDays(-d / 2), "").Id);
    vt.SetDeducted(id[1], false);
    main.Width = 1366; main.Height = 706; main.Navigate("m7"); W(60);
    var v = main.PageHost.GetVisualDescendants().OfType<ViTriView>().First();
    var tabs = v.GetVisualDescendants().OfType<TabControl>().First(); var fs = main.PageHost.GetVisualAncestors().OfType<KhoLanh.App.Controls.FillScroll>().First();
    foreach (var (t, ten) in new[] { (2, "phieu"), (3, "luu-tru") })
    {
        tabs.SelectedIndex = t; W(30);
        var sp = v.GetVisualDescendants().OfType<KhoLanh.App.Controls.DanhSachChiTiet>().First(x => x.IsEffectivelyVisible);
        var gs = sp.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().ToList(); var (l, g) = (gs[0], gs[1]);
        l.Select(0, 0); W(10); Snap(main, $"v465-{ten}");
        Check(fs.Extent.Height <= fs.Viewport.Height + 1, $"{ten}: trang không phải kéo ({fs.Extent.Height:0} / {fs.Viewport.Height:0})");
        Check(l.Bounds.Height > 400 && g.Bounds.Height > 380 && l.IsEffectivelyVisible && g.IsEffectivelyVisible, $"{ten}: bảng cao {l.Bounds.Height:0} / {g.Bounds.Height:0}");
        foreach (var x in gs) Check(!x.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ScrollBar>().Any(b => b.Orientation == Avalonia.Layout.Orientation.Horizontal && b.IsVisible), $"{ten}: không thanh cuộn ngang ({x.Bounds.Width:0})");
        var t0 = sp.TitleText; Check(!sp.Up.IsEnabled && sp.Down.IsEnabled, $"{ten}: đầu danh sách khóa ▲ — {t0}");
        sp.Down.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(5);
        Check(l.Row == 1 && sp.TitleText != t0 && sp.Up.IsEnabled, $"{ten}: ▼ sang dòng sau — {sp.TitleText}");
        l.SetChecked(new[] { 0, 2 }, true); W(5); Snap(main, $"v465-{ten}-tich");
        Check(!sp.Down.IsEnabled && sp.TitleText.StartsWith("Đang xem 2"), $"{ten}: tích 2 dòng — {sp.TitleText} · {sp.SumText}");
        l.SetChecked(new[] { 0, 2 }, false);
        // bấm đúp ô đầu của dòng 3 → chi tiết chiếm cả trang; bấm đúp dòng tiêu đề thì không
        void Dbl(double y) { var q = l.TranslatePoint(new Avalonia.Point(130, y), main)!.Value; for (var k = 0; k < 2; k++) { main.MouseDown(q, Avalonia.Input.MouseButton.Left); main.MouseUp(q, Avalonia.Input.MouseButton.Left); } W(8); }
        Dbl(l.TopH + 26 * 2 + 12);
        Check(sp.Mode.Selected == 2 && !l.IsEffectivelyVisible && l.Row == 2 && g.Bounds.Width > 1200, $"{ten}: bấm đúp mở rộng chi tiết (dòng {l.Row}, rộng {g.Bounds.Width:0})");
        Snap(main, $"v465-{ten}-chi-tiet");
        sp.SetMode(0); W(10); Snap(main, $"v465-{ten}-danh-sach");
        Check(l.Model.Columns.All(c => c.Width > 20) && !g.IsEffectivelyVisible, $"{ten}: chế độ Danh sách đủ {l.Model.ColCount} cột");
        sp.SetMode(1); W(10); Check(l.Model.Columns.Any(c => c.Width == 0) && g.IsEffectivelyVisible, $"{ten}: về Cả hai, cột gọn lại");
    }
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (chitiet465): " : "HỎNG (chitiet465): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.461: Công cụ › Ghi chú (trang kiểu Excel, dùng chung bảng + định dạng với Nhập kiểm kê): SHOTS_ONLY=ghichu461 (tự kiểm, thoát mã 1)
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ghichu461")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true; void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var BF = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
    var svc = s.GhiChu; var tpl = KhoLanh.Core.Entry.EntryService.GhiChuTpl;
    KhoLanh.Core.Entry.EntryService.PageInfo Mk(string name, string share, params string[][] rows)
    {
        var p = svc.Create(name, tpl);
        p = svc.Save(p, tpl.Columns, rows.Select(r => (IReadOnlyList<string>)r.Concat(Enumerable.Repeat("", 26 - r.Length)).ToArray()).ToList());
        return share.Length > 0 ? svc.SetShare(p.Id, share) : p;
    }
    Mk("Số điện thoại tài xế", "", new[] { "Tài xế", "Biển số", "Điện thoại" }, new[] { "Anh Tâm", "51C-123.45", "0901 000 111" });
    Mk("Việc riêng", KhoLanh.Core.Entry.EntryService.ShareRieng, new[] { "Hỏi lại định mức mạ băng" });
    var bg = Mk("Bàn giao ca", KhoLanh.Core.Entry.EntryService.ShareXem, new[] { "Bàn giao ca chiều 22/12" }, Array.Empty<string>(), new[] { "Việc", "Kho", "Kiện", "kg / kiện", "", "Ghi chú" },
        new[] { "Chờ hạ hàng LSX 26.11.097", "TG1", "120", "10", "", "Xe tới 7:30" }, new[] { "Kiểm lại dãy B, tầng 3", "TG2", "46", "12", "", "Lệch 2 kiện" }, new[] { "Hàng giữ cho khách", "TG1", "30", "9.5", "", "Không xuất trước 25/12" });
    main.Width = 1366; main.Height = 768;
    main.Navigate("ghichu"); W(50);
    var v = main.PageHost.GetVisualDescendants().OfType<GhiChuView>().First();
    var g = v.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    Task Call(string m, params object[] a) => (Task)typeof(GhiChuView).GetMethod(m, BF)!.Invoke(v, a)!;
    KhoLanh.Core.Entry.EntryService.PageInfo Cur() => (KhoLanh.Core.Entry.EntryService.PageInfo)typeof(GhiChuView).GetField("_page", BF)!.GetValue(v)!;
    Check(v.ListButtons.Count == 3 && g.IsEffectivelyVisible, "danh sách 3 trang, tự mở 1 trang");
    v.ListButtons[bg.Id].RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W();
    Check(Cur().Id == bg.Id && g.Model.Get(3, 2) == "120", "bấm danh sách mở đúng trang");
    // định dạng bằng nút dùng chung với Nhập kiểm kê
    Button Btn(string tip) => v.GetVisualDescendants().OfType<Button>().First(b => (ToolTip.GetTip(b) as string)?.StartsWith(tip) == true);
    g.Select(0, 0); var bold = (Avalonia.Controls.Primitives.ToggleButton)Btn("In đậm"); bold.IsChecked = true; bold.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    g.SelectRange(new KhoLanh.Core.Grid.CellRange(2, 0, 2, 5)); bold.IsChecked = true; bold.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
    var fmt = typeof(GhiChuView).GetField("_fmt", BF)!.GetValue(v)!; var paint = fmt.GetType().GetMethod("PaintSelection")!;
    paint.Invoke(fmt, new object[] { "#DCE6F1", false });
    g.SelectRange(new KhoLanh.Core.Grid.CellRange(4, 0, 4, 5)); paint.Invoke(fmt, new object[] { "#FFEB9C", false });
    g.Select(5, 5); paint.Invoke(fmt, new object[] { "#C00000", true }); W(4);
    Check(g.CellStyle!(0, 0) == 1 && g.CellBackground!(4, 1) is not null && g.CellForeground!(5, 5) is not null && g.CellBackground!(5, 1) is null, "đậm / nền / màu chữ đúng ô");
    // công thức cả cột E = C * D
    async Task Fx() => await Call("DoiCot", new Func<List<KhoLanh.Core.Grid.GridColumn>, List<string[]>, (List<KhoLanh.Core.Grid.GridColumn>, List<string[]>)>((c, r) => { var x = c.Select(y => y.Clone()).ToList(); x[4].Formula = "=IFERROR(C*D,\"kg\")"; return (x, r); }), 0);
    _ = Fx(); W(4);
    Check(g.Model.Get(3, 4) == "1200" && g.Model.Get(5, 4) == "285", $"công thức cả cột: {g.Model.Get(3, 4)}, {g.Model.Get(5, 4)}");
    g.Model.Set(3, 2, "100"); Check(g.Model.Get(3, 4) == "1000", "sửa ô → công thức tính lại");
    g.Model.Undo(); Check(g.Model.Get(3, 2) == "120" && g.Model.Get(3, 4) == "1200", "hoàn tác cả ô công thức");
    // chèn cột trước B: chữ cột dời, công thức dời theo, màu theo ô
    g.Select(0, 1); _ = Call("DoiCot", new Func<List<KhoLanh.Core.Grid.GridColumn>, List<string[]>, (List<KhoLanh.Core.Grid.GridColumn>, List<string[]>)>((c, r) => KhoLanh.Core.Entry.GhiChuCot.Chen(c, r, 1)), 0); W(4);
    Check(g.Model.Columns[1].Header == "B" && g.Model.Get(3, 1) == "" && g.Model.Get(3, 2) == "TG1" && g.Model.Get(3, 5) == "1200" && g.CellBackground!(4, 2) is not null, "chèn cột: chữ cột, dữ liệu, màu, công thức dời đúng");
    g.Select(0, 1); _ = Call("XoaCot"); W(4);
    Check(g.Model.Get(3, 1) == "TG1" && g.Model.ColCount == 27, "xóa cột vừa chèn");
    // dán rộng quá cột Z
    g.Model.Paste(new KhoLanh.Core.Grid.CellRange(8, 24, 8, 24), "y\tz\taa\tab"); W(2);
    Check(g.Model.Columns.Count(c => c.Key != "_bg") == 28 && g.Model.Columns[27].Header == "AB" && g.Model.Get(8, 26) == "aa" && g.Model.Get(8, 27) == "ab" && g.CellBackground!(4, 1) is not null, $"dán quá cột Z tự thêm cột ({g.Model.Columns[27].Header})");
    g.Model.Undo(); Check(g.Model.ColCount == 27 && g.CellBackground!(4, 1) is not null, "hoàn tác dán: cột thêm biến mất, màu giữ nguyên"); g.Select(3, 5);
    foreach (var (c, w) in new[] { (0, 230.0), (5, 190.0) }) g.Model.Columns[c].Width = w;
    typeof(GhiChuView).GetMethod("MarkDirty", BF)!.Invoke(v, null);
    var sv = (Task<bool>)Call("SaveAsync"); for (var i = 0; i < 100 && !sv.IsCompleted; i++) W(1); W(5);
    var back = svc.LoadWithColors(svc.Pages().First(p => p.Id == bg.Id));
    Check(sv.IsCompletedSuccessfully && sv.Result && !v.HasUnsaved && back[3][4] == "1200" && back[4][^1].Contains(":"), "tự lưu: dữ liệu + màu đọc lại đúng");
    g.Refresh(); W(5); Snap(main, "v461a-ghi-chu");
    // tìm theo nội dung (không dấu)
    var tb = v.GetVisualDescendants().OfType<TextBox>().First(x => x.PlaceholderText?.StartsWith("Tìm tên trang") == true);
    tb.Text = "tai xe"; var se = Call("SearchAsync"); for (var i = 0; i < 100 && !se.IsCompleted; i++) W(1); W(2);
    Check(v.ListButtons.Count == 1, $"tìm «tai xe» ra {v.ListButtons.Count} trang");
    Snap(main, "v461b-ghi-chu-tim");
    tb.Text = ""; _ = Call("SearchAsync"); W(5);
    var np = Call("NewPage"); W(20);
    Check(v.ListButtons.Count == 4 && Cur().Name.StartsWith("Ghi chú "), "trang mới: " + Cur().Name);
    v.NameBox.Text = "Kế hoạch tuần"; var rn = Call("RenameAsync"); W(10);
    Check(svc.Pages().Any(p => p.Name == "Kế hoạch tuần"), "đổi tên trang tại chỗ");
    Snap(main, "v461c-ghi-chu-trang-moi");
    svc.Delete(Cur().Id); typeof(GhiChuView).GetMethod("Close", BF)!.Invoke(v, null); typeof(GhiChuView).GetMethod("RefreshAll", BF)!.Invoke(v, null); W(10);
    Btn2("Thùng rác").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(10);
    v.ListButtons.Values.First().RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(10);
    Check(g.Model.ReadOnly && Cur().Deleted, "thùng rác: xem trang đã xóa, không sửa được");
    Snap(main, "v461d-ghi-chu-thung-rac");
    _ = Call("RestoreAsync"); W(10); Check(!Cur().Deleted && v.ListButtons.Count == 4, "khôi phục từ thùng rác");
    // Nhập kiểm kê vẫn định dạng như cũ qua phần dùng chung
    main.Navigate("m9"); W(60);
    Button Btn2(string t) => v.GetVisualDescendants().OfType<Button>().First(b => (b.Content as string)?.StartsWith(t) == true);
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (ghichu461): " : "HỎNG (ghichu461): ") + outDir); if (!ok) Environment.Exit(1); return;
}
// 1.442: SHOTS_ONLY=tl442 — Nhập kiểm kê: Trọng lượng mã chưa có tồn = kg/gói × số gói/thùng; trang cũ còn 1.8 (kg 1 gói) tự sửa khi mở; số sửa tay giữ khi đổi mã.
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "tl442")
{
    void W(int n = 20) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var ok = true;
    void Check(bool c, string what) { Console.WriteLine((c ? "  ✓ " : "  ✗ ") + what); ok &= c; }
    var maE = "VRHLBTNXXXR006LXXIME1"; var maF = "VRHLBTNXXXR006LXXIMF1"; var maD = "VRHLBTNXXXR006LXXIMD1";
    var th = System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read("tong-hop", "MaDaTao")) as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray();
    foreach (var c in new[] { maE, maF, maD }) th.Add(new System.Text.Json.Nodes.JsonObject { ["STT"] = th.Count + 1, ["Mã"] = c, ["Ghi chú"] = "BTP 6LXX" });
    s.Lan.Write("tong-hop", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["MaDaTao"] = th });
    foreach (var old in s.Entry.Pages()) s.Entry.Delete(old.Id, forever: true);
    var kkTpl = KhoLanh.Core.Entry.EntryService.BuiltIn.First(t => t.Id == "kiem-ke");
    var page = s.Entry.Create($"Kiểm kê TG1 BJ {DateTime.Today:dd/MM/yyyy}", kkTpl);
    var cols = page.Columns.Select(c => c.Header).ToList();
    string[] Row(string vt, string ma, string sz, string tl, string sl, string lo)
    {
        var r = new string[cols.Count];
        for (var c = 0; c < cols.Count; c++) r[c] = cols[c] switch { "Vị trí" => vt, "Mã hàng" => ma, "Size" => sz, "Trọng lượng" => tl, "Số lượng" => sl, "Tổng Net(kg)" => sl.Length > 0 && tl.Length > 0 ? (double.Parse(sl) * double.Parse(tl, System.Globalization.CultureInfo.InvariantCulture)).ToString(System.Globalization.CultureInfo.InvariantCulture) : "", "Lô" => lo, "Ngày nhập" => DateTime.Today.ToString("dd/MM/yyyy"), _ => "" };
        return r;
    }
    s.Entry.Save(page, page.Columns, new List<IReadOnlyList<string>>
    {
        Row("TG1.BJ.14.6.4", maE, "6LXX", "1.8", "10", "L3 19.07.2026"),      // bản cũ tự điền sai (kg 1 gói)
        Row("TG1.BJ.14.6.4", maF, "6LXX", "1.8", "4", "L4 19.07.2026"),
        Row("TG1.BJ.14.6.4", maD, "6LXX", "1.8", "", "L4 19.07.2026"),
        Row("TG1.BJ.14.6.4", maE, "6LXX", "11", "2", "L18 20.07.2026"),      // người dùng sửa tay → giữ
    });
    main.Width = 1366; main.Height = 768;
    main.Navigate("m6"); W(60);
    var ev = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.EntryView>().First();
    for (var i = 0; i < 100 && typeof(EntryView).GetField("_sugs", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Static)!.GetValue(null) is null; i++) { Thread.Sleep(50); Pump(); }
    ev.OpenAt(page.Id, 0); W(60);
    var g = (KhoLanh.App.Controls.SheetGrid)typeof(KhoLanh.App.Views.EntryView).GetField("_grid", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(ev)!; var m = g.Model;
    int I(string h) => Enumerable.Range(0, m.ColCount).First(c => m.Columns[c].Header == h);
    int cTl = I("Trọng lượng"), cSl = I("Số lượng"), cNet = I("Tổng Net(kg)"), cMa = I("Mã hàng");
    for (var r = 0; r < 4; r++) Console.WriteLine($"    {m.Get(r, cMa)} TL {m.Get(r, cTl)} SL {m.Get(r, cSl)} Net {m.Get(r, cNet)}");
    Check(m.Get(0, cTl) == "10.8" && m.Get(0, cNet) == "108", "IME1 1.8 → 10.8 (6 gói/thùng), Net 108");
    Check(m.Get(1, cTl) == "12.6" && m.Get(1, cNet) == "50.4", "IMF1 1.8 → 12.6 (7 gói/thùng), Net 50.4");
    Check(m.Get(2, cTl) == "9", "IMD1 1.8 → 9 (5 gói/thùng)");
    Check(m.Get(3, cTl) == "11" && m.Get(3, cNet) == "22", "số sửa tay 11 giữ nguyên");
    m.Set(3, cMa, maF); W(5);
    Check(m.Get(3, cTl) == "11", "đổi mã → giữ Trọng lượng sửa tay");
    m.Set(4, cMa, maF); m.Set(4, cSl, "3"); W(5);
    Check(m.Get(4, cTl) == "12.6" && m.Get(4, cNet) == "37.8", "gõ mã mới chưa có tồn → 12.6, Net 37.8");
    W(10);
    Snap(main, "v442-trong-luong-theo-thung");
    s.Lan.Dispose(); Console.WriteLine((ok ? "Xong (tl442): " : "HỎNG (tl442): ") + outDir); if (!ok) Environment.Exit(1); return;
}
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "menu") { s.Lan.Dispose(); Console.WriteLine("Xong (chỉ khung menu): " + outDir); return; }
if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "dm") { DmScene(); s.Lan.Dispose(); Console.WriteLine("Xong (chỉ Danh mục mã hàng): " + outDir); return; }

// Số liệu cuối kỳ (dữ liệu mẫu = bộ test đối chiếu lõi JS)
{
    void WaitCk(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    var g = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(Path.Combine(FindRepo(), "tests", "KhoLanh.Core.Tests", "Data", "ck-golden.json")))!;
    string Xl(string name, params (string sheet, string key)[] sheets)
    {
        var path = Path.Combine(Path.GetTempPath(), "kl-ck-" + name + ".xlsx");
        using var wb = new ClosedXML.Excel.XLWorkbook();
        foreach (var (sn, key) in sheets)
        {
            var ws = wb.AddWorksheet(sn); var rows = g["aoa"]![key]!.AsArray();
            for (var r = 0; r < rows.Count; r++) { var row = rows[r]!.AsArray(); for (var c = 0; c < row.Count; c++) { var v = row[c] as System.Text.Json.Nodes.JsonValue; if (v is null) continue; if (v.TryGetValue<double>(out var d)) ws.Cell(r + 1, c + 1).Value = d; else { var t = v.GetValue<string>(); if (t.Length > 0) ws.Cell(r + 1, c + 1).Value = t; } } }
        }
        wb.SaveAs(path); return path;
    }
    var ck = s.CuoiKy;
    ck.LoadFile("anan", Xl("an", ("NXT", "anan")));
    ck.LoadFile("ketoan", Xl("kt", ("NXT", "nxt"), ("Nhap lieu", "ct"), ("DMVT", "dm")));
    ck.LoadFile("gui", Xl("gui", ("TonGui", "gui")));
    var it = ck.Run().Items.First(i => i.Cands.Count > 0 && i.Cands[0].Conf == "cao");
    ck.Transfer(it.Diff > 0 ? it.Ma : it.Cands[0].Ma, it.Diff > 0 ? it.Cands[0].Ma : it.Ma, 50, "Phiếu XK ghi nhầm mã size", "kho");
    main.Navigate("m7ck"); WaitCk(1500);
    Snap(main, "36-so-lieu-cuoi-ky");
    var grid = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    var idx = Enumerable.Range(0, grid.Model.RowCount).FirstOrDefault(r => grid.Model.Get(r, 0).Contains("VRCOBTNXXXR00009010IM"));
    grid.Select(idx, 0); WaitCk(500);
    Snap(main, "36b-so-lieu-cuoi-ky-chi-tiet");
    // tab Dữ liệu nguồn: sửa 1 ô số lượng của An An (tô vàng)
    { var r0 = ck.Files["anan"].Rows[1]; ck.EditCell("anan", r0, "kg", (r0.Kg + 5).ToString(System.Globalization.CultureInfo.InvariantCulture), "kiểm lại sổ"); }
    main.Navigate("m7ck"); WaitCk(1200);
    var ckTabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible); ckTabs.SelectedIndex = 1; WaitCk(500);
    Snap(main, "36c-so-lieu-cuoi-ky-du-lieu-nguon");
    Console.WriteLine($"[CK] {ck.Result!.Kpi.Tong} mã, lệch {ck.Result.Kpi.Lech}, đã xử lý {ck.Result.Kpi.DaXuLy}");
    if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "ck") { s.Lan.Dispose(); Console.WriteLine("Xong (chỉ Số liệu cuối kỳ): " + outDir); return; }
}

// Container 3D + Scan tài liệu
{
    void Wait(int ms) { for (var i = 0; i < ms / 30; i++) { Thread.Sleep(30); Pump(); } }
    main.Navigate("m14"); Wait(300);
    s.C3d.St.Skus = KhoLanh.Core.Container3D.C3dService.DemoSkus();
    main.Navigate("m3"); main.Navigate("m14"); Wait(3000);
    var tabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
    Snap(main, "50-c3d-hang-hoa");
    tabs.SelectedIndex = 1; Wait(300); Snap(main, "50-c3d-container");
    tabs.SelectedIndex = 2; Wait(600); Snap(main, "50-c3d-3d");
    var cv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.C3dCanvas>().First();
    Console.WriteLine($"[C3D] thùng: {cv.Plan?.Boxes.Count} / {cv.Plan?.Totals.Requested}, verify {cv.Plan?.Verify.Ok}");
    var c = cv.TranslatePoint(new Point(cv.Bounds.Width * 0.5, cv.Bounds.Height * 0.55), main)!.Value;
    main.MouseMove(c); Pump(); main.MouseDown(c, Avalonia.Input.MouseButton.Left); main.MouseUp(c, Avalonia.Input.MouseButton.Left); Wait(400);
    Snap(main, "50-c3d-chon-thung");
    cv.SetPreset("door"); Wait(200); Snap(main, "50-c3d-tu-cua");
    cv.SetPreset("top"); Wait(200); Snap(main, "50-c3d-tu-tren");
    cv.SetPreset("side"); Wait(200); Snap(main, "50-c3d-nhin-ngang");
    var sv = main.PageHost.GetVisualDescendants().OfType<ScrollViewer>().First(x => x.IsEffectivelyVisible && x.Content is StackPanel);
    sv.Offset = new Vector(0, 520); Wait(300); Snap(main, "50-c3d-bao-cao");

    main.Navigate("m15"); Wait(300); Snap(main, "51-scan-trong");
    // 1.228: Scan phải mở được (1.224–1.227 lỗi NullReference ở BuildNhan vì _tabs chưa dựng) — có đủ 3 tab con
    if (!main.PageHost.GetVisualDescendants().OfType<TabControl>().Any(t => t.Items.Count == 3 && t.IsEffectivelyVisible)) { Console.WriteLine("[SCAN] LỖI: Scan không mở được / thiếu tab"); Environment.Exit(1); }
    var photo = Path.Combine(Path.GetTempPath(), "kl-scan-demo.png");
    {
        int W = 1200, H = 1600; using var bmp = new SkiaSharp.SKBitmap(W, H);
        using (var cnv = new SkiaSharp.SKCanvas(bmp))
        {
            cnv.Clear(new SkiaSharp.SKColor(120, 80, 45));
            using var path = new SkiaSharp.SKPath(); path.MoveTo(220, 180); path.LineTo(1010, 250); path.LineTo(960, 1440); path.LineTo(170, 1380); path.Close();
            using var paper = new SkiaSharp.SKPaint { Shader = SkiaSharp.SKShader.CreateLinearGradient(new SkiaSharp.SKPoint(200, 0), new SkiaSharp.SKPoint(1000, 0), new[] { new SkiaSharp.SKColor(238, 236, 230), new SkiaSharp.SKColor(150, 148, 142) }, SkiaSharp.SKShaderTileMode.Clamp), IsAntialias = true };
            cnv.DrawPath(path, paper);
            using var ink = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(25, 25, 30), IsAntialias = true, TextSize = 34 };
            using var rule = new SkiaSharp.SKPaint { Color = new SkiaSharp.SKColor(150, 160, 190), StrokeWidth = 2 };
            cnv.Save(); cnv.RotateDegrees(4, 600, 800);
            for (var i = 0; i < 18; i++) { var y = 330 + i * 60; cnv.DrawLine(250, y + 8, 930, y + 8, rule); cnv.DrawText("PHIẾU NHẬP KHO số " + (100 + i) + " — Tôm HLSO 31/40: " + (i * 37 % 400) + " kiện", 260, y, ink); }
            cnv.Restore();
        }
        using var img = SkiaSharp.SKImage.FromBitmap(bmp); using var d = img.Encode(SkiaSharp.SKEncodedImageFormat.Png, 90); File.WriteAllBytes(photo, d.ToArray());
    }
    var scan = main.PageHost.GetVisualDescendants().OfType<ScanView>().First();
    var t = scan.AddFiles(new List<string> { photo, photo }); for (var i = 0; i < 300 && !t.IsCompleted; i++) { Thread.Sleep(30); Pump(); }
    Wait(2500); Snap(main, "51-scan-ket-qua");
    {   // 1.260: con lăn trên khung xem = thu phóng
        var bfz = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var zs = (Slider)typeof(ScanView).GetField("_zoom", bfz)!.GetValue(scan)!;
        var zsv = (ScrollViewer)typeof(ScanView).GetField("_imgScroll", bfz)!.GetValue(scan)!;
        var z0 = zs.Value; var zc = zsv.TranslatePoint(new Point(zsv.Bounds.Width / 2, zsv.Bounds.Height / 2), main)!.Value;
        main.MouseMove(zc); main.MouseWheel(zc, new Vector(0, 2)); Wait(400);
        var z1 = zs.Value; main.MouseWheel(zc, new Vector(0, -4)); Wait(400); var z2 = zs.Value;
        var okz = z1 > z0 && z2 < z1;
        Console.WriteLine($"[SCAN-ZOOM] {z0:0.00} → lăn lên {z1:0.00} → lăn xuống {z2:0.00} {(okz ? "ĐẠT" : "HỎNG")}");
        zs.Value = 1; Wait(300);
        if (!okz) { s.Lan.Dispose(); Environment.Exit(1); }
    }
    var cropBtn = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Chỉnh khung cắt");
    cropBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Wait(800); Snap(main, "51-scan-khung-cat");
    var modeBtn = main.PageHost.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Màu");
    modeBtn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Wait(300);
    {   // 1.305: 2 ảnh nạp cùng lần → đổi chế độ ở trang 1 thì trang 2 đổi theo (đồng bộ bật sẵn)
        var dd = (KhoLanh.Core.Scan.ScanDoc)typeof(ScanView).GetField("_doc", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(scan)!;
        var okS = dd.Pages.Count == 2 && dd.Pages[0].Nhom.Length > 0 && dd.Pages.All(x => x.Mode == "mau" && x.Nhom == dd.Pages[0].Nhom);
        var syncBox = main.PageHost.GetVisualDescendants().OfType<CheckBox>().Any(c => c.IsEffectivelyVisible && c.Content is TextBlock ctb && (ctb.Text ?? "").StartsWith("Đồng bộ chỉnh sửa cho 2 trang"));
        Console.WriteLine($"[SCAN305] chế độ các trang: {string.Join(", ", dd.Pages.Select(x => x.Mode))} · ô đồng bộ hiện = {syncBox} {(okS && syncBox ? "ĐẠT" : "HỎNG")}");
        if (!okS || !syncBox) { s.Lan.Dispose(); Environment.Exit(1); }
    }
    var done = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Xong chỉnh khung");
    done.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Wait(2500); Snap(main, "51-scan-mau");
    {   // 1.441: «Đặt làm mặc định» lưu thông số đang chỉnh của chế độ → ảnh thêm sau (cả lần mở app sau) tự dùng; «Về mặc định của chế độ» về gốc
        var bf = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        var dd = (KhoLanh.Core.Scan.ScanDoc)typeof(ScanView).GetField("_doc", bf)!.GetValue(scan)!;
        var want = new KhoLanh.Core.Scan.ScanParams("mau", 94.35, 33.47, 74.6, true, 1.32, 80);
        foreach (var x in dd.Pages) x.P = want;
        Button B(string txt) => main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == txt);
        B("Đặt làm mặc định").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Wait(200);
        var t2 = scan.AddFiles(new List<string> { photo }); for (var i = 0; i < 300 && !t2.IsCompleted; i++) { Thread.Sleep(30); Pump(); }
        Wait(1500);
        var np = dd.Pages[^1];
        var okD = np.Mode == "mau" && Equals(np.P, want);
        var st2 = new KhoLanh.Core.Scan.ScanStore((string)typeof(KhoLanh.Core.Scan.ScanStore).GetField("_root", bf)!.GetValue(s.Scan)!, s.Session);
        okD &= Equals(st2.ModeParams("mau"), want);   // đọc lại từ đĩa như mở app lần sau
        Snap(main, "51-scan-nho-tuy-chinh");
        B("Về mặc định của chế độ").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); Wait(300);
        okD &= dd.Pages[^1].P is null && Equals(st2.ModeParams("mau"), want);
        Console.WriteLine($"[SCAN441] trang mới: {np.Mode} {np.P} · lưu đĩa đúng · về gốc giữ mặc định {(okD ? "ĐẠT" : "HỎNG")}");
        if (!okD) { s.Lan.Dispose(); Environment.Exit(1); }
    }
    if (Environment.GetEnvironmentVariable("SHOTS_ONLY") == "tools") { s.Lan.Dispose(); Console.WriteLine("Xong (chỉ công cụ): " + outDir); return; }
}

// Trợ lý hệ thống: quét chạy nền khi mở trang → đợi xong rồi chụp
main.Navigate("troly"); for (var i = 0; i < 130; i++) { Thread.Sleep(30); Pump(); }
Snap(main, "16-tro-ly-he-thong");

foreach (var (key, name) in new[] { ("users", "12-tai-khoan"), ("capnhat", "13-cap-nhat"), ("lan", "15-mang-lan"), ("audit", "14-nhat-ky"), ("m3", "21-tong-hop"), ("m4", "22-ra-dong"), ("m5", "23-doi-chieu"), ("m6", "20-nhap-lieu"), ("m7", "24-vi-tri"), ("m8", "25-so-do-kho"), ("m9", "26-doi-chieu-kiem-ke"), ("m10", "27-khang-sinh"), ("m11", "28-phieu-xuat-he-thong"), ("m12", "29-in-chung-tu-kho"), ("m13", "30-phieu-xuat-kho"), ("m1", "40-ton-kho-an-an"), ("m2", "41-ton-kho-gui") })
{
    // SHOTS_KEYS=m8,m13 → chỉ chụp các module đó (kiểm nhanh một màn hình)
    if (Environment.GetEnvironmentVariable("SHOTS_KEYS") is { Length: > 0 } onlyKeys && !onlyKeys.Split(',').Contains(key)) continue;
    main.Navigate(key);
    Snap(main, name);
    if (key == "lan")
    {
        // Phân vai theo tài khoản (giả lập đã nối Google Sheet ở máy quản trị; không gọi mạng khi chỉ mở trang).
        s.Auth.CreateUser("quanly", "Lê Văn Cường", "matkhau3", Roles.Manager);
        var sec = (Func<string, string>)KhoLanh.Core.Services.Secret.Protect;
        s.Settings.Set("acct_url", "https://script.google.com/macros/s/DEMO/exec");
        s.Settings.Set("acct_token", sec("demo-token"));
        s.Settings.Set("acct_admin_key", sec("demo-admin"));
        var lp = new KhoLanh.Core.Lan.LanPlan { On = true, Key = "demo", Port = s.Lan.Port };
        lp.Vai["admin"] = "chu"; lp.Vai["quanly"] = "duphong";
        lp.Chu = new KhoLanh.Core.Lan.LanPlan.Slot(s.Lan.MachineId, "MAY-CHU-KHO", new() { "192.168.1.10:47820" }, "", "admin");
        lp.DuPhong = new KhoLanh.Core.Lan.LanPlan.Slot("x", "MAY-VAN-PHONG", new() { "192.168.1.11:47820" }, "", "quanly");
        s.Settings.Set("lan_plan", lp.ToJson());
        main.Navigate("audit"); main.Navigate("lan");
        Snap(main, "15b-mang-lan-theo-tai-khoan");
        foreach (var k in new[] { "acct_url", "acct_token", "acct_admin_key", "lan_plan" }) s.Settings.Set(k, "");
    }
    if (key == "capnhat")
    {
        main.Navigate("ketnoi"); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
        Snap(main, "13b-ket-noi");
    }
    if (key == "m3")
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        tc.SelectedIndex = 1; Snap(main, "21b-tong-hop-bang");
        tc.SelectedIndex = 2; Snap(main, "21c-anh-xa-ten");
    }
    if (key == "m4")
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        tc.SelectedIndex = 1; Snap(main, "22b-ra-dong-bang-3");
        var days = s.RaDong.SavedRows.Select(x => x.Date).Distinct().OrderBy(x => x).TakeLast(2).Select(d => (d, s.RaDong.SavedRows.Where(x => x.Date == d).ToList())).ToList();
        KhoLanh.App.Views.DayImageRenderer.Render(days).Save(Path.Combine(outDir, "22c-ra-dong-anh-ngay.png"));
        tc.SelectedIndex = 0;
        var tg = main.PageHost.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(t => KhoLanh.App.Controls.Icon.TextOf(t.Content)?.StartsWith("Bảng chưa gộp") == true);
        tg.IsChecked = true; Snap(main, "22d-ra-dong-chua-gop"); tg.IsChecked = false;
    }
    if (key == "m5")
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        g.Select(3, 1); Snap(main, "23-doi-chieu");
        tc.SelectedIndex = 2; Snap(main, "23b-doi-chieu-lien-ket");
        tc.SelectedIndex = 3; Snap(main, "23c-doi-chieu-lich-su");
        tc.SelectedIndex = 0;
        // 1.362: file Xưởng đổi tên cột Net → «TỔNG KG»: app đề xuất, người dùng xác nhận
        {
            var xp = Path.Combine(data, "xuong.xlsx");
            using (var wb = new ClosedXML.Excel.XLWorkbook(xp)) { foreach (var w in wb.Worksheets) w.Cell(1, 4).Value = "TỔNG KG"; wb.SaveAs(xp); }
            s.DoiChieu.LinkFile("xuong", xp);
            var dcv0 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DoiChieuView>().First();
            typeof(KhoLanh.App.Views.DoiChieuView).GetMethod("RenderCompare", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(dcv0, null);
            for (var i = 0; i < 4; i++) { Thread.Sleep(30); Pump(); }
            Snap(main, "23d-doi-chieu-doi-ten-cot");
            if (!s.DoiChieu.Props.Values.Any(v => v.Any(x => x.Field == "net"))) { Console.WriteLine("[COT362] LỖI: không đề xuất khi đổi tên cột"); Environment.ExitCode = 1; }
            s.DoiChieu.ConfirmProps(s.DoiChieu.Props.Keys.First());
            typeof(KhoLanh.App.Views.DoiChieuView).GetMethod("RenderCompare", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(dcv0, null);
            for (var i = 0; i < 4; i++) { Thread.Sleep(30); Pump(); }
            Snap(main, "23e-doi-chieu-da-nho-ten-cot");
            if (s.DoiChieu.Props.Count > 0) { Console.WriteLine("[COT362] LỖI: còn hỏi sau khi xác nhận"); Environment.ExitCode = 1; }
        }
    }
    if (key == "m7")
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        var vtv = (ViTriView)main.PageHost.Content!;
        _ = vtv.OpenPickerForTest(); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
        var pw = vtv.PickerWindow!;
        var g = pw.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.Model.ColCount == 12);
        g.Model.SetCells(new[] { (0, 8, "6"), (1, 8, "x"), (2, 8, "10"), (4, 8, "4"), (6, 8, "3") });
        for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); } g.Select(2, 8); Snap(pw, "24b0-vi-tri-chon-hang");
        pw.Close(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var dg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        dg.Select(0, 8); Snap(main, "24-vi-tri");
        // 1.379: thứ tự tab hiện tại: Nạp file 0 · Lập phiếu 1 · Phiếu xuất 2 · Lưu trữ 3 · Thống kê Size 4
        tc.SelectedIndex = 2; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var sg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 9);
        sg.Select(0, 0); Snap(main, "24b-vi-tri-phieu");
        {   // 1.379: 1 khung chia 2 phần — tích 2 phiếu → chi tiết gộp bên dưới (thêm cột Mã phiếu)
            sg.SetChecked(Enumerable.Range(0, Math.Min(2, sg.Model.RowCount)), true); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
            var det = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible && x != sg).ToList();
            var ok = sg.Model.RowCount < 2 || det.Any(x => x.Model.ColCount > 0 && x.Model.Columns[0].Header == "Mã phiếu");
            Console.WriteLine($"[PHIEU379] {sg.Model.RowCount} phiếu, bảng chi tiết cùng màn hình: {det.Count}, gộp theo phiếu: {ok}");
            if (det.Count == 0 || !ok) { Console.WriteLine("[PHIEU379] LỖI: không hiện chi tiết phiếu đã tích bên dưới"); Environment.ExitCode = 1; }
            Snap(main, "24b2-vi-tri-phieu-chia-doi");
            sg.SetChecked(Enumerable.Range(0, sg.Model.RowCount), false);
        }
        tc.SelectedIndex = 3; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var ag = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 6 && x.Model.Columns[0].Header == "Ngày");
        ag.Select(0, 0); Snap(main, "24c-vi-tri-luu-tru");
        {   // 1.379: lọc cột Ngày dạng lịch tháng
            ag.Col = 0; ag.OpenFilterMenu(0); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); }
            var cal = Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(main)?.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.UniformGrid>().FirstOrDefault(u => u.Columns == 7);
            Console.WriteLine($"[LICH379] lịch tháng: {(cal is null ? "KHÔNG" : cal.Children.Count + " ô")}");
            if (cal is null) { Console.WriteLine("[LICH379] LỖI: cột ngày không mở dạng lịch"); Environment.ExitCode = 1; }
            Snap(main, "24c2-vi-tri-loc-lich");
            foreach (var w in Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(main)?.GetVisualDescendants().OfType<Button>() ?? Enumerable.Empty<Button>())
                if (KhoLanh.App.Controls.Icon.TextOf(w.Content) == "Hủy") { w.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); break; }
            for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        }
        tc.SelectedIndex = 4; Snap(main, "24d-vi-tri-size");
        tc.SelectedIndex = 0; Snap(main, "24e-vi-tri-nap-file");
        var arc = s.ViTri.Archive().Groups.First();
        KhoLanh.App.Views.SlipImageRenderer.Render(s.ViTri.ArchiveItems(arc), $"{KhoLanh.Core.ViTri.ViTriService.Loai.First(l => l.Key == arc.Loai).Title} : {DateTime.Today.AddDays(-1):dd/MM/yyyy}").Save(Path.Combine(outDir, "24f-vi-tri-anh-phieu.png"));
        tc.SelectedIndex = 0;
    }
    if (key == "m8" && main.PageHost.Content is SoDoView sdv)
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        var map = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.WarehouseMap>().First();
        var over = s.SoDo.B.ByCode["TG1.A.01.1.1"];
        sdv.PickForDemo(over); Snap(main, "25-so-do-kho");
        var mq = main.PageHost.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText?.StartsWith("Tìm trên sơ đồ") == true);
        mq.Text = "31/40"; Snap(main, "25b-so-do-tim"); mq.Text = "";
        tc.SelectedIndex = 1; Pump(); Snap(main, "25c-so-do-danh-sach");
        tc.SelectedIndex = 2; Snap(main, "25d-so-do-chua-co-vi-tri");
        tc.SelectedIndex = 3; Snap(main, "25e-so-do-quy-cach");
        tc.SelectedIndex = 4; Pump();
        var kg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 7);
        kg.Select(1, 2); Snap(main, "25f-so-do-phieu-in");
        var ksub = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(t => t != tc && t.Items.Count == 2 && t.IsEffectivelyVisible);
        ksub.SelectedIndex = 1; for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); }
        var kg2 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 7);
        Console.WriteLine($"[SĐ] Vị trí trống (ghi tay): {kg2.Model.RowCount} dòng (mọi vị trí theo sơ đồ)");
        Snap(main, "25g-so-do-phieu-in-vi-tri-trong");
        ksub.SelectedIndex = 0; Pump();
        tc.SelectedIndex = 0;
    }
    if (key == "m9")
    {
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        {   // 1.302: tab Nhập kiểm kê = bảng nhập chỉ trang kiểm kê
            tc.SelectedIndex = KiemKeView.TNhap; for (var i = 0; i < 8; i++) { Thread.Sleep(30); Pump(); }
            var ev = main.PageHost.GetVisualDescendants().OfType<EntryView>().FirstOrDefault();
            if (ev is null || !ev.KkOnly) { Console.WriteLine("[KK302] LỖI: không có bảng Nhập kiểm kê"); Environment.ExitCode = 1; }
            else
            {
                var all = s.Entry.Pages(false).Count; var kk = s.Entry.Pages(false).Count(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage);   // 1.327: danh sách trang là lưới (1.309), không còn ListBox «PageList»
                Console.WriteLine($"[KK302] Nhập kiểm kê: trang kiểm kê {kk} / mọi trang Nhập liệu {all}");
            }
            Snap(main, "26n-kiem-ke-nhap");
            if (ev is not null)
            {   // 1.304: tab «Bảng dữ liệu» trong Nhập kiểm kê — gộp mọi trang kiểm kê
                var et = ev.FindControl<TabControl>("Tabs")!;
                var bi = et.Items.OfType<TabItem>().FirstOrDefault(i => i.Header as string == "Bảng dữ liệu");
                if (bi is null) { Console.WriteLine("[BDL304] LỖI: Nhập kiểm kê không có tab Bảng dữ liệu"); Environment.ExitCode = 1; }
                else
                {
                    et.SelectedItem = bi; for (var i = 0; i < 40; i++) { Thread.Sleep(50); Pump(); }
                    var bg = ((Control)bi.Content!).GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
                    var kkRows = s.Entry.Pages(false).Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).Sum(p => p.Rows);
                    Console.WriteLine($"[BDL304] Bảng dữ liệu: {bg.Model.RowCount} dòng, cột: {string.Join(", ", bg.Model.Columns.Take(4).Select(c => c.Header))} … (thứ tự tab: {string.Join(" | ", et.Items.OfType<TabItem>().Select(i => i.Header))})");
                    if (bg.Model.RowCount == 0 && kkRows > 0) { Console.WriteLine("[BDL304] LỖI: bảng gộp trống"); Environment.ExitCode = 1; }
                    Snap(main, "26p-kiem-ke-bang-du-lieu");
                    et.SelectedIndex = 0; Pump();
                    {   // 1.379: Danh sách trang có «Số kiện» + «Tổng Net (kg)» từng trang (tính nền)
                        var li = et.Items.OfType<TabItem>().FirstOrDefault(i => i.Header as string == "Danh sách trang");
                        if (li is not null)
                        {
                            et.SelectedItem = li; for (var i = 0; i < 60; i++) { Thread.Sleep(50); Pump(); }
                            var lg = ((Control)li.Content!).GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
                            var ck = lg.Model.Columns.ToList().FindIndex(c => c.Header == "Số kiện");
                            var filled = ck < 0 ? 0 : Enumerable.Range(0, lg.Model.RowCount).Count(r => lg.Model.Get(r, ck).Length > 0);
                            Console.WriteLine($"[TRANG379] Danh sách trang: {lg.Model.RowCount} trang, cột Số kiện={ck}, có số: {filled}");
                            if (ck < 0 || (lg.Model.RowCount > 0 && filled == 0)) { Console.WriteLine("[TRANG379] LỖI: không có Số kiện từng trang"); Environment.ExitCode = 1; }
                            Snap(main, "26o-kiem-ke-danh-sach-trang");
                            et.SelectedIndex = 0; Pump();
                        }
                    }
                }
            }
        }
        tc.SelectedIndex = KiemKeView.TAn; Pump();
        var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        g.Select(0, 1); Pump(); Snap(main, "26-doi-chieu-kiem-ke");
        tc.SelectedIndex = KiemKeView.TSo; Pump(); Snap(main, "26b-kiem-ke-so-lieu");
        tc.SelectedIndex = KiemKeView.TKt; Pump(); Snap(main, "26c-kiem-ke-ke-toan");
        {   // 1.256: tồn kho gửi nạp vào nguồn riêng (19 ký tự → 21: 1 dòng tự đoán, 1 dòng sai mã)
            var gl = new[] { ("VRHLBTN0040IME10046", "L1", "BTP40", 120.0, 12.0), ("VRHLBTN0050IME10023", "TGS-9", "TGS 50", 48.0, 4.0), ("ABC", "", "", 7.0, 1.0) }
                .Select(x => new KhoLanh.Core.KiemKe.KhoGui.Line { Ma = x.Item1, Ten = "TÔM TCT " + x.Item3, Lo = x.Item2, Size = x.Item3, Kg = x.Item4, Kien = x.Item5 }).ToList();
            s.KiemKe.SaveGui(gl, "Bao cao NXT THP 30.11.xls", "30/11/2026");
            s.KiemKe.SaveKeToan(s.KiemKe.KtRows.Append(new KhoLanh.Core.KiemKe.KiemKeCore.KtRow("TP-BTP40-L1", "BTP 40 (mã kế toán riêng)", "10", "5", "50")), "File NXT ke toan T11.xlsx");
        }
        tc.SelectedIndex = KiemKeView.TNguon; for (var i = 0; i < 8; i++) { Thread.Sleep(30); Pump(); } Snap(main, "26h-kiem-ke-nguon-an-an");
        Console.WriteLine($"[NGUON379] module An An: {s.KiemKe.ModuleInfo("an")?.File ?? "(chưa nạp)"} · module gửi: {s.KiemKe.ModuleInfo("gui")?.Date ?? "(chưa nạp)"}");
        var kv0 = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
        var bfN = System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance;
        void NSrc(string src, int seg)
        {
            typeof(KiemKeView).GetField("_nSrc", bfN)!.SetValue(kv0, src);
            ((KhoLanh.App.Controls.Seg)typeof(KiemKeView).GetField("_nSeg", bfN)!.GetValue(kv0)!).Selected = seg;
            typeof(KiemKeView).GetMethod("RenderNguon", bfN)!.Invoke(kv0, null); for (var i = 0; i < 8; i++) { Thread.Sleep(30); Pump(); }
        }
        NSrc("gui", 0); Snap(main, "26i-kiem-ke-nguon-ton-kho-gui");
        NSrc("gui", 1); Snap(main, "26j-kiem-ke-ghep-ma-gui");
        var nGhep = s.KiemKe.GhepList("gui");
        Console.WriteLine($"[KK-NGUON] gửi: {string.Join(", ", nGhep.Select(x => x.From + "→" + (x.To.Length > 0 ? x.To : "?") + " " + x.St))}");
        if (!nGhep.Any(x => x.St == "auto") || !nGhep.Any(x => x.St == "bad")) { Console.WriteLine("[KK-NGUON] LỖI: thiếu mã tự đoán / chưa ghép"); Environment.ExitCode = 1; }
        NSrc("kt", 1); Snap(main, "26k-kiem-ke-ghep-ma-ke-toan");
        var tabNames = tc.Items.OfType<TabItem>().Select(t => t.Header?.ToString()).ToList();
        Console.WriteLine("[KK-NGUON] tab: " + string.Join(" · ", tabNames));
        if (tabNames.Contains("Theo vị trí") || tabNames.Contains("Lệnh đếm") || tabNames.Contains("Tồn kho gửi")) { Console.WriteLine("[KK-NGUON] LỖI: còn tab đã bỏ"); Environment.ExitCode = 1; }
        var xp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "kk-bao-cao.xlsx"); s.KiemKe.ExportReport(xp);
        using (var xb = new ClosedXML.Excel.XLWorkbook(xp)) Console.WriteLine("[KK-GUI] sheet Excel: " + string.Join(", ", xb.Worksheets.Select(w => w.Name)));
        tc.SelectedIndex = KiemKeView.TChot; Pump(); Snap(main, "26f-kiem-ke-chua-chot");
        s.KiemKe.DoChot("Kiểm kê cuối tháng 11 — còn lệch đã báo kế toán");
        main.Navigate("m3"); main.Navigate("m9"); for (var i = 0; i < 30; i++) { Thread.Sleep(50); Pump(); }
        tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        tc.SelectedIndex = KiemKeView.TChot; Pump();
        var hg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        hg.Select(0, 0); Pump(); Snap(main, "26g-kiem-ke-da-chot");
        {   // 1.327: tab Xuất kiểm kê — dòng đã xuất khóa + mờ
            var kkp = s.Entry.Pages(false).Where(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).FirstOrDefault(x => x.Rows > 0);
            if (kkp is null) { Console.WriteLine("[XUAT327] LỖI: không có trang kiểm kê mẫu"); Environment.ExitCode = 1; }
            else
            {
                var rws = s.Entry.LoadWithColors(kkp); var xc = KhoLanh.Core.Entry.EntryRules.XuatQtyCol(kkp.Columns); var nc = KhoLanh.Core.Entry.XuatKk.NgayCol(kkp.Columns); var mc = KhoLanh.Core.Entry.XuatKk.MaCol(kkp.Columns);
                var fi = rws.FindIndex(r => mc >= 0 && r[mc].Trim().Length > 0);
                if (fi >= 0 && xc >= 0) { rws[fi][xc] = "5"; if (nc >= 0) rws[fi][nc] = "02/12/2026"; s.Entry.Save(kkp, kkp.Columns, rws.Select(r => (IReadOnlyList<string>)r).ToList()); }
                main.Navigate("m3"); main.Navigate("m9"); for (var i = 0; i < 30; i++) { Thread.Sleep(50); Pump(); }
                tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
                var names2 = tc.Items.OfType<TabItem>().Select(t => t.Header?.ToString()).ToList();
                Console.WriteLine("[XUAT327] tab: " + string.Join(" · ", names2));
                if (names2.Count < 2 || names2[0] != "Nhập kiểm kê" || names2[1] != "Xuất kiểm kê") { Console.WriteLine("[XUAT327] LỖI: «Xuất kiểm kê» không đứng sát «Nhập kiểm kê»"); Environment.ExitCode = 1; }
                tc.SelectedIndex = KiemKeView.TXuat; for (var i = 0; i < 40; i++) { Thread.Sleep(50); Pump(); }
                var xg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First();
                var marked = Enumerable.Range(0, xg.Model.RowCount).Count(r => xg.RowMarkTip?.Invoke(r) is not null);
                Console.WriteLine($"[XUAT327] bảng: {xg.Model.RowCount} dòng, {marked} dòng đã xuất (khóa)");
                if (xg.Model.RowCount == 0 || marked == 0) { Console.WriteLine("[XUAT327] LỖI: bảng trống hoặc không đánh dấu dòng đã xuất"); Environment.ExitCode = 1; }
                Snap(main, "26l-kiem-ke-xuat");
                {   // 1.342: tab «Tồn kiểm kê» — tồn theo ngày từ sổ xuất; ngày trước ngày xuất thì chưa trừ
                    tc.SelectedIndex = KiemKeView.TTon; for (var i = 0; i < 40; i++) { Thread.Sleep(50); Pump(); }
                    var tg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First();
                    Console.WriteLine($"[TON342] bảng tồn: {tg.Model.RowCount} dòng, {tg.Model.ColCount} cột; sổ: {s.Entry.SoList().Count} dòng");
                    if (tg.Model.RowCount == 0 || tg.Model.ColCount != 14) { Console.WriteLine("[TON342] LỖI: bảng tồn trống hoặc sai số cột"); Environment.ExitCode = 1; }
                    {   // 1.456: thêm Lô · Đặc tính · Ngày nhập · Loại nhập · Ghi chú ở cuối
                        var hs = Enumerable.Range(0, tg.Model.ColCount).Select(c => tg.Model.Columns[c].Header).ToList();
                        Console.WriteLine("[TON455] cột: " + string.Join(" · ", hs));
                        for (var r = 0; r < Math.Min(3, tg.Model.RowCount); r++) Console.WriteLine("[TON455] dòng: " + string.Join(" | ", Enumerable.Range(9, 5).Select(c => tg.Model.Get(r, c))));
                        if (!hs.Skip(9).SequenceEqual(new[] { "Lô", "Đặc tính", "Ngày nhập", "Loại nhập", "Ghi chú" })) { Console.WriteLine("[TON455] LỖI: thiếu cột Lô / Đặc tính / Ngày nhập / Loại nhập / Ghi chú"); Environment.ExitCode = 1; }
                        if (!Enumerable.Range(0, tg.Model.RowCount).Any(r => (tg.Model.Get(r, 11) ?? "").Length > 0)) { Console.WriteLine("[TON455] LỖI: cột Ngày nhập trống hết"); Environment.ExitCode = 1; }
                    }
                    Snap(main, "26q-kiem-ke-ton");
                    tg.Select(0, 13); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); } Snap(main, "26q2-kiem-ke-ton-them-cot"); tg.Select(0, 0); Pump();   // 1.456
                    var sob = main.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith("Sổ xuất"));
                    if (sob is null) { Console.WriteLine("[TON342] LỖI: không có nút Sổ xuất"); Environment.ExitCode = 1; }
                    else { sob.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "26r-kiem-ke-so-xuat"); }
                }
            }
        }
        s.KiemKe.MoChot("demo");
        {   // 1.331: «Chọn dòng xuất…» — tích 1 dòng chưa xuất → Xuất → dòng hiện ở bảng xuất
            main.Navigate("m3"); main.Navigate("m9"); for (var i = 0; i < 30; i++) { Thread.Sleep(50); Pump(); }
            tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
            tc.SelectedIndex = KiemKeView.TXuat; for (var i = 0; i < 40; i++) { Thread.Sleep(50); Pump(); }
            var kv = main.PageHost.GetVisualDescendants().OfType<KiemKeView>().First();
            int Rows() => main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First().Model.RowCount;
            var before = Rows();
            var task = kv.XuatPickForTest(); for (var i = 0; i < 30; i++) { Thread.Sleep(50); Pump(); }
            var pw = kv.XuatPickerWindow;
            if (pw is null) { Console.WriteLine("[XUAT331] LỖI: không mở được cửa sổ chọn dòng xuất"); Environment.ExitCode = 1; }
            else
            {
                var pg = pw.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.Model.ColCount == 12);   // 1.379: thêm cột Size · 1.452: + 5 cột đối chiếu · 1.518: + Ngày xuất
                var r0 = Enumerable.Range(0, pg.Model.RowCount).FirstOrDefault(i => pg.RowLocked?.Invoke(i) != true && pg.Model.Get(i, 1).Trim().Length > 0, -1);
                if (r0 < 0) { Console.WriteLine("[XUAT331] LỖI: không có dòng chưa xuất để chọn"); Environment.ExitCode = 1; }
                else
                {
                    pg.Model.SetCells(new[] { (r0, 11, pg.CheckFill?.Invoke(r0) ?? "1") }); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
                    Snap(pw, "26m-kiem-ke-chon-dong-xuat");
                    var go = pw.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith("Đưa"));
                    go.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
                    for (var i = 0; i < 80 && !task.IsCompleted; i++) { Thread.Sleep(50); Pump(); }
                    for (var i = 0; i < 40; i++) { Thread.Sleep(50); Pump(); }
                    {   // 1.339: dòng vừa chọn vào tab «Chờ xử lý» (chưa trừ kiểm kê); xác nhận xuất → sang «Đã xuất»
                        var chos = s.Entry.ChoList();
                        var chg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First();
                        Console.WriteLine($"[CHO339] Chờ xử lý: {chos.Count} khoản, bảng hiện {chg.Model.RowCount} dòng, chưa xuất: {s.Entry.XuatList(KhoLanh.Core.KiemKe.KiemKeService.IsKkPage).Count} dòng đã xuất");
                        if (chos.Count != 1 || chg.Model.RowCount != 1) { Console.WriteLine("[CHO339] LỖI: dòng không vào Chờ xử lý"); Environment.ExitCode = 1; }
                        Snap(main, "26n-kiem-ke-cho-xu-ly");
                        {   // 1.357: ô «Ngày xuất» ở Chờ xử lý phải mở được chế độ sửa + gõ ngày được
                            var ed = chos[0].Item.NgayHa;
                            chg.Select(0, 10);
                            var tabBefore = tc.SelectedIndex;
                            typeof(KiemKeView).GetMethod("ChoOpenSource", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(kv, null);
                            for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
                            if (tc.SelectedIndex != tabBefore) { Console.WriteLine("[CHO357] LỖI: nhấn đúp ô Ngày xuất nhảy sang trang nguồn"); Environment.ExitCode = 1; }
                            chg.BeginEdit(null, force: true); for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
                            var tb = chg.GetVisualDescendants().OfType<TextBox>().FirstOrDefault(t => t.IsVisible);
                            Console.WriteLine($"[CHO357] ô Ngày xuất: cột '{chg.Model.Columns[10].Header}' ReadOnly={chg.Model.Columns[10].ReadOnly}, ô sửa hiện={(tb is not null)}, giá trị='{tb?.Text}'");
                            if (tb is null) { Console.WriteLine("[CHO357] LỖI: không mở được ô sửa Ngày xuất"); Environment.ExitCode = 1; }
                            else
                            {
                                var nd = DateTime.Today.AddDays(-1).ToString("dd/MM/yyyy");
                                tb.Text = nd;
                                chg.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
                                tb.RaiseEvent(new Avalonia.Input.KeyEventArgs { RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent, Key = Avalonia.Input.Key.Enter });
                                for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
                                var got = s.Entry.ChoList()[0].Item.NgayHa;
                                Console.WriteLine($"[CHO357] sau Enter: {got} (mong {nd})");
                                if (got != nd) { Console.WriteLine("[CHO357] LỖI: gõ ngày không lưu"); Environment.ExitCode = 1; }
                            }
                        }
                        {   // 1.368: hộp «Xác nhận xuất» — ô Thực xuất trống · 1.502: tích dòng = hết số chờ (bỏ nút Hết / ½), nút Xóa
                            chg.SetChecked(new[] { 0 }, true); for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
                            var xn = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith("Xác nhận xuất"));
                            xn.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 30; i++) { Thread.Sleep(50); Pump(); }
                            var dlg = kv.ChoDialog;
                            if (dlg is null) { Console.WriteLine("[CHO368] LỖI: không mở hộp Xác nhận xuất"); Environment.ExitCode = 1; }
                            else
                            {
                                var dg = dlg.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
                                string Cl(string t) => KhoLanh.App.Controls.Icon.TextOf(dlg.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith(t)).Content);
                                void Click(string t) { dlg.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith(t)).RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); } }
                                var sl = chos[0].Item.Sl;
                                var v0 = dg.Model.Get(0, 3);
                                Snap(dlg, "26o-xac-nhan-xuat-trong");
                                dg.SetChecked(new[] { 0 }, true); var v1 = dg.Model.Get(0, 3); Snap(dlg, "26o2-xac-nhan-xuat-tich");
                                dg.SetChecked(new[] { 0 }, false); var v2 = dg.Model.Get(0, 3); dg.SetChecked(new[] { 0 }, true);
                                Click("Xóa"); var v3 = dg.Model.Get(0, 3);
                                Console.WriteLine($"[CHO368] chờ {sl}: ban đầu '{v0}', tích '{v1}', bỏ tích '{v2}', Xóa '{v3}'");
                                if (v0 != "" || v1 != sl.ToString() || v2 != "" || v3 != "") { Console.WriteLine("[CHO368] LỖI: tích / xóa điền sai"); Environment.ExitCode = 1; }
                                dlg.Close(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
                            }
                        }
                        var xr = s.Entry.XacNhanXuat(chos.Select(c => (c.Item.Id, 0.0)), "05/12/2026");
                        if (xr.Rows != 1 || s.Entry.ChoList().Count != 0) { Console.WriteLine("[CHO339] LỖI: xác nhận xuất không chuyển khoản chờ"); Environment.ExitCode = 1; }
                        kv.ReopenForTest(); for (var i = 0; i < 40; i++) { Thread.Sleep(50); Pump(); }
                        var seg = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith("Đã xuất"));
                        seg.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
                    }
                    var after = Rows();
                    Console.WriteLine($"[XUAT331] bảng xuất: {before} → {after} dòng sau khi xuất 1 dòng");
                    if (after != before + 1) { Console.WriteLine("[XUAT331] LỖI: dòng vừa xuất không hiện ở bảng xuất"); Environment.ExitCode = 1; }
                    {
                        var hs = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Select(g => g.Model.Columns.Select(c => KhoLanh.Core.Grid.GridFilter.Fold(c.Header).Trim()).ToList()).FirstOrDefault(h => h.Contains("so luong xuat") && h.Contains("lo"));
                        var ok = hs is not null && hs.IndexOf("so luong xuat") + 1 == hs.IndexOf("so luong con lai") && hs.IndexOf("so luong con lai") + 1 == hs.FindIndex(h => h.StartsWith("tong net") && h.Contains("con lai")) && hs.FindIndex(h => h.StartsWith("tong net") && h.Contains("con lai")) + 1 == hs.IndexOf("lo");
                        Console.WriteLine("[XUAT332] thứ tự cột: " + (hs is null ? "?" : string.Join(" | ", hs)));
                        if (!ok) { Console.WriteLine("[XUAT332] LỖI: 3 cột chưa nằm liền trước Lô"); Environment.ExitCode = 1; }
                    }
                    Snap(main, "26n-kiem-ke-sau-khi-xuat");
                    {   // 1.370: «Cho phép sửa» ở tab Đã xuất — SL xuất / Ngày xuất sửa được, ô đã sửa tô xanh, nút Lưu hiện; bỏ tích khi chưa lưu = về bảng gốc
                        var ck = main.PageHost.GetVisualDescendants().OfType<CheckBox>().FirstOrDefault(c => c.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(c.Content) == "Cho phép sửa");
                        if (ck is null) { Console.WriteLine("[SUA370] LỖI: không thấy ô tích «Cho phép sửa» ở tab Đã xuất"); Environment.ExitCode = 1; }
                        else
                        {
                            ck.IsChecked = true; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
                            var xg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(g => g.IsEffectivelyVisible && g.Model.Columns.Any(c => KhoLanh.Core.Grid.GridFilter.Fold(c.Header).Trim() == "so luong xuat"));
                            var cs = xg.Model.Columns.ToList().FindIndex(c => KhoLanh.Core.Grid.GridFilter.Fold(c.Header).Trim() == "so luong xuat");
                            var cn = xg.Model.Columns.ToList().FindIndex(c => KhoLanh.Core.Grid.GridFilter.Fold(c.Header).Trim() == "ngay xuat");
                            var cv = xg.Model.Columns.ToList().FindIndex(c => KhoLanh.Core.Grid.GridFilter.Fold(c.Header).Trim() == "vi tri");   // 1.379: cột 0 nay là Ngày xuất
                            Console.WriteLine($"[SUA370] sau khi tích: SL xuất ReadOnly={xg.Model.Columns[cs].ReadOnly}, Ngày xuất ReadOnly={xg.Model.Columns[cn].ReadOnly} (cột {cn}), Vị trí ReadOnly={xg.Model.Columns[cv].ReadOnly}");
                            if (cn != 0) { Console.WriteLine("[XUAT379] LỖI: Ngày xuất chưa là cột đầu bảng Đã xuất"); Environment.ExitCode = 1; }
                            if (xg.Model.Columns[cs].ReadOnly || xg.Model.Columns[cn].ReadOnly || !xg.Model.Columns[cv].ReadOnly) { Console.WriteLine("[SUA370] LỖI: chỉ SL xuất / Ngày xuất được sửa"); Environment.ExitCode = 1; }
                            var old = xg.Model.Get(0, cs); var nv = double.TryParse(old, out var ov) && ov > 1 ? (ov - 1).ToString() : old;
                            xg.Model.SetCells(new[] { (0, cs, nv) }); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
                            var luu = main.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content).StartsWith("Lưu"));
                            Console.WriteLine($"[SUA370] sửa {old} → {nv}: nút Lưu = {(luu is null ? "(không có)" : KhoLanh.App.Controls.Icon.TextOf(luu.Content))}");
                            if (nv != old && luu is null) { Console.WriteLine("[SUA370] LỖI: sửa ô mà nút Lưu không hiện"); Environment.ExitCode = 1; }
                            Snap(main, "26p-da-xuat-cho-phep-sua");
                            xg.Model.SetCells(new[] { (0, cs, old) }); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
                            ck.IsChecked = false; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
                        }
                    }
                }
            }
        }
    }
    if (key == "m10")
    {   // 1.51: ghi chú dài thu vào nút Hướng dẫn
        var kt = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
        kt.SelectedIndex = 4; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var hints = KhoLanh.App.Controls.HintTrim.Collect(main.PageHost);
        Console.WriteLine($"[Ghi chú] Kết quả kháng sinh › Nạp PDF: {hints.Count} ghi chú thu gọn");
        var hf = main.ShowHelp(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        Snap(main, "27z-huong-dan");
        hf.Hide(); kt.SelectedIndex = 0; for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
    }
    if (key == "m10")
    {
        for (var i = 0; i < 20; i++) { Thread.Sleep(40); Pump(); }
        var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First();
        var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        var dayBox = main.PageHost.GetVisualDescendants().OfType<ComboBox>().First(x => x.IsEffectivelyVisible);
        dayBox.SelectedIndex = 1; Pump();
        g.Select(4, 3); Pump(); Snap(main, "27-khang-sinh");
        var q = main.PageHost.GetVisualDescendants().OfType<TextBox>().First(t => t.PlaceholderText?.StartsWith("Tìm nhanh") == true);
        q.Text = "MKS2"; for (var i = 0; i < 10; i++) { Thread.Sleep(40); Pump(); } Snap(main, "27b-khang-sinh-tim-mau-cho"); q.Text = "";
        tc.SelectedIndex = 1; Pump();
        var ins = main.PageHost.GetVisualDescendants().OfType<TextBox>().Where(t => t.IsEffectivelyVisible && t.PlaceholderText == "ND").ToList();
        ins[1].Text = "4.83"; ins[2].Text = "10";
        main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Tra cứu kết quả").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent));
        Pump(); Snap(main, "27c-khang-sinh-tra-cuu");
        tc.SelectedIndex = 2; Pump();
        var bg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        var dd = DateTime.Today.ToString("dd/MM/yyyy");
        bg.Model.SetCells(new[] { (0, 0, dd), (0, 1, "17"), (0, 2, "PHI X2L1"), (1, 0, dd), (1, 1, "18"), (1, 2, "MINH HẢI"), (1, 4, "4.83"), (1, 5, "10"),
            (2, 0, dd), (2, 1, "19"), (2, 5, "30"), (3, 0, dd), (3, 1, "20"), (3, 8, "0.3"), (4, 0, dd), (4, 1, "21"), (4, 7, "12") });
        Pump(); bg.Select(1, 5); Snap(main, "27d-khang-sinh-nhap-lo");
        tc.SelectedIndex = 5; Pump(); Snap(main, "27e-khang-sinh-quy-dinh");
        // Nạp PDF phiếu: phiếu mẫu tự tạo (tests/.../Data/ks-pdf), không phải phiếu thật
        tc.SelectedIndex = 4; Pump();
        var ksv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.KhangSinhView>().First();
        var pdfDir = Path.Combine(FindRepo(), "tests", "KhoLanh.Core.Tests", "Data", "ks-pdf");
        void WaitPdf() { for (var i = 0; i < 60; i++) { Thread.Sleep(50); Pump(); } }
        var tsk = ksv.LoadPdfFiles(new[] { Path.Combine(pdfDir, "lan2-a.pdf") }); while (!tsk.IsCompleted) { Thread.Sleep(30); Pump(); } WaitPdf();
        Snap(main, "27f-khang-sinh-pdf-kiem-lai");
        var qg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        qg.Select(5, 2); WaitPdf(); Snap(main, "27g-khang-sinh-pdf-mau");
        tsk = ksv.LoadPdfFiles(new[] { Path.Combine(pdfDir, "lan1-a.pdf") }); while (!tsk.IsCompleted) { Thread.Sleep(30); Pump(); } WaitPdf();
        qg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        qg.Select(1, 2); WaitPdf(); Snap(main, "27h-khang-sinh-pdf-lan1");
        tc.SelectedIndex = 0;
    }
    if (key == "m5")
    {
        var dcv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DoiChieuView>().First();
        var tcx = dcv.GetVisualDescendants().OfType<TabControl>().First();
        object?[] R(int day, string ma, string ten, double tlg, double sl, string size, string loai, string hd) => new object?[] { "TPC", new DateTime(2026, 10, day).ToOADate(), "5DO-1", "TPC-" + ma, ten, tlg, sl, Math.Round(tlg * sl, 6), "R00", size, loai, "MVS", hd };
        var aoa = new List<object?[]>
        {
            new object?[] { "Báo cáo - Kho" }, new object?[0],
            new object?[] { "Đối tác", "Ngày chứng từ", "Số lệnh", "Mã hàng", "Tên hàng", "TLg Net", "Số lượng tồn", "Net", "Size", "Qui cách đông", "Loại chứng từ", "Đặc tính", "Hợp đồng" },
            R(5, "VTOTICEGIDR00G150CAO1", "Tôm PD luộc đông IQF (0.800 kg - MVSMKS - 26.9.028A-16/09", 3.6, 1, "15gr", "Xuất kiểm hàng", "26.9.028A-16/09"),
            R(5, "VTOTICEGIDR00G150CAO1", "Tôm PD luộc đông IQF (0.800 kg - MVS-ND - 26.9.028A-15/09", 3.6, 1, "15gr", "Xuất kiểm hàng", "26.9.028A-15/09"),
            R(3, "VNTOVCPEMGR00G125EAN1", "Mực ống cắt khoanh IQF", 5, 12, "12.5gr", "Xuất kiểm hàng", "26.10.044-21/09"),
            R(8, "VCPDICEEFXF205160HIH1", "Cá basa fillet", 10, 20, "51/60", "Xuất kiểm hàng", "ISHI-15/09/26"),
            R(3, "VCPDICEEFXF205160HIH1", "Tên C", 8, 1, "51/60", "Xuất xả", "x-1"),
        };
        var xr = KhoLanh.Core.DoiChieu.XuatKiem.Build(aoa);
        var f = typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xk", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!; f.SetValue(dcv, xr);
        typeof(KhoLanh.App.Views.DoiChieuView).GetField("_xkFile", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.SetValue(dcv, "XK.T10.xlsx");
        typeof(KhoLanh.App.Views.DoiChieuView).GetMethod("XkRender", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(dcv, null);
        tcx.SelectedIndex = 1; for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
        Snap(main, "23b-xuat-kiem");
        tcx.SelectedIndex = 0; Pump();
    }
    if (key == "m13") PxScene();
    if (key == "m1")
    {
        // Tồn kho An An (C#): duyệt 6 tab, rồi thử thao tác tạo phiếu xuất + ghi chú Theo Dõi Tồn bằng giao diện thật.
        {   // dữ liệu mẫu có cột "Tình trạng" để có dòng Thành Phẩm Chính (Theo Dõi Tồn / Xuất Hàng)
            var J = System.Text.Json.Nodes.JsonNode.Parse("[]")!.AsArray();
            var hs = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng" };
            var rowsA = new System.Text.Json.Nodes.JsonArray(Enumerable.Range(0, 12).Select(i => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject
            { ["c0"] = "Thành phẩm", ["c1"] = $"VRHLBTNXECR00{3140 + i}IME1", ["c2"] = $"Tôm thẻ HLSO 31/40 mẫu {i}", ["c3"] = "IQF", ["c4"] = "HD-2611", ["c5"] = "Thùng", ["c6"] = (i < 3 ? 2 + i : 40 + i).ToString(), ["c7"] = "10" }).ToArray());
            var mt = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(hs.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["fileName"] = "TON KHO AN AN 23.11.xlsx", ["dataDate"] = DateTime.Today.ToString("yyyy-MM-dd") };
            s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["LoadData"] = rowsA, ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + mt.ToJsonString() }) });
            main.Navigate("audit"); main.Navigate("m1"); for (var i = 0; i < 12; i++) { Thread.Sleep(30); Pump(); }
        }
        for (var i = 0; i < 12; i++) { Thread.Sleep(30); Pump(); }
        var tabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
        for (var t = 0; t < 6; t++) { tabs.SelectedIndex = t; for (var i = 0; i < 8; i++) { Thread.Sleep(30); Pump(); } Snap(main, $"40-an-an-tab{t + 1}"); }
        tabs.SelectedIndex = 5; for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
        var inner2 = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible && x != tabs);
        inner2.SelectedIndex = 0; for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
        var before = s.AnAn.Slips.Count;
        var grids = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).ToList();
        var xg = grids.First();
        var srcCb = main.PageHost.GetVisualDescendants().OfType<ComboBox>().First(x => x.IsEffectivelyVisible);
        for (var k = 0; k < 8 && xg.Model.RowCount == 0; k++) { srcCb.SelectedIndex = k; for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); } }
        Console.WriteLine($"[AN-AN] module nguồn có dữ liệu: #{srcCb.SelectedIndex} · {xg.Model.RowCount} dòng");
        var qtyCol = xg.Model.ColCount - 1;
        xg.Select(0, qtyCol); xg.Focus(); Pump();
        main.KeyTextInput("2"); Pump(); main.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null); main.KeyRelease(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
        for (var i = 0; i < 8; i++) { Thread.Sleep(30); Pump(); }
        Snap(main, "40-an-an-xuat-hang-go-SL");
        {   // 1.50: tích ô đầu dòng = chọn xuất hết tồn cuối
            var tonCol = Enumerable.Range(0, xg.Model.ColCount).First(c => xg.Model.Columns[c].Header == "Tồn cuối");
            xg.SetChecked(new[] { 1, 2 }, true); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
            Console.WriteLine($"[AN-AN] tích chọn 2 dòng: SL = {xg.Model.Get(1, qtyCol)} / {xg.Model.Get(2, qtyCol)} (tồn {xg.Model.Get(1, tonCol)} / {xg.Model.Get(2, tonCol)}) · đúng={xg.Model.Get(1, qtyCol) == xg.Model.Get(1, tonCol) && xg.IsChecked(2)}");
            Snap(main, "40-an-an-xuat-hang-tich-chon");
            xg.SetChecked(new[] { 1, 2 }, false); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
            Console.WriteLine($"[AN-AN] bỏ tích: SL dòng 2 = \"{xg.Model.Get(1, qtyCol)}\" · ô tiêu đề = {xg.MasterState()}");
        }
        var tao = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Tạo phiếu xuất");
        tao.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        Console.WriteLine($"[AN-AN] tạo phiếu xuất: {before} -> {s.AnAn.Slips.Count} phiếu");
        Snap(main, "40-an-an-sau-tao-phieu");
        // Theo Dõi Tồn: gõ ghi chú vào cột cuối của dòng đầu → phải lưu
        tabs.SelectedIndex = 3; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var tg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        var notesBefore = s.AnAn.Tdt.Notes.Count;
        Console.WriteLine($"[AN-AN] Theo Dõi Tồn: {tg.Model.RowCount} dòng hiện");
        if (tg.Model.RowCount > 0)
        {
            tg.Select(0, 9); tg.Focus(); Pump();
            main.KeyTextInput("Cho xuat lo Nhat"); Pump();
            main.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null); main.KeyRelease(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
            for (var i = 0; i < 14; i++) { Thread.Sleep(30); Pump(); }
            Console.WriteLine($"[AN-AN] ghi chú Theo Dõi Tồn: {notesBefore} -> {s.AnAn.Tdt.Notes.Count}");
            Snap(main, "40-an-an-theo-doi-ton-ghi-chu");
        }
        // Hộp thoại: xem trước khi nạp → nạp 2 lần → lịch sử nạp → so sánh 2 lần nạp
        {
            var anv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.AnAnView>().First();
            string MkXlsx(string name, int shift, bool bad)
            {
                var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), name);
                using var wbk = new ClosedXML.Excel.XLWorkbook(); var ws = wbk.AddWorksheet("Sheet1");
                var hh = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng" };
                for (var c = 0; c < hh.Length; c++) ws.Cell(1, c + 1).Value = hh[c];
                for (var i = 0; i < 14; i++)
                {
                    ws.Cell(i + 2, 1).Value = "Thành phẩm"; ws.Cell(i + 2, 2).Value = $"VRHLBTNXECR00{3140 + i + shift}IME1"; ws.Cell(i + 2, 3).Value = $"Tôm thẻ mẫu {i + shift}";
                    ws.Cell(i + 2, 4).Value = "IQF"; ws.Cell(i + 2, 5).Value = "HD-2611"; ws.Cell(i + 2, 6).Value = "Thùng";
                    ws.Cell(i + 2, 7).Value = bad && i == 4 ? "abc" : 20 + i * 3 + shift; ws.Cell(i + 2, 8).Value = 10;
                }
                wbk.SaveAs(fp); return fp;
            }
            async System.Threading.Tasks.Task<bool> Dlg(string name, Func<System.Threading.Tasks.Task> start)
            {
                var t = start(); for (var i = 0; i < 25; i++) { Thread.Sleep(30); Pump(); }
                var w = main.OwnedWindows.FirstOrDefault();
                if (w is null) { Console.WriteLine($"[AN-AN] hộp thoại {name}: KHÔNG mở"); return false; }
                Snap(w, name); Console.WriteLine($"[AN-AN] hộp thoại {name}: mở được ({w.Title})");
                w.Close(); for (var i = 0; i < 25 && !t.IsCompleted; i++) { Thread.Sleep(30); Pump(); }
                await System.Threading.Tasks.Task.CompletedTask; return true;
            }
            var f1 = MkXlsx("an-an-nap1.xlsx", 0, false); var f2 = MkXlsx("an-an-nap2.xlsx", 2, true);
            var pv1 = s.AnAn.Preview(f1);
            var mi = typeof(KhoLanh.App.Views.AnAnView).GetMethod("ReviewDialog", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!;
            Dlg("40-an-an-hop-xem-truoc", () => (System.Threading.Tasks.Task)mi.Invoke(anv, new object[] { pv1 })!).GetAwaiter().GetResult();
            s.AnAn.Commit(pv1);
            var pv2 = s.AnAn.Preview(f2);
            Console.WriteLine($"[AN-AN] xem trước file 2: hợp lệ {pv2.Check.Ok} · kiểm tra {pv2.Check.Warn} · lỗi {pv2.Check.Err} · chặn {pv2.Blocking}");
            Dlg("40-an-an-hop-xem-truoc-co-loi", () => (System.Threading.Tasks.Task)mi.Invoke(anv, new object[] { pv2 })!).GetAwaiter().GetResult();
            s.AnAn.Commit(pv2);
            var bt = main.PageHost.GetVisualDescendants().OfType<Button>().ToList();
            tabs.SelectedIndex = 0; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
            Button B(string pre) => main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content)?.Contains(pre) == true);
            Dlg("40-an-an-lich-su-nap", () => { B("Lịch sử nạp").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); return System.Threading.Tasks.Task.CompletedTask; }).GetAwaiter().GetResult();
            Dlg("40-an-an-so-sanh", () => { B("So sánh 2 lần nạp").RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); return System.Threading.Tasks.Task.CompletedTask; }).GetAwaiter().GetResult();
            Console.WriteLine($"[AN-AN] lịch sử nạp: {s.AnAn.History().Count} mục · hoàn tác được: {s.AnAn.CanUndo}");
        }
    }
    if (key == "m2")
    {
        // Tồn kho gửi (C#): nạp file mẫu qua dịch vụ rồi duyệt 7 tab + thao tác chính bằng giao diện thật.
        var fp = System.IO.Path.Combine(System.IO.Path.GetTempPath(), "ton-kho-gui-mau 23.11.xlsx");
        {
            using var wbk = new ClosedXML.Excel.XLWorkbook(); var ws = wbk.AddWorksheet("Sheet1");
            ws.Cell(1, 1).Value = "BÁO CÁO TỒN KHO GỬI";
            var hh = new[] { "Mã hàng", "Tên hàng", "Số lô", "Size", "Quy cách", "Ngày nhập kho", "Phiếu nhập", "Số kiện", "Trọng lượng", "Số kiện", "Trọng lượng" };
            for (var c = 0; c < hh.Length; c++) ws.Cell(2, c + 1).Value = hh[c];
            var gdata = new (string, string, string, string, double, double)[]
            {
                ("VRHLBTNXECR003140IME1", "TÔM TCT BTP50, BLOCK, 1.8Kg x 6, 0083", "L1", "BTP50", 10, 108), ("VRHLBTNXECR003141IME1", "TÔM TCT BTP35, IQF, 9Kg x 1, CKQ", "04.04.26 L12 NÂU", "BTP35", 5, 45),
                ("VRHLBTNXECR003142IME1", "TÔM ECU 41/50, BLOCK, 1.8Kg x 7, ASCN", "ECUADOR-01", "ECU41/50", 8, 100.8), ("VRHLBTNXECR003143IME1", "TÔM TGS 45, BLOCK, 1.8Kg x 6, 0083", "TGS-9", "TGS 45", 3, 32.4),
                ("VRHLBTNXECR003144IME1", "NL 105, BLOCK, 10kg x 1, 0083", "L5", "NL 105", 4, 40), ("VRHLBTNXECR003145IME1", "TÔM GC 45, BLOCK, 1.8Kg x 6, ASCN", "TGC-2", "BTP45", 2, 21.6),
                ("VRHLBTNXECR003146IME1", "TÔM AD 50, BLOCK, 1.8Kg x 6, ASCN", "AD-7", "AĐ 50", 6, 64.8),
            };
            var rr = 3; foreach (var x in gdata) { ws.Cell(rr, 1).Value = x.Item1; ws.Cell(rr, 2).Value = x.Item2; ws.Cell(rr, 3).Value = x.Item3; ws.Cell(rr, 4).Value = x.Item4; ws.Cell(rr, 5).Value = "1.8Kg x 6"; ws.Cell(rr, 6).Value = new DateTime(2026, 11, 5); ws.Cell(rr, 7).Value = "PN" + rr; ws.Cell(rr, 8).Value = 99; ws.Cell(rr, 9).Value = 99; ws.Cell(rr, 10).Value = x.Item5; ws.Cell(rr, 11).Value = x.Item6; rr++; }
            wbk.SaveAs(fp);
        }
        var pvg = s.Gui.Preview(fp); s.Gui.Commit(pvg);
        s.Gui.SaveManual(new[] { ("Tôm EU Nhật", "83.EU-H-M") }); s.Gui.MergeGroup(new[] { "83.EU-H-M" }, "EU");
        main.Navigate("audit"); main.Navigate("m2"); for (var i = 0; i < 14; i++) { Thread.Sleep(30); Pump(); }
        var gtabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
        for (var t = 0; t < gtabs.ItemCount; t++) { gtabs.SelectedIndex = t; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); } Snap(main, $"41-gui-tab{t + 1}"); }
        // Phiếu xuất (1.69: tab 3 — Báo Cáo lên tab 2): gõ SL xuất vào dòng đầu rồi tạo phiếu
        gtabs.SelectedIndex = 2; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var pg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        var before = s.Gui.Slips.Count; var kien0 = s.Gui.D.Rows[0].SoKien;
        Console.WriteLine($"[GUI] phiếu xuất: {pg.Model.RowCount} dòng còn tồn");
        pg.Select(0, pg.Model.ColCount - 1); pg.Focus(); Pump();
        main.KeyTextInput("4"); Pump(); main.KeyPress(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null); main.KeyRelease(Avalonia.Input.Key.Enter, Avalonia.Input.RawInputModifiers.None, Avalonia.Input.PhysicalKey.None, null);
        for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        Snap(main, "41-gui-px-go-SL");
        pg.SetChecked(new[] { 2 }, true); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        Console.WriteLine($"[GUI] tích chọn dòng 3: SL = {pg.Model.Get(2, pg.Model.ColCount - 1)} (số kiện {pg.Model.Get(2, 6)})");
        Snap(main, "41-gui-px-tich-chon");
        {   // 1.249: tổng đã chọn theo Size vẫn hiện khi lọc cột Size sang size khác
            var gv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.GuiView>().First();
            var sumP = (WrapPanel)typeof(KhoLanh.App.Views.GuiView).GetField("_pxSum", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(gv)!;
            var sz0 = pg.Model.Get(0, 3); var other = Enumerable.Range(0, pg.Model.RowCount).Select(r => pg.Model.Get(r, 3)).FirstOrDefault(x => x != sz0 && x != pg.Model.Get(2, 3)) ?? sz0;
            pg.SetFilter(3, other); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
            var txt = string.Join(" | ", sumP.Children.Select(c => c is TextBlock t ? t.Text : (c as Border)?.Child is TextBlock bt ? bt.Text : ""));
            Console.WriteLine($"[GUI] lọc size {other} · tổng đã chọn: {txt}");
            if (!sumP.IsVisible || sumP.Children.Count < 2) { Console.WriteLine("[GUI] SAI: không hiện tổng đã chọn theo size"); Environment.ExitCode = 1; }
            Snap(main, "41-gui-px-tong-da-chon");
            pg.ClearFilters(); for (var i = 0; i < 5; i++) { Thread.Sleep(30); Pump(); }
        }
        pg.SetChecked(new[] { 2 }, false); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var tao = main.PageHost.GetVisualDescendants().OfType<Button>().First(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Tạo phiếu xuất");
        tao.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 25; i++) { Thread.Sleep(30); Pump(); }
        var dlgW = main.OwnedWindows.FirstOrDefault();
        if (dlgW is not null) { Snap(dlgW, "41-gui-px-xac-nhan"); var okb = dlgW.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Tạo phiếu"); okb?.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } }
        Console.WriteLine($"[GUI] tạo phiếu: {before} -> {s.Gui.Slips.Count} phiếu · số kiện dòng 1: {kien0} -> {s.Gui.D.Rows[0].SoKien} · hộp xác nhận mở: {(dlgW is not null)}");
        Snap(main, "41-gui-px-ds");
        // 1.198: tab "Chuyển sang An An" (thêm cuối): tích phiếu đầu → bảng xem trước
        if (s.Gui.D.Rows.Count > 0) { try { s.Gui.CreateSlip(new List<(int, double)> { (0, 1), (1, 1) }); } catch (Exception ex) { Console.WriteLine("[GUI-NA] " + ex.Message); } }
        gtabs.SelectedIndex = 0; for (var i = 0; i < 6; i++) { Thread.Sleep(30); Pump(); }
        gtabs.SelectedIndex = 6; for (var i = 0; i < 12; i++) { Thread.Sleep(30); Pump(); }
        var nag = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).ToList();
        if (nag.Count > 0 && nag[0].Model.RowCount == 0 && s.Gui.Slips.Count == 0) Console.WriteLine("[GUI-NA] chưa có phiếu kho gửi để chuyển");
        if (nag.Count > 0 && nag[0].Model.RowCount > 0) { nag[0].SetChecked(new[] { 0 }, true); for (var i = 0; i < 12; i++) { Thread.Sleep(30); Pump(); } }
        Console.WriteLine($"[GUI-NA] phiếu gửi: {s.Gui.Slips.Count} (hoạt động {s.Gui.Slips.Count(s.Gui.IsActive)}) · An An dòng {s.AnAn.D.Rows.Count}");
        Console.WriteLine($"[GUI-NA] bảng: {string.Join(" / ", nag.Select(x => x.Model.RowCount))} dòng · tab = {KhoLanh.App.Controls.Icon.TextOf(((TabItem)gtabs.Items[6]!).Header)}");
        Snap(main, "41-gui-chuyen-an-an");
        // Đặc tính: bôi đen dòng chưa gộp rồi gộp
        gtabs.SelectedIndex = 4; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
        var dgrid = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
        Console.WriteLine($"[GUI] đặc tính: {dgrid.Model.RowCount} dòng");
        var gb = main.PageHost.GetVisualDescendants().OfType<Button>().FirstOrDefault(b => b.IsEffectivelyVisible && KhoLanh.App.Controls.Icon.TextOf(b.Content) == "Gộp dòng chọn");
        var nGroupedBefore = s.Gui.D.DtGroupMap.Count;
        if (gb is not null && dgrid.Model.RowCount > 0)
        {
            var rowAscn = Enumerable.Range(0, dgrid.Model.RowCount).First(r => dgrid.Model.Get(r, 0) == "ASCN"); dgrid.Select(rowAscn, 0); Pump();
            gb.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); for (var i = 0; i < 12; i++) { Thread.Sleep(30); Pump(); }
        }
        Console.WriteLine($"[GUI] gộp đặc tính: {nGroupedBefore} -> {s.Gui.D.DtGroupMap.Count} đặc tính đã gộp");
        Snap(main, "41-gui-dac-tinh-sau-gop");
        gtabs.SelectedIndex = 1; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); } Snap(main, "41-gui-bao-cao-sau-gop");
        Console.WriteLine($"[GUI] bảng tổng hợp: {s.Gui.D.ComputePivot().Grand.Tong} kg");
    }
    if (key == "m6")
    {
        var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        g.Select(3, 4); g.Select(9, 6, extend: true);
        Snap(main, "20b-nhap-lieu-chon-vung");
        SnapSuggest(main, "20c-nhap-lieu-goi-y");
    }
}
// Kiểm tra nhanh thao tác bàn phím trên lưới (gõ, Enter, Tab, F2, Delete, Ctrl+Z, Ctrl+D)
{
    var m = new KhoLanh.Core.Grid.GridModel();
    m.Load(new[] { new KhoLanh.Core.Grid.GridColumn("a", "A"), new KhoLanh.Core.Grid.GridColumn("b", "B"), new KhoLanh.Core.Grid.GridColumn("c", "C") }, new List<string[]>());
    var g = new KhoLanh.App.Controls.SheetGrid(m);
    var w = new Window { Width = 600, Height = 400, Content = g };
    w.Show(); Pump();
    g.Focus(); Pump();
    void Type(string t) { w.KeyTextInput(t); Pump(); }
    void Key(Avalonia.Input.Key k, Avalonia.Input.RawInputModifiers mods = Avalonia.Input.RawInputModifiers.None) { w.KeyPress(k, mods, Avalonia.Input.PhysicalKey.None, null); w.KeyRelease(k, mods, Avalonia.Input.PhysicalKey.None, null); Pump(); }
    Type("x"); Type("y"); Key(Avalonia.Input.Key.Tab); Type("1"); Type("2"); Key(Avalonia.Input.Key.Enter);
    Type("z"); Key(Avalonia.Input.Key.Enter);
    var ok1 = m.Get(0, 0) == "xy" && m.Get(0, 1) == "12" && m.Get(1, 1) == "z" && g.Row == 2 && g.Col == 1;
    g.Select(0, 0); Key(Avalonia.Input.Key.F2); Type("!"); Key(Avalonia.Input.Key.Enter);
    var ok2 = m.Get(0, 0) == "xy!";
    g.Select(0, 1); g.Select(2, 1, extend: true); Key(Avalonia.Input.Key.D, Avalonia.Input.RawInputModifiers.Control);
    var ok3 = m.Get(2, 1) == "12" && m.Get(1, 1) == "12";
    Key(Avalonia.Input.Key.Z, Avalonia.Input.RawInputModifiers.Control);
    var ok4 = m.Get(1, 1) == "z";
    g.Select(0, 0); Key(Avalonia.Input.Key.Delete);
    var ok5 = m.Get(0, 0) == "";
    g.Select(1, 1); Key(Avalonia.Input.Key.Down, Avalonia.Input.RawInputModifiers.Shift); Key(Avalonia.Input.Key.Right, Avalonia.Input.RawInputModifiers.Shift);
    var ok6 = g.Selection == new KhoLanh.Core.Grid.CellRange(1, 1, 2, 2);
    Console.WriteLine($"  Lưới: gõ/Enter/Tab={ok1} F2={ok2} Ctrl+D={ok3} Ctrl+Z={ok4} Delete={ok5} Shift+mũi tên={ok6}");
    if (!(ok1 && ok2 && ok3 && ok4 && ok5 && ok6)) { Console.WriteLine("  LỖI lưới: " + string.Join(" | ", Enumerable.Range(0, 3).Select(r => string.Join(",", m.Row(r))))); Environment.ExitCode = 1; }
    w.Close();
}
// ---------------- Tổng quan + Lịch xuất + List sản xuất ----------------
{
    var J = System.Text.Json.Nodes.JsonNode.Parse("[]")!.AsArray();
    var hs = new[] { "Tình trạng", "Mã hàng", "Tên hàng", "Size", "Đặc tính", "Hợp đồng", "ĐVT", "Tồn cuối", "Trọng lượng", "Khách hàng", "Thị trường" };
    var t0 = DateTime.Today; string Dd(int d) => t0.AddDays(d).ToString("dd/MM");
    var lines = new List<string[]>
    {
        new[] { "Thành phẩm", "VRHLBTNXEC0016201ME1", "Tôm sú PTO (1kg x 10)", "16/20", "MKS", $"LSX 26.11.020-{Dd(-12)}", "Kiện", "120", "10", "CGC", "Nhật" },
        new[] { "Thành phẩm", "VRHLBTNXEC0021301ME1", "Tôm sú PTO (1kg x 10)", "21/30", "", $"LSX 26.11.020-{Dd(-11)}", "Kiện", "80", "10", "CGC", "Nhật" },
        new[] { "Thành phẩm", "VRHLBTNXEC0031401ME1", "Tôm thẻ HLSO (1.8kg x 6)", "31/40", "", $"LSX 26.11.031-{Dd(-9)}", "Kiện", "650", "10.8", "MATSUOKA", "Nhật" },
        new[] { "Thành phẩm", "PRHLBTNXEC0041501ME1", "Tôm thẻ PD (1kg x 10)", "41/50", "", $"LSX 26.11.044-{Dd(-8)}", "Kiện", "1100", "10", "THUẬN PHƯỚC - ISHI", "Nhật" },
        new[] { "Thành phẩm", "VRHLBTNXEC0026301ME1", "Tôm thẻ PTO (1kg x 10)", "26/30", "", $"LSX 26.11.052-{Dd(-6)}", "Kiện", "900", "10", "YOKOREI", "Nhật" },
        new[] { "Thành phẩm", "VRHLBTNXEC0013151ME1", "Tôm sú HOSO (1kg x 6)", "13/15", "", $"LSX 26.11.060-{Dd(-5)}", "Kiện", "700", "6", "CGC", "Hàn Quốc" },
        new[] { "Thành phẩm", "VRHLBTNXEC0051601ME1", "Tôm thẻ PD (1kg x 10)", "51/60", "", $"LSX 26.11.071-{Dd(-4)}", "Kiện", "1000", "10", "MARUHA", "Nhật" },
    };
    var rowsA = new System.Text.Json.Nodes.JsonArray(lines.Select(r => (System.Text.Json.Nodes.JsonNode)new System.Text.Json.Nodes.JsonObject(r.Select((v, i) => KeyValuePair.Create("c" + i, (System.Text.Json.Nodes.JsonNode?)System.Text.Json.Nodes.JsonValue.Create(v))))).ToArray());
    var mt = new System.Text.Json.Nodes.JsonObject { ["headers"] = new System.Text.Json.Nodes.JsonArray(hs.Select(h => (System.Text.Json.Nodes.JsonNode)h).ToArray()), ["fileName"] = "TON KHO AN AN.xlsx", ["dataDate"] = t0.ToString("dd/MM/yyyy") };
    s.Lan.Write("ton-kho-an-an", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["LoadData"] = rowsA, ["LoadDataMeta"] = new System.Text.Json.Nodes.JsonArray(new System.Text.Json.Nodes.JsonObject { ["data"] = "__JSON__" + mt.ToJsonString() }) });
    var lx = s.LichXuat; string D(int d) => KhoLanh.Core.LichXuat.LichXuatCore.Iso(t0.AddDays(d));
    lx.Add(new() { Ngay = D(0), Lsx = "26.11.020", Gio = "08:00", TrangThai = "run", ContSo = "TGHU8812345" });
    var b = lx.Add(new() { Ngay = D(0), Lsx = "26.11.031", Gio = "13:30" });
    lx.Add(new() { Ngay = D(0), Lsx = "26.11.044", Gio = "15:00" });
    lx.Add(new() { Ngay = D(1), Lsx = "26.11.052" });
    lx.Add(new() { Ngay = D(1), Lsx = "26.11.060", ChungVoi = lx.Rows.First(r => r.Lsx.Contains("052")).Id });
    lx.Add(new() { Ngay = D(3), Lsx = "26.11.071" });
    foreach (var (d, l) in new[] { (-1, "26.11.003"), (-1, "26.11.008"), (-2, "26.10.099"), (-4, "26.10.090"), (-6, "26.10.081") }) lx.Add(new() { Ngay = D(d), Lsx = l, TrangThai = "ok" });
    lx.ViecAdd(b.Id, "Chờ chứng thư kiểm dịch");
    lx.ViecAdd(lx.Rows.First(r => r.Lsx.Contains("052")).Id, "Dán nhãn phụ tiếng Nhật");
    lx.PendAdd("26.12.004", "Khách đổi quy cách thùng — xác nhận trước khi làm List");
    lx.CreatePhieu(lx.Rows.Where(r => r.Lsx.Contains("020")).Select(r => r.Id));
    lx.CreateLists(lx.Rows.Where(r => r.Lsx.Contains("031")).Select(r => r.Id));
    main.Navigate("audit"); main.Navigate("lx"); for (var i = 0; i < 100; i++) { Thread.Sleep(30); Pump(); }
    Snap(main, "05-tong-quan");
    var tq = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    tq.SelectedIndex = 1; for (var i = 0; i < 15; i++) { Thread.Sleep(30); Pump(); } Snap(main, "05b-lich-xuat-thang");
    tq.SelectedIndex = 2; for (var i = 0; i < 15; i++) { Thread.Sleep(30); Pump(); } Snap(main, "05c-thong-ke-xuat");
    main.Show("m13", new PhieuKhoView(1, null, "26.11.031")); for (var i = 0; i < 80; i++) { Thread.Sleep(30); Pump(); }
    Snap(main, "30c-list-san-xuat");
    {   // 1.205: tab Chi tiết List — bảng con không được tràn đè nút / tiêu đề bên dưới
        var tabs = main.PageHost.GetVisualDescendants().OfType<TabControl>().Where(x => x.IsEffectivelyVisible && x.Items.OfType<TabItem>().Any(t => t.Header?.ToString() == "Chi tiết List")).FirstOrDefault();
        if (tabs is not null) { tabs.SelectedIndex = 1; for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); } Snap(main, "30d-list-chi-tiet"); }
    }
}
// ---------------- NXT Bột/Sốt (Sổ kho) ----------------
{
    var sk = s.SoKho; sk.Load(); var t0 = DateTime.Today; string D(int d) => KhoLanh.Core.SoKho.SoKhoCore.Iso(t0.AddDays(d));
    System.Text.Json.Nodes.JsonObject L(string loai, int d, string vt, string ma, double sl, double netDv, string hd = "", string han = "", string ct = "") =>
        new() { ["loai"] = loai, ["ngay"] = D(d), ["viTri"] = vt, ["maHang"] = ma, ["size"] = "", ["soLuong"] = sl, ["netDv"] = netDv, ["hopDong"] = hd, ["hanDung"] = han, ["chungTu"] = ct };
    var add = new[]
    {
        L("nhap", -20, "B1", "BOT-CHIEN-XU", 40, 25, han: D(60), ct: "NK-0311-01"), L("nhap", -20, "B2", "BOT-NHUNG", 30, 20, han: D(12), ct: "NK-0311-01"),
        L("nhap", -15, "S1", "SOT-TERIYAKI", 50, 10, han: D(150), ct: "NK-0811-01"), L("nhap", -10, "B1", "BOT-CHIEN-XU", 20, 25, han: D(90), ct: "NK-1311-01"),
        L("xuat", -8, "B1", "BOT-CHIEN-XU", 12, 25, "LSX 26.11.020", ct: "BS-1511-01"), L("xuat", -8, "S1", "SOT-TERIYAKI", 8, 10, "LSX 26.11.020", ct: "BS-1511-01"),
        L("xuat", -4, "B2", "BOT-NHUNG", 6, 20, "LSX 26.11.031", ct: "BS-1911-01"), L("xuat", -1, "B1", "BOT-CHIEN-XU", 15, 25, "LSX 26.11.044", ct: "BS-2211-01"),
    }.Select(KhoLanh.Core.SoKho.SoKhoCore.NormLine).ToList();
    sk.Commit(add, Array.Empty<string>(), Array.Empty<KhoLanh.Core.SoKho.SkLine>(), "nhap", "Dữ liệu mẫu");
    sk.SaveNorms(new[] { new KhoLanh.Core.SoKho.SoKhoCore.Norm("", "", "BOT-CHIEN-XU", "", 3, "kg/100kg", "") });
    sk.SaveOutputs(new[] { new KhoLanh.Core.SoKho.SoKhoCore.Output("", "LSX 26.11.020", 9000, "CGC", ""), new KhoLanh.Core.SoKho.SoKhoCore.Output("", "LSX 26.11.044", 12000, "MARUHA", "") });
    main.Navigate("m3sk"); for (var i = 0; i < 80; i++) { Thread.Sleep(30); Pump(); }
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    tc.SelectedIndex = 1; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "35-nxt-bot-sot-phieu-xuat");
    tc.SelectedIndex = 3; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "35b-nxt-bot-sot-ton-kho");
    tc.SelectedIndex = 5; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "35c-nxt-bot-sot-dinh-muc");
    tc.SelectedIndex = 6; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "35d-nxt-bot-sot-so-cai");
    // mẫu cột: đổi tên Ghi chú, ẩn Hạn dùng, thêm cột phụ "Người giao" cho phiếu nhập
    {
        var tp0 = KhoLanh.Core.SoKho.SkTemplate.Default();
        var cols = tp0.Columns.Select(c => new System.Text.Json.Nodes.JsonObject { ["key"] = c.Key, ["label"] = c.Key == "ghiChu" ? "Ghi chú kho" : c.Label, ["hidden"] = c.Key == "hanDung", ["w"] = c.W }).ToList();
        cols.Add(new System.Text.Json.Nodes.JsonObject { ["key"] = "x_nguoi_giao", ["label"] = "Người giao", ["type"] = "text", ["w"] = 140 });
        sk.SaveTemplates(new[] { tp0, KhoLanh.Core.SoKho.SkTemplate.Norm("", "Mẫu phiếu nhập", "nhap", false, cols) });
    }
    main.Navigate("lx"); main.Navigate("m3sk"); for (var i = 0; i < 60; i++) { Thread.Sleep(30); Pump(); }
    tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    tc.SelectedIndex = 0; for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } Snap(main, "35f-nxt-bot-sot-phieu-theo-mau");
    // Vị Trí Bột: đưa tồn theo vị trí lên, gõ SL xuất, tạo 1 phiếu
    s.Vtb.Push(KhoLanh.Core.SoKho.VtbService.FromLedger(sk.Lines, D(0)), D(0));
    s.Vtb.Load(); s.Vtb.CreateSlip(new[] { new KhoLanh.Core.SoKho.VtbService.Pick(0, 2) }, "Xuất cho line chiên");
    s.Vtb.ApplyPhone(new[] { new KhoLanh.Core.SoKho.VtbService.PhonePhieu("dt-1", "DT-2411-01", DateTime.UtcNow.ToString("o"), "kho1", "Xuất từ điện thoại", new() { new KhoLanh.Core.SoKho.VtbService.PhoneItem(KhoLanh.Core.SoKho.VtbService.Keys(s.Vtb.Rows)[1], 3) }) });
    main.Navigate("m1vtb"); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
    var vg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    vg.Model.Set(1, 3, "x"); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
    Snap(main, "37-vi-tri-bot");
    Console.WriteLine($"[VTB] {s.Vtb.Rows.Count} dòng, {s.Vtb.Slips.Count} phiếu");
}
// ---------------- Xử lý PDF & Excel ----------------
{
    // chạy thử thao tác PDF / Excel thật
    {
        var img = new KhoLanh.Core.Scan.RgbaImage(400, 560, Enumerable.Repeat((byte)255, 400 * 560 * 4).ToArray());
        for (var y = 100; y < 140; y++) for (var xx = 50; xx < 350; xx++) { var p = (y * 400 + xx) * 4; img.Px[p] = img.Px[p + 1] = img.Px[p + 2] = 0; }
        var pg = new KhoLanh.Core.Scan.JpegPdf.Page(KhoLanh.App.Controls.ScanImaging.EncodeJpeg(img, 80), 400, 560, false);
        var blank = new KhoLanh.Core.Scan.JpegPdf.Page(KhoLanh.App.Controls.ScanImaging.EncodeJpeg(new KhoLanh.Core.Scan.RgbaImage(400, 560, Enumerable.Repeat((byte)255, 400 * 560 * 4).ToArray()), 80), 400, 560, false);
        var a = KhoLanh.Core.Scan.JpegPdf.Build(new[] { pg, blank, pg }.ToList(), true, "A");
        var m = KhoLanh.App.Controls.PdfRender.Merge(new List<(byte[], string)> { (a, "a"), (a, "b") });
        var ex = KhoLanh.App.Controls.PdfRender.Extract(m, "m", new List<int> { 0, 2 });
        var rt = KhoLanh.App.Controls.PdfRender.Rotate(m, "m", new List<int> { 0 }, 90);
        var st = KhoLanh.App.Controls.PdfRender.Stamp(m, "m", new KhoLanh.App.Controls.PdfRender.StampOpts { Number = true, NumFmt = "Trang {n}/{N}", Watermark = true, WmText = "BẢN SAO" });
        var bl = KhoLanh.App.Controls.PdfRender.BlankPages(m, "m", 0.003);
        var dl = KhoLanh.App.Controls.PdfRender.Delete(m, "m", bl);
        var (rw, rh, _) = KhoLanh.App.Controls.PdfRender.RenderRgbaDpi(st, 0, 72);
        Console.WriteLine($"[PDF] gộp {KhoLanh.App.Controls.PdfRender.Count(m, "m")} trang, tách {KhoLanh.App.Controls.PdfRender.Count(ex, "e")}, xoay {KhoLanh.App.Controls.PdfRender.Count(rt, "r")}, dấu {KhoLanh.App.Controls.PdfRender.Count(st, "s")} ({rw}x{rh}), trang trắng [{string.Join(",", bl)}] → còn {KhoLanh.App.Controls.PdfRender.Count(dl, "d")}");
        File.WriteAllBytes(Path.Combine(outDir, "smoke-stamp.pdf"), st);
        var xf = Path.Combine(outDir, "smoke.xlsx");
        KhoLanh.Core.Bang.ExcelOps.Write(xf, new[] { ("A", new KhoLanh.Core.Bang.CcTable(new[] { "Mã", "SL" }, new[] { new object?[] { " a1 ", "1,234" }, new object?[] { "b2", 5.0 } })) });
        var rd = KhoLanh.Core.Bang.ExcelOps.Read(xf); var tb = KhoLanh.Core.Bang.ExcelOps.ToTable(rd[0]);
        var cl = KhoLanh.Core.Bang.CcBang.CleanTable(tb, new KhoLanh.Core.Bang.CcBang.CleanOpts { Trim = true, NumAll = true });
        Console.WriteLine($"[XLS] {rd.Count} sheet, {tb.Rows.Count} dòng, sửa {cl.Log.Count} ô: {string.Join(" | ", cl.Table.Rows.Select(r => string.Join(";", r)))}");
    }
    main.Navigate("m21"); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
    var lb = main.PageHost.GetVisualDescendants().OfType<ListBox>().First(x => x.IsEffectivelyVisible);
    lb.SelectedIndex = 3; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "38-xu-ly-pdf");
    lb.SelectedIndex = 2; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
    { var xv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.XuLyTepView>().First(); var t = xv.LoadPdfForTest(Path.Combine(outDir, "smoke-stamp.pdf")); while (!t.IsCompleted) { Thread.Sleep(30); Pump(); } for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } }
    Snap(main, "38c-xu-ly-pdf-xem-truoc");
    var tcx = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    tcx.SelectedIndex = 1; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
    var lb2 = main.PageHost.GetVisualDescendants().OfType<ListBox>().First(x => x.IsEffectivelyVisible);
    lb2.SelectedIndex = 2; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "38b-xu-ly-excel");
}
// ---------------- So sánh & Tra cứu bảng ----------------
{
    var T = (string[] h, object?[][] r) => new KhoLanh.Core.Bang.CcTable(h, r);
    var fa = Path.Combine(outDir, "_ton-kho-an-an.xlsx"); var fb = Path.Combine(outDir, "_ton-ke-toan.xlsx");
    KhoLanh.Core.Bang.ExcelOps.Write(fa, new[] { ("Tồn", T(new[] { "Mã hàng", "Tên hàng", "Size", "Tồn (kg)" }, new[] {
        new object?[] { "CA-BASA-FL", "Cá basa fillet", "120-170", 18250.0 }, new object?[] { "TOM-SU-HL", "Tôm sú HLSO", "16-20", 4200.0 },
        new object?[] { "MUC-ONG", "Mực ống làm sạch", "U10", 3100.0 }, new object?[] { "CA-TRA-CAT", "Cá tra cắt khúc", "", 9650.5 },
        new object?[] { "BACHTUOC", "Bạch tuộc cắt", "40-60", 760.0 }, new object?[] { "TOM-THE-PD", "Tôm thẻ PD", "31-40", 5520.0 } })) });
    KhoLanh.Core.Bang.ExcelOps.Write(fb, new[] { ("KT", T(new[] { "Mã hàng", "Tên hàng", "Tồn (kg)", "Đơn giá" }, new[] {
        new object?[] { "CA-BASA-FL", "Cá basa fillet", 18250.0, 52000.0 }, new object?[] { "TOM-SU-HL", "Tôm sú HLSO", 4150.0, 215000.0 },
        new object?[] { "CA-TRA-CAT", "Cá tra cắt khúc", 9650.5, 38000.0 }, new object?[] { "MUC-ONG", "Mực ống làm sạch", 3100.0, 98000.0 },
        new object?[] { "GHE-XANH", "Ghẹ xanh nguyên con", 410.0, 260000.0 }, new object?[] { "TOM-THE-PD", "Tôm thẻ PD", 5502.0, 168000.0 } })) });
    main.Navigate("m22"); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); }
    var sv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.SoSanhBangView>().First();
    sv.SetSide('A', fa, KhoLanh.Core.Bang.ExcelOps.Read(fa)); sv.SetSide('B', fb, KhoLanh.Core.Bang.ExcelOps.Read(fb));
    for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    sv.RunCompare(); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
    sv.ShowCmp("all");
    for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "39-so-sanh-bang");
    var tcs = sv.GetVisualDescendants().OfType<TabControl>().First(); tcs.SelectedIndex = 1; for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    sv.RunLookup(new[] { 3 }); for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "39b-tra-cuu-bang");
    File.Delete(fa); File.Delete(fb);
}
// ---------------- Giao diện Tối + cỡ chữ ----------------
{
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Dark, 1.0);
    foreach (var (key, name) in new[] { ("lx", "40-giao-dien-toi-tong-quan"), ("m3sk", "40b-giao-dien-toi-nxt"), ("m7", "40c-giao-dien-toi-vi-tri"), ("m22", "40d-giao-dien-toi-so-sanh") })
    { main.Navigate(key); for (var i = 0; i < 60; i++) { Thread.Sleep(30); Pump(); } Snap(main, name); }
    KhoLanh.App.AppTheme.Apply(KhoLanh.App.AppTheme.Mode.Light, 1.0);
    main.Navigate("lx"); for (var i = 0; i < 60; i++) { Thread.Sleep(30); Pump(); } Snap(main, "40e-giao-dien-sang-diu");
}
// ---------------- Tìm nhanh toàn app (Ctrl + K) ----------------
{
    var sw = main.OpenSearch(); sw.LoadNow();
    sw.SetQuery("VRHLBTNXECR003140"); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); }
    sw.SelectRow(0); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } Snap(sw, "41-tim-nhanh");
    sw.SetQuery("bot"); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } Snap(sw, "41b-tim-nhanh-module");
    sw.SetQuery("26.11"); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } Snap(sw, "41c-tim-nhanh-phieu");
    sw.SetQuery("btp 50 mks"); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } Snap(sw, "41d-tim-nhanh-btp-50-mks");   // 1.161: chọn module kho để lọc (hàng "Tìm trong:")
    sw.Close(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
}
// ---------------- Đồng bộ điện thoại ----------------
{
    s.PhoneSync.Pick = new HashSet<string> { "M01", "M01VT", "M01VTB", "M02", "M03" };
    main.Navigate("phone"); for (var i = 0; i < 40; i++) { Thread.Sleep(30); Pump(); } Snap(main, "42-dong-bo-dien-thoai");
}
// ---------------- Tự tạo List / Phiếu theo Lịch xuất ----------------
{
    s.LichXuat.Auto = true; s.LichXuat.AutoMode = "phieu";
    try
    {
        s.LichXuat.Load();
        var d1 = DateTime.Today.AddDays(2).ToString("yyyy-MM-dd"); var d2 = DateTime.Today.AddDays(3).ToString("yyyy-MM-dd");
        s.LichXuat.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = d1, Lsx = "26.11.088", ContSo = "TGHU 889120-4" });
        s.LichXuat.Add(new KhoLanh.Core.LichXuat.LichXuatService.Input { Ngay = d2, Lsx = "26.12.140" });
        Console.WriteLine("[AUTO] " + s.PhieuKho.Lists.Count + " List");
    }
    catch (Exception e) { Console.WriteLine("[AUTO] lỗi: " + e.Message); }
    s.LichXuat.AutoMode = "list";
    main.Show("m13", new PhieuKhoView(3)); for (var i = 0; i < 60; i++) { Thread.Sleep(30); Pump(); } Snap(main, "43-tu-dong-da-tao");
}
// ---------------- Danh mục mã hàng ----------------
DmScene();
s.Lan.Dispose();
Console.WriteLine("Xong: " + outDir);

void PxScene()
{
    void W(int n) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    var bfx = System.Reflection.BindingFlags.Instance | System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Public;
    var pkv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.PhieuKhoView>().First();
    var top = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible);
    TabControl Sub() => main.PageHost.GetVisualDescendants().OfType<TabControl>().First(x => x.IsEffectivelyVisible && x != top);
    KhoLanh.App.Controls.SheetGrid Grid() => main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    void Fail(string m) { Console.WriteLine("[PX] LỖI: " + m); Environment.Exit(1); }
    // 1.88: khung soạn phiếu không được nằm chồng lên hàng tên trang ("Phiếu xuất kho" đè nút ← Danh sách)
    void NoOverlap(string what)
    {
        W(8);
        var band = main.FindControl<Border>("PageBand")!; var full = pkv.FullContent!;
        var bandBottom = band.TranslatePoint(new Point(0, band.Bounds.Height), main)!.Value.Y;
        var y = full.TranslatePoint(new Point(0, 0), main)!.Value.Y;
        Console.WriteLine($"[PX] {what}: khung soạn y = {y:0}, đáy hàng tên trang = {bandBottom:0}");
        if (y < bandBottom - 0.5) Fail(what + ": khung soạn phiếu chồng lên tên trang");
    }
    double ow = main.Width, oh = main.Height; main.Width = 1366; main.Height = 768; W(10);   // màn hình nhỏ như máy người dùng
    // 1.82: danh sách nhóm theo tháng (dòng 0 = dòng tháng) → bấm đúp phiếu → khung soạn phiếu chiếm cả trang (phương án B)
    top.SelectedIndex = 0; W(10);
    var g = Grid(); W(4);
    Console.WriteLine($"[PX] danh sách xuất khẩu: dòng 0 = “{g.Model.Get(0, 0)}” · {g.Model.Get(0, 1)}");
    if (!g.Model.Get(0, 0).Contains("Tháng")) Fail("dòng đầu không phải dòng nhóm tháng");
    g.Select(1, 0); W(4); Snap(main, "30-phieu-xuat-khau-danh-sach");
    var rows0 = g.Model.RowCount; g.RowClicked!(0); W(6);
    Console.WriteLine($"[PX] bấm dòng tháng: {rows0} → {g.Model.RowCount} dòng (thu lại)");
    if (g.Model.RowCount >= rows0) Fail("bấm dòng tháng không thu lại");
    Snap(main, "30a-phieu-xuat-khau-thu-thang");
    g.RowClicked!(0); W(6);
    if (g.Model.RowCount != rows0) Fail("bấm dòng tháng lần 2 không mở lại");
    g.Select(1, 0); g.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!)); W(14);
    if (!pkv.EditorOpen) Fail("bấm đúp phiếu không mở khung soạn phiếu");
    var eg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 15);
    Console.WriteLine($"[PX] soạn phiếu xuất khẩu: lưới mặt hàng cao {eg.Bounds.Height:0} px, rộng {eg.Bounds.Width:0} px (cửa sổ {main.Bounds.Width:0}×{main.Bounds.Height:0})");
    // 1.153: lưới mặt hàng gọn — chỉ chừa 2 dòng trống dưới dữ liệu
    
    NoOverlap("soạn phiếu xuất khẩu");
    {   // 1.188: mọi mặt hàng mở sẵn trên 1 trang (phương án A) — thêm 2 mặt hàng thì phải thấy đủ 3 lưới
        void AddMh() { var bt = main.PageHost.GetVisualDescendants().OfType<Button>().First(x => x.IsEffectivelyVisible && (KhoLanh.App.Controls.Icon.TextOf(x.Content) ?? "").Contains("Thêm mặt hàng")); bt.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); W(14); }
        int Open() => main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Count(x => x.IsEffectivelyVisible && x.Model.ColCount == 15);
        var nb = ((System.Collections.IList)typeof(KhoLanh.App.Views.PhieuKhoView).GetField("_blocks", bfx)!.GetValue(pkv)!).Count;
        while (nb < 3) { AddMh(); nb = ((System.Collections.IList)typeof(KhoLanh.App.Views.PhieuKhoView).GetField("_blocks", bfx)!.GetValue(pkv)!).Count; }
        Console.WriteLine($"[PX] phiếu {nb} mặt hàng → {Open()} lưới (phải là 1 lưới chung)");
        if (Open() != 1) Fail("phiếu phải có đúng 1 lưới chung cho mọi mặt hàng");
        var sg1 = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount == 15);
        var nS = Enumerable.Range(0, sg1.Model.RowCount).Count(r => sg1.Model.Get(r, 0) == "S");
        if (nS != nb) Fail($"số dòng tổng ({nS}) khác số mặt hàng ({nb})");
        // gõ vào dòng trống cuối của mặt hàng 1 → tự thêm 1 dòng trống mới
        var rowsBefore = sg1.Model.RowCount;
        var blank1 = Enumerable.Range(0, sg1.Model.RowCount).First(r => sg1.Model.Get(r, 0) != "S" && Enumerable.Range(6, 7).All(c => sg1.Model.Get(r, c).Length == 0));
        sg1.Model.Set(blank1, 7, "31/40"); W(4);
        if (sg1.Model.RowCount != rowsBefore + 1) Fail("gõ vào dòng trống cuối không tự thêm dòng trống mới");
        // 1.218: cột tự giãn theo dữ liệu — gõ chữ dài vào "Packing" (rộng 98) thì cột phải rộng ra (sửa ô → giãn ở mức ưu tiên nền)
        {
            var gmw = sg1.Model; var ip = Enumerable.Range(0, gmw.ColCount).First(c => gmw.Columns[c].Key == "packing");
            var w0 = gmw.Columns[ip].Width;
            var rw = Enumerable.Range(0, gmw.RowCount).First(r => gmw.Get(r, 0) != "S" && gmw.Get(r, 7).Length > 0);
            var old = gmw.Get(rw, ip);
            gmw.Set(rw, ip, "0.800 kg x 12 gói x 6 lớp bao bì đặc biệt"); W(8);
            Console.WriteLine($"[PX] cột Packing: {w0:0} → {gmw.Columns[ip].Width:0} px sau khi gõ chữ dài");
            if (gmw.Columns[ip].Width <= w0 + 20) Fail("cột Packing không tự giãn theo dữ liệu");
            gmw.Set(rw, ip, old); W(4);
        }
        // 1.217: Delete xóa nội dung 1 dòng giữa mặt hàng → dòng đó phải biến mất (không còn dòng trống ở giữa)
        {
            var sgx = sg1; var gmx = sgx.Model;
            var rowsX = gmx.RowCount;
            var withData = Enumerable.Range(0, gmx.RowCount).Where(r => gmx.Get(r, 0) != "S" && gmx.Get(r, 7).Length > 0).ToList();
            if (withData.Count == 0) Fail("không có dòng dữ liệu để thử xóa");
            var victim = withData[0];
            gmx.SetCells(Enumerable.Range(6, 7).Select(c => (victim, c, "")));   // giống bấm Delete trên cả dòng
            W(4);
            if (gmx.RowCount != rowsX - 1 && withData.Count > 1) Fail($"xóa nội dung 1 dòng không gỡ dòng ({rowsX} → {gmx.RowCount})");
            Console.WriteLine($"[PX] xóa nội dung 1 dòng: {rowsX} → {gmx.RowCount} dòng");
        }
        Snap(main, "30b2-phieu-xuat-khau-3-mat-hang");
    }
    Snap(main, "30b-phieu-xuat-khau-nhap-lieu");
    typeof(KhoLanh.App.Views.PhieuKhoView).GetField("_dirty", bfx)!.SetValue(pkv, false);   // đã thêm 2 mặt hàng thử → bỏ cờ chưa lưu để đóng không hỏi
    var closeX = (Func<Task>)Delegate.CreateDelegate(typeof(Func<Task>), pkv, pkv.GetType().GetMethod("CloseEditor", bfx)!);
    _ = closeX(); W(10);
    if (pkv.EditorOpen) Fail("← Danh sách không đóng phiếu");
    W(10); if (main.PageTabs is null) Fail("đóng phiếu: tab đầu trang không kéo lên lại hàng tên trang");
    Console.WriteLine("[PX] ← Danh sách: đã về danh sách");
    // Phiếu xuất nội địa
    top.SelectedIndex = 1; W(14);   // 1.96: Phiếu xuất nội địa là tab thứ 2
    var sub2 = Sub(); sub2.SelectedIndex = 0; W(8);
    var cgv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.CargoView>().First(x => x.IsEffectivelyVisible);
    var g2 = Grid(); g2.Select(1, 0); W(4); Snap(main, "31-phieu-noi-dia-danh-sach");
    g2.RaiseEvent(new Avalonia.Input.TappedEventArgs(Avalonia.Input.InputElement.DoubleTappedEvent, null!)); W(14);
    if (!pkv.EditorOpen) Fail("bấm đúp cont không mở khung soạn phiếu");
    Snap(main, "31b-phieu-noi-dia-nhap-lieu");
    NoOverlap("soạn phiếu nội địa");
    {   // lưới mục hàng Cargo luôn có dòng trống; gõ dòng trống cuối thì thêm dòng · KIỆN / DÃY + gõ Tổng đổ đầy
        var cgg = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.ColCount > 12 && x.Model.Columns[0].Header != "");
        int n0 = cgg.Model.RowCount, t0 = cgg.TotalRows; var h0 = cgg.Bounds.Height;
        Console.WriteLine($"[CARGO] lưới mục hàng cao {h0:0} px (cửa sổ {main.Bounds.Height:0})");
        if (h0 < 0.3 * main.Bounds.Height) Fail("lưới mục hàng còn thấp");
        cgg.Model.Set(t0 - 1, 2, "01.08 L9"); W(4);   // gõ vào dòng trống cuối cùng
        Console.WriteLine($"[CARGO] dòng: {n0} có số liệu, hiện {t0}; gõ dòng {t0} → {cgg.Model.RowCount} dòng, hiện {cgg.TotalRows}");
        if (t0 < KhoLanh.App.Views.CargoView.MinRows || cgg.TotalRows < cgg.Model.RowCount + KhoLanh.App.Views.CargoView.MinSpare) Fail("thiếu dòng trống");
        Snap(main, "31b2-phieu-noi-dia-them-dong");
        cgg.Model.Undo(); W(2);
        var cap = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible && x.Model.Columns[0].Header == "" && x.Model.ColCount > 12);
        cap.Model.SetCells(Enumerable.Range(1, 20).Select(d => (0, 1 + d, "63")).ToList()); W(3);
        cgg.Model.Set(0, 9, "150"); W(4);
        Console.WriteLine($"[CARGO] KIỆN/DÃY 20×63, gõ Tổng 150 → dãy 1–4: {string.Join(", ", Enumerable.Range(10, 4).Select(c => cgg.Model.Get(0, c)))}");
        Snap(main, "31b3-phieu-noi-dia-kien-day");
        cgg.Model.Undo(); cap.Model.Undo(); W(2);
        // 1.88: Ctrl+D ở hàng KIỆN / DÃY (1 dòng) = chép ô đầu vùng chọn sang các ô còn lại; Ctrl+R như Excel
        cap.Model.Set(0, 2, "55"); cap.SelectRange(new KhoLanh.Core.Grid.CellRange(0, 2, 0, 8)); cap.Focus(); W(2);
        cap.OnKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.D, KeyModifiers = Avalonia.Input.KeyModifiers.Control, RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent }); W(3);
        var capVals = string.Join(",", Enumerable.Range(2, 8).Select(c => cap.Model.Get(0, c)));
        Console.WriteLine($"[CARGO] Ctrl+D dãy 1–7: {capVals}");
        if (capVals != "55,55,55,55,55,55,55,") Fail("Ctrl+D hàng KIỆN / DÃY không chép sang");
        Snap(main, "31b4-kien-day-ctrl-d");
        cap.Model.Undo(); cap.Model.Set(0, 9, "40"); cap.SelectRange(new KhoLanh.Core.Grid.CellRange(0, 9, 0, 11)); W(2);
        cap.OnKey(new Avalonia.Input.KeyEventArgs { Key = Avalonia.Input.Key.R, KeyModifiers = Avalonia.Input.KeyModifiers.Control, RoutedEvent = Avalonia.Input.InputElement.KeyDownEvent }); W(3);
        if (cap.Model.Get(0, 11) != "40") Fail("Ctrl+R không chép sang phải");
        cap.Model.Undo(); cap.Model.Undo(); cap.Model.Undo(); W(2);
        // 1.88: gõ Size-quy cách sai / không có tồn → chỉ cảnh báo (ô Loại + Size-quy cách tô màu, khung phải "Cần xử lý")
        var r0 = cgg.Model.RowCount;
        cgg.Model.SetCells(new List<(int, int, string)> { (r0, 0, "BTP"), (r0, 1, "0390-6"), (r0 + 1, 0, "BTP"), (r0 + 1, 1, "12x") }); W(6);
        var warn = (System.Collections.IDictionary)typeof(KhoLanh.App.Views.CargoView).GetField("_warn", bfx)!.GetValue(cgv)!;
        var info = ((TextBlock)typeof(KhoLanh.App.Views.CargoView).GetField("_stockInfo", bfx)!.GetValue(cgv)!).Text ?? "";
        Console.WriteLine($"[CARGO] cảnh báo {warn.Count} dòng: {info.Replace("\n", " | ")}");
        if (warn.Count < 2 || cgg.CellBackground!(r0, 1) is null || cgg.CellTip!(r0 + 1, 1) is null) Fail("không cảnh báo Size-quy cách sai / không có tồn");
        Snap(main, "31b5-canh-bao-size-quy-cach");
        cgg.Model.Undo(); W(2);
    }
    var pvb = main.PageHost.GetVisualDescendants().OfType<Avalonia.Controls.Primitives.ToggleButton>().First(x => x.IsEffectivelyVisible && x.Content as string == "Xem trước");
    pvb.IsChecked = true; W(6); Snap(main, "31c-phieu-noi-dia-xem-truoc"); pvb.IsChecked = false; W(2);
    typeof(KhoLanh.App.Views.CargoView).GetField("_dirty", bfx)!.SetValue(cgv, false);
    var closeC = (Func<Task>)Delegate.CreateDelegate(typeof(Func<Task>), cgv, typeof(KhoLanh.App.Views.CargoView).GetMethod("CloseEditor", bfx)!);
    _ = closeC(); W(10);
    if (pkv.EditorOpen) Fail("← Danh sách không đóng cont");
    sub2 = Sub(); sub2.SelectedIndex = 1; W(6); Snap(main, "31d-phieu-noi-dia-danh-muc");
    sub2.SelectedIndex = 0; top.SelectedIndex = 0; Pump();
    main.Width = ow; main.Height = oh; W(6);
}

void DmScene()
{
    s.TongHop.Load();
    var th = System.Text.Json.Nodes.JsonNode.Parse(s.Lan.Read("tong-hop", "MaDaTao")) as System.Text.Json.Nodes.JsonArray ?? new System.Text.Json.Nodes.JsonArray();
    var codes = th.OfType<System.Text.Json.Nodes.JsonObject>().Select(o => o["Mã"]?.ToString() ?? "").Where(c => c.Length == 21).Take(3).ToList();
    if (codes.Count > 0)
    {
        var typo = codes[0][..13] + "9" + codes[0][14..];   // 1 ký tự size gõ sai
        th.Add(new System.Text.Json.Nodes.JsonObject { ["STT"] = th.Count + 1, ["Mã"] = codes[0], ["Ghi chú"] = "dòng trùng" });
        th.Add(new System.Text.Json.Nodes.JsonObject { ["STT"] = th.Count + 1, ["Mã"] = typo, ["Ghi chú"] = "" });
        th.Add(new System.Text.Json.Nodes.JsonObject { ["STT"] = th.Count + 1, ["Mã"] = "ABC123", ["Ghi chú"] = "mã thiếu ký tự" });
        s.Lan.Write("tong-hop", new Dictionary<string, System.Text.Json.Nodes.JsonArray?> { ["MaDaTao"] = th });
    }
    main.Navigate("m3dm"); for (var i = 0; i < 80; i++) { Thread.Sleep(30); Pump(); }
    var dv = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Views.DanhMucMaView>().First();
    var ds = s.DanhMuc;
    Console.WriteLine($"  [DM] {ds.Rows.Count} mã · cần xử lý {ds.XlNow().Count} (thiếu {ds.XlNow().Missing.Count}, trùng {ds.XlNow().Dups.Count}, gõ sai {ds.XlNow().Near.Count})");
    var dq = dv.GetVisualDescendants().OfType<TextBox>().First(); dq.Text = codes.Count > 0 ? codes[0][..6] : "";
    var dcb = dv.GetVisualDescendants().OfType<ComboBox>().First(); dcb.SelectedIndex = 1; dcb.SelectedIndex = 0;
    for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); } Snap(main, "44-danh-muc-ma-hang");
    var dt = dv.GetVisualDescendants().OfType<TabControl>().First(); dt.SelectedIndex = 1; for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); } Snap(main, "44b-danh-muc-can-xu-ly");
    dt.SelectedIndex = 0; dq.Text = ""; for (var i = 0; i < 120; i++) { Thread.Sleep(30); Pump(); }
    FilterScene();
}

// Lọc theo cột (1.49): dòng tìm kiếm riêng từng cột + danh sách lọc phân tầng ở nút ▾ tiêu đề — kiểm trên bảng thật (Danh mục mã hàng).
void FilterScene()
{
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().Where(x => x.IsEffectivelyVisible).OrderByDescending(x => x.Model.RowCount).First();
    var total = g.Model.RowCount;
    var tc = Enumerable.Range(0, g.Model.ColCount).FirstOrDefault(c => g.Model.Columns[c].Type != "number" && Enumerable.Range(0, Math.Min(total, 50)).Count(r => g.Model.Get(r, c).Length > 3) > 10);
    var word = Enumerable.Range(0, total).Select(r => g.Model.Get(r, tc)).Where(v => v.Length > 3).Select(v => v.Split(' ')[0]).GroupBy(v => v).OrderByDescending(x => x.Count()).First().Key;
    g.SetFilter(tc, word[..Math.Min(4, word.Length)].ToLowerInvariant());
    for (var i = 0; i < 20; i++) { Thread.Sleep(30); Pump(); }
    var shown = g.ShownRows.Count;
    var okRows = g.ShownRows.All(r => KhoLanh.Core.Grid.GridFilter.MatchText(g.CellText(r, tc), word[..Math.Min(4, word.Length)]));
    g.Select(g.ShownRows.Count > 1 ? g.ShownRows[1] : 0, tc);
    var selOk = g.Row == (g.ShownRows.Count > 1 ? g.ShownRows[1] : 0);
    Console.WriteLine($"  [Lọc] cột \"{g.Model.Columns[tc].Header}\" chứa \"{word[..Math.Min(4, word.Length)]}\": {shown}/{total} dòng · đúng={okRows} · chọn dòng dữ liệu={selOk}");
    Snap(main, "45-loc-theo-cot");
    var lc = Enumerable.Range(0, g.Model.ColCount).Where(c => c != tc && g.Model.Columns[c].Width >= 46)
        .OrderBy(c => g.ShownRows.Select(r => g.CellText(r, c)).Distinct().Count() is var n && n > 1 ? n : 9999).First();
    g.Col = lc; g.OpenFilterMenu(lc);
    for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); }
    Snap(main, "45b-loc-danh-sach-phan-tang");
    foreach (var w in Avalonia.Controls.Primitives.OverlayLayer.GetOverlayLayer(main)?.GetVisualDescendants().OfType<Button>() ?? Enumerable.Empty<Button>())
        if (KhoLanh.App.Controls.Icon.TextOf(w.Content) == "Hủy") { w.RaiseEvent(new Avalonia.Interactivity.RoutedEventArgs(Button.ClickEvent)); break; }
    g.ClearFilters(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    Console.WriteLine($"  [Lọc] bỏ lọc: {g.ShownRows.Count}/{total} dòng");
    // 1.71: bấm tiêu đề cột → A→Z, bấm lại → Z→A
    g.ToggleSort(tc); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    var asc = g.ShownRows.Take(5).Select(r => g.CellText(r, tc)).ToList();
    Snap(main, "45d-sap-xep-a-z");
    g.ToggleSort(tc); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    Console.WriteLine($"  [Sắp xếp] A→Z: {string.Join(" | ", asc)} · Z→A đầu: {g.CellText(g.ShownRows[0], tc)}");
    Snap(main, "45e-sap-xep-z-a");
    g.ClearSort();
    // 1.52: ⤢ mở bảng ra cửa sổ lớn (cùng dữ liệu)
    _ = g.OpenLarge(); for (var i = 0; i < 30; i++) { Thread.Sleep(30); Pump(); }
    if (KhoLanh.App.Controls.SheetGrid.LastLarge is { } big)
    {
        var bg = big.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
        Console.WriteLine($"  [Cửa sổ lớn] {big.Width:0}×{big.Height:0} · {bg.Model.RowCount} dòng · cùng dữ liệu={ReferenceEquals(bg.Model, g.Model)}");
        Snap(big, "45c-bang-cua-so-lon");
        big.Close(); for (var i = 0; i < 10; i++) { Thread.Sleep(30); Pump(); }
    }
}

static string FindRepo()
{
    var d = new DirectoryInfo(AppContext.BaseDirectory);
    while (d is not null && !File.Exists(Path.Combine(d.FullName, "Directory.Build.props"))) d = d.Parent;
    return d?.FullName ?? Directory.GetCurrentDirectory();
}

void BtScene()
{
    void W(int n) { for (var i = 0; i < n; i++) { Thread.Sleep(30); Pump(); } }
    Window Dlg() { for (var i = 0; i < 60 && main.OwnedWindows.Count == 0; i++) W(1); return main.OwnedWindows.Last(); }
    object? Call(object o, string m) => o.GetType().GetMethod(m, System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.Invoke(o, null);
    main.Navigate("m2"); W(40); Snap(main, "41-ton-kho-gui");
    {   // hộp thoại có bảng (cùng khuôn "Lịch sử nạp Excel"): dựng bằng Ui.Dialog + Ui.Show như các màn hình
        var gm = new KhoLanh.Core.Grid.GridModel { ReadOnly = true };
        gm.Load(new[] { new KhoLanh.Core.Grid.GridColumn("t", "Lúc nạp", 140), new KhoLanh.Core.Grid.GridColumn("f", "File", 260), new KhoLanh.Core.Grid.GridColumn("r", "Dòng", 80, "number") },
            Enumerable.Range(1, 30).Select(i => new[] { $"{i:00}/11/2026 08:00", $"TON KHO {i:00}.11.xlsx", (3000 + i * 17).ToString() }));
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new Border { BorderThickness = new Thickness(1), BorderBrush = Avalonia.Media.Brushes.Gray, Child = new KhoLanh.App.Controls.SheetGrid(gm) { SpareRows = 0, Height = 340 } });
        var cl = new Button { Content = "Đóng" }; body.Children.Add(Ui.Buttons(cl));
        _ = Ui.Show(main, Ui.Dialog("Lịch sử nạp Excel · Tồn kho An An", body, 1000));
    }
    var h = Dlg(); W(10);
    Console.WriteLine($"[BT] lịch sử nạp: CanResize={h.CanResize} {h.Bounds.Width:0}x{h.Bounds.Height:0}");
    Snap(h, "bt-lich-su-nap");
    h.Width = 1300; h.Height = 760; W(10);
    var hg = h.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First();
    Console.WriteLine($"[BT] sau kéo giãn: {h.Bounds.Width:0}x{h.Bounds.Height:0} bảng cao {hg.Bounds.Height:0}");
    Snap(h, "bt-lich-su-nap-gian"); h.Close(); W(4);
    main.Navigate("m4"); W(40);
    var tc = main.PageHost.GetVisualDescendants().OfType<TabControl>().First(); tc.SelectedIndex = 1; W(10);
    var g = main.PageHost.GetVisualDescendants().OfType<KhoLanh.App.Controls.SheetGrid>().First(x => x.IsEffectivelyVisible);
    {   // 1.92: chỉ ngày mới nhất mở, các ngày cũ thu gọn; bấm dòng tổng ngày = mở / thu; dòng Tổng không đổi
        bool Head(int r) => g.Model.Get(r, 0).StartsWith("▾") || g.Model.Get(r, 0).StartsWith("▸");
        double? Tot() { g.InvalidateVisual(); W(4); return ((double?[])typeof(KhoLanh.App.Controls.SheetGrid).GetField("_sumAll", System.Reflection.BindingFlags.NonPublic | System.Reflection.BindingFlags.Instance)!.GetValue(g)!)[4]; }
        var open0 = Enumerable.Range(0, g.Model.RowCount).Count(r => g.Model.Get(r, 0).StartsWith("▾"));
        var n0 = g.Model.RowCount; var t0 = Tot();
        Snap(main, "22e-ra-dong-thu-gon");
        var h2 = Enumerable.Range(0, g.Model.RowCount).First(r => g.Model.Get(r, 0).StartsWith("▸"));
        var oldTxt = g.Model.Get(h2, 0); g.RowClicked!(h2); W(10); var n1 = g.Model.RowCount; var t1 = Tot();
        var h1 = Enumerable.Range(0, g.Model.RowCount).First(r => g.Model.Get(r, 0).StartsWith("▾"));
        g.RowClicked!(h1); W(10); var n2 = g.Model.RowCount; var t2 = Tot();
        Console.WriteLine($"[THUGON] ngày mở lúc đầu {open0}, dòng {n0} → mở 1 ngày cũ {n1} → thu ngày mới {n2}; Net tổng {t0} / {t1} / {t2}");
        if (open0 != 1 || n1 <= n0 || n2 >= n1 || t0 is null || Math.Abs((t0 ?? 0) - (t1 ?? 0)) > 0.01 || Math.Abs((t1 ?? 0) - (t2 ?? 0)) > 0.01) { Console.WriteLine("[THUGON] LỖI"); s.Lan.Dispose(); Environment.Exit(1); }
        var old = oldTxt[2..];   // trả về như lúc mở trang: ngày mới nhất mở, ngày cũ thu
        g.RowClicked!(0); W(10); g.RowClicked!(Enumerable.Range(0, g.Model.RowCount).First(r => g.Model.Get(r, 0) == "▾ " + old)); W(10);
    }
    var heads = Enumerable.Range(0, g.Model.RowCount).Where(r => g.Model.Get(r, 0).StartsWith("▾") || g.Model.Get(r, 0).StartsWith("▸")).Take(2).ToList();
    g.SetChecked(heads, true); W(10); Snap(main, "22c-ra-dong-tich-ngay");
    _ = Call(main.PageHost.Content!, "DayImage"); var d = Dlg(); W(10);
    Console.WriteLine($"[BT] ảnh gộp: {d.Title} CanResize={d.CanResize} {d.Bounds.Width:0}x{d.Bounds.Height:0}");
    Snap(d, "22d-ra-dong-anh-gop"); d.Close(); W(4);
}
