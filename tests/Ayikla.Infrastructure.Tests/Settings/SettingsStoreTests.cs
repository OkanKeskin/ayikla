using Ayikla.Core;
using Ayikla.Core.Actions;
using Ayikla.Core.Analysis;
using Ayikla.Core.Review;
using Ayikla.Infrastructure.Settings;

namespace Ayikla.Infrastructure.Tests.Settings;

public sealed class SettingsStoreTests : IDisposable
{
    private readonly string _dir = Directory.CreateTempSubdirectory("ayikla-settings").FullName;

    public void Dispose() => Directory.Delete(_dir, recursive: true); // yalnızca testin geçici klasörü

    private string File_ => Path.Combine(_dir, "settings.json");

    private sealed class ListLog : IAppLog
    {
        public List<string> Warnings { get; } = [];

        public void Info(string message)
        {
        }

        public void Warn(string message, Exception? exception = null) => Warnings.Add(message);
    }

    [Fact]
    public void Roundtrips_every_field()
    {
        var store = new SettingsStore(File_, NullAppLog.Instance);
        var settings = AppSettings.Default with
        {
            Cull = CullSettings.Default with
            {
                Blurry = new CategorySettings(false, Sensitivity.High),
                SegmentGap = TimeSpan.FromMinutes(42),
                ClosedEyes = new CategorySettings(true, Sensitivity.Low),
                SimilarEnabled = true,
            },
            Mode = ActionMode.TagXmp,
            TileSize = 260,
            ImportTarget = @"D:\Arşiv",
            Face = new FaceDetectionOptions(CrMin: 138, YMin: 40),
            Language = Ayikla.Core.Localization.UiLanguage.English,
        };

        store.Save(settings);
        var loaded = store.Load();

        Assert.Equal(settings, loaded);
    }

    [Fact]
    public void Reversed_skin_range_in_the_file_falls_back_to_the_default_range()
    {
        // Aşama 19: elle düzenlenmiş dosyada alt > üst ten maskesini boşaltır; hiçbir yüz bulunmaz ve tüm klasör
        // sessizce yeniden analiz edilir. Ters eksen varsayılana döner, doğru olan korunur.
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Save(AppSettings.Default with { Face = new FaceDetectionOptions(CrMin: 180, CrMax: 140, CbMin: 80, CbMax: 120) });

        var face = store.Load().Face;

        Assert.Equal((133, 173), (face.CrMin, face.CrMax));
        Assert.Equal((80, 120), (face.CbMin, face.CbMax));
    }

    [Fact]
    public void File_from_before_the_language_setting_is_turkish()
    {
        // Aşama 34 öncesi dosya: "Language" alanı yok.
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Save(AppSettings.Default with { TileSize = 222 });
        var json = System.Text.Json.Nodes.JsonNode.Parse(File.ReadAllText(File_))!.AsObject();
        json.Remove("Language");
        File.WriteAllText(File_, json.ToJsonString());

        var loaded = store.Load();

        Assert.Equal(Ayikla.Core.Localization.UiLanguage.Turkish, loaded.Language);
        Assert.Equal(222, loaded.TileSize);
    }

    [Fact]
    public void Missing_file_gives_defaults()
    {
        Assert.Equal(AppSettings.Default, new SettingsStore(File_, NullAppLog.Instance).Load());
    }

    [Fact]
    public void Corrupt_file_gives_defaults_is_logged_and_left_untouched()
    {
        File.WriteAllText(File_, "{ yarım");
        var log = new ListLog();

        var loaded = new SettingsStore(File_, log).Load();

        Assert.Equal(AppSettings.Default, loaded);
        Assert.Single(log.Warnings);
        Assert.Equal("{ yarım", File.ReadAllText(File_));
    }

    [Fact]
    public void Partial_file_keeps_what_it_has_and_defaults_the_rest()
    {
        // Ayrıştırılabilen ama eksik dosya (elle düzenleme, eski / yeni sürüm) açılışı çökertmemeli.
        File.WriteAllText(File_, """
            {"Version":1,"Cull":{"SegmentGap":"00:20:00","Blurry":null},"Mode":"TagXmp","TileSize":200,"Face":{"CrMin":140}}
            """);

        var loaded = new SettingsStore(File_, NullAppLog.Instance).Load();

        Assert.Equal(CullSettings.Default.Blurry, loaded.Cull.Blurry);
        Assert.Equal(CullSettings.Default.Dark, loaded.Cull.Dark);
        Assert.Equal(CullSettings.Default.Bright, loaded.Cull.Bright);
        Assert.Equal(CullSettings.Default.ClosedEyes, loaded.Cull.ClosedEyes);
        Assert.Equal(TimeSpan.FromMinutes(20), loaded.Cull.SegmentGap);
        Assert.Equal(ActionMode.TagXmp, loaded.Mode);
        Assert.Equal(140, loaded.Face.CrMin);
        Assert.Equal(new FaceDetectionOptions().CrMax, loaded.Face.CrMax);
    }

