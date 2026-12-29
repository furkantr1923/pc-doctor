using System.Diagnostics;
using System.Text;

namespace PcDoctor.Windows.Interop;

public sealed record ProcessResult(int ExitCode, string Output, bool TimedOut = false, bool Cancelled = false, string? StartError = null);

/// <summary>
/// Windows araçlarını güvenli çalıştırır: tam yol, kabuk yok, bağımsız değişkenler tek tek verilir.
/// </summary>
public static class ProcessRunner
{
    static ProcessRunner() => Encoding.RegisterProvider(CodePagesEncodingProvider.Instance);

    public static Encoding Oem
    {
        get { try { return Encoding.GetEncoding((int)Native.GetOEMCP()); } catch (Exception ex) when (ex is ArgumentException or NotSupportedException) { return Encoding.UTF8; } }
    }

    public static string System32(string file) => Path.Combine(Environment.SystemDirectory, file);

    public static async Task<ProcessResult> RunAsync(string file, IEnumerable<string> args, TimeSpan timeout,
        Encoding? encoding = null, Action<string>? onText = null, CancellationToken ct = default)
    {
        var info = new ProcessStartInfo(file)
        {
            UseShellExecute = false, CreateNoWindow = true, RedirectStandardOutput = true, RedirectStandardError = true,
            StandardOutputEncoding = encoding ?? Oem, StandardErrorEncoding = encoding ?? Oem,
        };
        foreach (var a in args) info.ArgumentList.Add(a);

        using var process = new Process { StartInfo = info };
        try { process.Start(); }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException) { return new(-1, "", StartError: ex.Message); }

        var output = new StringBuilder();
        async Task Pump(StreamReader reader)
        {
            var buffer = new char[512];
            int n;
            while ((n = await reader.ReadAsync(buffer)) > 0)
            {
                var text = new string(buffer, 0, n);
                lock (output) output.Append(text);
                onText?.Invoke(text);
            }
        }
        var pumps = Task.WhenAll(Pump(process.StandardOutput), Pump(process.StandardError));
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(ct);
        limit.CancelAfter(timeout);
        try
        {
            await process.WaitForExitAsync(limit.Token);
            await pumps;
            return new(process.ExitCode, output.ToString());
        }
        catch (OperationCanceledException)
        {
            try { process.Kill(entireProcessTree: true); } catch (InvalidOperationException) { } catch (System.ComponentModel.Win32Exception) { }
            lock (output) return new(-1, output.ToString(), TimedOut: !ct.IsCancellationRequested, Cancelled: ct.IsCancellationRequested);
        }
    }

    /// <summary>Belge, web adresi ya da Ayarlar sayfasını varsayılan uygulamayla açar.</summary>
    public static bool Open(string target, string? arguments = null)
    {
        try { using var _ = Process.Start(new ProcessStartInfo(target, arguments ?? "") { UseShellExecute = true }); return true; }
        catch (Exception ex) when (ex is System.ComponentModel.Win32Exception or FileNotFoundException or InvalidOperationException) { return false; }
    }

    public static void Reveal(string path)
    {
        // Explorer özel sözdizimi ister; yol tırnak içeremez (NTFS yasaklar), bu yüzden güvenli.
        if (path.Contains('"')) return;
        try { using var _ = Process.Start(new ProcessStartInfo("explorer.exe") { Arguments = Directory.Exists(path) ? $"\"{path}\"" : $"/select,\"{path}\"" }); }
        catch (System.ComponentModel.Win32Exception) { }
    }
}
