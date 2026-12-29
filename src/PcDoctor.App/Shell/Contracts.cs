namespace PcDoctor.App.Shell;

/// <summary>Onay penceresinde gösterilen her şey. Riskli işlem; açıklama, etki ve risk düzeyi olmadan sorulamaz.</summary>
public sealed record ConfirmRequest(
    string Title, string Explanation, string Impact, RiskLevel Risk, string ConfirmText,
    IReadOnlyList<string>? Items = null, string? Undo = null, bool Danger = false);

public interface IShell
{
    Task<bool> ConfirmAsync(ConfirmRequest request);
    void Toast(string message, Severity severity = Severity.Normal);
    void Navigate(string page, string? tab = null);
    /// <summary>Bir bulgunun önerdiği eylemi açar: sayfa anahtarı, Windows Ayarları adresi ya da yönetim konsolu.</summary>
    void OpenAction(string key);
}
