using System.Windows;
using System.Windows.Controls;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Views;

public partial class TestsView : UserControl
{
    public TestsView() => InitializeComponent();

    private void OnLoaded(object sender, RoutedEventArgs e) => (DataContext as TestsPageViewModel)?.Tests.OnShown();
}
