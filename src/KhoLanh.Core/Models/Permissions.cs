using System.Text.Json;

namespace KhoLanh.Core.Models;

/// <summary>
/// Phân quyền tới từng màn hình. Mỗi tài khoản có một mức cho từng mục: Không / Xem / Xem + xuất file / Sửa
/// (1.523: màn hình Tài khoản hiện thành Tắt / View / Full — xem <see cref="MucQuyen"/>).
/// Quản trị luôn có toàn quyền. Tài khoản chưa chỉnh riêng thì dùng mức mặc định theo vai trò.
/// </summary>
public static class Perm
{
    public const string None = "", View = "xem", Export = "xuat", Edit = "sua";

    /// <summary><paramref name="NhayCam"/> (1.482) = quyền nhạy cảm: chỉ tài khoản Quản trị thấy và cấp được; người được quyền «Tạo / sửa tài khoản» không thấy.</summary>
    public record Item(string Key, string Label, string Group, string[] Levels, string Hint, bool NhayCam = false, string Cha = "")
    {
        /// <summary>1.517: đây là một VIỆC bên trong màn hình <see cref="Cha"/> (không phải một màn hình).</summary>
        public bool LaViec => Cha.Length > 0;
    }

    /// <summary>
    /// 1.517 (người dùng 29/12/2026: «phân quyền cho cụ thể»): việc tách riêng trong mức cao nhất của một màn hình, khóa «màn hình.việc».
    /// Có mức cao nhất của màn hình thì được làm mọi việc, TRỪ việc bị bỏ tích. Tài khoản chưa có khóa này → theo mặc định vai trò (không ai mất quyền).
    /// </summary>
    private static Item V(string cha, string viec, string label, string hint = "") => new($"{cha}.{viec}", label, "", new[] { Edit }, hint, false, cha);

    /// <summary>
    /// 1.523 (người dùng duyệt mẫu 31/12/2026): màn hình Tài khoản chỉ còn Tắt / View / Full. «Xuất file» nằm trong View; ai ở Full mà không được
    /// xuất file thì bỏ việc «màn hình.file» (mục này tự có ở mọi màn hình có cả mức Xuất file lẫn Sửa). Ở View: tắt xuất file = mức «xem».
    /// </summary>
    public const string File = "file";
    public static string KhoaFile(string man) => $"{man}.{File}";

    /// <summary>1.482 — tên nhóm các quyền nhạy cảm trên màn hình Tài khoản, và 3 quyền tách ra từ bản này.</summary>
    public const string NhomNhayCam = "Nhạy cảm, chỉ Quản trị thấy", NhomChucNang = "Kiểm kê và chức năng", TroLy = "troly", GanXe = "lx.xe", XoaGoc = "napgoc.xoa", NoiLuu = "noiluu", DuyetThu = "lxduyet", XoaHet = "xoahet";

