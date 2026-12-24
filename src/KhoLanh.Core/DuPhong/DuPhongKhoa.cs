using System.IO.Compression;
using System.Security.Cryptography;
using System.Text;
using System.Text.Json.Nodes;

namespace KhoLanh.Core.DuPhong;

/// <summary>
/// Khóa của database dự phòng (Supabase), suy ra từ khóa LAN: mọi máy trong hệ thống tự có, không phải gửi thêm mã nào.
/// Supabase chỉ nhận mã truy cập, mã băm tên bảng và khối đã mã hóa AES-256-GCM — không đọc được tên bảng lẫn nội dung.
/// </summary>
public sealed class DuPhongKhoa
{
    public record Bang(string Db, string Sheet, long Ver, string Json);

    private readonly byte[] _ten, _bam, _aes;
    /// <summary>Mã truy cập gửi kèm mỗi lệnh (Supabase chỉ lưu sha256 của mã này).</summary>
    public string MaTruyCap { get; }

    public DuPhongKhoa(byte[] goc)
    {
        byte[] K(string nhan) => HMACSHA256.HashData(goc, Encoding.UTF8.GetBytes(nhan));
        _ten = K("ten"); _bam = K("bam"); _aes = K("noi-dung");
        MaTruyCap = Convert.ToHexStringLower(K("truy-cap"));
    }

    public string Ma(string db, string sheet) => Convert.ToHexStringLower(HMACSHA256.HashData(_ten, Encoding.UTF8.GetBytes(db + "\0" + sheet)));
    public string Bam(string json) => Convert.ToHexStringLower(HMACSHA256.HashData(_bam, Encoding.UTF8.GetBytes(json)));

    /// <summary>Nén + mã hóa một bảng. Mã bảng nằm trong phần xác thực: đổi chỗ hai khối trên Supabase thì giải mã báo lỗi.</summary>
    public byte[] Goi(Bang b)
    {
        using var ms = new MemoryStream();
        using (var g = new GZipStream(ms, CompressionLevel.Optimal, true))
        {
            g.Write(Encoding.UTF8.GetBytes(new JsonObject { ["db"] = b.Db, ["sheet"] = b.Sheet, ["v"] = b.Ver }.ToJsonString() + "\n"));
            g.Write(Encoding.UTF8.GetBytes(b.Json));
        }
        var plain = ms.ToArray();
        var o = new byte[12 + plain.Length + 16];
        RandomNumberGenerator.Fill(o.AsSpan(0, 12));
        using var a = new AesGcm(_aes, 16);
        a.Encrypt(o.AsSpan(0, 12), plain, o.AsSpan(12, plain.Length), o.AsSpan(12 + plain.Length), Encoding.ASCII.GetBytes(Ma(b.Db, b.Sheet)));
        return o;
    }

    public Bang Mo(string ma, byte[] khoi)
    {
        if (khoi.Length < 28) throw new InvalidDataException("Khối dữ liệu dự phòng bị thiếu.");
        var plain = new byte[khoi.Length - 28];
        try
        {
            using var a = new AesGcm(_aes, 16);
            a.Decrypt(khoi.AsSpan(0, 12), khoi.AsSpan(12, plain.Length), khoi.AsSpan(12 + plain.Length), plain, Encoding.ASCII.GetBytes(ma));
        }
        catch (CryptographicException) { throw new InvalidDataException("Khối dữ liệu dự phòng sai khóa hoặc bị sửa."); }
        using var g = new GZipStream(new MemoryStream(plain), CompressionMode.Decompress);
        using var r = new StreamReader(g, Encoding.UTF8);
        var h = JsonNode.Parse(r.ReadLine() ?? "")!;
        return new Bang(h["db"]!.ToString(), h["sheet"]!.ToString(), h["v"]!.GetValue<long>(), r.ReadToEnd());
    }
}
