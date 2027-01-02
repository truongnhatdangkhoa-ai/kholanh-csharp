using Avalonia.Input.Platform;
using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Threading;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.Scan;
using QRCoder;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.224: Scan › tab «Nhận từ điện thoại» — ảnh / PDF chụp bằng module Scan trên điện thoại (Android) gửi qua Google Drive cá nhân,
/// PC nhận về và mở thẳng vào trang làm việc (khỏi Zalo → tải xuống → nạp lại). Ghép 1 lần bằng mã QR (<see cref="ScanNhanService.PairCodeAsync"/>).
/// </summary>
public sealed partial class ScanView
{
    private static ScanNhanService Nhan => App.Services.ScanNhan;
    private readonly GridModel _nm = new() { ReadOnly = true };
    private SheetGrid? _ng;
    private List<ScanNhanService.Item> _nItems = new();
    private readonly TextBlock _nStatus = new() { Classes = { "muted" }, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Tag = "keep" };
    private readonly DispatcherTimer _nTimer = new() { Interval = TimeSpan.FromSeconds(40) };
    private bool _nBusy;

    private Control BuildNhan()
    {
        _ng = new SheetGrid(_nm) { SpareRows = 0, RowChecks = true };
        _nm.Load(new[]
        {
            new GridColumn("n", "Tên file", 330) { ReadOnly = true }, new GridColumn("t", "Gửi lúc", 140) { ReadOnly = true }, new GridColumn("s", "Dung lượng", 100, "number") { ReadOnly = true },
        }, Enumerable.Empty<string[]>());
        var tools = new ToolRow { Margin = new Thickness(0, 0, 0, 6) };
        tools.Children.Add(Btn("Nhận đã chọn → mở trong Scan", () => ReceiveAsync(false), "Tải các file đã tích (không tích thì dòng đang chọn) về máy và đưa vào trang làm việc", true));
        tools.Children.Add(Btn("Nhận tất cả", () => ReceiveAsync(true)));
        tools.Children.Add(Btn("Làm mới", () => RefreshNhan(true)));
        tools.Children.Add(ToolRow.Gap());
        tools.Children.Add(Btn("Hiện mã ghép điện thoại…", ShowPairAsync, "Hiện mã QR để quét bằng điện thoại Android (làm 1 lần cho mỗi điện thoại)"));
        var help = Muted("Trên điện thoại: Scan › chụp / chọn ảnh › «Gửi PDF về máy tính» (hoặc «Gửi ảnh gốc»). File lên thư mục KhoLanh_Scan trên Google Drive của bạn — tài khoản Google cá nhân đã đăng nhập ở Lưu trữ cá nhân. Điện thoại chỉ cần ghép 1 lần bằng mã QR.");
        var dock = new DockPanel { Margin = new Thickness(0, 4, 0, 0) };
        DockPanel.SetDock(tools, Dock.Top); dock.Children.Add(tools);
        DockPanel.SetDock(help, Dock.Top); help.Margin = new Thickness(0, 0, 0, 6); dock.Children.Add(help);
        DockPanel.SetDock(_nStatus, Dock.Bottom); _nStatus.Margin = new Thickness(0, 6, 0, 0); dock.Children.Add(_nStatus);
        dock.Children.Add(_ng);
        return dock;
    }

    /// <summary>Gắn sự kiện tab — gọi SAU khi <c>_tabs</c> đã dựng (BuildNhan chạy lúc dựng danh sách tab, khi đó _tabs còn null → lỗi 1.227 "không mở được Scan").</summary>
    private void WireNhan()
    {
        _nTimer.Tick += (_, _) => { if (_tabs.SelectedIndex == 2 && IsEffectivelyVisible) _ = RefreshNhan(false); };
        AttachedToVisualTree += (_, _) => { _nTimer.Start(); };
        DetachedFromVisualTree += (_, _) => _nTimer.Stop();
        _tabs.SelectionChanged += (_, e) => { if (ReferenceEquals(e.Source, _tabs) && _tabs.SelectedIndex == 2) _ = RefreshNhan(true); };
    }

    private async Task RefreshNhan(bool say)
    {
        if (_nBusy) return;
        _nBusy = true;
        try
        {
            if (!Nhan.Linked) { _nItems = new(); ShowNhan(); _nStatus.Text = "Chưa đăng nhập Google. Vào Công cụ › Lưu trữ cá nhân, bấm Đăng nhập Google (Gmail cá nhân — riêng với Gmail sao lưu của app), rồi quay lại đây."; return; }
            if (say) _nStatus.Text = "Đang hỏi Google Drive…";
            _nItems = await Nhan.ListAsync();
            ShowNhan();
            _nStatus.Text = _nItems.Count == 0 ? $"Chưa có file mới từ điện thoại (Google: {Nhan.Email}). Tự kiểm tra lại mỗi 40 giây khi đang mở tab này." : $"{_nItems.Count} file mới từ điện thoại (Google: {Nhan.Email}).";
        }
        catch (Exception e) { _nStatus.Text = "✕ " + (e is KhoLanh.Core.Services.BusinessException ? e.Message : Ui.Describe(e)); }
        finally { _nBusy = false; }
    }

