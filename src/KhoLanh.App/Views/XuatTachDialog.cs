using Avalonia;
using Avalonia.Controls;
using KhoLanh.Core.Entry;

namespace KhoLanh.App.Views;

/// <summary>1.333: hộp chọn khi «Xuất tách theo Kho / Khu / Dãy» — mức tách + gộp size / gộp mã + cột ghi tay «Kiểm lần 2».</summary>
public static class XuatTachDialog
{
    public static async Task<(int Level, XuatTheoSoDo.Options Opt)?> Ask(Visual owner)
    {
        (int, XuatTheoSoDo.Options)? result = null;
        var lv = new ComboBox { ItemsSource = new[] { "Mỗi Kho một sheet", "Mỗi Khu một sheet", "Mỗi Dãy một sheet" }, SelectedIndex = 2, HorizontalAlignment = Avalonia.Layout.HorizontalAlignment.Stretch };
        var gs = new CheckBox { Content = "Gộp size: các dòng cùng mã hàng + size + trọng lượng trong một vị trí thành 1 dòng (cộng số lượng)", IsChecked = true };
        var gm = new CheckBox { Content = "Gộp mã hàng: các dòng cùng mã rút gọn (mặt hàng + size, như Phiếu In vị trí) thành 1 dòng", IsChecked = false };
        var kl = new CheckBox { Content = "Thêm cột ghi tay «Kiểm lần 2» và «Ghi chú kiểm lại»", IsChecked = true };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new SelectableTextBlock { Text = "Mỗi sheet liệt kê ĐỦ vị trí theo Sơ đồ kho (đủ 3 hoặc 4 khoang tùy dãy); vị trí trống vẫn có 1 dòng chỉ ghi mã vị trí.", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
        body.Children.Add(lv);
        foreach (var c in new[] { gs, gm, kl }) { c.Content = new TextBlock { Text = (string)c.Content!, TextWrapping = Avalonia.Media.TextWrapping.Wrap }; body.Children.Add(c); }
        var ok = new Button { Content = "Xuất", IsDefault = true, Classes = { "primary" } };
        var no = new Button { Content = "Đóng", IsCancel = true };
        body.Children.Add(Ui.Buttons(no, ok));
        var w = Ui.Dialog("Xuất Excel tách theo vị trí", body, 560);
        ok.Click += (_, _) => { result = (Math.Max(0, lv.SelectedIndex), new XuatTheoSoDo.Options(gs.IsChecked == true, gm.IsChecked == true, kl.IsChecked == true)); w.Close(); };
        no.Click += (_, _) => w.Close();
        await Ui.Show(owner, w);
        return result;
    }
}
