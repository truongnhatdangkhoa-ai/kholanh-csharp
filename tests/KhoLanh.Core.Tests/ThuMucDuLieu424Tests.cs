using KhoLanh.Core.Data;
using KhoLanh.Core.TonKho;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.424: gom file phụ ở gốc thư mục dữ liệu vào thư mục theo loại — không mất, không ghi đè, đọc được đường cũ.</summary>
public class ThuMucDuLieu424Tests
{
    private static string NewDir()
    {
        var d = Path.Combine(Path.GetTempPath(), "kl424-" + Guid.NewGuid().ToString("N")[..8]);
        Directory.CreateDirectory(d); return d;
    }
    private static void W(string path, string text) { Directory.CreateDirectory(Path.GetDirectoryName(path)!); File.WriteAllText(path, text); }

    [Fact]
    public void ChuyenFileCu_GomDungLoai_GiuNoiDung()
    {
        var d = NewDir();
        W(Path.Combine(d, "khodata.db"), "DB");
        W(Path.Combine(d, "khodata.db.cai-dat.json"), "{}");
        W(Path.Combine(d, "hieu-nang.db"), "HN"); W(Path.Combine(d, "hieu-nang.db-wal"), "WAL");
        W(Path.Combine(d, "tro-ly-state.json"), "TL");
        W(Path.Combine(d, "email-lich-xuat-dem.json"), "EM");
        W(Path.Combine(d, "truoc-chuan-hoa_20261205-073505.db"), "TCH");
        W(Path.Combine(d, "SaoLuu", "tu-dong_2026-12-14.db"), "B1");
        W(Path.Combine(d, "dcx-backup", "kho1_2026-12-14_a.xlsx"), "X");
        W(Path.Combine(d, "in-chung-tu", "chung-tu-P1-101010.html"), "CT");
        W(Path.Combine(d, "in", "in-261214-101010.html"), "IN");
        W(Path.Combine(d, "nap", "ton-kho-gui", "n20261201085826o42", "before.json"), "{}");
        W(Path.Combine(d, "BAO-CAO.md"), "user");

        var n = ThuMucDuLieu.ChuyenFileCu(d);

        Assert.True(n >= 9);
        // gốc chỉ còn database + file dự phòng cài đặt + file lạ của người dùng (không đụng)
        Assert.Equal(new[] { "BAO-CAO.md", "khodata.db", "khodata.db.cai-dat.json" }, Directory.GetFiles(d).Select(Path.GetFileName).OrderBy(x => x, StringComparer.Ordinal));
        Assert.Equal("HN", File.ReadAllText(Path.Combine(d, "he-thong", "hieu-nang.db")));
        Assert.Equal("WAL", File.ReadAllText(Path.Combine(d, "he-thong", "hieu-nang.db-wal")));
        Assert.Equal("TL", File.ReadAllText(Path.Combine(d, "he-thong", "tro-ly-state.json")));
        Assert.Equal("EM", File.ReadAllText(Path.Combine(d, "he-thong", "email-lich-xuat-dem.json")));
        Assert.Equal("TCH", File.ReadAllText(Path.Combine(d, "sao-luu", "truoc-chuan-hoa_20261205-073505.db")));
        Assert.Equal("B1", File.ReadAllText(Path.Combine(d, "sao-luu", "tu-dong_2026-12-14.db")));
        Assert.Equal("X", File.ReadAllText(Path.Combine(d, "sao-luu", "doi-chieu", "kho1_2026-12-14_a.xlsx")));
        Assert.Equal("CT", File.ReadAllText(Path.Combine(d, "in", "chung-tu", "chung-tu-P1-101010.html")));
        Assert.Equal("IN", File.ReadAllText(Path.Combine(d, "in", "bang", "in-261214-101010.html")));
        Assert.True(File.Exists(Path.Combine(d, "nap", "ton-kho-gui", "2026-12-01_08-58-26_o42", "before.json")));
        Assert.False(Directory.Exists(Path.Combine(d, "SaoLuu")));
        Assert.False(Directory.Exists(Path.Combine(d, "dcx-backup")));
        Assert.False(Directory.Exists(Path.Combine(d, "in-chung-tu")));
        Assert.Contains("sắp xếp thư mục dữ liệu", File.ReadAllText(Path.Combine(d, "logs", ThuMucDuLieu.NhatKy)));

        // chạy lại: không còn gì để chuyển, không ghi nhật ký thêm
        Assert.Equal(0, ThuMucDuLieu.ChuyenFileCu(d));
    }

