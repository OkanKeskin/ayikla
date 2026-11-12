using Avalonia;
using Velopack;

namespace Ayikla.App;

internal static class Program
{
    [STAThread]
    public static void Main(string[] args)
    {
        // Kurulum / kaldırma / güncelleme kancaları (Velopack): pencere açılmadan önce, ilk satırda çalışmalı.
        VelopackApp.Build().Run();

        BuildAvaloniaApp().StartWithClassicDesktopLifetime(args);
    }

    public static AppBuilder BuildAvaloniaApp() =>
        AppBuilder.Configure<App>()
            .UsePlatformDetect()
            .WithInterFont()
            .LogToTrace();
}
