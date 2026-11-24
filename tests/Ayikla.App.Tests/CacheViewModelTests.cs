using Ayikla.App.ViewModels;
using Ayikla.Core;
using Ayikla.Core.Caching;

namespace Ayikla.App.Tests;

/// <summary>Aşama 21: ayarlardaki önbellek bölümü (elle temizlik, onaylı).</summary>
public class CacheViewModelTests
{
    private sealed class FakeMaintenance : ICacheMaintenance
    {
        public CacheUsage Usage { get; set; } = new(206_569_472, 10_336, 27_262_976); // 197 MB, 26 MB

        public CacheCleanResult Result { get; set; } = new(197_132_288, 1_234, null); // 188 MB

        public Exception? Throw { get; set; }

        public Exception? MeasureThrows { get; set; }

        public List<IReadOnlyCollection<string>> Cleans { get; } = [];

        public Task<CacheUsage> MeasureAsync(CancellationToken ct) =>
            MeasureThrows is null ? Task.FromResult(Usage) : Task.FromException<CacheUsage>(MeasureThrows);

        public Task<CacheCleanResult> CleanAsync(IReadOnlyCollection<string> keepPhotos, CancellationToken ct)
        {
            Cleans.Add(keepPhotos);
            return Throw is null ? Task.FromResult(Result) : Task.FromException<CacheCleanResult>(Throw);
        }
    }

    private static (CacheViewModel Cache, FakeMaintenance Fake, List<string> Asked) Create(bool confirm = true)
    {
        var fake = new FakeMaintenance();
        var asked = new List<string>();
        var cache = new CacheViewModel(fake, NullAppLog.Instance)
        {
            Confirm = text =>
            {
                asked.Add(text);
                return Task.FromResult(confirm);
            },
        };
        return (cache, fake, asked);
    }

    [Fact]
    public async Task Usage_text_shows_thumbnails_and_records()
    {
        var (cache, _, _) = Create();

        await cache.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Küçük resimler 197 MB (10.336 dosya) · analiz kayıtları 26 MB", cache.UsageText);
    }

    [Theory]
    [InlineData(0L, "0 MB")]
    [InlineData(206_569_472L, "197 MB")]
    [InlineData(3_113_851_290L, "2,9 GB")]
    public void Sizes_are_shown_in_megabytes_then_gigabytes(long bytes, string expected) =>
        Assert.Equal(expected, CacheViewModel.FormatSize(bytes));

    [Fact]
    public async Task Declined_confirmation_cleans_nothing()
    {
        var (cache, fake, asked) = Create(confirm: false);

        await cache.CleanCommand.ExecuteAsync(null);

        Assert.Single(asked);
        Assert.Empty(fake.Cleans);
        Assert.Null(cache.Message);
    }

    [Fact]
    public async Task Confirmed_clean_keeps_the_open_photos_and_reports()
    {
        var (cache, fake, asked) = Create();
        cache.KeepPhotos = () => [@"C:\cekim\a.NEF"];

        await cache.CleanCommand.ExecuteAsync(null);

        Assert.Equal(
            "Küçük resim önbelleği (197 MB) çöp kutusuna gönderilecek. Açık klasörün küçük resimleri korunur; diğer klasörlerinkiler "
            + "açılınca yeniden üretilir. Diskte artık bulunmayan fotoğrafların analiz kayıtları da çıkarılacak. Devam edilsin mi?",
            Assert.Single(asked));
        Assert.Equal([@"C:\cekim\a.NEF"], Assert.Single(fake.Cleans));
        Assert.Equal("Önbellek temizlendi: 188 MB çöp kutusuna gönderildi · 1.234 kayıt çıkarıldı", cache.Message);
        Assert.False(cache.IsBusy);
    }

    [Fact]
    public async Task Warning_is_added_to_the_result()
    {
        var (cache, fake, _) = Create();
        fake.Result = new CacheCleanResult(0, 3, "Küçük resimler şu an kullanımda.");

        await cache.CleanCommand.ExecuteAsync(null);

        // Aşama 22: küçük resim gönderilmediyse "temizlendi: 0 MB" yanıltıcıydı.
        Assert.Equal("3 kayıt çıkarıldı; küçük resimler çöp kutusuna gönderilmedi. Küçük resimler şu an kullanımda.", cache.Message);
    }

    [Fact]
    public async Task Clean_failure_is_reported_without_crashing()
    {
        var (cache, fake, _) = Create();
        fake.Throw = new IOException("disk koptu");

        await cache.CleanCommand.ExecuteAsync(null);

        Assert.Equal("Önbellek temizlenemedi: disk koptu", cache.Message);
        Assert.False(cache.IsBusy);
    }

    [Fact]
    public void Clean_is_disabled_while_blocked_or_without_a_cache()
    {
        var (cache, _, _) = Create();
        Assert.True(cache.CleanCommand.CanExecute(null));

        cache.IsBlocked = true;

        Assert.False(cache.CleanCommand.CanExecute(null));
        Assert.False(new CacheViewModel(null, NullAppLog.Instance).CleanCommand.CanExecute(null));
    }

    [Fact]
    public async Task Unexpected_measure_error_does_not_crash_the_settings_panel()
    {
        // Aşama 22: yalnız G/Ç hataları yakalanıyordu; panel açılışında başka bir hata uygulamayı düşürürdü.
        var (cache, fake, _) = Create();
        fake.MeasureThrows = new InvalidOperationException("beklenmeyen");

        await cache.RefreshCommand.ExecuteAsync(null);

        Assert.Equal("Önbellek boyutu okunamadı.", cache.UsageText);
    }

    [Fact]
    public async Task Confirmation_does_not_claim_zero_megabytes_when_the_size_is_unknown()
    {
        var (cache, fake, asked) = Create();
        await cache.RefreshCommand.ExecuteAsync(null);
        fake.MeasureThrows = new IOException("disk");

        await cache.CleanCommand.ExecuteAsync(null);

        Assert.StartsWith("Küçük resim önbelleği çöp kutusuna gönderilecek. ", Assert.Single(asked), StringComparison.Ordinal);
    }

    [Fact]
    public async Task Same_result_twice_is_announced_twice()
    {
        // Aşama 22: aynı metin ikinci kez atanınca değişiklik bildirilmiyor, ana penceredeki bildirim yenilenmiyordu.
        var (cache, _, _) = Create();
        var announced = 0;
        cache.PropertyChanged += (_, e) =>
        {
            if (e.PropertyName == nameof(CacheViewModel.Message) && cache.Message is not null)
            {
                announced++;
            }
        };

        await cache.CleanCommand.ExecuteAsync(null);
        await cache.CleanCommand.ExecuteAsync(null);

        Assert.Equal(2, announced);
    }
}
