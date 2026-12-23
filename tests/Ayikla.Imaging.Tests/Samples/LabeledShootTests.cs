using Ayikla.Core.Review;

namespace Ayikla.Imaging.Tests.Samples;

public class LabeledShootTests
{
    [Fact]
    public void Parse_reads_labels_from_file_names()
    {
        var darkHigh = LabeledShoot.Parse("ÇOK KARANLIK NET1.JPG");
        Assert.Empty(darkHigh.MediumExpected);
        Assert.Equal([CullReason.Dark], darkHigh.HighOnly);
        Assert.Superset(new HashSet<CullReason> { CullReason.Dark, CullReason.Bright, CullReason.Blurry }, darkHigh.MustNotAtMedium.ToHashSet());
        Assert.True(darkHigh.FaceVisible);

        var darkMedium = LabeledShoot.Parse("ÇOK KARANLIK NET3.JPG");
        Assert.Equal([CullReason.Dark], darkMedium.MediumExpected);
        Assert.Contains(CullReason.Bright, darkMedium.MustNotAtMedium);
        Assert.DoesNotContain(CullReason.Dark, darkMedium.MustNotAtMedium);
        Assert.False(darkMedium.FaceVisible);

        var bright = LabeledShoot.Parse("ÇOK PARLAK NET2.JPG");
        Assert.Equal([CullReason.Bright], bright.MediumExpected);
        Assert.Contains(CullReason.Dark, bright.MustNotAtMedium);
        Assert.DoesNotContain(CullReason.Bright, bright.MustNotAtMedium);

        var brightHigh = LabeledShoot.Parse("ÇOK PARLAK NET3.JPG");
        Assert.Empty(brightHigh.MediumExpected);
        Assert.Equal([CullReason.Bright], brightHigh.HighOnly);
        Assert.DoesNotContain(CullReason.Bright, brightHigh.MustNotAtMedium);

        var blurry = LabeledShoot.Parse("BULANIK4.JPG");
        Assert.Equal([CullReason.Blurry], blurry.MediumExpected);
        Assert.DoesNotContain(CullReason.Blurry, blurry.MustNotAtMedium);
        Assert.Superset(new HashSet<CullReason> { CullReason.Dark, CullReason.Bright }, blurry.MustNotAtMedium.ToHashSet());

        var closed = LabeledShoot.Parse("GÖZ KAPALI NET2.JPG");
        Assert.Equal([CullReason.ClosedEyes], closed.MediumExpected);
        Assert.Contains(CullReason.Blurry, closed.MustNotAtMedium);

        var open = LabeledShoot.Parse("GÖZ AÇIK NET3 .JPG"); // dosya adında uzantıdan önce boşluk var
        Assert.Contains(CullReason.ClosedEyes, open.MustNotAtMedium);
        Assert.Empty(open.MediumExpected);

        Assert.False(LabeledShoot.Parse("YÜZÜ  BELLİ OLMAYAN NET1 .JPG").FaceVisible);
        Assert.False(LabeledShoot.Parse("ELLER KOLLAY YÜZ KAPATMIŞ NET1.JPG").FaceVisible);
        Assert.True(LabeledShoot.Parse("ELLER KOLLAR YÜZ KAPATMAMIŞ NET1.JPG").FaceVisible);
        Assert.True(LabeledShoot.Parse("AĞIZ YÜZ YAMUK NET 5.JPG").FaceVisible);
    }

    [LabeledShootFact]
    public void Exposure_targets()
    {
        var medium = LabeledShoot.Evaluate(CullSettings.Default);
        Assert.Equal(["ÇOK KARANLIK NET3.JPG"], medium.FlaggedFiles(CullReason.Dark));
        Assert.Superset(
            new HashSet<string> { "ÇOK PARLAK NET1.JPG", "ÇOK PARLAK NET2.JPG" },
            medium.FlaggedFiles(CullReason.Bright).ToHashSet());
        Assert.DoesNotContain(medium.MustNotViolations(), v => v.EndsWith("Dark", StringComparison.Ordinal) || v.EndsWith("Bright", StringComparison.Ordinal));

        var high = LabeledShoot.Evaluate(LabeledShoot.High);
        Assert.Equal(
            ["ÇOK KARANLIK NET1.JPG", "ÇOK KARANLIK NET2.JPG", "ÇOK KARANLIK NET3.JPG"],
            high.FlaggedFiles(CullReason.Dark).Order(StringComparer.Ordinal));
        Assert.Equal(
            ["ÇOK PARLAK NET1.JPG", "ÇOK PARLAK NET2.JPG", "ÇOK PARLAK NET3.JPG"],
            high.FlaggedFiles(CullReason.Bright).Order(StringComparer.Ordinal));
    }

