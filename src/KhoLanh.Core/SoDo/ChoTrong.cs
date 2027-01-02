namespace KhoLanh.Core.SoDo;

/// <summary>
/// 1.541: thẻ «Chỗ trống trong kho» ở Tổng quan (đề xuất số 6, người dùng chọn 02/01/2027).
/// Tính từ sơ đồ đã dựng (<see cref="SoDoCore.Built"/>): mỗi tầng chứa tối đa SỐ KHOANG pallet (<see cref="SoDoCore.Tang.Nk"/>),
/// 1 nhóm hàng (cùng loại + size) trong 1 vị trí = 1 pallet. Khu Z (chưa nhập vị trí) không tính.
/// </summary>
public static class ChoTrong
{
    /// <summary>Số liệu một khu (hoặc cả một kho khi <see cref="Khu"/> rỗng).</summary>
    public sealed record Dong(string Kho, string Khu, int Tang, int TangTrong, int TangDay, int TangVuot, int SucChua, int DaDung, int ChoCon)
    {
        /// <summary>% chỗ đã dùng (0 khi khu chưa có sức chứa).</summary>
        public int PhanTram => SucChua > 0 ? (int)Math.Round(DaDung * 100.0 / SucChua, MidpointRounding.AwayFromZero) : 0;
        public string Ten => Khu.Length == 0 ? SoDoCore.KhoLabel(Kho) : $"{SoDoCore.KhoLabel(Kho)} · khu {Khu}";
    }

    public sealed record KetQua(List<Dong> Kho, List<Dong> Khu)
    {
        public Dong Tong => Cong("", "", Kho);
        public bool Co => Kho.Count > 0;
    }

    private static Dong Cong(string kho, string khu, IEnumerable<Dong> ds)
    {
        int t = 0, tr = 0, day = 0, vu = 0, sc = 0, dd = 0, con = 0;
        foreach (var d in ds) { t += d.Tang; tr += d.TangTrong; day += d.TangDay; vu += d.TangVuot; sc += d.SucChua; dd += d.DaDung; con += d.ChoCon; }
        return new Dong(kho, khu, t, tr, day, vu, sc, dd, con);
    }

    /// <summary>Tóm tắt theo kho và theo khu, xếp theo tên kho / khu như sơ đồ.</summary>
    public static KetQua Tinh(SoDoCore.Built b)
    {
        var khu = new List<Dong>();
        foreach (var (kho, list) in b.Cfg)
            foreach (var e in list)
            {
                var tangs = b.Tang.Where(kv => kv.Value.Pos.Count > 0 && kv.Value.Pos[0].Kho == kho && kv.Value.Pos[0].Khu == e.Khu).Select(kv => kv.Value).ToList();
                if (tangs.Count == 0) continue;
                khu.Add(new Dong(kho, e.Khu, tangs.Count,
                    tangs.Count(m => m.Used == 0), tangs.Count(m => m.Nk > 0 && m.Used == m.Nk), tangs.Count(m => m.Used > m.Nk),
                    tangs.Sum(m => m.Nk), tangs.Sum(m => m.Used), tangs.Sum(m => Math.Max(0, m.Nk - m.Used))));
            }
        var kh = khu.GroupBy(d => d.Kho).Select(g => Cong(g.Key, "", g)).ToList();
        return new KetQua(kh, khu);
    }
}
