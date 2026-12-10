using Aquila.Services;
using Aquila.ViewModels.Pages;
using System.Windows.Controls;
using Wpf.Ui.Abstractions.Controls;

namespace Aquila.Views.Pages
{
    /// <summary>
    /// The app's Home: a summary of the machine for whoever opens Aquila, made of the starter page's widgets
    /// (<see cref="StarterPage.Across"/>) and wearing the dashboard's preset. Only to look at — editing is the pages'.
    /// Made when the page is shown, so it is always of the machine as it is, and let go when it is not, so nothing
    /// in it reads or draws unseen.
    /// </summary>
    public partial class DashboardPage : INavigableView<DashboardViewModel>
    {
        public DashboardViewModel ViewModel { get; }

        private readonly DesktopWidgetService _widgets;
        private readonly AquilaService _aquila;
        private readonly SettingsService _settings;

        public DashboardPage(DashboardViewModel viewModel, DesktopWidgetService widgets, AquilaService aquila,
            SettingsService settings)
        {
            ViewModel = viewModel;
            (_widgets, _aquila, _settings) = (widgets, aquila, settings);
            DataContext = this;

            InitializeComponent();

            // The width is not known at the first layout pass, so the summary is made when it is, and again when a
            // new width holds another number of columns; within one, the Viewbox only grows or shrinks it.
            Root.SizeChanged += (_, _) => Fill();
            Loaded += (_, _) => Fill();
            Unloaded += (_, _) => Empty();
        }

        private void Fill()
        {
            if (!IsLoaded || Root.ActualWidth <= 0) return;

            var page = StarterPage.Across(_aquila.State, Root.ActualWidth);
            var width = page.Count == 0 ? 0 : page.Max(w => w.X + w.Width);
            if (Summary.Children.Count > 0 && width == Summary.Width) return;

            Empty();
            foreach (var definition in page)
            {
                definition.Preset = _settings.Current.DashboardPresetId;
                if (_widgets.Build(definition, _aquila.State) is not { } element) continue;

                Canvas.SetLeft(element, definition.X);
                Canvas.SetTop(element, definition.Y);
                Summary.Children.Add(element);
            }
            (Summary.Width, Summary.Height) = (width, page.Count == 0 ? 0 : page.Max(w => w.Y + w.Height));
        }

        private void Empty()
        {
            foreach (UIElement element in Summary.Children) DesktopWidgetService.DetachSensor(element);
            Summary.Children.Clear();
        }
    }
}
