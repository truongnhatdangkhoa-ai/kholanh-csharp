using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using KhoLanh.Core.Models;
using KhoLanh.Core.Modules;
using KhoLanh.Core.PhieuKho;
using KhoLanh.Core.Services;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.TonKhoGui;
using static KhoLanh.Core.LichXuat.LichXuatCore;

namespace KhoLanh.Core.LichXuat;

/// <summary>
/// LỊCH XUẤT CONTAINER + TRANG TỔNG QUAN (viết lại theo js/lich-xuat-cont.js + js/trang-chu.js của app cũ). Dùng CHUNG database "lichxuat" với app cũ
/// (LichXuatCont · TongKetThang · LX_ViecChuaLich · LX_TuDong) nên app cũ / điện thoại thấy cùng lịch.
/// Mỗi lần ghi đọc lại bảng mới nhất trước (không đè thay đổi của máy khác), tự chuyển lịch ngày đã qua sang "Đã xuất", gắn việc chờ của LSX vừa có lịch,
/// cập nhật Tổng kết tháng. Dò hàng theo LSX trong Thành Phẩm Chính của Tồn kho An An (cột Hợp đồng).
/// </summary>
public sealed partial class LichXuatService
{
    public const string PermKey = "lx", PermMail = "lxmail";
    private readonly Func<ISheetSource> _src;
    private readonly Session _session;
    private readonly AuditService _audit;
    private readonly SettingsService _settings;
    private readonly Func<PhieuKhoService> _pnx;
    private readonly object _lock = new();

    public Func<DateTime> Now { get; set; } = () => DateTime.Now;
    public IMailSource Mail { get; set; } = new ImapMailSource();

    public LichXuatService(Func<ISheetSource> src, Session session, AuditService audit, SettingsService settings, Func<PhieuKhoService> pnx)
    { _src = src; _session = session; _audit = audit; _settings = settings; _pnx = pnx; }

    public bool CanView => _session.Can(PermKey, Perm.View);
    public bool CanEdit => _session.Can(PermKey, Perm.Edit);
    /// <summary>
    /// Mục Email (kết nối Gmail + mật khẩu ứng dụng lưu trên máy, người gửi tin cậy, duyệt / bỏ qua / hoàn tác thư, quét tay):
    /// CHỈ tài khoản Quản trị (1.75 — trước đây theo quyền "lxmail", Quản lý mặc định có). Quản lý / Nhân viên không thấy nút Email.
    /// </summary>
    public bool CanMail => Roles.IsAdmin(_session.Role) && CanEdit;
    /// <summary>1.482 (người dùng chốt 23/12/2026): mở hộp Email, quét tay, duyệt / bỏ qua / hoàn tác thư — Quản trị, hoặc người được Quản trị cấp
    /// quyền nhạy cảm «Duyệt thư lịch xuất». Cài đặt Gmail + người gửi tin cậy vẫn theo <see cref="CanMail"/>.</summary>
    public bool CanDuyetThu => CanEdit && _session.Can(Perm.DuyetThu, Perm.Edit);
    private const string CanDuyetLoi = "Hộp Email chỉ dành cho Quản trị, hoặc tài khoản được Quản trị cấp quyền duyệt thư lịch xuất.";
    /// <summary>1.480 (người dùng chốt 23/12/2026): Quản lý trở lên được chọn / gán / hoàn tác thư «Thông tin xe» ở nút «✉ Cont»;
    /// hộp Email (duyệt đổi / hủy lịch, quét tay, cài đặt Gmail) vẫn theo <see cref="CanMail"/>.</summary>
    public bool CanGanXe => (_session.CanViec(Perm.GanXe) || CanDuyetThu) && CanEdit;
    /// <summary>
    /// Tự quét nền trên máy đã được Quản trị khai báo Gmail: chạy với mọi tài khoản đang đăng nhập có quyền sửa Lịch xuất
    /// (thư của người tin cậy vẫn tự lên lịch dù người ngồi máy không phải Quản trị); không mở được cài đặt / duyệt thư.
    /// </summary>
    public bool CanAutoMail => CanEdit;
    public bool CanPnx => _session.Can(PhieuKhoService.PermKey, Perm.Edit);
    private void RequireEdit() { if (!CanEdit) throw new BusinessException("Tài khoản chỉ có quyền xem Lịch xuất — không sửa được."); }

    public List<Lich> Rows { get; private set; } = new();
    public List<Pend> Pending { get; private set; } = new();
    /// <summary>Phiếu xuất kho + kho List (để biết lịch đã có List / phiếu / cont / xe chưa). Nạp lại ở Load().</summary>
    public List<Phieu> Phieus { get; private set; } = new();
    public List<PhieuKhoService.ListRec> Lists { get; private set; } = new();
    /// <summary>Lỗi khi nạp Phiếu xuất kho (không chặn Lịch xuất).</summary>
    public string PnxError { get; private set; } = "";
    public event Action? Changed;

    // ------------------------------------------------------------------ đọc / ghi

    private JsonArray Read(string sheet)
    {
        try { return JsonNode.Parse(_src().Read(Db, sheet)) as JsonArray ?? new JsonArray(); } catch { return new JsonArray(); }
    }

    private List<Lich> ReadAll() => Read(Sheet).OfType<JsonObject>().Select(Lich.From).Where(r => r.Id.Length > 0 || r.Ngay.Length > 0).ToList();
    private List<Pend> ReadPend() => Read(SheetPend).OfType<JsonObject>().Select(o => new Pend(S(o["id"]), S(o["lsx"]), S(o["t"]), S(o["tao"])))
        .Where(p => p.Id.Length > 0 && p.Lsx.Length > 0 && p.T.Length > 0).ToList();

    public void Load()
    {
        if (!CanView) throw new BusinessException("Tài khoản không có quyền xem Lịch xuất.");
        Rows = ReadAll().Where(Keep).ToList();
        Pending = ReadPend();
        // 1.211: lịch của ngày đã qua tự chuyển "Đã xuất" cả khi chỉ MỞ xem (trước chỉ chạy lúc có người ghi lịch → qua ngày mà không ai sửa vẫn "Dự kiến").
        // Tài khoản có quyền sửa: ghi lại luôn (Mutate gọi AutoDone); chỉ xem: tính trong bộ nhớ để hiển thị đúng.
        if (AutoDone(Rows, Now()) > 0 && CanEdit) { try { Mutate(_ => { }); } catch { /* không ghi được thì vẫn hiển thị đúng */ } }
        LoadPnx();
        BuXePhieu();
        Reconcile();
    }

    /// <summary>1.186 (Trợ lý): đọc lịch + phiếu xuất khẩu MỚI NHẤT mà không ghi gì (không Reconcile) — chỉ để kiểm tra.</summary>
    public (List<Lich> Lich, List<Phieu> Phieu) PeekForCheck()
    {
        var p = _pnx(); p.Load();
        return (ReadAll().Where(Keep).ToList(), p.List.Where(x => x.Loai == "xuat_khau").ToList());
    }

    public void LoadPnx()
    {
        PnxError = "";
        try
        {
            var p = _pnx();
            if (!p.CanView) { Phieus = new(); Lists = new(); return; }
            p.Load(); Phieus = p.List.Where(x => x.Loai == "xuat_khau").ToList(); Lists = p.Lists.ToList();
        }
        catch (Exception e) { PnxError = e.Message; }
    }

    /// <summary>Đọc-sửa-ghi: luôn đọc bản mới nhất, chạy <paramref name="fn"/> trên TẤT CẢ dòng (kể cả dòng app cũ đang ẩn), rồi ghi lịch + tổng kết tháng + việc chờ.</summary>
    public T Mutate<T>(Func<List<Lich>, T> fn, string? log = null)
    {
        RequireEdit();
        lock (_lock)
        {
            var all = ReadAll(); var pend = ReadPend(); var now = Now();
            var snap = Snap(all);
            var r = fn(all);
            AutoDone(all, now);
            var rest = AttachPend(all, pend, now);
            var sheets = new Dictionary<string, JsonArray?>
            {
                [Sheet] = new JsonArray(all.OrderBy(x => x.Ngay, StringComparer.Ordinal).ThenBy(x => x.Id, StringComparer.Ordinal).Select(x => (JsonNode)x.ToJson()).ToArray()),
                [SheetTk] = BuildTk(Read(SheetTk), all, now),
            };
            if (rest.Count != pend.Count) sheets[SheetPend] = PendSheet(rest);
            _src().Write(Db, sheets);
            Rows = all.Where(Keep).ToList(); Pending = rest;
            if (log is not null) _audit.Log(_session.Username, "Lịch xuất", log);
            AfterWrite(snap, all, now);
            Changed?.Invoke();
            return r;
        }
    }
    public void Mutate(Action<List<Lich>> fn, string? log = null) => Mutate(l => { fn(l); return 0; }, log);

    private static JsonArray PendSheet(IEnumerable<Pend> l) => new(l.Select(p => (JsonNode)new JsonObject { ["id"] = p.Id, ["lsx"] = p.Lsx, ["t"] = p.T, ["tao"] = p.Tao }).ToArray());

    // ------------------------------------------------------------------ số liệu Trang Tổng quan

    public Home BuildHome(string day) { AutoDone(Rows, Now()); return LichXuatCore.BuildHome(Rows, day, Now(), StateOf); }   // 1.211: mở app qua nửa đêm không cần tải lại

    /// <summary>List / phiếu xuất kho / số cont / số xe / số seal của nhóm LSX (đọc từ module Phiếu xuất kho).</summary>
    public PnxState StateOf(List<Lich> g) => StateOf(g, Phieus, Lists);
    private PnxState StateOf(List<Lich> g, List<Phieu> phieus, List<PhieuKhoService.ListRec> lists)
    {
        var codes = g.SelectMany(z => Codes(z.Lsx)).Select(PhieuKhoCore.LsxNorm).Distinct().ToList();
        if (codes.Count == 0) return PnxState.None;
        var cmp = codes.Select(TroLy.TroLyChuY.LsxCmp).ToHashSet();
        bool Hit(string lsx) => PhieuKhoCore.LsxList(lsx).Any(c => codes.Contains(PhieuKhoCore.LsxNorm(c)) || cmp.Contains(TroLy.TroLyChuY.LsxCmp(c)));
        var ngay = g[0].Ngay;
        var all = phieus.Where(p => Hit(p.Lsx)).OrderBy(p => Math.Abs(DayDiff(p.Ngay, ngay))).ToList();
        var ph = all.Where(p => PhieuCuaLich(p, g)).ToList();   // 1.374: 1 LSX xuất nhiều chuyến — chỉ phiếu ĐÚNG chuyến này mới tính «Đã có phiếu»
        var cu = ph.Count == 0 ? all.FirstOrDefault() : null;
        var list = lists.Any(l => Hit(l.Lsx));
        var p0 = ph.FirstOrDefault();
        var xe = p0?.Xe.SoXe.Trim() ?? "";
        var seal = p0?.Xe.Seal.Trim() ?? "";
        if (xe.Length == 0) xe = FromMail(codes, ngay, "soXe");   // 1.184: chưa có phiếu / phiếu chưa có số xe → lấy số xe từ thư «Thông tin xe» đã nhận
        if (seal.Length == 0) seal = FromMail(codes, ngay, "seal");   // 1.467: số seal cùng cách
        return new PnxState(list, p0 is not null, p0?.Xe.Cont.Trim().ToUpperInvariant() ?? "", xe, cu is null ? "" : (cu.SoPhieu.Length > 0 ? cu.SoPhieu : "phiếu") + (IsIso(cu.Ngay) ? " · " + DateOf(cu.Ngay).ToString("dd/MM") : ""),
            p0 is not null && PhieuKhoCore.IsXe(p0), seal);
    }

    /// <summary>1.505: số cont / số xe / số seal của từng lịch xuất để gửi lên điện thoại (mã lịch → giá trị), cùng cách tính với Trang Tổng quan.
    /// Chạy nền lúc đẩy điện thoại: phiếu lấy từ <paramref name="phieu"/> (đọc thẳng dữ liệu), KHÔNG dùng <see cref="Phieus"/> — danh sách đó
    /// trống khi người đang đăng nhập máy chủ không có quyền Phiếu xuất kho, đẩy lên sẽ xóa mất số trên điện thoại.</summary>
    public Dictionary<string, (string Cont, string Xe, string Seal, bool LaXe)> ContSealChoDt(IEnumerable<Lich> rows, IEnumerable<Phieu> phieu)
    {
        var ph = phieu.Where(p => p.Loai == "xuat_khau").ToList(); var none = new List<PhieuKhoService.ListRec>();
        var o = new Dictionary<string, (string, string, string, bool)>();
        foreach (var g in rows.Where(Keep).OrderBy(x => x.Id, StringComparer.Ordinal).GroupBy(ContKey).Select(g => g.ToList()))
        {
            var st = StateOf(g, ph, none);
            var cont = st.LaXe ? "" : st.Cont.Length > 0 ? st.Cont : string.Join(", ", g.Select(z => z.ContSo.Trim()).Where(z => z.Length > 0).Distinct());
            foreach (var z in g) o[z.Id] = (cont, st.Xe, st.Seal, st.LaXe);
        }
        return o;
    }

