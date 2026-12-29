using System.Text;
using System.Text.Json;
using System.Windows;
using System.Windows.Media;
using System.Windows.Media.Imaging;
using System.Windows.Threading;
using PcDoctor.App.ViewModels;
using PcDoctor.Core.Reports;

namespace PcDoctor.App.Shell;

/// <summary>
/// `PCDoctor.exe --self-test klasör`: gerçek uygulamayı açar, bütün sayfa ve sekmeleri gezer, ana iş akışlarını çalıştırır,
/// ekran görüntülerini ve sonuç dosyasını yazar. Onay pencereleri varsayılan olarak REDDEDİLİR; hiçbir kullanıcı dosyası silinmez.
/// </summary>
internal sealed class SelfTest(Host host, MainViewModel vm, MainWindow window, string folder)
{
    private sealed record Step(string Name, bool Ok, string Detail);
    private readonly List<Step> _steps = [];
    private readonly List<string> _bindingErrors = [];

    private sealed class BindingListener(List<string> errors) : System.Diagnostics.TraceListener
    {
        public override void Write(string? message) { }
        public override void WriteLine(string? message) { if (message is not null) lock (errors) errors.Add(message); }
    }

    public async Task RunAsync()
    {
        Directory.CreateDirectory(folder);
        var code = 1;
        try
        {
            System.Diagnostics.PresentationTraceSources.Refresh();
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Switch.Level = System.Diagnostics.SourceLevels.Error;
            System.Diagnostics.PresentationTraceSources.DataBindingSource.Listeners.Add(new BindingListener(_bindingErrors));
            await Run();
            code = _steps.All(s => s.Ok) ? 0 : 1;
        }
        catch (Exception ex) { Add("beklenmeyen hata", false, ex.ToString()); }
        File.WriteAllText(Path.Combine(folder, "sonuc.json"), JsonSerializer.Serialize(new { Tarih = DateTime.Now, Surum = Host.Version, Windows = SystemInfoService.WindowsVersion().Name, Yonetici = ElevationService.IsElevated, Basarili = code == 0, Adimlar = _steps },
            new JsonSerializerOptions { WriteIndented = true, Encoder = System.Text.Encodings.Web.JavaScriptEncoder.UnsafeRelaxedJsonEscaping }), Encoding.UTF8);
        window.AllowClose = true;
        window.Close();
        host.Dispose();
        Application.Current.Shutdown(code);
    }

    private void Add(string name, bool ok, string detail = "") => _steps.Add(new Step(name, ok, detail));

    private async Task Check(string name, Func<Task<string>> work, int seconds = 120)
    {
        try { Add(name, true, await work().WaitAsync(TimeSpan.FromSeconds(seconds))); }
        catch (Exception ex) { Add(name, false, $"{ex.GetType().Name}: {ex.Message}"); }
    }

