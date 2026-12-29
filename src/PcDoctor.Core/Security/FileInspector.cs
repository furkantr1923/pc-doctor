using System.Security.Cryptography;
using System.Text;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;

namespace PcDoctor.Core.Security;

public enum SignatureState { NotApplicable, Unsigned, Valid, Invalid, Unknown }
public sealed record SignatureInfo(SignatureState State, string? Publisher = null, string? Detail = null);

/// <summary>Dijital imza doğrulaması Windows'a (WinVerifyTrust) bırakılır.</summary>
public interface ISignatureVerifier { SignatureInfo Verify(string path); }

public sealed record FileInspection(
    string Path, long Size, DateTime Created, DateTime Modified, string DetectedType, string Sha256,
    SignatureInfo Signature, double Entropy, IReadOnlyList<Finding> Signs, IReadOnlyList<KeyValue> Metadata);

/// <summary>
/// Dosyayı ÇALIŞTIRMADAN inceler. Verdiği sonuç "şüpheli özellik"tir, zararlı yazılım teşhisi değildir;
/// gerçek tarama Microsoft Defender'a yaptırılır.
/// </summary>
public sealed class FileInspector(ISignatureVerifier signatures)
{
    private static readonly string[] Executable = [".exe", ".scr", ".com", ".pif", ".dll", ".msi", ".sys", ".cpl"];
    private static readonly string[] Scripts = [".bat", ".cmd", ".ps1", ".vbs", ".vbe", ".js", ".jse", ".wsf", ".hta", ".lnk"];
    private static readonly string[] Documents = [".pdf", ".doc", ".docx", ".xls", ".xlsx", ".jpg", ".jpeg", ".png", ".txt", ".mp4", ".mp3", ".zip"];

    public async Task<FileInspection> InspectAsync(string path, CancellationToken ct = default)
    {
        var info = new FileInfo(path);
        if (!info.Exists) throw new FileNotFoundException("Dosya bulunamadı.", path);

        var head = new byte[4096];
        var histogram = new long[256];
        string sha;
        await using (var stream = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite | FileShare.Delete, 128 * 1024, true))
        {
            using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
            var buffer = new byte[128 * 1024];
            long offset = 0;
            int read;
            while ((read = await stream.ReadAsync(buffer, ct)) > 0)
            {
                if (offset < head.Length) buffer.AsSpan(0, (int)Math.Min(read, head.Length - offset)).CopyTo(head.AsSpan((int)offset));
                hash.AppendData(buffer, 0, read);
                for (var i = 0; i < read; i++) histogram[buffer[i]]++;
                offset += read;
            }
            sha = Convert.ToHexString(hash.GetHashAndReset());
        }

