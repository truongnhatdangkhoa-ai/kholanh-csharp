using Avalonia;
using Avalonia.Controls;
using Avalonia.Controls.Documents;
using Avalonia.Media;
using KhoLanh.Core.DuPhong;
using KhoLanh.Core.Lan;

namespace KhoLanh.App.Views;

/// <summary>1.489: cài database dự phòng trên Supabase; 1.490: màn hình máy con khi máy chủ tắt và đang dùng bản dự phòng.</summary>
public sealed partial class MayChuView
{
    private static Run[] DuPhongTrangThai()
    {
        var d = S.DuPhong;
        if (d.Loi.Length > 0) return new[] { Bad("✖ " + Short(d.Loi, 120)) };
        if (d.LanCuoi is not { } t) return new[] { Muted("đang chờ lượt chép đầu") };
        return new[] { Ok("✓"), Muted($" chép lần cuối {t:HH:mm:ss dd/MM} · {d.SoBang} bảng · Supabase {d.DungLuong / 1048576.0:0.#} / 500 MB") };
    }

    private void RenderDuPhong(LanService lan, int pending)
    {
        State = "may-don-du-phong";
        _status.BorderBrush = AppTheme.Brush("#F2C46B");
        var luu = lan.LuuDem; var chua = lan.ChuaGui();
        var subs = new List<Control>
        {
            Line(TriedRuns()),
            Line(Muted("Dữ liệu: "), Plain(lan.OfflineSource)),
            Line(Muted("Chờ gửi: "), chua > 0 ? Warn($"{chua} thay đổi") : Plain("0")),
        };
        if (luu)
        {
            State = "may-don-luu-dem";
            if (pending > chua) subs.Add(Line(Muted("Đã lưu lên bản dự phòng: "), Ok($"{pending - chua} bảng")));
            if (S.DuPhong.LoiDem.Length > 0) subs.Add(Line(Bad(S.DuPhong.LoiDem)));
            _status.Child = Head("warn", "Lưu dự phòng", "Máy chủ đang tắt, phần bạn lưu được gửi cho các máy khác qua database dự phòng", subs, RetryButton());
            FillPending(pending);
            return;
        }
        _status.Child = Head("warn", "Bản dự phòng", "Máy chủ đang tắt, máy này dùng dữ liệu mới nhất từ database dự phòng", subs, RetryButton());
        _boxes.Children.Add(SoftBox("#FFF2D6", "#9A5B00", "Phần bạn sửa chưa sang máy khác ngay",
            "Thay đổi được giữ trên máy này và tự gửi lên khi máy chủ bật lại. Nếu hai máy cùng sửa một dòng, Quản trị chọn bản giữ lại trên máy chủ."));
        FillPending(pending);
    }