    // 1.184: số xe (1.467: và số seal) theo thư «Thông tin xe» (Đã duyệt, 14 ngày) — nhớ ngắn để vẽ Tổng quan không đọc / tách lại thư cho từng dòng
    private List<(HashSet<string> Codes, string SoXe, string Seal, DateTime At)>? _xeMail; private DateTime _xeMailAt;
    private string FromMail(List<string> codes, string ngay, string muc)
    {
        try
        {
            if (_xeMail is null || (DateTime.UtcNow - _xeMailAt).TotalSeconds > 20)
            {
                var cut = Now().AddDays(-14);
                _xeMail = EmailRows().Where(r => r.HanhDong == "xe" && r.TrangThai == "Đã duyệt" && r.NhanLuc >= cut).GroupBy(r => r.Id).Select(g => g.First())
                    .Select(r =>
                    {
                        var tt = PhieuKhoCore.ParseXeEmail(r.GhiChu).Xe;
                        return (Codes: LichXuatEmail.CodesOf(r.Lsx).Select(PhieuKhoCore.LsxNorm).ToHashSet(), SoXe: tt.GetValueOrDefault("soXe", "").Trim(), Seal: tt.GetValueOrDefault("seal", "").Trim(), At: r.NhanLuc);
                    })
                    .Where(x => x.SoXe.Length > 0 || x.Seal.Length > 0).ToList();
                _xeMailAt = DateTime.UtcNow;
            }
            var hit = _xeMail.Where(x => (muc == "seal" ? x.Seal : x.SoXe).Length > 0 && x.Codes.Overlaps(codes) && (!IsIso(ngay) || Math.Abs((x.At.Date - DateOf(ngay)).TotalDays) <= 3)).OrderByDescending(x => x.At).FirstOrDefault();
            return (muc == "seal" ? hit.Seal : hit.SoXe) ?? "";
        }
        catch { return ""; }
    }
    private static double DayDiff(string a, string b) => IsIso(a) && IsIso(b) ? (DateOf(a) - DateOf(b)).TotalDays : 999;

    /// <summary>1.374: phiếu thuộc ĐÚNG chuyến của lịch — mang nhãn mã lịch lúc tạo, hoặc (phiếu không nhãn) cùng ngày lịch. Phiếu khác ngày = chuyến khác của LSX.</summary>
    public static bool PhieuCuaLich(Phieu p, List<Lich> g)
    {
        if (PhieuKhoService.TagOf(p) is { } t && t.LichIds.Count > 0) return t.LichIds.Any(id => g.Any(z => z.Id == id));
        return g.Any(z => z.Ngay == p.Ngay);
    }
    private IEnumerable<Phieu> PhieuLsx(List<Lich> g)
    {
        var codes = g.SelectMany(z => Codes(z.Lsx)).Select(PhieuKhoCore.LsxNorm).ToHashSet();
        return Phieus.Where(p => PhieuKhoCore.LsxList(p.Lsx).Any(c => codes.Contains(PhieuKhoCore.LsxNorm(c)))).OrderBy(p => Math.Abs(DayDiff(p.Ngay, g[0].Ngay)));
    }
    public Phieu? PhieuOf(List<Lich> g) => PhieuLsx(g).FirstOrDefault(p => PhieuCuaLich(p, g));
    /// <summary>1.396: chuyến này đi bằng XE (phiếu xuất khẩu đúng chuyến có Loại cont = «Xe»); chưa có phiếu → tính là cont.</summary>
    public bool IsXe(List<Lich> g) => PhieuOf(g) is { } p && PhieuKhoCore.IsXe(p);
    /// <summary>Phiếu của chuyến KHÁC (cùng LSX) — chỉ để tham khảo, không tính «Đã có phiếu».</summary>
    public Phieu? PhieuTruoc(List<Lich> g) => PhieuOf(g) is null ? PhieuLsx(g).FirstOrDefault() : null;

    public List<Lich> Group(IEnumerable<string> ids) { var s = ids.ToHashSet(); return Rows.Where(r => s.Contains(r.Id)).OrderBy(r => r.Id, StringComparer.Ordinal).ToList(); }

    /// <summary>KPI tồn kho: tổng kg / số mã / ngày dữ liệu của Tồn kho An An và Tồn kho gửi.</summary>
    public sealed record StockKpi(double Kg, int Ma, string Date, bool Has);
    public (StockKpi AnAn, StockKpi Gui) Stock()
    {
        var src = _src();
        StockKpi a = new(0, 0, "", false), g = new(0, 0, "", false);
        try
        {
            var d = AnAnStore.Load(src);
            if (d.HasData)
            {
                int mi = d.Col("Mã hàng"), ti = d.Col("Tồn cuối"), wi = d.Col("Trọng lượng"), ni = d.ColExact("Tồn cuối (NET)");
                double kg = 0; var ma = new HashSet<string>();
                foreach (var r in d.Rows)
                {
                    var q = Num(ti >= 0 ? r[ti] : ""); var w = Num(wi >= 0 ? r[wi] : ""); var net = Num(ni >= 0 ? r[ni] : "");
                    kg += w > 0 ? q * w : net;
                    if (mi >= 0 && q != 0 && r[mi].Trim().Length > 0) ma.Add(r[mi].Trim().ToUpperInvariant());
                }
                // 1.241: cộng theo CÁC MODULE của An An (đúng số ở An An › Báo Cáo › Tổng Tồn, mỗi dòng 1 lần) — cộng thẳng mọi dòng của file
                // từng ra gần gấp đôi khi file có dòng tổng / dòng lặp. Không tính được theo module thì dùng cách cộng mọi dòng như cũ.
                var mods = d.TongTonRows().Where(r => !r.Manual && r.Weight is not null).ToList();
                if (mods.Count > 0) kg = mods.Sum(r => r.Weight ?? 0);
                a = new(kg, ma.Count, d.DataDate, true);
            }
        }
        catch { }
        try
        {
            var gd = GuiStore.Load(src);
            if (gd.Rows.Count > 0) g = new(gd.Rows.Sum(r => r.TrongLuong), gd.Rows.Select(r => r.MaHang.Trim().ToUpperInvariant()).Where(x => x.Length > 0).Distinct().Count(), gd.DataDate, true);
        }
        catch { }
        return (a, g);
    }
    public static double Num(string? s) => double.TryParse((s ?? "").Replace(",", "").Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var d) && double.IsFinite(d) ? d : 0;

    // ------------------------------------------------------------------ thêm / sửa / xóa / chuyển

    public sealed class Input
    {
        public string Ngay = "", Gio = "", TrangThai = "plan", Lsx = "", GhiChu = "", ContSo = "";
        /// <summary>Id lịch cùng ngày muốn ghép chung container (rỗng = riêng).</summary>
        public string ChungVoi = "";
    }

    // ------------------------------------------------------------------ 1.90: LSX trùng lịch

    /// <summary>Nhóm đã đánh dấu "trùng hợp lệ" (sheet LX_TrungHopLe trong database lichxuat — mọi máy thấy chung).</summary>
    public HashSet<string> DupOkSigs() => Read(SheetDupOk).OfType<JsonObject>().Select(o => S(o["sig"])).Where(x => x.Length > 0).ToHashSet();

    /// <summary>LSX đang có từ 2 lịch chưa xuất trở lên (trừ nhóm đã đánh dấu hợp lệ).</summary>
    public List<DupGroup> DupGroups() => DupLsx(Rows, DupOkSigs());

