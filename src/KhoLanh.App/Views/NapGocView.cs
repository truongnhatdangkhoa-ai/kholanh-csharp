using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.App.Controls;
using KhoLanh.Core.Grid;
using KhoLanh.Core.NapGoc;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>1.436: tải lại file Excel gốc đã nạp (dùng ở «Lịch sử nạp» của từng module và màn hình File đã nạp).</summary>
internal static class NapGocUi
{
    /// <summary>Nhật ký file gốc của 1 module (lỗi mạng / chưa đăng nhập → danh sách trống, không chặn hộp Lịch sử nạp).</summary>
    public static async Task<List<GocEntry>> ListAsync(string? db)
    {
        if (NapGocService.Current is not { } s) return new();
        try { return await Task.Run(() => s.List(db)); }
        catch { return new(); }
    }

    /// <summary>Ô «File gốc» của 1 dòng Lịch sử nạp.</summary>
    public static string Cell(GocEntry? e) => e is null ? "Không có" : e.StLabel;

    /// <summary>Nút «Tải file gốc» cho dòng đang chọn.</summary>
    public static Button TaiButton(Visual owner, Func<GocEntry?> pick)
    {
        var b = new Button { Content = "⬇ Tải file gốc" };
        ToolTip.SetTip(b, "Lưu lại đúng file Excel đã nạp ở dòng đang chọn");
        b.Click += async (_, _) =>
        {
            if (pick() is { } e) await Tai(owner, e);
            else await Ui.Message(owner, "Chọn một dòng có file gốc (cột «File gốc» ghi «Đã lưu») rồi bấm lại.", "Tải file gốc");
        };
        return b;
    }

    public static string ViSaoThieu(GocEntry? e) => e is null
        ? "Lần nạp này không có file gốc trên máy chủ (nạp trước khi app bắt đầu lưu file gốc, hoặc chưa nối được máy chủ), nên không lấy lại tồn được.\n\nNếu còn file Excel ở máy: bấm «Nạp file Excel…» và chọn file đó."
        : e.St == GocEntry.Lon ? "File này lớn hơn 50 MB nên không được lưu." : "File gốc của lần nạp này đã bị xóa (quá hạn giữ hoặc Quản trị xóa).\n\nNếu còn file Excel ở máy: bấm «Nạp file Excel…» và chọn file đó.";

    /// <summary>1.529: lấy file gốc về thư mục tạm (đúng tên cũ) rồi đưa vào luồng nạp thường của module; xong thì xóa file tạm.</summary>
    public static async Task DungLai(Visual v, GocEntry e, string ten, Func<string, Task> nap)
    {
        if (NapGocService.Current is not { } s) { await Ui.Message(v, "Chưa sẵn sàng, thử lại sau ít giây.", "Dùng lại file cũ"); return; }
        var dir = Path.Combine(Path.GetTempPath(), "kholanh-" + Guid.NewGuid().ToString("N"));
        ten = string.Concat((ten.Length > 0 ? ten : e.File).Select(c => c is '/' or '\\' || Path.GetInvalidFileNameChars().Contains(c) ? '_' : c));
        var path = Path.Combine(dir, ten.Length > 0 ? ten : "file-goc.xlsx");
        try
        {
            if (!await Ui.RunAsync(v, () => Task.Run(() => { var b = s.Lay(e); Directory.CreateDirectory(dir); File.WriteAllBytes(path, b); }))) return;
            await nap(path);
        }
        finally { try { if (Directory.Exists(dir)) Directory.Delete(dir, true); } catch { /* file tạm, Windows tự dọn */ } }
    }

    public static async Task Tai(Visual v, GocEntry e)
    {
        if (NapGocService.Current is not { } s) { await Ui.Message(v, "Chưa sẵn sàng, thử lại sau ít giây.", "Tải file gốc"); return; }
        if (!e.HasFile) { await Ui.Message(v, e.St == GocEntry.Lon ? "File này lớn hơn 50 MB nên không được lưu." : "File gốc của lần nạp này đã bị xóa (quá hạn giữ hoặc Quản trị xóa).", "Tải file gốc"); return; }
        var ext = Path.GetExtension(e.File).TrimStart('.');
        if (ext.Length == 0) ext = "xlsx";
        var path = await Ui.SaveFile(v, "Lưu file gốc đã nạp", e.File.Length > 0 ? e.File : "file-goc." + ext, ext, "File " + ext.ToUpperInvariant());
        if (path is null) return;
        byte[]? bytes = null;
        if (!await Ui.RunAsync(v, async () => bytes = await Task.Run(() => s.Lay(e)))) return;
        try { await File.WriteAllBytesAsync(path, bytes!); }
        catch (Exception x) { await Ui.Message(v, "Không ghi được file: " + Ui.Describe(x), "Tải file gốc"); return; }
        Ui.Exported(v, path);
    }
}