    public static readonly Item[] Items = Xep(new Item[]
    {
        new("lx", "Tổng quan · Lịch xuất", "Tổng quan", new[] { View, Edit }, "Full = thêm / sửa / xóa / chuyển lịch xuất, việc cần làm, số cont"),
        new("m6", "Nhập kiểm kê (Kiểm kê › Nhập kiểm kê)", NhomChucNang, new[] { View, Export, Edit }, "Full = tạo / sửa / xóa trang kiểm kê, lưu mẫu (cần thêm quyền Kiểm kê để mở)"),
        new("m1", "Tồn kho An An", "Tồn kho", new[] { View, Export, Edit }, "Full = nạp file, Đặc tính, chuyển mã"),
        new("m2", "Tồn kho gửi", "Tồn kho", new[] { View, Export, Edit }, "Full = nạp file, phiếu xuất, Đặc tính"),
        new("m7", "Tồn vị trí", "Tồn kho", new[] { View, Export, Edit }, "Full = nạp file, lập / sửa / xóa phiếu xuất"),
        new("m1vtb", "Vị Trí Bột", "Tồn kho", new[] { View, Edit }, "Xem tồn bột / sốt theo vị trí (đẩy từ NXT Bột/Sốt); Full = lập / hủy trừ / trừ lại / xóa phiếu xuất"),
        new("m3sk", "NXT Bột/Sốt (Sổ kho)", "Tồn kho", new[] { View, Export, Edit }, "Full = lập phiếu nhập / xuất / chuyển, chốt tồn, kiểm kê, định mức, nạp Excel, hoàn tác"),
        new("m8", "Sơ đồ kho", "Tồn kho", new[] { View, Export, Edit }, "Full = cấu hình kho, quy cách, lưu trữ phiếu in vị trí"),
        // 1.438: so vị trí kiểm kê thực tế với Tồn theo vị trí, liệt kê dòng sai vị trí để chuyển trên phần mềm kho (chỉ đọc).
        new("m9vt", "Kiểm tra vị trí", "Tồn kho", new[] { View, Export }, "Xem dòng sai vị trí / lệch số lượng giữa kiểm kê thực tế và Tồn theo vị trí; View gồm xuất Excel"),
        new("m13", "Phiếu xuất kho", "Tồn kho", new[] { View, Export, Edit }, "View gồm xuất Excel phiếu; Full = lập / sửa / xóa phiếu"),
        new("m4", "Báo cáo rã đông", NhomChucNang, new[] { View, Export, Edit }, "Full = nạp file, lưu số liệu theo ngày"),
        new("m5", "Đối chiếu hàng ngày (báo cáo hàng ngày)", NhomChucNang, new[] { View, Export, Edit }, "Full = ghi vào file Excel Kho đã liên kết"),
        new("m9", "Kiểm kê", NhomChucNang, new[] { View, Export, Edit }, "Nhập số liệu theo quyền Nhập liệu · Full = chọn trang kiểm kê, nạp nguồn dữ liệu, ghép mã, sửa mã, chốt kỳ"),
        new("m7ck", "Số liệu cuối kỳ (đối chiếu kế toán - kho)", NhomChucNang, new[] { View, Export, Edit }, "Full = nạp file, xác nhận nguyên nhân, sửa mã / điều chỉnh, hoàn tác, xóa dữ liệu kỳ"),
        new("m12", "In chứng từ kho", NhomChucNang, new[] { View, Export, Edit }, "View gồm in / xuất Excel phiếu; Full = nạp file, gộp / tách phiếu, người ký, bổ sung tên hàng"),
        new("m10", "Kết quả kháng sinh", NhomChucNang, new[] { View, Export, Edit }, "Full = nhập kết quả (theo lô, Excel), xóa dữ liệu, sửa quy định kháng sinh"),
        new("m24cc", "Chấm công", NhomChucNang, new[] { View, Export, Edit }, "Nạp file máy chấm công, sửa giờ / nhân viên / quy tắc tính giờ (Full); xem / xuất Excel bảng công tháng"),
        new("m25gc", "Gia công", NhomChucNang, new[] { View, Export, Edit }, "Full = lập / sửa / xóa phiếu nhập nguyên liệu, xả nguyên liệu, nhập thành phẩm, xuất khẩu; sửa định mức chuẩn theo LSX"),
        new("m3", "Tổng hợp", NhomChucNang, new[] { View, Export, Edit }, "Full = nạp file, sửa danh mục mã hóa, ánh xạ tên"),
        new("m3dm", "Danh mục mã hàng", NhomChucNang, new[] { View, Export, Edit }, "Full = thêm / sửa / xóa mã trong Danh sách mã hàng dùng chung (Tổng hợp), thêm mã đang dùng chưa có"),
        new("m14", "Container 3D", "Công cụ", new[] { View, Export, Edit }, "View gồm Excel / ảnh 3D; Full = lưu container, phương án, danh mục thùng"),
        new("m21", "Xử lý PDF & Excel", "Công cụ", new[] { Edit }, "Gộp / tách / xoay / đóng dấu PDF, ảnh ↔ PDF; gộp / tách / làm sạch Excel (chỉ tạo file mới)"),
        new("m22", "So sánh & Tra cứu bảng", "Công cụ", new[] { Edit }, "So 2 bảng Excel / CSV theo cột khóa (giống / khác / chỉ có ở A / B); kéo cột từ bảng B sang A kiểu VLOOKUP"),
        new("m15", "Scan tài liệu", "Công cụ", new[] { Edit }, "Quét ảnh / PDF thành bản in sạch; tài liệu lưu riêng từng tài khoản"),
        // 1.461: trang ghi chú kiểu Excel, chia sẻ theo từng trang (mọi người sửa / chỉ xem / chỉ mình tôi).
        new("ghichu", "Ghi chú", "Công cụ", new[] { View, Export, Edit }, "Trang ghi chú kiểu Excel dùng chung; Full = tạo / sửa / xóa trang (mỗi trang người tạo chọn ai xem, ai sửa)"),
        // 1.517: trước đây mọi tài khoản luôn thấy, không tắt được.
        new("julian", "Ngày Julian", "Công cụ", new[] { View }, "Bảng tra số thứ tự ngày trong năm"),
        new("m19", "Lưu trữ cá nhân", "Công cụ", new[] { Edit }, "Ghi chú, liên kết, ảnh, tệp riêng từng tài khoản; đăng nhập Google cá nhân để sao lưu Drive"),
        new("backup", "Sao lưu và cài đặt", "Hệ thống", new[] { Edit }, "Sao lưu dữ liệu, đặt tên kho của máy"),
        new("audit", "Nhật ký thao tác", "Hệ thống", new[] { View }, ""),
        // 1.436: file Excel gốc của mọi lần nạp (lưu chung trên máy chủ) — mỗi người chỉ thấy file của module mình được xem.
        new("napgoc", "File đã nạp", "Hệ thống", new[] { View }, "Xem / tải lại file Excel gốc đã nạp vào các module mình được xem"),
        new("phone", "Đồng bộ điện thoại", "Hệ thống", new[] { Edit }, "Kết nối Web App, đẩy tồn các module lên điện thoại, nhận phiếu xuất điện thoại tạo (mỗi bảng chỉ khi được xem module đó)"),
        new("m11", "Phiếu xuất hệ thống", "Hệ thống", new[] { View, Export }, "Chỉ xem phiếu xuất của mọi module; View gồm xuất Excel danh sách"),
        // 1.482 (người dùng chốt 23/12/2026): quyền nhạy cảm — ẩn với mọi người trừ Quản trị, mặc định không ai có.
        // 1.406: quy tắc phân bổ người dùng tự lập ở tab «Điều kiện lọc» của Tồn kho An An + Tồn kho gửi. Mặc định chỉ Quản trị sửa.
        new("dkpl", "Điều kiện phân loại (Tồn kho An An, Tồn kho gửi)", NhomNhayCam, new[] { View, Edit }, "Full = thêm / sửa / bật tắt / xóa / đổi thứ tự quy tắc phân bổ ở tab Điều kiện lọc; điều kiện mặc định của phần mềm luôn khóa", true),
        // 1.139: hẹn giờ tắt máy tính — chỉ Quản trị (hoặc tài khoản Quản trị tích riêng).
        new("hengio", "Hẹn giờ tắt máy", NhomNhayCam, new[] { Edit }, "Hẹn giờ tắt máy tính này theo số phút hoặc giờ đồng hồ, hủy hẹn giờ. Mặc định chỉ Quản trị", true),
        // 1.114 (người dùng: "máy ngoài LAN khôi phục bình thường, chỉ cần tài khoản được phân quyền"): máy đang nối máy chủ LAN thì vẫn khóa.
        new("khoiphuc", "Khôi phục dữ liệu", NhomNhayCam, new[] { Edit }, "Khôi phục bản sao lưu (trên máy / Google Drive) ở máy KHÔNG nối máy chủ LAN — máy nối mạng LAN mà đang ngoài mạng thì tách ra dùng riêng, không ảnh hưởng máy chủ / máy trong LAN", true),
        // 1.110 (người dùng: "tài khoản được phân quyền tạo tài khoản là đồng bộ tài khoản lên Sheet được, app cũ làm được"): quyền theo tài khoản, máy nào cũng vậy.
        new("taikhoan", "Tạo / sửa tài khoản", NhomNhayCam, new[] { Edit }, "Tạo, sửa, khóa, đặt lại mật khẩu tài khoản Nhân viên / Quản lý (tự đồng bộ lên Google Sheet chung). Không tạo / sửa được tài khoản Quản trị", true),
        new(NoiLuu, "Đổi nơi lưu dữ liệu, chép dữ liệu app cũ", NhomNhayCam, new[] { Edit }, "Đổi thư mục chứa database của máy, chép dữ liệu từ app cũ đè lên module đã chọn", true),
        new(DuyetThu, "Duyệt thư lịch xuất (hộp Email)", NhomNhayCam, new[] { Edit }, "Quét hộp thư, duyệt / bỏ qua / hoàn tác thư thêm, đổi, hủy lịch (cần thêm quyền sửa Lịch xuất). Cài đặt Gmail và người tin cậy vẫn chỉ Quản trị", true),
        new(XoaHet, "Xóa toàn bộ dữ liệu, hủy chốt kỳ", NhomNhayCam, new[] { Edit }, "Nút xóa toàn bộ dữ liệu đã nạp của Tồn kho An An, Tồn kho gửi, Tồn vị trí, Kháng sinh, Cuối kỳ, In chứng từ; hủy chốt kỳ kiểm kê (cần thêm quyền Full của module)", true),
        // 1.121: bỏ "drivepush" (Gửi dữ liệu từ máy xem từ xa qua Drive) — bỏ hẳn Thư mục / Drive dùng chung; quyền đã lưu chứa khóa này bị bỏ qua.
        // 1.517: Trợ lý hệ thống trước đây khóa cứng theo vai trò Quản trị.
        new(TroLy, "Trợ lý hệ thống", NhomNhayCam, new[] { Edit }, "Quét lỗi, xem tình trạng các máy, dọn và sửa cấu hình ở Hệ thống › Trợ lý. Mặc định chỉ Quản trị", true),
    });

