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
    [InlineData("face_detection_yunet_2023mar.onnx")]
    [InlineData("face_landmarks_v2.onnx")]
    public void Notices_name_every_bundled_native_library(string library)
    {
        var notices = File.ReadAllText(Path.Combine(RepositoryRoot(), "THIRD-PARTY-NOTICES.md"));

        Assert.Contains(library, notices, StringComparison.OrdinalIgnoreCase);
    }

    /// <summary>
    /// Aşama 7.2 uzun çalışma ve kurulum betikleri: silme yalnız betiğin %TEMP% altındaki kendi klasörüne; kullanıcının
    /// uygulama verisi (%LocalAppData%\Ayikla) yalnız okunur, karşılaştırılır ve yedeğe kopyalanır.
    /// </summary>
    [Theory]
    [InlineData("make-long-run.ps1")]
    [InlineData("installer-smoke.ps1")]
    public void Long_run_tools_never_delete(string name)
    {
        var script = File.ReadAllText(Path.Combine(RepositoryRoot(), "tools", name));
        var code = script.ReplaceLineEndings("\n").Split('\n').Select(l => l.Trim()).Where(l => l.Length > 0 && !l.StartsWith('#')).ToList();

        foreach (var line in code.Where(l => Regex.IsMatch(l, @"\b(Remove-Item|rm|del|rmdir|erase|Clear-Content)\b|::Delete", RegexOptions.IgnoreCase)))
        {
            // -Force yok: PowerShell -Force ile silmeden önce salt okunur / gizli özniteliği kaldırır; sabit bağlantıda
            // öznitelik kaynak fotoğrafla ortak olduğundan kaynak değişirdi.
            Assert.Matches(@"^Remove-Item -Recurse \$target$", line);
            Assert.Contains("$target = Join-Path $env:TEMP 'ayikla-uzun-calisma'", script, StringComparison.Ordinal);
        }

        foreach (var line in code.Where(l => l.Contains("$dataDir", StringComparison.Ordinal)))
        {
            Assert.DoesNotMatch(@"\b(Remove-Item|Move-Item|Rename-Item|Set-Content|Add-Content|Out-File|New-Item|Clear-\w+|Set-Item\w*)\b", line);
            Assert.DoesNotMatch(@"-Destination \$dataDir", line);
        }
    }

    [Fact]
    public void Long_run_folder_links_only_plain_source_files()
    {
        // Salt okunur / gizli / sistem kaynak bağlanmaz: bağlantı öznitelikleri kaynakla paylaşır.
        var script = File.ReadAllText(Path.Combine(RepositoryRoot(), "tools", "make-long-run.ps1"));

        Assert.Matches(@"\$sources = .*-not \(\$_\.Attributes -band \[IO\.FileAttributes\]'ReadOnly, Hidden, System'\)", script);
    }

    [Fact]
    public void Installer_smoke_compares_data_against_the_state_before_install()
    {
        // Kurulan uygulamanın açılıp kapanması da veri klasörüne dokunmamalı: karşılaştırma kurulum öncesine karşı,
        // iki yönlü (değişen, eksilen, yeni dosya).
        var script = File.ReadAllText(Path.Combine(RepositoryRoot(), "tools", "installer-smoke.ps1"));

        Assert.Contains("Compare-DataHashes $beforeInstall $afterUninstall", script, StringComparison.Ordinal);
        Assert.Matches(@"function Compare-DataHashes[\s\S]*Keys[\s\S]*Keys", script);
    }
}