    /// <summary>Đánh dấu nhóm trùng là hợp lệ (vd cùng LSX nhiều cont / nhiều ngày) — không báo nữa cho đúng bộ lịch này.</summary>
    public void MarkDupOk(DupGroup g)
    {
        RequireEdit();
        lock (_lock)
        {
            var cur = Read(SheetDupOk).OfType<JsonObject>().Select(o => (JsonObject)o.DeepClone()).Where(o => S(o["sig"]) != g.Sig).ToList();
            var live = Rows.Select(r => r.Id).ToHashSet();
            // bỏ dấu cũ của bộ lịch đã không còn (giữ bảng gọn)
            cur = cur.Where(o => S(o["sig"]).Split('|').Last().Split(',').Any(live.Contains)).ToList();
            cur.Add(new JsonObject { ["sig"] = g.Sig, ["lsx"] = g.Lsx, ["by"] = _session.Username, ["at"] = Now().ToString("yyyy-MM-dd HH:mm", CultureInfo.InvariantCulture) });
            _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetDupOk] = new JsonArray(cur.Select(o => (JsonNode)o).ToArray()) });
        }
        _audit.Log(_session.Username, "Lịch xuất", $"Đánh dấu LSX {g.Lsx} trùng lịch hợp lệ ({string.Join(", ", g.Rows.Select(r => Vn(r.Ngay)))})");
        Changed?.Invoke();
    }

    /// <summary>
    /// Gộp lịch trùng: giữ lịch <paramref name="keepId"/>, xóa các lịch <paramref name="dropIds"/>; giờ / số cont còn trống lấy từ lịch bị xóa,
    /// ghi chú và việc cần xử lý được gộp lại (không mất dữ liệu đã sửa tay).
    /// </summary>
    public string ResolveDup(string keepId, IEnumerable<string> dropIds)
    {
        _session.Viec(PermKey + ".xoa");
        var drop = dropIds.Where(x => x != keepId).ToHashSet();
        return Mutate(l =>
        {
            var k = l.FirstOrDefault(x => x.Id == keepId) ?? throw new BusinessException("Không còn lịch này (máy khác vừa sửa?).");
            var gone = l.Where(x => drop.Contains(x.Id)).ToList();
            foreach (var d in gone)
            {
                if (k.Gio.Length == 0) k.Gio = d.Gio;
                if (k.ContSo.Length == 0) k.ContSo = d.ContSo;
                if (d.GhiChu.Trim().Length > 0 && !k.GhiChu.Contains(d.GhiChu.Trim())) k.GhiChu = (k.GhiChu.Trim() + " · " + d.GhiChu.Trim()).Trim(' ', '·');
                var a = ViecOf(k);
                foreach (var v in ViecOf(d)) if (!a.Any(x => string.Equals(x.T.Trim(), v.T.Trim(), StringComparison.OrdinalIgnoreCase))) a.Add(v);
                SetViec(k, a);
            }
            l.RemoveAll(x => drop.Contains(x.Id));
            return $"Giữ lịch {Label(k.Lsx)} ngày {Vn(k.Ngay)}, xóa {gone.Count} lịch trùng ({string.Join(", ", gone.Select(x => Vn(x.Ngay)))}).";
        }, $"Gộp lịch trùng LSX → giữ {keepId}, xóa {string.Join(", ", drop)}");
    }

    /// <summary>Lịch chưa xuất của LSX ở ngày khác (đọc bản mới nhất) — hộp Thêm lịch hỏi "chuyển lịch cũ hay thêm mới" (1.90).</summary>
    public List<Lich> OtherDays(string lsx, string ngay, string? exceptId = null) => OpenOther(ReadAll().Where(Keep), NormLsxInput(lsx), ngay, exceptId);

    /// <summary>
    /// Thêm lịch NHƯNG là chuyển lịch cũ <paramref name="moveId"/> của cùng LSX sang ngày mới (kế hoạch đổi ngày, không tạo trùng):
    /// giữ việc / dò tồn / số LSX của lịch cũ; giờ, ghi chú, số cont, trạng thái lấy theo ô vừa nhập nếu có.
    /// </summary>
    public Lich MoveInto(string moveId, Input inp)
    {
        RequireEdit(); _session.Viec(PermKey + ".them");
        if (!IsIso(inp.Ngay)) throw new BusinessException("Chọn ngày xuất.");
        return Mutate(l =>
        {
            var r = l.FirstOrDefault(x => x.Id == moveId) ?? throw new BusinessException("Không còn lịch cũ này (máy khác vừa xóa?).");
            if (SameDayDup(l, r.Lsx, inp.Ngay, r.Id) is { } d) throw new BusinessException($"{Label(d.Lsx)} đã có lịch ngày {Vn(d.Ngay)}.");
            var from = r.Ngay;
            MoveRec(r, inp.Ngay, Now());
            if (NormGio(inp.Gio) is { Length: > 0 } g) r.Gio = g;
            if (inp.GhiChu.Trim() is { Length: > 0 } gc) r.GhiChu = gc;
            if (inp.ContSo.Trim() is { Length: > 0 } cs) r.ContSo = cs.ToUpperInvariant();
            if (StLabel.ContainsKey(inp.TrangThai) && inp.TrangThai != "plan") r.TrangThai = inp.TrangThai;
            if (inp.ChungVoi.Length > 0 && l.FirstOrDefault(x => x.Id == inp.ChungVoi && x.Ngay == r.Ngay) is { } mate)
            {
                if (mate.Cont.Length == 0) mate.Cont = "c" + B36(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                r.Cont = mate.Cont;
            }
            _audit.Log(_session.Username, "Lịch xuất", $"Chuyển lịch {Label(r.Lsx)} ngày {Vn(from)} → {Vn(inp.Ngay)} (thay vì thêm lịch trùng)");
            return r;
        });
    }

    /// <summary>Thêm 1 lịch (tự dò Thành Phẩm Chính). Trả về lịch đã lưu.</summary>
    public Lich Add(Input inp)
    {
        RequireEdit(); _session.Viec(PermKey + ".them");
        var lsx = NormLsxInput(inp.Lsx);
        if (!IsIso(inp.Ngay)) throw new BusinessException("Chọn ngày xuất.");
        if (lsx.Length == 0) throw new BusinessException("Nhập số LSX.");
        var r = new Lich { Id = NewId(), Ngay = inp.Ngay, Gio = NormGio(inp.Gio), TrangThai = StLabel.ContainsKey(inp.TrangThai) ? inp.TrangThai : "plan", Lsx = lsx, GhiChu = inp.GhiChu.Trim(), ContSo = inp.ContSo.Trim().ToUpperInvariant() };
        var look = Lookup(lsx);
        if (look.Found) Merge(r, look);
        return Mutate(l =>
        {
            if (SameDayDup(l, r.Lsx, r.Ngay) is { } d) throw new BusinessException($"{Label(d.Lsx)} đã có lịch ngày {Vn(d.Ngay)} — không thêm trùng.");
            if (inp.ChungVoi.Length > 0 && l.FirstOrDefault(x => x.Id == inp.ChungVoi) is { } mate)
            {
                if (mate.Cont.Length == 0) mate.Cont = "c" + B36(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                r.Cont = mate.Cont;
            }
            l.Add(r); return r;
        }, $"Thêm lịch {r.Lsx} ngày {Vn(r.Ngay)}");
    }

    public void Update(string id, Input inp)
    {
        RequireEdit();
        var lsx = NormLsxInput(inp.Lsx);
        if (!IsIso(inp.Ngay)) throw new BusinessException("Chọn ngày xuất.");
        if (lsx.Length == 0) throw new BusinessException("Nhập số LSX.");
        LookupResult? look = null;
        var old = Rows.FirstOrDefault(x => x.Id == id);
        if (old is not null && Sq(old.Lsx) != Sq(lsx)) look = Lookup(lsx);
        Mutate(l =>
        {
            var r = l.FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không còn lịch này (máy khác vừa xóa?).");
            if (SameDayDup(l, lsx, inp.Ngay, id) is { } d) throw new BusinessException($"{Label(d.Lsx)} đã có lịch ngày {Vn(d.Ngay)}.");
            if (r.Ngay != inp.Ngay) r.Cont = "";
            r.Ngay = inp.Ngay; r.Gio = NormGio(inp.Gio); r.TrangThai = StLabel.ContainsKey(inp.TrangThai) ? inp.TrangThai : r.TrangThai;
            r.Lsx = lsx; r.GhiChu = inp.GhiChu.Trim(); r.ContSo = inp.ContSo.Trim().ToUpperInvariant();
            if (look is { Found: true }) Merge(r, look);
            if (inp.ChungVoi.Length > 0 && inp.ChungVoi != id && l.FirstOrDefault(x => x.Id == inp.ChungVoi && x.Ngay == r.Ngay) is { } mate)
            {
                if (mate.Cont.Length == 0) mate.Cont = "c" + B36(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds());
                r.Cont = mate.Cont;
            }
            else if (inp.ChungVoi.Length == 0) r.Cont = "";
        }, $"Sửa lịch {lsx} ngày {Vn(inp.Ngay)}");
    }

    public void Delete(IEnumerable<string> ids)
    {
        _session.Viec(PermKey + ".xoa");
        var s = ids.ToHashSet();
        var del = Rows.Where(r => s.Contains(r.Id)).Select(r => Label(r.Lsx) + " " + Vn(r.Ngay)).ToList();
        Mutate(l => { l.RemoveAll(r => s.Contains(r.Id)); }, "Xóa lịch " + string.Join(", ", del));
    }

    /// <summary>Chuyển lịch sang ngày khác (ngày tương lai → Dự kiến; ngày đã qua → Đã xuất).</summary>
    public void Move(IEnumerable<string> ids, string ngay)
    {
        if (!IsIso(ngay)) throw new BusinessException("Ngày không hợp lệ.");
        var s = ids.ToHashSet();
        Mutate(l =>
        {
            foreach (var r in l.Where(r => s.Contains(r.Id)))
            {
                if (SameDayDup(l, r.Lsx, ngay, r.Id) is not null) throw new BusinessException($"{Label(r.Lsx)} đã có lịch ngày {Vn(ngay)}.");
                MoveRec(r, ngay, Now());
            }
        }, "Chuyển lịch sang ngày " + Vn(ngay));
    }
    private static void MoveRec(Lich r, string ngay, DateTime now)
    {
        r.Ngay = ngay; r.Cont = "";
        if (string.CompareOrdinal(ngay, Iso(now)) >= 0 && r.TrangThai == "ok") r.TrangThai = "plan";
    }

    public void SetStatus(IEnumerable<string> ids, string st)
    {
        if (!StLabel.ContainsKey(st)) return;
        var s = ids.ToHashSet();
        Mutate(l => { foreach (var r in l.Where(r => s.Contains(r.Id))) r.TrangThai = st; }, "Đổi trạng thái → " + StLabel[st]);
    }

    public void SetContSo(IEnumerable<string> ids, string cont)
    {
        var s = ids.ToHashSet(); var c = Regex.Replace(cont ?? "", @"\s+", "").ToUpperInvariant();
        Mutate(l => { foreach (var r in l.Where(r => s.Contains(r.Id))) r.ContSo = c; }, "Số cont " + c);
    }

    /// <summary>Đọc email «Thông tin xe» dán vào → số cont (+ xe / seal / tài xế để xem).</summary>
    public static (bool Ok, string Cont, Xe Xe, List<string> Found, string Error) ReadXeMail(string text)
    {
        var p = new Phieu(); var r = PhieuKhoCore.ApplyXeEmail(p, text);
        var cont = Regex.Replace(p.Xe.Cont, @"\s+", "").ToUpperInvariant();
        if (r.Found.Count == 0) return (false, "", p.Xe, r.Found, "Không thấy mục nào của email «Thông tin xe» (Họ tên tài xế, Số điện thoại, Số xe, Số cont, Số seal…).");
        if (cont.Length == 0) return (false, "", p.Xe, r.Found, "Email không có mục «Số cont». Đã đọc: " + string.Join(", ", r.Found) + ".");
        return (true, cont, p.Xe, r.Found, "");
    }

    private static string NormGio(string g)
    {
        var m = Regex.Match(g ?? "", @"(\d{1,2})\s*[:hH]\s*(\d{2})?");
        return m.Success && int.Parse(m.Groups[1].Value) < 24 ? int.Parse(m.Groups[1].Value).ToString("00") + ":" + (m.Groups[2].Success ? m.Groups[2].Value : "00") : "";
    }
    /// <summary>Ô LSX: "26.05.024" / "lsx 26.05.024" / "LPF LSX 26.07.019" → "LSX 26.05.024"; nhiều mã giữ "+".</summary>
    public static string NormLsxInput(string? v)
    {
        var t = (v ?? "").Trim(); if (t.Length == 0) return "";
        var codes = LsxRe.Matches(t).Select(m => Regex.Replace(m.Value, @"\s+", "").ToUpperInvariant()).Distinct().ToList();
        if (codes.Count == 0) return Regex.Replace(t, @"^.*\bLSX\s*[:\-]?\s*", "", RegexOptions.IgnoreCase).Trim() is { Length: > 0 } x ? WithLsx(x) : t;
        return "LSX " + string.Join(" + ", codes);
    }

    // ------------------------------------------------------------------ việc cần xử lý

    public void ViecAdd(string id, string t)
    {
        t = (t ?? "").Trim(); if (t.Length == 0) return; if (t.Length > 120) t = t[..120];
        Mutate(l => { if (l.FirstOrDefault(x => x.Id == id) is { } r) ViecPush(r, t); });
    }
    public void ViecSet(string id, string viecId, Action<Viec> fn)
        => Mutate(l => { if (l.FirstOrDefault(x => x.Id == id) is { } r) { var a = ViecOf(r); if (a.FirstOrDefault(v => v.I == viecId) is { } v) { fn(v); SetViec(r, a); } } });
    public void ViecTick(string id, string viecId, bool done) => ViecSet(id, viecId, v => { v.D = done ? 1 : 0; v.Dt = done ? Iso(Now()) : ""; });
    public void ViecDelete(string id, string viecId)
        => Mutate(l => { if (l.FirstOrDefault(x => x.Id == id) is { } r) { var a = ViecOf(r); a.RemoveAll(v => v.I == viecId); SetViec(r, a); } });
    /// <summary>Việc hay dùng (để gõ nhanh).</summary>
    public List<string> ViecSugs() => Rows.SelectMany(ViecOf).GroupBy(v => v.T.Trim()).OrderByDescending(g => g.Count()).Take(6).Select(g => g.Key).ToList();

    /// <summary>Việc cho LSX: đã có lịch (chưa xuất, ngày chưa qua) → gắn vào lịch; chưa có → chờ, tự chuyển vào khi thêm lịch đúng LSX.</summary>
    public string PendAdd(string lsx, string t)
    {
        RequireEdit();
        lsx = (lsx ?? "").Trim(); t = (t ?? "").Trim();
        if (Sq(lsx).Length == 0) throw new BusinessException("Nhập số LSX.");
        if (t.Length == 0) throw new BusinessException("Nhập việc cần xử lý.");
        if (PickRow(Rows, lsx, Now()) is { } tgt)
        {
            ViecAdd(tgt.Id, t);
            return $"{Label(tgt.Lsx)} đã có lịch ngày {Vn(tgt.Ngay)} — đã thêm việc vào lịch đó.";
        }
        lock (_lock)
        {
            var cur = ReadPend();
            if (!cur.Any(p => Sq(p.Lsx) == Sq(lsx) && string.Equals(p.T, t, StringComparison.OrdinalIgnoreCase)))
                cur.Add(new Pend("p" + B36(DateTimeOffset.UtcNow.ToUnixTimeMilliseconds()) + Guid.NewGuid().ToString("N")[..3], lsx, t, Iso(Now())));
            _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetPend] = PendSheet(cur) });
            Pending = cur;
        }
        Changed?.Invoke();
        return "Đã ghi việc cho " + Label(lsx) + " (chưa có lịch) — khi thêm lịch đúng LSX này, việc tự chuyển vào lịch.";
    }
    public void PendDelete(string pid)
    {
        RequireEdit();
        lock (_lock)
        {
            var cur = ReadPend(); cur.RemoveAll(p => p.Id == pid);
            _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetPend] = PendSheet(cur) });
            Pending = cur;
        }
        Changed?.Invoke();
    }

    // ------------------------------------------------------------------ dò Thành Phẩm Chính (Tồn kho An An › cột Hợp đồng)

    public sealed class LookupResult
    {
        public bool Found; public string Message = "";
        public string Khach = "", ThiTruong = "", MatHang = "", Size = "", ChiTiet = "", DataDate = "", NguonHd = "";
        public double TonKien, Kg; public int SoDong;
        public List<Dictionary<string, string>> Lines = new();
    }

    private AnAnData? _an; private DateTime _anAt;
    private AnAnData AnAn()
    {
        if (_an is null || (DateTime.Now - _anAt).TotalSeconds > 20) { _an = AnAnStore.Load(_src()); _anAt = DateTime.Now; }
        return _an;
    }
    public void ResetStockCache() => _an = null;

    private static readonly string[] LineCols = { "Mã hàng", "Tên hàng", "Size", "Đặc tính", "Hợp đồng", "Khách hàng", "Thị trường", "ĐVT", "Tồn cuối", "Trọng lượng", "Tồn cuối (NET)", "NSX", "Ngày SX" };
    private static string Sqs(string? v) => Regex.Replace(v ?? "", @"\s+", "").ToUpperInvariant();
    public static string LsxKeyOf(string? raw) => TroLy.TroLyChuY.LsxCmp(TroLy.TroLyChuY.LsxCodes(Regex.Replace(raw ?? "", @"^\s*LSX\s*[:\-]?\s*", "", RegexOptions.IgnoreCase)).FirstOrDefault() ?? Sqs(raw));

    /// <summary>Các dòng Thành Phẩm Chính có Hợp đồng = LSX (đúng chuỗi → cùng mã chuẩn hóa "26.9.028A" → chứa chuỗi).</summary>
    public static (List<Dictionary<string, string>> Lines, string Message) TpcLines(AnAnData d, string lsx)
    {
        if (!d.HasData) return (new(), "Tồn kho An An chưa có dữ liệu (chưa nạp Load Data).");
        var hd = d.Col("Hợp đồng"); if (hd < 0) return (new(), "Không thấy cột \"Hợp đồng\" trong Load Data.");
        var bare = Regex.Replace(lsx ?? "", @"^\s*LSX\s*[:\-]?\s*", "", RegexOptions.IgnoreCase).Trim();
        var baseRows = d.BaseRows("tpc");
        List<int> Find(string q)
        {
            var sq = Sqs(q); if (sq.Length == 0) return new();
            var h = baseRows.Where(i => Sqs(d.Rows[i][hd]) == sq).ToList();
            var qk = LsxKeyOf(q);
            if (h.Count == 0 && qk.Length > 0) h = baseRows.Where(i => LsxKeyOf(d.Rows[i][hd]) == qk).ToList();
            if (h.Count == 0) h = baseRows.Where(i => Sqs(d.Rows[i][hd]).Contains(sq)).ToList();
            return h;
        }
        var hits = Find(lsx ?? ""); if (hits.Count == 0 && bare.Length > 0) hits = Find(bare);
        if (hits.Count == 0)
        {
            var other = d.Rows.Count(r => Sqs(r[hd]) == Sqs(bare));
            return (new(), other > 0 ? $"Có {other} dòng Hợp đồng \"{bare}\" nhưng không thuộc bảng Thành Phẩm Chính." : $"Không thấy Hợp đồng \"{bare}\" trong bảng Thành Phẩm Chính.");
        }
        var cols = LineCols.Select(c => (c, i: c == "Tồn cuối (NET)" ? d.ColExact(c) : d.Col(c))).ToList();
        return (hits.Select(i => cols.ToDictionary(x => x.c, x => x.i >= 0 ? d.Rows[i][x.i].Trim() : "")).ToList(), "");
    }

    public LookupResult Lookup(string lsx)
    {
        var res = new LookupResult();
        AnAnData d;
        try { d = AnAn(); } catch (Exception e) { res.Message = "Không đọc được Tồn kho An An: " + e.Message; return res; }
        var (lines, msg) = TpcLines(d, lsx);
        if (lines.Count == 0) { res.Message = msg; return res; }
        static double KgOf(Dictionary<string, string> l) { var q = Num(l["Tồn cuối"]); var w = Num(l["Trọng lượng"]); return w > 0 ? q * w : Num(l["Tồn cuối (NET)"]); }
        string Uq(string c) => string.Join(" · ", lines.Select(l => l[c]).Where(x => x.Length > 0).Distinct());
        res.Found = true; res.Lines = lines;
        res.Khach = Uq("Khách hàng"); res.ThiTruong = Uq("Thị trường"); res.MatHang = Uq("Tên hàng"); res.Size = Uq("Size");
        res.TonKien = lines.Sum(l => Num(l["Tồn cuối"])); res.Kg = lines.Sum(KgOf); res.SoDong = lines.Count; res.DataDate = d.DataDate;
        res.NguonHd = string.Join(" | ", lines.Select(l => l["Hợp đồng"]).Distinct().Take(6)); if (res.NguonHd.Length > 300) res.NguonHd = res.NguonHd[..300];
        res.ChiTiet = new JsonArray(lines.Take(60).Select(l => (JsonNode)new JsonArray(l["Tên hàng"], l["Size"], l["Mã hàng"], Num(l["Tồn cuối"]), Math.Round(KgOf(l) * 100) / 100, l["NSX"].Length > 0 ? l["NSX"] : l["Ngày SX"])).ToArray()).ToJsonString(AnAnStore.Opt);
        return res;
    }

    private void Merge(Lich r, LookupResult p)
    {
        r.Khach = p.Khach; r.ThiTruong = p.ThiTruong; r.MatHang = p.MatHang; r.Size = p.Size; r.TonKien = p.TonKien; r.Kg = Math.Round(p.Kg * 1000) / 1000;
        r.ChiTiet = p.ChiTiet; r.DoLuc = Now().ToString("HH:mm:ss d/M/yyyy", CultureInfo.InvariantCulture); r.NguonHd = p.NguonHd; r.SoDong = p.SoDong; r.DataDate = p.DataDate;
    }

    /// <summary>Dò lại tồn cho các lịch (chưa xuất) — nạp Load Data mới thì số kiện / tấn trên lịch cập nhật theo.</summary>
    public int Rescan(IEnumerable<string>? ids = null)
    {
        ResetStockCache();
        var want = ids?.ToHashSet();
        var looks = Rows.Where(r => (want is null ? r.TrangThai != "ok" : want.Contains(r.Id))).Select(r => (r.Id, L: Lookup(r.LsxDo.Length > 0 ? r.LsxDo : r.Lsx))).Where(x => x.L.Found).ToList();
        if (looks.Count == 0) return 0;
        return Mutate(l => { var n = 0; foreach (var (id, lk) in looks) if (l.FirstOrDefault(x => x.Id == id) is { } r) { Merge(r, lk); n++; } return n; }, $"Dò lại tồn {looks.Count} lịch");
    }

    // ------------------------------------------------------------------ nhập nhanh

    public sealed record QuickResult(List<string> Added, List<string> Dup, List<string> NotFound, List<string> OtherDay)
    {
        /// <summary>1.90: lịch cũ của LSX đã chuyển sang ngày mới (thay vì thêm lịch trùng).</summary>
        public List<string> Moved { get; init; } = new();
    }

    /// <summary>Dòng nhập nhanh mà LSX đã có lịch chưa xuất ở ngày khác (hộp Nhập nhanh hỏi trước khi thêm).</summary>
    public List<(QuickRow Row, List<Lich> Other)> QuickConflicts(IEnumerable<QuickRow> list)
    {
        var cur = ReadAll().Where(Keep).ToList();
        return list.Where(q => IsIso(q.Ngay) && SameDayDup(cur, NormLsxInput(q.Lsx), q.Ngay) is null)
            .Select(q => (q, OpenOther(cur, NormLsxInput(q.Lsx), q.Ngay))).Where(x => x.Item2.Count > 0).ToList();
    }

    /// <summary>
    /// Nhập nhanh. <paramref name="moveOther"/> (1.90): LSX đã có ĐÚNG 1 lịch chưa xuất ở ngày khác → chuyển lịch đó sang ngày mới thay vì thêm lịch trùng
    /// (nhiều lịch → vẫn thêm và báo kiểm tra).
    /// </summary>
    public QuickResult AddQuick(IEnumerable<QuickRow> list, bool moveOther = false)
    {
        RequireEdit(); _session.Viec(PermKey + ".them");
        var baseMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
        var want = list.Where(q => IsIso(q.Ngay) && Sq(q.Lsx).Length > 0).GroupBy(q => q.Ngay + "|" + Sq(q.Lsx)).Select(g => g.First()).ToList();
        var fresh = new List<Lich>(); var notFound = new List<string>(); var i = 0;
        foreach (var w in want)
        {
            var r = new Lich { Id = NewId(i++), Ngay = w.Ngay, TrangThai = w.TrangThai, Lsx = NormLsxInput(w.Lsx), Cont = w.Grp.Length > 0 ? "q" + B36(baseMs) + w.Grp : "" };
            var lk = Lookup(r.Lsx); if (lk.Found) Merge(r, lk); else notFound.Add($"{Vn(r.Ngay)} · {r.Lsx}: {lk.Message}");
            fresh.Add(r);
        }
        var dup = new List<string>(); var other = new List<string>(); var added = new List<string>(); var moved = new List<string>();
        Mutate(l =>
        {
            var newIds = fresh.Select(x => x.Id).ToHashSet(); var used = new HashSet<string>();
            foreach (var r in fresh)
            {
                if (SameDayDup(l, r.Lsx, r.Ngay) is not null) { dup.Add(Vn(r.Ngay) + " · " + r.Lsx); continue; }
                if (moveOther && OpenOther(l.Where(Keep), r.Lsx, r.Ngay).Where(x => !newIds.Contains(x.Id) && !used.Contains(x.Id)).ToList() is { Count: 1 } one)
                {
                    var o1 = one[0]; var from = o1.Ngay; used.Add(o1.Id);
                    MoveRec(o1, r.Ngay, Now());
                    if (r.Cont.Length > 0) o1.Cont = r.Cont;
                    if (r.TrangThai != "plan") o1.TrangThai = r.TrangThai;
                    moved.Add($"{Label(o1.Lsx)}: {Vn(from)} → {Vn(r.Ngay)}");
                    continue;
                }
                var o = OpenOther(l.Where(Keep), r.Lsx, r.Ngay).Where(x => !newIds.Contains(x.Id)).Select(x => Vn(x.Ngay)).ToList();
                if (o.Count > 0) other.Add($"{r.Lsx} (thêm ngày {Vn(r.Ngay)}) đã có lịch ngày {string.Join(", ", o)} — kế hoạch đổi? Kiểm tra / chuyển lịch cũ.");
                l.Add(r); added.Add(Vn(r.Ngay) + " · " + r.Lsx + (r.Khach.Length > 0 ? " · " + r.Khach : ""));
            }
        }, $"Nhập nhanh {fresh.Count} lịch" + (moved.Count > 0 ? $" (chuyển {moved.Count} lịch cũ)" : ""));
        return new QuickResult(added, dup, notFound, other) { Moved = moved };
    }

    // ------------------------------------------------------------------ tạo List sản xuất / Phiếu xuất kho từ lịch

    /// <summary>
    /// Tạo List sản xuất từ TỒN KHO cho các LSX của lịch chưa có List (theo app cũ › buildFromStock): mỗi ngày sản xuất (dd/mm trong cột Hợp đồng "26.09.038-17/09")
    /// × mỗi size (cùng size khác mã hàng → cột riêng). Trả về thông báo.
    /// </summary>
    public List<string> CreateLists(IEnumerable<string> ids)
    {
        if (!CanPnx) throw new BusinessException("Tài khoản không có quyền sửa Phiếu xuất kho — không tạo được List.");
        var g = Group(ids); if (g.Count == 0) throw new BusinessException("Không còn lịch này.");
        var msgs = ListsFor(g, false, "tạo list nhanh");
        LoadPnx(); Changed?.Invoke();
        return msgs;
    }

    /// <summary>
    /// Tạo Phiếu xuất kho (xuất khẩu) cho nhóm LSX của lịch: điền LSX, ngày, khách, số cont; áp các List đã có (chưa có List thì tạo từ tồn kho trước).
    /// Đã có phiếu → không tạo lại, trả phiếu cũ.
    /// </summary>
    public (Phieu Phieu, bool Created, List<string> Notes) CreatePhieu(IEnumerable<string> ids) => CreatePhieu(ids, false);
    private (Phieu Phieu, bool Created, List<string> Notes) CreatePhieu(IEnumerable<string> ids, bool auto)
    {
        if (!CanPnx) throw new BusinessException("Tài khoản không có quyền sửa Phiếu xuất kho.");
        var g = Group(ids); if (g.Count == 0) throw new BusinessException("Không còn lịch này.");
        LoadPnx();
        if (PhieuOf(g) is { } old) return (old, false, new() { "Đã có phiếu " + (old.SoPhieu.Length > 0 ? old.SoPhieu : "(chưa có số)") + " cho LSX này." });
        var notes = CreateLists(g.Select(z => z.Id));
        var pnx = _pnx(); pnx.Load();
        var codes = g.SelectMany(z => Codes(z.Lsx)).Distinct().ToList();
        var p = pnx.NewPhieu();
        p.Ngay = g[0].Ngay; p.Lsx = PhieuKhoCore.LsxJoin(codes); p.Khach = g.Select(z => z.Khach.Split(" · ")[0].Trim()).FirstOrDefault(x => x.Length > 0) ?? "";
        var cont = g.Select(z => z.ContSo).FirstOrDefault(x => x.Length > 0); if (cont is not null) p.Xe.Cont = cont;
        var first = true;
        foreach (var c in codes)
        {
            if (pnx.FindList(c) is not { } rec) { notes.Add($"LSX {c}: chưa có List — phiếu để trống phần hàng của LSX này."); continue; }
            var a = pnx.ApplyList(p, rec.Data, !first); first = false;
            notes.AddRange(a.Notes.Select(n => $"LSX {c}: {n}"));
        }
        PhieuKhoCore.RefreshNumbers(pnx.List, p);
        var tag = TagOf(g);
        PhieuKhoService.SetTag(p, tag);
        var saved = pnx.Save(p);
        try { pnx.LoadAutoLog(); foreach (var c in codes) pnx.LogAdd(c, "xuat_khau", tag, saved.Id, phieuNew: auto, ghiChu: auto ? "tự tạo theo lịch xuất" : "tạo phiếu nhanh"); pnx.SaveAutoLog(); } catch { /* nhật ký lỗi không chặn phiếu */ }
        // 1.122: thư «Thông tin xe» đến TRƯỚC khi có phiếu → điền luôn vào phiếu vừa tạo (trước chỉ chép số cont của lịch)
        if (CanPnx) notes.AddRange(ReplayXe(saved.Id));
        LoadPnx(); Changed?.Invoke();
        notes.Add("Đã tạo phiếu " + (saved.SoPhieu.Length > 0 ? saved.SoPhieu : "") + " — mở Phiếu xuất kho để kiểm tra rồi xuất Excel.");
        return (saved, true, notes);
    }

    // ---- List từ tồn kho (port phieu-nhap-xuat.js › hdParse / resolveYear / buildFromStock) ----

    public static (string Lsx, string Ddmm, string Ht)? HdParse(string? hd)
    {
        var t = hd ?? "";
        var m = Regex.Match(t, @"(\d{2}\.\d{1,2}\.\d{2,3}[A-Za-z]{0,2})\s*[-–—]\s*(\d{1,2})\s*[\/.]\s*(\d{1,2})([A-Za-z]{0,2})");
        if (m.Success) return (m.Groups[1].Value, m.Groups[2].Value.PadLeft(2, '0') + m.Groups[3].Value.PadLeft(2, '0'), m.Groups[4].Value.ToUpperInvariant());
        var n = Regex.Match(t, @"(?:^|[^A-Za-z0-9.])([A-Z][A-Z0-9]{1,11})\s*[-–—]\s*(\d{1,2})\s*[\/.]\s*(\d{1,2})([A-Za-z]{0,2})");
        return n.Success && n.Groups[1].Value is not ("OK" or "NA" or "TBD" or "XK" or "NK" or "LSX" or "CONT" or "HUY" or "HD")
            ? (n.Groups[1].Value, n.Groups[2].Value.PadLeft(2, '0') + n.Groups[3].Value.PadLeft(2, '0'), n.Groups[4].Value.ToUpperInvariant()) : null;
    }

    public static ListData ListFromStock(List<Dictionary<string, string>> lines, string lsx, DateTime refDt)
    {
        var want = Regex.Replace(lsx ?? "", @"\s+", "");
        var warn = new List<string>(); var cols = new List<(string Ck, string Base, bool NoSize, string Ma, string Ten)>();
        var perDate = new Dictionary<string, Dictionary<string, double>>(); var mksPer = new Dictionary<string, Dictionary<string, double>>(); var undated = new Dictionary<string, double>();
        var dvt = new HashSet<string>(); var khach = new List<string>();
        static string Loose(string s) => Regex.Replace(s.ToUpperInvariant(), "[^A-Z0-9]", "");
        static string ShortTen(string raw) { var s = Regex.Replace(raw ?? "", @"\s+", " ").Trim(); var i = Regex.Match(s, @"\s\(|,"); return (i.Success && i.Index > 0 ? s[..i.Index] : s).Trim(); }
        foreach (var l in lines)
        {
            var hp = HdParse(l.GetValueOrDefault("Hợp đồng"));
            if (hp is { } h && want.Length > 0 && TroLy.TroLyChuY.LsxCmp(h.Lsx) != TroLy.TroLyChuY.LsxCmp(Regex.Replace(want, "^LSX", "", RegexOptions.IgnoreCase))) continue;
            if (l.GetValueOrDefault("ĐVT") is { Length: > 0 } dv) dvt.Add(dv);
            var q = Num(l.GetValueOrDefault("Tồn cuối")); if (q == 0) continue;
            if (q < 0) { warn.Add($"Tồn kho có số ÂM ({q}) ở {l.GetValueOrDefault("Size")} — bỏ qua dòng này."); continue; }
            var size = l.GetValueOrDefault("Size") ?? ""; var ma = Regex.Replace(l.GetValueOrDefault("Mã hàng") ?? "", "^TPC-", "", RegexOptions.IgnoreCase).Trim();
            if (size.Length == 0 && ma.Length == 0) { warn.Add("Có dòng tồn kho không có Size lẫn Mã hàng — bỏ qua."); continue; }
            var ck = Loose(size) + "|" + ma.ToUpperInvariant();
            if (!cols.Any(c => c.Ck == ck)) cols.Add((ck, size.Length > 0 ? size : ma, size.Length == 0, ma, ShortTen(l.GetValueOrDefault("Tên hàng") ?? "")));
            if (l.GetValueOrDefault("Khách hàng") is { Length: > 0 } kh && !khach.Contains(kh)) khach.Add(kh);
            var mks = Regex.IsMatch(l.GetValueOrDefault("Đặc tính") ?? "", "MKS", RegexOptions.IgnoreCase);
            if (hp is { } h2 && DdmmOk(h2.Ddmm))
            {
                var k = h2.Ddmm + h2.Ht;
                (perDate.TryGetValue(k, out var o) ? o : perDate[k] = new())[ck] = (perDate[k].GetValueOrDefault(ck)) + q;
                if (mks) (mksPer.TryGetValue(k, out var mo) ? mo : mksPer[k] = new())[ck] = mksPer[k].GetValueOrDefault(ck) + q;
            }
            else undated[ck] = undated.GetValueOrDefault(ck) + q;
        }
        var cnt = cols.GroupBy(c => Loose(c.Base)).ToDictionary(g => g.Key, g => g.Count());
        string LabelOf((string Ck, string Base, bool NoSize, string Ma, string Ten) c) => cnt[Loose(c.Base)] > 1 && c.Ma.Length > 0 ? c.Base + " · " + c.Ma : c.Base;
        foreach (var (k, n) in cnt.Where(x => x.Value > 1)) warn.Add($"Size {cols.First(c => Loose(c.Base) == k).Base} có {n} mã hàng khác nhau — tách thành các cột riêng.");
        cols.Sort((a, b) => PhieuKhoCore.NaturalCmp(a.Base, b.Base) is var r && r != 0 ? r : string.CompareOrdinal(LabelOf(a), LabelOf(b)));
        var res = new ListData { Ok = false, Lsx = Regex.Replace(lsx ?? "", @"^\s*LSX\s*[:\-]?\s*", "", RegexOptions.IgnoreCase).Trim(), Khach = khach.FirstOrDefault() ?? "", Warnings = warn };
        res.Sizes = cols.Select(c => new ListSize { Size = LabelOf(c), Ten = c.Ten, Ma = c.Ma, NoSize = c.NoSize ? true : null }).ToList();
        foreach (var (k, per) in perDate)
        {
            var dd = int.Parse(k[..2]); var mm = int.Parse(k[2..4]);
            var y = refDt.Year; var cand = new DateTime(y, mm, Math.Min(dd, DateTime.DaysInMonth(y, mm)));
            if ((cand - refDt.Date).TotalDays > 31) y--;
            if (dd > DateTime.DaysInMonth(y, mm)) { foreach (var (ck, q) in per) undated[ck] = undated.GetValueOrDefault(ck) + q; warn.Add($"Ngày {k[..2]}/{k[2..4]} không có thật — chuyển vào dòng chưa rõ ngày."); continue; }
            var qty = new Dictionary<string, double>(); foreach (var c in cols) if (per.GetValueOrDefault(c.Ck) > 0) qty[LabelOf(c)] = per[c.Ck];
            var row = new ListRow { Date = $"{dd:00}.{mm:00}.{y}", Iso = $"{y}-{mm:00}-{dd:00}", Qty = qty, Total = qty.Values.Sum() };
            if (mksPer.TryGetValue(k, out var mq))
            {
                var m2 = new Dictionary<string, double>(); foreach (var c in cols) if (mq.GetValueOrDefault(c.Ck) > 0 && qty.ContainsKey(LabelOf(c))) m2[LabelOf(c)] = Math.Min(mq[c.Ck], qty[LabelOf(c)]);
                if (m2.Count > 0) { row.Mks = true; row.MksQty = m2; }
            }
            res.Rows.Add(row);
        }
        res.Rows.Sort((a, b) => string.CompareOrdinal(a.Iso, b.Iso));
        foreach (var c in cols) if (undated.GetValueOrDefault(c.Ck) > 0) res.Rows.Add(new ListRow { Qty = new() { [LabelOf(c)] = undated[c.Ck] }, Total = undated[c.Ck] });
        if (undated.Count > 0) warn.Add("Có hàng tồn không ghi ngày sản xuất trong cột Hợp đồng — để ở dòng chưa rõ ngày, điền ngày trong phiếu.");
        var kien = dvt.Count > 0 && dvt.All(x => Regex.IsMatch(x, "ki[eệ]n", RegexOptions.IgnoreCase));
        if (dvt.Count > 0 && !kien) warn.Add($"ĐVT tồn kho là “{string.Join(", ", dvt)}” (không phải kiện) — kiểm tra đơn vị trước khi xuất.");
        res.DonVi = kien ? "kiện" : "";
        res.Ok = res.Rows.Count > 0;
        return res;
        static bool DdmmOk(string ddmm) { var d = int.Parse(ddmm[..2]); var m = int.Parse(ddmm[2..4]); return m is >= 1 and <= 12 && d >= 1 && d <= DateTime.DaysInMonth(2024, m); }
    }

    /// <summary>
    /// 1.206: List tự tạo từ tồn kho luôn KHỚP tồn hiện tại — size / ngày / số kiện lấy theo tồn, size hết tồn bỏ khỏi List;
    /// Tên / Mã / Lô người dùng đã gán cho size trùng nhãn được giữ lại. Trả (số size đổi, số ô ngày × size đổi); (0, 0) = không có gì đổi.
    /// </summary>
    public static (int Sizes, int Cells) MergeFromStock(ListData old, ListData fresh)
    {
        static string Loose(string s) => Regex.Replace((s ?? "").ToUpperInvariant(), "[^A-Z0-9]", "");
        static string Sig(ListData d) => string.Join("|", d.Sizes.Select(z => Loose(z.Size))) + "#" + string.Join(";", d.Rows.OrderBy(r => r.Iso, StringComparer.Ordinal).ThenBy(r => r.Date, StringComparer.Ordinal)
            .Select(r => r.Iso + r.Date + ":" + string.Join(",", r.Qty.OrderBy(x => x.Key, StringComparer.Ordinal).Select(x => Loose(x.Key) + "=" + x.Value.ToString("0.###", CultureInfo.InvariantCulture)))));
        if (Sig(old) == Sig(fresh)) return (0, 0);
        var oldSizes = old.Sizes.Select(z => Loose(z.Size)).ToHashSet();
        var oldCells = old.Rows.SelectMany(r => r.Qty.Select(q => (r.Iso + r.Date, Loose(q.Key), q.Value))).ToHashSet();
        foreach (var z in fresh.Sizes)
            if (old.Sizes.FirstOrDefault(x => Loose(x.Size) == Loose(z.Size)) is { } o)
            {
                if (o.Ten.Length > 0) z.Ten = o.Ten; if (o.Ma.Length > 0) z.Ma = o.Ma; if (o.Lo.Length > 0) z.Lo = o.Lo;
            }
        var sizes = fresh.Sizes.Count(z => !oldSizes.Contains(Loose(z.Size))) + oldSizes.Count(k => !fresh.Sizes.Any(z => Loose(z.Size) == k));
        var cells = fresh.Rows.SelectMany(r => r.Qty.Select(q => (r.Iso + r.Date, Loose(q.Key), q.Value))).Count(c => !oldCells.Contains(c)) + oldCells.Count(c => !fresh.Rows.Any(r => r.Iso + r.Date == c.Item1 && r.Qty.Any(q => Loose(q.Key) == c.Item2 && q.Value == c.Item3)));
        old.Sizes = fresh.Sizes; old.Rows = fresh.Rows; old.DonVi = fresh.DonVi; old.Warnings = fresh.Warnings;
        if (sizes == 0 && cells == 0) cells = 1;
        return (sizes, cells);
    }

    // ------------------------------------------------------------------ List sản xuất: trạng thái (port phieu-nhap-xuat.js › lsxTrangThai)

    public sealed record ListInfo(PhieuKhoService.ListRec Rec, double? Ton, int Phieu, int LichN, int LichOk, string Mau, string Nhan, bool CanhBao);

    /// <summary>Trạng thái từng List: tồn còn (kiện) trong Thành Phẩm Chính · số phiếu xuất kho · lịch xuất đã xuất hết chưa.</summary>
    public List<ListInfo> ListInfos()
    {
        AnAnData? d = null; try { d = AnAn(); } catch { }
        Dictionary<string, double>? ton = null;
        if (d is { HasData: true } && d.Col("Hợp đồng") is var hd && hd >= 0)
        {
            ton = new(); var tc = d.Col("Tồn cuối"); var dv = d.Col("ĐVT");
            foreach (var i in d.BaseRows("tpc"))
            {
                var k = LsxKeyOf(d.Rows[i][hd]); if (k.Length == 0) continue;
                var unit = dv >= 0 ? d.Rows[i][dv] : "";
                if (unit.Length == 0 || Regex.IsMatch(unit, "ki[eệ]n|th[uù]ng|carton|ctn", RegexOptions.IgnoreCase)) ton[k] = ton.GetValueOrDefault(k) + Num(tc >= 0 ? d.Rows[i][tc] : "");
            }
        }
        var o = new List<ListInfo>();
        foreach (var rec in Lists)
        {
            var k = LsxKeyOf(rec.Lsx);
            double? t = ton is null ? null : ton.GetValueOrDefault(k);
            var np = Phieus.Count(p => PhieuKhoCore.LsxList(p.Lsx).Any(c => LsxKeyOf(c) == k));
            var lc = Rows.Where(r => Keys(r.Lsx).Any(c => LsxKeyOf(c) == k)).ToList();
            var dx = lc.Count > 0 && lc.All(r => r.TrangThai == "ok");
            var (mau, nhan) = TrangThai(t, np, dx);
            o.Add(new ListInfo(rec, t, np, lc.Count, lc.Count(r => r.TrangThai == "ok"), mau, nhan, mau is "bad" or "warn"));
        }
        return o;
    }

    public static (string Mau, string Nhan) TrangThai(double? ton, int np, bool dx)
    {
        string F(double n) => n.ToString("#,0.###", CultureInfo.InvariantCulture);
        if (ton is > 0 && dx) return ("bad", $"Đã xuất nhưng tồn vẫn còn {F(ton.Value)} kiện");
        if (ton is { } t && t <= 0)
            return np > 0 && dx ? ("ok", "Hoàn tất") : np > 0 ? ("warn", "Hết tồn, lịch chưa xác nhận đã xuất") : dx ? ("warn", "Hết tồn, chưa có phiếu xuất kho") : ("warn", "Hết tồn, chưa có phiếu / lịch xuất");
        if (ton is not null) return np > 0 ? ("wait", "Chờ xuất") : ("info", "Chưa có phiếu xuất kho");
        return ("info", dx ? (np > 0 ? "Đã xuất (chưa theo dõi tồn)" : "Đã xuất, chưa có phiếu") : (np > 0 ? "Đã có phiếu xuất kho" : "Chưa có phiếu xuất kho"));
    }

    /// <summary>
    /// QUÉT TỒN KHO cho List sản xuất: LSX còn tồn trong Thành Phẩm Chính mà CHƯA có List → tự tạo List từ tồn kho. Trả số List đã tạo + danh sách.
    /// </summary>
    public (int Created, List<string> Codes, string Message) ScanStockLists()
    {
        if (!CanPnx) throw new BusinessException("Tài khoản không có quyền sửa Phiếu xuất kho.");
        ResetStockCache(); var d = AnAn();
        if (!d.HasData) return (0, new(), "Tồn kho An An chưa có dữ liệu — bỏ qua lần quét này, giữ nguyên số liệu cũ.");
        var hd = d.Col("Hợp đồng"); if (hd < 0) return (0, new(), "Không thấy cột \"Hợp đồng\" trong Load Data.");
        var pnx = _pnx(); pnx.Load();
        var have = pnx.Lists.Select(l => LsxKeyOf(l.Lsx)).ToHashSet();
        var tc = d.Col("Tồn cuối");
        // 1.205: List tự tạo từ tồn kho (nguồn "(tồn kho)") mà tồn có thêm size / ngày mới → bổ sung vào List đã có
        var updated = new List<string>();
        foreach (var rec in pnx.Lists.Where(l => l.File == "(tồn kho)").ToList())
        {
            var (ln, _) = TpcLines(d, rec.Lsx); if (ln.Count == 0) continue;
            var fresh = ListFromStock(ln, rec.Lsx, Now()); if (!fresh.Ok) continue;
            var (ns, nc) = MergeFromStock(rec.Data, fresh);
            if (nc == 0 && ns == 0) continue;
            pnx.SaveListData(rec.Data, "(tồn kho)"); updated.Add($"{rec.Lsx} (size ±{ns}, ô ±{nc})");
        }
        var codes = d.BaseRows("tpc").Select(i => (Raw: d.Rows[i][hd], Q: Num(tc >= 0 ? d.Rows[i][tc] : "")))
            .Select(x => (Code: TroLy.TroLyChuY.LsxCodes(x.Raw).FirstOrDefault() ?? "", x.Q)).Where(x => x.Code.Length > 0)
            .GroupBy(x => TroLy.TroLyChuY.LsxCmp(x.Code)).Where(g => g.Sum(x => x.Q) > 0 && !have.Contains(g.Key)).Select(g => g.First().Code).ToList();
        var made = new List<string>();
        foreach (var c in codes)
        {
            var (lines, _) = TpcLines(d, c); var ld = ListFromStock(lines, c, Now());
            if (!ld.Ok) continue;
            pnx.SaveListData(ld, "(tồn kho)"); made.Add(c);
        }
        LoadPnx(); Changed?.Invoke();
        if (updated.Count > 0)
        {
            var up = $"Đã cập nhật {updated.Count} List theo tồn hiện tại: {string.Join(", ", updated.Take(12))}{(updated.Count > 12 ? " …" : "")}.";
            return (made.Count + updated.Count, made.Concat(updated).ToList(), (made.Count > 0 ? $"Đã tạo {made.Count} List từ tồn kho: {string.Join(", ", made.Take(12))}.\n" : "") + up);
        }
        return (made.Count, made, made.Count > 0 ? $"Đã tạo {made.Count} List từ tồn kho: {string.Join(", ", made.Take(12))}{(made.Count > 12 ? " …" : "")}." : "Mọi LSX còn tồn đều đã có List.");
    }

    // ------------------------------------------------------------------ EMAIL → LỊCH

    public MailConfig MailCfg() => MailConfig.Load(_settings);
    public void SaveMailCfg(MailConfig c, string? newPass)
    {
        if (!CanMail) throw new BusinessException("Chỉ tài khoản Quản trị mới đổi được tài khoản Gmail.");
        if (newPass is { Length: > 0 }) c.PassEnc = Secret.Protect(Regex.Replace(newPass, @"\s+", ""));
        c.Save(_settings);
        _audit.Log(_session.Username, "Lịch xuất", "Đổi cài đặt email: " + c.Email);
    }

    /// <summary>Người gửi tin cậy (sheet LX_TuDong, dùng chung app cũ): thư của họ được tự xử lý; OnlyTrusted = chỉ hiện thư của họ.</summary>
    public (string Trust, bool OnlyTrusted) TrustCfg()
    {
        var a = Read(SheetTrust).OfType<JsonObject>().FirstOrDefault();
        return (S(a?["nguoi"]), S(a?["chiTin"]) != "0");
    }
    public void SaveTrust(string trust, bool only)
    {
        if (!CanMail) throw new BusinessException("Mục Email chỉ dành cho tài khoản Quản trị.");
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetTrust] = new JsonArray(new JsonObject { ["nguoi"] = trust.Trim(), ["chiTin"] = only ? "1" : "0" }) });
    }

    private static readonly JsonSerializerOptions EmJson = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    /// <summary>Thư đã nhận diện (chờ duyệt + đã xử lý) — sheet LX_EmailXuLy.</summary>
    public List<LichXuatEmail.Row> EmailRows()
    {
        var o = new List<LichXuatEmail.Row>();
        foreach (var r in Read(SheetEmail).OfType<JsonObject>())
        {
            try { if (JsonSerializer.Deserialize<LichXuatEmail.Row>(r.ToJsonString(), EmJson) is { Id.Length: > 0 } x) o.Add(x); } catch { }
        }
        return o;
    }
    private void SaveEmailRows(List<LichXuatEmail.Row> rows)
    {
        var now = Now();
        var keep = rows.Where(r => r.TrangThai.Length == 0 || (r.XuLyLuc ?? r.NhanLuc) > now.AddDays(-60)).OrderByDescending(r => r.NhanLuc).Take(800).ToList();
        _src().Write(Db, new Dictionary<string, JsonArray?> { [SheetEmail] = new JsonArray(keep.Select(r => JsonNode.Parse(JsonSerializer.Serialize(r, EmJson))).ToArray()) });
    }

    public sealed record ScanResult(int New, int Auto, int ContSet, int XeFilled, int Waiting, List<string> Notes)
    {
        /// <summary>Số thư nhận diện được (trước khi bỏ thư đã có) — 1.77.</summary>
        public int Recognized { get; init; }
    }

    /// <summary>
    /// Quét hộp thư: thư mới → đề xuất chờ duyệt. Thư «Thông tin xe» (không cần duyệt): ghi số cont vào lịch cùng LSX + điền thông tin xe vào phiếu xuất kho
    /// đã có (phiếu đã có thông tin xe thì không đè). Thư của người tin cậy, qua lưới an toàn (Guard) → tự áp vào lịch (hoàn tác được).
    /// Thư xe của người tin cậy nhận HÔM NAY mà lịch hôm nay chưa có LSX → tự tạo lịch hôm nay.
    /// </summary>
    public async Task<ScanResult> ScanEmailAsync(CancellationToken ct = default, Action<string>? progress = null)
    {
        if (!CanDuyetThu) throw new BusinessException(CanDuyetLoi);
        // 1.77: giới hạn 3 phút — trước đây hộp thư lớn khiến nút quét đứng ở "Đang đọc hộp thư…" không báo gì
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct);
        cts.CancelAfter(ScanTimeout);
        try { return await ScanCoreAsync(cts.Token, progress); }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested)
        { throw SetMailStatus(new BusinessException($"Quá {ScanTimeout.TotalMinutes:0} phút chưa đọc xong hộp thư — điền ô «Chỉ nhận thư từ» (lọc ngay trên Gmail) hoặc giảm số ngày đọc, rồi quét lại.")); }
    }
    public TimeSpan ScanTimeout { get; set; } = TimeSpan.FromMinutes(3);

    /// <summary>Trạng thái kết nối Gmail gần nhất (✓ / ✖ + giờ) — hiện ở đầu hộp Email (settings lx_mail_status).</summary>
    public string MailStatus => _settings.Get("lx_mail_status");
    private T SetMailStatus<T>(T e) where T : Exception { _settings.Set("lx_mail_status", $"✖ {Now():HH:mm dd/MM} · {e.Message}"); return e; }

    /// <summary>Nút "Kiểm tra kết nối": đăng nhập Gmail, mở thư mục, đếm thư — không tải nội dung, không ghi lịch.</summary>
    public async Task<string> CheckMailAsync(CancellationToken ct = default, Action<string>? progress = null)
    {
        if (!CanMail) throw new BusinessException("Mục Email chỉ dành cho tài khoản Quản trị.");
        if (Mail is not ImapMailSource imap) return "✓ (nguồn thư thử nghiệm)";
        imap.Progress = progress;
        using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(TimeSpan.FromMinutes(1));
        try
        {
            var msg = await imap.CheckAsync(MailCfg(), cts.Token);
            _settings.Set("lx_mail_status", $"{msg.Split(" · ")[0]} lúc {Now():HH:mm dd/MM}");
            return msg;
        }
        catch (OperationCanceledException) when (!ct.IsCancellationRequested) { throw SetMailStatus(new BusinessException("Quá 1 phút chưa kết nối được Gmail.")); }
        catch (BusinessException e) { throw SetMailStatus(e); }
        finally { imap.Progress = null; }
    }

    /// <summary>Quét thật (dùng chung cho quét tay của Quản trị và quét nền <see cref="StartAutoEmail"/>).</summary>
    private readonly SemaphoreSlim _scanGate = new(1, 1);
    private async Task<ScanResult> ScanCoreAsync(CancellationToken ct, Action<string>? progress = null)
    {
        await _scanGate.WaitAsync(ct);   // 1.184: quét nền / quét tay / quét khi tạo phiếu không chạy chồng nhau
        try { var r = await ScanCoreInnerAsync(ct, progress); _xeMail = null; return r; }
        finally { _scanGate.Release(); }
    }

    /// <summary>
    /// 1.184: bấm «Tạo phiếu xuất» → quét lại hộp thư trước (tối đa <paramref name="timeout"/>) để phiếu mới nhận ngay thông tin xe vừa đến.
    /// Chưa khai báo Gmail / không có quyền / lỗi mạng → bỏ qua, trả ghi chú (không chặn tạo phiếu).
    /// </summary>
    public async Task<string> RefreshMailForPhieuAsync(TimeSpan timeout, CancellationToken ct = default)
    {
        try
        {
            if (!CanAutoMail || !MailCfg().Ready) return "";
            using var cts = CancellationTokenSource.CreateLinkedTokenSource(ct); cts.CancelAfter(timeout);
            var r = await ScanCoreAsync(cts.Token);
            return r.New > 0 || r.XeFilled > 0 || r.ContSet > 0 ? $"Đã quét lại email: {r.New} thư mới." : "";
        }
        catch (OperationCanceledException) { return "Quét lại email chưa xong kịp — phiếu dùng thông tin xe đã nhận trước đó."; }
        catch (Exception e) { return "Chưa quét lại được email (" + e.Message + ") — phiếu dùng thông tin xe đã nhận trước đó."; }
    }

    private async Task<ScanResult> ScanCoreInnerAsync(CancellationToken ct, Action<string>? progress = null)
    {
        if (!CanAutoMail) throw new BusinessException("Tài khoản không có quyền sửa Lịch xuất.");
        var cfg = MailCfg();
        List<LichXuatEmail.Msg> msgs;
        if (Mail is ImapMailSource imap) { imap.Progress = progress; imap.Done = () => EmailRows().Where(r => r.TrangThai.Length > 0).Select(r => r.Id).ToHashSet(); }
        try { msgs = await Mail.FetchAsync(cfg, ct); }
        catch (BusinessException e) { throw SetMailStatus(e); }
        finally { if (Mail is ImapMailSource im) im.Progress = null; }
        var r = ProcessMessages(msgs, cfg);
        if (Mail is ImapMailSource st)
        {
            // số liệu từng bước — để biết thư bị loại ở đâu khi "quét không thấy thư"
            var (folder, found, down) = st.LastStats;
            r.Notes.Insert(0, $"Đọc «{folder}»: {found} thư về lịch xuất / thông tin xe trong {Math.Max(cfg.Days, 1)} ngày (Gmail tự lọc, tối đa {ImapMailSource.MaxMsgs} thư mới nhất)" + (cfg.AllowList.Count > 0 ? " từ người ở ô «Chỉ nhận thư từ»" : "") +
                $" · {down} thư thuộc chuỗi có LSX trên tiêu đề (dạng 26.11.020) · {r.Recognized} thư nhận diện được (tạo / đổi / hủy lịch / thông tin xe)." +
                (found > 0 && down == 0 ? " → Không thư nào có số LSX trên tiêu đề, nên không có gì để cập nhật lịch." : "") +
                (down > 0 && r.Recognized == 0 ? " → Có chuỗi thư có LSX nhưng tiêu đề thiếu từ khóa (xem ô «Từ khóa») hoặc nội dung không nói về kéo đóng / xuất hàng." : ""));
            _settings.Set("lx_mail_status", $"✓ Đã kết nối {cfg.Email} lúc {Now():HH:mm dd/MM} · {found} thư");
        }
        return r;
    }

    /// <summary>Xử lý thư đã đọc (tách khỏi IMAP để test).</summary>
    public ScanResult ProcessMessages(List<LichXuatEmail.Msg> msgs, MailConfig cfg) { lock (_emLock) return ProcessCore(msgs, cfg); }
    private ScanResult ProcessCore(List<LichXuatEmail.Msg> msgs, MailConfig cfg)
    {
        var now = Now();
        // 1.90: quét nền chạy lâu — lịch trong bộ nhớ có thể cũ (sửa tay ở máy khác / điện thoại) → đọc lại trước khi khớp LSX
        lock (_lock) Rows = ReadAll().Where(Keep).ToList();
        var built = LichXuatEmail.BuildRows(msgs, cfg.KeywordList, cfg.AllowList, cfg.Days, now);
        var store = EmailRows(); var known = store.Select(r => r.Id).ToHashSet();
        var fresh = built.Where(r => !known.Contains(r.Id)).ToList();
        var notes = new List<string>(); int auto = 0, contN = 0, xeN = 0;
        var (trust, _) = TrustCfg();

        // 1.477: chuỗi thư đã gán tay sang LSX đúng → thư mới của chuỗi theo LSX đó
        TheoChuoi(fresh, store);
        // 1) Thông tin xe → số cont + phiếu. 1.477: thử lại cả thư còn chờ (lịch của LSX vừa được thêm sau khi thư đến)
        var choLich = 0; var cuKhac = 0; var quetTruoc = LastScan;
        foreach (var x in fresh.Concat(store.Where(r => r.TrangThai.Length == 0 && r.NhanLuc >= now.AddDays(-14))).Where(r => r.HanhDong == "xe" && !r.CanGan && !r.KhongChac).OrderBy(r => r.NhanLuc).ToList())   // 1.411: thư xe không có LSX trên tiêu đề → chờ chọn lịch (GanXe)
        {
            var (c, p, ok) = TuApXe(x, now, quetTruoc);
            contN += c; xeN += p; if (!ok) { if (x.CanCu == CuKhacSo) cuKhac++; else choLich++; }
        }
        if (cuKhac > 0) notes.Add($"{cuKhac} thư «Thông tin xe» cũ có số khác với lịch / phiếu đang ghi — xem ở tab «Chờ duyệt».");
        if (fresh.Count(r => r.KhongChac && !r.CanGan) is > 0 and var kc) notes.Add($"{kc} thư «Thông tin xe» viết khác mẫu, chưa chắc đọc đúng — xem rồi gán ở tab «Chờ duyệt» hoặc nút «✉ Cont» của lịch.");
        if (choLich > 0) notes.Add($"{choLich} thư «Thông tin xe» có số LSX không khớp lịch nào quanh ngày nhận thư (có thể ghi nhầm LSX) — chọn lịch đúng ở tab «Chờ duyệt» hoặc nút «✉ Cont» của lịch.");
        // 1.122: thư người tin cậy CÒN CHỜ (lượt trước chưa qua lưới an toàn, vd LSX chưa có lịch) cũng thử lại mỗi lượt quét như app cũ (emAuto chạy trên mọi thư chờ)
        var cutoffAuto = now.AddDays(-Math.Max(cfg.Days, 1));
        var pendTrusted = store.Where(r => r.TrangThai.Length == 0 && r.NhanLuc >= cutoffAuto).ToList();
        // 2) Thư của người tin cậy qua lưới an toàn → tự áp. 1.216: CHỈ thư nhận TRONG NGÀY — qua ngày hết hiệu lực tự động (còn ở Chờ duyệt để duyệt tay),
        //    tránh việc người dùng sửa tay lịch rồi lượt quét sau áp lại thư cũ đè lên
        if (cfg.Auto && trust.Length > 0 && CanEdit)
            foreach (var r in fresh.Concat(pendTrusted).Where(r => r.HanhDong is "tao" or "doi" or "huy" && LichXuatEmail.Trusted(r.NguoiGui, trust) && r.NhanLuc.Date == now.Date).OrderBy(r => r.NhanLuc))
            {
                if (LichXuatEmail.Guard(r, Rows, now).Length > 0) continue;
                try { var msg = ApplyEmail(r, r.Ngay, r.Gio); r.TrangThai = "Đã duyệt"; r.XuLyLuc = now; r.TuDong = true; r.KetQua = "[Tự động · người tin cậy] " + msg; auto++; notes.Add($"{r.HanhDongTen} · {r.Lsx}: {msg}"); }
                catch (Exception e) { r.KetQua = "Chưa tự xử lý được: " + e.Message; break; }
            }
        // 3) thư xe đã nhận trước khi có phiếu → áp vào phiếu xuất khẩu chưa có thông tin xe (phiếu tạo tay / tạo lại sau khi thư đến)
        if (CanPnx) foreach (var n in ReplayXe(null, store.Concat(fresh))) { notes.Add(n); xeN++; }
        var gan = fresh.Count(r => r.CanGan);
        if (gan > 0) notes.Add($"{gan} thư «Thông tin xe» không có số LSX trên tiêu đề — chọn lịch rồi duyệt ở tab «Chờ duyệt».");
        store.AddRange(fresh);
        SaveEmailRows(store);
        _settings.Set("lx_mail_last", now.ToString("o", CultureInfo.InvariantCulture));
        var waiting = store.Count(r => r.TrangThai.Length == 0);
        _xeMail = null;
        return new ScanResult(fresh.Count, auto, contN, xeN, waiting, notes) { Recognized = built.Count };
    }

    public DateTime? LastScan => DateTime.TryParse(_settings.Get("lx_mail_last"), CultureInfo.InvariantCulture, DateTimeStyles.RoundtripKind, out var d) ? d : null;

    /// <summary>5 ô thông tin xe (không tính số cont — phiếu tạo từ lịch đã có cont của lịch) còn trống hết → phiếu chưa nhận thông tin xe.</summary>
    private static bool XeTrong(Phieu p) => new[] { p.Xe.TaiXe, p.Xe.Sdt, p.Xe.SoXe, p.Xe.Seal, p.Xe.Booking }.All(v => string.IsNullOrWhiteSpace(v));

    /// <summary>
    /// Áp 1 thư «Thông tin xe» vào phiếu xuất khẩu của LSX (như app cũ autoXeNow): <paramref name="targetId"/> = đúng phiếu đó, không thì phiếu ngày muộn nhất chứa LSX.
    /// Chỉ ghi các ô thư có ghi (thư sau thắng). Status: ok · same (không có gì mới) · empty (thư không đọc được mục nào) · no_phieu · error.
    /// </summary>
    private (string Status, string SoPhieu) XeToPhieu(List<string> codes, string text, string? targetId, DateTime at, XeUndo undo)
    {
        try
        {
            var pnx = _pnx(); pnx.Load(); var want = codes.Select(PhieuKhoCore.LsxNorm).ToHashSet();
            bool Mine(Phieu p) => p.Loai == "xuat_khau" && PhieuKhoCore.LsxList(p.Lsx).Any(c => want.Contains(PhieuKhoCore.LsxNorm(c)));
            var h = targetId is not null ? pnx.List.FirstOrDefault(p => p.Id == targetId && Mine(p)) : null;
            // 1.477: chỉ phiếu quanh ngày nhận thư — thư ghi nhầm LSX / LSX xuất nhiều chuyến không đè lên phiếu cũ
            h ??= pnx.List.Where(p => Mine(p) && GanNgay(p.Ngay, at)).OrderByDescending(p => p.Ngay, StringComparer.Ordinal).ThenByDescending(p => p.CapNhat, StringComparer.Ordinal).FirstOrDefault();
            if (h is null) return ("no_phieu", "");
            var c = PhieuKhoCore.Clone(h); var r = PhieuKhoCore.ApplyXeEmail(c, text);
            if (r.Found.Count == 0) return ("empty", h.SoPhieu);
            var doi = r.Xe.Where(kv => h.Xe.Get(kv.Key) != kv.Value).Select(kv => (kv.Key, Truoc: h.Xe.Get(kv.Key), Sau: kv.Value)).ToList();
            if (doi.Count == 0) return ("same", h.SoPhieu);
            pnx.Save(c, tay: false); LoadPnx();
            foreach (var (k, t, v) in doi) undo.GhiPhieu(h.Id, k, t, v);
            return ("ok", h.SoPhieu);
        }
        catch { return ("error", ""); }
    }

    /// <summary>
    /// 1.122 (như app cũ emXeReplay): thư «Thông tin xe» đã nhận (14 ngày) mà lúc đó chưa có phiếu → áp vào phiếu xuất khẩu chưa có thông tin xe của đúng LSX,
    /// theo thứ tự cũ → mới (thư mới nhất thắng). <paramref name="targetId"/> = chỉ phiếu đó (vừa tạo). Trả ghi chú từng phiếu đã điền.
    /// </summary>
    private List<string> ReplayXe(string? targetId, IEnumerable<LichXuatEmail.Row>? rows = null)
    {
        var notes = new List<string>();
        try
        {
            var cut = Now().AddDays(-14);
            var xe = (rows ?? EmailRows()).Where(r => r.HanhDong == "xe" && r.TrangThai == "Đã duyệt" && r.NhanLuc >= cut).GroupBy(r => r.Id).Select(g => g.First()).OrderBy(r => r.NhanLuc).ToList();
            if (xe.Count == 0) return notes;
            var pnx = _pnx(); pnx.Load();
            var targets = pnx.List.Where(p => p.Loai == "xuat_khau" && (targetId is null ? XeThieu(p) : p.Id == targetId)).ToList();
            foreach (var p in targets)
            {
                var mine = PhieuKhoCore.LsxList(p.Lsx).Select(PhieuKhoCore.LsxNorm).ToHashSet();
                // quét định kỳ (không chỉ định phiếu): chỉ thư nhận quanh ngày xuất của phiếu (± 3 ngày) — tránh điền xe của lần xuất này vào phiếu cũ cùng LSX
                bool Near(LichXuatEmail.Row x) => targetId is not null || (IsIso(p.Ngay) && Math.Abs((x.NhanLuc.Date - DateOf(p.Ngay)).TotalDays) <= 3);
                var its = xe.Where(x => Near(x) && LichXuatEmail.CodesOf(x.Lsx).Any(c => mine.Contains(PhieuKhoCore.LsxNorm(c)))).ToList();
                if (its.Count == 0) continue;
                var c = PhieuKhoCore.Clone(p); var n = 0;
                if (targetId is not null || XeTrong(p)) foreach (var x in its) n += PhieuKhoCore.ApplyXeEmail(c, x.GhiChu).Found.Count;
                else n = BuOTrong(c, its, pnx.List);   // 1.520: phiếu đã có một phần → chỉ điền ô còn trống
                if (n == 0 || new[] { "taiXe", "sdt", "soXe", "cont", "seal", "booking", "nhietDo" }.All(k => p.Xe.Get(k) == c.Xe.Get(k))) continue;
                pnx.Save(c, tay: false);
                notes.Add($"Đã điền thông tin xe vào phiếu {p.SoPhieu} ({p.Lsx}) từ email «Thông tin xe» đã nhận trước đó.");
            }
            if (notes.Count > 0) LoadPnx();
        }
        catch { /* không chặn quét / tạo phiếu */ }
        return notes;
    }

    /// <summary>Lựa chọn khi thư không chắc (LSX đã có lịch ngày khác / nhiều lịch): <see cref="ChoiceKeep"/> = thêm lịch mới, giữ cả hai;
    /// mã 1 lịch = chuyển lịch đó sang ngày thư.</summary>
    public const string ChoiceKeep = "keep";

    /// <summary>Kế hoạch áp thư (đọc bản lịch mới nhất) — hộp duyệt dùng để hỏi khi có mục <see cref="LichXuatEmail.PlanKind.Choose"/>.</summary>
    public List<LichXuatEmail.PlanItem> EmailPlan(LichXuatEmail.Row r, string ngay) => LichXuatEmail.Plan(r, ngay, ReadAll().Where(Keep));

    /// <summary>
    /// Áp 1 thư vào lịch, KHỚP THEO SỐ LSX (1.90 — lịch đã sửa tay ngày / giờ vẫn được nhận ra, không tạo trùng):
    /// tạo (LSX chưa có lịch) · đã có lịch đúng ngày → chỉ cập nhật giờ · đổi → chuyển lịch chưa xuất duy nhất của LSX (giữ giờ, ghi chú, việc, số cont sửa tay) ·
    /// không chắc (<see cref="LichXuatEmail.PlanKind.Choose"/>) → cần <paramref name="choice"/>: <see cref="ChoiceKeep"/> hoặc mã lịch muốn chuyển · hủy (xóa lịch ngày đó).
    /// </summary>
    public string ApplyEmail(LichXuatEmail.Row r, string ngay, string gio, string? choice = null)
    {
        var codes = LichXuatEmail.CodesOf(r.Lsx);
        if (codes.Count == 0) throw new BusinessException("Không đọc được LSX từ tiêu đề thư.");
        if (!IsIso(ngay)) throw new BusinessException("Chọn ngày trước khi duyệt.");
        gio = NormGio(gio);
        var keys = codes.Select(Sq).ToList();
        bool Mine(Lich x) => SharesLsx(x, keys);
        r.Undo = JsonSerializer.Serialize(ReadAll().Where(Mine).Select(x => x.ToJson().ToJsonString()).ToList());
        if (r.HanhDong == "huy")
        {
            var other = new List<string>(); var ghep = new List<string>();
            var del = Mutate(l =>
            {
                // chỉ xóa lịch mà MỌI số LSX trong ô đều thuộc thư hủy — lịch cont ghép với LSX khác giữ lại, báo kiểm tay
                var hit = l.Where(x => Mine(x) && x.Ngay == ngay).ToList();
                foreach (var x in hit.Where(x => !Keys(x.Lsx).All(keys.Contains))) ghep.Add(Label(x.Lsx));
                var n = l.RemoveAll(x => hit.Contains(x) && Keys(x.Lsx).All(keys.Contains));
                other.AddRange(l.Where(x => Mine(x) && x.Ngay != ngay).Select(x => Vn(x.Ngay)));
                return n;
            }, $"Email: hủy {r.Lsx} ngày {Vn(ngay)}");
            var msg = del > 0 ? $"Đã hủy {del} lịch ngày {Vn(ngay)}" : other.Count > 0 ? $"Không có lịch ngày {Vn(ngay)} (LSX đang ở ngày {string.Join(", ", other.Distinct())}) — giữ nguyên" : ghep.Count == 0 ? "Không có lịch nào để hủy" : "";
            if (ghep.Count > 0) msg += (msg.Length > 0 ? " · " : "") + $"{string.Join(", ", ghep)} ngày {Vn(ngay)} đang chung cont với LSX khác — giữ nguyên, kiểm tra tay";
            return msg;
        }
        // dựng sẵn lịch mới (dò Thành Phẩm Chính) cho mọi số LSX — chỉ dùng cho số nào cần thêm
        var baseMs = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds(); var i = 0;
        var st = string.CompareOrdinal(ngay, Iso(Now())) < 0 ? "ok" : "plan";
        var made = codes.ToDictionary(c => c, c =>
        {
            var x = new Lich { Id = NewId(i++), Ngay = ngay, Gio = gio, TrangThai = st, Lsx = WithLsx(c) };
            var lk = Lookup(x.Lsx); if (lk.Found) Merge(x, lk);
            return x;
        });
        var added = new List<string>(); var moved = new List<string>(); var same = new List<string>();
        Mutate(l =>
        {
            var plan = LichXuatEmail.Plan(r, ngay, l.Where(Keep));
            if (choice is null && plan.FirstOrDefault(p => p.Kind == LichXuatEmail.PlanKind.Choose) is { } q)
                throw new BusinessException($"LSX {q.Code} đã có lịch ngày {string.Join(", ", q.Cands.Select(x => Vn(x.Ngay)))} — chọn chuyển lịch cũ hay giữ cả hai.");
            var fresh = new List<Lich>(); var done = new HashSet<string>();
            foreach (var p in plan)
            {
                var kind = p.Kind; var tgt = p.Target;
                if (kind == LichXuatEmail.PlanKind.Choose)
                {
                    if (choice == ChoiceKeep) kind = LichXuatEmail.PlanKind.Add;
                    else { tgt = p.Cands.FirstOrDefault(x => x.Id == choice) ?? l.FirstOrDefault(x => x.Id == choice && Mine(x)) ?? throw new BusinessException("Lịch đã chọn không còn (máy khác vừa sửa?) — mở lại thư."); kind = LichXuatEmail.PlanKind.Move; }
                }
                switch (kind)
                {
                    case LichXuatEmail.PlanKind.SameDay: same.Add(p.Code); break;
                    case LichXuatEmail.PlanKind.Add: fresh.Add(made[p.Code]); added.Add(p.Code); break;
                    case LichXuatEmail.PlanKind.Move when tgt is not null:
                        if (!done.Add(tgt.Id)) { same.Add(p.Code); break; }   // cont ghép: 1 lịch chứa nhiều số LSX của thư → chuyển 1 lần
                        var from = tgt.Ngay;
                        if (SameDayDup(l, tgt.Lsx, ngay, tgt.Id) is not null) { moved.Add($"{p.Code}: đã có lịch ngày {Vn(ngay)}, giữ lịch ngày {Vn(from)}"); break; }
                        MoveRec(tgt, ngay, Now()); moved.Add($"{p.Code}: {Vn(from)} → {Vn(ngay)}");
                        break;
                }
            }
            if (fresh.Count > 1) { var g = "q" + B36(baseMs) + "M"; foreach (var x in fresh) x.Cont = g; }
            l.AddRange(fresh);
            if (gio.Length > 0) foreach (var x in l.Where(x => x.Ngay == ngay && Mine(x))) x.Gio = gio;
        }, $"Email: {r.HanhDongTen} {r.Lsx} → {Vn(ngay)}");
        return string.Join(" · ", new[]
        {
            added.Count > 0 ? $"Đã thêm {string.Join(", ", added)} ngày {Vn(ngay)}" + (choice == ChoiceKeep ? " (giữ cả lịch cũ)" : "") : "",
            string.Join("; ", moved),
            same.Count > 0 ? $"{string.Join(", ", same)}: giữ ngày {Vn(ngay)}" + (gio.Length > 0 ? ", giờ " + GioVn(gio) : "") + " — không thêm trùng" : "",
        }.Where(x => x.Length > 0));
    }

    /// <summary>Duyệt (áp vào lịch) hoặc bỏ qua 1 thư chờ duyệt. <paramref name="choice"/>: xem <see cref="ApplyEmail"/>.</summary>
    public string Decide(string id, bool approve, string? ngay = null, string? gio = null, string? choice = null)
    {
        if (!CanDuyetThu) throw new BusinessException(CanDuyetLoi);
        var store = EmailRows(); var r = store.FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không còn thư này.");
        if (r.TrangThai.Length > 0) throw new BusinessException("Thư này đã xử lý (" + r.TrangThai + ").");
        string msg;
        if (approve && r.HanhDong == "xe") throw new BusinessException("Thư «Thông tin xe»: chọn lịch rồi bấm «Gán & duyệt».");
        if (approve) { msg = ApplyEmail(r, ngay ?? r.Ngay, gio ?? r.Gio, choice); r.Ngay = ngay ?? r.Ngay; r.Gio = gio ?? r.Gio; r.TrangThai = "Đã duyệt"; }
        else { msg = "Đã bỏ qua thư " + r.Lsx; r.TrangThai = "Bỏ qua"; }
        r.XuLyLuc = Now(); r.KetQua = msg;
        SaveEmailRows(store);
        return msg;
    }

    /// <summary>1.411: 1 lựa chọn lịch cho thư «Thông tin xe» chưa gắn LSX. <see cref="Ids"/> = các lịch cùng cont (như thẻ Tổng quan).</summary>
    public sealed record XeLich(List<string> Ids, string Ngay, string Lsx, string Khach, string ContSo, string Ly, int Diem)
    {
        public string Nhan => $"{Vn(Ngay)} · {Label(Lsx)}" + (Khach.Length > 0 ? " · " + Khach : "") + (ContSo.Length > 0 ? " · cont " + ContSo : " · chưa có cont") + (Ly.Length > 0 ? "  ← " + Ly : "");
    }

    /// <summary>
    /// 1.411: lịch có thể nhận thư «Thông tin xe» chưa gắn LSX — lịch xuất ±7 ngày quanh ngày nhận thư, gần nhất trước.
    /// Đứng đầu (Diem cao) = lịch có số LSX ghi trong nội dung thư · LSX chỉ khác 1 ký tự với LSX trên thư (1.477) · có đúng số cont của thư · lịch chưa có cont ngày nhận thư.
    /// </summary>
    public List<XeLich> XeCandidates(LichXuatEmail.Row r)
    {
        var day = r.NhanLuc.Date; var rd = ReadXeMail(r.GhiChu);
        var goiY = LichXuatEmail.CodesOf(r.GoiY).Select(Sq).ToList();
        var o = new List<XeLich>();
        foreach (var g in ReadAll().Where(Keep).Where(x => IsIso(x.Ngay) && Math.Abs((DateOf(x.Ngay) - day).TotalDays) <= 7).GroupBy(ContKey))
        {
            var l = g.OrderBy(x => x.Id, StringComparer.Ordinal).ToList(); var f = l[0];
            var cont = l.Select(x => x.ContSo).FirstOrDefault(c => c.Length > 0) ?? "";
            string ly = ""; var d = 0;
            if (goiY.Count > 0 && l.Any(x => SharesLsx(x, goiY))) { ly = "LSX có trong nội dung thư"; d = 4; }
            else if (r.Lsx.Length > 0 && l.Any(x => SharesLsx(x, LichXuatEmail.CodesOf(r.Lsx).Select(Sq).ToList()))) { ly = "đúng LSX trên thư"; d = 4; }   // 1.512: thư chưa chắc đọc đúng
            else if (r.Lsx.Length > 0 && l.Any(x => LechLsx(r.Lsx, x.Lsx) == 1)) { ly = "gần giống LSX trên thư"; d = 3; }
            else if (rd.Ok && cont.Length > 0 && Regex.Replace(cont, @"\s+", "").Equals(rd.Cont, StringComparison.OrdinalIgnoreCase)) { ly = "trùng số cont"; d = 2; }
            else if (DateOf(f.Ngay) == day && cont.Length == 0 && f.TrangThai != "ok") { ly = "chưa có cont, đúng ngày nhận thư"; d = 1; }
            o.Add(new XeLich(l.Select(x => x.Id).ToList(), f.Ngay, string.Join(" + ", l.Select(x => x.Lsx).Distinct()), string.Join(", ", l.Select(x => x.Khach).Where(k => k.Length > 0).Distinct()), cont, ly, d));
        }
        return o.OrderByDescending(x => x.Diem).ThenBy(x => Math.Abs((DateOf(x.Ngay) - day).TotalDays)).ThenBy(x => x.Ngay, StringComparer.Ordinal).ThenBy(x => x.Lsx, StringComparer.Ordinal).ToList();
    }

    /// <summary>Hoàn tác 1 thư đã duyệt: bỏ lịch do lần duyệt tạo mới, trả lịch đã đổi về như cũ, thêm lại lịch đã hủy; thư về "Chờ duyệt".</summary>
    public string Undo(string id)
    {
        if (!CanDuyetThu) throw new BusinessException(CanDuyetLoi);
        var store = EmailRows(); var r = store.FirstOrDefault(x => x.Id == id) ?? throw new BusinessException("Không còn thư này.");
        if (CoTheHoanXe(r)) return HoanGanXe(id);
        var n = 0;
        if (r.TrangThai == "Đã duyệt" && r.HanhDong != "xe" && r.Undo.Length > 0)
        {
            var before = (JsonSerializer.Deserialize<List<string>>(r.Undo) ?? new()).Select(s => Lich.From(JsonNode.Parse(s)!.AsObject())).ToList();
            var ids = before.Select(b => b.Id).ToHashSet(); var keys = LichXuatEmail.CodesOf(r.Lsx).Select(Sq).ToList();
            n = Mutate(l =>
            {
                var k = l.RemoveAll(x => !ids.Contains(x.Id) && x.Ngay == r.Ngay && SharesLsx(x, keys));
                foreach (var b in before)
                {
                    var z = l.FirstOrDefault(x => x.Id == b.Id);
                    if (z is null) { l.Add(b); k++; }
                    else if (z.Ngay != b.Ngay || z.Gio != b.Gio || z.TrangThai != b.TrangThai) { z.Ngay = b.Ngay; z.Gio = b.Gio; z.TrangThai = b.TrangThai; z.Cont = b.Cont; k++; }
                }
                return k;
            }, "Email: hoàn tác " + r.Lsx);
        }
        r.TrangThai = ""; r.XuLyLuc = null; r.KetQua = ""; r.Undo = ""; r.TuDong = false;
        SaveEmailRows(store);
        return n > 0 ? $"Đã hoàn tác {n} lịch — thư về mục chờ duyệt." : "Thư đã về mục chờ duyệt.";
    }

    // ---- quét email tự động ----
    private CancellationTokenSource? _auto;
    public event Action<ScanResult>? EmailScanned;
    public event Action<string>? EmailError;
    public void StartAutoEmail()
    {
        StopAutoEmail();
        var cfg = MailCfg(); if (!cfg.Ready || !cfg.Auto || !CanAutoMail) return;
        var cts = _auto = new CancellationTokenSource();
        _ = Task.Run(async () =>
        {
            try
            {
                await Task.Delay(TimeSpan.FromSeconds(75), cts.Token);   // 1.287: không dồn với các việc nền khác lúc mới mở
                while (!cts.IsCancellationRequested)
                {
                    try
                    {
                        KhoLanh.Core.TroLy.Perf.Scope? pm = KhoLanh.Core.TroLy.Perf.Measure("Nền: quét email lịch xuất");
                        try
                        {
                            // 1.351: quét nền cũng có hạn chót như quét tay (trước không có → có lượt treo 250 giây, giữ khóa quét làm quét khi tạo phiếu phải chờ)
                            using var one = CancellationTokenSource.CreateLinkedTokenSource(cts.Token); one.CancelAfter(ScanTimeout);
                            try { var r = await ScanCoreAsync(one.Token); EmailScanned?.Invoke(r); }
                            finally { if (Mail is ImapMailSource im && im.LastTiming.Length > 0) pm.Detail = KhoLanh.Core.TroLy.Perf.TimingMark + im.LastTiming; }
                        }
                        finally { pm.Dispose(); }
                    }
                    catch (OperationCanceledException) when (!cts.IsCancellationRequested) { EmailError?.Invoke($"Quét email quá {ScanTimeout.TotalMinutes:0} phút chưa xong — bỏ lượt này, thử lại lượt sau."); }
                    catch (OperationCanceledException) { throw; }
                    catch (Exception e) { EmailError?.Invoke(e.Message); }
                    await Task.Delay(TimeSpan.FromMinutes(Math.Max(2, MailCfg().IntervalMin)), cts.Token);
                }
            }
            catch (OperationCanceledException) { }
        });
    }
    public void StopAutoEmail() { _auto?.Cancel(); _auto = null; }
}
