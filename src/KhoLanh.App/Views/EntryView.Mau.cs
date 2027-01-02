using Avalonia.Controls;
using KhoLanh.App.Controls;
using KhoLanh.Core.Entry;

namespace KhoLanh.App.Views;

/// <summary>1.504: mẫu cột sửa ở Hệ thống › Trang mẫu (<see cref="TrangMauView"/>); trong module chỉ còn việc gắn với trang đang mở, ở «⋯ Thêm».</summary>
public partial class EntryView
{
    private static readonly List<WeakReference<EntryView>> Song = new();
    private static List<EntryView> DangSong(EntryService svc)
    {
        Song.RemoveAll(w => !w.TryGetTarget(out _));
        return Song.Select(w => w.TryGetTarget(out var v) ? v : null).OfType<EntryView>().Where(v => ReferenceEquals(v._svc, svc)).ToList();
    }

    private void BuildMauMenu()
    {
        Song.Add(new WeakReference<EntryView>(this));
        var edit = Svc.CanEdit; var suaMau = edit && App.Services.Session.CanViec(GcMode ? "m25gc.mau" : "m6.mau"); var truoc = CloseButton;
        void Them(string t, string tip, Func<Task> click)
        {
            var b = ToolRow.More(new Button { Content = t }); ToolTip.SetTip(b, tip);
            b.Click += async (_, _) => await click();
            AddBarButton(b, truoc); truoc = b;
        }
        async Task TrangMo(Action a) { if (_page is null) { await Ui.Message(this, "Chưa mở trang nào. Chọn trang ở ô «Trang» trước."); return; } a(); }
        if (edit)
        {
            Them("Cột của trang đang mở…", "Thêm / bớt / đổi chỗ cột của riêng trang này, không đổi mẫu", () => TrangMo(() => OnColumns(null, null!)));
            if (suaMau) Them("Lưu trang đang mở thành mẫu…", "Lưu bộ cột của trang này thành mẫu để tạo trang sau", () => TrangMo(() => OnSaveTemplate(null, null!)));
        }
        Them("Thứ tự cột của tôi…", "Đổi thứ tự cột bạn thấy (theo tài khoản, máy nào cũng vậy) cho mọi trang cùng mẫu — trang lưu vẫn giữ thứ tự chung", ThuTuCotDialog);   // 1.542
        Them((suaMau ? "Sửa mẫu " : "Xem mẫu ") + (GcMode ? "Gia công…" : "Kiểm kê…"), "Mở Hệ thống › Trang mẫu",
            () => TrangMauView.Mo(this, GcMode ? TrangMauView.GiaCong : TrangMauView.KiemKe, _page?.Template ?? (GcMode ? "gia-cong" : "kiem-ke")));
    }

    /// <summary>Mẫu dùng tạo trang được ở Kiểm kê (<paramref name="gc"/> = Gia công): mẫu có sẵn của module, hoặc mẫu tự tạo đủ cột của trang kiểm kê.</summary>
    internal static bool DungDuoc(EntryService.Template t, bool gc) => t.Id == (gc ? "gia-cong" : "kiem-ke")
        || !(gc && t.BuiltIn) && t.Id is not ("trong" or "nhap-kho" or "xuat-kho") && KhoLanh.Core.KiemKe.KiemKeCore.IsKiemKe(t.Columns.Select(c => c.Header));

    /// <summary>Lưu trang đang nhập dở ở mọi màn hình của <paramref name="svc"/> trước khi đổi bộ cột của trang. False = có trang chưa lưu được.</summary>
    internal static async Task<bool> LuuHet(EntryService svc)
    {
        foreach (var v in DangSong(svc))
            for (var i = 0; i < 3 && (v._dirty || v._saving); i++)   // tự điền chạy trong lúc lưu → còn phần mới, lưu tiếp
                if (!await v.FlushAsync()) return false;
        return true;
    }

    /// <summary>Mẫu vừa đổi → bảng trống chờ nhập theo bộ cột mới; <paramref name="cacTrang"/>: cột của trang đã tạo cũng đổi → đọc lại trang đang mở.</summary>
    internal static void MauDaDoi(EntryService svc, bool cacTrang)
    {
        foreach (var v in DangSong(svc))
        {
            if (v._dirty || v._saving) continue;
            if (v._draft) { v.RefreshTplNames(); v.OpenDraft(focus: false); }
            else if (cacTrang && v._page is not null) v.ReopenCurrent();
            else v.RefreshTplNames();
        }
    }
}
