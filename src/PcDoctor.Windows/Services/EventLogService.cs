using System.Diagnostics.Eventing.Reader;

namespace PcDoctor.Windows.Services;

public sealed record EventGroup(string Provider, int Id, int Count, DateTime Last, string Message, bool Critical);

public static class EventLogService
{
    /// <summary>Son günlerdeki kritik ve hata düzeyindeki sistem olaylarını kaynağa göre gruplar.</summary>
    public static Task<(List<EventGroup> Items, string? Error)> SystemErrorsAsync(int days = 7) => Task.Run(() =>
    {
        try
        {
            var query = new EventLogQuery("System", PathType.LogName, $"*[System[(Level=1 or Level=2) and TimeCreated[timediff(@SystemTime) <= {days * 86_400_000L}]]]") { ReverseDirection = true };
            using var reader = new EventLogReader(query);
            var groups = new Dictionary<(string, int), (int Count, DateTime Last, string Message, bool Critical)>();
            var limit = 3000;
            while (limit-- > 0 && reader.ReadEvent() is { } e)
                using (e)
                {
                    var key = (e.ProviderName ?? "?", e.Id);
                    if (groups.TryGetValue(key, out var g)) { groups[key] = g with { Count = g.Count + 1 }; continue; }
                    string? text = null;
                    try { text = e.FormatDescription(); } catch (EventLogException) { }
                    var first = (text ?? "Açıklama yok").Split('\n', 2)[0].Trim();
                    groups[key] = (1, e.TimeCreated ?? DateTime.Now, first.Length > 240 ? first[..240] + "…" : first, e.Level == 1);
                }
            return (groups.Select(g => new EventGroup(g.Key.Item1, g.Key.Item2, g.Value.Count, g.Value.Last, g.Value.Message, g.Value.Critical)).OrderByDescending(g => g.Critical).ThenByDescending(g => g.Count).ToList(), (string?)null);
        }
        catch (Exception ex) when (ex is EventLogException or UnauthorizedAccessException or InvalidOperationException or DllNotFoundException or EntryPointNotFoundException or PlatformNotSupportedException)
        { return ([], ex.Message.Trim()); }
    });
}
