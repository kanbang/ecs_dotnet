using Avalonia.Controls;
using Awing.EnvironmentControl.App.ViewModels;

namespace Awing.EnvironmentControl.App.Views;

public partial class MainWindow : Window
{
    public MainWindow()
    {
        InitializeComponent();
        DataContext = MainWindowViewModel.CreateDefault();
    }
}
