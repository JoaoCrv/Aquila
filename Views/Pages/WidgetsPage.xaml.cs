using System.Threading.Tasks;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Input;
using System.Windows.Threading;
using Aquila.Services;
using Aquila.ViewModels.Pages;
using Wpf.Ui.Abstractions.Controls;

namespace Aquila.Views.Pages
{
    public partial class WidgetsPage : INavigableView<WidgetsViewModel>, INavigationAware
    {
        public WidgetsViewModel ViewModel { get; }

        public WidgetsPage(WidgetsViewModel viewModel)
        {
            ViewModel = viewModel;
            DataContext = this;
            InitializeComponent();
        }

        // Rebuilt when shown, so the sensors are populated: the view model may be constructed before the
        // first poll tick, and a list built then would call every reading missing.
        public Task OnNavigatedToAsync()
        {
            ViewModel.Shown();
            return Task.CompletedTask;
        }

        public Task OnNavigatedFromAsync()
        {
            ViewModel.Hidden();
            return Task.CompletedTask;
        }

        /// <summary>A right click on a page chooses it and opens what can be done to it.</summary>
        private void PageTile_RightClick(object sender, MouseButtonEventArgs e)
        {
            if (sender is not FrameworkElement { DataContext: PageCard card }) return;
            ViewModel.ChoosePageCommand.Execute(card);
            OpenPageMenu();
            e.Handled = true;
        }

        private void More_Click(object sender, RoutedEventArgs e) => OpenPageMenu();

        /// <summary>
        /// The chosen page's menu, built when it opens: what it offers depends on where the page stands — first, last,
        /// shown, on a screen not connected. At the pointer, since choosing the page rebuilt the tile it was opened on.
        /// </summary>
        private void OpenPageMenu()
        {
            var menu = new ContextMenu { PlacementTarget = this, Placement = PlacementMode.MousePoint };

            void Add(ItemsControl to, string header, bool enabled, System.Action act)
            {
                var item = new MenuItem { Header = header, IsEnabled = enabled };
                item.Click += (_, _) => act();
                to.Items.Add(item);
            }

            Add(menu, "Show", ViewModel.CanShow, () => ViewModel.ShowPageCommand.Execute(null));
            Add(menu, "Rename", true, RenameInPlace);
            Add(menu, "Duplicate", true, () => ViewModel.DuplicatePageCommand.Execute(null));
            Add(menu, "Move left", ViewModel.CanMoveLeft, () => ViewModel.MovePageCommand.Execute("-1"));
            Add(menu, "Move right", ViewModel.CanMoveRight, () => ViewModel.MovePageCommand.Execute("1"));

            if (ViewModel.MoveTargets is { Count: > 0 } targets)
            {
                var move = new MenuItem { Header = "Move to" };
                foreach (var screen in targets)
                    Add(move, screen.Label, true, () => ViewModel.MovePageToCommand.Execute(screen));
                menu.Items.Add(move);
            }

            Add(menu, "Export…", true, () => Export("Export page", ViewModel.Chosen?.Name ?? "", ViewModel.ExportPage));

            menu.Items.Add(new Separator());
            Add(menu, "Delete", true, () => ViewModel.DeletePageCommand.Execute(null));
            menu.IsOpen = true;
        }

        /// <summary>A folder's own button: the folder as a card.</summary>
        private void ExportFolder_Click(object sender, RoutedEventArgs e)
        {
            if (sender is FrameworkElement { DataContext: FolderGroup folder })
                Export("Export card", folder.Name, path => ViewModel.ExportFolder(folder, path));
        }

        /// <summary>Reads a pack, says what it brings and where it goes, and brings it in when asked to.</summary>
        private async void Import_Click(object sender, RoutedEventArgs e)
        {
            var owner = Window.GetWindow(this);
            var dialog = new Microsoft.Win32.OpenFileDialog
            {
                Title = "Import", Filter = PackService.OpenFilter, Multiselect = false, CheckFileExists = true,
            };
            if (dialog.ShowDialog(owner) != true) return;

            if (ViewModel.ReadPack(dialog.FileName) is not { } pack)
            {
                await Dialogs.Tell("Import", "That file could not be read as an Aquila pack.", owner);
                return;
            }
            if (!await Dialogs.Ask("Import", ViewModel.Describe(pack), "Import", "Not now", owner)) return;

            try { ViewModel.Import(pack); }
            catch (System.Exception ex) { await Dialogs.Tell("Import", $"The pack could not be brought in. {ex.Message}", owner); }
        }

        /// <summary>Asks where a pack goes and writes it there. A failure says why: the file system's reasons — a
        /// folder that vanished, a file held open — are the only ones left, and "export failed" alone says nothing.
        /// </summary>
        private async void Export(string title, string name, System.Action<string> write)
        {
            var owner = Window.GetWindow(this);
            var dialog = new Microsoft.Win32.SaveFileDialog
            {
                Title = title, Filter = PackService.Filter, FileName = PackService.FileNameFor(name),
                DefaultExt = ".zip", AddExtension = true,
            };
            if (dialog.ShowDialog(owner) != true) return;

            try { write(dialog.FileName); }
            catch (System.Exception ex) { await Dialogs.Tell(title, $"The pack could not be written. {ex.Message}", owner); }
        }

        /// <summary>The menu's Rename: the title becomes the field it is, its name selected to type over. Once the menu
        /// has closed, or closing it takes the focus back.</summary>
        private void RenameInPlace() => Dispatcher.BeginInvoke(DispatcherPriority.Input, () =>
        {
            PageTitle.Focus();
            PageTitle.SelectAll();
        });

        private void PageName_LostFocus(object sender, KeyboardFocusChangedEventArgs e) => ViewModel.Rename();

        /// <summary>Enter keeps the name, Esc puts the old one back; either way the title is text again, and leaving it
        /// is what renames.</summary>
        private void PageName_KeyDown(object sender, KeyEventArgs e)
        {
            if (e.Key == Key.Escape) ViewModel.PageName = ViewModel.Chosen?.Name ?? string.Empty;
            else if (e.Key != Key.Enter) return;

            Keyboard.ClearFocus();
            e.Handled = true;
        }
    }
}
