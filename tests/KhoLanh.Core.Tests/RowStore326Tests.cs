using System.Diagnostics;
using System.Text.Json.Nodes;
using Dapper;
using KhoLanh.Core.Data;
using KhoLanh.Core.Services;
using KhoLanh.Core.Modules;
using Microsoft.Data.Sqlite;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.326: bảng module lưu từng dòng (sheet_row) — giữ nguyên hành vi đọc / ghi / lịch sử, chuyển dữ liệu cũ an toàn.</summary>
public class RowStore326Tests : IDisposable
{
    private readonly string _dir = Path.Combine(Path.GetTempPath(), "klcs-rs-" + Guid.NewGuid().ToString("N"));
    private string DbPath => Path.Combine(_dir, "kho.db");
    public void Dispose() { SqliteConnection.ClearAllPools(); try { Directory.Delete(_dir, true); } catch { } }

    private (Database db, ModuleStore st) Open()
    {
        var db = new Database(DbPath); db.Initialize();
        return (db, new ModuleStore(db, new Session()));
    }
    private static JsonArray Rows(IEnumerable<string> names) => new(names.Select(n => (JsonNode)new JsonObject { ["ma"] = n, ["sl"] = n.Length }).ToArray());
    private static string Names(string json) => string.Join(",", JsonNode.Parse(json)!.AsArray().Select(r => r!["ma"]!.ToString()));
    private static void Put(ModuleStore st, params string[] names) => st.WriteSheets("d", new Dictionary<string, JsonArray?> { ["s"] = Rows(names) });

    [Fact]
    public void Doc_ghi_giong_kieu_cu_va_chi_dong_doi_bi_ghi()
    {
        var (db, st) = Open();
        Put(st, Enumerable.Range(0, 1000).Select(i => "m" + i).ToArray());
        using var c = db.Open();
        var before = c.Query<(string rid, long ver, string data)>("SELECT rid, ver, data FROM sheet_row WHERE db_key='d' AND sheet='s'").ToDictionary(x => x.data.Split('"')[3], x => x);
        Assert.Equal(1000, before.Count);

        var names = Enumerable.Range(0, 1000).Select(i => "m" + i).ToList();
        names[10] = "SUA"; names.RemoveAt(500); names.Add("MOI");
        Put(st, names.ToArray());
        var (json, ver) = st.ReadVersioned("d", "s");
        Assert.Equal(string.Join(",", names), Names(json));

        var after = c.Query<(string rid, long ver, string data)>("SELECT rid, ver, data FROM sheet_row WHERE db_key='d' AND sheet='s'").ToList();
        Assert.Equal(1000, after.Count);
        var changed = after.Where(a => a.ver == ver).Select(a => a.data.Split('"')[3]).OrderBy(x => x).ToList();
        Assert.Equal(new[] { "MOI", "SUA" }, changed);                      // chỉ 2 dòng bị ghi, 998 dòng giữ nguyên số phiên bản
        Assert.Equal(before["m11"].rid, after.Single(a => a.data.Contains("\"m11\"")).rid);   // dòng không đổi giữ mã dòng
        Assert.Equal(before["m10"].rid, after.Single(a => a.data.Contains("\"SUA\"")).rid);    // dòng sửa tại chỗ giữ mã dòng
    }

    [Fact]
    public void Lich_su_dung_lai_dung_tung_ban_ke_ca_chen_xoa_sap_xep()
    {
        var (_, st) = Open();
        Put(st, "a", "b", "c", "d");
        var v1 = st.ReadVersioned("d", "s").Version; var j1 = st.ReadSheetJson("d", "s");
        Put(st, "a", "X", "b", "c", "d");                    // chèn giữa
        var v2 = st.ReadVersioned("d", "s").Version; var j2 = st.ReadSheetJson("d", "s");
        Put(st, "d", "c", "X", "a");                         // xóa + đảo thứ tự
        var v3 = st.ReadVersioned("d", "s").Version; var j3 = st.ReadSheetJson("d", "s");
        Put(st, "d", "Q");
        var v4 = st.ReadVersioned("d", "s").Version;

        Assert.Equal(j3, st.DataAtOrBefore("d", "s", v3));
        Assert.Equal(j3, st.DataAtOrBefore("d", "s", v4 - 1));
        Assert.Equal(j2, st.DataAtOrBefore("d", "s", v2));
        Assert.Equal(j1, st.DataAtOrBefore("d", "s", v1));
        var h = st.History("d", "s");
        Assert.Equal(new[] { v4, v3, v2, v1 }, h.Select(x => x.Version).ToArray());
        Assert.Equal("d,Q", Names(h[0].Data!)); Assert.Equal("d,c,X,a", Names(h[1].Data!)); Assert.Equal("a,X,b,c,d", Names(h[2].Data!)); Assert.Equal("a,b,c,d", Names(h[3].Data!));
        // xóa bảng rồi tạo lại: bản trước khi xóa vẫn dựng được
        st.WriteSheets("d", new Dictionary<string, JsonArray?> { ["s"] = null });
        Assert.Equal("d,Q", Names(st.DataAtOrBefore("d", "s", st.CurrentSeq())!));   // như kiểu cũ: bản gần nhất trước khi xóa
        Put(st, "z");
        Assert.Equal("z", Names(st.ReadSheetJson("d", "s")));
    }

