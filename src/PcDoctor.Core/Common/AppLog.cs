using System.Text;

namespace PcDoctor.Core.Common;

public interface IAppLog
{
    void Info(string message);
    void Warn(string message);
    void Error(string message, Exception? ex = null);
}

/// <summary>Günlük başına bir dosya tutan, 14 günden eskileri silen basit yerel günlük. Ağ üzerinden hiçbir şey göndermez.</summary>
public sealed class AppLog(AppPaths paths, Func<DateTime>? clock = null) : IAppLog
{
    private readonly Lock _gate = new();
    private readonly Func<DateTime> _now = clock ?? (() => DateTime.Now);

    public void Info(string message) => Write("BİLGİ", message);
    public void Warn(string message) => Write("UYARI", message);
    public void Error(string message, Exception? ex = null) =>
        Write("HATA", ex is null ? message : $"{message} | {ex.GetType().Name}: {ex.Message}");

    private void Write(string level, string message)
    {
        var now = _now();
        // Satır sonlarını temizle: dışarıdan gelen metin sahte günlük satırı üretemesin.
        var line = $"{now:yyyy-MM-dd HH:mm:ss} [{level}] {message.ReplaceLineEndings(" / ")}{Environment.NewLine}";
        lock (_gate)
        {
            try { File.AppendAllText(Path.Combine(paths.Logs, $"pcdoctor-{now:yyyyMMdd}.log"), line, Encoding.UTF8); }
            catch (IOException) { }
            catch (UnauthorizedAccessException) { }
        }
    }

    public string ReadRecent(int maxLines = 500)
    {
        var lines = new List<string>();
        foreach (var file in Files().OrderByDescending(f => f))
        {
            try { lines.InsertRange(0, File.ReadAllLines(file, Encoding.UTF8)); }
            catch (IOException) { continue; }
            if (lines.Count >= maxLines) break;
        }
        return string.Join(Environment.NewLine, lines.TakeLast(maxLines));
    }

    public int Clear()
    {
        var count = 0;
        lock (_gate)
            foreach (var file in Files())
                try { File.Delete(file); count++; } catch (IOException) { }
        return count;
    }

    public void Prune(int keepDays = 14)
    {
        var limit = _now().AddDays(-keepDays);
        foreach (var file in Files())
            try { if (File.GetLastWriteTime(file) < limit) File.Delete(file); } catch (IOException) { }
    }

    private string[] Files() => Directory.GetFiles(paths.Logs, "pcdoctor-*.log");
}
