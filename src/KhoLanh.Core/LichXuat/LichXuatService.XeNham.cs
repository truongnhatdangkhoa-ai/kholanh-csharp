using System.Text.Json;
using KhoLanh.Core.PhieuKho;
using KhoLanh.Core.Services;
using static KhoLanh.Core.LichXuat.LichXuatCore;

namespace KhoLanh.Core.LichXuat;

/// <summary>
/// 1.477 — thư «Thông tin xe» có số LSX trên tiêu đề bị ĐÁNH NHẦM (vd đúng 27.01.061, ghi 26.01.061):
/// LSX không có lịch / phiếu quanh ngày nhận thư → không tự áp, chờ chọn lịch · gán lại thư (kể cả thư đã tự duyệt) cho đúng lịch,
/// gỡ phần đã ghi nhầm, nhớ LSX đúng cho cả chuỗi thư, hoàn tác được.
/// </summary>
public sealed partial class LichXuatService
{
    /// <summary>Đọc – sửa – ghi danh sách thư: quét nền và gán tay không đè lên nhau.</summary>
    private readonly object _emLock = new();
    private const int XeNgay = 7;

    /// <summary>Những gì 1 thư xe đã ghi (trước / sau) — lưu ở <see cref="LichXuatEmail.Row.Undo"/>. <see cref="Cu"/> có = lần gán tay.</summary>
    private sealed class XeUndo
    {
        public Dictionary<string, string[]> Cont { get; set; } = new();
        public Dictionary<string, Dictionary<string, string[]>> Phieu { get; set; } = new();
        public LichXuatEmail.Row? Cu { get; set; }
        /// <summary>Thư khác cùng chuỗi đã đổi LSX theo: mã thư → [Lsx, LsxGoc] cũ.</summary>
        public Dictionary<string, string[]> Chuoi { get; set; } = new();

        private static void Ghi(Dictionary<string, string[]> d, string k, string truoc, string sau) => d[k] = new[] { d.TryGetValue(k, out var c) ? c[0] : truoc, sau };
        public void GhiCont(string id, string truoc, string sau) => Ghi(Cont, id, truoc, sau);
        public void GhiPhieu(string id, string muc, string truoc, string sau)
        {
            if (!Phieu.TryGetValue(id, out var d)) Phieu[id] = d = new();
            Ghi(d, muc, truoc, sau);
        }
        public string Json() => Cont.Count + Phieu.Count == 0 && Cu is null ? "" : JsonSerializer.Serialize(this, EmJson);
        public static XeUndo? Doc(string s) { try { return s.Length == 0 ? null : JsonSerializer.Deserialize<XeUndo>(s, EmJson); } catch { return null; } }
    }

    private static bool GanNgay(string ngay, DateTime at) => IsIso(ngay) && Math.Abs((DateOf(ngay) - at.Date).TotalDays) <= XeNgay;

    /// <summary>Số ký tự lệch ít nhất giữa các số LSX của 2 ô (sửa / thêm / bớt 1 ký tự, đảo 2 ký tự liền nhau = 1).</summary>
    public static int LechLsx(string a, string b)
    {
        var m = 99;
        foreach (var x in LichXuatEmail.CodesOf(a)) foreach (var y in LichXuatEmail.CodesOf(b)) m = Math.Min(m, Lech(Sq(x), Sq(y)));
        return m;
    }
    private static int Lech(string a, string b)
    {
        var d = new int[a.Length + 1, b.Length + 1];
        for (var i = 0; i <= a.Length; i++) d[i, 0] = i;
        for (var j = 0; j <= b.Length; j++) d[0, j] = j;
        for (var i = 1; i <= a.Length; i++)
            for (var j = 1; j <= b.Length; j++)
            {
                d[i, j] = Math.Min(Math.Min(d[i - 1, j], d[i, j - 1]) + 1, d[i - 1, j - 1] + (a[i - 1] == b[j - 1] ? 0 : 1));
                if (i > 1 && j > 1 && a[i - 1] == b[j - 2] && a[i - 2] == b[j - 1]) d[i, j] = Math.Min(d[i, j], d[i - 2, j - 2] + 1);
            }
        return d[a.Length, b.Length];
    }

