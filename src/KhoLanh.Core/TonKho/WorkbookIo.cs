using ClosedXML.Excel;

namespace KhoLanh.Core.TonKho;

/// <summary>
/// 1.359: CỔNG MỞ FILE EXCEL DUY NHẤT cho phần đọc bằng ClosedXML. Trước đây mỗi module tự <c>new XLWorkbook(path)</c> — file đang mở ở Excel
/// thì có nơi báo lỗi «đang được sử dụng», có nơi đọc được. Nay mọi nơi đọc đều chép file vào bộ nhớ với FileShare.ReadWrite rồi mới mở
/// (không khóa file, không lỗi khi Excel đang mở). Đọc xlsx dạng chữ: <see cref="SheetText.Read"/>; đọc theo giá trị gốc: <see cref="TonKhoGui.GuiRaw"/>.
/// </summary>
public static class WorkbookIo
{
    public static XLWorkbook OpenXlsx(string path)
    {
        var ms = new MemoryStream();
        using (var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite, 1 << 16)) fs.CopyTo(ms);
        ms.Position = 0;
        return new XLWorkbook(ms);
    }

    /// <summary>Mở từ nội dung file đã đọc sẵn (khi cần cả bytes để lấy vân tay file).</summary>
    public static XLWorkbook OpenXlsx(byte[] bytes) => new(new MemoryStream(bytes, writable: false));
}
