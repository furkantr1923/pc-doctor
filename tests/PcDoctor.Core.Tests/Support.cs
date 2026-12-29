using PcDoctor.Core.Common;
using PcDoctor.Core.Models;
using PcDoctor.Core.Monitoring;

namespace PcDoctor.Core.Tests;

/// <summary>Her test kendi geçici klasöründe çalışır ve sonunda siler.</summary>
public abstract class TempDir : IDisposable
{
    protected string Dir { get; } = Directory.CreateTempSubdirectory("pcd-test-").FullName;
    protected AppPaths Paths => new(Path.Combine(Dir, "veri"));

    protected string Write(string relative, int size = 100, int ageDays = 10, byte fill = 1)
    {
        var path = Path.Combine(Dir, relative.Replace('/', Path.DirectorySeparatorChar));
        Directory.CreateDirectory(Path.GetDirectoryName(path)!);
        File.WriteAllBytes(path, Enumerable.Repeat(fill, size).ToArray());
        var t = DateTime.Now.AddDays(-ageDays);
        File.SetCreationTime(path, t);
        File.SetLastWriteTime(path, t);
        return path;
    }

    public void Dispose()
    {
        try { Directory.Delete(Dir, true); } catch (IOException) { } catch (UnauthorizedAccessException) { }
        GC.SuppressFinalize(this);
    }

    protected static MetricSample Sample(DateTime time, Reading? cpuTemp = null, Reading? cpu = null, Reading? ram = null) => new(
        time, cpu ?? Reading.Measured(10), Reading.Unsupported(), ram ?? Reading.Measured(40), Reading.Measured(1),
        cpuTemp ?? Reading.Unsupported(), Reading.Unsupported(), Reading.Unsupported(), Reading.Unsupported(), Reading.Unsupported(),
        8e9, 16e9, 1000, 2000, 0, 0);
}
