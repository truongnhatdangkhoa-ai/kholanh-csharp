using System.Text.Json.Nodes;
using KhoLanh.Core.Modules;
using KhoLanh.Core.ViTri;

namespace KhoLanh.Core.KiemKe;

/// <summary>
/// 1.452 — cột đối chiếu ở các bảng chọn dòng xuất của Kiểm kê (Chọn dòng xuất · Chờ xử lý · Xác nhận xuất · Đã xuất):
/// Đặc tính, Hợp đồng, Lô lấy từ trang kiểm kê; trang không có cột / ô trống → Đặc tính, Hợp đồng theo Tồn vị trí (cùng Mã + Lô, không có Lô thì
/// cùng Vị trí + Mã; tách từ Tên hàng như <see cref="ViTriService.SplitName"/>). Ngày nhập = cột «Ngày nhập» của trang nếu có ghi, không thì theo số RO đầu Lô
/// (<see cref="NgayNhapRo"/>, nạp ở Tồn vị trí); Loại nhập theo số RO. Chỉ để xem, không ghi lại trang.
/// </summary>
public static class DoiChieuXuat
{
    public sealed record Cot(string Dt, string Hd, string Lo, string NgayNhap, string LoaiNhap);
    public static readonly Cot Trong = new("", "", "", "", "");

    /// <summary>Đặc tính + Hợp đồng theo Tồn vị trí.</summary>
    public sealed class TonVt
    {
        public static readonly TonVt Empty = new();
        private readonly Dictionary<string, (string Dt, string Hd)> _maLo = new(StringComparer.Ordinal), _vtMa = new(StringComparer.Ordinal);
        public int Count => _maLo.Count + _vtMa.Count;
        internal static string K(string? s) => (s ?? "").Replace(" ", "").Trim().ToUpperInvariant();
        internal static string KMa(string? s) => K(ViTriService.ShortCode(s));
        public void Add(string vt, string ma, string lo, string ten)
        {
            var (dt, hd) = ViTriService.SplitName(ten);
            if (dt.Length == 0 && hd.Length == 0 || KMa(ma).Length == 0) return;
            if (K(lo).Length > 0) _maLo.TryAdd(KMa(ma) + "|" + K(lo), (dt, hd));
            if (K(vt).Length > 0) _vtMa.TryAdd(K(vt) + "|" + KMa(ma), (dt, hd));
        }
        public (string Dt, string Hd)? Of(string vt, string ma, string lo)
        {
            if (K(lo).Length > 0 && _maLo.TryGetValue(KMa(ma) + "|" + K(lo), out var a)) return a;
            if (K(vt).Length > 0 && _vtMa.TryGetValue(K(vt) + "|" + KMa(ma), out var b)) return b;
            return null;
        }

        private static readonly object Gate = new();
        private static string? _lastJson; private static TonVt _last = Empty;
        /// <summary>Đọc Tồn vị trí (nội dung không đổi thì dùng lại bảng đã dựng).</summary>
        public static TonVt Load(ISheetSource src)
        {
            string json; try { json = src.Read(ViTriService.Db, ViTriService.SheetRows) ?? ""; } catch { json = ""; }
            lock (Gate) if (_lastJson is not null && json == _lastJson) return _last;
            var t = new TonVt();
            JsonArray arr; try { arr = JsonNode.Parse(json.Length == 0 ? "[]" : json) as JsonArray ?? new(); } catch { arr = new(); }
            static string S(JsonNode? n) => n?.ToString() ?? "";
            foreach (var o in arr.OfType<JsonObject>()) t.Add(S(o["Vị trí"]), S(o["Mã hàng"]), S(o["Lô (Batch)"]), S(o["Tên hàng"]));
            lock (Gate) { _lastJson = json; _last = t; }
            return t;
        }
    }

    /// <summary>Nguồn tra: bảng RO + Tồn vị trí.</summary>
    public sealed record Nguon(NgayNhapRo.Map Ro, TonVt Ton)
    {
        public static readonly Nguon Empty = new(NgayNhapRo.Map.Empty, TonVt.Empty);
        public static Nguon Load(ISheetSource src)
        {
            NgayNhapRo.Map ro; try { ro = NgayNhapRo.Load(src); } catch { ro = NgayNhapRo.Map.Empty; }
            TonVt ton; try { ton = TonVt.Load(src); } catch { ton = TonVt.Empty; }
            return new Nguon(ro, ton);
        }
    }

    /// <summary>Tạo hàm lấy cột đối chiếu cho một dòng của trang có các tiêu đề <paramref name="headers"/>.</summary>
    public static Func<IReadOnlyList<string>, Cot> Maker(IEnumerable<string> headers, Nguon? nguon)
    {
        var c = KiemKeCore.PageCols(headers);
        int I(string k) => c.GetValueOrDefault(k, -1);
        int dt = I("dt"), hd = I("hd"), lo = I("lo"), nd = I("nd"), ma = I("ma"), vt = I("vt");
        var ro = nguon?.Ro ?? NgayNhapRo.Map.Empty; var ton = nguon?.Ton ?? TonVt.Empty;
        return row =>
        {
            string G(int i) => i >= 0 && i < row.Count ? (row[i] ?? "").Trim() : "";
            var l = G(lo); var n = G(nd); var d = G(dt); var h = G(hd);
            if ((d.Length == 0 || h.Length == 0) && ton.Count > 0 && ton.Of(G(vt), G(ma), l) is { } t)
            {
                if (d.Length == 0) d = t.Dt;
                if (h.Length == 0) h = t.Hd;
            }
            return new Cot(d, h, l, n.Length > 0 ? n : ro.NgayOf(l), ro.LoaiOf(l));
        };
    }
}