    private async Task Run()
    {
        var asked = new List<string>();
        vm.AutoAnswer = r => { asked.Add(r.Title); return false; };
        window.Width = 1360;
        window.Height = 860;
        window.Show();
        await vm.EnterAsync(vm.Current);
        await Idle();
        Add("uygulama açılışı", window.IsVisible, $"pencere {window.ActualWidth:0}×{window.ActualHeight:0}");

        await Check("canlı izleme (işlemci ve bellek)", async () =>
        {
            host.Settings.Current.RefreshSeconds = 1;
            host.Monitor.Start();
            for (var i = 0; i < 40 && host.Monitor.History.Count < 6; i++) await Task.Delay(500);
            var s = host.Monitor.Latest ?? throw new InvalidOperationException("örnek alınamadı");
            if (!s.Cpu.HasValue || !s.Ram.HasValue) throw new InvalidOperationException("işlemci ya da bellek okunamadı");
            return $"işlemci {s.Cpu.Format("%")}, bellek {s.Ram.Format("%")}, ekran kartı {s.Gpu.Format("%")}, disk {s.Disk.Format("%")}, işlemci ısısı {s.CpuTemp.Format("°C")}, ekran kartı ısısı {s.GpuTemp.Format("°C")}, fan {s.Fan.Format("")}";
        });
        await Check("donanım algılama", async () => { var h = await host.Info.GetAsync(); return $"{h.Cpu.Name} | {string.Join(", ", h.Gpus.Select(g => g.Name))} | {Tr.Bytes(h.MemoryBytes)} | {h.Windows}"; });
        await Check("tam sistem taraması", async () =>
        {
            await vm.Dashboard.FullScanCommand.ExecuteAsync(null);
            var r = host.Diagnostics.Last ?? throw new InvalidOperationException("sonuç yok");
            return $"{r.Findings.Count} bulgu, puan {r.Score?.Overall}, denetlenemeyen {r.Findings.Count(f => !f.Checked)}, {r.Duration.TotalSeconds:0.0} sn";
        }, 400);

        foreach (var page in vm.Pages)
            await Check("sayfa: " + page.Title, async () =>
            {
                vm.Current = page;
                await Settle(page);
                if (page.Tabs.Length == 0) { Shot(page.Key); return "1 görünüm"; }
                for (var i = 0; i < page.Tabs.Length; i++) { page.Tab = i; await Settle(page); Shot($"{page.Key}-{i + 1}"); }
                page.Tab = 0;
                return $"{page.Tabs.Length} sekme";
            }, 240);

        await Check("temizlik: tarama hiçbir şey silmez, onaysız silme olmaz", async () =>
        {
            var c = vm.Pages.OfType<CleanupViewModel>().Single();
            var root = Path.Combine(Environment.GetFolderPath(Environment.SpecialFolder.LocalApplicationData), "Temp", "pcd-oz-test");
            Directory.CreateDirectory(root);
            var file = Path.Combine(root, "eski.tmp");
            File.WriteAllText(file, "test");
            File.SetCreationTime(file, DateTime.Now.AddDays(-9));
            File.SetLastWriteTime(file, DateTime.Now.AddDays(-9));
            vm.Current = c;
            await c.ScanTempCommand.ExecuteAsync(null);
            var before = asked.Count;
            await c.CleanTempCommand.ExecuteAsync(null);
            var kept = File.Exists(file);
            Shot("cleanup-tarama");
            Directory.Delete(root, true);
            if (asked.Count == before) throw new InvalidOperationException("onay sorulmadı");
            if (!kept) throw new InvalidOperationException("onay verilmeden dosya silindi");
            return $"seçili {c.Total}; onay reddedildi, dosya yerinde";
        });
        await Check("depolama analizi ve kopya bulma", async () =>
        {
            var root = Path.Combine(folder, "ornek");
            Directory.CreateDirectory(root);
            foreach (var n in new[] { "video.mp4", "video-kopya.mp4", "belge.pdf" }) File.WriteAllBytes(Path.Combine(root, n), Enumerable.Repeat((byte)(n[0] == 'v' ? 1 : 2), 2_000_000).ToArray());
            var c = vm.Pages.OfType<CleanupViewModel>().Single();
            c.Folder = root;
            c.Tab = 1;
            await c.AnalyzeCommand.ExecuteAsync(null);
            await Idle();
            Shot("cleanup-analiz");
            c.Tab = 2;
            await c.FindDuplicatesCommand.ExecuteAsync(null);
            await Idle();
            Shot("cleanup-kopya");
            if (c.Analysis?.FileCount != 3 || c.Duplicates.Count != 2) throw new InvalidOperationException($"beklenmeyen sonuç: {c.Analysis?.FileCount} dosya, {c.Duplicates.Count} kopya");
            c.Tab = 0;
            return "3 dosya, 1 kopya grubu";
        });
        await Check("dosya inceleme", async () =>
        {
            var c = vm.Pages.OfType<SecurityViewModel>().Single();
            vm.Current = c;
            c.Tab = 2;
            await c.Inspect(Environment.ProcessPath!);
            await Idle();
            Shot("security-dosya");
            c.Tab = 0;
            return $"{c.Inspection?.DetectedType}, imza {c.Inspection?.Signature.State}, SHA-256 {c.Inspection?.Sha256[..12]}…";
        });
        await Check("performans analizi", async () => { var p = await PerformanceService.TopProcessesAsync(5); return string.Join(", ", p.Select(x => $"{x.Name} {Tr.Bytes(x.MemoryBytes)}")); });
        await Check("ağ: bağlantı yokken ya da varken çökmez", async () => { var f = await host.Network.DiagnoseAsync(); return string.Join(" | ", f.Select(x => $"{x.Title}: {x.Severity.Label()}")); });
        foreach (var format in Enum.GetValues<ReportFormat>())
            await Check("rapor: " + format, async () =>
            {
                var doc = await host.Reports.BuildAsync(ReportSections.All, false);
                var path = Path.Combine(folder, "rapor." + format.ToString().ToLowerInvariant());
                ReportBuilder.Save(doc, format, path);
                return $"{new FileInfo(path).Length} bayt, {doc.Sections.Count} bölüm";
            });
        await Check("ayarların kalıcılığı", () =>
        {
            var s = vm.Pages.OfType<SettingsViewModel>().Single();
            s.CpuTempLimit = 83; s.Accent = 1;
            var again = new SettingsStore(host.Paths).Current;
            var ok = again is { CpuTempLimit: 83, Accent: "buz" };
            s.Accent = 0;
            return ok ? Task.FromResult("yeniden okundu") : throw new InvalidOperationException("ayar kaydedilmedi");
        });
        await Check("sistem tepsisi ve mini panel", async () =>
        {
            using (var tray = new TrayIcon(() => { }, () => { }, () => { }, _ => { }, () => true, () => { })) tray.SetText("test");
            var mini = new MiniWindow(vm.Live);
            mini.Show();
            await Idle();
            Save(mini, "mini");
            mini.Close();
            return "simge oluşturuldu, panel açıldı";
        });
        await Check("onay penceresi", async () =>
        {
            vm.AutoAnswer = null;
            vm.Navigate("dashboard");
            var answer = vm.ConfirmAsync(new("Seçilen geçici dosyalar silinsin mi?", "Aşağıdaki dosyalar kalıcı olarak silinir. Kullanımda olanlar atlanır.", "Yaklaşık 1,24 GB alan açılır.", RiskLevel.Low, "Sil", ["Kullanıcı geçici dosyaları: 812 dosya, 1,24 GB"], "Geri alınamaz; yalnızca yeniden oluşturulabilen dosyalar listelenir.", true));
            await Idle();
            Shot("onay");
            vm.Dialog!.RejectCommand.Execute(null);
            return await answer ? throw new InvalidOperationException("vazgeç onay sayıldı") : "vazgeç = işlem yok";
        });
        Add("yönetici izni ayrımı", true, ElevationService.IsElevated ? "yükseltilmiş çalışıyor" : "standart yetkiyle çalışıyor; yönetici görevi istenmedi");
        await Check("kaynak kullanımı", async () =>
        {
            GC.Collect();
            using var p = System.Diagnostics.Process.GetCurrentProcess();
            var cpu = p.TotalProcessorTime;
            await Task.Delay(5000);
            p.Refresh();
            return $"bellek {Tr.Bytes(p.WorkingSet64)} (yönetilen {Tr.Bytes(GC.GetTotalMemory(false))}), boşta işlemci {Tr.Percent((p.TotalProcessorTime - cpu).TotalSeconds / 5 / Environment.ProcessorCount * 100, 1)}";
        });
        Add("arayüz bağlama hataları", _bindingErrors.Count == 0, string.Join(" || ", _bindingErrors.Distinct().Take(8)));
    }