    /// <summary>LSX có lịch (hoặc phiếu xuất khẩu) quanh ngày nhận thư ±7 ngày → thư xe được tự áp.</summary>
    private bool XeCoCho(List<string> codes, DateTime at)
    {
        var keys = codes.Select(Sq).ToList();
        if (Rows.Any(x => SharesLsx(x, keys) && GanNgay(x.Ngay, at))) return true;
        try
        {
            var pnx = _pnx(); pnx.Load(); var want = codes.Select(PhieuKhoCore.LsxNorm).ToHashSet();
            return pnx.List.Any(p => p.Loai == "xuat_khau" && GanNgay(p.Ngay, at) && PhieuKhoCore.LsxList(p.Lsx).Any(c => want.Contains(PhieuKhoCore.LsxNorm(c))));
        }
        catch { return false; }
    }

    private static void DoiLsx(LichXuatEmail.Row x, string lsx)
    {
        if (x.Lsx == lsx) return;
        var goc = x.LsxGoc.Length > 0 ? x.LsxGoc : x.Lsx;
        x.Lsx = lsx; x.LsxGoc = goc == lsx ? "" : goc;
    }

    private static void TheoChuoi(List<LichXuatEmail.Row> fresh, List<LichXuatEmail.Row> store)
    {
        var nho = store.Where(r => r.Nho && r.ThreadId.Length > 0 && r.Lsx.Length > 0).GroupBy(r => r.ThreadId).ToDictionary(g => g.Key, g => g.OrderByDescending(r => r.XuLyLuc ?? r.NhanLuc).First().Lsx);
        foreach (var x in fresh) if (nho.TryGetValue(x.ThreadId, out var lsx)) DoiLsx(x, lsx);
    }

    private static string KetPhieu((string Status, string SoPhieu) fx) => fx.Status switch
    {
        "ok" => $" · đã điền thông tin xe vào phiếu {fx.SoPhieu}",
        "same" => $" · phiếu {fx.SoPhieu} đã có đúng thông tin này",
        "no_phieu" => " · chưa có phiếu xuất khẩu — tự điền khi có phiếu",
        _ => "",
    };

    /// <summary>Tự áp 1 thư xe có LSX; LSX không có lịch / phiếu quanh ngày nhận thư → để chờ (Ok = false).</summary>
    private (int Cont, int Phieu, bool Ok) TuApXe(LichXuatEmail.Row x, DateTime now, DateTime? quetTruoc)
    {
        var codes = LichXuatEmail.CodesOf(x.Lsx);
        if (!XeCoCho(codes, x.NhanLuc))
        {
            x.CanCu = $"LSX {x.Lsx} trên thư không có lịch / phiếu quanh ngày nhận thư — có thể ghi nhầm số LSX";
            return (0, 0, false);
        }
        var rd = ReadXeMail(x.GhiChu); var u = new XeUndo(); var keys = codes.Select(Sq).ToList(); var n = 0;
        // 1.512: thư CŨ (đến trước lần quét trước) nay mới nhận ra — người dùng có thể đã gõ tay số đúng, không đè lên
        if (quetTruoc is { } q && x.NhanLuc < q.AddMinutes(-30) && KhacDangGhi(codes, keys, rd.Cont, rd.Xe.Seal, x.NhanLuc)) { x.CanCu = CuKhacSo; return (0, 0, false); }
        if (rd.Ok && CanEdit) n = Mutate(l =>
        {
            var k = 0;
            foreach (var r in l.Where(r => SharesLsx(r, keys) && GanNgay(r.Ngay, x.NhanLuc) && r.ContSo != rd.Cont)) { u.GhiCont(r.Id, r.ContSo, rd.Cont); r.ContSo = rd.Cont; k++; }
            return k;
        });
        // 1.122 (như app cũ autoXeNow): thư xe MỚI → điền vào phiếu xuất khẩu của LSX, thư sau cùng thắng (chỉ ô thư có ghi).
        // Chưa có phiếu → vẫn ghi nhận thư; khi phiếu được tạo (tự / tay) sẽ tự áp lại (ReplayXe).
        var fx = CanPnx ? XeToPhieu(codes, x.GhiChu, null, x.NhanLuc, u) : (Status: "no_pnx", SoPhieu: "");
        x.TrangThai = "Đã duyệt"; x.XuLyLuc = now; x.TuDong = true; x.CanCu = ""; x.Undo = u.Json();
        x.KetQua = (rd.Ok ? $"Số cont {rd.Cont} → lịch {x.Lsx}" : "Thư xe không có số cont") + KetPhieu(fx);
        return (n, fx.Status == "ok" ? 1 : 0, true);
    }