        var type = DetectType(head.AsSpan(0, (int)Math.Min(head.Length, info.Length)));
        var entropy = Entropy(histogram, info.Length);
        var isPe = type.StartsWith("Windows programı", StringComparison.Ordinal);
        var signature = isPe || info.Extension.Equals(".msi", StringComparison.OrdinalIgnoreCase)
            ? signatures.Verify(path) : new SignatureInfo(SignatureState.NotApplicable);
        return new FileInspection(path, info.Length, info.CreationTime, info.LastWriteTime, type, sha, signature, entropy,
            FindSigns(info, isPe, signature, entropy), ReadMetadata(path, isPe));
    }

    internal static IReadOnlyList<Finding> FindSigns(FileInfo info, bool isPe, SignatureInfo signature, double entropy)
    {
        var signs = new List<Finding>();
        void Add(string id, Severity s, string title, string detail) =>
            signs.Add(new Finding(id, HealthCategory.Security, title, detail, s));

        var ext = info.Extension.ToLowerInvariant();
        var inner = Path.GetExtension(Path.GetFileNameWithoutExtension(info.Name)).ToLowerInvariant();
        if ((Executable.Contains(ext) || Scripts.Contains(ext)) && Documents.Contains(inner))
            Add("double-ext", Severity.Critical, "Çift uzantı", $"Dosya “{inner}” gibi görünüyor ama gerçekte “{ext}”. Bu, kandırmak için sık kullanılan bir yöntemdir.");
        if (isPe && !Executable.Contains(ext) && ext is not (".ocx" or ".drv" or ".efi" or ".mui" or ".ax" or ".node" or ".pyd" or ".tmp" or ".winmd" or ".tlb" or ".acm"))
            Add("mismatch", Severity.Critical, "İçerik ile uzantı uyuşmuyor", $"İçerik bir Windows programı, ama uzantı “{ext}”.");
        if (info.Name.Any(c => c is '\u202E' or '\u202D' or '\u2066' or '\u2067'))
            Add("rtl", Severity.Critical, "Gizli yön karakteri", "Dosya adında gerçek uzantıyı gizleyebilen görünmez bir karakter var.");
        if (signature.State == SignatureState.Invalid)
            Add("bad-sig", Severity.Critical, "Dijital imza geçersiz", signature.Detail ?? "Dosya imzalandıktan sonra değiştirilmiş ya da sertifikaya güvenilmiyor.");
        if (signature.State == SignatureState.Unsigned)
            Add("no-sig", Severity.Information, "Dijital imza yok", "Pek çok zararsız küçük program da imzasızdır; tek başına tehlike göstergesi değildir.");
        if (isPe && entropy > 7.6)
            Add("entropy", Severity.Information, "Sıkıştırılmış ya da şifrelenmiş içerik", $"Entropi {Tr.Number(entropy, 2)}/8. Kurulum dosyalarında normaldir.");
        var temp = Path.GetTempPath();
        if ((isPe || Scripts.Contains(ext)) && PathInside(info.FullName, temp))
            Add("temp-exe", Severity.Warning, "Geçici klasörde çalıştırılabilir dosya", "Kurulum programları bunu geçici olarak yapabilir; tanımadığın bir dosyaysa Defender ile tara.");
        if ((info.Attributes & FileAttributes.Hidden) != 0 && (isPe || Scripts.Contains(ext)))
            Add("hidden", Severity.Warning, "Gizli çalıştırılabilir dosya", "Dosya gizli olarak işaretlenmiş.");
        return signs;

        static bool PathInside(string p, string root) => Cleanup.PathGuard.IsInside(p, root);
    }

    public static string DetectType(ReadOnlySpan<byte> h)
    {
        if (h.Length == 0) return "Boş dosya";
        if (h.Length > 0x40 && h[0] == 'M' && h[1] == 'Z')
        {
            var pe = BitConverter.ToInt32(h[0x3C..]);
            if (pe > 0 && pe + 6 < h.Length && h[pe] == 'P' && h[pe + 1] == 'E')
                return "Windows programı (" + (BitConverter.ToUInt16(h[(pe + 4)..]) switch { 0x8664 => "64 bit", 0x14c => "32 bit", 0xAA64 => "ARM64", _ => "bilinmeyen mimari" }) + ")";
            return "Windows programı (DOS başlıklı)";
        }
        if (Starts(h, "%PDF")) return "PDF belgesi";
        if (Starts(h, "PK\u0003\u0004")) return "ZIP arşivi ya da Office belgesi";
        if (h.Length > 3 && h[0] == 0x89 && h[1] == 'P' && h[2] == 'N') return "PNG görseli";
        if (h.Length > 2 && h[0] == 0xFF && h[1] == 0xD8) return "JPEG görseli";
        if (Starts(h, "GIF8")) return "GIF görseli";
        if (Starts(h, "Rar!")) return "RAR arşivi";
        if (h.Length > 5 && h[0] == 0x37 && h[1] == 0x7A && h[2] == 0xBC) return "7-Zip arşivi";
        if (h.Length > 8 && h[0] == 0xD0 && h[1] == 0xCF && h[2] == 0x11 && h[3] == 0xE0) return "Eski Office belgesi ya da MSI kurulum paketi";
        if (h.Length > 11 && h[4] == 'f' && h[5] == 't' && h[6] == 'y' && h[7] == 'p') return "MP4 / MOV video";
        if (h.IndexOf((byte)0) < 0) return "Metin dosyası";
        return "Bilinmeyen ikili dosya";

        static bool Starts(ReadOnlySpan<byte> h, string s) => h.StartsWith(Encoding.Latin1.GetBytes(s));
    }

    public static double Entropy(long[] histogram, long length)
    {
        if (length == 0) return 0;
        double e = 0;
        foreach (var n in histogram)
            if (n > 0) { var p = (double)n / length; e -= p * Math.Log2(p); }
        return e;
    }

    private static List<KeyValue> ReadMetadata(string path, bool isPe)
    {
        var list = new List<KeyValue>();
        if (!isPe) return list;
        try
        {
            var v = System.Diagnostics.FileVersionInfo.GetVersionInfo(path);
            void Add(string k, string? val) { if (!string.IsNullOrWhiteSpace(val)) list.Add(new KeyValue(k, val.Trim())); }
            Add("Ürün", v.ProductName); Add("Açıklama", v.FileDescription); Add("Şirket", v.CompanyName);
            Add("Dosya sürümü", v.FileVersion); Add("Özgün ad", v.OriginalFilename); Add("Telif", v.LegalCopyright);
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or ArgumentException) { }
        return list;
    }
}
