using Avalonia.Controls;
using Avalonia.Interactivity;
using KhoLanh.App.Controls;

namespace KhoLanh.App.Views;

/// <summary>
/// 1.531 (người dùng duyệt mẫu 31/12/2026, cách A) — Kiểm kê › Danh sách trang có cột «Tồn»: mặc định mở, người dùng tự tắt trang không muốn tính vào Tồn kiểm kê.
/// Tắt chỉ ảnh hưởng Tồn kiểm kê (PC + điện thoại); Số liệu tổng hợp, Đối chiếu, Chốt kỳ, Xuất kiểm kê vẫn tính đủ. Gia công / thùng rác không có cột này.
/// </summary>
public partial class EntryView
{
    private bool _chiTat;   // đang chỉ hiện trang tắt «Tồn»
    private MenuItem _tonMo = null!, _tonTat = null!, _tonLoc = null!;
    private bool CoTon => KkOnly && !GcMode && TrashToggle.IsChecked != true;

    private void BuildTonMenu()
    {
        _tonMo = new MenuItem(); _tonTat = new MenuItem(); _tonLoc = new MenuItem();
        _tonMo.Click += async (_, _) => await DatTon(Ticked().Select(i => i.Page.Id).ToList(), true);
        _tonTat.Click += async (_, _) => await DatTon(Ticked().Select(i => i.Page.Id).ToList(), false);
        _tonLoc.Click += (_, _) => { _chiTat = !_chiTat; FillList(CurItem?.Page.Id); };
        var menu = new MenuFlyout();
        menu.Items.Add(_tonMo); menu.Items.Add(_tonTat); menu.Items.Add(new Separator()); menu.Items.Add(_tonLoc);
        TonButton.Flyout = menu;
        TonButton.MinWidth = 104; if (KkOnly && !GcMode) SearchBox.Width = 190;   // bề rộng cố định: bấm công tắc không làm thanh công cụ xuống dòng, đẩy bảng lệch dưới chuột
        _pg.SwitchClicked = r => { if (r >= 0 && r < _shown.Count) _ = DatTon(new List<string> { _shown[r].Page.Id }, _shown[r].Page.TonTat); };
    }

    private void SyncTonMenu(int n)
    {
        _tonMo.Header = n > 0 ? $"Mở {n} trang đã tích" : "Mở các trang đã tích";
        _tonTat.Header = n > 0 ? $"Tắt {n} trang đã tích" : "Tắt các trang đã tích";
        _tonMo.IsEnabled = _tonTat.IsEnabled = n > 0 && Svc.CanEdit;
        var tat = _items.Count(i => i.Page.TonTat);
        TonButton.Content = tat > 0 ? $"Tồn ({tat} tắt) ▾" : "Tồn ▾"; TonButton.Classes.Set("primary", _chiTat);
        _tonLoc.Header = _chiTat ? "Hiện lại tất cả trang" : "Chỉ xem trang đang tắt";
    }

    private async Task DatTon(List<string> ids, bool mo)
    {
        if (ids.Count == 0) return;
        if (!Svc.CanEdit) { await Ui.Message(this, "Tài khoản chỉ được xem, không tắt / mở trang vào Tồn kiểm kê được.", "Tồn kiểm kê"); return; }
        if (!await Ui.Run(this, () => App.Services.KiemKe.SetTon(ids, mo))) return;
        _savedAny = true;   // sang Tồn kiểm kê thì đọc lại số liệu
        var top = _pg.TopRow;
        if (_chiTat && _items.All(i => !i.Page.TonTat || mo && ids.Contains(i.Page.Id))) _chiTat = false;   // hết trang tắt → hiện lại tất cả
        ReloadList(CurItem?.Page.Id);
        _pg.TopRow = top; _pg.Refresh();   // không nhảy về dòng đang chọn
    }

    /// <summary>Tồn kiểm kê › «Xem trang tắt»: mở Danh sách trang, chỉ hiện trang đang tắt.</summary>
    internal void MoTrangTat()
    {
        if (TrashToggle.IsChecked == true) TrashToggle.IsChecked = false;
        SearchBox.Text = ""; _chiTat = true;
        Ui.MoTab(Tabs, 1);
        FillList(CurItem?.Page.Id);
    }
}
