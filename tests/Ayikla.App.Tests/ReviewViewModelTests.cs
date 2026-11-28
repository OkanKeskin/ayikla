using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Caching;
using Ayikla.Core.Files;
using Ayikla.Core.Imaging;
using Ayikla.Core.Review;

namespace Ayikla.App.Tests;

public class ReviewViewModelTests
{
    private sealed class NoThumbnails : IThumbnailService
    {
        public Task<ThumbnailResult> GetAsync(PhotoItem item, CancellationToken ct) =>
            Task.FromResult(new ThumbnailResult(null, PhotoMetadata.Empty, null));
    }

    private static List<PhotoTileViewModel> Tiles(string prefix, int count) => Enumerable.Range(0, count)
        .Select(i => new PhotoTileViewModel(new PhotoItem($@"C:\{prefix}\{i:D4}.NEF", null), new NoThumbnails()))
        .ToList();

    [Fact]
    public void New_folder_resets_the_reason_filter_to_all()
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(Tiles("a", 5));
        review.SelectFilterCommand.Execute(review.Filters.Single(f => f.Reason == CullReason.Blurry));
        Assert.Empty(review.VisibleTiles);

        var next = Tiles("b", 7);
        review.Load(next);

        Assert.Same(review.Filters[0], review.SelectedFilter);
        Assert.True(review.Filters[0].IsSelected);
        Assert.False(review.Filters.Single(f => f.Reason == CullReason.Blurry).IsSelected);
        Assert.Equal(next, review.VisibleTiles);
    }

    [Fact]
    public void Blurry_group_explains_the_relative_threshold_limit()
    {
        // Aşama 11: eşikler bölümün kendi karelerine göre hesaplanır. Farklı çekimlerden seçilmiş, çoğu sorunlu karelerden
        // oluşan bir klasörde bulanık kareler az işaretlenir (düğün seti: tek başına 1, net kareler arasında 5).
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);

        Assert.Equal(ReviewViewModel.RelativeLimitationsText, new ReviewHeaderRow(review, ReviewGroupKind.Blurry, 3, true).InfoText);
        Assert.Contains("çekimin tamamını birlikte açın", ReviewViewModel.RelativeLimitationsText, StringComparison.Ordinal);
        Assert.Null(new ReviewHeaderRow(review, ReviewGroupKind.Dark, 3, true).InfoText);
    }

    [Fact]
    public async Task Background_evaluation_applies_when_it_finishes()
    {
        // Aşama 28 incelemesi: kişi tabanı yüz × kişi sayısıyla büyür (20 bin yüz, 5000 kişi ~12 sn); analiz bitince arayüz
        // iş parçacığında çalışıyordu. Taban arka planda hesaplanır, sonuç sonra uygulanır.
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(Tiles("a", 5));

        await review.EvaluateInBackgroundAsync();

        Assert.True(review.IsEvaluated);
    }

    [Fact]
    public async Task Background_evaluation_of_a_folder_that_was_replaced_is_dropped()
    {
        var review = new ReviewViewModel(new ThresholdEngine(), NullAppLog.Instance);
        review.Load(Tiles("a", 5));

        var pending = review.EvaluateInBackgroundAsync();
        review.Load(Tiles("b", 7));
        await pending;

        Assert.False(review.IsEvaluated);
    }
}