    private async Task DuPhongDialog()
    {
        var d = S.DuPhong;
        var url = new TextBox { Text = d.Url, PlaceholderText = "https://xxxxxxxx.supabase.co", Margin = new Thickness(0, 4, 0, 10) };
        var khoa = new TextBox { PlaceholderText = d.CoKhoa ? "Đã lưu — để trống nếu không đổi" : "sb_publishable_…", PasswordChar = '•', Margin = new Thickness(0, 4, 0, 0) };
        var msg = new TextBlock { TextWrapping = TextWrapping.Wrap, FontSize = 12.5, Margin = new Thickness(0, 10, 0, 0), Tag = "keep" };
        void Bao(string mau, string chu) { msg.Foreground = AppTheme.Brush(mau); msg.Text = chu; }
        var dong = new Button { Content = "Đóng", IsCancel = true };
        var tat = new Button { Content = "Tắt" };
        var so = new Button { Content = "So lại từng bảng" };
        var luu = new Button { Content = "Lưu và bật", Classes = { "primary" } };
        void Nut(bool ranh) { luu.IsEnabled = ranh; so.IsEnabled = tat.IsEnabled = ranh && S.DuPhong.On; }
        void HienTrangThai()
        {
            if (!d.On) Bao("#5D6B78", "Đang tắt.");
            else if (d.Loi.Length > 0) Bao("#B42318", "✖ " + d.Loi);
            else if (d.LanCuoi is { } t) Bao("#1E7B4A", $"✓ Đang bật · chép lần cuối {t:HH:mm:ss dd/MM} · {d.SoBang} bảng · Supabase {d.DungLuong / 1048576.0:0.#} / 500 MB");
            else Bao("#5D6B78", "Đang bật, chờ lượt chép đầu.");
        }
        // 1.492: chọn theo tài khoản (1.491 theo máy)
        var daChon = d.TaiKhoanGhi();
        var tich = S.Auth.UsersForPhone().Where(u => u.IsActive).Select(u => new CheckBox
        {
            Content = u.FullName.Length == 0 || u.FullName.Equals(u.Username, StringComparison.OrdinalIgnoreCase) ? u.Username : $"{u.FullName} ({u.Username})",
            Tag = u.Username, IsChecked = daChon.Contains(u.Username, StringComparer.OrdinalIgnoreCase), Margin = new Thickness(0, 0, 18, 0),
        }).ToList();
        var wp = new WrapPanel(); wp.Children.AddRange(tich);
        // 1.496: «Tất cả» = cả tài khoản tạo sau này; bỏ tích thì trở lại lựa chọn từng người
        var tatCa = new CheckBox { Content = "Tất cả tài khoản (kể cả tài khoản tạo sau này)", IsChecked = daChon.Contains(DuPhongService.MoiTk), Margin = new Thickness(0, 0, 0, 4) };
        var dsTk = new ScrollViewer { MaxHeight = 150, Content = wp };
        void HienTk() => dsTk.IsVisible = tatCa.IsChecked != true;
        tatCa.IsCheckedChanged += (_, _) => HienTk(); HienTk();
        var tkBox = new StackPanel { Children = { tatCa, dsTk } };
        var body = new StackPanel
        {
            Children =
            {
                new TextBlock
                {
                    Classes = { "muted" }, FontSize = 12.5, TextWrapping = TextWrapping.Wrap, Margin = new Thickness(0, 0, 0, 12),
                    Text = "Máy chủ chép bản sao dữ liệu lên Supabase, đã mã hóa trước khi gửi. Máy chủ tắt thì máy con tự lấy dữ liệu mới nhất từ đây về xem. Tài khoản được tích ở dưới còn lưu được, đăng nhập ở máy con nào cũng vậy: phần sửa sang máy khác sau ít giây, máy chủ mở lại thì tự lấy về. Tài khoản không tích thì phần sửa chờ trên máy tới khi máy chủ mở lại.",
                },
                new TextBlock { Text = "Địa chỉ dự án (Project URL)", FontWeight = FontWeight.SemiBold }, url,
                new TextBlock { Text = "Khóa công khai (Publishable key)", FontWeight = FontWeight.SemiBold }, khoa,
                new TextBlock { Text = "Tài khoản được lưu khi máy chủ tắt", FontWeight = FontWeight.SemiBold, Margin = new Thickness(0, 12, 0, 4) }, tkBox,
                msg, Ui.Buttons(dong, tat, so, luu),
            },
        };
        var w = Ui.Dialog("Database dự phòng (Supabase)", body, 600);
        dong.Click += (_, _) => w.Close();
        tat.Click += async (_, _) =>
        {
            if (!await Ui.Run(w, d.Tat)) return;
            S.Audit.Log(S.Session.Username, "Database dự phòng", "Tắt chép lên Supabase");
            HienTrangThai(); Nut(true);
        };
        luu.Click += async (_, _) =>
        {
            var (u, k) = (url.Text ?? "", khoa.Text ?? "");
            var moi = tatCa.IsChecked == true;
            var chon = tich.Where(t => moi || t.IsChecked == true).Select(t => (string)t.Tag!).ToList();
            if (moi) chon.Insert(0, DuPhongService.MoiTk);
            if (!await Ui.Run(w, () => { d.Luu(u, k, true); d.DatTaiKhoanGhi(chon); })) return;
            url.Text = d.Url; khoa.Text = ""; khoa.PlaceholderText = "Đã lưu — để trống nếu không đổi";
            S.Audit.Log(S.Session.Username, "Database dự phòng", "Bật chép lên " + d.Url + " · tài khoản được lưu khi máy chủ tắt: " + (moi ? "tất cả" : chon.Count == 0 ? "không" : string.Join(", ", chon)));
            Nut(false); Bao("#5D6B78", "Đang chép bản đầu lên Supabase…");
            try { await Task.Run(() => d.ChayAsync()); } catch { /* câu lỗi ở d.Loi */ }
            HienTrangThai(); Nut(true);
        };
        so.Click += async (_, _) =>
        {
            Nut(false); Bao("#5D6B78", "Đang tải về và so từng bảng…");
            try
            {
                var r = await Task.Run(() => d.SoLaiAsync());
                var them = $" · tải về {r.Bytes / 1048576.0:0.#} MB" + (r.VuaDoi > 0 ? $" · {r.VuaDoi} bảng vừa đổi, chưa tới lượt chép" : "");
                if (r.Dat) Bao("#1E7B4A", $"✓ {r.Khop} bảng giống hệt máy chủ{them}");
                else Bao("#B42318", $"✖ {r.Khop} bảng khớp · {r.Lech.Count} lệch · {r.Thieu} thiếu · {r.Thua} thừa{them}"
                    + (r.Lech.Count > 0 ? "\nLệch: " + string.Join("; ", r.Lech.Take(8)) + (r.Lech.Count > 8 ? "…" : "") : ""));
            }
            catch (Exception ex) { Bao("#B42318", "✖ " + ex.Message); }
            Nut(true);
        };
        HienTrangThai(); Nut(true);
        await Ui.Show(this, w);
        Render();
    }
}