    private const string CuKhacSo = "Thư cũ nay mới đọc được, số cont / seal khác với lịch hoặc phiếu đang ghi — chỉ gán nếu thư này đúng";
    /// <summary>Lịch / phiếu của LSX quanh ngày nhận thư đang ghi số cont hoặc seal KHÁC thư.</summary>
    private bool KhacDangGhi(List<string> codes, List<string> keys, string cont, string seal, DateTime at)
    {
        static bool Khac(string dang, string thu) => dang.Trim().Length > 0 && thu.Length > 0 && !System.Text.RegularExpressions.Regex.Replace(dang, @"\s+", "").Equals(System.Text.RegularExpressions.Regex.Replace(thu, @"\s+", ""), StringComparison.OrdinalIgnoreCase);
        if (Rows.Any(r => SharesLsx(r, keys) && GanNgay(r.Ngay, at) && Khac(r.ContSo, cont))) return true;
        try
        {
            var pnx = _pnx(); pnx.Load(); var want = codes.Select(PhieuKhoCore.LsxNorm).ToHashSet();
            return pnx.List.Any(p => p.Loai == "xuat_khau" && GanNgay(p.Ngay, at) && PhieuKhoCore.LsxList(p.Lsx).Any(c => want.Contains(PhieuKhoCore.LsxNorm(c))) && (Khac(p.Xe.Cont, cont) || Khac(p.Xe.Seal, seal)));
        }
        catch { return false; }
    }

    public const string TayId = "tay:";
    /// <summary>
    /// 1.512 — lưu 7 mục người dùng đã xem / sửa ở nút «✉ Cont»: ghi như một thư «Thông tin xe» nhập tay rồi gán vào lịch, nên số seal / số xe hiện trên lịch
    /// kể cả khi chưa có phiếu, phiếu tạo sau tự điền, hoàn tác được. <paramref name="thuId"/> = sửa rồi gán chính thư đã quét.
    /// Tài khoản chỉ cần quyền sửa Lịch xuất (như dán số cont trước đây); sửa thư đã quét cần <see cref="CanGanXe"/>.
    /// </summary>
    public string LuuXeTay(IEnumerable<string> lichIds, Xe xe, string? thuId = null, bool nho = false)
    {
        if (!CanEdit) throw new BusinessException("Tài khoản không có quyền sửa Lịch xuất.");
        if (thuId is not null && !CanGanXe) throw new BusinessException("Bạn chưa được cấp quyền «Gán thư thông tin xe» của Lịch xuất. Nhờ Quản trị cấp ở Hệ thống › Tài khoản.");
        var txt = PhieuKhoCore.XeChuan(xe); var ids = lichIds.ToList();
        if (new[] { xe.TaiXe, xe.Sdt, xe.SoXe, xe.Cont, xe.Seal, xe.Booking }.All(string.IsNullOrWhiteSpace)) throw new BusinessException("Chưa có mục nào để lưu.");
        lock (_emLock)
        {
            if (thuId is not null) return GanXeCore(thuId, ids, nho, txt);
            var g = ReadAll().Where(x => ids.Contains(x.Id)).ToList();
            if (g.Count == 0) throw new BusinessException("Lịch vừa bị xóa ở máy khác.");
            // số xe / seal trên lịch chỉ lấy từ thư ±3 ngày quanh ngày xuất → nhập sớm / muộn hơn thì ghi theo ngày xuất
            var now = Now(); var at = IsIso(g[0].Ngay) && Math.Abs((DateOf(g[0].Ngay) - now.Date).TotalDays) > 3 ? DateOf(g[0].Ngay).Add(now.TimeOfDay) : now;
            var r = new LichXuatEmail.Row { Id = TayId + Guid.NewGuid().ToString("N"), NhanLuc = at, NguoiGui = _session.Username, TieuDe = "Nhập tay ở nút «✉ Cont»", HanhDong = "xe" };
            return GanXeCore(r.Id, ids, false, txt, r);
        }
    }