    [LabeledShootFact]
    public void Face_targets()
    {
        // Hedef: yüzü görünen 29 karenin en az %70'i (21) ve çiçek / dekor / kazakta sahte yüz yok.
        var report = LabeledShoot.Evaluate(CullSettings.Default);

        Assert.True(report.FacesFound >= 21, $"yüz {report.FacesFound} / {report.FaceVisibleCount}");
        Assert.Equal(0, report.FalseFaces);
    }

    [LabeledShootFact]
    public void Blur_targets()
    {
        var report = LabeledShoot.Evaluate(CullSettings.Default);

        Assert.True(report.Hits(CullReason.Blurry) >= 4, $"bulanık isabet {report.Hits(CullReason.Blurry)} / 5");
        Assert.DoesNotContain(report.MustNotViolations(), v => v.EndsWith("Blurry", StringComparison.Ordinal));

        // Aşama 38: Yüksek'te de net kare (karanlık NET3 dahil) bulanık sayılmaz, bulanıklar kaçmaz.
        var high = LabeledShoot.Evaluate(LabeledShoot.High);
        Assert.Equal(5, high.Hits(CullReason.Blurry));
        Assert.Equal(0, high.FalsePositives(CullReason.Blurry));
    }

    [LabeledShootFact]
    public void Open_eyes_are_not_flagged_closed()
    {
        var closed = LabeledShoot.Evaluate(CullSettings.Default).FlaggedFiles(CullReason.ClosedEyes);

        Assert.DoesNotContain(closed, f => f.StartsWith("GÖZ AÇIK", StringComparison.Ordinal));
    }

    /// <summary>
    /// "GÖZ KAPALI" kareleri açık karelerle aynı seride değil (seri kuralı uygulanmıyor), tekil kurallar da kaçırıyordu: kural
    /// ölçüsü 0,48 / 0,33 mutlak eşiğin üstünde, model ölçüsü tek başına kişiden kişiye genellenmiyor. Aşama 28: aynı kişinin
    /// çekimdeki olağan açıklığıyla (taban ~0,87) karşılaştırılır; üçü de yakalanır.
    /// </summary>
    [LabeledShootFact]
    public void Closed_eyes_are_flagged()
    {
        var closed = LabeledShoot.Evaluate(CullSettings.Default).FlaggedFiles(CullReason.ClosedEyes);

        Assert.Equal(3, closed.Count(f => f.StartsWith("GÖZ KAPALI", StringComparison.Ordinal)));
    }

    [LabeledShootFact]
    public void Only_closed_or_squinting_frames_are_flagged_closed()
    {
        // Aşama 9: yarı profil karede (YÜZÜ BELLİ OLAN NET2) gözlük sapı göz sanıldı ve kare seride önden çekilmiş kareyle
        // karşılaştırılıp "kapalı" işaretlendi. Gözü açık hiçbir kare işaretlenmez; yalnız kapalı ya da kısık gözlü kareler.
        var closed = LabeledShoot.Evaluate(CullSettings.Default).FlaggedFiles(CullReason.ClosedEyes);

        Assert.All(closed, f => Assert.True(
            f.StartsWith("GÖZ KAPALI", StringComparison.Ordinal) || f.StartsWith("AĞIZ YÜZ YAMUK", StringComparison.Ordinal),
            $"gözü açık kare kapalı sayıldı: {f}"));
    }

    [LabeledShootFact]
    public void Closed_eye_frame_scores_below_open_frames()
    {
        // Aşama 9: göz yüz kesitinde yeniden bulunur; aynı kişinin kapalı göz karesi açık karelerinden belirgin düşük ölçülür
        // (seri kuralının dayandığı ayrım).
        var rows = LabeledShoot.Evaluate(CullSettings.Default).Rows;
        var open = rows.Where(r => r.Label.File.StartsWith("GÖZ AÇIK", StringComparison.Ordinal) && r.EyeOpenness is not null).Select(r => r.EyeOpenness!.Value).Order().ToList();
        var closed = rows.Single(r => r.Label.File.StartsWith("GÖZ KAPALI NET1", StringComparison.Ordinal)).EyeOpenness;

        Assert.NotEmpty(open);
        Assert.NotNull(closed);
        var median = open[open.Count / 2];
        Assert.True(closed < 0.5 * median, $"kapalı {closed:F3}, açık ortanca {median:F3} ({string.Join(", ", open.Select(o => o.ToString("F3")))})");
    }

    [LabeledShootFact]
    public void Report_is_written()
    {
        var report = LabeledShoot.Evaluate(CullSettings.Default);

        Assert.Equal(33, report.Rows.Count);
        Assert.Equal(29, report.FaceVisibleCount);

        var path = Path.Combine(SampleFiles.Directory, "ayiklama-rapor.md"); // fotoğraf klasörünün dışında
        File.WriteAllText(path, report.ToMarkdown() + Environment.NewLine + LabeledShoot.Evaluate(LabeledShoot.High).ToMarkdown());
        Assert.True(new FileInfo(path).Length > 0);
    }
}
