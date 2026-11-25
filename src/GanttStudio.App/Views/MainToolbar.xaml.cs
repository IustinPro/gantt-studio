using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using GanttStudio.App.Controls;
using GanttStudio.ViewModels.Shell;

namespace GanttStudio.App.Views;

public partial class MainToolbar : UserControl
{
    /// <summary>Below this width the toolbar shows icons only (labels move to tooltips).</summary>
    private const double CompactBelow = 1240;

    public MainToolbar()
    {
        InitializeComponent();
        SizeChanged += (_, e) => Ui.SetIsCompact(Root, e.NewSize.Width < CompactBelow);
    }

    private MainViewModel? Vm => DataContext as MainViewModel;

    /// <summary>Moves keyboard focus to the task search box (Ctrl+F).</summary>
    public bool FocusSearch()
    {
        if (!SearchBox.IsVisible) return false;
        SearchBox.Focus();
        SearchBox.SelectAll();
        return true;
    }

    private void ZoomButton_Click(object sender, RoutedEventArgs e) => OpenMenu(ZoomButton);

    private void ViewButton_Click(object sender, RoutedEventArgs e) => OpenMenu(ViewButton);

    private static void OpenMenu(Button button)
    {
        if (button.ContextMenu is null) return;
        button.ContextMenu.PlacementTarget = button;
        button.ContextMenu.Placement = PlacementMode.Bottom;
        button.ContextMenu.VerticalOffset = 4;
        button.ContextMenu.DataContext = button.DataContext;
        button.ContextMenu.IsOpen = true;
    }

    private void OpenMenu_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = NewMenu(OpenButton);
        menu.Items.Add(new MenuItem { Header = "Open project…", InputGestureText = "Ctrl+O", Command = vm.OpenProjectCommand, Icon = MenuIcon("Icon.Folder") });
        vm.Start.Refresh();
        if (vm.Start.Recent.Count > 0)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Recent projects", IsEnabled = false });
            foreach (var r in vm.Start.Recent.Take(10))
                menu.Items.Add(new MenuItem { Header = r.Name, ToolTip = r.Path, Command = vm.OpenRecentCommand, CommandParameter = r.Path, IsEnabled = r.Exists, Icon = MenuIcon("Icon.Document") });
        }
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Open the example project", Command = vm.OpenSampleCommand, Icon = MenuIcon("Icon.View") });
        if (vm.HasWorkspace)
        {
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Save as…", InputGestureText = "Ctrl+Shift+S", Command = vm.SaveAsCommand, Icon = MenuIcon("Icon.SaveAs") });
            menu.Items.Add(new MenuItem { Header = "Save a copy…", Command = vm.SaveCopyCommand, Icon = MenuIcon("Icon.Copy") });
            menu.Items.Add(new MenuItem { Header = "Open a previous version…", Command = vm.OpenPreviousVersionCommand, Icon = MenuIcon("Icon.History"),
                ToolTip = "Versions kept automatically when saving replaced this project's file" });
            menu.Items.Add(new MenuItem { Header = "Rename project…", Command = vm.RenameProjectCommand, Icon = MenuIcon("Icon.Rename") });
            menu.Items.Add(new MenuItem { Header = "Project settings…", Command = vm.ProjectSettingsCommand, Icon = MenuIcon("Icon.Settings") });
            menu.Items.Add(new Separator());
            menu.Items.Add(new MenuItem { Header = "Close project", Command = vm.CloseProjectCommand });
        }
        menu.IsOpen = true;
    }

    private void HelpMenu_Click(object sender, RoutedEventArgs e)
    {
        if (Vm is not { } vm) return;
        var menu = NewMenu(HelpButton);
        menu.Items.Add(new MenuItem { Header = "Tutorials…", Command = vm.ShowLearnCommand, Icon = MenuIcon("Icon.Learn") });
        menu.Items.Add(new MenuItem { Header = "Create your first Gantt chart", Command = vm.StartFirstChartTutorialCommand, Icon = MenuIcon("Icon.Play"),
            ToolTip = "A step-by-step walkthrough in the real application" });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = "Keyboard shortcuts", InputGestureText = "F1", Command = vm.ShowShortcutsCommand, Icon = MenuIcon("Icon.Keyboard") });
        menu.Items.Add(new MenuItem { Header = "Open the example project", Command = vm.OpenSampleCommand, Icon = MenuIcon("Icon.View") });
        menu.Items.Add(new Separator());
        menu.Items.Add(new MenuItem { Header = $"About and credits", Command = vm.ShowAboutCommand, Icon = MenuIcon("Icon.Info") });
        menu.IsOpen = true;
    }

    private static ContextMenu NewMenu(UIElement target) =>
        new() { PlacementTarget = target, Placement = PlacementMode.Bottom, VerticalOffset = 4 };

    internal static TextBlock MenuIcon(string key)
    {
        var t = new TextBlock { FontSize = 13 };
        t.SetResourceReference(StyleProperty, "Icon");
        t.SetResourceReference(TextBlock.TextProperty, key);
        return t;
    }
}
