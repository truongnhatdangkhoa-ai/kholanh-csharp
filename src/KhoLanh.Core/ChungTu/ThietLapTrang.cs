using System.Globalization;
using System.Text.Json.Nodes;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.ChungTu;

/// <summary>
/// 1.540: «Thiết lập trang» khi in chứng từ (người dùng chọn đề xuất 02/01/2027). Mặc định = tự thu gọn như 1.447;
/// chỉnh tay = mọi phiếu in đúng một mức lề / tỷ lệ người dùng đặt (máy in lệch khổ thì chỉnh ngay, không chờ sửa app).
/// Lưu THEO MÁY (máy in khác nhau), settings <see cref="Key"/>.
/// </summary>
public sealed record ThietLapTrang(bool Tay, double LeTren, double LeTrai, int TyLe, bool GonKy, bool GonO)
{
    public const string Key = "ct_thiet_lap_trang";
    public const double LeMin = 3, LeMax = 25;
    public const int TyLeMin = 80, TyLeMax = 110;

    /// <summary>Mẫu chuẩn 1.447: lề 12 mm, 100%, không thu chỗ ký / đệm ô, tự thu gọn.</summary>
    public static readonly ThietLapTrang MacDinh = new(false, 12, 12, 100, false, false);

    /// <summary>Giới hạn giá trị về khoảng cho phép (ô nhập / file cài đặt cũ).</summary>
    public ThietLapTrang Chuan() => this with
    {
        LeTren = Math.Round(Math.Clamp(double.IsFinite(LeTren) ? LeTren : 12, LeMin, LeMax), 1),
        LeTrai = Math.Round(Math.Clamp(double.IsFinite(LeTrai) ? LeTrai : 12, LeMin, LeMax), 1),
        TyLe = Math.Clamp(TyLe, TyLeMin, TyLeMax),
    };

    public double K => TyLe / 100.0;

    public string ToJson() => new JsonObject
    {
        ["tay"] = Tay, ["leTren"] = LeTren, ["leTrai"] = LeTrai, ["tyLe"] = TyLe, ["gonKy"] = GonKy, ["gonO"] = GonO,
    }.ToJsonString();

    public static ThietLapTrang Parse(string? json)
    {
        if (string.IsNullOrWhiteSpace(json)) return MacDinh;
        try
        {
            if (JsonNode.Parse(json) is not JsonObject o) return MacDinh;
            bool B(string k, bool d) => o[k] is JsonValue v && v.TryGetValue<bool>(out var b) ? b : d;
            double D(string k, double d) => o[k] is JsonValue v && v.TryGetValue<double>(out var x) ? x : d;
            return new ThietLapTrang(B("tay", false), D("leTren", 12), D("leTrai", 12), (int)Math.Round(D("tyLe", 100)), B("gonKy", false), B("gonO", false)).Chuan();
        }
        catch { return MacDinh; }
    }

    public static ThietLapTrang Load(SettingsService s) => Parse(s.Get(Key, ""));
    public static void Save(SettingsService s, ThietLapTrang t) => s.Set(Key, t.Chuan().ToJson());

    /// <summary>Đối tượng JS cho trang in (null khi tự thu gọn). Số viết kiểu máy (dấu chấm).</summary>
    public string JsTay()
    {
        if (!Tay) return "null";
        string N(double v) => v.ToString("0.###", CultureInfo.InvariantCulture);
        return "{pt:" + N(LeTren) + ",pl:" + N(LeTrai) + (GonKy ? ",sign:1" : "") + (GonO ? ",cell:1" : "") + (TyLe != 100 ? ",k:" + N(K) : "") + "}";
    }

    /// <summary>Dòng tóm tắt (hộp thoại, thanh trang in).</summary>
    public string MoTa => Tay
        ? $"Chỉnh tay: lề trên / dưới {LeTren:0.#} mm · trái / phải {LeTrai:0.#} mm · tỷ lệ {TyLe}%" + (GonKy ? " · thu gọn chỗ ký" : "") + (GonO ? " · thu gọn đệm ô" : "")
        : "Tự thu gọn: phiếu chỉ tràn ít sang tờ sau được co lại (tối thiểu 88%)";
}
