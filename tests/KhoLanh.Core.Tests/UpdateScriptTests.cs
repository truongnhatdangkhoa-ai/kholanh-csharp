using KhoLanh.Core.Services;
using Xunit;

namespace KhoLanh.Core.Tests;

/// <summary>Script tiến trình phụ thay KhoLanh.exe: chờ cửa sổ hiện tại + MỌI cửa sổ khác cùng exe thoát rồi mới đổi file (lỗi FileNotFoundException 1.41.0).</summary>
public class UpdateScriptTests
{
    [Fact]
    public void Cho_moi_cua_so_cung_exe_roi_moi_doi_file()
    {
        var s = UpdateScript.Build(@"C:\Kho Lanh's\KhoLanh.exe", 4321, rollback: false, @"C:\Kho Lanh's\loi-cap-nhat.log");
        Assert.Contains(@"$exe = 'C:\Kho Lanh''s\KhoLanh.exe'", s);                       // dấu ' trong đường dẫn được nhân đôi
        Assert.Contains("$_.Id -ne 4321", s);                                              // đếm cửa sổ KHÁC cùng file exe
        Assert.Contains("$_.Path -eq $exe", s);
        Assert.Contains("Get-Process -Name 'KhoLanh'", s);                                  // chỉ quét tiến trình cùng tên (nhanh, 1.59)
        Assert.Contains("AddMilliseconds(60000)", s);
        var wait = s.IndexOf("while ((Others).Count -gt 0)", StringComparison.Ordinal);
        var move = s.IndexOf("Move-Item -LiteralPath $exe -Destination $cu", StringComparison.Ordinal);
        Assert.True(wait > 0 && move > wait, "phải chờ các cửa sổ khác thoát TRƯỚC khi đổi tên exe");
        Assert.Contains("'--da-cap-nhat'", s);
        Assert.Contains("Add-Content -LiteralPath $log", s);                               // lỗi → ghi log + mở lại bản đang có
        var rb = UpdateScript.Build(@"C:\K\KhoLanh.exe", 1, rollback: true, @"C:\K\l.log");
        Assert.Contains("'--da-quay-lai'", rb);
        Assert.True(rb.IndexOf("while ((Others).Count -gt 0)", StringComparison.Ordinal) < rb.IndexOf("Move-Item -LiteralPath $exe -Destination $doi", StringComparison.Ordinal));
    }

    /// <summary>1.487: đóng app → thay file lặng lẽ, không mở lại (trừ khi có người vừa bấm mở); cập nhật ngay → có khung báo rồi mở lại.</summary>
    [Fact]
    public void Thay_luc_dong_app_khong_mo_lai_487()
    {
        const string exe = @"C:\K\KhoLanh.exe";
        var im = UpdateScript.Build(exe, 1, false, @"C:\K\l.log", moLai: false, ban: "1.488.0");
        Assert.Contains("$mo = $false", im);
        Assert.DoesNotContain("System.Windows.Forms.Form", im);
        var hien = UpdateScript.Build(exe, 1, false, @"C:\K\l.log", ban: "1.488.0");
        Assert.Contains("$mo = $true", hien);
        Assert.Contains("lên bản 1.488.0", hien);
        foreach (var s in new[] { im, hien, UpdateScript.Build(exe, 1, true, @"C:\K\l.log") })
        {
            // nhả khóa trước khi xem dấu «vừa bấm mở» (ngược lại thì có lúc không ai mở app)
            Assert.True(s.IndexOf("$khoa.Dispose()", StringComparison.Ordinal) < s.IndexOf("Test-Path -LiteralPath $co", StringComparison.Ordinal));
            Assert.Contains("$arg = '--khong-cap-nhat'", s);   // thay không được: mở bản đang có, không áp dụng lại thành vòng lặp
            Assert.True(Convert.ToBase64String(System.Text.Encoding.Unicode.GetBytes(s)).Length < 30_000, "dòng lệnh Windows tối đa 32.767 ký tự");
        }
        Assert.Equal(UpdateScript.LockName(@"c:\k\KHOLANH.EXE"), UpdateScript.LockName(exe));
    }
}
