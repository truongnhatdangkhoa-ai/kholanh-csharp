using KhoLanh.Core.Data;
using KhoLanh.Core.Entry;
using KhoLanh.Core.TongHop;
using KhoLanh.Core.RaDong;
using KhoLanh.Core.DoiChieu;
using KhoLanh.Core.ViTri;
using KhoLanh.Core.TonKho;
using KhoLanh.Core.SoDo;
using KhoLanh.Core.KiemKe;
using KhoLanh.Core.KhangSinh;
using KhoLanh.Core.Lan;
using KhoLanh.Core.ChungTu;
using KhoLanh.Core.PhieuKho;
using KhoLanh.Core.PhieuXuat;
using KhoLanh.Core.Modules;
using KhoLanh.Core.Services;

namespace KhoLanh.Core;

/// <summary>Gom toàn bộ dịch vụ dùng chung một CSDL và một phiên đăng nhập.</summary>
public class AppServices
{
    public Database Db { get; }
    public Session Session { get; } = new();
    public AuditService Audit { get; }
    public SettingsService Settings { get; }
    public AuthService Auth { get; }
    public BackupService Backup { get; }
    public ModuleStore Modules { get; }
    public LegacyImporter Legacy { get; }
    public UpdateService Updates { get; }
    public AccountSyncService Accounts { get; internal set; }
    public LoginMemory Remember { get; }
    public LanService Lan { get; private set; }
    /// <summary>1.436: file Excel gốc của mọi lần nạp (lưu chung trên máy chủ).</summary>
    public KhoLanh.Core.NapGoc.NapGocService NapGoc { get; private set; } = null!;
    public DriveSyncService Drive { get; }
    /// <summary>1.489: máy chủ chép bản sao lên Supabase (database dự phòng, mặc định tắt).</summary>
    public KhoLanh.Core.DuPhong.DuPhongService DuPhong { get; }
    public EntryService Entry { get; }
    public TongHopService TongHop { get; }
    public RaDongService RaDong { get; }
    public DoiChieuService DoiChieu { get; }
    public ViTriService ViTri { get; }
    public AnAnService AnAn { get; }
    public KhoLanh.Core.TonKhoGui.GuiService Gui { get; }
    public KhoLanh.Core.Container3D.C3dService C3d { get; }
    public KhoLanh.Core.Scan.ScanStore Scan { get; }
    /// <summary>Lưu trữ cá nhân (ghi chú / tệp riêng từng tài khoản + sao lưu Google Drive cá nhân).</summary>
    public KhoLanh.Core.LuuTru.LuuTruService LuuTru { get; }
    public KhoLanh.Core.Scan.ScanNhanService ScanNhan { get; }
    /// <summary>Sao lưu database lên Google Drive cá nhân (đăng nhập Gmail) — Dữ liệu &amp; sao lưu › Sao lưu.</summary>
    public KhoLanh.Core.SaoLuu.DriveCaNhanService DriveCaNhan { get; }
    /// <summary>Chấm công (1.129): nạp file máy chấm công, tính giờ theo quy tắc kho, bảng công tháng.</summary>
    public KhoLanh.Core.ChamCong.ChamCongService ChamCong { get; }
    public KhoLanh.Core.HenGio.HenGioService HenGio { get; }
    public KhoLanh.Core.CongCu.CongCuFileService CongCuFiles { get; }
    public SoDoService SoDo { get; }
    public KiemKeService KiemKe { get; }
    /// <summary>1.438: Kiểm tra vị trí — KiemKeService + SoDoService riêng (không đụng màn hình Kiểm kê).</summary>
    public KhoLanh.Core.KiemTraViTri.KiemTraViTriService KiemTraViTri { get; }
    public KhangSinhService KhangSinh { get; }
    public PxhtService Pxht { get; }
    public ChungTuService ChungTu { get; }
    public PhieuKhoService PhieuKho { get; }
    public CargoService Cargo { get; }
    public KhoLanh.Core.TroLy.TroLyService TroLy { get; }
    /// <summary>1.179: mục Hệ thống chỉ máy chủ sửa + tình trạng dùng chung.</summary>
    public KhoLanh.Core.Lan.HeThongService HeThong { get; }
    public KhoLanh.Core.LichXuat.LichXuatService LichXuat { get; }
    public KhoLanh.Core.SoKho.SoKhoService SoKho { get; }
    public KhoLanh.Core.GiaCong.GiaCongService GiaCong { get; }
    /// <summary>1.423: trang Nhập / Xuất / Tồn của Gia công — cùng lõi Nhập liệu, database riêng «gia-cong-nxt», quyền Gia công.</summary>
    public EntryService GiaCongNhap { get; }
    /// <summary>1.461: trang Ghi chú kiểu Excel — cùng lõi Nhập liệu, database riêng «ghi-chu», chia sẻ theo từng trang.</summary>
    public EntryService GhiChu { get; }
    public KhoLanh.Core.DanhMuc.DanhMucService DanhMuc { get; }
    public KhoLanh.Core.CuoiKy.CkService CuoiKy { get; }
    public KhoLanh.Core.SoKho.VtbService Vtb { get; }
    /// <summary>Kết nối điện thoại (Google Sheet qua Apps Script Web App của app điện thoại).</summary>
    public PhoneWebApp Phone { get; }
    public GoogleSignIn Google { get; }
    /// <summary>Đồng bộ điện thoại cho mọi module (đẩy tồn + nhận phiếu).</summary>
    public PhoneSync.PhoneSyncService PhoneSync { get; }
    public PhoneSync.PhoneGateway PhoneGateway { get; }
    /// <summary>Tài khoản PC dùng trên điện thoại + quyền điện thoại riêng (1.76).</summary>
    public PhoneSync.PhoneAccounts PhoneAccounts { get; }
    /// <summary>1.325: ghim / ẩn module theo tài khoản, đi theo tài khoản sang mọi máy.</summary>
    public UserPrefs UserPrefs { get; }
    public BoCuc BoCuc { get; }

