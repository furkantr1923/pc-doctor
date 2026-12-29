using System.Windows;
using System.Windows.Input;
using PcDoctor.App.ViewModels;

namespace PcDoctor.App.Shell;

/// <summary>Her zaman üstte duran, sürüklenebilir küçük izleme paneli.</summary>
public partial class MiniWindow : Window
{
    public MiniWindow(LiveMetrics live)
    {
        InitializeComponent();
        DataContext = live;
        var area = SystemParameters.WorkArea;
        Left = area.Right - Width - 16;
        Top = area.Top + 16;
        MouseLeftButtonDown += (_, e) => { if (e.ButtonState == MouseButtonState.Pressed) DragMove(); };
    }

    private void OnClose(object sender, RoutedEventArgs e) => Close();
}
