using System.Text;
using System.Text.Json;

namespace PcDoctor.Core.Common;

public enum HistoryKind { Diagnostic, Cleanup, Optimization, Security, Driver, Maintenance, Gaming }

public sealed record HistoryEntry(DateTime Time, HistoryKind Kind, string Title, string Detail, long Bytes = 0, bool Success = true);

/// <summary>İşlem geçmişi: her satırı bir JSON kaydı olan, sona ekleyerek yazılan dosya.</summary>
public sealed class HistoryStore(AppPaths paths)
{
    private const int MaxEntries = 2000;
    private static readonly JsonSerializerOptions Json = new() { Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly Lock _gate = new();

    public event Action<HistoryEntry>? Added;

    public void Add(HistoryEntry entry)
    {
        lock (_gate)
            try { File.AppendAllText(paths.History, JsonSerializer.Serialize(entry, Json) + "\n", Encoding.UTF8); }
            catch (IOException) { }
        Added?.Invoke(entry);
    }

    public IReadOnlyList<HistoryEntry> Read(HistoryKind? kind = null, int take = 200)
    {
        string[] lines;
        lock (_gate)
        {
            if (!File.Exists(paths.History)) return [];
            try { lines = File.ReadAllLines(paths.History, Encoding.UTF8); } catch (IOException) { return []; }
            if (lines.Length > MaxEntries * 2)
            {
                lines = lines[^MaxEntries..];
                try { AtomicFile.WriteAllText(paths.History, string.Join('\n', lines) + "\n"); } catch (IOException) { }
            }
        }
        var result = new List<HistoryEntry>();
        for (var i = lines.Length - 1; i >= 0 && result.Count < take; i--)
        {
            if (string.IsNullOrWhiteSpace(lines[i])) continue;
            // Bozuk satır bütün geçmişi okunamaz yapmasın.
            HistoryEntry? entry;
            try { entry = JsonSerializer.Deserialize<HistoryEntry>(lines[i], Json); } catch (JsonException) { continue; }
            if (entry is not null && (kind is null || entry.Kind == kind)) result.Add(entry);
        }
        return result;
    }
}
