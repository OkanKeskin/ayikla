using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Analysis;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;

namespace Ayikla.App.Tests;

/// <summary>Aşama 25: inceleme panelinde kararlardan hassasiyet önerisi; kullanıcı onaylamadan ayar değişmez.</summary>
public class SensitivitySuggestionTests
{
    private static readonly DateTime Start = new(2026, 11, 25, 14, 0, 0);

    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static PhotoTileViewModel Tile(int i, double sharpness)
    {
        var tile = new PhotoTileViewModel(new PhotoItem($@"C:\cekim\IMG_{i:0000}.NEF", null), new NoThumbnails());
        var frame = new FrameAnalysis(
            new SharpnessResult(sharpness, Enumerable.Repeat(sharpness, 36).ToArray(), 6, null, 0, 0, BlurKind.Defocus),
            new ExposureResult(120, 0, 0, 0, 0, 0, new int[256], ExposureFlag.None),
            unchecked((ulong)(i + 1) * 0x9E3779B97F4A7C15UL),
            1024,
            683,
            []);
        tile.ApplyAnalysis(
            new PhotoAnalysis(new FileStamp(tile.Item.PrimaryPath, 1, 1), frame),
            PhotoMetadata.Empty with { CaptureTime = Start.AddSeconds(i * 10) },
            null);
        return tile;
    }

    /// <summary>40 net kare (keskinlik 400–600) + 10 bulanık aday (keskinlik 20).</summary>
    private static (ReviewViewModel Review, List<PhotoTileViewModel> Blurry) Evaluated()
    {
        var tiles = Enumerable.Range(0, 40).Select(i => Tile(i, 400 + (i % 5 * 50))).ToList();
        var blurry = Enumerable.Range(40, 10).Select(i => Tile(i, 20)).ToList();
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load([.. tiles, .. blurry]);
        review.Evaluate();
        return (review, blurry);
    }

    private static void Decide(ReviewViewModel review, IEnumerable<PhotoTileViewModel> tiles, ReviewDecision decision)
    {
        foreach (var tile in tiles)
        {
            review.ToggleDecision(tile, decision);
        }
    }

    [Fact]
    public void Keeping_most_blur_suggestions_offers_a_lower_sensitivity()
    {
        var (review, blurry) = Evaluated();
        Assert.Null(review.SuggestionText);

        Decide(review, blurry.Take(8), ReviewDecision.Keep);
        Decide(review, blurry.Skip(8).Take(1), ReviewDecision.Reject);

        Assert.Equal(
            "Karar verdiğiniz 9 bulanık öneriden 8'ini tuttunuz. Bulanık hassasiyeti Düşük'e alınsın mı? "
            + "Ayar kaydedilir, sonraki çekimlerde de geçerli olur.",
            review.SuggestionText);
        Assert.Equal(1, review.BlurSensitivity); // kendiliğinden değişmez (kural 5)
    }

    [Fact]
    public void Accepting_lowers_the_slider_and_the_offer_goes_away()
    {
        var (review, blurry) = Evaluated();
        Decide(review, blurry.Take(9), ReviewDecision.Keep);
        var saved = 0;
        review.SettingsChanged += () => saved++;

        review.AcceptSuggestionCommand.Execute(null);

        Assert.Equal(1, saved); // metnin dediği gibi kalıcı ayar
        Assert.Equal(0, review.BlurSensitivity);
        Assert.Equal("Düşük", review.BlurLevelText);
        Assert.Null(review.SuggestionText);
    }

    [Fact]
    public void Keeping_a_whole_other_group_does_not_count_as_a_blur_decision()
    {
        // Son inceleme: "Benzer" grubunda "Tümünü tut" seriyi tutmak içindir; aynı kareler zayıf bir bulanık bulgusu da
        // taşıyorsa bulanık eşiği için karar sayılmamalı.
        var (review, blurry) = Evaluated();

        review.SetGroupDecision(ReviewGroupKind.Blurry, ReviewDecision.Keep);
        Assert.NotNull(review.SuggestionText); // kendi grubunun toplu kararı sayılır

        var session = new ReviewSession(new ThresholdEngine());
        session.SetMetrics(blurry.Select(t => PhotoMetrics.From(t.Item.PrimaryPath, t.Analysis!.Frame, null)).ToList());
        foreach (var tile in blurry)
        {
            session.SetDecision(tile.Item.PrimaryPath, ReviewDecision.Keep, ReviewGroupKind.Similar);
        }

        Assert.All(blurry, t => Assert.Equal(ReviewDecision.None, session.DecisionFor(t.Item.PrimaryPath, CullReason.Blurry)));
        Assert.All(blurry, t => Assert.Equal(ReviewDecision.Keep, session.GetDecision(t.Item.PrimaryPath)));
    }

    [Fact]
    public void Dismissed_offer_does_not_come_back_for_this_shoot()
    {
        var (review, blurry) = Evaluated();
        Decide(review, blurry.Take(9), ReviewDecision.Keep);

        review.DismissSuggestionCommand.Execute(null);
        Decide(review, blurry.Skip(9), ReviewDecision.Keep);

        Assert.Null(review.SuggestionText);
        Assert.Equal(1, review.BlurSensitivity);
    }

    [Fact]
    public void Accepted_offer_is_not_repeated_when_the_slider_is_moved_back_by_hand()
    {
        // Aşama 25 küçük bulgusu: Uygula'dan sonra kaydırıcı elle eski yerine alınınca aynı öneri hemen yeniden çıkıyordu.
        var (review, blurry) = Evaluated();
        Decide(review, blurry.Take(9), ReviewDecision.Keep);
        review.AcceptSuggestionCommand.Execute(null);

        review.BlurSensitivity = 1;

        Assert.Null(review.SuggestionText);
    }
}
