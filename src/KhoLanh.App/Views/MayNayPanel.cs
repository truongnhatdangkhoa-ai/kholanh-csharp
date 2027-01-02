using Avalonia;
using Avalonia.Controls;
using Avalonia.Layout;
using Avalonia.Media;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.387: «Máy này» (tên kho, nơi lưu dữ liệu) — chuyển từ Cài đặt máy (đã bỏ khỏi menu) vào Hệ thống › Kết nối.
/// Lưu tên kho / đổi nơi lưu cần quyền "backup" (Sao lưu và cài đặt) như trước.
/// </summary>
public static class MayNayPanel
{
    public static Border Build(Control owner)
    {
        var s = App.Services;
        var name = new TextBox { Text = s.Settings.Get(SettingsService.WarehouseName), PlaceholderText = "VD: Kho lạnh số 1" };
        ToolTip.SetTip(name, "Hiện dưới chữ KHO LẠNH trên thanh menu");
        var save = new Button { Content = "Lưu", IsVisible = s.Session.Can("backup") };
        save.Click += async (_, _) =>
        {
            var v = (name.Text ?? "").Trim();
            if (await Ui.Run(owner, () => { s.Session.Require("backup"); s.Settings.Set(SettingsService.WarehouseName, v); }))
                MainWindow.Of(owner)?.SetSubtitle("Đã lưu tên kho — mở lại phần mềm để thấy trên thanh menu.");
        };
        var path = new TextBlock { Text = s.Db.FilePath, VerticalAlignment = VerticalAlignment.Center, TextTrimming = TextTrimming.CharacterEllipsis, Tag = "keep" };
        ToolTip.SetTip(path, s.Db.FilePath);
        var open = new Button { Content = "Mở thư mục dữ liệu" };
        open.Click += (_, _) => Ui.OpenExternal(App.DataFolder);
        var change = new Button { Content = "Đổi nơi lưu dữ liệu…" };
        change.Click += async (_, _) => await ChangeFolder(owner);

        var r1 = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*,Auto"), ColumnSpacing = 8 };
        r1.Children.Add(new TextBlock { Text = "Tên kho", VerticalAlignment = VerticalAlignment.Center, Width = 60 });
        Grid.SetColumn(name, 1); r1.Children.Add(name); Grid.SetColumn(save, 2); r1.Children.Add(save);
        var r2 = new Grid { ColumnDefinitions = new ColumnDefinitions("Auto,*"), ColumnSpacing = 8 };
        r2.Children.Add(new TextBlock { Text = "Dữ liệu", VerticalAlignment = VerticalAlignment.Center, Width = 60 });
        Grid.SetColumn(path, 1); r2.Children.Add(path);
        var r3 = new WrapPanel { Orientation = Orientation.Horizontal, Children = { open, change } };
        change.IsVisible = s.Session.Can(Perm.NoiLuu);   // 1.482
        open.Margin = new Thickness(0, 0, 8, 6); change.Margin = new Thickness(0, 0, 0, 6);
        return new Border { Classes = { "card" }, Child = new StackPanel { Spacing = 8, Children =
        {
            new TextBlock { Text = "Máy này", Classes = { "section" } }, r1, r2, r3,
        } } };
    }

    /// <summary>Đổi thư mục lưu database: chép dữ liệu hiện tại sang (hoặc dùng dữ liệu có sẵn ở đó), app đóng để mở lại.</summary>
    private static async Task ChangeFolder(Control owner)
    {
        var s = App.Services;
        if (KhoLanh.Core.Data.DataLocation.EnvFolder is not null)
        {
            await Ui.Message(owner, "Máy này đang đặt thư mục dữ liệu bằng biến môi trường KHOLANH_DATA — đổi ở đó.");
            return;
        }
        if (!await Ui.Run(owner, () => s.Session.Require(Perm.NoiLuu))) return;
        var target = await Ui.OpenFolder(owner, "Chọn thư mục lưu dữ liệu mới");
        if (target is null) return;
        if (KhoLanh.Core.Data.DataLocation.Same(target, App.DataFolder)) { await Ui.Message(owner, "Đây là thư mục đang dùng."); return; }
        string full = "";
        if (!await Ui.Run(owner, () => full = KhoLanh.Core.Data.DataLocation.Validate(target))) return;
        var has = KhoLanh.Core.Data.DataLocation.HasDb(full);
        var text = has
            ? $"Thư mục\n{full}\nđã có dữ liệu Kho Lạnh.\n\nChuyển sang DÙNG dữ liệu đó? Dữ liệu ở thư mục hiện tại vẫn giữ nguyên, không bị xóa."
            : $"Chép toàn bộ dữ liệu hiện tại sang\n{full}\nvà dùng thư mục này từ lần mở sau?\n\nThư mục cũ giữ nguyên làm bản dự phòng.";
        if (!await Ui.Confirm(owner, text, "Đổi nơi lưu dữ liệu", has ? "Dùng dữ liệu đó" : "Chép và đổi") || !await MainWindow.ChoThoat(owner, "Đổi nơi lưu dữ liệu")) return;
        if (!await Ui.Run(owner, () =>
            {
                if (!has) s.Backup.BackupTo(Path.Combine(full, KhoLanh.Core.Data.DataLocation.DbFileName));
                new KhoLanh.Core.Data.DataLocation().Save(full);
                s.Audit.Log(s.Session.Username, "Đổi nơi lưu dữ liệu", $"{App.DataFolder} → {full}");
            })) return;
        await Ui.Message(owner, $"Đã đổi nơi lưu dữ liệu sang:\n{full}\n\nApp sẽ đóng lại — hãy mở lại Kho Lạnh để dùng thư mục mới.");
        AppUpdater.ExitForUpdate();
    }
}
