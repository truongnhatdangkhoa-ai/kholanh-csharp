using Avalonia;
using Avalonia.Controls;
using Avalonia.Media;
using KhoLanh.Core.PhieuKho;

namespace KhoLanh.App.Controls;

/// <summary>
/// 1.513: menu sổ «Loại phiếu: … ▾» ở đầu thanh công cụ của Phiếu xuất kho — chung một danh sách cho cả tab Phiếu xuất khẩu và Phiếu xuất nội địa
/// (thay 4 nút loại cũ của tab nội địa). Loại nội địa lấy từ <see cref="CargoCore.Profiles"/>, thêm loại mới ở đó thì menu tự có.
/// </summary>
public sealed class LoaiPhieuMenu : Button
{
    protected override Type StyleKeyOverride => typeof(Button);
    /// <summary>Khóa của phiếu xuất khẩu; các loại khác dùng khóa của <see cref="CargoProfile"/>.</summary>
    public const string XuatKhau = "xk";

    private readonly Func<string, Task> _chon;
    private string _dang = "";

    public LoaiPhieuMenu(string dang, Func<string, Task> chon)
    {
        _chon = chon;
        Padding = new Thickness(10, 4); FontSize = 12.5; FontWeight = FontWeight.SemiBold;
        ToolTip.SetTip(this, "Chọn loại phiếu xuất kho cần xem / lập");
        Dang = dang;
        Click += (_, _) => Mo();
    }

    /// <summary>Loại đang xem (chỉ đổi chữ trên nút và dấu ✓, không gọi lại hàm chọn).</summary>
    public string Dang { get => _dang; set { _dang = value; Content = "Loại phiếu: " + Ten(value) + " ▾"; } }

    public static IEnumerable<string> CacLoai => CargoCore.Profiles.Select(p => p.Key).Prepend(XuatKhau);

    public static string Ten(string key) => key switch
    {
        XuatKhau => "Xuất khẩu (theo LSX)",
        "cargo" => "Nội địa · Thuận Phước",
        "cargogc" => "Nội địa · Gia công",
        "cargogk" => "Nội địa · Gửi kho",
        "cargotp" => "Nội địa · Thành phẩm",
        _ => CargoCore.Profiles.FirstOrDefault(p => p.Key == key)?.Ten ?? key,
    };

    /// <summary>Menu dựng mỗi lần bấm (dấu ✓ theo loại đang xem).</summary>
    internal MenuFlyout Mo()
    {
        var fl = new MenuFlyout { Placement = PlacementMode.BottomEdgeAlignedLeft };
        foreach (var k in CacLoai)
        {
            var dang = k == _dang;
            var mi = new MenuItem { Header = (dang ? "✓ " : "") + Ten(k), FontSize = 13, FontWeight = dang ? FontWeight.SemiBold : FontWeight.Normal, Tag = k };
            mi.Click += async (_, _) => { if (k != _dang) await _chon(k); };
            fl.Items.Add(mi);
            if (k == XuatKhau) fl.Items.Add(new Separator());
        }
        fl.ShowAt(this);
        return fl;
    }
}
