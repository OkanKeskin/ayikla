using Ayikla.Infrastructure.Caching;

namespace Ayikla.Infrastructure.Tests.Caching;

public class AppDataPathsTests
{
    [Fact]
    public void Data_folder_can_be_redirected_for_tests_and_long_runs()
    {
        // Aşama 7.2 uzun çalışma: 5.000 karelik deneme kullanıcının gerçek önbelleğine yazmasın.
        var paths = AppDataPaths.Resolve(name => name == AppDataPaths.OverrideVariable ? @"D:\deneme\veri" : null);

        Assert.Equal(@"D:\deneme\veri", paths.Root);
    }

    [Fact]
    public void Without_override_the_data_folder_is_local_app_data()
    {
        var paths = AppDataPaths.Resolve(_ => null);

        Assert.Equal(AppDataPaths.Default.Root, paths.Root);
        Assert.EndsWith("Ayikla", paths.Root, StringComparison.Ordinal);
    }

    [Fact]
    public void Blank_override_is_ignored()
    {
        Assert.Equal(AppDataPaths.Default.Root, AppDataPaths.Resolve(_ => "  ").Root);
    }
}