    /// <summary>Trả lại những gì thư đã ghi — ô nào người khác / thư sau đã đổi thì giữ nguyên. Ghi các thay đổi vào <paramref name="u"/>.</summary>
    private void HoanXe(XeUndo cu, XeUndo u)
    {
        if (cu.Cont.Count > 0) Mutate(l =>
        {
            foreach (var x in l) if (cu.Cont.TryGetValue(x.Id, out var c) && x.ContSo == c[1]) { u.GhiCont(x.Id, x.ContSo, c[0]); x.ContSo = c[0]; }
        }, "Email: gỡ số cont của thư gán nhầm");
        if (cu.Phieu.Count == 0 || !CanPnx) return;
        var pnx = _pnx(); pnx.Load();
        foreach (var (id, muc) in cu.Phieu)
        {
            if (pnx.List.FirstOrDefault(p => p.Id == id) is not { } h) continue;
            var doi = muc.Where(kv => h.Xe.Get(kv.Key) == kv.Value[1] && kv.Value[0] != kv.Value[1]).ToList();
            if (doi.Count == 0) continue;
            var c = PhieuKhoCore.Clone(h); foreach (var kv in doi) c.Xe.Set(kv.Key, kv.Value[0]);
            pnx.Save(c, tay: false);
            foreach (var kv in doi) u.GhiPhieu(id, kv.Key, kv.Value[1], kv.Value[0]);
        }
        LoadPnx();
    }

    /// <summary>
    /// Gán tay thư «Thông tin xe» cho lịch người dùng chọn (1.411: thư không có LSX · 1.477: cả thư ghi nhầm LSX, kể cả thư đã tự duyệt) →
    /// gỡ phần đã ghi nhầm, ghi số cont vào lịch, điền tài xế / SĐT / số xe / seal / booking / nhiệt độ vào phiếu của đúng chuyến
    /// (chưa có phiếu thì tự điền khi tạo phiếu). <paramref name="nho"/> = thư sau cùng chuỗi cũng về LSX này.
    /// </summary>
    public string GanXe(string id, IEnumerable<string> lichIds, bool nho = false)
    {
        if (!CanGanXe) throw new BusinessException("Bạn chưa được cấp quyền «Gán thư thông tin xe» của Lịch xuất. Nhờ Quản trị cấp ở Hệ thống › Tài khoản.");
        lock (_emLock) return GanXeCore(id, lichIds, nho);
    }

