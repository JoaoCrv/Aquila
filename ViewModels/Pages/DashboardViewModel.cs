using Aquila.Services;
using Aquila.Views.Windows;
using Microsoft.Extensions.DependencyInjection;
using Wpf.Ui.Controls;
using System.Windows.Threading;

namespace Aquila.ViewModels.Pages;

/// <summary>The Home's header — how long the machine has been on, the date, the dashboard window's button. The
/// summary under it is the page's own (<see cref="Views.Pages.DashboardPage"/>).</summary>
public partial class DashboardViewModel : ObservableObject, IDisposable
{
    private readonly AquilaService _aquila;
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

    public bool IsDashboardWindowVisible =>
        Application.Current.Windows.OfType<DashboardWindow>().Any(w => w.IsVisible);

    /// <summary>
    /// A screen, not an arrow: the button opens a dashboard on a display, and the old ArrowExpand /
    /// Dismiss pair said "expand" and "close" without ever saying what.
    ///
    /// The two states keep the same family rather than collapsing to one icon, because the dashboard
    /// window may be sitting on a second screen the user is not looking at — the button is then the
    /// only thing that knows whether it is open.
    /// </summary>
    public SymbolRegular DashboardToggleIcon =>
        IsDashboardWindowVisible ? SymbolRegular.DualScreenDismiss24 : SymbolRegular.Desktop24;

    public string DashboardToggleTooltip =>
        IsDashboardWindowVisible ? "Close dashboard" : "Open dashboard";

    /// <summary>
    /// Shows or hides the dashboard window, and nothing else.
    ///
    /// It used to switch dashboard mode on the way past, which quietly moved the whole application into
    /// the tray and set it to start with Windows. That is right for someone setting Aquila up as an
    /// appliance and wrong for someone opening a dashboard while they play a game — and both press the
    /// same button. Configuring the app is a decision, made once, in Settings; this is an action.
    /// </summary>
    [RelayCommand]
    private void ToggleDashboard()
    {
        var dw = App.Services.GetRequiredService<DashboardWindow>();

        if (dw.IsVisible) dw.Hide();
        else { dw.Show(); dw.Activate(); }

        NotifyDashboardToggle();
    }

    private void NotifyDashboardToggle()
    {
        OnPropertyChanged(nameof(IsDashboardWindowVisible));
        OnPropertyChanged(nameof(DashboardToggleIcon));
        OnPropertyChanged(nameof(DashboardToggleTooltip));
    }

    public DashboardViewModel(AquilaService aquila)
    {
        _aquila = aquila;
        _aquila.DataUpdated += NotifyDashboardToggle;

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
        _aquila.DataUpdated -= NotifyDashboardToggle;
    }
}
