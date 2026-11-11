using Avalonia;
using Avalonia.Controls.ApplicationLifetimes;
using Avalonia.Markup.Xaml;
using Ayikla.App.ViewModels;
using Ayikla.App.Views;
using Ayikla.Infrastructure.Files;

namespace Ayikla.App;

public partial class App : Application
{
    public override void Initialize() => AvaloniaXamlLoader.Load(this);

    public override void OnFrameworkInitializationCompleted()
    {
        if (ApplicationLifetime is IClassicDesktopStyleApplicationLifetime desktop)
        {
            var viewModel = new MainWindowViewModel(new FileDiscoveryService());
            desktop.MainWindow = new MainWindow { DataContext = viewModel };

            // "Birlikte aç" ve geliştirme için: komut satırında verilen klasör/dosyalar açılışta taranır.
            if (desktop.Args is { Length: > 0 } args)
            {
                desktop.MainWindow.Opened += async (_, _) => await viewModel.LoadPathsAsync(args);
            }
        }

        base.OnFrameworkInitializationCompleted();
    }
}
