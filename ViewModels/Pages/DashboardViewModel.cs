using System.Windows.Threading;

namespace Aquila.ViewModels.Pages;

/// <summary>The Home's header — how long the machine has been on, the date, Customize. The summary under it is the
/// page's own (<see cref="Views.Pages.DashboardPage"/>).</summary>
public partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly WidgetsViewModel _pages;
    private readonly DispatcherTimer _clockTimer;

    public string SystemUptime
    {
        get
        {
            var t = TimeSpan.FromMilliseconds(Environment.TickCount64);
            return t.Days > 0
                ? $"{t.Days}d {t.Hours:D2}h {t.Minutes:D2}m"
                : $"{t.Hours:D2}h {t.Minutes:D2}m";
        }
    }

    public string CurrentDateTime => DateTime.Now.ToString("ddd, d MMM  HH:mm");

    /// <summary>The summary copied into a window of its own and opened in edit mode — showing or hiding cards included.
    /// </summary>
    [RelayCommand]
    private void Customize() => _pages.CustomizeHome();

    public DashboardViewModel(WidgetsViewModel pages)
    {
        _pages = pages;

        _clockTimer = new DispatcherTimer(DispatcherPriority.Background)
        {
            Interval = TimeSpan.FromMinutes(1)
        };
        _clockTimer.Tick += (_, _) =>
        {
            OnPropertyChanged(nameof(SystemUptime));
            OnPropertyChanged(nameof(CurrentDateTime));
        };
        _clockTimer.Start();
    }

    public void Dispose()
    {
        _clockTimer.Stop();
    }
}
