using System.Runtime.InteropServices;
using System.Security.Cryptography;
using System.Security.Cryptography.X509Certificates;
using PcDoctor.Core.Security;
using PcDoctor.Windows.Interop;

namespace PcDoctor.Windows.Services;

/// <summary>Dijital imzayı Windows'un kendi güven altyapısına (WinVerifyTrust) doğrulatır. İnternetten iptal listesi indirilmez.</summary>
public sealed class SignatureVerifier : ISignatureVerifier
{
    private const int NoSignature = unchecked((int)0x800B0100), SubjectUnknown = unchecked((int)0x800B0003), ProviderUnknown = unchecked((int)0x800B0001);

    public SignatureInfo Verify(string path)
    {
        try
        {
            var code = VerifyEmbedded(path);
            if (code is NoSignature or SubjectUnknown or ProviderUnknown)
                return IsInCatalog(path) ? new SignatureInfo(SignatureState.Valid, "Microsoft Windows (katalog imzası)") : new SignatureInfo(SignatureState.Unsigned);
            var publisher = Publisher(path);
            return code == 0
                ? new SignatureInfo(SignatureState.Valid, publisher)
                : new SignatureInfo(SignatureState.Invalid, publisher, code switch
                {
                    unchecked((int)0x80096010) => "Dosya imzalandıktan sonra değiştirilmiş.",
                    unchecked((int)0x800B0109) => "İmza, güvenilmeyen bir sertifikaya dayanıyor.",
                    unchecked((int)0x800B0101) => "İmza sertifikasının süresi dolmuş.",
                    unchecked((int)0x800B010C) => "İmza sertifikası iptal edilmiş.",
                    _ => $"Windows imzayı doğrulayamadı (0x{code:X8}).",
                });
        }
        catch (Exception ex) when (ex is DllNotFoundException or EntryPointNotFoundException or IOException or UnauthorizedAccessException) { return new SignatureInfo(SignatureState.Unknown, Detail: ex.Message); }
    }

    private static int VerifyEmbedded(string path)
    {
        var info = new Native.WinTrustFileInfo { Size = Marshal.SizeOf<Native.WinTrustFileInfo>(), FilePath = path };
        var pointer = Marshal.AllocHGlobal(info.Size);
        try
        {
            Marshal.StructureToPtr(info, pointer, false);
            var action = new Guid("00AAC56B-CD44-11d0-8CC2-00C04FC295EE");
            var data = new Native.WinTrustData { Size = Marshal.SizeOf<Native.WinTrustData>(), UiChoice = 2, UnionChoice = 1, File = pointer, StateAction = 1, ProviderFlags = 0x1000 /* yalnızca önbellek */ };
            var result = Native.WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            data.StateAction = 2;
            Native.WinVerifyTrust(new IntPtr(-1), ref action, ref data);
            return result;
        }
        finally { Marshal.DestroyStructure<Native.WinTrustFileInfo>(pointer); Marshal.FreeHGlobal(pointer); }
    }

    private static string? Publisher(string path)
    {
        try
        {
#pragma warning disable SYSLIB0057 // İmzalı dosyadan sertifika okumanın tek yerleşik yolu
            using var cert = new X509Certificate2(X509Certificate.CreateFromSignedFile(path));
#pragma warning restore SYSLIB0057
            return cert.GetNameInfo(X509NameType.SimpleName, false);
        }
        catch (CryptographicException) { return null; }
    }

    /// <summary>Windows'un kendi dosyalarının çoğu imzayı dosyanın içinde değil katalogda taşır.</summary>
    private static bool IsInCatalog(string path)
    {
        if (!Native.CryptCATAdminAcquireContext2(out var admin, IntPtr.Zero, "SHA256", IntPtr.Zero, 0)) return false;
        try
        {
            using var file = File.OpenHandle(path);
            var size = 0;
            Native.CryptCATAdminCalcHashFromFileHandle2(admin, file, ref size, null, 0);
            if (size == 0) return false;
            var hash = new byte[size];
            if (!Native.CryptCATAdminCalcHashFromFileHandle2(admin, file, ref size, hash, 0)) return false;
            var catalog = Native.CryptCATAdminEnumCatalogFromHash(admin, hash, size, 0, IntPtr.Zero);
            if (catalog == IntPtr.Zero) return false;
            Native.CryptCATAdminReleaseCatalogContext(admin, catalog, 0);
            return true;
        }
        finally { Native.CryptCATAdminReleaseContext(admin, 0); }
    }
}
