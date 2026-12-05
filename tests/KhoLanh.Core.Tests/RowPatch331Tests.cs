using System.Text.Json.Nodes;
using KhoLanh.Core.Lan;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>1.331 — gói dòng LAN: khác biệt theo dòng, ghép lại đúng từng chữ, băm kiểm, tự bỏ khi không đáng.</summary>
public class RowPatch331Tests
{
    private static List<string> Rows(int n, Func<int, string>? val = null) => Enumerable.Range(0, n).Select(i => "{\"a\":\"" + (val?.Invoke(i) ?? "r" + i) + "\",\"pad\":\"" + new string('x', 40) + "\"}").ToList();

    private static void RoundTrip(List<string> o, List<string> n, bool expectPatch)
    {
        var ops = RowPatch.Make(o, n);
        if (!expectPatch) { Assert.Null(ops); return; }
        Assert.NotNull(ops);
        var back = RowPatch.Apply(o, ops);
        Assert.Equal(n, back);
        Assert.Equal(RowPatch.Hash(n), RowPatch.Hash(back!));
    }

    [Fact]
    public void Sua_mot_dong_them_dong_cuoi_xoa_giua_chi_gui_phan_khac()
    {
        var o = Rows(2000);
        var n = new List<string>(o); n[777] = Rows(1, _ => "đã sửa")[0]; n.RemoveAt(1500); n.Add(Rows(1, _ => "mới")[0]); n.Insert(10, Rows(1, _ => "chèn")[0]);
        RoundTrip(o, n, true);
        var ops = RowPatch.Make(o, n)!;
        Assert.True(ops.ToJsonString().Length < 600, "gói phải nhỏ hơn rất nhiều cả bảng (" + ops.ToJsonString().Length + ")");
    }

    [Fact]
    public void Sua_rai_rac_nhieu_dong_van_ghep_dung()
    {
        var o = Rows(3000); var n = new List<string>(o);
        for (var i = 0; i < 3000; i += 97) n[i] = Rows(1, _ => "sua" + i)[0];
        RoundTrip(o, n, true);
    }

    [Fact]
    public void Doi_thu_tu_dong_trung_lap_va_bang_rong_van_dung()
    {
        var o = Rows(1500, i => "k" + (i % 7)); var n = new List<string>(o); n.Reverse();
        var ops = RowPatch.Make(o, n);
        if (ops is not null) Assert.Equal(n, RowPatch.Apply(o, ops));
        var big = Rows(1000); RoundTrip(big, new List<string>(), false);                       // xóa hết: gói không nhỏ hơn → thôi, gửi cả bảng
        RoundTrip(new List<string>(), Rows(1000), false);                                       // bảng mới hoàn toàn: gửi cả bảng
    }

    [Fact]
    public void Bang_nho_hoac_doi_gan_het_thi_khong_lam_goi()
    {
        Assert.Null(RowPatch.Make(Rows(5), Rows(5, i => "z" + i)));
        Assert.Null(RowPatch.Make(Rows(1500), Rows(1500, i => "khac" + i)));
    }

    [Fact]
    public void Ghep_co_kiem_bam_bo_goi_khi_ban_goc_lech_hoac_goi_hong()
    {
        var o = Rows(1500); var n = new List<string>(o); n[5] = Rows(1, _ => "x")[0];
        var d = RowPatch.Describe(RowPatch.Join(o), RowPatch.Join(n))!;
        var ops = (JsonArray)d["ops"]!; var bh = (string)d["bh"]!; var dh = (string)d["dh"]!;
        Assert.Equal(RowPatch.Join(n), RowPatch.ApplyChecked(RowPatch.Join(o), bh, ops, dh));
        var lech = new List<string>(o); lech[9] = Rows(1, _ => "lech")[0];
        Assert.Null(RowPatch.ApplyChecked(RowPatch.Join(lech), bh, ops, dh));                  // bản gốc ở máy nhận khác → bỏ gói
        Assert.Null(RowPatch.ApplyChecked(RowPatch.Join(o), bh, ops, "0000"));                 // băm kết quả sai → bỏ gói
        Assert.Null(RowPatch.ApplyChecked(RowPatch.Join(o.Take(1400).ToList()), bh, ops, dh)); // thiếu dòng → bỏ
        Assert.Null(RowPatch.ApplyChecked("không phải json", bh, ops, dh));
    }
}
