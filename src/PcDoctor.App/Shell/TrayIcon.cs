using System.Windows;
using Forms = System.Windows.Forms;

namespace PcDoctor.App.Shell;

/// <summary>Saatin yanındaki simge, menü ve Windows bildirimleri.</summary>
public sealed class TrayIcon : IDisposable
{
    private readonly Forms.NotifyIcon _icon;

    public TrayIcon(Action open, Action mini, Action scan, Action<bool> monitoring, Func<bool> isMonitoring, Action exit)
    {
        using var stream = Application.GetResourceStream(new Uri("pack://application:,,,/PCDoctor;component/Assets/pcdoctor.ico"))!.Stream;
        var menu = new Forms.ContextMenuStrip();
        menu.Items.Add("PC Doctor'u aç", null, (_, _) => open());
        menu.Items.Add("Mini panel", null, (_, _) => mini());
        menu.Items.Add("Sistemi tara", null, (_, _) => scan());
        var watch = new Forms.ToolStripMenuItem("Canlı izleme") { CheckOnClick = true };
        watch.Click += (_, _) => monitoring(watch.Checked);
        menu.Items.Add(watch);
        menu.Items.Add(new Forms.ToolStripSeparator());
        menu.Items.Add("Çıkış", null, (_, _) => exit());
        menu.Opening += (_, _) => watch.Checked = isMonitoring();
        _icon = new Forms.NotifyIcon { Icon = new System.Drawing.Icon(stream, Forms.SystemInformation.SmallIconSize), Text = "PC Doctor", ContextMenuStrip = menu, Visible = true };
        _icon.DoubleClick += (_, _) => open();
        _icon.BalloonTipClicked += (_, _) => open();
    }

    public void Notify(string title, string text, bool warning) => _icon.ShowBalloonTip(6000, title, text, warning ? Forms.ToolTipIcon.Warning : Forms.ToolTipIcon.Info);

    /// <summary>İpucu metni Windows'ta en çok 127 karakterdir.</summary>
    public void SetText(string text) => _icon.Text = text.Length > 127 ? text[..127] : text;

    public void Dispose() { _icon.Visible = false; _icon.ContextMenuStrip?.Dispose(); _icon.Dispose(); }
}
