using System.Text.Json.Nodes;
using Dapper;
using KhoLanh.Core.Data;
using KhoLanh.Core.Lan;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.511: dọn bản dữ liệu cũ giữ lại từ lần đổi kiểu lưu (1.326) và báo máy còn chạy bản cũ.</summary>
public class DonDep511Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-dd-" + Guid.NewGuid().ToString("N"));
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }
    private Database Mo() { var d = new Database(Path.Combine(_dir, "kho.db")); d.Initialize(); return d; }

    [Fact]
    public void Ban_cu_qua_30_ngay_thi_don_va_file_nho_lai()
    {
        var db = Mo(); var to = new string('x', 1_000_000);
        using (var c = db.Open())
        {
            c.Execute("INSERT INTO module_sheets(db_key, sheet, data, row_count, version, storage) VALUES('d','s', @j, 1, 3, 0)", new { j = new JsonArray(new JsonObject { ["ma"] = "a" }).ToJsonString() });
        }
        db.Initialize();   // chuyển kiểu lưu → giữ bản cũ
        using (var c = db.Open()) for (var i = 0; i < 40; i++) c.Execute("INSERT INTO module_sheets_cu(db_key, sheet, data) VALUES('d', @s, @to)", new { s = "b" + i, to });
        var sl = Path.Combine(_dir, "sao-luu");
        foreach (var f in new[] { "truoc-chuan-hoa_20260101-000000.db", "truoc-chuan-hoa_20260102-000000.db", "tu-dong_20260101.db" }) File.WriteAllText(Path.Combine(sl, f), "x");
        long Cu() { using var c = db.Open(); return c.ExecuteScalar<long>("SELECT COUNT(*) FROM module_sheets_cu"); }

        db.DonDep(DateTime.Now.AddDays(29));
        Assert.Equal(41, Cu());                                        // chưa đủ 30 ngày
        var truoc = new FileInfo(db.FilePath).Length;
        db.DonDep(DateTime.Now.AddDays(31));
        Assert.Equal(0, Cu());
        Assert.True(new FileInfo(db.FilePath).Length < truoc / 4, $"{truoc} → {new FileInfo(db.FilePath).Length}");
        using (var c = db.Open())
        {
            Assert.Equal("""{"ma":"a"}""", c.ExecuteScalar<string>("SELECT data FROM sheet_row WHERE sheet='s'"));   // dữ liệu đang dùng còn nguyên
            Assert.Equal(8L, c.ExecuteScalar<long>("PRAGMA user_version")); Assert.Equal("wal", c.ExecuteScalar<string>("PRAGMA journal_mode"));
        }
        // bản chép cả database: giữ bản mới nhất, không đụng bản sao lưu khác
        Assert.Single(Directory.GetFiles(sl, "truoc-chuan-hoa_*.db")); Assert.False(File.Exists(Path.Combine(sl, "truoc-chuan-hoa_20260102-000000.db")));
        Assert.True(File.Exists(Path.Combine(sl, "tu-dong_20260101.db")));
    }

    [Theory]
    [InlineData("1.510.0", "1.511.0", true)]
    [InlineData("1.99.0", "1.511.0", true)]
    [InlineData("1.511.0", "1.511.0", false)]
    [InlineData("1.512.0", "1.511.0", false)]
    [InlineData("", "1.511.0", true)]
    [InlineData("1.511.0", "", false)]
    public void So_ban_app(string a, string b, bool cu) => Assert.Equal(cu, LanService.CuHon(a, b));
}
