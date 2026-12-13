using AFMediaBar.ViewModels.Pages;
using System.Windows;
using System.Windows.Controls;

namespace AFMediaBar.Components;

/// <summary>在桌面示意图上单选，在列表中多选。 / Select one screen on the map or several from the list.</summary>
public partial class TaskbarMonitorPicker : UserControl
{
    public TaskbarMonitorPicker() => InitializeComponent();

    private void ShowOnly_Click(object sender, RoutedEventArgs e)
    {
        if (DataContext is DisplayModesViewModel vm &&
            sender is Button { DataContext: TaskbarMonitorSelectionItem screen })
            vm.ShowOnlyOnMonitor(screen);
    }
}
