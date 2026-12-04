using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;
using OpenCvSharp;

namespace Ayikla.App.Tests;

/// <summary>Aşama 30: iki kameranın saat farkı önerilir; onaylanırsa yalnız uygulama içinde düzeltilir.</summary>
public class CameraClockReviewTests
{
    private static readonly DateTime Start = new(2026, 6, 13, 14, 0, 0);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(string name, string camera, DateTime time, ulong hash)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\{name}.NEF", null), new NoThumbnails());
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

    /// <summary>
    /// Canon (referans, 70 kare) ve Nikon (60 kare), düzensiz aralıklarla (20–90 sn). Canon'un çift sıralı 30 karesinin anını
    /// Nikon da çeker (aynı sahne, aynı dHash); Nikon'un diğer 30 karesi Canon bittikten sonra. Nikon'un saati
    /// <paramref name="nikonAhead"/> ileri.
    /// </summary>
    private static List<PhotoTileViewModel> Shoot(TimeSpan nikonAhead)
    {
        var random = new Random(7);
        var canon = new List<DateTime>();
        var time = Start;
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

            tiles.Add(Tile($"n{i:D2}", "NIKON Z 6", moment + nikonAhead, i < 30 ? Hash(i * 2) : Hash(1000 + i)));
        }

        return tiles;
    }

    private static ReviewViewModel Evaluated(List<PhotoTileViewModel> tiles)
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(tiles);
        review.Evaluate();
        return review;
    }

    [Fact]
    public void Clock_offset_is_suggested_with_both_cameras_named()
    {
        var review = Evaluated(Shoot(TimeSpan.FromSeconds(83)));

        Assert.Equal(
            "NIKON Z 6 saati, Canon EOS R6 saatine göre 1 dk 23 sn ileri görünüyor. Düzeltilirse seri ve bölümler doğru kurulur (dosyalara dokunulmaz).",
            review.ClockSuggestionText);
        Assert.Null(review.ClockStatusText);
    }

    [Fact]
    public void Behind_clock_is_worded_as_behind()
    {
        var review = Evaluated(Shoot(TimeSpan.FromSeconds(-3725)));

        Assert.StartsWith("NIKON Z 6 saati, Canon EOS R6 saatine göre 1 sa 2 dk 5 sn geri görünüyor.", review.ClockSuggestionText, StringComparison.Ordinal);
    }

    [Fact]
    public async Task Accepting_moves_the_frames_into_the_same_bursts()
    {
        var tiles = Shoot(TimeSpan.FromSeconds(83));
        var review = Evaluated(tiles);
        var canon = tiles.Single(t => t.Item.BaseName == "c04");
        var nikon = tiles.Single(t => t.Item.BaseName == "n02");
        Assert.False(review.IsInBurst(nikon)); // 83 sn arayla: aynı an sayılmaz

        await review.AcceptClockCommand.ExecuteAsync(null);

        Assert.True(review.IsInBurst(nikon));
        Assert.Equal(review.IsInBurst(canon), review.IsInBurst(nikon));
        Assert.Null(review.ClockSuggestionText);
        Assert.Equal("NIKON Z 6 kareleri 1 dk 23 sn geri alındı (yalnız uygulama içinde, dosyalara dokunulmadı).", review.ClockStatusText);
        Assert.Equal(canon.Metadata!.CaptureTime + TimeSpan.FromSeconds(83), nikon.Metadata!.CaptureTime); // gösterilen EXIF zamanı değişmez
    }

    [Fact]
    public async Task Correction_can_be_undone()
    {
        var tiles = Shoot(TimeSpan.FromSeconds(83));
        var review = Evaluated(tiles);
        await review.AcceptClockCommand.ExecuteAsync(null);

        await review.ResetClockCommand.ExecuteAsync(null);

        Assert.False(review.IsInBurst(tiles.Single(t => t.Item.BaseName == "n02")));
        Assert.Null(review.ClockStatusText);
        Assert.NotNull(review.ClockSuggestionText); // yeniden önerilir
    }

    [Fact]
    public void Dismissed_suggestion_stays_dismissed_until_another_folder()
    {
        var tiles = Shoot(TimeSpan.FromSeconds(83));
        var review = Evaluated(tiles);

        review.DismissClockCommand.Execute(null);
        review.Evaluate();
        Assert.Null(review.ClockSuggestionText);
        Assert.Null(review.ClockStatusText);

        review.Load(Shoot(TimeSpan.FromSeconds(83)));
        review.Evaluate();
        Assert.NotNull(review.ClockSuggestionText);
    }

    [Fact]
    public async Task Correction_is_kept_when_the_same_folder_reloads_but_not_for_another()
    {
        var review = Evaluated(Shoot(TimeSpan.FromSeconds(83)));
        await review.AcceptClockCommand.ExecuteAsync(null);

        var again = Shoot(TimeSpan.FromSeconds(83));
        review.Load(again, sameFolder: true);
        review.Evaluate();
        Assert.True(review.IsInBurst(again.Single(t => t.Item.BaseName == "n02")));
        Assert.NotNull(review.ClockStatusText);

        var other = Shoot(TimeSpan.FromSeconds(83));
        review.Load(other);
        review.Evaluate();
        Assert.False(review.IsInBurst(other.Single(t => t.Item.BaseName == "n02")));
        Assert.Null(review.ClockStatusText);
    }

    [Fact]
    public async Task Accepted_offset_is_not_offered_again_when_the_reference_camera_changes()
    {
        // Aşama 30 incelemesi: Uygula ile Canon'un kareleri taşınınca Nikon referans oluyordu; ham metriklerden aynı fark
        // ters yönde yeniden öneriliyor, kabul edilirse kameralar 166 sn ayrılıyordu.
        var review = Evaluated(Shoot(TimeSpan.FromSeconds(83)));
        await review.AcceptClockCommand.ExecuteAsync(null);

        var fewer = Shoot(TimeSpan.FromSeconds(83))
            .Where(t => !(t.Item.BaseName[0] == 'c' && int.Parse(t.Item.BaseName[1..], System.Globalization.CultureInfo.InvariantCulture) is var i && i % 2 == 1 && i < 50))
            .ToList();
        review.Load(fewer, sameFolder: true);
        await review.EvaluateInBackgroundAsync();

        Assert.Null(review.ClockSuggestionText);
        Assert.NotNull(review.ClockStatusText);
        Assert.True(review.IsInBurst(fewer.Single(t => t.Item.BaseName == "n02")));
    }

    [Fact]
    public void Accept_and_undo_run_off_the_ui_thread()
    {
        // Aşama 30 incelemesi: büyük çekimde kişi tabanı + saat önerisi arayüz iş parçacığında yeniden hesaplanıyordu.
        var review = Evaluated(Shoot(TimeSpan.FromSeconds(83)));

        Assert.IsAssignableFrom<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>(review.AcceptClockCommand);
        Assert.IsAssignableFrom<CommunityToolkit.Mvvm.Input.IAsyncRelayCommand>(review.ResetClockCommand);
    }

    [Fact]
    public void Single_camera_gets_no_suggestion()
    {
        var review = Evaluated(Shoot(TimeSpan.FromSeconds(83)).Where(t => t.Item.BaseName.StartsWith('c')).ToList());

        Assert.Null(review.ClockSuggestionText);
    }
}