    [Fact]
    public void Mo_CSDL_cu_kieu_JSON_tu_sao_luu_va_chuyen_co_doi_chieu()
    {
        var (db, st) = Open();
        using (var c = db.Open())
        {
            c.Execute("INSERT INTO module_sheets(db_key, sheet, data, row_count, version, storage) VALUES('d','cu', @j, 3, 5, 0)", new { j = Rows(new[] { "a", "b", "c" }).ToJsonString() });
            c.Execute("INSERT INTO module_sheets(db_key, sheet, data, row_count, version, storage) VALUES('d','la', '[1,2]', 2, 6, 0)");   // không phải mảng object → giữ kiểu cũ
        }
        var db2 = new Database(DbPath); db2.Initialize();
        using var c2 = db2.Open();
        Assert.Equal(1L, c2.ExecuteScalar<long>("SELECT storage FROM module_sheets WHERE sheet='cu'"));
        Assert.Equal(0L, c2.ExecuteScalar<long>("SELECT storage FROM module_sheets WHERE sheet='la'"));
        var st2 = new ModuleStore(db2, new Session());
        Assert.Equal("a,b,c", Names(st2.ReadSheetJson("d", "cu")));
        Assert.Equal("[1,2]", st2.ReadSheetJson("d", "la"));
        Assert.Equal(5L, st2.ReadVersioned("d", "cu").Version);                      // giữ nguyên số phiên bản (LAN)
        Assert.Contains("a", c2.ExecuteScalar<string>("SELECT data FROM module_sheets_cu WHERE sheet='cu'"));
        Assert.NotEmpty(Directory.GetFiles(Path.Combine(_dir, "sao-luu"), "truoc-chuan-hoa_*.db"));           // đã tự sao lưu trước khi chuyển (1.424: vào sao-luu/)
        // chạy lại không đổi gì; ghi tiếp trên bảng đã chuyển
        Assert.Equal(0, RowStore.Migrate(c2).Converted);
        st2.WriteSheets("d", new Dictionary<string, JsonArray?> { ["cu"] = Rows(new[] { "a", "c" }) });
        Assert.Equal("a,c", Names(st2.ReadSheetJson("d", "cu")));
        Assert.Equal("a,b,c", Names(st2.History("d", "cu").Last().Data!));
    }

    [Fact]
    public void Bang_chua_chuyen_duoc_ghi_xong_tu_chuyen_va_quay_lui_ve_JSON()
    {
        var (db, st) = Open();
        using var c = db.Open();
        c.Execute("INSERT INTO module_sheets(db_key, sheet, data, row_count, version, storage) VALUES('d','s', @j, 2, 3, 0)", new { j = Rows(new[] { "a", "b" }).ToJsonString() });
        Put(st, "a", "b", "c");                                                       // ghi lên bảng kiểu cũ → tự chuyển
        Assert.Equal(1L, c.ExecuteScalar<long>("SELECT storage FROM module_sheets WHERE sheet='s'"));
        Assert.Equal("a,b", Names(st.History("d", "s").Last().Data!));
        Assert.Equal(1, RowStore.RollbackToJson(c));
        Assert.Equal(0L, c.ExecuteScalar<long>("SELECT storage FROM module_sheets WHERE sheet='s'"));
        Assert.Equal("a,b,c", Names(st.ReadSheetJson("d", "s")));
    }

    /// <summary>1.510: bảng không chuyển được sang kiểu dòng từng làm mỗi lần mở app chép thêm một bản database.</summary>
    [Fact]
    public void Bang_khong_chuyen_duoc_chi_sao_luu_mot_lan_510()
    {
        var (db, _) = Open();
        using (var c = db.Open()) c.Execute("INSERT INTO module_sheets(db_key, sheet, data, row_count, version, storage) VALUES('d','la', '[1,2]', 2, 3, 0)");
        int So() => Directory.Exists(Path.Combine(_dir, "sao-luu")) ? Directory.GetFiles(Path.Combine(_dir, "sao-luu"), "truoc-chuan-hoa_*.db").Length : 0;
        Open(); Assert.Equal(1, So());
        Thread.Sleep(1100);   // tên bản sao lưu theo giây
        Open(); Assert.Equal(1, So());
        using (var c = db.Open()) c.Execute("INSERT INTO module_sheets(db_key, sheet, data, row_count, version, storage) VALUES('d','moi', @j, 1, 4, 0)", new { j = Rows(new[] { "a" }).ToJsonString() });
        Open(); Assert.Equal(2, So());   // có bảng mới cần chuyển thì vẫn sao lưu trước
    }

    [Fact]
    public void Sua_1_dong_trong_bang_lon_nhanh()
    {
        var (_, st) = Open();
        var names = Enumerable.Range(0, 20000).Select(i => "m" + i).ToArray();
        Put(st, names);
        names[7] = "SUA";
        var sw = Stopwatch.StartNew();
        Put(st, names);
        var ms = sw.ElapsedMilliseconds;
        Assert.Equal("SUA", Names(st.ReadSheetJson("d", "s")).Split(',')[7]);
        Assert.True(ms < 3000, $"ghi 1 dòng trong 20.000 dòng mất {ms} ms");
        Console.WriteLine($"[ROWSTORE] sửa 1 dòng / 20.000 dòng: {ms} ms");
    }
}
