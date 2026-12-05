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
        var gs = new CheckBox { Content = "Gộp size: các dòng cùng mã hàng + size + trọng lượng trong một vị trí thành 1 dòng (cộng số lượng)", IsChecked = true };
        var gm = new CheckBox { Content = "Gộp mã hàng: các dòng cùng mã rút gọn (mặt hàng + size, như Phiếu In vị trí) thành 1 dòng", IsChecked = false };
        var body = new StackPanel { Spacing = 8 };
        body.Children.Add(new SelectableTextBlock { Text = "Xuất theo mẫu Phiếu in vị trí của Sơ đồ kho: mỗi dãy 1 sheet, ĐỦ vị trí theo sơ đồ (vị trí trống vẫn có dòng), cột Số lượng = số lượng còn lại, có sẵn cột Kiểm kê + Ghi chú để ghi tay. Chỉ xuất phạm vi Kho / Khu / Dãy đang chọn.", TextWrapping = Avalonia.Media.TextWrapping.Wrap });
                foreach (var c in new[] { gs, gm }) { c.Content = new TextBlock { Text = (string)c.Content!, TextWrapping = Avalonia.Media.TextWrapping.Wrap }; body.Children.Add(c); }
        var ok = new Button { Content = "Xuất", IsDefault = true, Classes = { "primary" } };
        var no = new Button { Content = "Đóng", IsCancel = true };
        body.Children.Add(Ui.Buttons(no, ok));
        var w = Ui.Dialog("Xuất Excel tách theo vị trí", body, 560);
        ok.Click += (_, _) => { result = (2, new XuatTheoSoDo.Options(gs.IsChecked == true, gm.IsChecked == true, true)); w.Close(); };
        no.Click += (_, _) => w.Close();
        await Ui.Show(owner, w);
        return result;
    }
}
