using System.Windows;
using Backstage.App.ViewModels;

namespace Backstage.App;

public partial class App : Application
{
    protected override void OnStartup(StartupEventArgs e)
    {
        base.OnStartup(e);
        DispatcherUnhandledException += (_, ex) =>
        {
            MessageBox.Show("Backstage hit an unexpected error:\n" + ex.Exception.Message, "Project Backstage", MessageBoxButton.OK, MessageBoxImage.Warning);
            ex.Handled = true;
        };
        var vm = new MainViewModel();
        var window = new MainWindow { DataContext = vm };
        MainWindow = window;
        window.Show();
        _ = vm.InitializeAsync();
    }
}