    [Fact]
    public void Stored_face_options_keep_only_the_skin_thresholds()
    {
        // Aşama 7'de kaydedilen dosya o günkü iç eşikleri de taşır (alan %0,5, doluluk 0,5); kullanıcı yalnızca ten maskesini
        // değiştirebilir, gerisi her sürümün kendi varsayılanından gelmeli (Aşama 7.1 yüz bulma).
        File.WriteAllText(File_, """
            {"Version":1,"Cull":{"Blurry":{"Enabled":true,"Sensitivity":"Medium"},"Dark":{"Enabled":true,"Sensitivity":"Medium"},
             "Bright":{"Enabled":true,"Sensitivity":"Medium"},"SegmentGap":"00:15:00"},"Mode":"MoveToRejectFolder","TileSize":180,
             "Face":{"CrMin":136,"CrMax":170,"CbMin":80,"CbMax":125,"YMin":45,"MinAreaRatio":0.005,"MinAspect":1.0,"MaxAspect":1.8,
                     "MinFill":0.5,"MinEyeGap":0.25,"MaxEyeGap":0.55,"MinEyeAnalysisWidth":60}}
            """);

        var loaded = new SettingsStore(File_, NullAppLog.Instance).Load();

        Assert.Equal(
            new FaceDetectionOptions() with { CrMin = 136, CrMax = 170, CbMin = 80, CbMax = 125, YMin = 45 },
            loaded.Face);
    }

    [Fact]
    public void Unknown_version_gives_defaults()
    {
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Save(AppSettings.Default with { Version = 99, TileSize = 300 });

        Assert.Equal(AppSettings.Default, store.Load());
    }

    [Fact]
    public void Locked_file_at_startup_is_retried()
    {
        // Aşama 18: virüs tarayıcı / OneDrive dosyayı açılışta kısa süre kilitleyebilir.
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Save(AppSettings.Default with { TileSize = 260 });

        // Kilit ayrı bir iş parçacığında bırakılır: thread pool yük altında gecikebilir, test kırılgan olmasın.
        var lockHandle = new FileStream(File_, FileMode.Open, FileAccess.Read, FileShare.None);
        var release = new Thread(() =>
        {
            Thread.Sleep(150);
            lockHandle.Dispose();
        });
        release.Start();
        var loaded = store.Load();
        release.Join();

        Assert.Equal(260, loaded.TileSize);
    }

    [Fact]
    public void Unreadable_file_is_backed_up_before_the_first_save()
    {
        // Aşama 18: okunamayan dosyanın üzerine ilk değişiklikle varsayılanlar yazılıyordu; içerik yedeklenir.
        File.WriteAllText(File_, "{ yarım");
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Load();

        store.Save(AppSettings.Default with { TileSize = 240 });
        store.Save(AppSettings.Default with { TileSize = 250 });

        var backup = Assert.Single(Directory.GetFiles(_dir, "settings.json.yedek-*"));
        Assert.Equal("{ yarım", File.ReadAllText(backup));
        Assert.Equal(250, store.Load().TileSize);
    }

    [Fact]
    public void Readable_file_is_not_backed_up()
    {
        var store = new SettingsStore(File_, NullAppLog.Instance);
        store.Save(AppSettings.Default);
        store.Load();

        store.Save(AppSettings.Default with { TileSize = 240 });

        Assert.Empty(Directory.GetFiles(_dir, "settings.json.yedek-*"));
    }

    [Fact]
    public void Concurrent_saves_do_not_fail()
    {
        // Aşama 18: gecikmeli kayıt ile kapanış kaydı aynı anda yazabiliyordu (aynı geçici dosya).
        var log = new ListLog();
        var store = new SettingsStore(File_, log);

        Parallel.For(0, 40, i => store.Save(AppSettings.Default with { TileSize = 200 + i }));

        Assert.Empty(log.Warnings);
        Assert.InRange(store.Load().TileSize, 200, 239);
    }

    [Theory]
    [InlineData("\"German\"", "Turkish")]
    [InlineData("2", "Turkish")]
    [InlineData("null", "Turkish")]
    [InlineData("\"English\"", "English")]
    [InlineData("1", "English")]
    public void Unknown_language_falls_back_without_losing_the_other_settings(string language, string expected)
    {
        File.WriteAllText(File_, $$"""{"Version":1,"Mode":"TagXmp","TileSize":222,"Language":{{language}}}""");

        var loaded = new SettingsStore(File_, NullAppLog.Instance).Load();

        Assert.Equal(expected, loaded.Language.ToString());
        Assert.Equal(222, loaded.TileSize);
        Assert.Equal(ActionMode.TagXmp, loaded.Mode);
    }
}