    private static Item[] Viecs() => new[]
    {
        V("lx", "them", "Thêm lịch, Nhập nhanh"), V("lx", "xoa", "Xóa lịch"), V("lx", "xe", "Gán thư thông tin xe", "Chọn thư, gán lại, hoàn tác ở nút «✉ Cont»"),
        V("m6", "xoa", "Xóa / khôi phục trang"), V("m6", "xuat", "Xuất hàng, hoàn xuất", "Hạ chờ, xác nhận đã xuất, hoàn xuất, sửa dòng đã xuất"), V("m6", "mau", "Sửa mẫu cột"),
        V("m1", "nap", "Nạp file, đổi ngày số liệu"), V("m1", "phieu", "Phiếu xuất, trừ / hoàn tồn"), V("m1", "dactinh", "Đặc tính, gộp nhóm"),
        V("m2", "nap", "Nạp file, đổi ngày số liệu"), V("m2", "phieu", "Phiếu xuất"), V("m2", "dactinh", "Đặc tính, gộp nhóm"),
        V("m7", "nap", "Nạp file tồn, RO, phiếu gốc"), V("m7", "phieu", "Lập / sửa phiếu xuất"), V("m7", "xoa", "Xóa, hủy trừ, mở khóa phiếu"),
        V("m1vtb", "nap", "Nạp file Excel"), V("m1vtb", "phieu", "Lập phiếu xuất"), V("m1vtb", "xoa", "Xóa, hủy trừ phiếu"),
        V("m3sk", "phieu", "Lập / sửa phiếu, nạp Excel"), V("m3sk", "xoa", "Xóa, hoàn tác"), V("m3sk", "chot", "Chốt tồn, điều chỉnh kiểm kê"), V("m3sk", "cauhinh", "Định mức, mẫu cột, cấu hình"),
        V("m8", "cauhinh", "Cấu hình kho, quy cách"), V("m8", "xoa", "Xóa phiếu lưu trữ"),
        V("m13", "xoa", "Xóa phiếu, cont, List"), V("m13", "cauhinh", "Danh mục Cargo"),
        V("m4", "nap", "Nạp file, hoàn tác nạp"), V("m4", "xoa", "Xóa số liệu"),
        V("m9", "nap", "Nạp số liệu đối chiếu"), V("m9", "ma", "Ghép mã, sửa mã"), V("m9", "chot", "Chốt kỳ"),
        V("m7ck", "nap", "Nạp / gỡ file"),
        V("m12", "nap", "Nạp file"), V("m12", "gop", "Gộp / tách phiếu"), V("m12", "ky", "Người ký"),
        V("m10", "nap", "Nạp Excel, PDF"), V("m10", "xoa", "Xóa kết quả"), V("m10", "quydinh", "Sửa quy định"),
        V("m24cc", "nap", "Nạp file chấm công"), V("m24cc", "gio", "Sửa giờ"), V("m24cc", "cauhinh", "Nhân viên, quy tắc tính"),
        V("m25gc", "xoa", "Xóa / khôi phục trang"), V("m25gc", "xuat", "Xuất hàng, hoàn xuất"), V("m25gc", "mau", "Sửa mẫu cột"),
        V("m14", "xoa", "Xóa container, phương án"),
        V("napgoc", "xoa", "Xóa file, đổi hạn giữ"),
    };