/// <summary>
/// 1.436 (người dùng duyệt «Đề xuất lưu file gốc», giữ 45 ngày): HỆ THỐNG › File đã nạp — mọi file Excel đã nạp vào các module, lưu chung trên máy chủ.
/// Ai cũng xem / tải được file của module mình có quyền xem; Quản trị xóa file và đổi hạn giữ / dung lượng tối đa.
/// </summary>
public sealed class NapGocView : UserControl, IPage
{
    public string Title => "File đã nạp";
    public string Subtitle => "File Excel gốc của mọi lần nạp vào app, lưu chung trên máy chủ. Chọn dòng rồi bấm «Tải file gốc». Quá hạn giữ hoặc vượt dung lượng thì xóa file cũ nhất trước (dòng nhật ký vẫn giữ); file trên 50 MB không lưu; máy mất mạng giữ file lại và gửi khi nối lại.";

    private static readonly IBrush Line = AppTheme.Brush("#D0D7E2");
    private readonly GridModel _m = new() { ReadOnly = true };
    private readonly SheetGrid _g;
    private readonly ComboBox _mod = new() { MinWidth = 220 };
    private readonly ComboBox _khi = new() { ItemsSource = new[] { "7 ngày gần đây", "30 ngày gần đây", "Tất cả" }, SelectedIndex = 1, MinWidth = 150 };
    private readonly TextBox _tim = new() { PlaceholderText = "Tìm tên file / người nạp", MinWidth = 220 };
    private readonly TextBlock _st = new() { FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Classes = { "muted" } };
    private readonly TextBlock _dung = new() { FontSize = 12.5 };
    private readonly ComboBox _ngay = new() { ItemsSource = GocCaiDat.NgayChon.Select(n => n + " ngày").ToList(), MinWidth = 110 };
    private readonly ComboBox _gb = new() { ItemsSource = GocCaiDat.GbChon.Select(n => n + " GB").ToList(), MinWidth = 90 };
    private readonly bool _admin;
    private List<GocEntry> _all = new(), _shown = new();
    private bool _loading;

    public NapGocView()
    {
        _admin = App.Services.Session.CanViec(KhoLanh.Core.Models.Perm.XoaGoc);   // 1.517: cấp được cho từng tài khoản
        _g = new SheetGrid(_m) { SpareRows = 0 };
        var bar = new ToolRow { Margin = new Thickness(0, 0, 0, 6) };
        bar.Children.Add(ToolRow.Pin(_mod)); bar.Children.Add(_khi); bar.Children.Add(_tim);
        bar.Children.Add(Btn("⬇ Tải file gốc", async () => { if (Pick() is { } e) await NapGocUi.Tai(this, e); else await Ui.Message(this, "Chọn một dòng trong bảng trước.", "Tải file gốc"); }, "primary"));
        if (_admin) bar.Children.Add(Btn("Xóa file", Xoa, "danger"));
        bar.Children.Add(Btn("Tải lại", LoadAsync));
        bar.Children.Add(ToolRow.Gap()); bar.Children.Add(ToolRow.Pin(_st));
        _mod.SelectionChanged += (_, _) => { if (!_loading) Render(); };
        _khi.SelectionChanged += (_, _) => { if (!_loading) Render(); };
        _tim.TextChanged += (_, _) => { if (!_loading) Render(); };

        var foot = new WrapPanel { ItemSpacing = 8, LineSpacing = 4, Margin = new Thickness(0, 8, 0, 0) };
        foot.Children.Add(_dung);
        if (_admin)
        {
            foot.Children.Add(Lb("·  Giữ file trong")); foot.Children.Add(_ngay); foot.Children.Add(Lb("tối đa")); foot.Children.Add(_gb);
            foot.Children.Add(Btn("Lưu", LuuCaiDat, "primary"));
        }
        _dung.VerticalAlignment = VerticalAlignment.Center;
        ToolTip.SetTip(_dung, "File quá hạn hoặc vượt dung lượng tối đa thì tự xóa, file cũ nhất trước; dòng nhật ký vẫn giữ. File lớn hơn 50 MB không lưu. "
            + "Máy đang mất mạng giữ file lại và gửi lên máy chủ khi nối lại." + (_admin ? "" : " Chỉ Quản trị xóa file và đổi hạn giữ."));

        var root = new DockPanel { Margin = new Thickness(12) };
        DockPanel.SetDock(bar, Dock.Top); DockPanel.SetDock(foot, Dock.Bottom);
        root.Children.Add(bar); root.Children.Add(foot);
        root.Children.Add(new Border { BorderBrush = Line, BorderThickness = new Thickness(1), Child = _g });
        Content = root;
        _ = LoadAsync();
    }

    private static Button Btn(string text, Func<Task> click, string? cls = null)
    {
        var b = new Button { Content = text }; if (cls is not null) b.Classes.Add(cls);
        b.Click += async (_, _) => await click();
        return b;
    }
    private static TextBlock Lb(string t) => new() { Text = t, VerticalAlignment = VerticalAlignment.Center };

