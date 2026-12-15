using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.TonKho;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.430: hộp «Cột đã nhận» khi thêm file Excel vào cuối trang Kiểm kê / Gia công (trước đây chỉ ghép cột ĐÚNG TÊN, cột khác tên bị bỏ im lặng).
/// Mỗi cột nhập được của trang: ô chọn cột của file (đã chọn sẵn theo tên / tên đồng nghĩa / tên đã nhớ) + giá trị mẫu dòng đầu.
/// Cột chưa nhận được tô đỏ nhạt. Trả mảng chỉ số cột file theo thứ tự <c>defs</c> (-1 = bỏ trống), null = Đóng.
/// </summary>
public static class EntryNapCot
{
    private const string None = "(để trống)";

    public static async Task<int[]?> Ask(Visual owner, IReadOnlyList<MauFile.Cot> defs, IReadOnlyList<string> heads, IReadOnlyList<string[]> rows, int[] auto)
    {
        int[]? result = null;
        string Mau(int c) => c < 0 ? "" : rows.Select(r => c < r.Length ? r[c].Trim() : "").FirstOrDefault(v => v.Length > 0) ?? "";
        var items = new[] { None }.Concat(heads.Select((h, i) => $"{h}  ·  cột {i + 1}")).ToList();
        var grid = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), RowSpacing = 4, ColumnSpacing = 10 };
        var boxes = new List<ComboBox>();
        grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
        void Head(string t, int col) { var tb = new TextBlock { Text = t, FontWeight = FontWeight.Bold, FontSize = 12.5, Foreground = AppTheme.Brush("#5D6B78") }; Grid.SetColumn(tb, col); grid.Children.Add(tb); }
        Head("Cột của trang", 0); Head("Lấy từ cột của file", 1); Head("Giá trị mẫu", 2);
        for (var i = 0; i < defs.Count; i++)
        {
            grid.RowDefinitions.Add(new RowDefinition(GridLength.Auto));
            var r = i + 1;
            var lab = new TextBlock { Text = defs[i].Label, VerticalAlignment = VerticalAlignment.Center, FontSize = 13 };
            var cb = new ComboBox { ItemsSource = items, SelectedIndex = auto[i] + 1, HorizontalAlignment = HorizontalAlignment.Stretch, MinWidth = 240 };
            var mau = new TextBlock { Text = Mau(auto[i]), VerticalAlignment = VerticalAlignment.Center, FontSize = 12.5, Foreground = AppTheme.Brush("#5D6B78"), MaxWidth = 220, TextTrimming = TextTrimming.CharacterEllipsis };
            var wrap = new Border { CornerRadius = new CornerRadius(4), Padding = new Thickness(4, 1), Child = lab, Background = auto[i] < 0 ? AppTheme.Brush("#FDE8E6") : Brushes.Transparent };
            cb.SelectionChanged += (_, _) => { mau.Text = Mau(cb.SelectedIndex - 1); wrap.Background = cb.SelectedIndex <= 0 ? AppTheme.Brush("#FDE8E6") : Brushes.Transparent; };
            Grid.SetRow(wrap, r); Grid.SetRow(cb, r); Grid.SetRow(mau, r); Grid.SetColumn(cb, 1); Grid.SetColumn(mau, 2);
            grid.Children.Add(wrap); grid.Children.Add(cb); grid.Children.Add(mau);
            boxes.Add(cb);
        }
        var nhan = auto.Count(x => x >= 0);
        var body = new StackPanel { Spacing = 10 };
        body.Children.Add(new TextBlock
        {
            Text = $"App đã nhận {nhan}/{defs.Count} cột theo tên cột. Kiểm tra lại, cột nào sai thì chọn cột khác của file; cột tự chọn được nhớ cho lần nạp sau.",
            TextWrapping = TextWrapping.Wrap, FontSize = 13,
        });
        var used = heads.Count - auto.Count(x => x >= 0);
        if (used > 0)
            body.Children.Add(new TextBlock { Text = $"File còn {used} cột chưa dùng (không thêm vào trang).", FontSize = 12, Foreground = AppTheme.Brush("#5D6B78") });
        body.Children.Add(new ScrollViewer { Content = grid, MaxHeight = 460 });
        var ok = new Button { Content = "Thêm vào trang", IsDefault = true, Classes = { "primary" } };
        var close = new Button { Content = "Đóng", IsCancel = true };
        body.Children.Add(Ui.Buttons(close, ok));
        var w = Ui.Dialog("Cột đã nhận", body, 720);
        ok.Click += (_, _) => { result = boxes.Select(b => b.SelectedIndex - 1).ToArray(); w.Close(); };
        close.Click += (_, _) => w.Close();
        await Ui.Show(owner, w);
        return result;
    }
}