    /// <summary>Đặt các việc ngay sau màn hình của nó (cùng nhóm).</summary>
    private static Item[] Xep(Item[] man) =>
        man.SelectMany(m => (m.Levels.Contains(Export) && m.Levels.Contains(Edit) ? new[] { V(m.Key, File, "Xuất file, in") } : Array.Empty<Item>()).Concat(Viecs().Where(v => v.Cha == m.Key)).Select(v => v with { Group = m.Group }).Prepend(m)).ToArray();

    /// <summary>Các việc của một màn hình.</summary>
    public static IEnumerable<Item> ViecCua(string man) => Items.Where(i => i.Cha == man);

    /// <summary>
    /// Mục quyền thêm sau: tài khoản đã chỉnh quyền riêng từ trước (chưa có mục này trong bảng quyền) vẫn được mức này, để nâng cấp app
    /// không tự tắt Trang Tổng quan / không chặn máy ở nhà. Quản trị đổi lại được bất cứ lúc nào.
    /// </summary>
    public static readonly Dictionary<string, string> MissingDefault = new() { ["lx"] = View, ["m1vtb"] = View, ["m21"] = Edit, ["m22"] = Edit, ["m3dm"] = View, ["m19"] = Edit, ["ghichu"] = Edit, ["m25gc"] = View, ["dkpl"] = View, ["napgoc"] = View, ["m9vt"] = View, ["julian"] = View };

