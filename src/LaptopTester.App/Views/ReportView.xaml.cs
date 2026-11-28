using System.Windows;
using System.Windows.Controls;

namespace LaptopTester.App.Views;

public partial class ReportView : UserControl
{
    public ReportView() => InitializeComponent();

    private void ExportMoreBtn_Click(object sender, RoutedEventArgs e)
    {
        if (sender is Button btn && btn.ContextMenu is { } menu)
        {
            menu.PlacementTarget = btn;
            menu.DataContext = DataContext;
            menu.IsOpen = true;
        }
    }
}
