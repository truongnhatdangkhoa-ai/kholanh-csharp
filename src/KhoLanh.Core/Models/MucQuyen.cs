namespace KhoLanh.Core.Models;

/// <summary>
/// 1.523 — cách màn hình Tài khoản hiện quyền: mỗi màn hình 3 mức Tắt / View / Full, kèm các việc bị tắt riêng (mở «Chi tiết»).
/// Chỉ là lớp hiển thị: bảng quyền lưu vẫn dùng mức cũ («xem» / «xuat» / «sua» + khóa việc), nên tài khoản đang có không đổi quyền.
/// </summary>
public sealed class MucQuyen
{
    public const int Tat = 0, View = 1, Full = 2;
    public int Muc { get; set; }
    /// <summary>Khóa các việc đang bị tắt riêng («m7.nap», «m7.file»).</summary>
    public HashSet<string> TatRieng { get; } = new();

    /// <summary>Màn hình có mức View? (Scan, PDF… chỉ có Tắt / Full.)</summary>
    public static bool CoView(Perm.Item i) => i.Levels.Contains(Perm.View);
    /// <summary>Màn hình có mức Full? «File đã nạp» chỉ có mức Xem nhưng có việc xóa file → Full = xem + xóa.</summary>
    public static bool CoFull(Perm.Item i) => i.Levels.Contains(Perm.Edit) || FullTuViec(i);
    private static bool FullTuViec(Perm.Item i) => !i.Levels.Contains(Perm.Edit) && Perm.ViecCua(i.Key).Any();
    public static bool CoXuatFile(Perm.Item i) => i.Levels.Contains(Perm.Export);

    /// <summary>Các việc hiện trong «Chi tiết»: xuất file trước, rồi các việc của màn hình.</summary>
    public static List<(string Key, string Ten, string Hint)> ChiTiet(Perm.Item i)
    {
        var o = new List<(string, string, string)>();
        if (CoXuatFile(i)) o.Add((Perm.KhoaFile(i.Key), "Xuất file, in", "Xuất Excel, in từ màn hình này"));
        if (!FullTuViec(i)) o.AddRange(Perm.ViecCua(i.Key).Where(v => v.Key != Perm.KhoaFile(i.Key)).Select(v => (v.Key, v.Label, v.Hint)));
        return o;
    }

    /// <summary>Việc này đặt được ở mức đang chọn? (Xuất file: từ View; việc khác: chỉ Full.)</summary>
    public bool DatDuoc(Perm.Item i, string viec) => viec == Perm.KhoaFile(i.Key) ? Muc >= View : Muc == Full;

    /// <summary>Chọn mức: bật đủ mọi việc của mức đó.</summary>
    public void Chon(Perm.Item i, int muc)
    {
        Muc = muc == Full && !CoFull(i) ? View : muc == View && !CoView(i) ? Tat : muc;
        TatRieng.Clear();
    }

    /// <summary>Đọc từ bảng quyền ĐẦY ĐỦ (<see cref="Perm.Effective"/> / <see cref="Perm.Defaults"/>).</summary>
    public static MucQuyen Doc(Perm.Item i, IReadOnlyDictionary<string, string> d)
    {
        var o = new MucQuyen(); var v = d.GetValueOrDefault(i.Key, Perm.None);
        bool Co(string k) => d.GetValueOrDefault(k, Perm.None) == Perm.Edit;
        if (v == Perm.None) return o;
        o.Muc = v == Perm.Edit || FullTuViec(i) && Perm.ViecCua(i.Key).Any(x => Co(x.Key)) ? Full : View;
        foreach (var (k, _, _) in ChiTiet(i))
            if (o.DatDuoc(i, k) && !(k == Perm.KhoaFile(i.Key) && v != Perm.Edit ? v == Perm.Export : Co(k))) o.TatRieng.Add(k);
        return o;
    }

    /// <summary>Ghi vào bảng quyền sẽ lưu. Màn hình chưa Full thì không ghi khóa việc (nâng lên sau này lấy theo vai trò).</summary>
    public void Ghi(Perm.Item i, IDictionary<string, string> d)
    {
        var viec = Perm.ViecCua(i.Key).ToList();
        foreach (var v in viec) d.Remove(v.Key);
        d[i.Key] = Muc == Tat ? Perm.None
            : Muc == Full && i.Levels.Contains(Perm.Edit) ? Perm.Edit
            : CoXuatFile(i) && !TatRieng.Contains(Perm.KhoaFile(i.Key)) ? Perm.Export : Perm.View;
        if (Muc == Full || FullTuViec(i)) foreach (var v in viec) d[v.Key] = Muc == Full && !TatRieng.Contains(v.Key) ? Perm.Edit : Perm.None;
    }

    public bool Giong(MucQuyen b) => Muc == b.Muc && TatRieng.SetEquals(b.TatRieng);
}
