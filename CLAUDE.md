# Kho Lạnh C# — hướng dẫn cho các phiên làm việc

App quản lý kho lạnh **viết lại bằng C#** (.NET 10, Avalonia, SQLite) từ app cũ Electron/JS `truongnhatdangkhoa-ai/kholanh-anan-pc`
(nếu có, clone ở `/home/user/kholanh-anan-pc`; mã giao diện cũ ở `app/html/js/`, lõi ở `app/core/`). Giao diện, chú thích, thông báo: **tiếng Việt**.

## Cấu trúc & quy ước
- `src/KhoLanh.Core/<Module>/` — lõi (hàm thuần + Service). Không phụ thuộc giao diện. Test ở `tests/KhoLanh.Core.Tests/`.
- `src/KhoLanh.App/Views/<Module>View.cs` — giao diện viết bằng code (không axaml), mẫu: `PxhtView.cs`, `TongQuanView.cs`, `ListSxView.cs`.
- Dữ liệu module: bảng `module_sheets` (db_key + sheet = mảng dòng JSON) **dùng chung tên database / sheet với app cũ** (vd `nxt-bot-sot` / `SoCai`).
  Đọc / ghi qua `Func<ISheetSource>` (= `LanService`, tự xử lý máy đơn / LAN / Drive). Ô JSON một dòng: `[{ "data": "__JSON__{...}" }]`.
- Đăng ký service ở `src/KhoLanh.Core/AppServices.cs`; menu ở `src/KhoLanh.App/MainWindow.axaml.cs` (`NavItem` + nhóm); quyền ở `src/KhoLanh.Core/Models/Permissions.cs`
  (`Perm.Items`; mục quyền mới mà tài khoản phân quyền riêng từ trước chưa có → thêm vào `Perm.MissingDefault` nếu cần bật sẵn).
- Mỗi lần xong một phần: `dotnet test tests/KhoLanh.Core.Tests -c Release` phải đạt hết; build `src/KhoLanh.App`; chụp màn hình bằng
  `dotnet run -c Release --project tools/Screenshots -- <thư mục>` (thêm cảnh chụp cho module mới ở cuối `tools/Screenshots/Program.cs`), chép ảnh cần thiết vào `docs/anh/`.
- Nâng `<Version>` trong `Directory.Build.props` mỗi bản; cập nhật bảng module trong `README.md`.
- Phát hành: PR từ nhánh làm việc vào `main` (đẩy thẳng `main` bị chặn ở môi trường cloud), gộp khi CI xanh (build + `tu-kiem-windows` chạy cập nhật thật) →
  workflow `.github/workflows/build.yml` đóng gói `KhoLanh.exe` (một file) và tạo Release `v<Version>`; app các máy tự cập nhật.