    public static int Rank(string? level) => level switch { View => 1, Export => 2, Edit => 3, _ => 0 };

    public static string LevelLabel(string level) => level switch
    {
        View => "View", Export => "Xuất file", Edit => "Full", _ => "Tắt",
    };

    private static readonly Dictionary<string, Item> TheoMa = Items.ToDictionary(i => i.Key);
    public static Item? Find(string key) => TheoMa.GetValueOrDefault(key);

    /// <summary>Mức mặc định theo vai trò (dùng khi tài khoản chưa chỉnh riêng).</summary>
    public static Dictionary<string, string> Defaults(string role)
    {
        var d = new Dictionary<string, string>();
        foreach (var i in Items) d[i.Key] = i.Levels[^1];
        d["khoiphuc"] = None;     // 1.114: khôi phục chỉ khi Quản trị tích riêng (Quản trị luôn có)
        d["hengio"] = None;       // 1.139: tắt máy là việc nguy hiểm với máy chủ LAN — chỉ Quản trị (hoặc tích riêng)
        d["dkpl"] = View;         // 1.406: đổi cách phân loại ảnh hưởng mọi báo cáo — chỉ Quản trị (hoặc tích riêng)
        d["taikhoan"] = None;     // 1.110: tạo / sửa tài khoản chỉ khi Quản trị tích riêng (Quản trị luôn có)
        d[NoiLuu] = d[DuyetThu] = d[XoaHet] = d[TroLy] = None;   // 1.482 · 1.517 thêm Trợ lý
        d[XoaGoc] = None;         // 1.517: trước chỉ Quản trị — nay cấp được cho từng tài khoản
        if (role == Roles.Staff)
        {
            d[GanXe] = None;     // 1.517: trước chỉ Quản lý trở lên — nay cấp được cho Nhân viên
            d["backup"] = None; d["audit"] = None; d["phone"] = None;
            d["m24cc"] = None;   // 1.129: chấm công là dữ liệu nhân sự — nhân viên mặc định không xem
            d["m1"] = Export; d["m2"] = Export; d["m7"] = Export; d["m8"] = Export;
            d["m3"] = Export; d["m3dm"] = Export; d["m4"] = Export; d["m5"] = Export; d["m9"] = Export; d["m7ck"] = Export; d["m10"] = Export; d["m11"] = Export; d["m12"] = Export; d["m13"] = Export; // nhân viên: nhập liệu được sửa (m6 mặc định Sửa)
        }
        return d;
    }

