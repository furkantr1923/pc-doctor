using System.ComponentModel;
using System.Windows;
using System.Windows.Input;
using System.Windows.Threading;
using PcDoctor.App.ViewModels;

namespace PcDoctor.App.Shell;

public partial class MainWindow : Window
{
    private readonly MainViewModel _vm;
    private readonly SettingsStore _settings;

    public MainWindow(MainViewModel vm, SettingsStore settings)
    {
        InitializeComponent();
        DataContext = _vm = vm;
        _settings = settings;
        vm.PropertyChanged += OnViewModelChanged;
        StateChanged += (_, _) =>
        {
            // Özel çerçevede ekranı kaplayınca kenarlar taşar; payı geri ver.
            Root.Margin = WindowState == WindowState.Maximized ? new Thickness(7) : new Thickness(0);
            UpdateVisibility();
        };
        IsVisibleChanged += (_, _) => UpdateVisibility();
        PreviewKeyDown += OnKey;
    }

    /// <summary>Uygulama tümüyle kapanıyorsa true: tepsiye gizlenme.</summary>
    public bool AllowClose { get; set; }

    private void UpdateVisibility()
    {
        _vm.Live.IsVisible = (IsVisible && WindowState != WindowState.Minimized) || ((App)Application.Current).MiniVisible;
        if (_vm.Live.IsVisible) _vm.Live.Refresh();
    }

    private void OnViewModelChanged(object? sender, PropertyChangedEventArgs e)
    {
        if (e.PropertyName == nameof(MainViewModel.Current)) Scroller.ScrollToTop();
        if (e.PropertyName == nameof(MainViewModel.Dialog) && _vm.Dialog is not null)
            Dispatcher.BeginInvoke(DispatcherPriority.Input, () => CancelButton.Focus()); // varsayılan odak güvenli seçenekte
    }

    private void OnKey(object sender, KeyEventArgs e)
    {
        if (e.Key == Key.Escape && _vm.Dialog is { } d) { d.RejectCommand.Execute(null); e.Handled = true; }
    }

    private void OnMinimize(object sender, RoutedEventArgs e) => WindowState = WindowState.Minimized;
    private void OnMaximize(object sender, RoutedEventArgs e) => WindowState = WindowState == WindowState.Maximized ? WindowState.Normal : WindowState.Maximized;
    private void OnClose(object sender, RoutedEventArgs e) => Close();

    protected override void OnClosing(CancelEventArgs e)
    {
        base.OnClosing(e);
        if (AllowClose) return;
        e.Cancel = true;
        if (_settings.Current.CloseToTray) Hide();
        else Dispatcher.BeginInvoke(((App)Application.Current).ExitCompletely);
    }
}