    private string GanXeCore(string id, IEnumerable<string> lichIds, bool nho, string? noiDung = null, LichXuatEmail.Row? moi = null)
    {
        {
            var store = EmailRows(); if (moi is not null) store.Add(moi);
            var r = store.FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không còn thư này.");
            if (r.HanhDong != "xe") throw new BusinessException("Chỉ gán được thư «Thông tin xe».");
            var ids = lichIds.ToHashSet();
            var g = ReadAll().Where(x => ids.Contains(x.Id) && !x.IsNhap).ToList();
            if (g.Count == 0) throw new BusinessException("Chưa chọn lịch (hoặc lịch vừa bị xóa ở máy khác).");
            var codes = g.SelectMany(x => LichXuatEmail.CodesOf(x.Lsx)).Distinct().ToList();
            if (codes.Count == 0) throw new BusinessException("Lịch đã chọn không có số LSX.");
            var rd = ReadXeMail(noiDung ?? r.GhiChu);
            if (rd.Found.Count == 0) throw new BusinessException(rd.Error);
            var lsx = string.Join(" + ", codes); var duyet = r.TrangThai == "Đã duyệt"; var lsxCu = r.Lsx;
            if (duyet && noiDung is null && lsxCu == lsx && (!rd.Ok || g.All(x => x.ContSo == rd.Cont))) throw new BusinessException("Thư này đã gán cho lịch này rồi.");

            var cu = XeUndo.Doc(r.Undo); var u = new XeUndo();
            if (cu?.Cu is not null) { cu.Cu = null; r.Undo = cu.Json(); }   // không lồng nhiều lần gán: hoàn tác lùi đúng 1 lần
            u.Cu = JsonSerializer.Deserialize<LichXuatEmail.Row>(JsonSerializer.Serialize(r, EmJson), EmJson);
            if (noiDung is not null) r.GhiChu = noiDung;
            var nhac = new List<string>();
            if (duyet && cu is not null) HoanXe(cu, u);
            var keysMoi = codes.Select(Sq).ToHashSet();
            var khac = LichXuatEmail.CodesOf(lsxCu).Select(Sq).Where(k => !keysMoi.Contains(k)).ToList();   // LSX ghi nhầm
            if (khac.Count > 0)
            {
                // thư tự duyệt từ bản trước 1.477 không có bản chụp: gỡ số cont đúng bằng của thư khỏi lịch LSX nhầm; phiếu thì chỉ nhắc (không biết số cũ)
                if (duyet && cu is null && rd.Ok) Mutate(l =>
                {
                    foreach (var x in l.Where(x => SharesLsx(x, khac) && !ids.Contains(x.Id) && x.ContSo == rd.Cont)) { u.GhiCont(x.Id, x.ContSo, ""); x.ContSo = ""; }
                }, "Email: gỡ số cont của thư ghi nhầm LSX");
                if (duyet && cu is null && rd.Ok) nhac.AddRange(PhieuCont(khac, rd.Cont).Select(p => $"phiếu {p.SoPhieu} ({p.Lsx}) đang mang thông tin xe của thư này — mở kiểm tra lại"));
                nhac.AddRange(ReadAll().Where(Keep).Where(x => SharesLsx(x, khac) && GanNgay(x.Ngay, r.NhanLuc)).Select(x => $"{Label(x.Lsx)} vẫn có lịch ngày {Vn(x.Ngay)} — xóa nếu là lịch tạo nhầm"));
            }
            if (rd.Ok) Mutate(l =>
            {
                foreach (var x in l.Where(x => ids.Contains(x.Id) && x.ContSo != rd.Cont)) { u.GhiCont(x.Id, x.ContSo, rd.Cont); x.ContSo = rd.Cont; }
            }, $"Email: thông tin xe → {lsx} (gán tay)");
            LoadPnx();
            // chỉ phiếu ĐÚNG chuyến đã chọn — LSX xuất nhiều chuyến không ghi sang phiếu chuyến khác
            var fx = !CanPnx ? (Status: "no_pnx", SoPhieu: "") : PhieuOf(g) is { } ph ? XeToPhieu(codes, r.GhiChu, ph.Id, DateOf(g[0].Ngay), u) : (Status: "no_phieu", SoPhieu: "");

            DoiLsx(r, lsx); r.Nho = nho && r.ThreadId.Length > 0;
            if (r.Nho)
                foreach (var x in store.Where(x => x.Id != id && x.ThreadId == r.ThreadId && x.TrangThai.Length == 0 && x.Lsx != lsx)) { u.Chuoi[x.Id] = new[] { x.Lsx, x.LsxGoc }; DoiLsx(x, lsx); }
            r.TrangThai = "Đã duyệt"; r.XuLyLuc = Now(); r.TuDong = false; r.CanCu = ""; r.Undo = u.Json();
            r.KetQua = (rd.Ok ? $"Số cont {rd.Cont} → lịch {lsx}" : $"Thư xe không có số cont → lịch {lsx}") + (r.LsxGoc.Length > 0 ? $" (gán tay, thư ghi {r.LsxGoc})" : " (gán tay)") + KetPhieu(fx)
                + (r.Nho ? " · thư sau cùng chuỗi cũng về LSX này" : "") + string.Concat(nhac.Distinct().Select(x => " · ⚠ " + x));
            SaveEmailRows(store);
            _xeMail = null;
            return r.KetQua;
        }
    }

    private List<Phieu> PhieuCont(List<string> keys, string cont)
    {
        try
        {
            var pnx = _pnx(); pnx.Load();
            return pnx.List.Where(p => p.Loai == "xuat_khau" && System.Text.RegularExpressions.Regex.Replace(p.Xe.Cont, @"\s+", "").Equals(cont, StringComparison.OrdinalIgnoreCase) && PhieuKhoCore.LsxList(p.Lsx).Any(c => keys.Contains(Sq(c)))).ToList();
        }
        catch { return new(); }
    }

    /// <summary>LSX trên thư là đúng nhưng chưa có lịch: thêm lịch ngày nhận thư rồi gán thư vào đó.</summary>
    public string TaoLichXe(string id)
    {
        if (!CanDuyetThu) throw new BusinessException(CanDuyetLoi);
        var r = EmailRows().FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không còn thư này.");
        var codes = LichXuatEmail.CodesOf(r.Lsx);
        if (!r.ChoLich || codes.Count == 0) throw new BusinessException("Thư này đã xử lý hoặc không có số LSX.");
        var ngay = Iso(r.NhanLuc);
        AddQuick(codes.Select(c => new QuickRow(ngay, WithLsx(c), "plan", codes.Count > 1 ? "M" : "")));
        var keys = codes.Select(Sq).ToList();
        return GanXe(id, ReadAll().Where(x => x.Ngay == ngay && SharesLsx(x, keys)).Select(x => x.Id).ToList());
    }

