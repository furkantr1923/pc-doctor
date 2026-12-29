using PcDoctor.Core.Models;

namespace PcDoctor.Core.Common;

/// <summary>SFC ve DISM çıktılarını yorumlar. Emin olunamayan çıktı "belirsiz" sayılır, "sağlam" denmez.</summary>
public static class ToolOutput
{
    public static (Severity Severity, string Message) InterpretSfc(string output)
    {
        var t = Squash(output);
        if (Has(t, "did not find any integrity violations", "bütünlük ihlali bulamadı", "bütünlük ihlali bulmadı", "tümlük ihlali bulamadı"))
            return (Severity.Normal, "Windows sistem dosyalarında bütünlük sorunu bulunmadı.");
        if (Has(t, "successfully repaired", "başarıyla onardı", "başarılı şekilde onardı"))
            return (Severity.Information, "Bozuk sistem dosyaları bulundu ve onarıldı. Bilgisayarı yeniden başlatman önerilir.");
        if (Has(t, "unable to fix", "onaramadı", "düzeltemedi"))
            return (Severity.Critical, "Bozuk dosyalar bulundu ama bir kısmı onarılamadı. DISM onarımını çalıştırıp SFC'yi yeniden dene.");
        if (Has(t, "found integrity violations", "found corrupt files", "bütünlük ihlalleri buldu", "bozuk dosyalar buldu", "bozuk dosya buldu"))
            return (Severity.Warning, "Sistem dosyalarında bütünlük sorunu bulundu. SFC onarımı önerilir.");
        if (Has(t, "requires a reboot", "system repair pending", "yeniden başlatma", "bekleyen bir sistem onarım"))
            return (Severity.Warning, "Bekleyen bir onarım var. Bilgisayarı yeniden başlatıp tekrar dene.");
        return (Severity.Information, "Sonuç otomatik yorumlanamadı; aşağıdaki özgün çıktıya bak.");
    }

    /// <summary>DISM her zaman /English ile çalıştırılır, bu yüzden metin dilden bağımsızdır.</summary>
    public static (Severity Severity, string Message) InterpretDism(string output, int exitCode)
    {
        var t = Squash(output);
        if (Has(t, "no component store corruption detected")) return (Severity.Normal, "Windows bileşen deposu sağlam.");
        if (Has(t, "component store is repairable")) return (Severity.Warning, "Bileşen deposunda onarılabilir bozulma var. DISM onarımı önerilir.");
        if (Has(t, "component store cannot be repaired")) return (Severity.Critical, "Bileşen deposu onarılamaz durumda. Windows'un yerinde yükseltmeyle onarılması gerekebilir.");
        if (Has(t, "the restore operation completed successfully")) return (Severity.Normal, "DISM onarımı başarıyla tamamlandı.");
        if (exitCode != 0) return (Severity.Warning, $"DISM hata koduyla bitti: 0x{exitCode:X8}.");
        return (Severity.Information, "Sonuç otomatik yorumlanamadı; aşağıdaki özgün çıktıya bak.");
    }

    private static bool Has(string text, params string[] needles) => needles.Any(n => text.Contains(n, StringComparison.OrdinalIgnoreCase));
    private static string Squash(string s) => string.Join(' ', s.Replace("\0", "").Split((char[]?)null, StringSplitOptions.RemoveEmptyEntries));
}
