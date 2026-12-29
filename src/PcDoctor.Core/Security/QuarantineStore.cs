using System.Security.Cryptography;
using System.Text.Json;
using PcDoctor.Core.Cleanup;
using PcDoctor.Core.Common;
using PcDoctor.Core.Models;

namespace PcDoctor.Core.Security;

public sealed record QuarantineItem(Guid Id, string OriginalPath, long Size, string Sha256, DateTime QuarantinedAt,
    DateTime CreatedUtc, DateTime ModifiedUtc, FileAttributes Attributes, string Reason)
{
    public string FileName => Path.GetFileName(OriginalPath);
}

/// <summary>
/// Dosyayı çalıştırılamaz hale getirip (baytlar XOR ile maskelenir) ayrı klasöre taşır.
/// Özgün konum, tarih ve öznitelikler saklanır; geri yüklemede özet değeri doğrulanır.
/// Maskeleme bir şifreleme değildir, yalnızca yanlışlıkla çalıştırılmayı engeller.
/// </summary>
public sealed class QuarantineStore(AppPaths paths, PathGuard guard, IAppLog? log = null)
{
    private const byte Mask = 0xA5;

    private string DataPath(Guid id) => Path.Combine(paths.Quarantine, id.ToString("N") + ".pcdq");
    private string MetaPath(Guid id) => Path.Combine(paths.Quarantine, id.ToString("N") + ".json");

    public IReadOnlyList<QuarantineItem> List()
    {
        var items = new List<QuarantineItem>();
        foreach (var meta in Directory.GetFiles(paths.Quarantine, "*.json"))
        {
            try
            {
                var item = JsonSerializer.Deserialize<QuarantineItem>(File.ReadAllText(meta));
                if (item is not null && File.Exists(DataPath(item.Id))) items.Add(item);
            }
            catch (Exception ex) when (ex is JsonException or IOException) { }
        }
        return items.OrderByDescending(i => i.QuarantinedAt).ToList();
    }

    public async Task<OperationResult> AddAsync(string path, string reason, CancellationToken ct = default)
    {
        path = Path.GetFullPath(path);
        if (guard.IsProtected(path))
            return OperationResult.Fail("Bu dosya Windows'a ya da kurulu bir programa ait. Karantinaya alınması sistemi bozabilir, bu yüzden engellendi.");
        var id = Guid.NewGuid();
        try
        {
            var info = new FileInfo(path);
            if (!info.Exists) return OperationResult.Fail("Dosya bulunamadı.");
            if ((info.Attributes & FileAttributes.ReparsePoint) != 0) return OperationResult.Fail("Bu bir bağlantı; karantinaya alınamaz.");
            var (created, modified, attributes, size) = (info.CreationTimeUtc, info.LastWriteTimeUtc, info.Attributes, info.Length);

            var hash = await TransformAsync(path, DataPath(id), hashInput: true, ct);
            var item = new QuarantineItem(id, path, size, hash, DateTime.Now, created, modified, attributes, reason);
            AtomicFile.WriteAllText(MetaPath(id), JsonSerializer.Serialize(item));
            // Yedek ve kayıt diske yazıldıktan SONRA özgün dosya silinir.
            if (info.IsReadOnly) info.IsReadOnly = false;
            File.Delete(path);
            log?.Info($"Karantinaya alındı: {path}");
            return OperationResult.Ok($"“{item.FileName}” karantinaya alındı. İstersen geri yükleyebilirsin.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            TryDelete(DataPath(id)); TryDelete(MetaPath(id));
            log?.Error($"Karantina başarısız: {path}", ex);
            return ex is OperationCanceledException ? OperationResult.Cancel() : OperationResult.Fail($"Dosya karantinaya alınamadı: {ex.Message}");
        }
    }

    public async Task<OperationResult> RestoreAsync(Guid id, CancellationToken ct = default)
    {
        var item = List().FirstOrDefault(i => i.Id == id);
        if (item is null) return OperationResult.Fail("Karantina kaydı bulunamadı.");
        if (File.Exists(item.OriginalPath)) return OperationResult.Fail("Özgün konumda aynı adlı bir dosya var; üzerine yazılmadı.");
        var temp = item.OriginalPath + ".pcd-geri";
        try
        {
            Directory.CreateDirectory(Path.GetDirectoryName(item.OriginalPath)!);
            var hash = await TransformAsync(DataPath(id), temp, hashInput: false, ct);
            if (!string.Equals(hash, item.Sha256, StringComparison.OrdinalIgnoreCase))
            {
                TryDelete(temp);
                return OperationResult.Fail("Karantinadaki kopya bozulmuş (özet değeri tutmuyor); geri yüklenmedi.");
            }
            File.Move(temp, item.OriginalPath, overwrite: false);
            File.SetCreationTimeUtc(item.OriginalPath, item.CreatedUtc);
            File.SetLastWriteTimeUtc(item.OriginalPath, item.ModifiedUtc);
            File.SetAttributes(item.OriginalPath, item.Attributes);
            Remove(id);
            log?.Info($"Karantinadan geri yüklendi: {item.OriginalPath}");
            return OperationResult.Ok($"“{item.FileName}” özgün konumuna geri yüklendi.");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or OperationCanceledException)
        {
            TryDelete(temp);
            return OperationResult.Fail($"Geri yüklenemedi: {ex.Message}");
        }
    }

    /// <summary>Karantinadaki kopyayı kalıcı olarak siler. Çağıran önce onay almalıdır.</summary>
    public OperationResult Purge(Guid id)
    {
        var item = List().FirstOrDefault(i => i.Id == id);
        if (item is null) return OperationResult.Fail("Karantina kaydı bulunamadı.");
        Remove(id);
        log?.Info($"Karantinadan kalıcı silindi: {item.OriginalPath}");
        return OperationResult.Ok($"“{item.FileName}” kalıcı olarak silindi.");
    }

    private void Remove(Guid id) { TryDelete(DataPath(id)); TryDelete(MetaPath(id)); }
    private static void TryDelete(string path) { try { File.Delete(path); } catch (IOException) { } catch (UnauthorizedAccessException) { } }

    private static async Task<string> TransformAsync(string source, string target, bool hashInput, CancellationToken ct)
    {
        await using var input = new FileStream(source, FileMode.Open, FileAccess.Read, FileShare.Read, 128 * 1024, true);
        await using var output = new FileStream(target, FileMode.CreateNew, FileAccess.Write, FileShare.None, 128 * 1024, true);
        using var hash = IncrementalHash.CreateHash(HashAlgorithmName.SHA256);
        var buffer = new byte[128 * 1024];
        int read;
        while ((read = await input.ReadAsync(buffer, ct)) > 0)
        {
            if (hashInput) hash.AppendData(buffer, 0, read);
            for (var i = 0; i < read; i++) buffer[i] ^= Mask;
            if (!hashInput) hash.AppendData(buffer, 0, read);
            await output.WriteAsync(buffer.AsMemory(0, read), ct);
        }
        return Convert.ToHexString(hash.GetHashAndReset());
    }
}
