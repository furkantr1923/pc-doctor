using System.Text.Json;

namespace PcDoctor.Core.Common;

/// <summary>Uygulamanın Windows'ta yaptığı geri alınabilir bir değişiklik.</summary>
public sealed record ChangeRecord(Guid Id, DateTime Time, string Key, string Target, string Title, string Previous, string Next, bool Reverted = false);

public sealed class ChangeJournal
{
    private static readonly JsonSerializerOptions Json = new() { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping };
    private readonly string _path;
    private readonly List<ChangeRecord> _items;
    private readonly Lock _gate = new();

    public ChangeJournal(AppPaths paths)
    {
        _path = paths.Changes;
        try { _items = File.Exists(_path) ? JsonSerializer.Deserialize<List<ChangeRecord>>(File.ReadAllText(_path)) ?? [] : []; }
        catch (Exception ex) when (ex is JsonException or IOException)
        {
            try { File.Copy(_path, _path + ".bozuk", true); } catch (IOException) { }
            _items = [];
        }
    }

    public IReadOnlyList<ChangeRecord> Items { get { lock (_gate) return _items.OrderByDescending(i => i.Time).ToList(); } }

    public ChangeRecord Record(string key, string target, string title, string previous, string next)
    {
        var record = new ChangeRecord(Guid.NewGuid(), DateTime.Now, key, target, title, previous, next);
        lock (_gate) { _items.Add(record); if (_items.Count > 500) _items.RemoveRange(0, _items.Count - 500); Save(); }
        return record;
    }

    public void MarkReverted(Guid id)
    {
        lock (_gate)
        {
            var i = _items.FindIndex(x => x.Id == id);
            if (i < 0) return;
            _items[i] = _items[i] with { Reverted = true };
            Save();
        }
    }

    private void Save() => AtomicFile.WriteAllText(_path, JsonSerializer.Serialize(_items, Json));
}
