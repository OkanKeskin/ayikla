using System.Text.RegularExpressions;
using Ayikla.Infrastructure.Caching;

namespace Ayikla.App.Tests;

/// <summary>Yayın ve kurulum paketi (Aşama 7) için depo dosyalarına dair denetimler.</summary>
public class PackagingTests
{
    private static string RepositoryRoot()
    {
        for (var dir = new DirectoryInfo(AppContext.BaseDirectory); dir is not null; dir = dir.Parent)
        {
            if (File.Exists(Path.Combine(dir.FullName, "Ayikla.sln")))
            {
                return dir.FullName;
            }
        }

        throw new InvalidOperationException("Ayikla.sln bulunamadı.");
    }

    [Fact]
    public void Installer_folder_is_not_the_app_data_folder()
    {
        // Velopack %LocalAppData%\{packId} klasörüne kurar ve kurulum / kaldırmada o klasörü temizler. Uygulama verisi
        // (ayarlar, önbellek, geri alma günlüğü) %LocalAppData%\Ayikla'da: ikisi aynı olursa kurulum veriyi siler.
        var script = File.ReadAllText(Path.Combine(RepositoryRoot(), "tools", "publish.ps1"));
        var packId = Regex.Match(script, @"--packId\s+(\S+)").Groups[1].Value;

        Assert.NotEmpty(packId);
        Assert.NotEqual(Path.GetFileName(AppDataPaths.Default.Root), packId, StringComparer.OrdinalIgnoreCase);
    }

    [Theory]
    [InlineData("OpenCvSharpExtern")]
    [InlineData("raw_r")]
    [InlineData("jpeg8")]
    [InlineData("lcms2")]
    [InlineData("zlib1")]
    [InlineData("e_sqlite3")]
    [InlineData("Magick.Native")]
    [InlineData("libSkiaSharp")]
    [InlineData("libHarfBuzzSharp")]
    [InlineData("av_libglesv2")]
    public void Notices_name_every_bundled_native_library(string library)
    {
        var notices = File.ReadAllText(Path.Combine(RepositoryRoot(), "THIRD-PARTY-NOTICES.md"));

        Assert.Contains(library, notices, StringComparison.OrdinalIgnoreCase);
    }
}