    [Fact]
    public void ChuyenFileCu_TrungTen_KhongGhiDe()
    {
        var d = NewDir();
        W(Path.Combine(d, "tro-ly-state.json"), "CU");
        W(Path.Combine(d, "he-thong", "tro-ly-state.json"), "MOI");
        W(Path.Combine(d, "SaoLuu", "tu-dong_2026-12-14.db"), "B-CU");
        W(Path.Combine(d, "SaoLuu", "tu-dong_2026-12-13.db"), "B13");
        W(Path.Combine(d, "sao-luu", "tu-dong_2026-12-14.db"), "B-MOI");

        ThuMucDuLieu.ChuyenFileCu(d);

        Assert.Equal("MOI", File.ReadAllText(Path.Combine(d, "he-thong", "tro-ly-state.json")));
        var cu = Directory.GetFiles(Path.Combine(d, "he-thong"), "tro-ly-state.cu-*.json").Single();
        Assert.Equal("CU", File.ReadAllText(cu));
        Assert.Equal("B-MOI", File.ReadAllText(Path.Combine(d, "sao-luu", "tu-dong_2026-12-14.db")));
        Assert.Equal("B13", File.ReadAllText(Path.Combine(d, "sao-luu", "tu-dong_2026-12-13.db")));
        Assert.Equal("B-CU", File.ReadAllText(Directory.GetFiles(Path.Combine(d, "sao-luu"), "tu-dong_2026-12-14.cu-*.db").Single()));
        Assert.False(Directory.Exists(Path.Combine(d, "SaoLuu")));
        Assert.False(File.Exists(Path.Combine(d, "tro-ly-state.json")));
    }

    [Fact]
    public void NapFolderName_DocDuoc_MotMot()
    {
        Assert.Equal("2026-12-01_08-58-26_o42", ThuMucDuLieu.NapFolderName("n20261201085826o42"));
        Assert.Equal("2026-12-08_07-50-59_rqf", ThuMucDuLieu.NapFolderName("n20261208075059rqf"));
        Assert.Null(ThuMucDuLieu.NapFolderName("abc"));
        Assert.Null(ThuMucDuLieu.NapFolderName("2026-12-01_08-58-26_o42"));   // tên mới không đổi lần 2
    }

    [Fact]
    public void NapUndo_ThuMucMoi_VaDocDuocTenCu()
    {
        var d = NewDir();
        var store = new NapUndoStore(Path.Combine(d, "nap"));
        store.Save("ton-kho-gui", "n20261214101112abc", new Dictionary<string, string> { ["S"] = "[1]" }, new byte[] { 1 }, "Ton gui.xlsx");
        Assert.True(File.Exists(Path.Combine(d, "nap", "ton-kho-gui", "2026-12-14_10-11-12_abc", "before.json")));
        Assert.True(store.Has("ton-kho-gui", "n20261214101112abc"));
        Assert.Single(store.Before("ton-kho-gui", "n20261214101112abc"));

        // bản cũ chưa đổi tên (vd thư mục đang mở) vẫn hoàn tác được
        W(Path.Combine(d, "nap", "ton-kho-gui", "n20261201085826o42", "before.json"), "{\"S\":[]}");
        Assert.True(store.Has("ton-kho-gui", "n20261201085826o42"));
        Assert.Single(store.Before("ton-kho-gui", "n20261201085826o42"));
    }

    [Fact]
    public void AppServices_MoDuLieuCu_TuSapXep_SaoLuuVanLietKe()
    {
        var d = NewDir();
        var db = Path.Combine(d, "khodata.db");
        _ = new AppServices(db);
        // giả lập thư mục kiểu cũ
        var old = Path.Combine(d, "SaoLuu"); Directory.CreateDirectory(old);
        File.Copy(db, Path.Combine(old, "tu-dong_2026-12-01.db"));
        W(Path.Combine(d, "tro-ly-state.json"), "{}");
        var s = new AppServices(db);
        Assert.True(File.Exists(Path.Combine(d, "sao-luu", "tu-dong_2026-12-01.db")));
        Assert.True(File.Exists(Path.Combine(d, "he-thong", "tro-ly-state.json")));
        Assert.Contains(s.Backup.ListAutoBackups(), f => f.Name == "tu-dong_2026-12-01.db");
        Assert.Equal(Path.Combine(d, "sao-luu"), s.Backup.AutoBackupFolder);
        Assert.True(File.Exists(db));
    }
}
