using System.Text.Json.Nodes;

namespace KhoLanh.Core.TonKho;

/// <summary>1.419: một nhóm phân loại do người dùng tự thêm (tab «Điều kiện lọc»). Không có điều kiện mặc định — dòng vào nhóm chỉ nhờ quy tắc «Đưa vào» / mã chuyển nhóm.</summary>
public sealed record NhomMoi(string Id, string Ten);

/// <summary>
/// 1.419: NHÓM PHÂN LOẠI TỰ THÊM cho Tồn kho An An / Tồn kho gửi. Lưu chung ô JSON của sheet <see cref="QuyTacPhanBo.Sheet"/>
/// (<c>{ rules: [...], groups: [{ id, ten }] }</c>) trong database của từng module → đồng bộ mọi máy, không cần phát hành lại.
/// Danh sách đang dùng giữ ở đây (mỗi app chỉ mở 1 database An An + 1 database Gửi) để các chỗ liệt kê nhóm
/// (<see cref="AnAnData.FilterModules"/>, <see cref="TonKhoGui.GuiData.Groups"/>, <see cref="KiemKe.PhanLoaiM1.Order"/>…) tự có nhóm mới.
/// </summary>
public static class NhomTuThem
{
    private static volatile NhomMoi[] _anan = Array.Empty<NhomMoi>(), _gui = Array.Empty<NhomMoi>();
    public static NhomMoi[] AnAn => _anan;
    public static NhomMoi[] Gui => _gui;

    /// <summary>Đặt danh sách nhóm An An (giữ mảng cũ nếu không đổi — để bộ nhớ đệm danh sách nhóm không phải dựng lại).</summary>
    public static void SetAnAn(IEnumerable<NhomMoi> l) { var a = l.ToArray(); if (!a.SequenceEqual(_anan)) _anan = a; }
    public static void SetGui(IEnumerable<NhomMoi> l) { var a = l.ToArray(); if (!a.SequenceEqual(_gui)) _gui = a; }

    public static string NewId() => "nm_" + DateTimeOffset.UtcNow.ToUnixTimeMilliseconds().ToString("x") + Guid.NewGuid().ToString("N")[..4];
    public static bool IsCustomId(string id) => id.StartsWith("nm_", StringComparison.Ordinal);

    public static List<NhomMoi> Parse(JsonNode? payload)
    {
        var list = new List<NhomMoi>();
        if ((payload as JsonObject)?["groups"] is not JsonArray arr) return list;
        foreach (var o in arr.OfType<JsonObject>())
        {
            var id = o["id"]?.ToString() ?? ""; var ten = (o["ten"]?.ToString() ?? "").Trim();
            if (!IsCustomId(id) || ten.Length == 0 || list.Any(x => x.Id == id)) continue;
            list.Add(new NhomMoi(id, ten));
        }
        return list;
    }

    public static JsonArray ToJson(IEnumerable<NhomMoi> l) => new(l.Select(g => (JsonNode)new JsonObject { ["id"] = g.Id, ["ten"] = g.Ten }).ToArray());

    /// <summary>Đọc nhóm tự thêm từ sheet QuyTacPhanBo của 1 database.</summary>
    public static List<NhomMoi> FromSheet(JsonArray? rows)
    {
        if (rows is null || rows.Count == 0 || rows[0] is not JsonObject ro) return new();
        try { return Parse(JsonNode.Parse((ro["data"]?.ToString() ?? "").Replace("__JSON__", ""))); } catch { return new(); }
    }

    private static string K(string s) => System.Text.RegularExpressions.Regex.Replace(KiemKe.PhanLoaiM1.Fuzzy(s), @"\s+", " ").Trim();

    /// <summary>Kiểm tên nhóm: không trống, không trùng tên nhóm khác (kể cả nhóm có sẵn). null = hợp lệ.</summary>
    public static string? ValidateTen(string ten, IEnumerable<string> otherLabels)
    {
        ten = (ten ?? "").Trim();
        if (ten.Length == 0) return "Nhập tên nhóm.";
        if (ten.Length > 31) return "Tên nhóm tối đa 31 ký tự (tên sheet Excel).";
        if (ten.IndexOfAny(new[] { ':', '\\', '/', '?', '*', '[', ']' }) >= 0) return "Tên nhóm không dùng các ký tự : \\ / ? * [ ] (tên sheet Excel).";
        if (otherLabels.Any(l => K(l) == K(ten))) return $"Đã có nhóm tên «{ten}».";
        return null;
    }
}
