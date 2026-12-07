using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.TonKho;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.364: khung "Cột chưa nhận được" trong hộp xem trước khi nạp (Tồn kho An An / Tồn kho gửi / Tồn theo vị trí) và hộp riêng cho file Kế toán.
/// Mỗi cột bắt buộc không thấy trong file: ô chọn cột của file (đã chọn sẵn cột giống nhất) + nút «Nhận» → ghi nhớ tên gọi khác
/// (<see cref="CotNap.Them"/>), lần đọc sau tự nhận; <paramref name="onSaved"/> để màn hình đọc lại file ngay.
/// Có tên gọi khác đã nhớ thì liệt kê kèm nút «Bỏ nhớ».
/// </summary>
public static class CotNapBox
{
    public static Control? Build(string db, IReadOnlyList<string> headers, IReadOnlyList<MauFile.Cot> defs, Action onSaved)
    {
        if (headers.Count == 0) return null;
        var src = App.Services.Lan;
        var al = CotNap.Doc(src, db);
        var thieu = CotNap.ThieuCot(headers, defs, al);
        var nho = defs.Where(d => al.TryGetValue(MauFile.Key(d.Label), out var l) && l.Count > 0).ToList();
        if (thieu.Count == 0 && nho.Count == 0) return null;
        var sp = new StackPanel { Spacing = 5 };
        if (thieu.Count > 0)
        {
            sp.Children.Add(new TextBlock { Text = "⚠ Cột bắt buộc chưa nhận được — chọn cột tương ứng trong file", FontWeight = FontWeight.Bold, FontSize = 13.5, Foreground = AppTheme.Brush("#B42318"), TextWrapping = TextWrapping.Wrap });
            var con = CotNap.CotConLai(headers, defs, al);
            const string none = "(không có cột này)";
            foreach (var t in thieu)
            {
                var cb = new ComboBox { ItemsSource = new[] { none }.Concat(con).ToList(), MinWidth = 200 };
                cb.SelectedIndex = t.Header is null ? 0 : Math.Max(0, con.IndexOf(t.Header) + 1);
                var ok = new Button { Content = "Nhận" };
                var label = t.Label;
                ok.Click += (_, _) =>
                {
                    if (cb.SelectedItem is not string s || s == none) return;
                    try { CotNap.Them(src, db, label, s); } catch { return; }
                    onSaved();
                };
                var line = new StackPanel { Orientation = Orientation.Horizontal, Spacing = 8, Children = { new TextBlock { Text = $"“{t.Label}” là cột", VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, MinWidth = 150 }, cb, ok } };
                sp.Children.Add(line);
            }
            sp.Children.Add(new TextBlock { Text = "App nhớ tên cột này cho các lần nạp sau (mọi máy cùng dùng).", FontSize = 12, Foreground = AppTheme.Brush("#5D6B78"), Tag = "keep" });
        }
        foreach (var d in nho)
        {
            var names = string.Join(", ", al[MauFile.Key(d.Label)].Select(x => "“" + x + "”"));
            var bo = new Button { Content = "Bỏ nhớ", Classes = { "ghost" } };
            var label = d.Label;
            bo.Click += (_, _) => { try { CotNap.Bo(src, db, label); } catch { return; } onSaved(); };
            sp.Children.Add(new StackPanel
            {
                Orientation = Orientation.Horizontal, Spacing = 8,
                Children = { new TextBlock { Text = $"Đã nhớ: {names} = “{d.Label}”", FontSize = 12.5, VerticalAlignment = VerticalAlignment.Center, Foreground = AppTheme.Brush("#5B4BC4") }, bo },
            });
        }
        return new Border
        {
            Background = AppTheme.Brush(thieu.Count > 0 ? "#FDE8E6" : "#EEEBFC"), BorderBrush = AppTheme.Brush(thieu.Count > 0 ? "#B42318" : "#5B4BC4"),
            BorderThickness = new Thickness(1), CornerRadius = new CornerRadius(6), Padding = new Thickness(12, 7), Child = sp,
        };
    }

    /// <summary>Hộp riêng (file không đọc được vì thiếu cột). Trả true khi người dùng đã nhận ít nhất 1 cột → đọc lại file.</summary>
    public static async Task<bool> Ask(Window owner, string title, string db, IReadOnlyList<string> headers, IReadOnlyList<MauFile.Cot> defs)
    {
        var saved = false; Window? w = null;
        var box = Build(db, headers, defs, () => { saved = true; w?.Close(); });
        if (box is null) return false;
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(box);
        var close = new Button { Content = "Đóng", IsCancel = true };
        body.Children.Add(Ui.Buttons(close));
        w = Ui.Dialog(title, new ScrollViewer { Content = body, MaxHeight = 520 }, 640);
        close.Click += (_, _) => w.Close();
        await Ui.Show(owner, w);
        return saved;
    }
}
