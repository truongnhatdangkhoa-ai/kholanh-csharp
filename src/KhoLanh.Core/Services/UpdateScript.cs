namespace KhoLanh.Core.Services;

/// <summary>
/// Script PowerShell của tiến trình phụ thay KhoLanh.exe khi cập nhật / quay lại bản trước (app đã thoát hẳn mới đổi file).
/// Tách khỏi AppUpdater để kiểm thử được. Chờ cửa sổ đang yêu cầu cập nhật thoát, rồi chờ MỌI tiến trình khác chạy cùng file exe thoát
/// (bản một-file đọc mã của chính nó từ exe — đổi file khi còn cửa sổ khác đang chạy sẽ làm cửa sổ đó lỗi "không tìm thấy thư viện").
/// 1.487: giữ khóa <c>khoa</c> suốt lúc làm (2 tiến trình phụ không đổi file cùng lúc; app mở giữa chừng biết để nhường — xem <see cref="FlagOf"/>);
/// <c>moLai</c> = hiện khung «Đang cập nhật…» rồi mở app; không thì đổi file lặng lẽ (lúc người dùng đóng app), chỉ mở nếu có người vừa bấm mở.
/// </summary>
public static class UpdateScript
{
    public const int WaitSelfMs = 60000, WaitOthersSec = 30, WaitOthersQuietSec = 5;
    /// <summary>Mở lại sau khi thay file KHÔNG thành: chạy bản đang có, không tự áp dụng lại ngay (tránh vòng thoát – mở – thoát).</summary>
    public const string ArgKhongApDung = "--khong-cap-nhat";
    /// <summary>File đánh dấu «có người bấm mở app trong lúc đang thay file»: app vừa mở ghi rồi thoát, tiến trình phụ xong thì mở app.</summary>
    public static string FlagOf(string exe) => exe + ".mo";
    /// <summary>Tên khóa / tín hiệu theo đường dẫn exe (mỗi bản cài một khóa).</summary>
    public static string LockName(string exe) => @"Local\KhoLanh.CapNhat." + Ma(exe);
    public static string ReadyName(string exe) => @"Local\KhoLanh.CapNhat.San." + Ma(exe);
    /// <summary>Mã ngắn ổn định của một đường dẫn (không phân biệt hoa thường).</summary>
    public static string Ma(string path) => Convert.ToHexString(System.Security.Cryptography.SHA256.HashData(System.Text.Encoding.UTF8.GetBytes(path.TrimEnd('\\', '/').ToLowerInvariant())))[..16];

    /// <summary>Tên tiến trình của exe (bỏ thư mục + đuôi .exe; tách được cả đường dẫn kiểu Windows khi chạy kiểm thử trên Linux).</summary>
    internal static string ProcName(string exe)
    {
        var f = exe[(exe.LastIndexOfAny(new[] { '\\', '/' }) + 1)..];
        return f.EndsWith(".exe", StringComparison.OrdinalIgnoreCase) ? f[..^4] : f;
    }