    public static Dictionary<string, string> Parse(string? json)
    {
        var d = new Dictionary<string, string>();
        if (string.IsNullOrWhiteSpace(json)) return d;
        try
        {
            foreach (var (k, v) in JsonSerializer.Deserialize<Dictionary<string, string>>(json) ?? new())
                if (Find(k) is { } item && (v == None || item.Levels.Contains(v))) d[k] = v;
        }
        catch { /* hỏng thì coi như chưa chỉnh */ }
        return d;
    }

    public static string Serialize(IDictionary<string, string> map) =>
        JsonSerializer.Serialize(Items.Where(i => map.ContainsKey(i.Key)).ToDictionary(i => i.Key, i => map[i.Key]));

    /// <summary>Bảng quyền đầy đủ của 1 tài khoản (đã gộp mặc định theo vai trò).</summary>
    public static Dictionary<string, string> Effective(User? u)
    {
        if (u is null) return Items.ToDictionary(i => i.Key, _ => None);
        if (u.Role == Roles.Admin) return Items.ToDictionary(i => i.Key, i => i.Levels[^1]);
        var d = Defaults(u.Role);
        if (!string.IsNullOrWhiteSpace(u.Permissions))
        {
            var custom = Parse(u.Permissions);
            foreach (var i in Items) d[i.Key] = custom.TryGetValue(i.Key, out var v) ? v : i.LaViec ? d[i.Key] : MissingDefault.GetValueOrDefault(i.Key, None);
        }
        // việc chỉ có hiệu lực khi màn hình đang ở mức cao nhất
        foreach (var i in Items) if (i.LaViec && d[i.Cha] != Find(i.Cha)!.Levels[^1]) d[i.Key] = None;
        return d;
    }

    /// <summary>1.482: mục đầu tiên mà <paramref name="sau"/> cao hơn cả mức của <paramref name="nguoiCap"/> lẫn mức <paramref name="truoc"/> (đang có sẵn); null = được cấp.</summary>
    public static Item? VuotQuyen(User nguoiCap, User? truoc, User sau, bool boNhayCam = false)
    {
        if (nguoiCap.Role == Roles.Admin) return null;
        var a = Effective(nguoiCap); var c = truoc is null ? null : Effective(truoc); var m = Effective(sau);
        return Items.FirstOrDefault(i => !(boNhayCam && i.NhayCam) && (Rank(m[i.Key]) > Math.Max(Rank(a[i.Key]), Rank(c?[i.Key]))
            || DuocXuat(m, i.Key) && !DuocXuat(a, i.Key) && !(c is not null && DuocXuat(c, i.Key))));
    }

    /// <summary>
    /// 1.482: bảng quyền do người KHÔNG phải Quản trị lưu — quyền nhạy cảm giữ đúng như tài khoản đang có (tài khoản mới: mặc định), bỏ qua giá trị gửi lên.
    /// Chuyển về «theo vai trò» mà tài khoản đang được cấp quyền nhạy cảm → vẫn là bảng riêng để không mất phần Quản trị đã cấp.
    /// </summary>
    public static string GiuNhayCam(string moi, User? cu, string role)
    {
        var def = Defaults(role); var co = cu is null ? def : Effective(cu);
        var nhay = Items.Where(i => i.NhayCam).ToList();
        if (moi.Length == 0 && nhay.All(i => co[i.Key] == def[i.Key])) return "";
        var d = moi.Length == 0 ? new Dictionary<string, string>(def) : Parse(moi);
        foreach (var i in nhay) d[i.Key] = co[i.Key];
        return Serialize(d);
    }

    public static string Level(User? u, string key) =>
        u?.Role == Roles.Admin ? (Find(key)?.Levels[^1] ?? Edit) : Effective(u).GetValueOrDefault(key, None);

    /// <summary>1.523: được xuất file của màn hình — mức Xuất file, hoặc Full mà không bị tắt riêng việc xuất file.</summary>
    private static bool DuocXuat(Dictionary<string, string> d, string key) =>
        d[key] == Export || d[key] == Edit && (!d.TryGetValue(KhoaFile(key), out var f) || f == Edit);

    public static bool Has(User? u, string key, string level = View) =>
        u is not null && Rank(Level(u, key)) >= Rank(level) && (level != Export || u.Role == Roles.Admin || Find(key) is null || DuocXuat(Effective(u), key));
}