    public static bool CoTheHoanXe(LichXuatEmail.Row r) => r.HanhDong == "xe" && r.TrangThai == "Đã duyệt" && !r.TuDong && XeUndo.Doc(r.Undo)?.Cu is not null;

    /// <summary>Hoàn tác lần gán tay: lịch, phiếu, thư (và thư cùng chuỗi) trở lại đúng như trước khi gán.</summary>
    public string HoanGanXe(string id)
    {
        if (!CanGanXe) throw new BusinessException("Bạn chưa được cấp quyền «Gán thư thông tin xe» của Lịch xuất. Nhờ Quản trị cấp ở Hệ thống › Tài khoản.");
        lock (_emLock)
        {
            var store = EmailRows(); var i = store.FindIndex(x => x.Id == id);
            if (i < 0 || !CoTheHoanXe(store[i])) throw new BusinessException("Thư này không còn lần gán tay để hoàn tác.");
            var u = XeUndo.Doc(store[i].Undo)!;
            HoanXe(u, new XeUndo());
            if (id.StartsWith(TayId, StringComparison.Ordinal))
            {
                store.RemoveAt(i); SaveEmailRows(store); _xeMail = null;
                return "Đã hoàn tác — bỏ thông tin xe vừa nhập tay.";
            }
            foreach (var x in store) if (x.TrangThai.Length == 0 && u.Chuoi.TryGetValue(x.Id, out var c)) { x.Lsx = c[0]; x.LsxGoc = c[1]; }
            store[i] = u.Cu!;
            SaveEmailRows(store);
            _xeMail = null;
            return "Đã hoàn tác — thư trở lại " + (u.Cu!.TrangThai.Length == 0 ? "mục chờ duyệt." : $"LSX {u.Cu.Lsx} như trước.");
        }
    }

    /// <summary>1 thư «Thông tin xe» trong hộp «✉ Cont» của lịch. <see cref="Diem"/>: 4 có thể ghi nhầm LSX · 3 không có LSX / LSX không có lịch · 2 thư của lịch này · 0 thư của LSX khác.</summary>
    public sealed record XeThu(LichXuatEmail.Row Thu, int Diem, string Nhan, string LichRieng)
    {
        /// <summary>Thư đang mang LSX khác hẳn lịch này → nên nhớ cho cả chuỗi (LSX trên thư không có lịch riêng).</summary>
        public bool NenNho => Diem >= 3 && Thu.Lsx.Length > 0;
    }

    /// <summary>Thư «Thông tin xe» ±7 ngày quanh ngày lịch — thư có thể ghi nhầm LSX đứng đầu, rồi thư mới nhất.</summary>
    public List<XeThu> XeMails(IEnumerable<string> lichIds)
    {
        var ids = lichIds.ToHashSet(); var all = ReadAll().Where(Keep).Where(x => !x.IsNhap).ToList();
        var g = all.Where(x => ids.Contains(x.Id)).ToList();
        if (!CanGanXe || g.Count == 0 || !IsIso(g[0].Ngay)) return new();
        var cua = string.Join(" + ", g.Select(x => x.Lsx)); var keys = LichXuatEmail.CodesOf(cua).Select(Sq).ToHashSet();
        var o = new List<XeThu>();
        foreach (var r in EmailRows().Where(r => r.HanhDong == "xe" && GanNgay(g[0].Ngay, r.NhanLuc)).DistinctBy(r => r.Id))
        {
            var k = LichXuatEmail.CodesOf(r.Lsx).Select(Sq).ToList();
            if (k.Any(keys.Contains)) { o.Add(new(r, 2, r.LsxGoc.Length > 0 ? $"Đã gán cho lịch này (thư ghi {r.LsxGoc})" : "Thư của LSX này", "")); continue; }
            var rieng = all.Where(x => SharesLsx(x, k) && GanNgay(x.Ngay, r.NhanLuc)).Select(x => Vn(x.Ngay)).Distinct().ToList();
            if (k.Count == 0) o.Add(new(r, 3, "Tiêu đề không có LSX", ""));
            else if (rieng.Count > 0) o.Add(new(r, 0, "Thư của LSX khác", string.Join(", ", rieng)));
            else o.Add(LechLsx(r.Lsx, cua) == 1 ? new(r, 4, "Có thể ghi nhầm LSX", "") : new(r, 3, "LSX trên thư không có lịch", ""));
        }
        return o.OrderByDescending(x => x.Diem).ThenByDescending(x => x.Thu.NhanLuc).Take(40).ToList();
    }
}
