using Dapper;
using KhoLanh.Core.Data;
using KhoLanh.Core.Services;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.197 — nhật ký thao tác chỉ ghi việc liên quan số liệu; việc hệ thống tự làm / đăng nhập không ghi.</summary>
public class NhatKy197Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "kl-nk-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_tmp, true); } catch { } }

    private (AuditService A, Database Db) Make()
    {
        Directory.CreateDirectory(_tmp);
        var db = new Database(Path.Combine(_tmp, "k.db")); db.Initialize();
        return (new AuditService(db), db);
    }

    [Fact]
    public void Chi_ghi_thao_tac_lien_quan_so_lieu()
    {
        var (a, _) = Make();
        foreach (var x in new[] { "Đồng bộ điện thoại: Đẩy lên", "Lên làm máy chủ", "Tự nhận vai LAN", "Đồng bộ sổ chờ", "Đăng nhập", "Đăng xuất", "Sao lưu", "Hẹn giờ tắt máy" })
            a.Log("khoa", x, "chi tiết");
        a.Log("khoa", "Tồn kho An An: Nạp file", "3916 dòng");
        a.Log("khoa", "Đồng bộ điện thoại: Nhận phiếu", "M02 1 phiếu");
        a.Log("khoa", "Đăng nhập sai", "khoa");
        var acts = a.Recent().Select(e => e.Action).ToList();
        Assert.Equal(3, acts.Count);
        Assert.Contains("Tồn kho An An: Nạp file", acts);
        Assert.Contains("Đồng bộ điện thoại: Nhận phiếu", acts);
        Assert.Contains("Đăng nhập sai", acts);
    }

    [Fact]
    public void Don_nhat_ky_cu_chi_xoa_dong_khong_con_ghi()
    {
        var (a, db) = Make();
        using (var c = db.Open())
        {
            foreach (var x in new[] { "Đồng bộ điện thoại: Đẩy lên", "Lên làm máy chủ", "Đăng nhập", "Lịch xuất" })
                c.Execute("INSERT INTO audit_log(at, username, action, detail) VALUES ('2026-11-29 07:00:00', 'khoa', @a, '')", new { a = x });
        }
        Assert.Equal(3, a.PurgeNoise());
        Assert.Equal(new[] { "Lịch xuất" }, a.Recent().Select(e => e.Action).ToArray());
    }
}