    private static async Task Idle() { await Dispatcher.Yield(DispatcherPriority.ApplicationIdle); await Task.Delay(120); }

    private static async Task Settle(PageViewModel page)
    {
        await Idle();
        for (var i = 0; i < 600 && page.IsBusy; i++) await Task.Delay(200);
        await Idle();
    }

    private void Shot(string name) => Save(window, name);

    private void Save(Window w, string name)
    {
        w.UpdateLayout();
        var root = (FrameworkElement)w.Content;
        var visual = new DrawingVisual();
        using (var dc = visual.RenderOpen())
        {
            var r = new Rect(0, 0, root.ActualWidth, root.ActualHeight);
            dc.DrawRectangle(w.Background, null, r);
            dc.DrawRectangle(new VisualBrush(root) { Stretch = Stretch.None, AlignmentX = AlignmentX.Left, AlignmentY = AlignmentY.Top }, null, r);
        }
        var bitmap = new RenderTargetBitmap((int)(root.ActualWidth * 1.5), (int)(root.ActualHeight * 1.5), 144, 144, PixelFormats.Pbgra32);
        bitmap.Render(visual);
        var encoder = new PngBitmapEncoder();
        encoder.Frames.Add(BitmapFrame.Create(bitmap));
        using var file = File.Create(Path.Combine(folder, name + ".png"));
        encoder.Save(file);
    }
}