    private void ShowNhan()
    {
        string Sz(long b) => b >= 1048576 ? (b / 1048576.0).ToString("0.0", Ui.Vi) + " MB" : Math.Max(1, b / 1024) + " KB";
        _nm.Load(new[]
        {
            new GridColumn("n", "Tên file", 330) { ReadOnly = true }, new GridColumn("t", "Gửi lúc", 140) { ReadOnly = true }, new GridColumn("s", "Dung lượng", 100, "number") { ReadOnly = true },
        }, _nItems.Select(i => new[] { i.Name, i.Modified.ToString("HH:mm dd/MM/yyyy"), Sz(i.Size) }));
    }

    private async Task ReceiveAsync(bool all)
    {
        if (_nBusy) return;
        if (_nItems.Count == 0) { await RefreshNhan(true); if (_nItems.Count == 0) return; }
        List<ScanNhanService.Item> pick;
        if (all) pick = _nItems.ToList();
        else
        {
            var rows = _ng!.CheckedRows.Count > 0 ? _ng.CheckedRows.ToList() : new List<int> { _ng.Row };
            pick = rows.Where(r => r >= 0 && r < _nItems.Count).Select(r => _nItems[r]).ToList();
        }
        if (pick.Count == 0) { _nStatus.Text = "Chọn (hoặc tích) ít nhất 1 file."; return; }
        _nBusy = true; List<string> got = new();
        try
        {
            _nStatus.Text = $"Đang nhận {pick.Count} file…";
            var dir = Path.Combine(App.DataFolder, "scan", "nhan", DateTime.Now.ToString("yyyy-MM"));
            got = await Nhan.ReceiveAsync(pick, dir);
        }
        catch (Exception e) { _nStatus.Text = "✕ " + (e is KhoLanh.Core.Services.BusinessException ? e.Message : Ui.Describe(e)); _nBusy = false; return; }
        _nBusy = false;
        if (got.Count == 0) { _nStatus.Text = "Không nhận được file nào (có thể đã bị xóa trên Drive)."; await RefreshNhan(false); return; }
        _tabs.SelectedIndex = 0;
        await AddFiles(got);
        _status.Text = $"Đã nhận {got.Count} file từ điện thoại vào trang làm việc.";
        await RefreshNhan(false);
    }

    private async Task ShowPairAsync()
    {
        string code;
        try { _nStatus.Text = "Đang tạo mã ghép…"; code = await Nhan.PairCodeAsync(); _nStatus.Text = ""; }
        catch (Exception e) { await Ui.Message(this, e is KhoLanh.Core.Services.BusinessException ? e.Message : Ui.Describe(e), "Chưa ghép được"); _nStatus.Text = ""; return; }
        Bitmap bmp;
        using (var gen = new QRCodeGenerator())
        using (var data = gen.CreateQrCode(code, QRCodeGenerator.ECCLevel.L))
            bmp = new Bitmap(new MemoryStream(new PngByteQRCode(data).GetGraphic(8)));
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock { Text = "Ghép điện thoại Android", FontSize = 17, FontWeight = FontWeight.Bold });
        body.Children.Add(new TextBlock { Text = "Trên điện thoại: mở app Kho Lạnh › Scan › «Gửi PDF về máy tính» › «Quét mã QR», rồi đưa camera vào mã dưới đây.", TextWrapping = TextWrapping.Wrap });
        body.Children.Add(new Border { Background = Brushes.White, Padding = new Thickness(10), HorizontalAlignment = HorizontalAlignment.Center, Child = new Image { Source = bmp, Width = 420, Height = 420 } });
        body.Children.Add(new TextBlock { Text = "⚠ Mã này cho phép gửi / nhận file trong thư mục KhoLanh_Scan trên Google Drive của bạn. Đừng chụp ảnh gửi người khác; ghép xong cứ đóng hộp này. Mất điện thoại: đăng xuất Google ở đây (hoặc thu hồi ở myaccount.google.com › Bảo mật).", Classes = { "muted" }, FontSize = 12, TextWrapping = TextWrapping.Wrap });
        var copy = new Button { Content = "Chép mã (dán vào điện thoại)" }; var close = new Button { Content = "Đóng" };
        var w = Ui.Dialog("Ghép điện thoại", body, 500);
        copy.Click += async (_, _) => { if (TopLevel.GetTopLevel(this)?.Clipboard is { } cb) { await cb.SetTextAsync(code); copy.Content = "Đã chép"; } };
        close.Click += (_, _) => w.Close();
        body.Children.Add(Ui.Buttons(copy, close));
        await Ui.Show(this, w);
    }
}