- Môi trường cloud chưa có .NET: `apt-get update && apt-get install -y dotnet-sdk-10.0` (từ 1.326: .NET 10 LTS, C# 13, Avalonia 11.3).

## Ghi chú kỹ thuật cần nhớ
- Đối chiếu với app cũ: chạy CHÍNH lõi JS cũ bằng node để sinh đáp án (`tests/KhoLanh.Core.Tests/Data/*-golden.gen.js` → `*.json`), test C# so từng giá trị.
- Màu: dùng `AppTheme.Brush("#...")` (tự đổi theo Sáng dịu / Tối), không `new SolidColorBrush(Color.Parse(..))`. Bộ màu "Băng sạch": chữ #1A2433, phụ #5D6B78, nhấn #1F6FD6, nền nhạt trạng thái ok #E3F4EA · cảnh báo #FFF2D6 · lỗi #FDE8E6 · thông tin #EEEBFC (chữ #1E7B4A / #9A5B00 / #B42318 / #5B4BC4); màu cũ được `AppTheme.Unify` tự quy về bộ này. Nút: thường / `primary` (1 nút / màn hình) / `ghost` / `danger`; nhãn trạng thái `Border.pill.ok|warn|bad|info|accent`; biểu tượng `Controls/Icon` (emoji đầu chữ nút được tự đổi). Menu (1.54 ngang 2 tầng, bỏ thanh bên): `MainWindow.BuildNav` (nhóm 1 mục = nút, nhóm nhiều mục = MenuFlyout chỉ có tên), `NavIcons` / `GroupIcons`, `SetBadge` (nhóm hiện tổng), `PageGroup` = "Nhóm ›". Cỡ chữ: `LayoutTransformControl` ở MainWindow + `Ui.ApplyZoom` cho hộp thoại.
- SDK mới: mảng `.Reverse()` lỗi → dùng `Enumerable.Reverse(...)`.
- Lưới: `SheetGrid` + `GridModel`; dòng Tổng / Đã chọn cố định đáy bảng (`TotalsBar`, cột cộng theo `Core/Grid/GridTotals.DefaultSum`, bật / tắt theo tên cột: settings `ui_sum_on` / `ui_sum_off`, `ShowTotals = false` để tắt); gợi ý khi gõ `SheetGrid.Suggest` + `SuggestionPicked` (Nhập liệu › cột Mã hàng dùng `Core/Entry/MaGoiY`); cột tính toán dùng `SheetGrid.Display`, giữ mã dòng bằng cột ẩn rộng 0 (xem `DanhMucMaView`).
- Exe một file: thư viện nạp từ chính file exe khi cần lần đầu → `AppUpdater.Warmup()` nạp sẵn lúc mở app; không thay exe khi còn cửa sổ KhoLanh khác chạy (`UpdateScript`).
- Cập nhật app (1.168): nút Cập nhật khi đã có bản tải sẵn → `MainWindow.CheckNewerThenApply` / `AppUpdater.UpgradeStagedAsync` hỏi GitHub thêm 1 lần (≤ 10 giây), có bản MỚI HƠN thì tải thay vào `KhoLanh.exe.moi` (qua `.tai`, chỉ thay sau khi kiểm SHA-256 → hủy giữa chừng không hỏng bản cũ) rồi áp dụng; lỗi mạng / bỏ qua → áp dụng bản đã tải. Mở app sau `--da-cap-nhat` KHÔNG hỏi GitHub trước đăng nhập (1.59) — việc hỏi chạy nền sau 20 giây khi cửa sổ chính mở.
- **TabControl + SelectionChanged (1.172)**: `SelectionChanged` là sự kiện NỔI BỌT — danh sách / ComboBox / tab con BÊN TRONG một TabControl làm handler `tabs.SelectionChanged` của tab cha chạy (hiểu nhầm là đổi tab). Handler nào dựng lại màn hình / gán `ItemsSource` thì dễ ném `InvalidOperationException: Cannot change source while update is in progress` (NXT Bột/Sốt › Phiếu nhập chọn phiếu). Luôn đặt `(_, e) => { if (!ReferenceEquals(e.Source, tabs)) return; … }`; kiểm bằng `SHOTS_ONLY=v251`.
- Lỗi chưa bắt: `Program.cs` (AppDomain / Task) + `App` (`Dispatcher.UIThread.UnhandledException` → ghi `logs/loi.log`, báo người dùng, KHÔNG sập app). Trợ lý hệ thống đọc lại log.
- Công cụ chụp màn hình chạy đủ mất > 10 phút: chạy nền, hoặc `SHOTS_ONLY=dm|ck|tools` để chụp riêng.
- Repo app cũ chỉ đọc; không chép token cố định trong `core/app-config` của app cũ.


## Quy tắc rút ra từ các bản đã phát hành (lỗi đã gặp — đừng lặp lại)
**Giao diện / Avalonia**
- Bảng có thao tác hàng loạt: lấy dòng bằng `SheetGrid.SelectedRows` / `PickedRows` (dòng đang bôi đen / đã tích, theo thứ tự đang thấy). KHÔNG dùng `Enumerable.Range(Selection.R1, Selection.Rows)` — khi bảng đang sắp xếp / lọc sẽ ra nhầm dòng.
- Không đọc control trong lambda truyền cho `Act` / `Ui.Busy` / `Task.Run` (lỗi «Call from invalid thread») — lấy giá trị trước, rồi mới chạy nền.
- Không dựng lại `Items` của ComboBox ngay trong `SelectionChanged` của chính nó (hoãn bằng `Dispatcher.Post`).
- Control dùng lại giữa các lần dựng (field) phải gỡ khỏi Panel cũ trước khi gắn lại («already has a visual parent»).
- `TextBlock.Text` mặc định null — kiểm trước khi gọi `.StartsWith` …
- Bảng có cột sửa được thì đừng gắn `DoubleTapped` mở trang khác cho mọi ô.
- Phần đáy trang đặt `Dock.Bottom` (không làm hỏng việc `MainWindow.AlignPageTabs` kéo tab lên hàng tên trang). View mới muốn tab lên hàng tên trang: TabControl là con của DockPanel gốc, phần Dock=Top phía trên tab ≤ 48 px.
- Trang giữ sẵn (bộ nhớ đệm `MainWindow._cache`): nghe sự kiện ở `AttachedToVisualTree` (`-=` rồi `+=`), không chỉ ở hàm dựng. Trang còn sửa dở thì cài `IUnsaved`.
- Cuộn: `ScrollViewer` con cần `StyleKeyOverride => typeof(ScrollViewer)`; mỗi bảng tối thiểu 8 dòng (`SheetGrid.MinRows`), trang thiếu chỗ thì cuộn dọc (`FillScroll`).
- Màn hình nhiều nút → nút ít dùng vào menu sổ xuống (`DoiChieuView.Menu`), 1 nút chính. Thanh công cụ dùng `Controls/ToolRow`; ô ít sửa dùng `InfoLine`.
- Cột số lượng (kiện, gói, bao…) hiển thị số nguyên, chỉ trọng lượng / net mới thập phân (`NumFmt`, `XlsxSoNguyen`); số hiển thị kiểu `1,500.00` (văn hóa mặc định đặt ở `Program.cs`).
- Màn hình nhỏ (1366×768): màn hình ≥ 2 bảng dữ liệu → tab con (`Ui.SubTabs`, `Ui.MasterDetail`).
- Hộp thoại: nút đóng ghi «Đóng» (không «Thôi»); xuất file KHÔNG tự mở — dùng `Ui.Exported(this, path)` (module Công cụ: `CongCuFiles.Exported` + `CongCuFiles.Tab`), không `OpenExternal`.

**Dữ liệu / file**
- Mở file Excel mới → `WorkbookIo.OpenXlsx` / `SheetText.Read`, không `new XLWorkbook(path)`; file thật mới → ẩn danh rồi thêm vào `NapFileHoiQuy359Tests`. Cột nạp đổi tên → `TonKho/CotNap` (không viết bộ nhận cột riêng).
- Nạp file KHÔNG đoán cột im lặng (1.378 sửa Rã đông: Net = «cột số đầu tiên», ngày = «cột đầu có chữ ngày»; NXT Bột: Loại lạ → loại mặc định): nhận theo tên + đồng nghĩa + `CotNap`, không chắc thì hộp xem trước «Cột đã nhận» cho chọn cột; mẫu `RaDongCot`, `SoKhoService.Doc`.
- Ghi Excel: `wb.SaveInPlace(path)` (giữ nguyên file trên đĩa), không `wb.SaveAs(path)`.
- Đừng `ToDictionary` theo Id dữ liệu người dùng khi không chắc duy nhất.
- Sao lưu / đồng bộ: nhật ký chỉ ghi thao tác đổi số liệu — việc tự động của hệ thống thêm vào `AuditService.NoisePrefix`, KHÔNG thêm thao tác đổi số liệu vào đó.
- Nạp file thay cả bảng (An An, Gửi, Tồn vị trí) — không cộng dồn; `sheet_history` chỉ giữ 3 bản / bảng.
- Cài đặt máy dùng khóa quan trọng thì thêm vào `SettingsService.MirrorPrefixes` (bản dự phòng chống mất khi dọn rác).

**Phát hành**
- Kiểm `git grep -n "^<<<<<<<"` trước khi đẩy; chỉ gộp PR khi cả 2 kiểm tra CI `success`. Nhiều luồng phát hành song song → kiểm `Version` của main NGAY trước khi gộp, đụng thì gộp main + đổi số.
- Test LAN chập chờn từng đỏ CI là lỗi thật (đã tìm ra 3 lỗi tranh chấp) — điều tra, đừng coi là nhiễu.
- Đo hiệu năng ở Linux không chứng minh được gì cho Windows (lỗi «đứng 1 s» là của SQLite Linux). Đừng áp sửa chỉ ảnh hưởng Windows nếu chưa đo được ở đó.
- Công cụ chụp: `SHOTS_ONLY=<khóa>` / `SHOTS_KEYS=<module>` chụp riêng; `SHOTS_ONLY=perf` / `perf2` đo hiệu năng (`PERF_STACK=1`, `KL_SQL_DIAG=1`, `KL_DEBUG_CACHE=1`); `SHOTS_ONLY=audit` / `small` rà toàn bộ màn hình.

## Các bản đã phát hành
Chi tiết từng bản: lịch sử commit / PR và bảng module trong `README.md` (bảng ghi từng bản dài từng ở file này đã được gỡ; xem bản cũ bằng `git log -p -- CLAUDE.md`). Mốc lớn:
- 1.25–1.65: các module nghiệp vụ (Trợ lý, Tổng quan + Lịch xuất, List sản xuất, NXT Bột/Sốt, Cuối kỳ, Vị Trí Bột, PDF & Excel, Tìm nhanh, đồng bộ điện thoại, Danh mục mã hàng, Kiểm kê…), giao diện «Băng sạch» (1.43–1.45), menu ngang 2 tầng (1.54).
- 1.82–1.105: Phiếu xuất kho theo tháng, mẫu chuẩn module (`ToolRow`), Kết nối / Đồng bộ & sao lưu, Trợ lý + Hiệu năng.
- 1.113–1.131: máy chủ từ xa (Cloudflare Tunnel), máy chủ tự động + bỏ Drive dùng chung, bỏ máy dự phòng, Chấm công.
- 1.136–1.141: hiệu năng (giữ trang theo database, chỉ mục), 1.143 chống mất vai máy chủ khi dọn rác.
- 1.288–1.305: Nhập liệu gộp vào Kiểm kê, chọn nhiều vùng, phím tắt kiểu Excel.
- 1.326: .NET 10, lưu bảng theo dòng (`RowStore`), trạng thái đồng bộ 5 mức, Màn hình kho. 1.329–1.347: bố cục theo tài khoản, LAN gửi theo dòng, Sắp xếp menu, Chờ xử lý (tạm gửi), Tồn kiểm kê + sổ xuất.
- 1.352–1.377: xuất một phần tự tách dòng, nạp file chuẩn hóa (`WorkbookIo`, `CotNap`, `DcxCols`), nút gọn toàn app, nạp file gốc theo ngày × loại (1.374), 1 LSX nhiều chuyến (1.375); 1.376 sửa test LAN chập chờn (`NoPatches`) để phát hành 1.361+. 1.377: Xuất kiểm (Đối chiếu hàng ngày) hàng nút 1 dòng ToolRow, sắp trang theo giờ tạo có tie-break mã trang.

- 1.404: bảng đồng bộ điện thoại **Kiểm kê** (`KK`, tab `KiemKe_Ton`, lõi `KiemKe/KkPhone` = Tồn kiểm kê của đợt), điện thoại ĐT 3.1 xem ở Tồn kho › Kiểm kê (chỉ xem). Code.gs ở repo điện thoại có lệnh `kiemKe` + mã kho `KK`.

- 1.406: **quy tắc phân bổ tự lập** (tab «Điều kiện lọc» ở Tồn kho An An / gửi, mặc định khóa): `TonKho/QuyTacPhanBo` (sheet `QuyTacPhanBo`), `AnAnData.BaseRows` = `DefaultRows` + quy tắc, `GuiData.GroupRows` = `DefaultGroupRows` + quy tắc, `PhanLoaiM1.Classify(..., rules)` cho Sơ đồ / Kiểm kê / Phiếu kho; quyền `dkpl`. Kiểm: `SHOTS_ONLY=dkpl406`.
- 1.408: cột điều kiện «Mã hàng · <tổ hợp> (ký tự …)» = đoạn ký tự của Mã hàng theo 10 tổ hợp Tổng hợp (`QuyTacPhanBo.SegCols`, `SegPred`, bảng `tong-hop/MaHoa` nạp vào `AnAnData.MaHoa` / `GuiData.MaHoa` / `PhanLoaiM1.Classify(..., maHoa)`); giá trị ký hiệu hoặc tên.
- 1.409: An An — quy tắc «Đưa vào» vẫn phải thỏa điều kiện mặc định của nhóm đích ở cột quy tắc KHÔNG nhắc tới (`AnAnData.RuleGate`, `PhanLoaiM1` `Matcher2`, `QuyTacPhanBo.RuleCols`); Kho gửi không áp (điều kiện nhóm gửi là chính danh tính nhóm).
- 1.410: **mã chuyển nhóm nhớ bền** thay chuyển tay theo số dòng: sheet `ChuyenMa` (An An khóa Mã + Đặc tính + Hợp đồng, Gửi Mã + Đặc tính + Số lô), `TonKho/ChuyenMa`, `AnAnData.Moved` (= ManualAssign cũ + mã chuyển, dùng thay ManualAssign khi phân loại), `GuiData.Moved()`, `PhanLoaiM1.MovedOf` cho Sơ đồ / Kiểm kê / Phiếu kho. Tab Điều kiện lọc ở CUỐI (An An index 6, Gửi 7), mục `DieuKienLocPanel.ChuyenId`.
- 1.411: thư «Thông tin xe» KHÔNG có LSX trên tiêu đề → Chờ duyệt «Chưa rõ LSX» + ô chọn lịch, «Gán & duyệt» (`Row.CanGan`, `LichXuatService.XeCandidates` / `GanXe`, `ImapMailSource.MaxOrphans`). Kiểm: `SHOTS_ONLY=xe411`.
- 1.418: quy tắc phân loại tách **điều kiện chính** (`Conds`, chế độ `Any`) + **điều kiện phụ** (`QuyTac.Phu`, `PhuAny` = «Một trong», mặc định «Tất cả»); JSON `phu` / `phuAny` (quy tắc cũ không có → không phụ). Mọi nơi thử quy tắc dùng `QuyTacPhanBo.Match`; `RuleCols` gồm cả cột phụ.

- 1.419: **nhóm phân loại tự thêm** (nút «Thêm nhóm mới…» ở Điều kiện lọc, An An + Kho gửi): `TonKho/NhomTuThem` (lưu `groups` trong ô JSON sheet `QuyTacPhanBo`, giữ danh sách đang dùng ở biến tĩnh — LUÔN ghi `QuyTacPhanBo.ToJson(rules, D.Nhom)` để không mất nhóm). `AnAnData.FilterModules/FilterOrder`, `GuiData.Groups/GroupOrder`, `PhanLoaiM1.Order` = có sẵn + tự thêm (dùng `BuiltIn…` khi cần đúng 8/6 nhóm gốc). Nhóm tự thêm không có điều kiện mặc định (không tham gia loại trừ của Thành Phẩm Tạm). Test đổi danh sách nhóm phải ở collection `NhomTuThem` (không song song).

- 1.424: **thư mục dữ liệu theo loại** (`Data/ThuMucDuLieu`): gốc chỉ còn `khodata.db` (+ `.cai-dat.json`, KHÔNG dời — cập nhật / máy con / nơi lưu trỏ vào nó); `he-thong/` (hieu-nang.db, tro-ly-state.json, email-lich-xuat-dem.json), `sao-luu/` (= SaoLuu cũ + truoc-chuan-hoa), `sao-luu/doi-chieu/` (= dcx-backup), `in/bang`, `in/chung-tu`, nạp `nap/<loại>/yyyy-MM-dd_HH-mm-ss_<mã>`. `AppServices` gọi `ChuyenFileCu` trước khi mở database (không ghi đè, khóa thì thử lần sau, nhật ký `logs/chuyen-thu-muc.log`). File mới của app → đặt vào thư mục theo loại, không ghi ở gốc.
- 1.425 → 1.427: nhóm tự thêm (An An) = **cụm Size riêng** trong Bảng Tổng Hợp HLSO (`AnAnData.HlsoGroupsAll` = 5 cụm tôm `HlsoGroups` + nhóm tự thêm, tiêu đề = tên viết hoa) — dùng cho `HlsoRows`, `DacTinhBreakdown` (đặc tính nhóm tự thêm có ở Đặc Tính để gộp), `HlsoGap`; «HLSO tự chọn» dùng `AnAnExport.HlsoExportIdsAll`. Chỗ cần đúng 5 loại tôm dùng `HlsoGroups`.

- 1.430: **nạp file chắc chắn hơn** (`TonKho/NapLuoi`: `Gop` ô gộp → mọi ô vùng gộp cùng giá trị, `DongTieuDe` tìm dòng tiêu đề, `Khop` = đúng tên → tên đã nhớ `CotNap` → đồng nghĩa): Nhập Excel Kiểm kê (`EntryService.ReadExcelDoc`, hộp `Controls/EntryNapCot`), Xuất kiểm (`XuatKiem.Want`, db alias `xuat-kiem`), Chứng từ, Chấm công, Tổng hợp Bảng 1 / nạp tổ hợp. Thiếu cột → `CotThieuException` / `Result.Headers` + `CotNapBox.Ask`. Không còn `new XLWorkbook(path|fs)` ngoài `WorkbookIo`. Kiểm `SHOTS_ONLY=nap430`.
- 1.431: tài khoản dùng chung tạo / sửa **trên điện thoại** (ĐT 3.2, Code.gs `tk.*`, tab TaiKhoan + PhanQuyen). `PhoneAccounts.BuildPlan`: dòng PhanQuyen do điện thoại ghi (`capNhat` ISO có «Z», `PhoneWrote`) mới hơn `Entry.SuaLuc` (mốc Quản trị PC đổi quyền điện thoại — `SaveRights` chỉ đóng mốc dòng thật sự đổi) / `HashLuc` → giữ phần điện thoại và trả `Plan.Adopt` → `PushAccountsAsync` gọi `PhoneAccounts.Adopt`. Tài khoản khóa ở PC vẫn «Tắt».
- 1.432: **thông báo điện thoại** (ĐT 3.3): `PhoneSync/PhoneNotify` dựng sự kiện `xe` (thư «Thông tin xe» ≤ 3 ngày) + `troly` (lỗi đỏ Mới / Tái phát) → `PhoneSyncService.PushNotifyAsync` gửi `pc.thongBao` mỗi lượt đẩy, chỉ khóa chưa gửi (settings `phone_tb_sent`). Lịch xuất / phiếu / tồn mới do Code.gs tự sinh. `PullAccountLogAsync`: tab NhatKyTaiKhoan (`pc.nhatKyTk`) → Nhật ký thao tác «Tài khoản (điện thoại): …» (mốc `phone_tk_log_at`).

- 1.434: **điện thoại nối thẳng máy chủ** (`PhoneSync/PhoneGateway`, đường `POST /dt` của `LanHttpServer` = cổng HTTP sau cloudflared, CORS *): nói đúng lệnh + dạng trả Code.gs (đọc bảng từ `PhoneSyncService.Build`, tài khoản = tab PhanQuyen đọc từ Sheet, sha256 tokenHash). Lệnh không làm / chưa sẵn sàng (chưa nhận phiếu Sheet lần đầu trong phiên) → `code: DT_SKIP` để điện thoại hỏi Sheet. `taoPhieu` → `ApplyDirect` trừ tồn ngay (dưới `Gate`), chép lên Sheet bằng Code.gs `pc.themPhieu` (hàng đợi settings `dt_mirror_queue`), `PushSoon`. Meta `dtGateway` = địa chỉ cổng (trống khi tắt `dt_gateway_on`). ĐT 3.4 ping 3 s, lỗi → Sheet 2 phút.
- 1.436: **lưu file Excel gốc mỗi lần nạp** (`NapGoc/NapGocStore` + `NapGocService`, lệnh LAN `goc` ở `LanService.Goc.cs`): kho ở máy giữ dữ liệu chung `<dữ liệu>/nap-goc/` (`tep/<sha256>` dùng chung theo nội dung, `nhat-ky.json`, `cai-dat.json` mặc định 45 ngày / 2 GB, dọn 6 giờ / lần). Máy con gửi `{a:"gui"}` (máy chủ ghi tên tài khoản thật, kiểm sha), mất mạng → hàng chờ `nap-goc/cho/` gửi lại mỗi 2 phút. Chỗ nạp gọi `NapGocService.Luu(path, db, ten, perm)` SAU khi nạp xong (đọc file ngay, gửi chạy nền, lỗi ghi `logs/nap-goc.log`, không chặn nạp). Xem / tải: `CanSee` theo `perm` của dòng; Quản trị xóa / đổi hạn. Giao diện `Views/NapGocView.cs` (menu `napgoc`, quyền mới «File đã nạp») + cột «File gốc» ở Lịch sử nạp An An / gửi (`NapGocService.Match` theo db + sha + giờ). `NapUndoStore` không chép `goc_*` nữa. Kiểm: `NapGoc436Tests`, `SHOTS_ONLY=napgoc`.
- 1.437: **Tài khoản một màn hình** (`Views/UsersView.cs` dựng bằng code, bỏ `UsersView.axaml`): trái danh sách (`ListButtons`, kiểu `Button.uitem` / `.sel`), phải đầu trang + `DetailTabs` 3 tab con. Quyền máy tính = `UsersView.LevelPicker` (kiểu `Border.lvbox` + `ToggleButton.lv.none/xem/xuat/sua` ở Styles.axaml), chấm vàng khi khác `Perm.Defaults(role)`; tắt quyền riêng → ô mờ, không bấm (không dùng IsEnabled). `IUnsaved`: `_dirty` (vai trò / quyền) + so ô chữ với giá trị đã lưu (`InfoChanged`, không bắt TextChanged vì đến muộn) + nháp điện thoại `_pDirty`. `UsersView.Phone.cs` theo tài khoản đang chọn, nháp giữ khi chuyển, «Lưu và đẩy» lưu hết. Khóa / Mở khóa ở đầu trang (ẩn với chính mình). Kiểm: `SHOTS_ONLY=taikhoan437`.
- 1.438: **Kiểm tra vị trí** (module `m9vt`, `KiemTraViTri/KiemTraViTriCore` + `KiemTraViTriService`, `Views/KiemTraViTriView.cs`): dùng `KiemKeCore.CompareVt` (theo ô, mã + lô chữ hoa; lô hiện lại đúng chữ file), chỉ dãy có ô đã đếm (`NCnt > 0`); ô dãy chưa đếm chỉ là nguồn cuối (`ChuaDem`), Z = nguồn thiếu theo kho; bỏ Thành phẩm chính (`SoDoService.TpcSet`). Ghép theo mã: cặp đúng số trước, rồi thừa lớn nhất lấy từ thiếu gần nhất (tầng → dãy → khu → Z cùng kho → kho). Phần thừa / thiếu còn lại = Lệch số lượng. Chỉ đọc, không ghi trang / phần mềm. `KiemKeService.LoadData()` nạp không kiểm quyền m9. Kiểm: `SHOTS_ONLY=ktvt438`, `KiemTraViTri438Tests`.
- 1.439: Kiểm tra vị trí **so theo tầng** (`Pos.TangKey`): gộp mã · lô của mọi ô trong tầng rồi mới tính chênh, nên đổi khoang cùng tầng không thành sai vị trí. `Part.Code` = ô nếu chỉ 1 ô liên quan, không thì tầng; `Part.Where` = nơi tính tổng (ghi chú «ở tầng …», cột Vị trí của Lệch số lượng). Cặp ghép cùng tầng (chỉ khác ghi lô) bỏ, tính là đúng.
- 1.444: bỏ gộp theo tầng của 1.439 (người dùng: chỉ cho lệch khoang, không gộp) — `KiemTraViTriCore` so từng ô như 1.438; cặp ghép bước 1 (đúng số, `exact` = cả 2 phần trọn vẹn) cùng `TangKey` (không Z / chưa đếm) thì bỏ, tính là đúng. Đổi khoang mà lệch số vẫn liệt kê.

- 1.445: «Thêm hàng nhập sau kiểm kê» có **ô Số lệnh** (`NhapSauKk.TimOf` → `Ghep(..., tim)`): dòng chỉ có nhờ gõ số lệnh = `Dong.Tim` (Ngày / Loại trống → `ThieuNgay`, không tích sẵn); popup lọc `_show` theo số lệnh đang tìm (giữ trong phiên `_soLast`). Ngày nhập của dòng thêm = mặc định trang (hôm nay) — người dùng sẽ đề xuất cách lấy ngày sau; chưa gộp vào «Chọn vị trí» F4 (người dùng chưa chốt). Kiểm: `SHOTS_ONLY=nhapsau445`.
- 1.446: **bỏ cửa sổ F6 «Thêm hàng nhập sau kiểm kê» + nạp file nhập** (EntryView.NhapSau.cs đã xóa; lõi đọc file `NhapSauKk.Doc/Merge/Load` còn giữ, không còn giao diện). Tìm số lệnh nằm trong popup F4 `SoDoPicker` (partial: EntryView.SoDo.cs + EntryView.SoDoTim.cs), chỉ khi `SoLenhOn` (trang kiểm kê, không Gia công); F6 = mở popup F4 với con trỏ ở ô Số lệnh. Lõi thuần `KiemKe/SoLenhChon` (Dongs / Codes / DayCounts / Lines / Rows / SplitTim / Info) dùng `NhapSauKk.Ghep(..., tim)` với phieus rỗng. Kiểu chọn «2. Danh sách vị trí» = SheetGrid chỉ xem + `RowChecks`, `RowLocked` (khu Z / đã thêm). Chống thêm trùng = `AddedOf` (Ghi chú «nhập sau KK · số lệnh») tính cả trang đang sửa chưa lưu. Kiểm: `SoLenhChon446Tests`, `SHOTS_ONLY=solenh446`.
- 1.447: **In chứng từ tự thu gọn** (`ChungTuService.PrintHtml`, script `fit()` + mảng `LV`; C# `Group.Gon` / `EstPagesBase` / `EstPages` / `Compacted` phải khớp): phiếu nhiều tờ thử lần lượt `--pt` 6 mm → `--pl` 7 mm → `.g-sign` → `.g-cell` → `zoom` .97….88 trên `.dn-in`, dừng khi bớt 1 tờ; đo bằng `getBoundingClientRect` (đúng cả khi zoom). Không đổi mẫu. Người dùng chốt co tối thiểu 88%; hộp «Thiết lập trang» chỉnh tay chưa làm (đề xuất). Kiểm: `Tu_thu_gon_phieu_chi_tran_it_447` (cần Chrome: `KL_PDF_BROWSER`).

## Còn mở
1. **Chưa thử trên Windows thật** (công cụ chụp chạy không màn hình): khay hệ thống khi máy chủ chạy ẩn (`ChayAn`), bôi đen chữ (`TextSelect`), các bản 1.363–1.375 (Đối chiếu hàng ngày, Lịch xuất nhiều chuyến).
2. Hiệu năng: nạp sẵn ngầm Tổng quan / Nhập liệu / Tồn kho; số liệu thật của máy người dùng (Trợ lý › Hiệu năng + `logs/cham.log`).
3. Lịch xuất nhiều chuyến: chưa có số «Chuyến n/m» + còn lại (phương án B, 1.375).
4. Menu chuột phải bảng (1.368): chưa làm thanh định dạng nổi, chiều cao dòng, hộp «Định dạng ô…» chung. Bảng nhập liệu: thứ tự cột theo tài khoản chưa làm; LAN chưa dùng rid dòng toàn cục.
5. Nhắc người dùng (chưa xác nhận): đổi mã cài Cloudflare tunnel (từng lộ trong ảnh chat); nạp lại file Tồn kho gửi + Tồn theo vị trí (dữ liệu nhân đôi do lỗi gộp LAN cũ, sửa ở 1.120).
6. Repo đang **công khai tạm** (để CI không tốn phí): không commit bí mật; giữ `KL_GH_TOKEN` + đường cập nhật dùng token.
7. Chưa làm từ app cũ: Kho dữ liệu cá nhân / Dọn rác (`core/kho-ca-nhan.js`, `core/don-rac.js`); cổng API HTTPS trên `KhoLanh.Server` cho điện thoại (điện thoại mới = repo `kholanh-csharp-mobile`, Google Sheet riêng).