    public static string Build(string exe, int pid, bool rollback, string log, bool moLai = true, string ban = "")
    {
        static string Q(string x) => "'" + x.Replace("'", "''") + "'";
        var swap = rollback
            ? """
              Retry { Move-Item -LiteralPath $exe -Destination $doi -Force }
              try { Retry { Move-Item -LiteralPath $cu -Destination $exe -Force } } catch { Move-Item -LiteralPath $doi -Destination $exe -Force; throw }
              Retry { Move-Item -LiteralPath $doi -Destination $cu -Force }
              Remove-Item -LiteralPath $moi, ($moi + '.json') -Force -ErrorAction SilentlyContinue
              $arg = '--da-quay-lai'
              """
            : """
              if (Test-Path -LiteralPath $moi) {
              Retry { if (Test-Path -LiteralPath $cu) { Remove-Item -LiteralPath $cu -Force } }
              Retry { Move-Item -LiteralPath $exe -Destination $cu -Force }
              try { Retry { Move-Item -LiteralPath $moi -Destination $exe -Force } } catch { Move-Item -LiteralPath $cu -Destination $exe -Force; throw }
              Remove-Item -LiteralPath ($moi + '.json') -Force -ErrorAction SilentlyContinue
              }
              $arg = '--da-cap-nhat'
              """;
        var chu = rollback ? "Đang quay lại bản trước" : ban.Length > 0 ? "Đang cập nhật Kho Lạnh lên bản " + ban : "Đang cập nhật Kho Lạnh";
        var khung = !moLai ? "" : $$"""
            try {
              Add-Type -AssemblyName System.Windows.Forms, System.Drawing
              $khung = New-Object System.Windows.Forms.Form
              $khung.Text = 'Kho Lạnh'; $khung.FormBorderStyle = 'FixedDialog'; $khung.ControlBox = $false; $khung.StartPosition = 'CenterScreen'
              $khung.TopMost = $true; $khung.BackColor = 'White'; $khung.ClientSize = New-Object System.Drawing.Size(440, 120)
              $chu = New-Object System.Windows.Forms.Label
              $chu.Text = {{Q(chu)}} + "…`r`n`r`nApp sẽ tự mở lại, không cần bấm mở. Dữ liệu giữ nguyên."
              $chu.Font = New-Object System.Drawing.Font('Segoe UI', 10); $chu.Dock = 'Fill'; $chu.TextAlign = 'MiddleCenter'
              $khung.Controls.Add($chu); $khung.Show(); $khung.Refresh()
            } catch { $khung = $null; Ghi ('không hiện được khung báo: ' + $_) }
            """;
        return $$"""
            $ErrorActionPreference = 'Stop'
            $exe = {{Q(exe)}}; $moi = $exe + '.moi'; $cu = $exe + '.cu'; $doi = $exe + '.doi'; $log = {{Q(log)}}; $co = {{Q(FlagOf(exe))}}
            $khung = $null; $arg = ''; $xong = $false; $giu = $false
            function Ghi($m) { try { Add-Content -LiteralPath $log -Value ((Get-Date -Format 'yyyy-MM-dd HH:mm:ss') + ' ' + $m) } catch { } }
            function Nhip { if ($khung) { try { [System.Windows.Forms.Application]::DoEvents() } catch { } } }
            function Retry([scriptblock]$b) { for ($i = 0; $i -lt 60; $i++) { try { & $b; return } catch { Nhip; Start-Sleep -Milliseconds 250 } }; & $b }
            function Others { @(Get-Process -Name {{Q(ProcName(exe))}} -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne {{pid}} -and $(try { $_.Path -eq $exe } catch { $false }) }) }
            $khoa = New-Object System.Threading.Mutex($false, {{Q(LockName(exe))}})
            try { $san = [System.Threading.EventWaitHandle]::OpenExisting({{Q(ReadyName(exe))}}); [void]$san.Set(); $san.Dispose() } catch { }
            {{khung}}
            try {
              for ($n = 0; -not $giu; $n++) {
                try { $giu = $khoa.WaitOne(200) } catch [System.Threading.AbandonedMutexException] { $giu = $true }
                Nhip; if (-not $giu -and $n -gt 600) { throw 'Một lần cập nhật khác chưa xong' }
              }
              $p = Get-Process -Id {{pid}} -ErrorAction SilentlyContinue
              if ($p) {
                $het = (Get-Date).AddMilliseconds({{WaitSelfMs}})
                while (-not $p.WaitForExit(100)) { Nhip; if ((Get-Date) -gt $het) { throw 'KhoLanh.exe chưa thoát sau 60 giây' } }
              }
              $han = (Get-Date).AddSeconds({{(moLai ? WaitOthersSec : WaitOthersQuietSec)}})
              while ((Others).Count -gt 0) {
                if ((Get-Date) -gt $han) { throw ('Còn ' + (Others).Count + ' cửa sổ KhoLanh.exe khác đang mở — chưa thay file; đóng hết rồi cập nhật lại') }
                Nhip; Start-Sleep -Milliseconds 300
              }
              Start-Sleep -Milliseconds 200
            {{swap}}
              $xong = $true
            } catch { Ghi $_.ToString() }
            if (-not $xong) { $arg = '{{ArgKhongApDung}}' }
            # nhả khóa TRƯỚC rồi mới xem dấu «vừa bấm mở»: app mở sau thời điểm này tự chạy bình thường, app mở trước đó đã kịp ghi dấu
            if ($giu) { try { $khoa.ReleaseMutex() } catch { } }
            $khoa.Dispose()
            $mo = ${{(moLai ? "true" : "false")}}
            if (Test-Path -LiteralPath $co) { try { Remove-Item -LiteralPath $co -Force; $mo = $true } catch { } }
            if ($mo -and (Test-Path -LiteralPath $exe)) {
              try {
                $q = Start-Process -FilePath $exe -ArgumentList $arg -WorkingDirectory (Split-Path -LiteralPath $exe) -PassThru
                for ($i = 0; $khung -and $i -lt 300; $i++) { Nhip; $q.Refresh(); if ($q.HasExited -or $q.MainWindowHandle -ne 0) { break }; Start-Sleep -Milliseconds 100 }
              } catch { Ghi $_.ToString() }
            }
            if ($khung) { try { $khung.Close() } catch { } }
            """;
    }
}
