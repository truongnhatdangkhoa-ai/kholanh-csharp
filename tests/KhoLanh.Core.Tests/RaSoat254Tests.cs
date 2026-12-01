using Dapper;
using KhoLanh.Core.Data;
using KhoLanh.Core.Lan;
using KhoLanh.Core.TroLy;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.254 — rà soát lỗi tích tụ khi dùng lâu: bảng trùng sửa LAN không được dọn, loi.log không giới hạn.</summary>
public class RaSoat254Tests : IDisposable
{
    private readonly string _tmp = Path.Combine(Path.GetTempPath(), "kl-rs-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_tmp, true); } catch { } }

    [Fact]
    public void Don_trung_sua_LAN_cu_giu_muc_con_cho_xu_ly()
    {
        Directory.CreateDirectory(_tmp);
        var db = new Database(Path.Combine(_tmp, "k.db")); db.Initialize();
        var now = new DateTime(2026, 12, 1, 10, 0, 0);
        string At(int days) => now.AddDays(-days).ToString("yyyy-MM-dd HH:mm:ss");
        using var c = db.Open();
        void Add(string status, int days) => c.Execute(
            "INSERT INTO lan_conflicts(at, machine, username, db_key, sheet, status, client_data, note) VALUES(@at,'M','u','d','s',@status,'[big]','')",
            new { at = At(days), status });
        Add("maychu", 40);  // đã xử lý, quá 30 ngày → xóa
        Add("gop", 31);     // tự gộp, hết hạn hoàn tác → xóa
        Add("daxem", 5);    // đã xử lý, còn mới → giữ
        Add("cho", 100);    // còn chờ xử lý → giữ
        Add("cho", 200);    // chờ quá lâu (> 180 ngày) → xóa
        var n = LanService.PruneConflicts(c, now);
        Assert.Equal(3, n);
        var left = c.Query<(string, string)>("SELECT status, at FROM lan_conflicts ORDER BY id").ToList();
        Assert.Equal(new[] { "daxem", "cho" }, left.Select(x => x.Item1));
    }

    [Fact]
    public void Loi_log_xoay_vong_khi_qua_lon()
    {
        var f = Path.Combine(_tmp, "logs", "loi.log");
        TroLyService.AppendErrorLog(_tmp, "a\n");
        File.AppendAllText(f, new string('x', (int)TroLyService.ErrorLogMax + 10));
        TroLyService.AppendErrorLog(_tmp, "moi\n");
        Assert.Equal("moi\n", File.ReadAllText(f));
        Assert.True(File.Exists(f + ".cu"));
        Assert.True(new FileInfo(f + ".cu").Length > TroLyService.ErrorLogMax);
    }
}