    /// <summary>1.143: câu báo khi cài đặt máy bị mất / được khôi phục lúc mở app (rỗng = bình thường).</summary>
    public string SettingsNotice { get; private set; } = "";

    /// <summary>1.145: Lưu trữ cá nhân và Sao lưu dùng CHUNG một đăng nhập Google (theo tài khoản phần mềm).</summary>
    public static void LinkGoogleLogin(KhoLanh.Core.LuuTru.LuuTruService luuTru, KhoLanh.Core.SaoLuu.DriveCaNhanService drive)
    {
        luuTru.SharedLogin = () => { try { var c = drive.RawConfig; return c.Linked ? (c.Email, c.Refresh) : null; } catch { return null; } };
        luuTru.ShareLogin = (mail, rt) => { try { if (mail.Length == 0) drive.DropLogin(); else drive.AdoptLogin(mail, rt); } catch { } };
        drive.SharedLogin = () => { try { var c = luuTru.RawConfig; return c.Linked ? (c.Email, c.Refresh) : null; } catch { return null; } };
        drive.ShareLogin = (mail, rt) => { try { if (mail.Length == 0) luuTru.DropLogin(); else luuTru.AdoptLogin(mail, rt); } catch { } };
    }

    public AppServices(string dbPath)
    {
        // 1.424: gom file phụ ở gốc thư mục dữ liệu vào thư mục theo loại (TRƯỚC khi mở database: bản chụp «truoc-chuan-hoa» ghi vào sao-luu/)
        try { KhoLanh.Core.Data.ThuMucDuLieu.ChuyenFileCu(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? "."); } catch { /* không chặn mở app */ }
        Db = new Database(dbPath);
        Db.Initialize();
        Db.DonDep(DateTime.Now);
        Audit = new AuditService(Db);
        try { Audit.PurgeNoise(); } catch { /* dọn nhật ký không được chặn mở app */ }
        Settings = new SettingsService(Db);
        // 1.143: cài đặt quan trọng (vai máy, khóa LAN…) bị xóa ngoài app (phần mềm dọn rác) → nạp lại từ file dự phòng TRƯỚC khi dựng LanService.
        var lost = Settings.LostWithoutBackup();
        var restored = Settings.RestoreFromMirror();
        if (restored.Count > 0 && SettingsService.Meaningful(restored))
            SettingsNotice = "Cài đặt của máy (" + string.Join(", ", restored.Take(6)) + (restored.Count > 6 ? "…" : "") + ") bị xóa ngoài app — đã tự khôi phục từ bản dự phòng. Nếu máy này là máy chủ, hãy kiểm tra lại ở Đồng bộ & sao lưu › Máy chủ.";
        else if (lost)
            SettingsNotice = "Cài đặt của máy (vai máy chủ / máy con, mạng LAN, kết nối) đã bị mất — thường do phần mềm dọn rác. Máy đang chạy như MÁY ĐƠN. Nếu đây là máy chủ: vào Đồng bộ & sao lưu › Máy chủ, đăng nhập Quản trị rồi bấm bật lại vai máy chủ; máy con: đăng nhập lại để tự nhận vai.";
        Settings.SaveMirror();
        Auth = new AuthService(Db, Session, Audit);
        Backup = new BackupService(Db, Session, Audit);
        Modules = new ModuleStore(Db, Session);
        Legacy = new LegacyImporter(Modules, Session);
        Updates = new UpdateService(Settings, Session);
        Accounts = new AccountSyncService(Db, Settings, Session, Audit);
        Auth.Sync = Accounts;
        Accounts.Updates = Updates;
        Remember = new LoginMemory(Settings);
        Lan = new LanService(Db, Modules, Settings, Session, Audit);
        Lan.PruneConflicts();   // dọn trùng sửa LAN cũ (mỗi mục giữ cả bảng dữ liệu — không dọn thì database phình)
        Legacy.Target = Lan;
        NapGoc = new KhoLanh.Core.NapGoc.NapGocService(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".", Session, () => Lan);
        Lan.GocHandler = NapGoc.Handle;
        Drive = new DriveSyncService(() => Lan, Settings);
        DuPhong = new KhoLanh.Core.DuPhong.DuPhongService(() => Lan, Modules, Settings, Session);
        DuPhong.Noi(Lan);
        Backup.IsRemote = () => Lan.Role == LanService.RoleRemote;
        Drive.MakeBackup = p => Backup.BackupTo(p);
        Backup.BeforeRestore = () => Settings.Xa();
        Backup.Guard = () => RestoreLock(Lan);
        Backup.AfterRestore = () => ReloadLan();   // máy vừa tách khỏi LAN: dừng phần LAN cũ (không nối lại máy chủ, không gửi sổ chờ)
        Entry = new EntryService(() => Lan, Session, Audit);
        TongHop = new TongHopService(() => Lan, Session, Audit, Settings);
        RaDong = new RaDongService(() => Lan, Session, Audit);
        ViTri = new ViTriService(() => Lan, Session, Audit);
        Gui = new KhoLanh.Core.TonKhoGui.GuiService(() => Lan, Session, Audit, Settings, new NapUndoStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".", "nap")));
        AnAn = new AnAnService(() => Lan, Session, Audit, Settings, new NapUndoStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".", "nap")));
        SoDo = new SoDoService(() => Lan, Session, Audit, Entry);
        ViTri.KienConv = (ma, sl) => SoDo.KienOfMa(ma, sl);   // 1.267: Số kiện ở phiếu xuất vị trí theo Quy cách Sơ đồ kho
        KiemKe = new KiemKeService(() => Lan, Session, Audit, Entry, new SoDoService(() => Lan, Session, Audit, Entry));
        KiemTraViTri = new KhoLanh.Core.KiemTraViTri.KiemTraViTriService(Session, Audit, new KiemKeService(() => Lan, Session, Audit, Entry, new SoDoService(() => Lan, Session, Audit, Entry)));
        KhangSinh = new KhangSinhService(() => Lan, Session, Audit);
        Pxht = new PxhtService(() => Lan, Session);
        C3d = new KhoLanh.Core.Container3D.C3dService(() => Lan, Session);
        Scan = new KhoLanh.Core.Scan.ScanStore(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".", "scan"), Session);
        LuuTru = new KhoLanh.Core.LuuTru.LuuTruService(Path.Combine(Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".", "luu-tru"), Session, Settings);
        ScanNhan = new KhoLanh.Core.Scan.ScanNhanService(LuuTru);
        DriveCaNhan = new KhoLanh.Core.SaoLuu.DriveCaNhanService(Settings, Session, Backup, () => Lan);
        ChamCong = new KhoLanh.Core.ChamCong.ChamCongService(() => Lan, Session, Audit);
        HenGio = new KhoLanh.Core.HenGio.HenGioService(Settings, Session, Audit);
        CongCuFiles = new KhoLanh.Core.CongCu.CongCuFileService(Settings, Session, LuuTru);
        PhieuKho = new PhieuKhoService(() => Lan, Session, Audit, new TongHopService(() => Lan, Session, Audit, Settings));
        Cargo = new CargoService(() => Lan, Session, Audit);
        ChungTu = new ChungTuService(() => Lan, Session, Audit, new TongHopService(() => Lan, Session, Audit, Settings));
        DoiChieu = new DoiChieuService(() => Lan, Session, Audit, Settings, Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".");
        SoKho = new KhoLanh.Core.SoKho.SoKhoService(() => Lan, Session, Audit);
        GiaCong = new KhoLanh.Core.GiaCong.GiaCongService(() => Lan, Session, Audit);
        GiaCongNhap = new EntryService(() => Lan, Session, Audit, KhoLanh.Core.GiaCong.GiaCongCore.DbNxt, KhoLanh.Core.GiaCong.GiaCongService.PermKey, "Gia công", new[] { EntryService.GiaCongTpl });
        GhiChu = new EntryService(() => Lan, Session, Audit, EntryService.GhiChuDb, EntryService.GhiChuPerm, "Ghi chú", new[] { EntryService.GhiChuTpl });
        DanhMuc = new KhoLanh.Core.DanhMuc.DanhMucService(() => Lan, Session, Audit, () => TongHop);
        CuoiKy = new KhoLanh.Core.CuoiKy.CkService(() => Lan, Session, Settings);
        Vtb = new KhoLanh.Core.SoKho.VtbService(() => Lan, Session, Audit);
        Phone = new PhoneWebApp(Settings);
        Accounts.Phone = Phone;   // 1.105: mã kết nối máy mang theo PC_TOKEN
        // 1.112: Client OAuth Google dùng chung qua Sheet chung — máy thiếu secret tự lấy về trước khi đăng nhập Gmail.
        DriveCaNhan.EnsureClient = ct => Accounts.SyncGoogleClientAsync(ct);
        // 1.121: máy đơn (không nối được máy chủ, không có thay đổi chờ gửi) tự dùng bản sao lưu Drive cá nhân của máy chủ nếu mới hơn
        Lan.OfflineSnapshot = (server, since, ct) => DriveCaNhan.NewerServerBackupAsync(server, since, ct);
        Lan.BeforeOfflineSnapshot = () =>
        {
            try { Backup.BackupTo(Path.Combine(Backup.AutoBackupFolder, $"truoc-tai-drive_{DateTime.Now:yyyy-MM-dd_HHmmss}.db")); } catch { }
        };
        LuuTru.EnsureClient = ct => Accounts.SyncGoogleClientAsync(ct);
        // 1.226: KHÔNG còn dùng chung đăng nhập — Gmail sao lưu của app và Gmail cá nhân (Lưu trữ cá nhân + Scan nhận từ điện thoại) là 2 tài khoản riêng.
        // (LinkGoogleLogin giữ lại cho ai cần nối 2 bên; test cũ vẫn dùng.)
        Google = new GoogleSignIn(Settings);
        PhoneSync = new PhoneSync.PhoneSyncService(this);
        // 1.434: điện thoại nối thẳng máy chủ (đường /dt sau đường hầm), máy chủ tắt thì điện thoại tự về Google Sheet
        PhoneGateway = new PhoneSync.PhoneGateway(this);
        PhoneSync.GatewayUrl = () => PhoneGateway.PublicUrl;
        KhoLanh.Core.Lan.LanHttpServer.Phone = (body, ip) => PhoneGateway.HandleAsync(body, ip);
        PhoneAccounts = new PhoneSync.PhoneAccounts(() => Lan, Session);
        UserPrefs = new UserPrefs(() => Lan, Settings);
        BoCuc = new BoCuc(UserPrefs);
        Auth.PasswordSeen = PhoneAccounts.RememberPassword;   // 1.76: tài khoản PC dùng chung trên điện thoại
        LichXuat = new KhoLanh.Core.LichXuat.LichXuatService(() => Lan, Session, Audit, Settings, () => new PhieuKhoService(() => Lan, Session, Audit, new TongHopService(() => Lan, Session, Audit, Settings)));
        LichXuat.DuocTuGhi = () => Lan.DuocTuGhi; LichXuat.DaCoBanMoi = () => Lan.DaCoBanMoi;   // 1.532
        // 1.121: đệm thư lịch xuất đã đọc cạnh database (lượt quét sau chỉ tải thư mới)
        if (LichXuat.Mail is KhoLanh.Core.LichXuat.ImapMailSource ims) ims.CachePath = KhoLanh.Core.Data.ThuMucDuLieu.HeThongFile(Path.GetDirectoryName(Path.GetFullPath(dbPath))!, "email-lich-xuat-dem.json");
        TroLy = new KhoLanh.Core.TroLy.TroLyService(Db, () => Lan, Session, Audit, Backup, () => Lan, Drive, Path.GetDirectoryName(Path.GetFullPath(dbPath)) ?? ".") { Settings = Settings };
        AnAn.DaDoiTon += () => { if (LichXuat.Auto) Task.Run(LichXuat.TheoTonMoi); };   // 1.525: nạp tồn mới → List sản xuất tự cập nhật (chạy nền)
        TroLy.LichXuat = () => LichXuat;   // 1.186: Trợ lý kiểm tra lịch xuất / email
        HeThong = new KhoLanh.Core.Lan.HeThongService(this);
    }

    /// <summary>Đọc lại vai LAN vừa đổi (phân vai theo tài khoản lúc đăng nhập): dừng phần LAN cũ, chạy phần LAN mới.</summary>
    /// <summary>
    /// 1.114: khóa khôi phục khi máy ĐANG nối máy chủ LAN (máy chủ đang làm chủ / máy con, dự phòng đang nối) — khôi phục lúc đó ảnh hưởng dữ liệu chung.
    /// Máy ngoài LAN (máy đơn, máy LAN đang không nối được máy chủ, máy xem từ xa qua Drive) → được, sau khi khôi phục tách ra dùng riêng.
    /// </summary>
    public static string? RestoreLock(LanService lan) =>
        lan.Enabled && lan.Role != LanService.RoleRemote && (lan.Serving || lan.Online || lan.Role == LanService.RoleServer)
            ? (lan.Serving || lan.Role == LanService.RoleServer
                ? "Máy này là MÁY CHỦ mạng LAN — khôi phục sẽ thay dữ liệu chung của mọi máy, nên bị khóa (muốn khôi phục: Quản trị «Tắt máy chủ trên máy này» trước)."
                : "Máy này đang nối máy chủ qua mạng LAN — khóa khôi phục để không ảnh hưởng dữ liệu chung.")
              + " Khôi phục được ở máy ngoài mạng LAN (máy đó tự tách ra dùng dữ liệu riêng)."
            : null;

    /// <summary>
    /// 1.121: bỏ Thư mục / Drive dùng chung — gọi MỘT lần lúc mở app, trước khi bật LAN (App.InitServices). Máy cũ còn cài Drive dùng chung tự chuyển
    /// (<see cref="DriveRetire"/>); máy khác không đổi gì. Trả câu báo (null = không có gì đổi).
    /// </summary>
    public string? RetireDriveSync()
    {
        try { return DriveRetire.Run(this)?.Message; }
        catch (Exception e) { return "Chưa bỏ được đồng bộ Drive dùng chung: " + e.Message; }
    }

    /// <summary>
    /// 1.131 (người dùng: "bỏ máy dự phòng, chỉ dùng 1 máy chính; máy chính tắt thì máy con làm riêng, máy chủ mở lại thì ghép lại") — gọi lúc mở app,
    /// trước khi bật LAN: máy còn vai dự phòng (kế hoạch cũ / cài tay) thành máy con. Đang tạm làm chủ lúc tắt app (`lan_serving` = 1) thì lần nối máy chủ
    /// tới tự gửi phần đã sửa lên để gộp (Demote, như máy chủ cũ). Trả câu báo (null = không đổi).
    /// </summary>
    public string? RetireStandby()
    {
        if (Settings.Get("lan_role") != LanService.RoleStandby) return null;
        Settings.Set("lan_role", LanService.RoleClient);
        ReloadLan(start: false);
        const string msg = "Đã bỏ vai máy dự phòng: máy này thành máy con (chỉ còn 1 máy chủ; máy chủ tắt thì máy con làm riêng, bật lại thì tự gộp).";
        try { Audit.Log(Session.Username, "Bỏ máy dự phòng LAN", msg); } catch { }
        return msg;
    }

    public void ReloadLan(bool start = true)
    {
        var old = Lan;
        int tick = old.TickMs; double speed = old.Speed;
        old.Dispose();
        Lan = new LanService(Db, Modules, Settings, Session, Audit)
        {
            TickMs = tick, Speed = speed, GocHandler = NapGoc.Handle,
            OfflineSnapshot = old.OfflineSnapshot, BeforeOfflineSnapshot = old.BeforeOfflineSnapshot,   // 1.490: trước đây đổi vai xong là mất 2 móc này tới lần mở app sau
        };
        DuPhong.Noi(Lan);
        Legacy.Target = Lan;
        if (start) Lan.Start();
    }
}
