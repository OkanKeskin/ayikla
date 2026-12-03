using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Localization;
using Ayikla.Core.Review;
using OpenCvSharp;

namespace Ayikla.App.Tests.Localization;

/// <summary>Aşama 34: görünüm modeli metinleri İngilizce seçilince İngilizce, varsayılanda Türkçe kalır.</summary>
public class EnglishViewModelTextTests
{
    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(string name, string camera, DateTime time, ulong hash)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\shoot\{name}.NEF", null), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(500, Enumerable.Repeat(500.0, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            hash,
            1024,
            683,
            []);
        var metadata = PhotoMetadata.Empty with { CaptureTime = time, CameraModel = camera };
        tile.ApplyAnalysis(new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame), metadata, null);
        return tile;
    }

    private static ulong Hash(int i) => unchecked((ulong)(i + 1) * 0x9E3779B97F4A7C15UL);

    private static ReviewViewModel NewReview() => new(new ThresholdEngine(), NullAppLog.Instance);

    [Fact]
    public void Filter_names_are_english()
    {
        using (L.Use(UiLanguage.English))
        {
            var names = NewReview().Filters.Select(f => f.Label).ToList();

            Assert.Equal(
                ["All", "Blurry", "Dark", "Overexposed", "Eyes closed", "Similar", "Recommended", "Key people", "Best of each moment"],
                names);
        }

        Assert.Equal("Bulanık", NewReview().Filters[1].Label);
    }

    [Fact]
    public void Empty_state_and_sensitivity_notes_are_english()
    {
        using (L.Use(UiLanguage.English))
        {
            var review = NewReview();

            Assert.Equal("Problem photos are listed here when the analysis finishes.", review.EmptyText);
            Assert.StartsWith("Thresholds are calculated relative", ReviewViewModel.RelativeLimitationsText);
        }

        Assert.StartsWith("Eşikler her bölümün", ReviewViewModel.RelativeLimitationsText);
    }

    [Fact]
    public void Camera_clock_suggestion_is_english()
    {
        var start = new DateTime(2026, 6, 13, 14, 0, 0);
        var random = new Random(7);
        var canon = new List<DateTime>();
        var time = start;
        for (var i = 0; i < 70; i++)
        {
            time = time.AddSeconds(random.Next(20, 91));
            canon.Add(time);
        }

        var tiles = canon.Select((t, i) => Tile($"c{i:D2}", "Canon EOS R6", t, Hash(i))).ToList();
        for (var i = 0; i < 60; i++)
        {
            DateTime moment;
            if (i < 30)
            {
                moment = canon[i * 2];
            }
            else
            {
                time = time.AddSeconds(random.Next(20, 91));
                moment = time;
            }

            tiles.Add(Tile($"n{i:D2}", "NIKON Z 6", moment + TimeSpan.FromSeconds(83), i < 30 ? Hash(i * 2) : Hash(1000 + i)));
        }

        using (L.Use(UiLanguage.English))
        {
            var review = NewReview();
            review.Load(tiles);
            review.Evaluate();

            Assert.Equal(
                "The clock of NIKON Z 6 appears 1 min 23 s ahead of the clock of Canon EOS R6. If corrected, bursts and segments are built correctly (files are not touched).",
                review.ClockSuggestionText);
        }
    }

    [Fact]
    public void Workflow_titles_are_english()
    {
        using (L.Use(UiLanguage.English))
        {
            Assert.Equal("Load and cull photos", Workflows.All[0].Title);
            Assert.Equal("Focus on key people", Workflows.Find(Workflows.People).Title);
        }

        Assert.Equal("Fotoğrafları yükle ve ayıkla", Workflows.All[0].Title);
    }

    [Fact]
    public void Cache_size_is_formatted_with_english_culture()
    {
        using (L.Use(UiLanguage.English))
        {
            Assert.Equal("1.5 GB", CacheViewModel.FormatSize(3L << 29));
            Assert.Equal("900 MB", CacheViewModel.FormatSize(900L * 1048576));
        }

        Assert.Equal("1,5 GB", CacheViewModel.FormatSize(3L << 29));
    }
}
