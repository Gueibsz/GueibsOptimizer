using System.Windows;
using System.Windows.Controls;
using GueibsOptimizer.ViewModels;

namespace GueibsOptimizer.Views;

public partial class OwnRiskView : UserControl
{
    public OwnRiskView() => InitializeComponent();

    private async void OnLoaded(object sender, RoutedEventArgs e)
    {
        if (DataContext is OwnRiskViewModel vm) await vm.RefreshAsync();
    }
}
