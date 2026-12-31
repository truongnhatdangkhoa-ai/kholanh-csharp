using KhoLanh.Core.Models;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.523: Tắt / View / Full chỉ là cách hiện — đọc bảng quyền đang có rồi lưu lại thì quyền không đổi.</summary>
public class MucQuyen523Tests
{
    private static User U(string role, Dictionary<string, string> d) => new() { Username = "u", Role = role, IsActive = true, Permissions = Perm.Serialize(d) };
    private static readonly List<Perm.Item> Man = Perm.Items.Where(i => !i.LaViec).ToList();
    private static User LuuLai(User u)
    {
        var e = Perm.Effective(u); var d = new Dictionary<string, string>();
        foreach (var i in Man) MucQuyen.Doc(i, e).Ghi(i, d);
        return U(u.Role, d);
    }
    private static void Y(User a, User b)
    {
        foreach (var i in Perm.Items) foreach (var l in new[] { Perm.View, Perm.Export, Perm.Edit }) Assert.True(Perm.Has(a, i.Key, l) == Perm.Has(b, i.Key, l), $"{a.Role} {i.Key} {l}");
    }

    [Theory, InlineData(Roles.Manager), InlineData(Roles.Staff)]
    public void Mo_ra_luu_lai_khong_ai_them_hay_mat_quyen(string role)
    {
        // mọi mức cũ của mọi màn hình, có và không có khóa việc (bảng lưu trước 1.517 / 1.523)
        foreach (var l in new[] { Perm.None, Perm.View, Perm.Export, Perm.Edit })
            foreach (var viec in new[] { null, "", Perm.Edit })
            {
                var d = Man.Where(i => l == Perm.None || i.Levels.Contains(l)).ToDictionary(i => i.Key, _ => l);
                if (viec is not null) foreach (var v in Perm.Items.Where(i => i.LaViec)) d[v.Key] = viec;
                var u = U(role, d); Y(u, LuuLai(u));
            }
        // từng việc bị bỏ tích riêng
        foreach (var v in Perm.Items.Where(i => i.LaViec)) { var u = U(role, new(Perm.Defaults(role)) { [v.Cha] = Perm.Find(v.Cha)!.Levels[^1], [v.Key] = "" }); Assert.False(Perm.Has(u, v.Key, Perm.Edit)); Y(u, LuuLai(u)); }
        var rnd = new Random(523);
        for (var n = 0; n < 200; n++)
        {
            var d = new Dictionary<string, string>();
            foreach (var i in Perm.Items) if (rnd.Next(8) > 0) d[i.Key] = rnd.Next(4) == 0 ? "" : i.Levels[rnd.Next(i.Levels.Length)];
            var u = U(role, d); Y(u, LuuLai(u));
        }
        var macDinh = new User { Username = "u", Role = role, IsActive = true, Permissions = "" }; Y(macDinh, LuuLai(macDinh));
    }

    [Fact]
    public void Muc_cu_chuyen_dung_bang_da_duyet()
    {
        var i = Perm.Find("m7")!; var f = Perm.KhoaFile("m7");
        MucQuyen Doc(params (string K, string V)[] p) => MucQuyen.Doc(i, Perm.Effective(U(Roles.Manager, p.ToDictionary(x => x.K, x => x.V))));
        Assert.Equal(MucQuyen.Tat, Doc(("m7", "")).Muc);
        var xem = Doc(("m7", Perm.View)); Assert.Equal(MucQuyen.View, xem.Muc); Assert.Equal(new[] { f }, xem.TatRieng);
        var xuat = Doc(("m7", Perm.Export)); Assert.Equal(MucQuyen.View, xuat.Muc); Assert.Empty(xuat.TatRieng);
        var sua = Doc(("m7", Perm.Edit)); Assert.Equal(MucQuyen.Full, sua.Muc); Assert.Empty(sua.TatRieng);
        Assert.Equal(new[] { "m7.nap" }, Doc(("m7", Perm.Edit), ("m7.nap", "")).TatRieng);
        var ng = Perm.Find("napgoc")!;
        Assert.Equal(MucQuyen.Full, MucQuyen.Doc(ng, Perm.Effective(U(Roles.Manager, new() { ["napgoc"] = Perm.View, [Perm.XoaGoc] = Perm.Edit }))).Muc);
        Assert.Equal(MucQuyen.View, MucQuyen.Doc(ng, Perm.Defaults(Roles.Manager)).Muc);
        // chọn mức màn hình không có → mức gần nhất bên dưới
        var m = new MucQuyen(); m.Chon(Perm.Find("m15")!, MucQuyen.View); Assert.Equal(MucQuyen.Tat, m.Muc);
        m.Chon(Perm.Find("audit")!, MucQuyen.Full); Assert.Equal(MucQuyen.View, m.Muc);
    }

    [Fact]
    public void Full_tat_rieng_xuat_file_thi_khong_xuat_va_khong_cap_duoc()
    {
        var u = U(Roles.Manager, new(Perm.Defaults(Roles.Manager)) { ["m7.file"] = "" });
        Assert.True(Perm.Has(u, "m7", Perm.Edit)); Assert.True(Perm.Has(u, "m7")); Assert.False(Perm.Has(u, "m7", Perm.Export)); Assert.True(Perm.Has(u, "m1", Perm.Export));
        Assert.Equal("m7", Perm.VuotQuyen(u, null, U(Roles.Staff, new() { ["m7"] = Perm.Export }))?.Key);
        Assert.Null(Perm.VuotQuyen(u, null, U(Roles.Staff, new() { ["m7"] = Perm.View })));
    }
}
