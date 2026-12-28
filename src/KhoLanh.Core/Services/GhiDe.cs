using ClosedXML.Excel;

namespace KhoLanh.Core;

/// <summary>
/// 1.157 — Ghi đè file TẠI CHỖ (người dùng: "xuất file ra Desktop đè lên file cũ thì file mới bị chạy chỗ").
/// <c>XLWorkbook.SaveAs(đường dẫn)</c> của ClosedXML XÓA file cũ rồi tạo file mới → Windows coi là file khác, biểu tượng trên Desktop
/// nhảy sang ô trống. Ở đây dựng xong file trong bộ nhớ rồi mới mở file cũ ghi đè nội dung (cùng một file, giữ chỗ trên Desktop);
/// lỗi lúc dựng file thì file cũ còn nguyên.
/// </summary>
public static class GhiDe
{
    public static void SaveInPlace(this IXLWorkbook wb, string path, bool tinhCongThuc = false)
    {
        using var ms = new MemoryStream();
        XlsxSoNguyen.Apply(wb);
        wb.SaveAs(ms, new SaveOptions { EvaluateFormulasBeforeSaving = tinhCongThuc });
        Write(path, ms.GetBuffer().AsSpan(0, (int)ms.Length));
    }

    /// <summary>Ghi nội dung vào file: có rồi thì ghi đè đúng file đó (không xóa / tạo lại), chưa có thì tạo.</summary>
    public static void Write(string path, ReadOnlySpan<byte> data)
    {
        var dir = Path.GetDirectoryName(path);
        if (!string.IsNullOrEmpty(dir)) Directory.CreateDirectory(dir);
        FileStream fs;
        try { fs = new FileStream(path, FileMode.OpenOrCreate, FileAccess.Write, FileShare.Read); }
        catch (IOException e) when (FileDangMo(e))
        {   // 1.417: file đang mở bằng Excel → báo dễ hiểu thay cho «The process cannot access the file…» (loi.log Phiếu in vị trí)
            throw new Services.BusinessException(DangMoText(path));
        }
        using var _ = fs;
        fs.Write(data);
        fs.SetLength(data.Length);
    }

    /// <summary>Lỗi «file đang được chương trình khác mở» (Windows: chia sẻ 0x20 / khóa 0x21).</summary>
    public static bool FileDangMo(Exception e) =>
        e is IOException && ((e.HResult & 0xFFFF) is 0x20 or 0x21 || e.Message.Contains("being used by another process", StringComparison.OrdinalIgnoreCase));

    public static string DangMoText(string? path) =>
        $"File «{(string.IsNullOrEmpty(path) ? "này" : Path.GetFileName(path))}» đang mở ở Excel (hoặc chương trình khác) nên không ghi được.\nHãy đóng file đó rồi thử lại.";
}