    private GocEntry? Pick() => _g.Row >= 0 && _g.Row < _shown.Count ? _shown[_g.Row] : null;

    private async Task LoadAsync()
    {
        if (NapGocService.Current is not { } s) { _st.Text = "Chưa sẵn sàng."; return; }
        _st.Text = "Đang tải…";
        try
        {
            var (list, cd) = await Task.Run(() => (s.List(), s.CaiDat()));
            _all = list;
            var (cfg, bytes, files) = cd;
            _dung.Text = $"Đang lưu {files:#,0} file · {Mb(bytes)} / {cfg.Gb} GB · giữ {cfg.Ngay} ngày, quá hạn thì tự xóa file cũ nhất trước.";
            _loading = true;
            var mods = _all.Select(e => e.Ten).Where(t => t.Length > 0).Distinct().OrderBy(t => t, StringComparer.CurrentCulture).ToList();
            var cur = _mod.SelectedItem as string;
            mods.Insert(0, "Tất cả module");
            _mod.ItemsSource = mods; _mod.SelectedIndex = Math.Max(0, cur is null ? 0 : mods.IndexOf(cur));
            _ngay.SelectedIndex = Math.Max(0, Array.IndexOf(GocCaiDat.NgayChon, cfg.Ngay));
            _gb.SelectedIndex = Math.Max(0, Array.IndexOf(GocCaiDat.GbChon, cfg.Gb));
            _loading = false;
            Render();
        }
        catch (Exception e) { _loading = false; _st.Text = ""; _dung.Text = "Không tải được danh sách: " + (e is BusinessException ? e.Message : Ui.Describe(e)); }
    }

    private void Render()
    {
        var mod = _mod.SelectedIndex > 0 ? _mod.SelectedItem as string : null;
        var tu = _khi.SelectedIndex switch { 0 => DateTime.UtcNow.AddDays(-7), 1 => DateTime.UtcNow.AddDays(-30), _ => DateTime.MinValue };
        var q = (_tim.Text ?? "").Trim();
        _shown = _all.Where(e => (mod is null || e.Ten == mod) && e.When >= tu
                && (q.Length == 0 || e.File.Contains(q, StringComparison.CurrentCultureIgnoreCase) || e.User.Contains(q, StringComparison.CurrentCultureIgnoreCase))).ToList();
        _m.Load(new[]
        {
            new GridColumn("t", "Lúc nạp", 125), new GridColumn("m", "Module", 210), new GridColumn("f", "File", 300), new GridColumn("z", "Dung lượng", 90, "number"),
            new GridColumn("u", "Người · máy", 190), new GridColumn("st", "File gốc", 130),
        }, _shown.Select(e => new[]
        {
            e.When == DateTime.MinValue ? "" : e.When.ToLocalTime().ToString("dd/MM/yyyy HH:mm"), e.Ten, e.File, Mb(e.Size),
            e.User + (e.Host.Length > 0 ? " · " + e.Host : ""), e.StLabel,
        }));
        _g.Refresh();
        _st.Text = $"{_shown.Count:#,0} lần nạp" + (_shown.Count != _all.Count ? $" (trong {_all.Count:#,0})" : "");
    }

    private static string Mb(long b) => b < 1024 * 1024 ? $"{Math.Max(1, b / 1024.0):#,0} KB" : $"{b / 1024.0 / 1024:#,0.#} MB";

    private async Task Xoa()
    {
        if (Pick() is not { } e || NapGocService.Current is not { } s) { await Ui.Message(this, "Chọn một dòng trong bảng trước.", "Xóa file"); return; }
        if (!e.HasFile) { await Ui.Message(this, "Lần nạp này không còn file để xóa.", "Xóa file"); return; }
        if (!await Ui.Confirm(this, $"Xóa file gốc «{e.File}» ({e.Ten}, nạp lúc {e.When.ToLocalTime():dd/MM/yyyy HH:mm})?\n\nDòng nhật ký vẫn giữ. Lần nạp khác cùng nội dung file cũng mất file. Không lấy lại được.", "Xóa file", "Xóa")) return;
        if (await Ui.RunAsync(this, () => Task.Run(() => s.Xoa(e)))) await LoadAsync();
    }

    private async Task LuuCaiDat()
    {
        if (NapGocService.Current is not { } s || _ngay.SelectedIndex < 0 || _gb.SelectedIndex < 0) return;
        var c = new GocCaiDat { Ngay = GocCaiDat.NgayChon[_ngay.SelectedIndex], Gb = GocCaiDat.GbChon[_gb.SelectedIndex] };
        if (await Ui.RunAsync(this, () => Task.Run(() => s.LuuCaiDat(c)))) await LoadAsync();
    }
}
