using System.Text.Json.Nodes;
using Dapper;
using KhoLanh.Core.Models;
using KhoLanh.Core.Services;

namespace KhoLanh.Core.Lan;

/// <summary>1.436: lệnh «goc» — gửi / lấy file Excel gốc của các lần nạp (<see cref="NapGoc.NapGocService"/>), không đi theo đồng bộ bảng.</summary>
public sealed partial class LanService
{
    /// <summary>Máy chủ: xử lý lệnh «goc» của máy con (AppServices gắn <see cref="NapGoc.NapGocService.Handle"/>).</summary>
    public Func<JsonObject, User, JsonObject>? GocHandler { get; set; }

    /// <summary>Máy này giữ dữ liệu chung (máy đơn / đang làm máy chủ) → lưu file gốc thẳng vào kho trên máy.</summary>
    public bool GocLocal => !Enabled || Serving;

    /// <summary>Máy con gọi máy chủ: <paramref name="body"/> = {a, …}. Không nối được → <see cref="LanUnreachableException"/>.</summary>
    public JsonObject CallGoc(JsonObject body, TimeSpan timeout)
    {
        if (GocLocal) throw new LanUnreachableException("Máy này đang giữ dữ liệu chung.");
        if (!Online && _server is null) throw new LanUnreachableException("Chưa nối máy chủ.");
        var req = Req("goc");
        foreach (var (k, v) in body) req[k] = v?.DeepClone();
        return CallServer(req, timeout);
    }

    private JsonObject HandleGoc(JsonObject req, string username)
    {
        if (GocHandler is not { } h) return Err("Máy chủ chưa hỗ trợ lưu file gốc — cập nhật app trên máy chủ.");
        User? u;
        using (var c = _db.Open()) u = c.QuerySingleOrDefault<User>("SELECT * FROM users WHERE username=@username", new { username });
        if (u is null || !u.IsActive) return Err($"Tài khoản \"{username}\" không có (hoặc đã khóa) trên máy chủ.");
        try { return h(req, u); }
        catch (BusinessException e) { return Err(e.Message); }
        catch (FormatException) { return Err("Dữ liệu file gốc gửi lên bị hỏng."); }
    }
}
