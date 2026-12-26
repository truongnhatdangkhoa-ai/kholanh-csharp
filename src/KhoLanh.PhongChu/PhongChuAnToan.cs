using System.Diagnostics.CodeAnalysis;
using System.Globalization;
using Avalonia;
using Avalonia.Media;
using Avalonia.Platform;
using Avalonia.Skia;
using SkiaSharp;

namespace KhoLanh.PhongChu;

/// <summary>
/// 1.499: app tắt đột ngột (phien.log 25–26/12/2026: c0000005 trong SKStream.Read ← GlyphTypefaceImpl.TryGetStream).
/// Avalonia 11.3 đọc file phông bằng <c>SKTypeface.OpenStream()</c> mà không giữ đối tượng trong lúc đọc: bộ dọn rác chạy đúng lúc đó
/// thì luồng phông bị giải phóng khi đang đọc dở → Windows đóng app, try/catch không bắt được. Avalonia 12 đã sửa (<c>using var asset</c>).
/// Lớp này thay bộ phông của Avalonia, chỉ khác đúng chỗ đọc file phông.
/// </summary>
public static class PhongChuAnToan
{
    /// <summary>Gắn ngay sau khi Avalonia dựng phần vẽ Skia, trước khi có chữ nào được vẽ.</summary>
    public static AppBuilder DungPhongChuAnToan(this AppBuilder b) => b.AfterPlatformServicesSetup(_ => Gan());

    private static void Gan()
    {
        if (AvaloniaLocator.Current.GetService<IFontManagerImpl>() is FontManagerImpl goc)
            AvaloniaLocator.CurrentMutable.Bind<IFontManagerImpl>().ToConstant(new BoPhong(goc));
    }

    /// <summary>Đang dùng bộ phông đã sửa (cho phần kiểm tra).</summary>
    public static bool DaGan => FontManager.Current.PlatformImpl is BoPhong;

    /// <summary>Đọc cả file phông; <c>using</c> giữ luồng sống tới khi đọc xong.</summary>
    public static byte[] Doc(SKTypeface phong)
    {
        using var s = phong.OpenStream() ?? throw new InvalidOperationException("Không mở được file phông.");
        var b = new byte[s.Length];
        var n = s.Read(b, b.Length);
        return n == b.Length ? b : throw new InvalidOperationException("Đọc file phông không đủ.");
    }

    /// <summary>Lấy file phông <paramref name="lan"/> lần theo đúng đường Avalonia gọi (cho phần kiểm tra). Trả số byte mỗi lần, 0 = không đọc được.</summary>
    public static long ThuDoc(Typeface t, int lan)
    {
        if (!FontManager.Current.PlatformImpl.TryCreateGlyphTypeface(t.FontFamily.Name, t.Style, t.Weight, t.Stretch, out var g) || g is not IGlyphTypeface2 g2) return 0;
        long dai = 0;
        for (var i = 0; i < lan; i++)
        {
            if (!g2.TryGetStream(out var s)) return 0;
            using (s) dai = s.Length;
        }
        return dai;
    }

    private sealed class Chu(SKTypeface phong, FontSimulations gia) : GlyphTypefaceImpl(phong, gia), IGlyphTypeface2
    {
        bool IGlyphTypeface2.TryGetStream([NotNullWhen(true)] out Stream? stream)
        {
            try { stream = new MemoryStream(Doc(SKTypeface)); return true; }
            catch { stream = null; return false; }
        }
    }

    private sealed class BoPhong(FontManagerImpl goc) : IFontManagerImpl2
    {
        private static bool Boc(bool duoc, ref IGlyphTypeface? g)
        {
            if (duoc && g is GlyphTypefaceImpl i) g = new Chu(i.SKTypeface, i.FontSimulations);
            return duoc;
        }

        public string GetDefaultFontFamilyName() => goc.GetDefaultFontFamilyName();
        public string[] GetInstalledFontFamilyNames(bool checkForUpdates = false) => goc.GetInstalledFontFamilyNames(checkForUpdates);

        public bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight, FontStretch fontStretch, CultureInfo? culture, out Typeface typeface) =>
            goc.TryMatchCharacter(codepoint, fontStyle, fontWeight, fontStretch, culture, out typeface);

        public bool TryMatchCharacter(int codepoint, FontStyle fontStyle, FontWeight fontWeight, FontStretch fontStretch, CultureInfo? culture, [NotNullWhen(true)] out IGlyphTypeface? typeface) =>
            Boc(goc.TryMatchCharacter(codepoint, fontStyle, fontWeight, fontStretch, culture, out typeface), ref typeface);

        public bool TryCreateGlyphTypeface(string familyName, FontStyle style, FontWeight weight, FontStretch stretch, [NotNullWhen(true)] out IGlyphTypeface? glyphTypeface) =>
            Boc(goc.TryCreateGlyphTypeface(familyName, style, weight, stretch, out glyphTypeface), ref glyphTypeface);

        public bool TryCreateGlyphTypeface(Stream stream, FontSimulations fontSimulations, [NotNullWhen(true)] out IGlyphTypeface? glyphTypeface) =>
            Boc(goc.TryCreateGlyphTypeface(stream, fontSimulations, out glyphTypeface), ref glyphTypeface);

        public bool TryGetFamilyTypefaces(string familyName, [NotNullWhen(true)] out IReadOnlyList<Typeface>? familyTypefaces) =>
            goc.TryGetFamilyTypefaces(familyName, out familyTypefaces);
    }
}
